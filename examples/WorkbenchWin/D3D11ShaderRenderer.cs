using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text;
using Gpx;
using Gpx.Platform.Windows;

namespace WorkbenchExample;

/// <summary>HLSL version of the Workbench live-surface shader, encoded directly on
/// <see cref="D3D11SurfaceTarget.Context"/> into <see cref="D3D11SurfaceTarget.RenderTargetView"/>.</summary>
[SupportedOSPlatform("windows")]
public sealed unsafe class D3D11ShaderRenderer : GpuSurfaceRenderer
{
    const string Shader = """
        cbuffer U : register(b0) { float2 size; float2 pointer; float time; float pad0; float pad1; float pad2; };

        float4 vs(uint i : SV_VertexID) : SV_Position {
            float2 p = float2((float)((i << 1) & 2u), (float)(i & 2u));
            return float4(p * 2.0 - 1.0, 0.0, 1.0);
        }

        static float band(float d, float h) { return 1.0 - smoothstep(h - 0.75, h + 0.75, abs(d)); }

        float4 fs(float4 pos : SV_Position) : SV_Target {
            float2 p = pos.xy;
            float t = time;
            float v = sin(p.x * 0.011 + t * 1.3) + sin(p.y * 0.015 - t * 0.9)
                    + sin((p.x + p.y) * 0.007 + t * 0.7) + sin(length(p - size * 0.5) * 0.018 - t * 2.0);
            float a = v * 0.785;
            float3 c = float3(0.10 + 0.08 * sin(a + 3.0), 0.22 + 0.16 * sin(a + 1.2), 0.42 + 0.22 * sin(a));
            float gx = frac(p.x / 64.0) * 64.0;
            float gy = frac(p.y / 64.0) * 64.0;
            c = lerp(c, float3(0.55, 0.65, 0.80), 0.35 * ((gx < 1.0 || gy < 1.0) ? 1.0 : 0.0));
            float x = p.x / max(size.x, 1.0);
            float y1 = size.y * (0.5 + 0.28 * sin(x * 12.566 + t * 3.0));
            float y2 = size.y * (0.5 + 0.18 * sin(x * 25.13 - t * 2.0) * cos(x * 6.283 + t));
            c = lerp(c, float3(1.0, 1.0, 1.0), band(p.y - y1, 1.5));
            c = lerp(c, float3(0.30, 0.95, 0.85), band(p.y - y2, 1.5));
            if (pointer.x >= 0.0) {
                float2 d = abs(p - pointer);
                if ((d.x < 1.5 && d.y < 14.5) || (d.y < 1.5 && d.x < 14.5)) { c = float3(1.0, 0.86, 0.0); }
            }
            return float4(c, 1.0);
        }
        """;

    static readonly Lazy<nint> s_d3dCompile = new(LoadD3DCompile);

    D3D11SurfaceTarget? _target;
    nint _device, _vs, _ps, _cbuffer, _raster, _blend;

    internal D3D11ShaderRenderer(SurfaceSource source) : base(source) { }
    public override string Name => "d3d11 · HLSL";
    protected override INativeSurfaceTarget? Target => _target;
    protected override void Detach() => _target = null;

    protected override bool Attach(INativeSurfaceTarget target, out string reason)
    {
        if (target is not D3D11SurfaceTarget dt) { _target = null; reason = $"expected a D3D11 target, got '{target.Backend}'"; return false; }
        nint dev;
        try { dev = dt.Device; }
        catch (Exception e) { _target = null; reason = e.Message; return false; }
        _target = dt;
        if (_device != dev)
        {
            ReleasePipeline();
            if (!CreatePipeline(dev, out reason)) { _target = null; return false; }
        }
        reason = "";
        return true;
    }

    static nint LoadD3DCompile()
    {
        string system = Environment.SystemDirectory;
        if (Path.IsPathFullyQualified(system) && NativeLibrary.TryLoad(Path.Combine(system, "d3dcompiler_47.dll"), out var lib)
            && NativeLibrary.TryGetExport(lib, "D3DCompile", out var fn))
            return fn;
        return NativeLibrary.TryLoad("d3dcompiler_47.dll", out var lib2) && NativeLibrary.TryGetExport(lib2, "D3DCompile", out var fn2)
            ? fn2 : 0;
    }

