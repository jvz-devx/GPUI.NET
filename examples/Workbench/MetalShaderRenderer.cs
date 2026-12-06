using System.Runtime.InteropServices;
using System.Text;
using Gpx;
using Gpx.Platform.Mac;

namespace WorkbenchExample;

/// <summary>
/// The Metal backend of the GPU surface mode: the same picture as the WGSL shader, written in MSL, compiled at startup with
/// <c>-[MTLDevice newLibraryWithSource:options:error:]</c> and encoded into <see cref="MetalSurfaceTarget.Texture"/> with command
/// buffers from <see cref="MetalSurfaceTarget.Queue"/> (the renderer's queue, as the target's contract asks). Gpx has no public
/// Objective-C helper, so this file calls the Objective-C runtime directly (objc_msgSend with one declaration per signature, AOT-safe).
/// </summary>
public sealed unsafe class MetalShaderRenderer : GpuSurfaceRenderer
{
    const string Shader = """
        #include <metal_stdlib>
        using namespace metal;
        struct U { float2 size; float2 pointer; float time; float pad0; float pad1; float pad2; };
        struct VOut { float4 pos [[position]]; };

        vertex VOut vs(uint i [[vertex_id]]) {
            float2 p = float2(float((i << 1) & 2u), float(i & 2u));
            VOut o; o.pos = float4(p * 2.0 - 1.0, 0.0, 1.0); return o;
        }

        static float band(float d, float h) { return 1.0 - smoothstep(h - 0.75, h + 0.75, abs(d)); }

        fragment float4 fs(VOut in [[stage_in]], constant U& u [[buffer(0)]]) {
            float2 p = in.pos.xy;
            float t = u.time;
            float v = sin(p.x * 0.011 + t * 1.3) + sin(p.y * 0.015 - t * 0.9)
                    + sin((p.x + p.y) * 0.007 + t * 0.7) + sin(length(p - u.size * 0.5) * 0.018 - t * 2.0);
            float a = v * 0.785;
            float3 c = float3(0.10 + 0.08 * sin(a + 3.0), 0.22 + 0.16 * sin(a + 1.2), 0.42 + 0.22 * sin(a));
            float gx = fract(p.x / 64.0) * 64.0;
            float gy = fract(p.y / 64.0) * 64.0;
            c = mix(c, float3(0.55, 0.65, 0.80), 0.35 * ((gx < 1.0 || gy < 1.0) ? 1.0 : 0.0));
            float x = p.x / max(u.size.x, 1.0);
            float y1 = u.size.y * (0.5 + 0.28 * sin(x * 12.566 + t * 3.0));
            float y2 = u.size.y * (0.5 + 0.18 * sin(x * 25.13 - t * 2.0) * cos(x * 6.283 + t));
            c = mix(c, float3(1.0, 1.0, 1.0), band(p.y - y1, 1.5));
            c = mix(c, float3(0.30, 0.95, 0.85), band(p.y - y2, 1.5));
            if (u.pointer.x >= 0.0) {
                float2 d = abs(p - u.pointer);
                if ((d.x < 1.5 && d.y < 14.5) || (d.y < 1.5 && d.x < 14.5)) { c = float3(1.0, 0.86, 0.0); }
            }
            return float4(c, 1.0);
        }
        """;

    MetalSurfaceTarget? _target;
    nint _device, _pipeline;

    internal MetalShaderRenderer(SurfaceSource source) : base(source) { }
    public override string Name => "metal · MSL";
    protected override INativeSurfaceTarget? Target => _target;
    protected override void Detach() => _target = null;

    protected override bool Attach(INativeSurfaceTarget target, out string reason)
    {
        if (target is not MetalSurfaceTarget mt) { _target = null; reason = $"expected a Metal target, got '{target.Backend}'"; return false; }
        if (mt.PixelFormat != 70) { _target = null; reason = $"unexpected MTLPixelFormat {mt.PixelFormat}"; return false; }
        _target = mt;
        if (_device != mt.Device)
        {
            Release();
            if (!CreatePipeline(mt.Device, mt.PixelFormat, out reason)) { _target = null; return false; }
        }
        reason = "";
        return true;
    }

