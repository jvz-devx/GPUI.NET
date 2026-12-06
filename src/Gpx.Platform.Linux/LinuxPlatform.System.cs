// System services of the Linux platform added by lane L4: IPlatform.OpenWithSystem (xdg-open, XdgOpen.cs), IPlatform.OnDisplaysChanged
// (RandR change notifications) and IPlatform.PowerMode / OnPowerModeChange (power-profiles-daemon on the system bus, DBus/PowerProfiles.cs).
// Upstream gpui_linux @7c643f45: platform.rs open_with_system, on_displays_changed, power_mode / on_power_mode_change, power.rs. All
// three are explicit interface members, so LinuxPlatform's public surface does not change; callers use IPlatform or App.
using System.Diagnostics;
using System.Net.Sockets;
using Gpx.Platform.Linux.DBus;
using Gpx.Platform.Linux.Interop;

namespace Gpx.Platform.Linux;

public sealed unsafe partial class LinuxPlatform
{
    // ---- open_with_system ------------------------------------------------------------------------------------------------------
    /// <summary>Starts the xdg-open process (tests replace it so nothing is opened on the host).</summary>
    internal Func<ProcessStartInfo, int?> OpenLauncher { get; set; } = XdgOpen.Run;
    /// <summary>The last OpenWithSystem launch (exit code, or null when xdg-open could not run).</summary>
    internal Task<int?>? LastOpenWithSystem { get; private set; }

    /// <summary>Opens path with the user's default application: `xdg-open path` with DISPLAY of this connection, on a thread-pool thread
    /// (upstream: background executor). Failures are logged, not reported.</summary>
    void IPlatform.OpenWithSystem(string path)
    {
        if (Wayland == null) { LastOpenWithSystem = XdgOpen.Launch(path, DisplayName, OpenLauncher); return; }
        var pending = new TaskCompletionSource<Task<int?>>(TaskCreationOptions.RunContinuationsAsynchronously);
        LastOpenWithSystem = pending.Task.Unwrap();
        Wayland.Activation.RequestTokenForExternalLaunch(token =>
            pending.SetResult(XdgOpen.Launch(path, null, OpenLauncher, DisplayName, token)));
    }

    void IPlatform.OpenUrl(string url)
    {
        if (Wayland == null) return;
        if (!Uri.TryCreate(url, UriKind.Absolute, out _)) throw new ArgumentException("Expected an absolute URL.", nameof(url));
        ((IPlatform)this).OpenWithSystem(url);
    }

    void IPlatform.RevealPath(string path)
    {
        if (Wayland == null) return;
        var full = Path.GetFullPath(path);
        ((IPlatform)this).OpenWithSystem(Directory.Exists(full) ? full : Path.GetDirectoryName(full) ?? full);
    }

    KeyboardLayout IPlatform.KeyboardLayout => Wayland?.Seat.KeyboardLayout is {} name ? new(name, name) : new("", "");
    void IPlatform.OnKeyboardLayoutChange(Action callback) => _onLayoutChanged.Add(callback);

    ClipboardItem? IPlatform.ReadFromClipboard() => Wayland != null ? Wayland.Seat.Clipboard?.Read()
        : ReadClipboardText() is {} text ? ClipboardItem.FromString(text) : null;
    Task<ClipboardItem?> IPlatform.ReadFromClipboardAsync()
    {
        try { return Wayland?.Seat.Clipboard?.ReadAsync() ?? Task.FromResult(((IPlatform)this).ReadFromClipboard()); }
        catch (Exception ex) { return Task.FromException<ClipboardItem?>(ex); }
    }
    void IPlatform.WriteToClipboard(ClipboardItem item)
    {
        if (Wayland != null) Wayland.Seat.Clipboard?.Write(item);
        else if (item.Entries.Count == 0) WriteClipboardText("");
        else if (item.CombinedString() is {} text) WriteClipboardText(text.Text);
    }
    ClipboardItem? IPlatform.ReadFromPrimary() => Wayland != null ? Wayland.Seat.Primary?.Read()
        : ReadPrimaryText() is {} text ? ClipboardItem.FromString(text) : null;
    void IPlatform.WriteToPrimary(ClipboardItem item)
    {
        if (Wayland != null) Wayland.Seat.Primary?.Write(item);
        else if (item.CombinedString() is {} text) WritePrimaryText(text.Text);
    }

    // ---- display changes -------------------------------------------------------------------------------------------------------
    readonly List<Action> _onDisplaysChanged = [];
    int _randrEventBase = -1; // -1: not selected yet; 0: the server has no RandR
    bool _displaysDirty;
    /// <summary>RandR event base after the first OnDisplaysChanged registration (0 = no RandR, -1 = not registered yet).</summary>
    internal int RandREventBase => _randrEventBase;
    /// <summary>RandR change events seen (screen change + notify).</summary>
    internal int RandREventsSeen { get; private set; }
    /// <summary>OnDisplaysChanged reports made (one per batch of RandR events).</summary>
    internal int DisplayChangeReports { get; private set; }

    /// <summary>Registers callback (UI thread) for RandR screen/CRTC/output changes, and selects those events on every screen's root
    /// window on first use. The core then re-reads <see cref="Displays"/> (always queried live from RandR) and diffs it.</summary>
    void IPlatform.OnDisplaysChanged(Action callback)
    {
        _onDisplaysChanged.Add(callback);
        if (Wayland == null && _randrEventBase < 0) _randrEventBase = X11Displays.SelectChangeNotify(Display);
    }

    /// <summary>Consumes RandR change events: marks the displays dirty (reported once after the current batch of X events).</summary>
    bool HandleRandR(ref XEvent ev)
    {
        if (!X11RandREvents.IsChangeEvent(ev.Type, _randrEventBase)) return false;
        // A real screen change also updates Xlib's cached screen size; an event another client sent (send_event) is not trusted for that.
        if (ev.Type == _randrEventBase + X11RandREvents.RRScreenChangeNotify && !ev.SendEvent)
            fixed (XEvent* p = &ev) XRandR.XRRUpdateConfiguration(p);
        RandREventsSeen++;
        _displaysDirty = true;
        return true;
    }

    void ReportDisplayChanges()
    {
        if (!_displaysDirty) return;
        _displaysDirty = false;
        DisplayChangeReports++;
        foreach (var cb in _onDisplaysChanged.ToArray())
            try { cb(); } catch (Exception e) { ReportException("OnDisplaysChanged", e); }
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
