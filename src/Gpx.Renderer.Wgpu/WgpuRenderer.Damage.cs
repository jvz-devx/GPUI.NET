using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Gpx.Renderer.Wgpu.Native;
using static Gpx.Renderer.Wgpu.Native.Wgpu;

namespace Gpx.Renderer.Wgpu;

// Partial redraw. Each frame's instance lists are compared with the previous frame's (kept as bytes, which is also what the
// GPU buffers hold): only changed instances are written, and the damage is the union of the old and new pixel rectangles of
// every instance that changed. A frame is then drawn into a retained target (the offscreen texture, or for a surface a texture
// of the surface format, drawn texel for texel into the swapchain image by a blit pass) with the previous frame's pixels loaded
// and a scissor around the damage: the damage is cleared to the clear color, and every batch is drawn again inside it.
//
// Why the result equals a full redraw: every shader discards outside its instance's content mask and covers no pixel outside
// its vertex rectangle (DamageRect mirrors the vertex shaders), so a pixel outside the damage is covered by the same unchanged
// instances, with the same data and draw order (Order is part of the compared bytes), in both frames. A sprite names its atlas
// tile by a tile id that is never reused, and a live tile's texels never change, so equal sprite bytes sample equal texels.
// A primitive that appears or disappears moves the Order of everything painted after it, in every list; those instances are
// equal but for Order and keep their paint order, so they are not damage (UploadKindDiff, FinishDamage).
// Anything else that changes pixels forces a full redraw: target size, format or clear color, paths and surfaces (drawn from
// state the instance bytes do not cover), Order moves that could change the paint order of kept instances, and any frame that
// did not draw into the retained target.
// Wayland, X11 and DXGI partial presents are not reachable through wgpu-native, so the whole retained image is presented; the
// blit costs one full-target pass per frame instead of redrawing every primitive.
internal sealed unsafe partial class WgpuRenderer
{
    /// <summary>Partial redraw (default on; <c>GPX_WGPU_PARTIAL=0</c> turns it off). Tests switch it per renderer.</summary>
    internal bool PartialRedraw { get; set; } = Environment.GetEnvironmentVariable("GPX_WGPU_PARTIAL") != "0";
    /// <summary>Frames drawn as a partial redraw (load + scissor) since the renderer was created.</summary>
    internal long PartialFrames { get; private set; }
    /// <summary>Frames drawn in full into the retained target (to start partial redraws on the next frame).</summary>
    internal long RetainedFullFrames { get; private set; }
    /// <summary>The scissor of the last partial redraw (device px; empty when nothing changed), or null after a full frame.</summary>
    internal IntBounds? LastDamage { get; private set; }

    // A frame whose damage covers more than this share of the target is drawn in full.
    const float PartialAreaLimit = 0.6f;

    readonly byte[][] _previous = NewPrevious();
    readonly int[] _previousBytes = NewPreviousBytes();
    bool _damageFull;
    float _damageLeft, _damageTop, _damageRight, _damageBottom;
    // The retained target holds the frame of the previous upload (drawn into it in full or partially).
    bool _retainedCurrent;
    // The previous frame's diff was full: a full frame after a full frame goes straight to the swapchain (scrolling).
    bool _previousFull = true;
    IntSize _diffSize;
    bool _diffSpecial;
    // The upload being drawn may start from the retained target: it held the previous upload's frame when this one arrived.
    bool _canPartial;
    nint _retained, _retainedView, _retainedGroup;
    IntSize _retainedSize;
    WGPUTextureFormat _retainedFormat;
    nint _fillBuffer, _fillGroup;
    IntSize _fillSize;
    Rgba _fillColor;

    static byte[][] NewPrevious() { var a = new byte[WgpuContext.KindCount][]; for (int i = 0; i < a.Length; i++) a[i] = []; return a; }
    static int[] NewPreviousBytes() { var a = new int[WgpuContext.KindCount]; Array.Fill(a, -1); return a; }

