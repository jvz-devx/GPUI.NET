// Desktop services of the Linux platform: xdg-desktop-portal file dialogs and the system appearance over the session bus
// (DBus/*). Upstream gpui_linux does the same through ashpd (platform.rs prompt_for_paths / prompt_for_new_path,
// xdg_desktop_portal.rs color scheme); this is an original implementation. GPX_LINUX_PORTAL=0 turns all of it off.
using Gpx.Platform.Linux.DBus;

namespace Gpx.Platform.Linux;

public sealed partial class LinuxPlatform
{
    readonly object _busLock = new();
    DBusConnection? _bus;
    XdgFileChooser? _chooser;
    readonly List<Action> _onAppearance = [], _onScrollbarSettings = [];
    int _appearance = -1;            // -1 unknown, 0 light, 1 dark
    volatile bool _appearanceObserved;
    Task? _appearanceInit;
    IDisposable? _appearanceWatch;
    int _scrollbarMask = -1;         // -1 unknown; bit 0 = AutoHide, bit 1 = JumpToClick
    volatile bool _scrollbarObserved;
    bool? _gtkEnvOverlay;
    Task? _scrollbarInit;
    IDisposable? _overlayScrollingWatch, _warpSliderWatch;

    static bool PortalsDisabled => Environment.GetEnvironmentVariable("GPX_LINUX_PORTAL") == "0";

    /// <summary>Why the session bus is unavailable (null while connected or before the first attempt).</summary>
    internal string? SessionBusError { get; private set; }
    /// <summary>Our unique name on the session bus, once connected.</summary>
    internal string? SessionBusName => _bus?.UniqueName;
    /// <summary>Where <see cref="Appearance"/> came from: "portal color-scheme=N", or "default Light: reason".</summary>
    internal string AppearanceSource { get; private set; } = "not read yet";
    /// <summary>The portal's color-scheme value (0 no preference, 1 dark, 2 light), null when it could not be read.</summary>
    internal uint? ColorScheme { get; private set; }
    /// <summary>Where <see cref="ScrollbarSettings"/> came from, for logs.</summary>
    internal string ScrollbarSettingsSource { get; private set; } = "not read yet";

    /// <summary>The session bus connection, opened on first use (reopened if it closed). Null with <see cref="SessionBusError"/> set when
    /// there is no bus (or GPX_LINUX_PORTAL=0). Thread-safe; handlers run on the UI thread.</summary>
    internal DBusConnection? SessionBus()
    {
        lock (_busLock)
        {
            if (_bus is { IsConnected: true }) return _bus;
            if (_disposed) { SessionBusError = "platform disposed"; return null; }
            if (PortalsDisabled) { SessionBusError = "disabled by GPX_LINUX_PORTAL=0"; return null; }
            _bus?.Dispose();
            _bus = null; _chooser = null;
            try
            {
                _bus = DBusConnection.ConnectSessionBus(_dispatcher.DispatchOnMainThread, TimeSpan.FromSeconds(2));
                SessionBusError = null;
            }
            catch (Exception e) when (e is DBusErrorException or DBusAuthException or DBusProtocolException or IOException or System.Net.Sockets.SocketException)
            {
                SessionBusError = e.Message;
            }
            return _bus;
        }
    }

    XdgFileChooser Chooser()
    {
        var bus = SessionBus() ?? throw new PortalNotFoundException(Portal.FilePickerMissing + " (" + SessionBusError + ")");
        lock (_busLock) return _chooser ??= new XdgFileChooser(bus);
    }

    /// <summary>Parent for portal dialogs: "x11:&lt;xid&gt;" of the keyboard-focused X11 window. Empty on Wayland or if no X11 window is focused.</summary>
    internal string PortalParentWindow => _backend.PortalParentWindow;

