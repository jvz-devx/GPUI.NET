// Wayland registry global tracker and version-clamped binder.
// Tracks all advertised globals, binds core + extension singletons at min(advertised, maxSupported),
// forwards wl_output globals to WaylandDisplayRegistry, and handles global_remove cleanly.
using System.Runtime.Versioning;
using Gpx.Platform.Linux.Wayland.Interop;

namespace Gpx.Platform.Linux.Wayland.Core;

/// <summary>Record of a global advertised by <c>wl_registry.global</c>.</summary>
internal readonly record struct WaylandGlobalAnnouncement(uint Name, string Interface, uint AdvertisedVersion, ulong Sequence);

/// <summary>
/// Manages <c>wl_registry</c> global advertisements, version-clamped singleton bindings, capability flags,
/// and <c>global_remove</c> teardown.
/// </summary>
[SupportedOSPlatform("linux")]
internal sealed unsafe class WaylandGlobals : IDisposable
{
    // The descriptor owns the protocol version. Only the slot and destruction rules vary.
    readonly record struct Singleton(Action<WaylandGlobals, WaylandProxy?> Set, uint? Destroy = null, uint Since = 1);
    static Singleton? Protocol(string name) => name switch
    {
        "wl_compositor" => new(static (globals, proxy) => globals.Compositor = proxy),
        "wl_shm" => new(static (globals, proxy) => globals.Shm = proxy, WlShmOp.Release, 2),
        "wl_seat" => new(static (globals, proxy) => globals.Seat = proxy, WlSeatOp.Release, 5),
        "wl_data_device_manager" => new(static (globals, proxy) => globals.DataDeviceManager = proxy),
        "xdg_wm_base" => new(static (globals, proxy) => globals.XdgWmBase = proxy, XdgWmBaseOp.Destroy),
        "xdg_wm_dialog_v1" => new(static (globals, proxy) => globals.XdgWmDialog = proxy, XdgWmDialogV1Op.Destroy),
        "wp_fractional_scale_manager_v1" => new(static (globals, proxy) => globals.FractionalScaleManager = proxy, WpFractionalScaleManagerV1Op.Destroy),
        "wp_viewporter" => new(static (globals, proxy) => globals.Viewporter = proxy, WpViewporterOp.Destroy),
        "wp_cursor_shape_manager_v1" => new(static (globals, proxy) => globals.CursorShapeManager = proxy, WpCursorShapeManagerV1Op.Destroy),
        "zxdg_decoration_manager_v1" => new(static (globals, proxy) => globals.DecorationManager = proxy, ZxdgDecorationManagerV1Op.Destroy),
        "xdg_activation_v1" => new(static (globals, proxy) => globals.XdgActivation = proxy, XdgActivationV1Op.Destroy),
        "zxdg_output_manager_v1" => new(static (globals, proxy) => globals.XdgOutputManager = proxy, ZxdgOutputManagerV1Op.Destroy),
        "zwp_primary_selection_device_manager_v1" => new(static (globals, proxy) => globals.PrimarySelectionManager = proxy, ZwpPrimarySelectionDeviceManagerV1Op.Destroy),
        "zwp_text_input_manager_v3" => new(static (globals, proxy) => globals.TextInputManager = proxy, ZwpTextInputManagerV3Op.Destroy),
        _ => null,
    };

    readonly WaylandProxy _registry;
    readonly WaylandDisplayRegistry _displayRegistry;
    readonly Dictionary<uint, WaylandGlobalAnnouncement> _globalsByName = new();
    ulong _sequence;
    readonly Dictionary<string, uint> _boundVersions = new(StringComparer.Ordinal);
    readonly Dictionary<uint, (WaylandProxy Proxy, Singleton Protocol)> _singletons = new();
    bool _disposed;

    internal WaylandGlobals(WaylandProxy registry, WaylandDisplayRegistry displayRegistry)
    {
        _registry = registry ?? throw new ArgumentNullException(nameof(registry));
        _displayRegistry = displayRegistry ?? throw new ArgumentNullException(nameof(displayRegistry));
        _registry.SetListener(OnRegistryEvent);
    }

    // ---- Bound core & extension singleton proxies ----
    public WaylandProxy? Compositor { get; private set; }
    public WaylandProxy? Shm { get; private set; }
    public WaylandProxy? Seat { get; private set; }
    public WaylandProxy? XdgWmBase { get; private set; }
    public WaylandProxy? DataDeviceManager { get; private set; }
    public WaylandProxy? FractionalScaleManager { get; private set; }
    public WaylandProxy? Viewporter { get; private set; }
    public WaylandProxy? CursorShapeManager { get; private set; }
    public WaylandProxy? DecorationManager { get; private set; }
    public WaylandProxy? XdgWmDialog { get; private set; }
    public WaylandProxy? XdgActivation { get; private set; }
    public WaylandProxy? XdgOutputManager { get; private set; }
    public WaylandProxy? PrimarySelectionManager { get; private set; }
    public WaylandProxy? TextInputManager { get; private set; }