    /// <summary>Starts the diff of a new upload: full when the target size or clear color changed, or this or the previous scene
    /// has paths or surfaces.</summary>
    void BeginDamage(Scene scene)
    {
        bool special = scene.Paths.Count > 0 || scene.Surfaces.Count > 0;
        _damageFull = !_hasFrame || _size != _diffSize || !_clear.Equals(scene.ClearColor) || special || _diffSpecial;
        _diffSize = _size;
        _diffSpecial = special;
        _damageLeft = _damageTop = float.MaxValue;
        _damageRight = _damageBottom = float.MinValue;
        _moveDelta = 0;
        _moveMixed = _anyKept = false;
        _maxKept = 0;
        _minMoved = uint.MaxValue;
    }

    /// <summary>Uploads a kind list, writing only what differs from the previous frame's, and adds the old and new rectangles of
    /// the instances that changed to the damage. The list is split into a prefix equal to the previous frame's, a suffix equal
    /// to it except for an Order moved by the same amount (everything painted after a primitive that appeared or disappeared),
    /// and the middle between them. With equal lengths, a middle instance equal to its old one is kept; with different lengths
    /// every middle instance, old and new, is damage. <see cref="FinishDamage"/> then checks that the moved Orders keep the
    /// paint order of every kept instance.</summary>
    void UploadKindDiff<T>(PrimitiveKind kind, Span<T> items, bool rewrite) where T : unmanaged
    {
        int k = (int)kind;
        var bytes = MemoryMarshal.AsBytes(items);
        ref var previous = ref _previous[k];
        int previousBytes = _previousBytes[k];
        if (previousBytes < 0)
        {
            _damageFull = true;
            if (items.Length > 0) WriteInstances(k, bytes, 0, bytes.Length);
            Keep(ref previous, bytes);
            _previousBytes[k] = bytes.Length;
            return;
        }
        int size = sizeof(T);
        var prev = previous.AsSpan(0, previousBytes);
        if (bytes.Length == previousBytes && !rewrite && bytes.SequenceEqual(prev))
        {
            if (items.Length > 0) NoteKept(OrderAt(bytes, items.Length - 1, size));
            return;
        }
        int oldCount = previousBytes / size, count = items.Length, common = Math.Min(oldCount, count);
        int prefix = Math.Min(bytes.CommonPrefixLength(prev) / size, common);
        // The suffix: equal but for Order, all moved by the delta of the last instance.
        int suffix = 0;
        long delta = 0;
        if (prefix < common)
        {
            delta = (long)OrderAt(bytes, count - 1, size) - OrderAt(prev, oldCount - 1, size);
            while (suffix < common - prefix && EqualButOrder(bytes, count - 1 - suffix, prev, oldCount - 1 - suffix, size)
                   && (long)OrderAt(bytes, count - 1 - suffix, size) - OrderAt(prev, oldCount - 1 - suffix, size) == delta)
                suffix++;
        }
        if (suffix == 0) delta = 0;
        int oldEnd = oldCount - suffix, end = count - suffix;   // the middle: old [prefix, oldEnd), new [prefix, end)
        var old = MemoryMarshal.Cast<byte, T>(prev);
        int runStart = -1, runEnd = -1;
        if (count == oldCount)
        {
            for (int i = prefix; i < end; i++)
            {
                if (bytes.Slice(i * size, size).SequenceEqual(prev.Slice(i * size, size))) { NoteKept(OrderAt(bytes, i, size)); continue; }
                if (!_damageFull)
                {
                    AddDamage(DamageRect(in old[i]));
                    AddDamage(DamageRect(in items[i]));
                }
                // Coalesce writes of changes up to 8 instances apart.
                if (runStart >= 0 && i - runEnd <= 8) { runEnd = i + 1; continue; }
                if (runStart >= 0)
                {
                    int off = runStart * size, len = (runEnd - runStart) * size;
                    WriteInstances(k, bytes, off, len);
                    if (!rewrite && delta == 0) bytes.Slice(off, len).CopyTo(previous.AsSpan(off, len));
                }
                runStart = i; runEnd = i + 1;
            }
        }
        else if (!_damageFull)
        {
            for (int i = prefix; i < oldEnd; i++) AddDamage(DamageRect(in old[i]));
            for (int i = prefix; i < end; i++) AddDamage(DamageRect(in items[i]));
        }
        if (prefix > 0) NoteKept(OrderAt(bytes, prefix - 1, size));
        if (suffix > 0)
        {
            if (delta == 0) NoteKept(OrderAt(bytes, count - 1, size));
            else NoteMoved(delta, Math.Min(OrderAt(bytes, end, size), OrderAt(prev, oldEnd, size)));
        }
        // The suffix moved in the buffer (another length) or changed its Order bytes: write from the end of the prefix on.
        if (rewrite)
        {
            WriteInstances(k, bytes, 0, bytes.Length);
            Keep(ref previous, bytes);
        }
        else if (count != oldCount || delta != 0)
        {
            if (count > prefix) WriteInstances(k, bytes, prefix * size, (count - prefix) * size);
            Keep(ref previous, bytes);
        }
        else if (runStart >= 0)
        {
            int off = runStart * size, len = (runEnd - runStart) * size;
            WriteInstances(k, bytes, off, len);
            bytes.Slice(off, len).CopyTo(previous.AsSpan(off, len));
        }
        _previousBytes[k] = bytes.Length;
    }