    /// <summary>Open dialog through org.freedesktop.portal.FileChooser.OpenFile (modal to the focused window). Completes on the UI thread
    /// with the chosen paths or null when the user cancels. The task also fails if the portal leaves the bus or the connection closes.</summary>
    /// <exception cref="Gpx.Platform.Linux.PortalNotFoundException">The session bus, portal, or file chooser is unavailable.</exception>
    internal Task<IReadOnlyList<string>?> PromptForPaths(PathPromptOptions options)
    {
        string parent = PortalParentWindow;
        return OnUiThread(Task.Run(() => Chooser().OpenFileAsync(parent, options)));
    }

    /// <summary>Save dialog through org.freedesktop.portal.FileChooser.SaveFile (current_folder = directory, current_name =
    /// suggestedName). Same completion rules as <see cref="PromptForPaths"/>.</summary>
    /// <exception cref="Gpx.Platform.Linux.PortalNotFoundException">The session bus, portal, or file chooser is unavailable.</exception>
    internal Task<string?> PromptForNewPath(string directory, string? suggestedName = null)
    {
        string parent = PortalParentWindow;
        return OnUiThread(Task.Run(() => Chooser().SaveFileAsync(parent, directory, suggestedName)));
    }

    /// <summary>Closes open portal dialogs (Request.Close); their prompts complete with null. For tests and app shutdown.</summary>
    internal void ClosePortalDialogs() { lock (_busLock) _chooser?.CloseAll(); }

    /// <summary>Portal dialogs waiting for the user.</summary>
    internal int OpenPortalDialogs { get { lock (_busLock) return _chooser?.ActiveRequests ?? 0; } }

    Task<T> OnUiThread<T>(Task<T> work)
    {
        var tcs = new TaskCompletionSource<T>();
        work.ContinueWith(t => _dispatcher.DispatchOnMainThread(() =>
        {
            if (t.IsFaulted) tcs.TrySetException(t.Exception!.InnerExceptions);
            else if (t.IsCanceled) tcs.TrySetCanceled();
            else tcs.TrySetResult(t.Result);
        }), TaskScheduler.Default);
        return tcs.Task;
    }

    /// <summary>Light/Dark from the portal's org.freedesktop.appearance color-scheme (1 = Dark, else Light, as upstream). The first
    /// read connects in the background and waits for it at most 250 ms; until it arrives (or without a portal) this is Light.</summary>
    internal WindowAppearance Appearance
    {
        get
        {
            var init = StartAppearanceWatch();
            if (Volatile.Read(ref _appearance) < 0) init.Wait(TimeSpan.FromMilliseconds(250));
            _appearanceObserved = true;
            return Volatile.Read(ref _appearance) == 1 ? WindowAppearance.Dark : WindowAppearance.Light;
        }
    }

    /// <summary>Registers a callback (UI thread) for color-scheme changes (portal SettingChanged), and starts watching.</summary>
    internal void OnAppearanceChange(Action callback)
    {
        _onAppearance.Add(callback);
        StartAppearanceWatch();
    }

    Task StartAppearanceWatch()
    {
        lock (_busLock)
            return _appearanceInit ??= Task.Run(() =>
            {
                var bus = SessionBus();
                if (bus is null) { AppearanceSource = "default Light: " + SessionBusError; return; }
                try { SetColorScheme(XdgSettings.ReadColorScheme(bus, TimeSpan.FromSeconds(1))); }
                catch (Exception e) when (e is DBusErrorException or DBusProtocolException or InvalidCastException or FormatException or OverflowException)
                { AppearanceSource = "default Light: " + e.Message; }
                try { _appearanceWatch = XdgSettings.WatchColorScheme(bus, SetColorScheme); }
                catch (DBusErrorException e) { AppearanceSource += " (no change watch: " + e.Message + ")"; }
            });
    }

