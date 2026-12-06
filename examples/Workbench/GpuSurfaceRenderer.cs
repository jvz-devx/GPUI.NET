using System.Runtime.InteropServices;
using System.Text;
using Gpx;
using Gpx.Renderer.Wgpu;
using WorkbenchExample.WebGpu;
using static WorkbenchExample.WebGpu.Api;

namespace WorkbenchExample;

/// <summary>
/// GPU mode of the live surface (DX13 phase 2). Renders a plasma, a live two-line chart and a crosshair at the last pointer
/// position with a full-screen triangle straight into the renderer-owned texture from <see cref="SurfaceSource.TryCreateNativeTarget"/>,
/// then calls <see cref="SurfaceSource.PresentNative"/>. No pixels go through the CPU. Two backends draw the same picture: a WGSL
/// shader on the wgpu renderer (<see cref="WgpuShaderRenderer"/>) and an MSL shader on the Metal renderer (<c>MetalShaderRenderer</c>, macOS builds only).
/// All calls happen on the main thread: targets are replaced and released on the main thread (resize, window close), so a frame is
/// never encoded into a texture that is being released.
/// </summary>
public abstract class GpuSurfaceRenderer : IDisposable
{
    readonly SurfaceSource _source;
    protected GpuSurfaceRenderer(SurfaceSource source) => _source = source;

    /// <summary>"wgpu · WGSL" or "metal · MSL".</summary>
    public abstract string Name { get; }
    /// <summary>Frames rendered and presented.</summary>
    public long Frames { get; private set; }
    /// <summary>Size of the current GPU target in device px.</summary>
    public IntSize Size => Target?.Size ?? default;
    public bool IsValid => Target is { IsValid: true };
    protected abstract INativeSurfaceTarget? Target { get; }

    /// <summary>Main thread, after the surface was painted once. Null with a reason when no renderer showing the surface has GPU
    /// targets, or the target belongs to a backend this sample has no shader for.</summary>
    public static GpuSurfaceRenderer? TryStart(SurfaceSource source, out string reason)
    {
        var t = source.TryCreateNativeTarget(out var why);
        if (t is null) { reason = why ?? "no reason given"; return null; }
        GpuSurfaceRenderer? r = t switch
        {
            WgpuSurfaceTarget => new WgpuShaderRenderer(source),
#if !GPX_WORKBENCH_NOT_MACOS // the shared "not macOS" guard: WorkbenchWin / WorkbenchLinux define it and do not compile MetalShaderRenderer.cs
            Gpx.Platform.Mac.MetalSurfaceTarget => new MetalShaderRenderer(source),
#endif
            _ => null,
        };
        if (r is null) { reason = $"the GPU target is a '{t.Backend}' texture; this sample has WGSL (wgpu) and MSL (Metal) shaders only"; return null; }
        try
        {
            if (r.Attach(t, out reason)) return r;
        }
        catch (Exception e) { reason = e.Message; }
        r.Dispose();
        return null;
    }

    /// <summary>Main thread: takes a new target at the source's current size (call it from <see cref="SurfaceSource.Resized"/>).</summary>
    public bool Retarget(out string reason)
    {
        var t = _source.TryCreateNativeTarget(out var why);
        if (t is null) { Detach(); reason = why ?? "no reason given"; return false; }
        return Attach(t, out reason);
    }

    /// <summary>Main thread: renders one frame and presents it. False when the target is gone (window closed, device lost).</summary>
    public bool Render(float time, Point pointer)
    {
        var t = Target;
        if (t is null || !t.IsValid) return false;
        var u = new Uniforms { W = t.Size.Width, H = t.Size.Height, Px = pointer.X, Py = pointer.Y, Time = time };
        if (!Encode(u)) return false;
        if (!_source.PresentNative(t)) return false;
        Frames++;
        return true;
    }

    /// <summary>The shader's uniforms (32 bytes, same layout in WGSL and MSL).</summary>
    [StructLayout(LayoutKind.Sequential)]
    protected struct Uniforms { public float W, H, Px, Py, Time, Pad0, Pad1, Pad2; }

    protected abstract bool Attach(INativeSurfaceTarget target, out string reason);
    protected abstract void Detach();
    protected abstract bool Encode(Uniforms u);
    /// <summary>Releases the shader objects. The target itself belongs to the SurfaceSource (replaced or disposed with it); CPU
    /// frames submitted afterwards take over because they carry newer generations.</summary>
    public abstract void Dispose();
}