    // Every instance kind starts with its uint Order (Primitives.cs, AtlasFrame.cs).
    static uint OrderAt(ReadOnlySpan<byte> bytes, int index, int size) => MemoryMarshal.Read<uint>(bytes.Slice(index * size, 4));

    static bool EqualButOrder(ReadOnlySpan<byte> a, int i, ReadOnlySpan<byte> b, int j, int size) =>
        a.Slice(i * size + 4, size - 4).SequenceEqual(b.Slice(j * size + 4, size - 4));

    // The frame's Order moves, checked by FinishDamage. Kept: the highest Order of an instance kept with the same Order. Moved:
    // the common delta of the moved suffixes, and their lowest Order in either frame (each list is sorted by Order).
    long _moveDelta;
    bool _moveMixed, _anyKept;
    uint _maxKept, _minMoved;

    void NoteKept(uint order)
    {
        _anyKept = true;
        if (order > _maxKept) _maxKept = order;
    }

    void NoteMoved(long delta, uint minOrder)
    {
        if (_moveDelta != 0 && _moveDelta != delta) _moveMixed = true;
        _moveDelta = delta;
        if (minOrder < _minMoved) _minMoved = minOrder;
    }

    /// <summary>Ends the diff of an upload. A pixel outside the damage is painted by kept and moved instances only, with the same
    /// data in both frames; it is the same pixel if their paint order is the same. Moved instances keep their order among
    /// themselves (one delta). A kept instance keeps its order against a moved one unless its Order lies strictly between the
    /// moved one's old and new Order: impossible for a delta of one, as Orders are distinct whole numbers; for a larger delta,
    /// every kept Order must be below every moved one. Otherwise the frame is drawn in full.</summary>
    void FinishDamage()
    {
        if (_moveDelta == 0) return;
        if (_moveMixed || (Math.Abs(_moveDelta) > 1 && _anyKept && _maxKept >= _minMoved)) _damageFull = true;
    }

    /// <summary>Records how the uploaded frame was drawn: partially (scissor), in full into the retained target, or straight to the
    /// swapchain (the retained target is then stale).</summary>
    int _lastRedraw;
    static string RedrawName(int redraw) => redraw switch { 2 => "partial", 1 => "retained", _ => "direct" };

    void NoteRedraw(IntBounds? scissor, bool retained)
    {
        _previousFull = DamageScissor() is null;
        _retainedCurrent = retained;
        _canPartial = false;
        LastDamage = scissor;
        _lastRedraw = scissor is not null ? 2 : retained ? 1 : 0;
        if (scissor is not null) PartialFrames++;
        else if (retained) RetainedFullFrames++;
    }