    void SetColorScheme(uint scheme)
    {
        ColorScheme = scheme;
        AppearanceSource = "portal color-scheme=" + scheme;
        int v = Portal.AppearanceFromColorScheme(scheme) == WindowAppearance.Dark ? 1 : 0;
        int old = Interlocked.Exchange(ref _appearance, v);
        int seen = old < 0 ? 0 : old;
        if (seen != v && (old >= 0 || _appearanceObserved))
            _dispatcher.DispatchOnMainThread(() => { foreach (var cb in _onAppearance.ToArray()) { try { cb(); } catch (Exception e) { ReportException("OnAppearanceChange", e); } } });
    }

    static ScrollbarSettings UnpackScrollbars(int mask) =>
        new(AutoHide: (mask & 1) != 0, TrackClick: (mask & 2) != 0 ? ScrollbarTrackClick.JumpToClick : ScrollbarTrackClick.Page);

    static int PackScrollbars(ScrollbarSettings s) =>
        (s.AutoHide ? 1 : 0) | (s.TrackClick == ScrollbarTrackClick.JumpToClick ? 2 : 0);

    /// <summary>Scrollbar preferences from GTK_OVERLAY_SCROLLING, xdg-desktop-portal (org.gnome.desktop.interface overlay-scrolling /
    /// gtk-primary-button-warps-slider), and GTK settings.ini. Waits at most 250 ms on the first read (same budget as Appearance).</summary>
    internal ScrollbarSettings ScrollbarSettings
    {
        get
        {
            var init = StartScrollbarSettingsWatch();
            if (Volatile.Read(ref _scrollbarMask) < 0) init.Wait(TimeSpan.FromMilliseconds(250));
            _scrollbarObserved = true;
            int mask = Volatile.Read(ref _scrollbarMask);
            return mask < 0 ? ScrollbarSettings.Default : UnpackScrollbars(mask);
        }
    }

    internal void OnScrollbarSettingsChange(Action callback)
    {
        _onScrollbarSettings.Add(callback);
        StartScrollbarSettingsWatch();
    }

    Task StartScrollbarSettingsWatch()
    {
        lock (_busLock)
            return _scrollbarInit ??= Task.Run(() =>
            {
                var (envOverlay, iniOverlay, iniWarp) = GtkScrollbarSettings.ReadLocal();
                _gtkEnvOverlay = envOverlay;
                bool autoHide = envOverlay ?? iniOverlay ?? false;
                bool warp = iniWarp ?? false;
                string autoSrc = envOverlay is not null ? "GTK_OVERLAY_SCROLLING" : iniOverlay is not null ? "gtk settings.ini" : "default";
                string warpSrc = iniWarp is not null ? "gtk settings.ini" : "default";

                var bus = SessionBus();
                if (bus is not null)
                {
                    if (envOverlay is null)
                    {
                        try
                        {
                            autoHide = XdgSettings.ReadOverlayScrolling(bus, TimeSpan.FromSeconds(1));
                            autoSrc = "portal overlay-scrolling";
                        }
                        catch (Exception e) when (e is DBusErrorException or DBusProtocolException or InvalidCastException or FormatException or OverflowException) { }
                    }
                    try
                    {
                        warp = XdgSettings.ReadPrimaryButtonWarpsSlider(bus, TimeSpan.FromSeconds(1));
                        warpSrc = "portal gtk-primary-button-warps-slider";
                    }
                    catch (Exception e) when (e is DBusErrorException or DBusProtocolException or InvalidCastException or FormatException or OverflowException) { }
                }

                ScrollbarSettingsSource = $"auto-hide={autoHide} ({autoSrc}), track-click={(warp ? "jump" : "page")} ({warpSrc})";
                ApplyScrollbarSettings(new ScrollbarSettings(autoHide, warp ? ScrollbarTrackClick.JumpToClick : ScrollbarTrackClick.Page));

                if (bus is null) return;
                try { _overlayScrollingWatch = XdgSettings.WatchOverlayScrolling(bus, OnPortalOverlayScrolling); }
                catch (DBusErrorException) { }
                try { _warpSliderWatch = XdgSettings.WatchPrimaryButtonWarpsSlider(bus, OnPortalWarpSlider); }
                catch (DBusErrorException) { }
            });
    }