/// <summary>The wgpu backend: a WGSL pipeline on the renderer's device, encoded into <see cref="WgpuSurfaceTarget.TextureView"/>.</summary>
public sealed unsafe class WgpuShaderRenderer : GpuSurfaceRenderer
{
    const string Shader = """
        struct U { size: vec2<f32>, pointer: vec2<f32>, time: f32, pad0: f32, pad1: f32, pad2: f32 };
        @group(0) @binding(0) var<uniform> u: U;

        @vertex fn vs(@builtin(vertex_index) i: u32) -> @builtin(position) vec4<f32> {
            let p = vec2<f32>(f32((i << 1u) & 2u), f32(i & 2u));
            return vec4<f32>(p * 2.0 - 1.0, 0.0, 1.0);
        }

        fn band(d: f32, half: f32) -> f32 { return 1.0 - smoothstep(half - 0.75, half + 0.75, abs(d)); }

        @fragment fn fs(@builtin(position) pos: vec4<f32>) -> @location(0) vec4<f32> {
            let p = pos.xy;
            let t = u.time;
            let v = sin(p.x * 0.011 + t * 1.3) + sin(p.y * 0.015 - t * 0.9)
                  + sin((p.x + p.y) * 0.007 + t * 0.7) + sin(length(p - u.size * 0.5) * 0.018 - t * 2.0);
            let a = v * 0.785;
            var c = vec3<f32>(0.10 + 0.08 * sin(a + 3.0), 0.22 + 0.16 * sin(a + 1.2), 0.42 + 0.22 * sin(a));
            // a 64 px grid
            let gx = fract(p.x / 64.0) * 64.0;
            let gy = fract(p.y / 64.0) * 64.0;
            c = mix(c, vec3<f32>(0.55, 0.65, 0.80), 0.35 * max(select(0.0, 1.0, gx < 1.0), select(0.0, 1.0, gy < 1.0)));
            // live chart: two series scrolling with time
            let x = p.x / max(u.size.x, 1.0);
            let y1 = u.size.y * (0.5 + 0.28 * sin(x * 12.566 + t * 3.0));
            let y2 = u.size.y * (0.5 + 0.18 * sin(x * 25.13 - t * 2.0) * cos(x * 6.283 + t));
            c = mix(c, vec3<f32>(1.0, 1.0, 1.0), band(p.y - y1, 1.5));
            c = mix(c, vec3<f32>(0.30, 0.95, 0.85), band(p.y - y2, 1.5));
            // crosshair at the last pointer position (device px)
            if (u.pointer.x >= 0.0) {
                let d = abs(p - u.pointer);
                if ((d.x < 1.5 && d.y < 14.5) || (d.y < 1.5 && d.x < 14.5)) { c = vec3<f32>(1.0, 0.86, 0.0); }
            }
            return vec4<f32>(c, 1.0);
        }
        """;

    WgpuSurfaceTarget? _target;
    nint _device, _module, _bgl, _layout, _pipeline, _buffer, _bindGroup;

    internal WgpuShaderRenderer(SurfaceSource source) : base(source) { }
    public override string Name => "wgpu · WGSL";
    protected override INativeSurfaceTarget? Target => _target;
    protected override void Detach() => _target = null;

    protected override bool Attach(INativeSurfaceTarget target, out string reason)
    {
        if (target is not WgpuSurfaceTarget wt) { _target = null; reason = $"expected a wgpu target, got '{target.Backend}'"; return false; }
        _target = wt;
        if (_device != wt.Device) { ReleasePipeline(); CreatePipeline(wt.Device, wt.WgpuTextureFormat); }
        reason = "";
        return true;
    }

    protected override bool Encode(Uniforms u)
    {
        var t = _target;
        if (t is null || _pipeline == 0) return false;
        nint queue, device, view;
        try { queue = t.Queue; device = t.Device; view = t.TextureView; }
        catch (ObjectDisposedException) { return false; }
        catch (InvalidOperationException) { return false; }
        wgpuQueueWriteBuffer(queue, _buffer, 0, &u, (nuint)sizeof(Uniforms));
        var enc = wgpuDeviceCreateCommandEncoder(device, null);
        var color = new RenderPassColorAttachment
        {
            View = view, DepthSlice = C.DepthSliceUndefined, LoadOp = C.LoadOpClear, StoreOp = C.StoreOpStore,
            ClearValue = new Color { A = 1 },
        };
        var rp = new RenderPassDescriptor { Label = StringView.Null, ColorAttachmentCount = 1, ColorAttachments = &color };
        var pass = wgpuCommandEncoderBeginRenderPass(enc, &rp);
        wgpuRenderPassEncoderSetPipeline(pass, _pipeline);
        wgpuRenderPassEncoderSetBindGroup(pass, 0, _bindGroup, 0, null);
        wgpuRenderPassEncoderDraw(pass, 3, 1, 0, 0);
        wgpuRenderPassEncoderEnd(pass);
        wgpuRenderPassEncoderRelease(pass);
        var cmd = wgpuCommandEncoderFinish(enc, null);
        wgpuQueueSubmit(queue, 1, &cmd);
        wgpuCommandBufferRelease(cmd);
        wgpuCommandEncoderRelease(enc);
        return true;
    }