    bool CreatePipeline(nint device, int pixelFormat, out string reason)
    {
        var pool = ObjC.objc_autoreleasePoolPush();
        try
        {
            nint err = 0;
            var lib = ObjC.Send(device, ObjC.Sel("newLibraryWithSource:options:error:"), ObjC.String(Shader), 0, &err);
            if (lib == 0) { reason = "MSL compile failed: " + ObjC.ErrorText(err); return false; }
            var vs = ObjC.Send(lib, ObjC.Sel("newFunctionWithName:"), ObjC.String("vs"));
            var fs = ObjC.Send(lib, ObjC.Sel("newFunctionWithName:"), ObjC.String("fs"));
            var desc = ObjC.Send(ObjC.Send(ObjC.Class("MTLRenderPipelineDescriptor"), ObjC.Sel("alloc")), ObjC.Sel("init"));
            ObjC.SendVoid(desc, ObjC.Sel("setVertexFunction:"), vs);
            ObjC.SendVoid(desc, ObjC.Sel("setFragmentFunction:"), fs);
            var att = ObjC.Send(ObjC.Send(desc, ObjC.Sel("colorAttachments")), ObjC.Sel("objectAtIndexedSubscript:"), (nuint)0);
            ObjC.SendVoid(att, ObjC.Sel("setPixelFormat:"), (nuint)pixelFormat);
            err = 0;
            _pipeline = ObjC.Send(device, ObjC.Sel("newRenderPipelineStateWithDescriptor:error:"), desc, &err);
            foreach (var o in new[] { desc, fs, vs, lib }) if (o != 0) ObjC.SendVoid(o, ObjC.Sel("release"));
            if (_pipeline == 0) { reason = "Metal pipeline failed: " + ObjC.ErrorText(err); return false; }
            _device = device;
            reason = "";
            return true;
        }
        finally { ObjC.objc_autoreleasePoolPop(pool); }
    }

    protected override bool Encode(Uniforms u)
    {
        var t = _target;
        if (t is null || _pipeline == 0) return false;
        var pool = ObjC.objc_autoreleasePoolPush();
        try
        {
            var cb = ObjC.Send(t.Queue, ObjC.Sel("commandBuffer"));
            if (cb == 0) return false;
            var rpd = ObjC.Send(ObjC.Class("MTLRenderPassDescriptor"), ObjC.Sel("renderPassDescriptor"));
            var ca = ObjC.Send(ObjC.Send(rpd, ObjC.Sel("colorAttachments")), ObjC.Sel("objectAtIndexedSubscript:"), (nuint)0);
            ObjC.SendVoid(ca, ObjC.Sel("setTexture:"), t.Texture);
            ObjC.SendVoid(ca, ObjC.Sel("setLoadAction:"), (nuint)0);    // MTLLoadActionDontCare: the triangle covers every pixel
            ObjC.SendVoid(ca, ObjC.Sel("setStoreAction:"), (nuint)1);   // MTLStoreActionStore
            var enc = ObjC.Send(cb, ObjC.Sel("renderCommandEncoderWithDescriptor:"), rpd);
            ObjC.SendVoid(enc, ObjC.Sel("setRenderPipelineState:"), _pipeline);
            ObjC.SendBytes(enc, ObjC.Sel("setFragmentBytes:length:atIndex:"), &u, (nuint)sizeof(Uniforms), 0);
            ObjC.SendDraw(enc, ObjC.Sel("drawPrimitives:vertexStart:vertexCount:"), 3 /* MTLPrimitiveTypeTriangle */, 0, 3);
            ObjC.SendVoid(enc, ObjC.Sel("endEncoding"));
            ObjC.SendVoid(cb, ObjC.Sel("commit"));
            return true;
        }
        finally { ObjC.objc_autoreleasePoolPop(pool); }
    }

