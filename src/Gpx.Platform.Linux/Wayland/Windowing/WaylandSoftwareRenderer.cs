using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
using System.Runtime.Versioning;
using Gpx.Rendering;
using Gpx.Platform.Linux.Interop;
using Gpx.Platform.Linux.Wayland.Core;
using Gpx.Platform.Linux.Wayland.Interop;
using static Gpx.Platform.Linux.Wayland.Interop.WlArgument;

namespace Gpx.Platform.Linux.Wayland.Windowing;

internal static class WaylandPixels
{
    internal static void Pack(ReadOnlySpan<byte> rgba, Span<uint> destination, bool opaque)
    {
        if (rgba.Length != (long)destination.Length * 4) throw new ArgumentException("RGBA and buffer sizes differ.");
        int i = 0;
        // The shuffles write bytes and the scalar loop native words; they agree only on little-endian hosts.
        if (Vector128.IsHardwareAccelerated && BitConverter.IsLittleEndian)
        {
            // Four pixels per step into bytes B, G, R, A. Index 0x80 is out of range, so Shuffle writes 0 there.
            ref byte src = ref MemoryMarshal.GetReference(rgba);
            ref uint dst = ref MemoryMarshal.GetReference(destination);
            var alphaLanes = Vector128.Create(0xFF000000u).AsByte();
            int last = destination.Length - 4;
            if (opaque)
            {
                var bgr = Vector128.Create((byte)2, 1, 0, 0x80, 6, 5, 4, 0x80, 10, 9, 8, 0x80, 14, 13, 12, 0x80);
                for (; i <= last; i += 4)
                    (Vector128.Shuffle(Vector128.LoadUnsafe(ref src, (nuint)i * 4), bgr) | alphaLanes).AsUInt32().StoreUnsafe(ref dst, (nuint)i);
            }
            else
            {
                // Color lanes multiply by alpha and the alpha lane by 255. With t = c * a + 128, (t + (t >> 8)) >> 8 equals
                // (c * a + 127) / 255 for every pair of bytes, and no step leaves 16 bits.
                var bgra = Vector128.Create((byte)2, 1, 0, 3, 6, 5, 4, 7, 10, 9, 8, 11, 14, 13, 12, 15);
                var alpha = Vector128.Create((byte)3, 3, 3, 0x80, 7, 7, 7, 0x80, 11, 11, 11, 0x80, 15, 15, 15, 0x80);
                var half = Vector128.Create((ushort)128);
                for (; i <= last; i += 4)
                {
                    var v = Vector128.LoadUnsafe(ref src, (nuint)i * 4);
                    var c = Vector128.Shuffle(v, bgra);
                    var a = Vector128.Shuffle(v, alpha) | alphaLanes;
                    var lo = Vector128.WidenLower(c) * Vector128.WidenLower(a) + half;
                    var hi = Vector128.WidenUpper(c) * Vector128.WidenUpper(a) + half;
                    lo = Vector128.ShiftRightLogical(lo + Vector128.ShiftRightLogical(lo, 8), 8);
                    hi = Vector128.ShiftRightLogical(hi + Vector128.ShiftRightLogical(hi, 8), 8);
                    Vector128.Narrow(lo, hi).AsUInt32().StoreUnsafe(ref dst, (nuint)i);
                }
            }
        }
        for (; i < destination.Length; i++)
        {
            int k = i * 4;
            int a = opaque ? 255 : rgba[k + 3];
            int r = (rgba[k] * a + 127) / 255;
            int g = (rgba[k + 1] * a + 127) / 255;
            int b = (rgba[k + 2] * a + 127) / 255;
            destination[i] = ((uint)a << 24) | ((uint)r << 16) | ((uint)g << 8) | (uint)b;
        }
    }
}

internal sealed class WaylandBufferSlots
{
    readonly bool[] _busy = new bool[2];
    int _next;
    internal int Acquire()
    {
        int slot = _busy[_next] ? 1 - _next : _next;
        if (_busy[slot]) return -1;
        _busy[slot] = true;
        _next = 1 - slot;
        return slot;
    }
    internal void Release(int slot) => _busy[slot] = false;
}

[SupportedOSPlatform("linux")]
internal sealed unsafe class WaylandSoftwareRenderer(WaylandProxy surface, WaylandProxy shm) : IRenderer, IPresentationResult, ISurfaceTransparency
{
    readonly SoftwareAtlas _atlas = new();
    // Draw rasterizes into the frame that is not on screen, so a draw that fails before its commit leaves the shown frame for Capture.
    readonly SoftwareFrame[] _frames = [new(), new()];
    int _shown = -1;
    RgbaImage? _capture;
    Buffers? _buffers;
    IntSize _size;
    bool _disposed;
    internal bool Opaque { get; set; }
    public void RequestTransparency(bool transparent) => Opaque = !transparent;
    public bool LastDrawPresented { get; private set; }
    public RendererInfo Info { get; } = new("software-wayland", "None", "CPU: Gpx SoftwareRaster", "Cpu", true,
        "wl_shm");
    public IPlatformAtlas Atlas => _atlas;
    public void Resize(IntSize devicePixels, float scaleFactor) => _size = devicePixels;
    /// <summary>A copy of the shown frame (RGBA, device pixels), or null before the first commit; call it on the window thread, because
    /// later draws reuse the frame it copies.</summary>
    public RgbaImage? Capture() => _shown < 0 ? null : _capture ??= _frames[_shown].Snapshot();

