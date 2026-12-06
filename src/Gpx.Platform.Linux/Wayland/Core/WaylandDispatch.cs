// Single Native AOT-safe [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])] Wayland event dispatcher.
// Routes incoming libwayland-client proxy events to managed handlers via per-proxy GCHandles with deterministic cleanup.
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Gpx.Platform.Linux.Interop;
using Gpx.Platform.Linux.Wayland.Interop;

namespace Gpx.Platform.Linux.Wayland.Core;

/// <summary>Zero-allocation reader over an incoming Wayland event's <see cref="WlArgument"/> array.</summary>
internal readonly unsafe ref struct WlEventArgs
{
    readonly WlArgument* _args;

    public WlEventArgs(WlArgument* args) => _args = args;

    public WlArgument* Raw => _args;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public int Int(int index) => _args[index].I;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public uint UInt(int index) => _args[index].U;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public int FixedRaw(int index) => _args[index].F;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public double Fixed(int index) => WlFixed.ToDouble(_args[index].F);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public float FixedSingle(int index) => WlFixed.ToSingle(_args[index].F);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public string? String(int index) => Utf8Z.Read(_args[index].S);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public nint Object(int index) => _args[index].O;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public uint NewId(int index) => _args[index].N;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public ReadOnlySpan<T> Array<T>(int index) where T : unmanaged =>
        _args[index].A != null ? _args[index].A->AsSpan<T>() : ReadOnlySpan<T>.Empty;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public int Fd(int index) => _args[index].H;
}

/// <summary>Managed callback invoked for incoming Wayland events on a <see cref="WaylandProxy"/>.</summary>
internal delegate void WaylandEventHandler(WaylandProxy proxy, uint opcode, WlEventArgs args);

/// <summary>
/// Single unmanaged dispatcher callback shared by every <see cref="WaylandProxy"/>.
/// Tracks live <see cref="GCHandle"/> allocations so tests can assert zero leaks after teardown.
/// </summary>
internal static unsafe class WaylandDispatch
{
    static int s_activeHandles;

    /// <summary>Number of currently allocated dispatcher <see cref="GCHandle"/> instances across all live proxies.</summary>
    public static int ActiveHandleCount => Volatile.Read(ref s_activeHandles);

    /// <summary>Optional sink for exceptions thrown inside managed event handlers (exceptions never cross C frames).</summary>
    public static Action<string, Exception>? OnException { get; set; }

    [SupportedOSPlatform("linux")]
    internal static GCHandle Attach(WaylandProxy proxy)
    {
        var handle = GCHandle.Alloc(proxy, GCHandleType.Normal);
        Interlocked.Increment(ref s_activeHandles);
        nint ptr = GCHandle.ToIntPtr(handle);
        int rc = WaylandNative.wl_proxy_add_dispatcher(proxy.Handle, &OnEvent, ptr, ptr);
        if (rc != 0)
        {
            handle.Free();
            Interlocked.Decrement(ref s_activeHandles);
            throw new InvalidOperationException(
                $"wl_proxy_add_dispatcher failed for {proxy.InterfaceName}#{proxy.ObjectId} (proxy already has a dispatcher).");
        }
        return handle;
    }

    internal static void Detach(ref GCHandle handle)
    {
        if (!handle.IsAllocated) return;
        handle.Free();
        handle = default;
        Interlocked.Decrement(ref s_activeHandles);
    }

    /// <summary>Recovers a <see cref="WaylandProxy"/> from a <c>wl_proxy*</c> whose user_data was attached by <see cref="WaylandDispatch"/>.</summary>
    [SupportedOSPlatform("linux")]
    internal static WaylandProxy? TryFromNativeProxy(nint nativeProxy)
    {
        if (nativeProxy == 0) return null;
        nint userData = WaylandNative.wl_proxy_get_user_data(nativeProxy);
        if (userData == 0) return null;
        var handle = GCHandle.FromIntPtr(userData);
        return handle.IsAllocated ? handle.Target as WaylandProxy : null;
    }

    [SupportedOSPlatform("linux")]
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    static int OnEvent(nint implementation, nint target, uint opcode, WlMessage* message, WlArgument* args)
    {
        if (implementation == 0) return 0;
        try
        {
            var handle = GCHandle.FromIntPtr(implementation);
            if (!handle.IsAllocated) return 0;
            if (handle.Target is WaylandProxy proxy)
                proxy.InvokeListener(opcode, new WlEventArgs(args));
        }
        catch (Exception ex)
        {
            try
            {
                var sink = OnException;
                if (sink is not null) sink("wayland-dispatch", ex);
                else Console.Error.WriteLine($"[gpx-wayland] unhandled exception in event dispatch (opcode {opcode}): {ex}");
            }
            catch
            {
                // Never allow a managed exception to unwind across libwayland-client C frames.
            }
        }
        return 0;
    }
}
