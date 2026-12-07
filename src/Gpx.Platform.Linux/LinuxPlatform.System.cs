using System.Diagnostics;
using System.Net.Sockets;
using Gpx.Platform.Linux.DBus;

namespace Gpx.Platform.Linux;

public sealed partial class LinuxPlatform
{
    /// <summary>Starts the xdg-open process (tests replace it so nothing is opened on the host).</summary>
    internal Func<ProcessStartInfo, int?> OpenLauncher { get; set; } = XdgOpen.Run;
    /// <summary>The last OpenWithSystem launch (exit code, or null when xdg-open could not run).</summary>
    internal Task<int?>? LastOpenWithSystem { get; set; }

    void IPlatform.OpenWithSystem(string path) => _backend.OpenWithSystem(path);
    void IPlatform.OpenUrl(string url) => _backend.OpenUrl(url);
    void IPlatform.RevealPath(string path) => _backend.RevealPath(path);

    KeyboardLayout IPlatform.KeyboardLayout => _backend.KeyboardLayout;
    void IPlatform.OnKeyboardLayoutChange(Action callback) => _onLayoutChanged.Add(callback);

    internal void ReportKeyboardLayoutChange()
    {
        foreach (var callback in _onLayoutChanged.ToArray()) callback();
    }

    ClipboardItem? IPlatform.ReadFromClipboard() => _backend.ReadFromClipboard();
    Task<ClipboardItem?> IPlatform.ReadFromClipboardAsync()
    {
        try { return _backend.ReadFromClipboardAsync(); }
        catch (Exception error) { return Task.FromException<ClipboardItem?>(error); }
    }
    void IPlatform.WriteToClipboard(ClipboardItem item) => _backend.WriteToClipboard(item);
    ClipboardItem? IPlatform.ReadFromPrimary() => _backend.ReadFromPrimary();
    void IPlatform.WriteToPrimary(ClipboardItem item) => _backend.WriteToPrimary(item);

    readonly List<Action> _onDisplaysChanged = [];
    /// <summary>RandR event base after the first OnDisplaysChanged registration (0 = no RandR, -1 = not registered or Wayland).</summary>
    internal int RandREventBase => _x11?.RandREventBase ?? -1;
    /// <summary>RandR change events seen (screen change + notify).</summary>
    internal int RandREventsSeen => _x11?.RandREventsSeen ?? 0;
    /// <summary>OnDisplaysChanged reports made (one per batch of RandR events on X11).</summary>
    internal int DisplayChangeReports { get; private set; }

    void IPlatform.OnDisplaysChanged(Action callback)
    {
        _onDisplaysChanged.Add(callback);
        _backend.WatchDisplays();
    }

    internal void ReportDisplayChanges()
    {
        DisplayChangeReports++;
        foreach (var callback in _onDisplaysChanged.ToArray())
            try { callback(); } catch (Exception error) { ReportException("OnDisplaysChanged", error); }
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
    /// <summary>The background start of the power-profiles monitor (null until the first OnPowerModeChange).</summary>
    internal Task? PowerMonitorStart => _powerStart;
    /// <summary>Where <see cref="IPlatform.PowerMode"/> comes from, for logs.</summary>
    internal string PowerModeSource => _powerMonitor?.ToString() ?? _powerStatus;
    string _powerStatus = "not watched (no OnPowerModeChange registered)";

    /// <summary>The power-profiles-daemon mode last reported (Unknown until the first report, without the daemon, or without a system bus).</summary>
    PowerMode IPlatform.PowerMode => CurrentPowerMode;
    internal PowerMode CurrentPowerMode => (PowerMode)Volatile.Read(ref _powerMode);

    /// <summary>Registers callback (UI thread) for power-mode changes and starts watching power-profiles-daemon on the system bus in the
    /// background (upstream starts its monitor on the first on_power_mode_change too). A report equal to the current mode calls nothing.</summary>
    void IPlatform.OnPowerModeChange(Action callback)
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
