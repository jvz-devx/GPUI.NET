using Gpx.Renderer.Wgpu.Native;
using static Gpx.Renderer.Wgpu.Native.Wgpu;

namespace Gpx.Renderer.Wgpu;

// Paths (same method as the Metal lane): a pre-pass shelf-packs one region per path (Bounds ∩ ContentMask ∩ viewport, rounded out)
// into a 4x MSAA R16Float texture and draws the path's triangles there with additive ±1 winding (sign of (b−a)×(c−a), y-down) and the
// Loop-Blinn curve test per sample. The main pass draws each path as one quad at its paint order: coverage = fraction of the 4 samples
// with non-zero winding, times its Background. Separate regions keep separate paths' windings apart.
internal sealed unsafe partial class WgpuRenderer
{
    readonly PathCoveragePlan _pathPlan = new();
    bool _pathsReady;
    nint _pathVerts; ulong _pathVertsCap;
    nint _pathUniform;
    nint _covTex, _covView, _covGroup;         // coverage texture + composite group 1
    nint _covPassGroup;   // coverage pass group 0; released whenever the Path kind buffer or the vertex buffer is reallocated
    int _covW, _covH;

    /// <summary>Paths that got no coverage region (more than the texture's maximum height of regions in one frame), summed over frames.</summary>
    internal long PathsSkipped => _pathPlan.Skipped;

    void PreparePaths(Scene scene)
    {
        _pathsReady = false;
        int maxDim = (int)Math.Max(_ctx.Limits.MaxTextureDimension2D, 2048u);
        var (texW, texH) = _pathPlan.Pack(scene, _size, maxDim);
        if (_pathPlan.Count == 0) return;
        UploadKind(PrimitiveKind.Path, _pathPlan.Entries);
        if (texH <= 0) return;   // nothing visible: composite quads are empty (Rw = 0)
        if (!EnsureCoverageTexture(texW, texH, maxDim)) return;

        var verts = scene.PathVertices.AsSpan();
        ulong bytes = (ulong)Math.Max(verts.Length * sizeof(PathVertex), 16);
        if (bytes > _pathVertsCap)
        {
            ulong cap = Math.Max(4096, _pathVertsCap);
            while (cap < bytes) cap *= 2;
            InvalidateCoveragePassGroup();
            if (_pathVerts != 0) { wgpuBufferDestroy(_pathVerts); wgpuBufferRelease(_pathVerts); }
            var bd = new WGPUBufferDescriptor { Label = WGPUStringView.Null, Usage = Usage.BufferStorage | Usage.BufferCopyDst, Size = cap };
            _pathVerts = wgpuDeviceCreateBuffer(_ctx.Device, &bd);
            if (_pathVerts == 0) throw new InvalidOperationException($"path vertex buffer ({cap} bytes) allocation failed");
            _pathVertsCap = cap;
        }
        if (verts.Length > 0) fixed (PathVertex* pv = verts) wgpuQueueWriteBuffer(_ctx.Queue, _pathVerts, 0, pv, (nuint)(verts.Length * sizeof(PathVertex)));

        if (_pathUniform == 0)
        {
            var ud = new WGPUBufferDescriptor { Label = WGPUStringView.Null, Usage = Usage.BufferUniform | Usage.BufferCopyDst, Size = 16 };
            _pathUniform = wgpuDeviceCreateBuffer(_ctx.Device, &ud);
        }
        float* u = stackalloc float[4] { _covW, _covH, 0, 0 };   // to_clip maps into the coverage texture in the pre-pass
        wgpuQueueWriteBuffer(_ctx.Queue, _pathUniform, 0, u, 16);

        ref var kb = ref _kinds[(int)PrimitiveKind.Path];
        // Reallocation invalidates the group explicitly: comparing handles is not enough, a new buffer can reuse a freed address.
        if (_covPassGroup == 0)
        {
            var e = stackalloc WGPUBindGroupEntry[3];
            e[0] = new WGPUBindGroupEntry { Binding = 0, Buffer = _pathUniform, Offset = 0, Size = 16 };
            e[1] = new WGPUBindGroupEntry { Binding = 7, Buffer = kb.Buffer, Offset = 0, Size = kb.Capacity };
            e[2] = new WGPUBindGroupEntry { Binding = 9, Buffer = _pathVerts, Offset = 0, Size = _pathVertsCap };
            var gd = new WGPUBindGroupDescriptor { Label = WGPUStringView.Null, Layout = _ctx.CoverageLayout, EntryCount = 3, Entries = e };
            _covPassGroup = wgpuDeviceCreateBindGroup(_ctx.Device, &gd);
        }
        _pathsReady = _covPassGroup != 0 && _covGroup != 0;
    }

