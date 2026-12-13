using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Gpx.Platform.Windows.Interop;
using static Gpx.Platform.Windows.Rendering.D3D11Device;

namespace Gpx.Platform.Windows.Rendering;

// Vertex and pixel shaders are compiled offline from gpx.wgsl. Group 0's raw instance
// buffers use t1..t9. Only one kind is active, so the path pixel shader can reuse t2.
[SupportedOSPlatform("windows")]
internal sealed unsafe class D3D11Pipeline : IDisposable
{
    internal const int Coverage = (int)PrimitiveKind.InsetShadow + 1;
    readonly nint[] _vertex = new nint[Coverage + 1], _pixel = new nint[Coverage + 1];
    readonly nint _context, _context1;
    nint _sampler, _rasterizer, _over, _add, _replace;
    nint _viewport, _offset, _fill, _fillView;
    IntSize _viewportSize;
    int _current = -1;
    int _vertexStart = -1, _instanceStart = -1;

    internal D3D11Pipeline(D3D11Device gpu)
    {
        _context = gpu.Context;
        _context1 = gpu.Context1;
        nint device = gpu.Device;
        try
        {
            using var stream = typeof(D3D11Pipeline).Assembly.GetManifestResourceStream("Gpx.Platform.Windows.gpx.dxbc")
                ?? throw new InvalidDataException("D3D11 shaders are missing");
            using var reader = new BinaryReader(stream);
            stream.Position = 32; // SHA-256 of gpx.wgsl, verified against the source in tests
            for (int i = 0; i < _vertex.Length; i++)
            {
                _vertex[i] = CreateShader(device, reader, vertex: true);
                _pixel[i] = CreateShader(device, reader, vertex: false);
            }
            if (stream.Position != stream.Length) throw new InvalidDataException("Unexpected D3D11 shader count");
            _viewport = Buffer(device, 16, constant: true);
            _offset = Buffer(device, 16, constant: true);
            _over = Blend(device, enabled: true, additive: false);
            _add = Blend(device, enabled: true, additive: true);
            _replace = Blend(device, enabled: false, additive: false);
            _fill = Buffer(device, (uint)sizeof(Quad), constant: false);
            uint* fillDesc = stackalloc uint[6] { 39, 11, 0, (uint)sizeof(Quad) / 4, 1, 0 };
            fixed (nint* fv = &_fillView)
                Check(((delegate* unmanaged[Stdcall]<nint, nint, uint*, nint*, int>)
                    Slot(device, Vt.ID3D11Device.CreateShaderResourceView))(device, _fill, fillDesc, fv),
                    "CreateShaderResourceView (fill)");
            // Solid, no cull, depth clip, scissor and multisample enabled.
            var raster = new RasterizerDesc { FillMode = 3, CullMode = 1, DepthClip = 1, Scissor = 1, Multisample = 1 };
            fixed (nint* state = &_rasterizer)
                Check(((delegate* unmanaged[Stdcall]<nint, RasterizerDesc*, nint*, int>)Slot(device, Vt.ID3D11Device.CreateRasterizerState))
                    (device, &raster, state), "CreateRasterizerState");
            var sampler = new SamplerDesc { Filter = 0x15, U = 3, V = 3, W = 3, Anisotropy = 1, Comparison = 1 };
            fixed (nint* state = &_sampler)
                Check(((delegate* unmanaged[Stdcall]<nint, SamplerDesc*, nint*, int>)Slot(device, Vt.ID3D11Device.CreateSamplerState))
                    (device, &sampler, state), "CreateSamplerState");
            RestoreContextState();
        }
        catch { Dispose(); throw; }
    }

    internal void RestoreContextState()
    {
        nint* constants = stackalloc nint[2] { _viewport, _offset };
        ((delegate* unmanaged[Stdcall]<nint, uint, uint, nint*, void>)Slot(_context, Vt.ID3D11DeviceContext.VSSetConstantBuffers))
            (_context, 0, 2, constants);
        nint filter = _sampler;
        ((delegate* unmanaged[Stdcall]<nint, uint, uint, nint*, void>)Slot(_context, Vt.ID3D11DeviceContext.PSSetSamplers))
            (_context, 1, 1, &filter);
        ((delegate* unmanaged[Stdcall]<nint, nint, void>)Slot(_context, Vt.ID3D11DeviceContext.RSSetState))(_context, _rasterizer);
        ((delegate* unmanaged[Stdcall]<nint, nint, void>)Slot(_context, Vt.ID3D11DeviceContext.IASetInputLayout))(_context, 0);
        _viewportSize = default;
        _vertexStart = _instanceStart = -1;
        _current = -1;
    }

