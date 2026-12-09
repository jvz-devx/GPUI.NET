using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Gpx.Rendering;
using Gpx.Platform.Linux.Interop;
using Gpx.Platform.Linux.Wayland.Core;
using Gpx.Platform.Linux.Wayland.Interop;
using static Gpx.Platform.Linux.Wayland.Interop.WlArgument;

namespace Gpx.Platform.Linux.Wayland.Windowing;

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
    // Double-buffered: Draw rasterizes into the frame that is not on screen, so a draw that fails before its commit leaves the
    // shown frame for Capture.
    readonly SoftwarePresenterCore _core = new("software-wayland", "wl_shm", doubleBuffered: true);
    Buffers? _buffers;
    IntSize _size;
    bool _disposed;
    internal bool Opaque { get; set; }
    public void RequestTransparency(bool transparent) => Opaque = !transparent;
    public bool LastDrawPresented { get; private set; }
    public RendererInfo Info => _core.Info;
    public IPlatformAtlas Atlas => _core.Atlas;
    public void Resize(IntSize devicePixels, float scaleFactor) => _size = devicePixels;
    /// <summary>A copy of the shown frame (RGBA, device pixels), or null before the first commit; call it on the window thread, because
    /// later draws reuse the frame it copies.</summary>
    public RgbaImage? Capture() => _core.Capture();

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
        try
        {
            scene.ViewportSize = _size;
            var frame = _core.Render(scene);
            if (Opaque) SoftwarePixels.PackBgrx(frame.Pixels, _buffers.Pixels(slot), 0xFF);
            else SoftwarePixels.PackPremultipliedBgra(frame.Pixels, _buffers.Pixels(slot));
            surface.MarshalVoid(WlSurfaceOp.Attach, [FromObject(_buffers.Buffer(slot).Handle), FromInt(0), FromInt(0)]);
            if (surface.Version >= 4)
                surface.MarshalVoid(WlSurfaceOp.DamageBuffer, [FromInt(0), FromInt(0), FromInt(frame.Width), FromInt(frame.Height)]);
            else
                surface.MarshalVoid(WlSurfaceOp.Damage, [FromInt(0), FromInt(0), FromInt(int.MaxValue), FromInt(int.MaxValue)]);
            surface.MarshalVoid(WlSurfaceOp.Commit);
            _core.Show();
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
        _core.Release();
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
