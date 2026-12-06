// Managed owner of a libwayland-client wl_proxy* with deterministic GCHandle cleanup and typed marshal helpers.
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Gpx.Platform.Linux.Interop;
using Gpx.Platform.Linux.Wayland.Interop;

namespace Gpx.Platform.Linux.Wayland.Core;

/// <summary>
/// Wraps a native <c>wl_proxy*</c>, owns its dispatcher <see cref="GCHandle"/>, and provides safe AOT-compatible
/// request marshalling helpers (<see cref="MarshalVoid(uint)"/>, <see cref="MarshalNewObject"/>, <see cref="MarshalDestroy"/>).
/// </summary>
[SupportedOSPlatform("linux")]
internal sealed unsafe class WaylandProxy : IDisposable
{
    readonly bool _ownsProxy;
    GCHandle _dispatchHandle;
    WaylandEventHandler? _listener;
    bool _disposed;

    internal WaylandProxy(nint handle, WlInterface* iface, uint version, bool ownsProxy = true)
    {
        if (handle == 0) throw new ArgumentException("Proxy handle must be non-zero.", nameof(handle));
        if (iface == null) throw new ArgumentNullException(nameof(iface));
        Handle = handle;
        Interface = iface;
        InterfaceName = Utf8Z.Read(iface->Name) ?? "";
        Version = version;
        ObjectId = WaylandNative.wl_proxy_get_id(handle);
        _ownsProxy = ownsProxy;
    }

    /// <summary>Adopts an existing native <c>wl_proxy*</c> (for example one created by libwayland-client for an event <c>new_id</c>).</summary>
    public static WaylandProxy Adopt(nint handle, WlInterface* iface, uint version, WaylandEventHandler? listener = null)
    {
        var proxy = new WaylandProxy(handle, iface, version, ownsProxy: true);
        if (listener is not null) proxy.SetListener(listener);
        return proxy;
    }

    /// <summary>Native <c>wl_proxy*</c> pointer, or <c>0</c> after destruction/disposal.</summary>
    public nint Handle { get; private set; }

    /// <summary>True while the underlying native proxy has not been destroyed.</summary>
    public bool IsAlive => Handle != 0 && !_disposed;

    /// <summary>Pointer to the unmanaged <see cref="WlInterface"/> descriptor for this proxy.</summary>
    public WlInterface* Interface { get; }

    /// <summary>Protocol interface name (e.g. <c>wl_surface</c>, <c>xdg_toplevel</c>).</summary>
    public string InterfaceName { get; }

    /// <summary>Negotiated protocol version of this proxy.</summary>
    public uint Version { get; }

    /// <summary>Wayland wire object ID assigned to this proxy.</summary>
    public uint ObjectId { get; }

    /// <summary>Attaches or replaces the event listener on this proxy.</summary>
    public void SetListener(WaylandEventHandler? listener)
    {
        EnsureAlive();
        _listener = listener;
        if (listener is not null && !_dispatchHandle.IsAllocated)
            _dispatchHandle = WaylandDispatch.Attach(this);
    }

    internal void InvokeListener(uint opcode, WlEventArgs args)
    {
        if (_disposed) return;
        _listener?.Invoke(this, opcode, args);
    }

    /// <summary>Sends a request with no arguments and no return object.</summary>
    public void MarshalVoid(uint opcode)
    {
        EnsureAlive();
        WaylandNative.wl_proxy_marshal_array_flags(Handle, opcode, null, Version, 0, null);
    }

    /// <summary>Sends a request with arguments and no return object.</summary>
    public void MarshalVoid(uint opcode, ReadOnlySpan<WlArgument> args)
    {
        EnsureAlive();
        fixed (WlArgument* ptr = args)
            WaylandNative.wl_proxy_marshal_array_flags(Handle, opcode, null, Version, 0, ptr);
    }

    /// <summary>Convenience helper for single non-null string requests (e.g. <c>xdg_toplevel.set_title</c>, <c>set_app_id</c>).</summary>
    public void MarshalString(uint opcode, string value)
    {
        EnsureAlive();
        var z = new Utf8Z(value);
        fixed (byte* p = z.Bytes)
        {
            WlArgument arg = WlArgument.FromString(p);
            WaylandNative.wl_proxy_marshal_array_flags(Handle, opcode, null, Version, 0, &arg);
        }
    }