    void WriteInstances(int kind, ReadOnlySpan<byte> bytes, int offset, int count)
    {
        fixed (byte* p = bytes) wgpuQueueWriteBuffer(_ctx.Queue, _kinds[kind].Buffer, (ulong)offset, p + offset, (nuint)count);
    }

    static void Keep(ref byte[] previous, ReadOnlySpan<byte> bytes)
    {
        if (previous.Length < bytes.Length) previous = new byte[Math.Max(bytes.Length, previous.Length * 2)];
        bytes.CopyTo(previous);
    }

    /// <summary>Forgets the previous frame (its bytes no longer describe the GPU buffers, or no frame is retained).</summary>
    void ResetDamage()
    {
        Array.Fill(_previousBytes, -1);
        _batchGlyphVersion = 0;
        _retainedCurrent = false;
        _canPartial = false;
        _previousFull = true;
    }

    void AddDamage(Bounds r)
    {
        if (!(float.IsFinite(r.Left) && float.IsFinite(r.Top) && float.IsFinite(r.Right) && float.IsFinite(r.Bottom)))
        {
            _damageFull = true;
            return;
        }
        if (r.Size.Width <= 0 || r.Size.Height <= 0) return;
        _damageLeft = Math.Min(_damageLeft, r.Left);
        _damageTop = Math.Min(_damageTop, r.Top);
        _damageRight = Math.Max(_damageRight, r.Right);
        _damageBottom = Math.Max(_damageBottom, r.Bottom);
    }

    /// <summary>The pixels an instance can write (device px): its vertex rectangle (gpx.wgsl vs_*) within its content mask.</summary>
    static Bounds DamageRect<T>(in T item) where T : unmanaged
    {
        if (typeof(T) == typeof(Quad)) { ref readonly var q = ref Unsafe.As<T, Quad>(ref Unsafe.AsRef(in item)); return Clip(q.Bounds, q.ContentMask); }
        if (typeof(T) == typeof(Shadow))
        {
            ref readonly var s = ref Unsafe.As<T, Shadow>(ref Unsafe.AsRef(in item));
            float margin = 3f * MathF.Max(s.BlurRadius * 0.5f, 0f) + 1f;
            var b = s.Bounds;
            return Clip(new Bounds(b.Left - margin, b.Top - margin, b.Size.Width + 2 * margin, b.Size.Height + 2 * margin), s.ContentMask);
        }
        if (typeof(T) == typeof(InsetShadow)) { ref readonly var s = ref Unsafe.As<T, InsetShadow>(ref Unsafe.AsRef(in item)); return Clip(s.Bounds, s.ContentMask); }
        if (typeof(T) == typeof(Underline)) { ref readonly var u = ref Unsafe.As<T, Underline>(ref Unsafe.AsRef(in item)); return Clip(u.Bounds, u.ContentMask); }
        if (typeof(T) == typeof(MonochromeSpriteData)) { ref readonly var m = ref Unsafe.As<T, MonochromeSpriteData>(ref Unsafe.AsRef(in item)); return Clip(m.Bounds, m.ContentMask); }
        if (typeof(T) == typeof(PolychromeSpriteData)) { ref readonly var p = ref Unsafe.As<T, PolychromeSpriteData>(ref Unsafe.AsRef(in item)); return Clip(p.Bounds, p.ContentMask); }
        if (typeof(T) == typeof(SurfaceSprite)) { ref readonly var f = ref Unsafe.As<T, SurfaceSprite>(ref Unsafe.AsRef(in item)); return Clip(f.Bounds, f.ContentMask); }
        // An unknown kind: everything.
        return new Bounds(float.NegativeInfinity, float.NegativeInfinity, float.PositiveInfinity, float.PositiveInfinity);
    }