    void Release()
    {
        if (_pipeline != 0) { ObjC.SendVoid(_pipeline, ObjC.Sel("release")); _pipeline = 0; }
        _device = 0;
    }

    public override void Dispose() { _target = null; Release(); }
}

/// <summary>The few Objective-C runtime calls <see cref="MetalShaderRenderer"/> needs (libobjc, one objc_msgSend declaration per signature).</summary>
internal static unsafe partial class ObjC
{
    const string Lib = "/usr/lib/libobjc.A.dylib";
    [LibraryImport(Lib)] public static partial nint objc_getClass(byte* name);
    [LibraryImport(Lib)] public static partial nint sel_registerName(byte* name);
    [LibraryImport(Lib)] public static partial nint objc_autoreleasePoolPush();
    [LibraryImport(Lib)] public static partial void objc_autoreleasePoolPop(nint pool);
    [LibraryImport(Lib, EntryPoint = "objc_msgSend")] public static partial nint Send(nint self, nint sel);
    [LibraryImport(Lib, EntryPoint = "objc_msgSend")] public static partial nint Send(nint self, nint sel, nint a);
    [LibraryImport(Lib, EntryPoint = "objc_msgSend")] public static partial nint Send(nint self, nint sel, nuint a);
    [LibraryImport(Lib, EntryPoint = "objc_msgSend")] public static partial nint Send(nint self, nint sel, nint a, nint* error);
    [LibraryImport(Lib, EntryPoint = "objc_msgSend")] public static partial nint Send(nint self, nint sel, nint a, nint b, nint* error);
    [LibraryImport(Lib, EntryPoint = "objc_msgSend")] public static partial nint Send(nint self, nint sel, byte* a);
    [LibraryImport(Lib, EntryPoint = "objc_msgSend")] public static partial void SendVoid(nint self, nint sel);
    [LibraryImport(Lib, EntryPoint = "objc_msgSend")] public static partial void SendVoid(nint self, nint sel, nint a);
    [LibraryImport(Lib, EntryPoint = "objc_msgSend")] public static partial void SendVoid(nint self, nint sel, nuint a);
    [LibraryImport(Lib, EntryPoint = "objc_msgSend")] public static partial void SendBytes(nint self, nint sel, void* bytes, nuint length, nuint index);
    [LibraryImport(Lib, EntryPoint = "objc_msgSend")] public static partial void SendDraw(nint self, nint sel, nuint type, nuint start, nuint count);
    [LibraryImport(Lib, EntryPoint = "objc_msgSend")] public static partial byte* SendUtf8(nint self, nint sel);

    static readonly Dictionary<string, nint> s_sels = [];
    public static nint Sel(string name)
    {
        if (s_sels.TryGetValue(name, out var s)) return s;
        var b = Encoding.UTF8.GetBytes(name + "\0");
        fixed (byte* p = b) s = sel_registerName(p);
        return s_sels[name] = s;
    }
    public static nint Class(string name)
    {
        var b = Encoding.UTF8.GetBytes(name + "\0");
        fixed (byte* p = b) return objc_getClass(p);
    }
    /// <summary>An autoreleased NSString (call inside an autorelease pool).</summary>
    public static nint String(string s)
    {
        var b = Encoding.UTF8.GetBytes(s + "\0");
        fixed (byte* p = b) return Send(Class("NSString"), Sel("stringWithUTF8String:"), p);
    }
    public static string ErrorText(nint nsError)
    {
        if (nsError == 0) return "no NSError";
        var d = Send(nsError, Sel("localizedDescription"));
        var u = d == 0 ? null : SendUtf8(d, Sel("UTF8String"));
        return u == null ? "unknown error" : Marshal.PtrToStringUTF8((nint)u) ?? "unknown error";
    }
}