    static nint CreateShader(nint device, BinaryReader reader, bool vertex)
    {
        int length = reader.ReadInt32();
        var bytes = reader.ReadBytes(length);
        if (bytes.Length != length || !bytes.AsSpan().StartsWith("DXBC"u8)) throw new InvalidDataException("Invalid D3D11 shader");
        nint shader = 0;
        fixed (byte* code = bytes)
            Check(((delegate* unmanaged[Stdcall]<nint, byte*, nuint, nint, nint*, int>)
                Slot(device, vertex ? Vt.ID3D11Device.CreateVertexShader : Vt.ID3D11Device.CreatePixelShader))
                (device, code, (nuint)length, 0, &shader), vertex ? "CreateVertexShader" : "CreatePixelShader");
        return shader;
    }

    static nint Blend(nint device, bool enabled, bool additive)
    {
        // Premultiplied over (ONE, INV_SRC_ALPHA), additive winding counts (ONE, ONE), or unblended replace.
        uint dst = additive ? 2u : 6u;
        var desc = new BlendDesc { Enabled = enabled ? 1u : 0u, Src = 2, Dest = dst, Op = 1, SrcAlpha = 2, DestAlpha = dst, AlphaOp = 1, WriteMask = 15 };
        nint result = 0;
        Check(((delegate* unmanaged[Stdcall]<nint, BlendDesc*, nint*, int>)Slot(device, Vt.ID3D11Device.CreateBlendState))
            (device, &desc, &result), "CreateBlendState");
        return result;
    }

    internal static nint Buffer(nint device, uint bytes, bool constant)
    {
        // D3D11_USAGE_DEFAULT. A raw SRV requires BUFFER_ALLOW_RAW_VIEWS.
        var desc = new BufferDesc { Bytes = bytes, Bind = constant ? 4u : 8u, Misc = constant ? 0u : 0x20u };
        nint result = 0;
        Check(((delegate* unmanaged[Stdcall]<nint, BufferDesc*, nint, nint*, int>)Slot(device, Vt.ID3D11Device.CreateBuffer))
            (device, &desc, 0, &result), "CreateBuffer");
        return result;
    }

    internal void Begin(nint target, IntSize size, Rgba color, bool coverage, IntBounds? scissor = null)
    {
        // The coverage SRV must be unbound before it can become the next render target.
        BindTexture(2, 0);
        ((delegate* unmanaged[Stdcall]<nint, uint, nint*, nint, void>)Slot(_context, Vt.ID3D11DeviceContext.OMSetRenderTargets))
            (_context, 1, &target, 0);
        ((delegate* unmanaged[Stdcall]<nint, nint, float*, uint, void>)Slot(_context, Vt.ID3D11DeviceContext.OMSetBlendState))
            (_context, coverage ? _add : _over, null, uint.MaxValue);
        ((delegate* unmanaged[Stdcall]<nint, uint, void>)Slot(_context, Vt.ID3D11DeviceContext.IASetPrimitiveTopology))
            (_context, coverage ? 4u : 5u); // triangles or strip
        float* viewport = stackalloc float[6] { 0, 0, size.Width, size.Height, 0, 1 };
        ((delegate* unmanaged[Stdcall]<nint, uint, float*, void>)Slot(_context, Vt.ID3D11DeviceContext.RSSetViewports))
            (_context, 1, viewport);
        if (size != _viewportSize)
        {
            float* globals = stackalloc float[4] { size.Width, size.Height, 0, 0 };
            Update(_viewport, globals);
            _viewportSize = size;
        }
        float a = Math.Clamp(color.A, 0, 1);
        if (scissor is { } rect)
        {
            Scissor(rect.X, rect.Y, rect.Width, rect.Height);
            if (a > 0f)
            {
                // Replace-blend quad avoids ID3D11DeviceContext1.ClearView's driver state save/restore on non-transparent clears.
                var whole = new Bounds(rect.X, rect.Y, rect.Width, rect.Height);
                var q = new Quad { Bounds = whole, ContentMask = whole, Background = Background.Solid(color with { A = a }) };
                Update(_fill, &q);
                ((delegate* unmanaged[Stdcall]<nint, nint, float*, uint, void>)Slot(_context, Vt.ID3D11DeviceContext.OMSetBlendState))
                    (_context, _replace, null, uint.MaxValue);
                _current = -1;
                Draw((int)PrimitiveKind.Quad, _fillView, 0, 1, 0, 4);
                ((delegate* unmanaged[Stdcall]<nint, nint, float*, uint, void>)Slot(_context, Vt.ID3D11DeviceContext.OMSetBlendState))
                    (_context, _over, null, uint.MaxValue);
            }
            else
            {
                float* clear = stackalloc float[4] { 0, 0, 0, 0 };
                int* clearRect = stackalloc int[4] { rect.X, rect.Y, rect.X + rect.Width, rect.Y + rect.Height };
                ((delegate* unmanaged[Stdcall]<nint, nint, float*, int*, uint, void>)Slot(_context1, Vt.ID3D11DeviceContext1.ClearView))
                    (_context1, target, clear, clearRect, 1);
            }
        }
        else
        {
            Scissor(0, 0, size.Width, size.Height);
            float* clear = stackalloc float[4] { color.R * a, color.G * a, color.B * a, a };
            ((delegate* unmanaged[Stdcall]<nint, nint, float*, void>)Slot(_context, Vt.ID3D11DeviceContext.ClearRenderTargetView))
                (_context, target, clear);
        }
        _current = -1;
    }