    // The overlap of the vertex rectangle and the mask. A negative-size rectangle covers nothing (the shaders draw a degenerate quad).
    static Bounds Clip(Bounds b, Bounds mask)
    {
        float left = MathF.Max(b.Left, mask.Left), top = MathF.Max(b.Top, mask.Top);
        float right = MathF.Min(b.Right, mask.Right), bottom = MathF.Min(b.Bottom, mask.Bottom);
        if (float.IsNaN(left) || float.IsNaN(top) || float.IsNaN(right) || float.IsNaN(bottom)) return new Bounds(float.NaN, float.NaN, float.NaN, float.NaN);
        return right > left && bottom > top ? new Bounds(left, top, right - left, bottom - top) : default;
    }

    /// <summary>The damage of the last upload as whole device pixels inside the target (one pixel of margin), or null when the frame
    /// must be drawn in full. An empty rectangle means nothing changed.</summary>
    IntBounds? DamageScissor()
    {
        if (_damageFull) return null;
        if (_damageRight < _damageLeft) return new IntBounds(0, 0, 0, 0);
        int left = (int)Math.Max(0, MathF.Floor(_damageLeft) - 1), top = (int)Math.Max(0, MathF.Floor(_damageTop) - 1);
        int right = (int)Math.Min(_size.Width, MathF.Ceiling(_damageRight) + 1), bottom = (int)Math.Min(_size.Height, MathF.Ceiling(_damageBottom) + 1);
        if (right <= left || bottom <= top) return new IntBounds(0, 0, 0, 0);
        long area = (long)(right - left) * (bottom - top);
        if (area > PartialAreaLimit * _size.Width * _size.Height) return null;
        return new IntBounds(left, top, right - left, bottom - top);
    }

    /// <summary>Why a surface frame cannot be redrawn partially (null when it can, or offscreen).</summary>
    internal string? PartialUnavailableReason => _offscreen ? null
        : !PartialRedraw ? "partial redraw is off"
        : null;

    /// <summary>Whether a surface frame can be drawn through the retained texture (blitted into the swapchain image).</summary>
    bool SurfaceRetainable => PartialRedraw;

    nint RetainedView()
    {
        if (_retained != 0 && _retainedSize == _size && _retainedFormat == _viewFormat) return _retainedView;
        ReleaseRetained();
        var d = new WGPUTextureDescriptor
        {
            Label = WGPUStringView.Null, Usage = Usage.TextureRenderAttachment | Usage.TextureBinding, Dimension = WGPUTextureDimension.D2,
            Size = new WGPUExtent3D { Width = (uint)_size.Width, Height = (uint)_size.Height, DepthOrArrayLayers = 1 },
            Format = _viewFormat, MipLevelCount = 1, SampleCount = 1,
        };
        _retained = wgpuDeviceCreateTexture(_ctx.Device, &d);
        if (_retained == 0) throw new InvalidOperationException($"retained frame {_size.Width}x{_size.Height} allocation failed");
        _retainedView = wgpuTextureCreateView(_retained, null);
        var entry = new WGPUBindGroupEntry { Binding = 0, TextureView = _retainedView };
        var gd = new WGPUBindGroupDescriptor { Label = WGPUStringView.Null, Layout = _ctx.BlitLayout, EntryCount = 1, Entries = &entry };
        _retainedGroup = wgpuDeviceCreateBindGroup(_ctx.Device, &gd);
        _retainedSize = _size;
        _retainedFormat = _viewFormat;
        _retainedCurrent = false;
        return _retainedView;
    }

    void ReleaseRetained()
    {
        if (_retainedGroup != 0) { wgpuBindGroupRelease(_retainedGroup); _retainedGroup = 0; }
        if (_retainedView != 0) { wgpuTextureViewRelease(_retainedView); _retainedView = 0; }
        if (_retained != 0) { wgpuTextureDestroy(_retained); wgpuTextureRelease(_retained); _retained = 0; }
        _retainedCurrent = false;
    }