    bool CreatePipeline(nint device, out string reason)
    {
        nint compile = s_d3dCompile.Value;
        if (compile == 0) { reason = "d3dcompiler_47.dll is unavailable"; return false; }

        nint vsBlob = 0, psBlob = 0;
        try
        {
            if (!Compile(compile, "vs", "vs_5_0", out vsBlob, out reason)) return false;
            if (!Compile(compile, "fs", "ps_5_0", out psBlob, out reason)) return false;

            byte* vsPtr = ((delegate* unmanaged[Stdcall]<nint, byte*>)Slot(vsBlob, 3))(vsBlob);
            nuint vsLen = ((delegate* unmanaged[Stdcall]<nint, nuint>)Slot(vsBlob, 4))(vsBlob);
            byte* psPtr = ((delegate* unmanaged[Stdcall]<nint, byte*>)Slot(psBlob, 3))(psBlob);
            nuint psLen = ((delegate* unmanaged[Stdcall]<nint, nuint>)Slot(psBlob, 4))(psBlob);

            fixed (nint* vs = &_vs, ps = &_ps, cb = &_cbuffer, rs = &_raster, bs = &_blend)
            {
                if (((delegate* unmanaged[Stdcall]<nint, byte*, nuint, nint, nint*, int>)Slot(device, 12))(device, vsPtr, vsLen, 0, vs) < 0)
                    { reason = "CreateVertexShader failed"; return false; }
                if (((delegate* unmanaged[Stdcall]<nint, byte*, nuint, nint, nint*, int>)Slot(device, 15))(device, psPtr, psLen, 0, ps) < 0)
                    { reason = "CreatePixelShader failed"; return false; }
                var bd = new BufferDesc { Bytes = (uint)sizeof(Uniforms), Bind = 4 /* CONSTANT_BUFFER */ };
                if (((delegate* unmanaged[Stdcall]<nint, BufferDesc*, nint, nint*, int>)Slot(device, 3))(device, &bd, 0, cb) < 0)
                    { reason = "CreateBuffer (Uniforms) failed"; return false; }
                var rd = new RasterizerDesc { FillMode = 3, CullMode = 1, DepthClip = 1 };
                if (((delegate* unmanaged[Stdcall]<nint, RasterizerDesc*, nint*, int>)Slot(device, 22))(device, &rd, rs) < 0)
                    { reason = "CreateRasterizerState failed"; return false; }
                var bld = new BlendDesc { WriteMask = 15 };
                if (((delegate* unmanaged[Stdcall]<nint, BlendDesc*, nint*, int>)Slot(device, 20))(device, &bld, bs) < 0)
                    { reason = "CreateBlendState failed"; return false; }
            }
            _device = device;
            reason = "";
            return true;
        }
        finally
        {
            Release(ref psBlob);
            Release(ref vsBlob);
        }
    }

    static bool Compile(nint compileFn, string entry, string target, out nint blob, out string reason)
    {
        blob = 0;
        var src = Encoding.UTF8.GetBytes(Shader);
        var entryBytes = Encoding.ASCII.GetBytes(entry + "\0");
        var targetBytes = Encoding.ASCII.GetBytes(target + "\0");
        nint errBlob = 0;
        try
        {
            fixed (byte* pSrc = src, pEntry = entryBytes, pTarget = targetBytes)
            fixed (nint* pBlob = &blob)
            {
                int hr = ((delegate* unmanaged[Stdcall]<byte*, nuint, byte*, nint, nint, byte*, byte*, uint, uint, nint*, nint*, int>)compileFn)
                    (pSrc, (nuint)src.Length, null, 0, 0, pEntry, pTarget, 1u << 15 /* OPTIMIZATION_LEVEL3 */, 0, pBlob, &errBlob);
                if (hr < 0)
                {
                    string msg = $"0x{hr:X8}";
                    if (errBlob != 0)
                    {
                        byte* ep = ((delegate* unmanaged[Stdcall]<nint, byte*>)Slot(errBlob, 3))(errBlob);
                        nuint el = ((delegate* unmanaged[Stdcall]<nint, nuint>)Slot(errBlob, 4))(errBlob);
                        if (ep != null && el > 0) msg = Encoding.UTF8.GetString(ep, (int)Math.Min(el, 512)).Trim();
                    }
                    reason = $"HLSL {entry} ({target}) compile failed: {msg}";
                    return false;
                }
            }
            reason = "";
            return true;
        }
        finally { Release(ref errBlob); }
    }