    bool EnsureCoverageTexture(int w, int h, int maxDim)
    {
        if (_covTex != 0 && _covW >= w && _covH >= h) return true;
        int nw = Math.Max(w, _covW), nh = Math.Max(h, _covH);
        nh = Math.Min(Math.Max(64, (int)System.Numerics.BitOperations.RoundUpToPowerOf2((uint)nh)), maxDim);
        ReleaseCoverage();
        var d = new WGPUTextureDescriptor
        {
            Label = WGPUStringView.Null, Usage = Usage.TextureRenderAttachment | Usage.TextureBinding, Dimension = WGPUTextureDimension.D2,
            Size = new WGPUExtent3D { Width = (uint)nw, Height = (uint)nh, DepthOrArrayLayers = 1 },
            Format = WGPUTextureFormat.R16Float, MipLevelCount = 1, SampleCount = WgpuContext.PathSamples,
        };
        _covTex = wgpuDeviceCreateTexture(_ctx.Device, &d);
        if (_covTex == 0) return false;
        _covView = wgpuTextureCreateView(_covTex, null);
        var entry = new WGPUBindGroupEntry { Binding = 2, TextureView = _covView };
        var gd = new WGPUBindGroupDescriptor { Label = WGPUStringView.Null, Layout = _ctx.PathTextureLayout, EntryCount = 1, Entries = &entry };
        _covGroup = wgpuDeviceCreateBindGroup(_ctx.Device, &gd);
        _covW = nw; _covH = nh;
        return _covGroup != 0;
    }

    /// <summary>Encodes the coverage pre-pass (before the main pass, same encoder). Writes the frame's beginning timestamp when timed.</summary>
    void EncodePathPass(nint encoder, WGPUPassTimestampWrites* tw)
    {
        var color = new WGPURenderPassColorAttachment
        {
            View = _covView, DepthSlice = Sentinel.DepthSliceUndefined, LoadOp = WGPULoadOp.Clear, StoreOp = WGPUStoreOp.Store,
            ClearValue = new WGPUColor { R = 0, G = 0, B = 0, A = 0 },
        };
        var rp = new WGPURenderPassDescriptor { Label = WGPUStringView.Null, ColorAttachmentCount = 1, ColorAttachments = &color, TimestampWrites = tw };
        var pass = wgpuCommandEncoderBeginRenderPass(encoder, &rp);
        wgpuRenderPassEncoderSetPipeline(pass, _ctx.CoveragePipeline());
        wgpuRenderPassEncoderSetBindGroup(pass, 0, _covPassGroup, 0, null);
        for (int i = 0; i < _pathPlan.Count; i++)
        {
            ref var g = ref _pathPlan.Entries[i];
            if (g.Rw <= 0) continue;
            wgpuRenderPassEncoderSetScissorRect(pass, (uint)g.Tx, (uint)g.Ty, (uint)g.Rw, (uint)g.Rh);
            wgpuRenderPassEncoderDraw(pass, (uint)_pathPlan.VertexCount(i), 1, (uint)_pathPlan.VertexStart(i), (uint)i);
        }
        wgpuRenderPassEncoderEnd(pass);
        wgpuRenderPassEncoderRelease(pass);
    }

    void InvalidateCoveragePassGroup()
    {
        if (_covPassGroup != 0) { wgpuBindGroupRelease(_covPassGroup); _covPassGroup = 0; }
    }

    void ReleaseCoverage()
    {
        if (_covGroup != 0) { wgpuBindGroupRelease(_covGroup); _covGroup = 0; }
        if (_covView != 0) { wgpuTextureViewRelease(_covView); _covView = 0; }
        if (_covTex != 0) { wgpuTextureDestroy(_covTex); wgpuTextureRelease(_covTex); _covTex = 0; }
        _covW = _covH = 0;
    }

    void DisposePaths()
    {
        ReleaseCoverage();
        if (_covPassGroup != 0) { wgpuBindGroupRelease(_covPassGroup); _covPassGroup = 0; }
        if (_pathVerts != 0) { wgpuBufferDestroy(_pathVerts); wgpuBufferRelease(_pathVerts); _pathVerts = 0; _pathVertsCap = 0; }
        if (_pathUniform != 0) { wgpuBufferDestroy(_pathUniform); wgpuBufferRelease(_pathUniform); _pathUniform = 0; }
        _pathsReady = false;
    }
}