    void CreatePipeline(nint device, uint format)
    {
        _device = device;
        var src = Encoding.UTF8.GetBytes(Shader);
        fixed (byte* code = src)
        {
            var wgsl = new ShaderSourceWgsl { Chain = new ChainedStruct { SType = C.STypeShaderSourceWgsl }, Code = StringView.From(code, src.Length) };
            var md = new ShaderModuleDescriptor { NextInChain = &wgsl.Chain, Label = StringView.Null };
            _module = wgpuDeviceCreateShaderModule(device, &md);
        }
        var entry = new BindGroupLayoutEntry
        {
            Binding = 0, Visibility = C.ShaderStageFragment,
            Buffer = new BufferBindingLayout { Type = C.BufferBindingUniform, MinBindingSize = (ulong)sizeof(Uniforms) },
        };
        var bgld = new BindGroupLayoutDescriptor { Label = StringView.Null, EntryCount = 1, Entries = &entry };
        _bgl = wgpuDeviceCreateBindGroupLayout(device, &bgld);
        var bgl = _bgl;
        var pld = new PipelineLayoutDescriptor { Label = StringView.Null, BindGroupLayoutCount = 1, BindGroupLayouts = &bgl };
        _layout = wgpuDeviceCreatePipelineLayout(device, &pld);

        var vs = "vs"u8; var fs = "fs"u8;
        fixed (byte* v = vs) fixed (byte* f = fs)
        {
            var target = new ColorTargetState { Format = format, Blend = null, WriteMask = C.ColorWriteAll };
            var frag = new FragmentState { Module = _module, EntryPoint = StringView.From(f, fs.Length), TargetCount = 1, Targets = &target };
            var d = new RenderPipelineDescriptor
            {
                Label = StringView.Null,
                Layout = _layout,
                Vertex = new VertexState { Module = _module, EntryPoint = StringView.From(v, vs.Length) },
                Primitive = new PrimitiveState { Topology = C.TopologyTriangleList, StripIndexFormat = C.IndexFormatUndefined, FrontFace = C.FrontFaceCcw, CullMode = C.CullNone },
                Multisample = new MultisampleState { Count = 1, Mask = uint.MaxValue },
                Fragment = &frag,
            };
            _pipeline = wgpuDeviceCreateRenderPipeline(device, &d);
        }

        var bd = new BufferDescriptor { Label = StringView.Null, Usage = C.BufferUsageUniform | C.BufferUsageCopyDst, Size = (ulong)sizeof(Uniforms) };
        _buffer = wgpuDeviceCreateBuffer(device, &bd);
        var be = new BindGroupEntry { Binding = 0, Buffer = _buffer, Offset = 0, Size = (ulong)sizeof(Uniforms) };
        var bgd = new BindGroupDescriptor { Label = StringView.Null, Layout = _bgl, EntryCount = 1, Entries = &be };
        _bindGroup = wgpuDeviceCreateBindGroup(device, &bgd);
        if (_module == 0 || _pipeline == 0 || _buffer == 0 || _bindGroup == 0) throw new InvalidOperationException("wgpu objects for the surface shader could not be created");
    }

    void ReleasePipeline()
    {
        if (_bindGroup != 0) { wgpuBindGroupRelease(_bindGroup); _bindGroup = 0; }
        if (_buffer != 0) { wgpuBufferRelease(_buffer); _buffer = 0; }
        if (_pipeline != 0) { wgpuRenderPipelineRelease(_pipeline); _pipeline = 0; }
        if (_layout != 0) { wgpuPipelineLayoutRelease(_layout); _layout = 0; }
        if (_bgl != 0) { wgpuBindGroupLayoutRelease(_bgl); _bgl = 0; }
        if (_module != 0) { wgpuShaderModuleRelease(_module); _module = 0; }
        _device = 0;
    }

    public override void Dispose() { _target = null; ReleasePipeline(); }
}