    // ---- Capability flags ----
    public bool HasCompositor => Compositor is { IsAlive: true };
    public bool HasShm => Shm is { IsAlive: true };
    public bool HasSeat => Seat is { IsAlive: true };
    public bool HasXdgWmBase => XdgWmBase is { IsAlive: true };
    public bool HasDataDeviceManager => DataDeviceManager is { IsAlive: true };
    public bool HasFractionalScale => FractionalScaleManager is { IsAlive: true };
    public bool HasViewporter => Viewporter is { IsAlive: true };
    public bool HasCursorShape => CursorShapeManager is { IsAlive: true };
    public bool HasServerDecorations => DecorationManager is { IsAlive: true };
    public bool HasXdgDialog => XdgWmDialog is { IsAlive: true };
    public bool HasXdgActivation => XdgActivation is { IsAlive: true };
    public bool HasPrimarySelection => PrimarySelectionManager is { IsAlive: true };
    public bool HasTextInputV3 => TextInputManager is { IsAlive: true };
    public bool HasXdgOutput => XdgOutputManager is { IsAlive: true };

    /// <summary>All currently advertised globals keyed by registry global name.</summary>
    public IReadOnlyDictionary<uint, WaylandGlobalAnnouncement> Globals => _globalsByName;

    /// <summary>Negotiated bound version by interface name for every singleton this registry bound.</summary>
    public IReadOnlyDictionary<string, uint> BoundVersions => _boundVersions;

    /// <summary>Invoked when <c>xdg_wm_base</c> is bound (used by <see cref="WaylandConnection"/> to attach ping/pong).</summary>
    internal Action<WaylandProxy>? OnXdgWmBaseBound { get; set; }

    /// <summary>Invoked when any global is advertised.</summary>
    public Action<WaylandGlobalAnnouncement>? OnGlobalAdded { get; set; }

    /// <summary>Invoked when any global is removed via <c>wl_registry.global_remove</c>.</summary>
    public Action<WaylandGlobalAnnouncement>? OnGlobalRemoved { get; set; }

    // A diagnostic query. Registry names can be reused; the last still-advertised
    // instance is not necessarily the last element in the dictionary.
    public uint GetAdvertisedVersion(string interfaceName)
    {
        WaylandGlobalAnnouncement latest = default;
        foreach (var global in _globalsByName.Values)
            if (global.Interface == interfaceName && global.Sequence > latest.Sequence) latest = global;
        return latest.AdvertisedVersion;
    }

    public uint GetBoundVersion(string interfaceName) =>
        _boundVersions.TryGetValue(interfaceName, out var v) ? v : 0;

    /// <summary>Binds an arbitrary global from the registry with version clamping <c>Math.Min(advertisedVersion, maxVersion)</c>.</summary>
    public WaylandProxy Bind(WaylandGlobalAnnouncement global, WlInterface* iface, WaylandEventHandler? listener = null)
    {
        if (iface == null) throw new InvalidOperationException($"Missing descriptor for {global.Interface}.");
        uint bindVersion = Math.Clamp(global.AdvertisedVersion, 1u, (uint)iface->Version);
        WlArgument* args = stackalloc WlArgument[4];
        args[0] = WlArgument.FromUInt(global.Name);
        args[1] = WlArgument.FromString(iface->Name);
        args[2] = WlArgument.FromUInt(bindVersion);
        args[3] = WlArgument.FromNewId(0);
        return _registry.MarshalNewObject(
            WlRegistryOp.Bind,
            iface,
            new ReadOnlySpan<WlArgument>(args, 4),
            versionOverride: bindVersion,
            listener: listener);
    }

    void OnRegistryEvent(WaylandProxy proxy, uint opcode, WlEventArgs args)
    {
        if (_disposed) return;
        switch (opcode)
        {
            case WlRegistryEvt.Global:
                HandleGlobal(args.UInt(0), args.String(1) ?? "", args.UInt(2));
                break;
            case WlRegistryEvt.GlobalRemove:
                HandleGlobalRemove(args.UInt(0));
                break;
        }
    }

    void HandleGlobal(uint name, string iface, uint version)
    {
        var announcement = new WaylandGlobalAnnouncement(name, iface, version, ++_sequence);
        _globalsByName[name] = announcement;
        if (iface == "wl_output") _displayRegistry.BindOutput(this, announcement, XdgOutputManager);
        else if (!_boundVersions.ContainsKey(iface) && Protocol(iface) is { } protocol)
        {
            var proxy = Bind(announcement, WaylandInterfaces.FindByName(iface));
            _boundVersions.Add(iface, proxy.Version);
            _singletons.Add(name, (proxy, protocol));
            protocol.Set(this, proxy);
            if (iface == "xdg_wm_base") OnXdgWmBaseBound?.Invoke(proxy);
            if (iface == "zxdg_output_manager_v1") _displayRegistry.AttachXdgOutputManager(proxy);
        }
        OnGlobalAdded?.Invoke(announcement);
    }

    void Release(WaylandProxy proxy, Singleton protocol)
    {
        _boundVersions.Remove(proxy.InterfaceName);
        if (protocol.Destroy is { } opcode) proxy.MarshalDestroyIfSupported(opcode, protocol.Since);
        else proxy.Dispose();
        protocol.Set(this, null);
    }

    void HandleGlobalRemove(uint name)
    {
        if (!_globalsByName.Remove(name, out var announcement)) return;
        if (announcement.Interface == "wl_output") _displayRegistry.HandleGlobalRemove(name);
        else if (_singletons.Remove(name, out var bound)) Release(bound.Proxy, bound.Protocol);
        OnGlobalRemoved?.Invoke(announcement);
    }

    /// <summary>Destroys every bound singleton proxy and the <c>wl_registry</c> proxy.</summary>
    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        foreach (var (proxy, protocol) in _singletons.Values) Release(proxy, protocol);
        _singletons.Clear();
        _globalsByName.Clear();
        _registry.Dispose();
    }
}
