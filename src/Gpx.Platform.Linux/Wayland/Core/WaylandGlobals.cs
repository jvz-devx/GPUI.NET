// Wayland registry global tracker and version-clamped binder.
// Tracks all advertised globals, binds core + extension singletons at min(advertised, maxSupported),
// forwards wl_output globals to WaylandDisplayRegistry, and handles global_remove cleanly.
using System.Runtime.Versioning;
using Gpx.Platform.Linux.Wayland.Interop;

namespace Gpx.Platform.Linux.Wayland.Core;

/// <summary>Record of a global advertised by <c>wl_registry.global</c>.</summary>
internal readonly record struct WaylandGlobalAnnouncement(uint Name, string Interface, uint AdvertisedVersion);

/// <summary>
/// Manages <c>wl_registry</c> global advertisements, version-clamped singleton bindings, capability flags,
/// and <c>global_remove</c> teardown.
/// </summary>
[SupportedOSPlatform("linux")]
internal sealed unsafe class WaylandGlobals : IDisposable
{
    // Supported maximum protocol versions matching WaylandInterfaces.cs.
    public const uint MaxCompositorVersion = 6;
    public const uint MaxShmVersion = 2;
    public const uint MaxSeatVersion = 9;
    public const uint MaxOutputVersion = 4;
    public const uint MaxDataDeviceManagerVersion = 3;
    public const uint MaxXdgWmBaseVersion = 6;
    public const uint MaxXdgWmDialogVersion = 1;
    public const uint MaxFractionalScaleManagerVersion = 1;
    public const uint MaxViewporterVersion = 1;
    public const uint MaxCursorShapeManagerVersion = 1;
    public const uint MaxDecorationManagerVersion = 1;
    public const uint MaxXdgActivationVersion = 1;
    public const uint MaxXdgOutputManagerVersion = 3;
    public const uint MaxPrimarySelectionManagerVersion = 1;
    public const uint MaxTextInputManagerVersion = 1;

    readonly WaylandProxy _registry;
    readonly WaylandDisplayRegistry _displayRegistry;
    readonly Dictionary<uint, WaylandGlobalAnnouncement> _globalsByName = new();
    readonly Dictionary<string, uint> _advertisedVersions = new(StringComparer.Ordinal);
    readonly Dictionary<string, uint> _boundVersions = new(StringComparer.Ordinal);
    readonly Dictionary<uint, Action> _singletonCleanupByName = new();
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

    /// <summary>Latest advertised version by interface name.</summary>
    public IReadOnlyDictionary<string, uint> AdvertisedVersions => _advertisedVersions;

    /// <summary>Negotiated bound version by interface name for every singleton this registry bound.</summary>
    public IReadOnlyDictionary<string, uint> BoundVersions => _boundVersions;

    /// <summary>Invoked when <c>xdg_wm_base</c> is bound (used by <see cref="WaylandConnection"/> to attach ping/pong).</summary>
    internal Action<WaylandProxy>? OnXdgWmBaseBound { get; set; }

    /// <summary>Invoked when any global is advertised.</summary>
    public Action<WaylandGlobalAnnouncement>? OnGlobalAdded { get; set; }

    /// <summary>Invoked when any global is removed via <c>wl_registry.global_remove</c>.</summary>
    public Action<WaylandGlobalAnnouncement>? OnGlobalRemoved { get; set; }

    public uint GetAdvertisedVersion(string interfaceName) =>
        _advertisedVersions.TryGetValue(interfaceName, out var v) ? v : 0;

    public uint GetBoundVersion(string interfaceName) =>
        _boundVersions.TryGetValue(interfaceName, out var v) ? v : 0;