    protected override bool Encode(Uniforms u)
    {
        var t = _target;
        if (t is null || _vs == 0 || _ps == 0) return false;
        nint ctx, rtv;
        try { ctx = t.Context; rtv = t.RenderTargetView; }
        catch (ObjectDisposedException) { return false; }
        catch (InvalidOperationException) { return false; }

        ((delegate* unmanaged[Stdcall]<nint, nint, uint, nint, void*, uint, uint, void>)Slot(ctx, 48))(ctx, _cbuffer, 0, 0, &u, 0, 0);
        ((delegate* unmanaged[Stdcall]<nint, uint, nint*, nint, void>)Slot(ctx, 33))(ctx, 1, &rtv, 0);
        ((delegate* unmanaged[Stdcall]<nint, nint, float*, uint, void>)Slot(ctx, 35))(ctx, _blend, null, uint.MaxValue);
        ((delegate* unmanaged[Stdcall]<nint, nint, void>)Slot(ctx, 43))(ctx, _raster);
        float* vp = stackalloc float[6] { 0, 0, t.Size.Width, t.Size.Height, 0, 1 };
        ((delegate* unmanaged[Stdcall]<nint, uint, float*, void>)Slot(ctx, 44))(ctx, 1, vp);
        ((delegate* unmanaged[Stdcall]<nint, nint, void>)Slot(ctx, 17))(ctx, 0); // IASetInputLayout(null)
        ((delegate* unmanaged[Stdcall]<nint, uint, void>)Slot(ctx, 24))(ctx, 4); // TRIANGLELIST
        ((delegate* unmanaged[Stdcall]<nint, nint, nint, uint, void>)Slot(ctx, 11))(ctx, _vs, 0, 0);
        ((delegate* unmanaged[Stdcall]<nint, nint, nint, uint, void>)Slot(ctx, 9))(ctx, _ps, 0, 0);
        nint cb = _cbuffer;
        ((delegate* unmanaged[Stdcall]<nint, uint, uint, nint*, void>)Slot(ctx, 16))(ctx, 0, 1, &cb); // PSSetConstantBuffers
        ((delegate* unmanaged[Stdcall]<nint, uint, uint, void>)Slot(ctx, 13))(ctx, 3, 0); // Draw(3, 0)
        ((delegate* unmanaged[Stdcall]<nint, uint, nint*, nint, void>)Slot(ctx, 33))(ctx, 0, null, 0); // unbind RTV
        return true;
    }

    void ReleasePipeline()
    {
        Release(ref _blend);
        Release(ref _raster);
        Release(ref _cbuffer);
        Release(ref _ps);
        Release(ref _vs);
        _device = 0;
    }

    public override void Dispose() { _target = null; ReleasePipeline(); }

    static nint Slot(nint p, int index) => (*(nint**)p)[index];
    static void Release(ref nint p)
    {
        if (p == 0) return;
        ((delegate* unmanaged[Stdcall]<nint, uint>)Slot(p, 2))(p);
        p = 0;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct BufferDesc { public uint Bytes, Usage, Bind, Cpu, Misc, Stride; }
    [StructLayout(LayoutKind.Sequential)]
    struct RasterizerDesc
    {
        public uint FillMode, CullMode, CounterClockwise, DepthBias;
        public float DepthBiasClamp, SlopeScaledDepthBias;
        public uint DepthClip, Scissor, Multisample, AntialiasedLine;
    }
    [StructLayout(LayoutKind.Sequential)]
    struct BlendDesc
    {
        public uint AlphaToCoverage, Independent;
        public uint Enabled, Src, Dest, Op, SrcAlpha, DestAlpha, AlphaOp, WriteMask;
        public fixed uint OtherTargets[7 * 8];
    }
}