    /// <summary>Draws the retained frame into the swapchain image, texel for texel (one triangle over the target, no blending).</summary>
    void BlitRetained(nint encoder, nint surfaceView, int timingSlot)
    {
        var color = new WGPURenderPassColorAttachment
        {
            View = surfaceView, DepthSlice = Sentinel.DepthSliceUndefined, LoadOp = WGPULoadOp.Clear, StoreOp = WGPUStoreOp.Store,
        };
        var rp = new WGPURenderPassDescriptor { Label = WGPUStringView.Null, ColorAttachmentCount = 1, ColorAttachments = &color };
        WGPUPassTimestampWrites tw;
        if (timingSlot >= 0)
        {
            tw = TimestampWritesFor(timingSlot);
            tw.BeginningOfPassWriteIndex = uint.MaxValue;   // the frame's main pass wrote the begin
            rp.TimestampWrites = &tw;
        }
        var pass = wgpuCommandEncoderBeginRenderPass(encoder, &rp);
        SetClientViewport(pass);
        wgpuRenderPassEncoderSetPipeline(pass, _ctx.BlitPipeline(_viewFormat));
        wgpuRenderPassEncoderSetBindGroup(pass, 0, _retainedGroup, 0, null);
        wgpuRenderPassEncoderDraw(pass, 3, 1, 0, 0);
        wgpuRenderPassEncoderEnd(pass);
        wgpuRenderPassEncoderRelease(pass);
    }

    /// <summary>Clears the scissor to the clear color: one quad drawn without blending, so it replaces alpha too.</summary>
    void EncodeFill(nint pass, WGPUTextureFormat format)
    {
        if (_fillBuffer == 0)
        {
            var bd = new WGPUBufferDescriptor { Label = WGPUStringView.Null, Usage = Usage.BufferStorage | Usage.BufferCopyDst, Size = (ulong)sizeof(Quad) };
            _fillBuffer = wgpuDeviceCreateBuffer(_ctx.Device, &bd);
            if (_fillBuffer == 0) throw new InvalidOperationException("fill buffer allocation failed");
            var entries = stackalloc WGPUBindGroupEntry[2];
            entries[0] = new WGPUBindGroupEntry { Binding = 0, Buffer = _uniform, Offset = 0, Size = 16 };
            entries[1] = new WGPUBindGroupEntry { Binding = (uint)PrimitiveKind.Quad + 1, Buffer = _fillBuffer, Offset = 0, Size = (ulong)sizeof(Quad) };
            var gd = new WGPUBindGroupDescriptor { Label = WGPUStringView.Null, Layout = _ctx.KindLayout(PrimitiveKind.Quad), EntryCount = 2, Entries = entries };
            _fillGroup = wgpuDeviceCreateBindGroup(_ctx.Device, &gd);
        }
        // The hardware scissor selects the pixels. A viewport-sized fill can stay
        // on the GPU while the damage rectangle moves.
        if (_size != _fillSize || FillColor != _fillColor)
        {
            var whole = new Bounds(0, 0, _size.Width, _size.Height);
            var fill = new Quad { Bounds = whole, ContentMask = whole, Background = Background.Solid(FillColor) };
            wgpuQueueWriteBuffer(_ctx.Queue, _fillBuffer, 0, &fill, (nuint)sizeof(Quad));
            _fillSize = _size;
            _fillColor = FillColor;
        }
        wgpuRenderPassEncoderSetPipeline(pass, _ctx.ReplaceQuadPipeline(format));
        wgpuRenderPassEncoderSetBindGroup(pass, 0, _fillGroup, 0, null);
        wgpuRenderPassEncoderDraw(pass, 4, 1, 0, 0);
    }

    // The clear color as the quad shader premultiplies it (the full-frame clear value is computed the same way, in float).
    Rgba FillColor => _clear with { A = Math.Clamp(_clear.A, 0f, 1f) };

    void ReleaseDamageResources()
    {
        _fillSize = default;
        ReleaseRetained();
        if (_fillGroup != 0) { wgpuBindGroupRelease(_fillGroup); _fillGroup = 0; }
        if (_fillBuffer != 0) { wgpuBufferDestroy(_fillBuffer); wgpuBufferRelease(_fillBuffer); _fillBuffer = 0; }
    }
}