    /// <summary>Binds an arbitrary global from the registry with version clamping <c>Math.Min(advertisedVersion, maxVersion)</c>.</summary>
    public WaylandProxy Bind(uint globalName, WlInterface* iface, uint advertisedVersion, uint maxVersion, WaylandEventHandler? listener = null)
    {
        uint bindVersion = Math.Clamp(advertisedVersion, 1u, maxVersion);
        WlArgument* args = stackalloc WlArgument[4];
        args[0] = WlArgument.FromUInt(globalName);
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
        var announcement = new WaylandGlobalAnnouncement(name, iface, version);
        _globalsByName[name] = announcement;
        _advertisedVersions[iface] = version;

        switch (iface)
        {
            case "wl_compositor" when Compositor is null:
                Compositor = BindSingleton(name, WaylandInterfaces.WlCompositor, version, MaxCompositorVersion,
                    p => { p.Dispose(); Compositor = null; });
                break;

            case "wl_shm" when Shm is null:
                Shm = BindSingleton(name, WaylandInterfaces.WlShm, version, MaxShmVersion,
                    p => { p.MarshalDestroyIfSupported(WlShmOp.Release, minVersion: 2); Shm = null; });
                break;

            case "wl_seat" when Seat is null:
                Seat = BindSingleton(name, WaylandInterfaces.WlSeat, version, MaxSeatVersion,
                    p => { p.MarshalDestroyIfSupported(WlSeatOp.Release, minVersion: 5); Seat = null; });
                break;

            case "wl_output":
                _displayRegistry.BindOutput(_registry, name, version, XdgOutputManager);
                break;

            case "wl_data_device_manager" when DataDeviceManager is null:
                DataDeviceManager = BindSingleton(name, WaylandInterfaces.WlDataDeviceManager, version, MaxDataDeviceManagerVersion,
                    p => { p.Dispose(); DataDeviceManager = null; });
                break;

            case "xdg_wm_base" when XdgWmBase is null:
                XdgWmBase = BindSingleton(name, WaylandInterfaces.XdgWmBase, version, MaxXdgWmBaseVersion,
                    p => { p.MarshalDestroy(XdgWmBaseOp.Destroy); XdgWmBase = null; });
                OnXdgWmBaseBound?.Invoke(XdgWmBase);
                break;

            case "xdg_wm_dialog_v1" when XdgWmDialog is null:
                XdgWmDialog = BindSingleton(name, WaylandInterfaces.XdgWmDialogV1, version, MaxXdgWmDialogVersion,
                    p => { p.MarshalDestroy(XdgWmDialogV1Op.Destroy); XdgWmDialog = null; });
                break;

            case "wp_fractional_scale_manager_v1" when FractionalScaleManager is null:
                FractionalScaleManager = BindSingleton(name, WaylandInterfaces.WpFractionalScaleManagerV1, version, MaxFractionalScaleManagerVersion,
                    p => { p.MarshalDestroy(WpFractionalScaleManagerV1Op.Destroy); FractionalScaleManager = null; });
                break;

            case "wp_viewporter" when Viewporter is null:
                Viewporter = BindSingleton(name, WaylandInterfaces.WpViewporter, version, MaxViewporterVersion,
                    p => { p.MarshalDestroy(WpViewporterOp.Destroy); Viewporter = null; });
                break;

            case "wp_cursor_shape_manager_v1" when CursorShapeManager is null:
                CursorShapeManager = BindSingleton(name, WaylandInterfaces.WpCursorShapeManagerV1, version, MaxCursorShapeManagerVersion,
                    p => { p.MarshalDestroy(WpCursorShapeManagerV1Op.Destroy); CursorShapeManager = null; });
                break;

            case "zxdg_decoration_manager_v1" when DecorationManager is null:
                DecorationManager = BindSingleton(name, WaylandInterfaces.ZxdgDecorationManagerV1, version, MaxDecorationManagerVersion,
                    p => { p.MarshalDestroy(ZxdgDecorationManagerV1Op.Destroy); DecorationManager = null; });
                break;

            case "xdg_activation_v1" when XdgActivation is null:
                XdgActivation = BindSingleton(name, WaylandInterfaces.XdgActivationV1, version, MaxXdgActivationVersion,
                    p => { p.MarshalDestroy(XdgActivationV1Op.Destroy); XdgActivation = null; });
                break;

            case "zxdg_output_manager_v1" when XdgOutputManager is null:
                XdgOutputManager = BindSingleton(name, WaylandInterfaces.ZxdgOutputManagerV1, version, MaxXdgOutputManagerVersion,
                    p => { p.MarshalDestroy(ZxdgOutputManagerV1Op.Destroy); XdgOutputManager = null; });
                _displayRegistry.AttachXdgOutputManager(XdgOutputManager);
                break;

            case "zwp_primary_selection_device_manager_v1" when PrimarySelectionManager is null:
                PrimarySelectionManager = BindSingleton(name, WaylandInterfaces.ZwpPrimarySelectionDeviceManagerV1, version, MaxPrimarySelectionManagerVersion,
                    p => { p.MarshalDestroy(ZwpPrimarySelectionDeviceManagerV1Op.Destroy); PrimarySelectionManager = null; });
                break;

            case "zwp_text_input_manager_v3" when TextInputManager is null:
                TextInputManager = BindSingleton(name, WaylandInterfaces.ZwpTextInputManagerV3, version, MaxTextInputManagerVersion,
                    p => { p.MarshalDestroy(ZwpTextInputManagerV3Op.Destroy); TextInputManager = null; });
                break;
        }

        OnGlobalAdded?.Invoke(announcement);
    }

    WaylandProxy BindSingleton(uint name, WlInterface* iface, uint advertisedVersion, uint maxVersion, Action<WaylandProxy> cleanup)
    {
        var proxy = Bind(name, iface, advertisedVersion, maxVersion);
        _boundVersions[proxy.InterfaceName] = proxy.Version;
        _singletonCleanupByName[name] = () =>
        {
            _boundVersions.Remove(proxy.InterfaceName);
            cleanup(proxy);
        };
        return proxy;
    }

    void HandleGlobalRemove(uint name)
    {
        if (!_globalsByName.Remove(name, out var announcement)) return;

        if (announcement.Interface == "wl_output")
        {
            _displayRegistry.HandleGlobalRemove(name);
        }
        else if (_singletonCleanupByName.Remove(name, out var cleanup))
        {
            cleanup();
        }

        OnGlobalRemoved?.Invoke(announcement);
    }

    /// <summary>Destroys every bound singleton proxy and the <c>wl_registry</c> proxy.</summary>
    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        var cleanups = _singletonCleanupByName.Values.ToArray();
        _singletonCleanupByName.Clear();
        foreach (var cleanup in cleanups) cleanup();

        _globalsByName.Clear();
        _advertisedVersions.Clear();
        _boundVersions.Clear();
        _registry.Dispose();
    }
}