    /// <summary>Convenience helper for single nullable string requests.</summary>
    public void MarshalOptionalString(uint opcode, string? value)
    {
        EnsureAlive();
        if (value is null)
        {
            WlArgument arg = WlArgument.FromString(null);
            WaylandNative.wl_proxy_marshal_array_flags(Handle, opcode, null, Version, 0, &arg);
            return;
        }
        MarshalString(opcode, value);
    }

    /// <summary>
    /// Sends a request that creates a new child proxy (e.g. <c>wl_compositor.create_surface</c>, <c>wl_registry.bind</c>).
    /// The caller includes a <see cref="WlArgument.FromNewId"/> slot at the <c>n</c> position in <paramref name="args"/>
    /// (or passes an empty span when the request has only a single <c>n</c> argument).
    /// </summary>
    public WaylandProxy MarshalNewObject(
        uint opcode,
        WlInterface* childInterface,
        ReadOnlySpan<WlArgument> args = default,
        uint? versionOverride = null,
        WaylandEventHandler? listener = null)
    {
        EnsureAlive();
        if (childInterface == null) throw new ArgumentNullException(nameof(childInterface));
        uint childVersion = versionOverride ?? Version;
        nint childHandle;
        if (args.IsEmpty)
        {
            WlArgument single = WlArgument.FromNewId(0);
            childHandle = WaylandNative.wl_proxy_marshal_array_flags(Handle, opcode, childInterface, childVersion, 0, &single);
        }
        else
        {
            // Copy to a small local buffer because libwayland-client writes the allocated new_id into args[].
            WlArgument* local = stackalloc WlArgument[args.Length];
            args.CopyTo(new Span<WlArgument>(local, args.Length));
            childHandle = WaylandNative.wl_proxy_marshal_array_flags(Handle, opcode, childInterface, childVersion, 0, local);
        }

        if (childHandle == 0)
        {
            string childName = Utf8Z.Read(childInterface->Name) ?? "unknown";
            throw new InvalidOperationException(
                $"wl_proxy_marshal_array_flags returned null creating {childName} via {InterfaceName}#{ObjectId} opcode {opcode}.");
        }

        var proxy = new WaylandProxy(childHandle, childInterface, childVersion, ownsProxy: true);
        if (listener is not null) proxy.SetListener(listener);
        return proxy;
    }

    /// <summary>
    /// Atomically sends a destructor request with <c>WL_MARSHAL_FLAG_DESTROY</c>, destroys the native proxy,
    /// and frees the dispatcher <see cref="GCHandle"/>. Safe to call multiple times (no-op after first destroy).
    /// </summary>
    public void MarshalDestroy(uint opcode, ReadOnlySpan<WlArgument> args = default)
    {
        if (_disposed || Handle == 0) return;
        nint h = Handle;
        _disposed = true;
        _listener = null;
        Handle = 0;

        try
        {
            if (args.IsEmpty)
            {
                WaylandNative.wl_proxy_marshal_array_flags(h, opcode, null, Version, WaylandNative.WL_MARSHAL_FLAG_DESTROY, null);
            }
            else
            {
                fixed (WlArgument* ptr = args)
                    WaylandNative.wl_proxy_marshal_array_flags(h, opcode, null, Version, WaylandNative.WL_MARSHAL_FLAG_DESTROY, ptr);
            }
        }
        finally
        {
            WaylandDispatch.Detach(ref _dispatchHandle);
        }
    }

    /// <summary>
    /// Sends the protocol destructor request if <see cref="Version"/> &gt;= <paramref name="minVersion"/>,
    /// otherwise destroys only the client-side proxy via <see cref="Dispose"/>.
    /// </summary>
    public void MarshalDestroyIfSupported(uint opcode, uint minVersion)
    {
        if (_disposed || Handle == 0) return;
        if (Version >= minVersion) MarshalDestroy(opcode);
        else Dispose();
    }

    /// <summary>Destroys the client-side proxy (without sending a protocol destructor) and frees its <see cref="GCHandle"/>.</summary>
    public void Dispose()
    {
        if (_disposed) return;
        nint h = Handle;
        _disposed = true;
        _listener = null;
        Handle = 0;

        try
        {
            if (h != 0 && _ownsProxy)
            {
                WaylandNative.wl_proxy_set_user_data(h, 0);
                WaylandNative.wl_proxy_destroy(h);
            }
        }
        finally
        {
            WaylandDispatch.Detach(ref _dispatchHandle);
        }
    }

    void EnsureAlive()
    {
        if (_disposed || Handle == 0)
            throw new ObjectDisposedException($"{InterfaceName}#{ObjectId}");
    }
}
