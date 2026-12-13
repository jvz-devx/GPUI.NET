using System.Diagnostics;
using System.Net.Sockets;
using Gpx.Platform.Linux.DBus;

namespace Gpx.Platform.Linux;

public sealed partial class LinuxPlatform
{
    // Taking the delegate in the constructor keeps Process.Start even when the app never calls OpenWithSystem.
    internal Func<ProcessStartInfo, int?> OpenLauncher { get => field ?? XdgOpen.Run; set; }
    /// <summary>The last OpenWithSystem launch (exit code, or null when xdg-open could not run).</summary>
    internal Task<int?>? LastOpenWithSystem { get; set; }

    void IPlatformBackend.OpenWithSystem(string path) => _backend.OpenWithSystem(path);
    void IPlatformBackend.OpenUrl(string url) => _backend.OpenUrl(url);
    void IPlatformBackend.RevealPath(string path) => _backend.RevealPath(path);

    KeyboardLayout IPlatformBackend.KeyboardLayout => _backend.KeyboardLayout;
    void IPlatformBackend.OnKeyboardLayoutChange(Action callback) => _onLayoutChanged.Add(callback);

    internal void ReportKeyboardLayoutChange()
    {
        foreach (var callback in _onLayoutChanged.ToArray()) callback();
    }

    ClipboardItem? IPlatformBackend.ReadFromClipboard() => _backend.ReadFromClipboard();
    Task<ClipboardItem?> IPlatformBackend.ReadFromClipboardAsync()
    {
        try { return _backend.ReadFromClipboardAsync(); }
        catch (Exception error) { return Task.FromException<ClipboardItem?>(error); }
    }
    void IPlatformBackend.WriteToClipboard(ClipboardItem item) => _backend.WriteToClipboard(item);
    ClipboardItem? IPlatformBackend.ReadFromPrimary() => _backend.ReadFromPrimary();
    void IPlatformBackend.WriteToPrimary(ClipboardItem item) => _backend.WriteToPrimary(item);

    readonly List<Action> _onDisplaysChanged = [];
    /// <summary>RandR event base after the first OnDisplaysChange registration (0 = no RandR, -1 = not registered or Wayland).</summary>
    internal int RandREventBase => _x11?.RandREventBase ?? -1;
    /// <summary>RandR change events seen (screen change + notify).</summary>
    internal int RandREventsSeen => _x11?.RandREventsSeen ?? 0;
    /// <summary>OnDisplaysChange reports made (one per batch of RandR events on X11).</summary>
    internal int DisplayChangeReports { get; private set; }

    void IPlatformBackend.OnDisplaysChange(Action callback)
    {
        _onDisplaysChanged.Add(callback);
        _backend.WatchDisplays();
    }

    internal void ReportDisplayChanges()
    {
        DisplayChangeReports++;
        foreach (var callback in _onDisplaysChanged.ToArray())
            try { callback(); } catch (Exception error) { ReportException("OnDisplaysChange", error); }
    }

    // ---- power mode ------------------------------------------------------------------------------------------------------------
    readonly List<Action> _onPowerModeChange = [];
    int _powerMode; // (int)PowerMode, written on the UI thread
    Task? _powerStart;
    PowerProfilesMonitor? _powerMonitor;
    DBusConnection? _systemBus;

    /// <summary>Connects to the system bus (tests hand in a fake bus). Handlers must not be posted to the UI thread.</summary>
    internal Func<DBusConnection> SystemBusFactory { get; set; } =
        () => DBusConnection.Connect(PowerProfiles.SystemBusAddress(), post: null, timeout: TimeSpan.FromSeconds(2));
    /// <summary>Where <see cref="IPlatformBackend.PowerMode"/> comes from, for logs.</summary>
    internal string PowerModeSource => _powerMonitor?.ToString() ?? _powerStatus;
    string _powerStatus = "not watched (no OnPowerModeChange registered)";

    /// <summary>The power-profiles-daemon mode last reported (Unknown until the first report, without the daemon, or without a system bus).</summary>
    PowerMode IPlatformBackend.PowerMode => CurrentPowerMode;
    internal PowerMode CurrentPowerMode => (PowerMode)Volatile.Read(ref _powerMode);

    /// <summary>Registers callback (UI thread) for power-mode changes and starts watching power-profiles-daemon on the system bus in the
    /// background (upstream starts its monitor on the first on_power_mode_change too). A report equal to the current mode calls nothing.</summary>
    void IPlatformBackend.OnPowerModeChange(Action callback)
    {
        _onPowerModeChange.Add(callback);
        StartPowerMonitor();
    }

    void StartPowerMonitor()
    {
        lock (_busLock)
        {
            if (_powerStart is not null || _disposed) return;
            var factory = SystemBusFactory;
            _powerStart = Task.Run(() =>
            {
                DBusConnection bus;
                try { bus = factory(); }
                catch (Exception e) when (e is DBusErrorException or DBusAuthException or DBusProtocolException or IOException or SocketException)
                {
                    _powerStatus = "Unknown: no system bus (" + e.Message + ")";
                    return;
                }
                var monitor = new PowerProfilesMonitor(bus, OnPowerProfile);
                lock (_busLock)
                {
                    if (_disposed) { bus.Dispose(); return; }
                    _systemBus = bus;
                    _powerMonitor = monitor;
                }
                try { monitor.Start(); }
                catch (Exception e) when (e is DBusErrorException or ObjectDisposedException or IOException) { _powerStatus = "Unknown: " + e.Message; }
            });
        }
    }

    void OnPowerProfile(PowerMode mode) => _dispatcher.DispatchOnMainThread(() =>
    {
        if (_disposed || (int)mode == _powerMode) return; // upstream: an unchanged mode calls nothing
        Volatile.Write(ref _powerMode, (int)mode);
        foreach (var cb in _onPowerModeChange.ToArray())
            try { cb(); } catch (Exception e) { ReportException("OnPowerModeChange", e); }
    });

    void DisposeSystemServices()
    {
        PowerProfilesMonitor? monitor; DBusConnection? bus;
        lock (_busLock) { monitor = _powerMonitor; bus = _systemBus; _powerMonitor = null; _systemBus = null; }
        monitor?.Dispose();
        bus?.Dispose();
    }
}