    void Update(nint buffer, void* data) =>
        ((delegate* unmanaged[Stdcall]<nint, nint, uint, nint, void*, uint, uint, void>)
            Slot(_context, Vt.ID3D11DeviceContext.UpdateSubresource))(_context, buffer, 0, 0, data, 0, 0);

    internal void Scissor(int x, int y, int width, int height)
    {
        int* rect = stackalloc int[4] { x, y, x + width, y + height };
        ((delegate* unmanaged[Stdcall]<nint, uint, int*, void>)Slot(_context, Vt.ID3D11DeviceContext.RSSetScissorRects))(_context, 1, rect);
    }

    internal void BindTexture(uint slot, nint view) =>
        ((delegate* unmanaged[Stdcall]<nint, uint, uint, nint*, void>)Slot(_context, Vt.ID3D11DeviceContext.PSSetShaderResources))
            (_context, slot, 1, &view);

    internal void BindVertex(uint slot, nint view) =>
        ((delegate* unmanaged[Stdcall]<nint, uint, uint, nint*, void>)Slot(_context, Vt.ID3D11DeviceContext.VSSetShaderResources))
            (_context, slot, 1, &view);

    internal void Draw(int kind, nint instances, int start, int count, int firstVertex = 0, int vertices = 4)
    {
        if (_current != kind)
        {
            ((delegate* unmanaged[Stdcall]<nint, nint, nint, uint, void>)Slot(_context, Vt.ID3D11DeviceContext.VSSetShader))
                (_context, _vertex[kind], 0, 0);
            ((delegate* unmanaged[Stdcall]<nint, nint, nint, uint, void>)Slot(_context, Vt.ID3D11DeviceContext.PSSetShader))
                (_context, _pixel[kind], 0, 0);
            uint slot = (uint)(kind == Coverage ? (int)PrimitiveKind.Path : kind) + 1;
            BindVertex(slot, instances);
            if (kind != Coverage) BindTexture(slot, instances);
            _current = kind;
        }
        // D3D's system IDs start at zero. SPIRV-Cross adds these offsets to match WGSL.
        if (start != _instanceStart || firstVertex != _vertexStart)
        {
            int* offsets = stackalloc int[4] { firstVertex, start, 0, 0 };
            Update(_offset, offsets);
            _instanceStart = start;
            _vertexStart = firstVertex;
        }
        ((delegate* unmanaged[Stdcall]<nint, uint, uint, uint, uint, void>)Slot(_context, Vt.ID3D11DeviceContext.DrawInstanced))
            (_context, (uint)vertices, (uint)count, 0, 0);
    }

    public void Dispose()
    {
        Release(ref _sampler); Release(ref _rasterizer);
        Release(ref _over); Release(ref _add); Release(ref _replace);
        Release(ref _viewport); Release(ref _offset); Release(ref _fillView); Release(ref _fill);
        for (int i = 0; i < _vertex.Length; i++) { Release(ref _vertex[i]); Release(ref _pixel[i]); }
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
    struct SamplerDesc
    {
        public uint Filter, U, V, W;
        public float Bias;
        public uint Anisotropy, Comparison;
        public fixed float Border[4];
        public float MinLod, MaxLod;
    }
    [StructLayout(LayoutKind.Sequential)]
    struct BlendDesc
    {
        public uint AlphaToCoverage, Independent;
        public uint Enabled, Src, Dest, Op, SrcAlpha, DestAlpha, AlphaOp, WriteMask;
        public fixed uint OtherTargets[7 * 8];
    }
}