    void OnPortalOverlayScrolling(bool overlay)
    {
        if (_gtkEnvOverlay is not null) return;
        int cur = Volatile.Read(ref _scrollbarMask);
        var next = (cur < 0 ? ScrollbarSettings.Default : UnpackScrollbars(cur)) with { AutoHide = overlay };
        ScrollbarSettingsSource = $"auto-hide={next.AutoHide} (portal overlay-scrolling), track-click={(next.TrackClick == ScrollbarTrackClick.JumpToClick ? "jump" : "page")}";
        ApplyScrollbarSettings(next);
    }

    void OnPortalWarpSlider(bool warp)
    {
        int cur = Volatile.Read(ref _scrollbarMask);
        var next = (cur < 0 ? ScrollbarSettings.Default : UnpackScrollbars(cur)) with { TrackClick = warp ? ScrollbarTrackClick.JumpToClick : ScrollbarTrackClick.Page };
        ScrollbarSettingsSource = $"auto-hide={next.AutoHide}, track-click={(warp ? "jump" : "page")} (portal gtk-primary-button-warps-slider)";
        ApplyScrollbarSettings(next);
    }

    void ApplyScrollbarSettings(ScrollbarSettings settings)
    {
        int v = PackScrollbars(settings);
        int old = Interlocked.Exchange(ref _scrollbarMask, v);
        int seen = old < 0 ? 0 : old;
        if (seen != v && (old >= 0 || _scrollbarObserved))
            _dispatcher.DispatchOnMainThread(() => { foreach (var cb in _onScrollbarSettings.ToArray()) { try { cb(); } catch (Exception e) { ReportException("OnScrollbarSettingsChange", e); } } });
    }

    void DisposeDesktopServices()
    {
        lock (_busLock)
        {
            _appearanceWatch?.Dispose();
            _overlayScrollingWatch?.Dispose();
            _warpSliderWatch?.Dispose();
            _chooser?.CloseAll();
            _bus?.Dispose();
            _bus = null; _chooser = null;
        }
    }

    /// <summary>Desktop facts for logs and results JSON: session bus, appearance, cursor theme, power mode, RandR events, pointer and
    /// keyboard backends, input method, display scale (and where it came from) and the AT-SPI accessibility state. Pass them to
    /// <see cref="LinuxEnvironment.Json"/> to write one evidence object.</summary>
    public IEnumerable<KeyValuePair<string, string>> DesktopFacts()
    {
        var cs = CursorSettings;
        yield return new("pointer_backend", PointerBackend);
        yield return new("keyboard_backend", KeyboardBackend);
        yield return new("input_method", InputMethod);
        yield return new("scale_factor", ScaleFactor.ToString(System.Globalization.CultureInfo.InvariantCulture));
        yield return new("scale_source", ScaleSource);
        yield return new("accessibility", AccessibilityState);
        yield return new("session_bus", SessionBusName ?? "unavailable: " + SessionBusError);
        yield return new("appearance", Appearance + " (" + AppearanceSource + ")");
        yield return new("scrollbar_settings", $"{ScrollbarSettings.AutoHide}/{ScrollbarSettings.TrackClick} ({ScrollbarSettingsSource})");
        yield return new("cursor_theme", $"{cs.Theme} ({cs.ThemeSource}), size {cs.Size} ({cs.SizeSource})");
        yield return new("cursor_arrow", CursorSource(CursorStyle.Arrow));
        yield return new("cursor_ibeam", CursorSource(CursorStyle.IBeam));
        yield return new("power_mode", CurrentPowerMode + " (" + PowerModeSource + ")");
        yield return new("randr_change_events", RandREventBase < 0 ? "not selected" : RandREventBase == 0 ? "no RandR" : "selected, event base " + RandREventBase);
    }
}