    public void Draw(Scene scene)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        LastDrawPresented = false;
        if (_buffers == null || _buffers.Size != _size || _buffers.Opaque != Opaque)
        {
            var replacement = new Buffers(shm, _size, Opaque);
            _buffers?.Dispose();
            _buffers = replacement;
        }
        int slot = _buffers.Slots.Acquire();
        if (slot < 0) return;
        var viewport = scene.ViewportSize;
        int back = _shown == 0 ? 1 : 0;
        var frame = _frames[back];
        try
        {
            scene.ViewportSize = _size;
            SoftwareRaster.Render(scene, _atlas, frame);
            WaylandPixels.Pack(frame.Pixels, _buffers.Pixels(slot), Opaque);
            surface.MarshalVoid(WlSurfaceOp.Attach, [FromObject(_buffers.Buffer(slot).Handle), FromInt(0), FromInt(0)]);
            if (surface.Version >= 4)
                surface.MarshalVoid(WlSurfaceOp.DamageBuffer, [FromInt(0), FromInt(0), FromInt(frame.Width), FromInt(frame.Height)]);
            else
                surface.MarshalVoid(WlSurfaceOp.Damage, [FromInt(0), FromInt(0), FromInt(int.MaxValue), FromInt(int.MaxValue)]);
            surface.MarshalVoid(WlSurfaceOp.Commit);
            _shown = back;
            _capture = null;
            LastDrawPresented = true;
        }
        finally
        {
            scene.ViewportSize = viewport;
            if (!LastDrawPresented) _buffers.Slots.Release(slot);
        }
    }

    public void Dispose()
    {
        _disposed = true;
        _buffers?.Dispose();
        _buffers = null;
        foreach (var frame in _frames) frame.Release();
        _shown = -1;
        _capture = null;
    }

    sealed class Buffers : IDisposable
    {
        readonly WaylandProxy?[] _buffers = new WaylandProxy?[2];
        nint _mapping = -1;
        readonly int _length;
        internal IntSize Size { get; }
        internal bool Opaque { get; }
        internal WaylandBufferSlots Slots { get; } = new();

        internal Buffers(WaylandProxy shm, IntSize size, bool opaque)
        {
            Size = size;
            Opaque = opaque;
            int stride = checked(size.Width * 4);
            _length = checked(stride * size.Height * 2);
            int fd = WaylandSharedMemory.Create();
            WaylandProxy? pool = null;
            try
            {
                if (WaylandSharedMemory.ftruncate(fd, _length) == -1) throw WaylandSharedMemory.Error("ftruncate");
                _mapping = WaylandSharedMemory.mmap(0, (nuint)_length, 3, 1, fd, 0);
                if (_mapping == -1) throw WaylandSharedMemory.Error("mmap");
                pool = shm.MarshalNewObject(WlShmOp.CreatePool, WaylandInterfaces.WlShmPool,
                    [FromNewId(), FromFd(fd), FromInt(_length)]);
                for (int i = 0; i < _buffers.Length; i++)
                {
                    int slot = i;
                    _buffers[i] = pool.MarshalNewObject(WlShmPoolOp.CreateBuffer, WaylandInterfaces.WlBuffer,
                        [FromNewId(), FromInt(i * (_length / 2)), FromInt(size.Width), FromInt(size.Height),
                            FromInt(stride), FromUInt(opaque ? 1u : 0u)], versionOverride: 1,
                        listener: (_, op, _) => { if (op == WlBufferEvt.Release) Slots.Release(slot); });
                }
            }
            catch { Dispose(); throw; }
            finally
            {
                pool?.MarshalDestroy(WlShmPoolOp.Destroy);
                LibC.close(fd);
            }
        }

        internal WaylandProxy Buffer(int index) => _buffers[index]!;
        internal Span<uint> Pixels(int index) => new((byte*)_mapping + index * (_length / 2), _length / 8);

        public void Dispose()
        {
            // The compositor keeps its own fd and mapping. Retired storage is never written again.
            foreach (var b in _buffers) b?.MarshalDestroy(WlBufferOp.Destroy);
            if (_mapping != -1) WaylandSharedMemory.munmap(_mapping, (nuint)_length);
            _mapping = -1;
        }
    }
}

[SupportedOSPlatform("linux")]
internal static partial class WaylandSharedMemory
{
    internal static IOException Error(string call) =>
        new($"{call} failed", new Win32Exception(Marshal.GetLastPInvokeError()));

    internal static int Create()
    {
        try
        {
            int fd = memfd_create("gpx-wl-shm", 1); // MFD_CLOEXEC
            if (fd >= 0) return fd;
        }
        catch (EntryPointNotFoundException) { }
        string name = "/gpx-wl-" + Guid.NewGuid().ToString("N");
        int shared = shm_open(name, 2 | 0x40 | 0x80 | 0x80000, 0x180); // RDWR|CREAT|EXCL|CLOEXEC, 0600
        if (shared < 0) throw Error("shm_open");
        if (shm_unlink(name) == 0) return shared;
        var error = Error("shm_unlink");
        LibC.close(shared);
        throw error;
    }

    [LibraryImport("libc.so.6", SetLastError = true, StringMarshalling = StringMarshalling.Utf8)]
    private static partial int memfd_create(string name, uint flags);
    [LibraryImport("librt.so.1", SetLastError = true, StringMarshalling = StringMarshalling.Utf8)]
    private static partial int shm_open(string name, int flags, uint mode);
    [LibraryImport("librt.so.1", SetLastError = true, StringMarshalling = StringMarshalling.Utf8)]
    private static partial int shm_unlink(string name);
    [LibraryImport("libc.so.6", SetLastError = true)] internal static partial int ftruncate(int fd, long size);
    [LibraryImport("libc.so.6", SetLastError = true)] internal static partial nint mmap(nint ptr, nuint len, int prot, int flags, int fd, long offset);
    [LibraryImport("libc.so.6")] internal static partial int munmap(nint ptr, nuint length);
}
