using System.Runtime.InteropServices;
using Gpx.Platform.Mac.Native;

namespace Gpx.Platform.Mac;

/// <summary>Options for <see cref="MacPlatform"/>.</summary>
public sealed record MacPlatformOptions
{
    /// <summary>Name used in the default application menu ("About X", "Quit X"). Default: process name.</summary>
    public string? AppName { get; init; }
    /// <summary>Regular (Dock icon + menu bar), Accessory or Prohibited.</summary>
    public MacActivationPolicy ActivationPolicy { get; init; } = MacActivationPolicy.Regular;
    /// <summary>Default for windows that request Auto: "auto", "metal", "cg" (CPU drawing with a Metal atlas), or a registered
    /// factory name. GPX_RENDERER overrides both window and platform options. Built-in renderers require Metal.</summary>
    public string? Renderer { get; init; }
    /// <summary>Open windows without activating/keying them, ordered behind other windows (tests/smoke runs).
    /// Default: GPX_BACKGROUND=1 (or GPX_NO_ACTIVATE=1 unless GPX_BACKGROUND=0).</summary>
    public bool? Background { get; init; }
    /// <summary>Install the default App/Edit/Window menus at launch (replaced by any SetMenus call). Default true.</summary>
    public bool InstallDefaultMenus { get; init; } = true;
    /// <summary>Private named pasteboard used instead of the general pasteboard (tests, sandboxes). Default: GPX_PASTEBOARD_NAME, else
    /// the general pasteboard.</summary>
    public string? PasteboardName { get; init; }
    /// <summary>Private named pasteboard used instead of the system Find pasteboard. Default: GPX_FIND_PASTEBOARD_NAME, else
    /// "&lt;PasteboardName&gt;.find" when a private clipboard is in use (so tests never touch the user's Find pasteboard), else the system
    /// Find pasteboard.</summary>
    public string? FindPasteboardName { get; init; }
}

/// <summary>NSApplication activation policy.</summary>
public enum MacActivationPolicy
{
    /// <summary>Normal app: Dock icon and menu bar.</summary>
    Regular = 0,
    /// <summary>No Dock icon; can still show windows and become active (tests, tools).</summary>
    Accessory = 1,
    /// <summary>No Dock icon and never activates.</summary>
    Prohibited = 2,
}

/// <summary>
/// macOS AppKit platform: NSApplication run loop, main-thread dispatcher, windows rendered with Metal,
/// CoreText text system, menus, clipboard, cursors. Behavior mirrors gpui_macos/src/platform.rs; implementation is original.
/// </summary>
public sealed unsafe partial class MacPlatform : IPlatformBackend
{
    const string NoBuiltInMetal = "Built-in macOS rendering requires Metal; no built-in renderer is available";
    internal static MacPlatform? Current { get; private set; }

    readonly MacDispatcher _dispatcher;
    readonly Action _quitNative = N.gpx_app_quit;
    readonly Func<double, int> _pumpNative = N.gpx_app_pump;
    readonly Func<MetalContext?> _getBuiltInMetal = static () => MetalContext.Shared;
    MacTextSystem? _text;
    readonly List<Action> _onQuit = [], _onReopen = [];
    readonly List<IAction?> _menuActions = [];
    readonly List<MacWindow> _windows = [];
    Action? _onFinishLaunching;
    bool _menusSet;

    /// <summary>The options this platform was created with.</summary>
    internal MacPlatformOptions Options { get; }
    /// <inheritdoc/>
    public string Name => "macos-appkit-metal";
    /// <inheritdoc/>
    internal IPlatformDispatcher Dispatcher => _dispatcher;
    /// <inheritdoc/>
    internal IPlatformTextSystem TextSystem => _text ??= new MacTextSystem();
    /// <inheritdoc/>
    internal Action<IAction>? OnMenuAction { get; set; }
    /// <summary>Open windows (not yet closed), oldest first.</summary>
    internal IReadOnlyList<IPlatformWindow> Windows => _windows;
    /// <summary>Open windows with their concrete type, for tests and in-assembly callers.</summary>
    internal IReadOnlyList<MacWindow> NativeWindows => _windows;
    /// <summary>The most recently opened native window, for renderer readback and diagnostics.</summary>
    internal IPlatformWindow? LastOpenedPlatformWindow { get; private set; }

    /// <summary>Connected displays, primary first (screen coordinates: top-left of the primary display, y down).</summary>
    internal IReadOnlyList<PlatformDisplay> Displays
    {
        get
        {
            if (DisplaysOverride is { } simulated) return simulated();
            var buf = stackalloc GpxDisplay[16];
            int n = N.gpx_displays(buf, 16);
            var list = new PlatformDisplay[n];
            for (int i = 0; i < n; i++)
            {
                var d = buf[i];
                list[i] = new PlatformDisplay(d.Id, d.IsPrimary != 0, new Bounds(d.Bounds.X, d.Bounds.Y, d.Bounds.W, d.Bounds.H),
                    new Bounds(d.VisibleBounds.X, d.VisibleBounds.Y, d.VisibleBounds.W, d.VisibleBounds.H), d.Scale, d.RefreshHz);
            }
            return list;
        }
    }
    /// <summary>Last IAction delivered from a menu item (diagnostics).</summary>
    internal IAction? LastMenuAction { get; private set; }
    internal bool UseCoreGraphics => RendererRequest(Renderers.EnvironmentOverride, RendererPreference.Auto, Options.Renderer).UsesCpu;
    internal string? BuiltInFallbackReason { get; }
    internal MetalContext? BuiltInMetal => _getBuiltInMetal();
    internal bool Background { get; }
    internal IMacWindowStateOps WindowStateOps { get; set; } = NativeWindowStateOps.Instance;
    // A background app has no main window. Tests can supply their own sheet host.
    internal MacWindow? MainWindowForSheets { get; set; }

    /// <summary>Creates the AppKit platform: NSApplication setup (activation policy, menus, background mode) per <paramref name="options"/> (defaults when null). One instance per process is typical; <c>new MacPlatform()</c> is all a Hello app needs. <see cref="Run"/> starts the event loop.</summary>
    public MacPlatform(MacPlatformOptions? options = null)
    {
        _dispatcher = new MacDispatcher();
        Options = options ?? new MacPlatformOptions();
        Callbacks.EnsureInstalled();
        if (BuiltInMetal is null) BuiltInFallbackReason = NoBuiltInMetal;
        NoActivate = Environment.GetEnvironmentVariable("GPX_NO_ACTIVATE") == "1";
        Background = ResolveBackground(Options.Background, Environment.GetEnvironmentVariable("GPX_BACKGROUND"), NoActivate);
        // A private clipboard also makes the Find pasteboard private unless a name is given for it.
        var pb = NonEmpty(Options.PasteboardName) ?? NonEmpty(Environment.GetEnvironmentVariable("GPX_PASTEBOARD_NAME"));
        var findPb = NonEmpty(Options.FindPasteboardName) ?? NonEmpty(Environment.GetEnvironmentVariable("GPX_FIND_PASTEBOARD_NAME"))
            ?? (pb is null ? null : pb + ".find");
        if (pb is not null) UseClipboardPasteboard(pb);
        if (findPb is not null) UseFindPasteboard(findPb);
        N.gpx_app_init((int)Options.ActivationPolicy);
        // Visible-but-not-activated (GPX_NO_ACTIVATE=1 + background off): order windows front regardless of the active app.
        N.gpx_app_set_front_regardless(NoActivate && !Background ? 1 : 0);
        // Neither mode may activate the app: finish launching and check in with the window server before the first window (see
        // gpx_app_ensure_launched; without it the first window of a process launched by the frontmost app takes focus).
        N.gpx_app_set_no_activate(NoActivate || Background ? 1 : 0);
        Current = this;
        if (Environment.GetEnvironmentVariable("GPX_DEBUG") == "1")
            Console.Error.WriteLine("[gpx] diagnostics (GPX_DEBUG=1)\n" + Diagnostics);
    }

    internal MacPlatform(MacDispatcher dispatcher, Action quitNative, Func<double, int> pumpNative, MacPlatformOptions? options = null)
    {
        Options = options ?? new MacPlatformOptions();
        _dispatcher = dispatcher;
        _quitNative = quitNative;
        _pumpNative = pumpNative;
        _getBuiltInMetal = static () => null;
        BuiltInFallbackReason = NoBuiltInMetal;
    }

    internal static DesktopRendererRequest RendererRequest(string? environmentOverride, RendererPreference windowPreference,
        string? platformDefault) => DesktopRendererRequest.Parse(DesktopRendererRequest.Normalize(environmentOverride)
            ?? (windowPreference == RendererPreference.Auto ? platformDefault : null), windowPreference);

    /// <summary>Default built-in lane ("metal" or "coregraphics"), or "none" when Metal is unavailable. An external renderer may
    /// replace it per window; see <see cref="MacWindow.RendererInfo"/>.</summary>
    internal string RendererName => BuiltInFallbackReason is not null ? "none" : UseCoreGraphics ? "coregraphics" : "metal";
    /// <summary>Background mode: the option wins; else GPX_BACKGROUND=1 → on, GPX_BACKGROUND=0 → off (visible-but-not-activated:
    /// windows are ordered front without activating the app, so renderers that skip occluded windows, e.g. wgpu, present);
    /// else on when GPX_NO_ACTIVATE=1.</summary>
    internal static bool ResolveBackground(bool? option, string? env, bool noActivate)
        => option ?? env switch { "1" => true, "0" => false, _ => noActivate };
    /// <summary>GPX_NO_ACTIVATE=1: Activate() is a no-op and windows open in background mode unless GPX_BACKGROUND=0 (benchmarks, smoke runs).</summary>
    public bool NoActivate { get; }
    /// <summary>Renderer/backend/driver info (DX5). Also logged at startup with GPX_DEBUG=1.</summary>
    internal PlatformDiagnostics Diagnostics => MacDiagnostics.Collect(RendererName);

    /// <summary>Application name: <see cref="MacPlatformOptions.AppName"/>, else the executable name, else "Gpx".</summary>
    internal string AppName => Options.AppName ?? (Path.GetFileNameWithoutExtension(Environment.ProcessPath) is { Length: > 0 } n ? n : "Gpx");

    /// <inheritdoc/>
    internal void Run(Action onFinishLaunching)
    {
        if (!_dispatcher.IsMainThread) throw new InvalidOperationException("MacPlatform.Run must be called on the main thread");
        Current = this;
        _onFinishLaunching = onFinishLaunching;
        try { N.gpx_app_run(); }
        finally { _dispatcher.Shutdown(); N.gpx_clipboard_release(); s_pasteboardName = null; s_findPasteboardName = null; }
    }

    internal void HandleFinishLaunching()
    {
        if (Options.InstallDefaultMenus && !_menusSet) InstallMenus(DefaultMenus(AppName));
        var f = _onFinishLaunching; _onFinishLaunching = null;
        f?.Invoke();
    }

    internal void HandleWillTerminate()
    {
        _dispatcher.Shutdown();
        foreach (var cb in _onQuit.ToArray())
            try { cb(); } catch (Exception e) { MacDiagnostics.ReportException(e); }
    }

    internal void HandleReopen() { foreach (var cb in _onReopen.ToArray()) cb(); }

    internal void HandleMenuAction(int tag)
    {
        if (MenuActionForTag(tag) is not { } a) return;
        LastMenuAction = a;
        OnMenuAction?.Invoke(a);
    }

    // NSApp's menus are process-wide: their callbacks go to the platform that installed them (not MacPlatform.Current, which is the
    // newest instance).
    static MacPlatform? s_menuOwner;
    internal static MacPlatform? MenuOwner => s_menuOwner ?? Current;

    // Dock items use tags from DockTagBase so both menus can be installed independently.
    const int DockTagBase = 1 << 20;
    readonly List<IAction?> _dockActions = new();
    IAction? MenuActionForTag(int tag)
    {
        var (list, i) = tag >= DockTagBase ? (_dockActions, tag - DockTagBase) : (_menuActions, tag);
        return i >= 0 && i < list.Count ? list[i] : null;
    }

    /// <summary>Asked before a menu opens (validateMenuItem:): false disables the item (GPUI: on_validate_app_menu_command).</summary>
    internal Func<IAction, bool>? OnValidateMenuAction { get; set; }
    internal bool HandleMenuValidate(int tag) => MenuActionForTag(tag) is not { } a || OnValidateMenuAction?.Invoke(a) != false;

    /// <summary>Dock icon menu (GPUI: set_dock_menu). Items with an Action call OnMenuAction; OsAction items work as in SetMenus.</summary>
    internal void SetDockMenu(IReadOnlyList<PlatformMenuItem> items)
    {
        s_menuOwner = this;
        _dockActions.Clear();
        N.gpx_menu_begin_dock();
        foreach (var item in items) AddMenuItem(item, _dockActions, DockTagBase);
        N.gpx_menu_end();
    }

    /// <summary>The installed main menu (or Dock menu) after validation, one line per item:
    /// "Title key=s mods=cmd enabled=1 action=app:N|os:selector" (tests, diagnostics).</summary>
    internal static string DescribeMenus(bool dock = false)
    {
        int n = N.gpx_menu_describe(dock ? 1 : 0, null, 0);
        var buf = new char[Math.Max(n, 1)];
        fixed (char* b = buf) n = N.gpx_menu_describe(dock ? 1 : 0, b, buf.Length);
        return new string(buf, 0, Math.Min(n, buf.Length));
    }

    /// <summary>Invokes a menu item in-process the way AppKit does (NSMenu update + performActionForItemAtIndex:):
    /// "Menu/Item" or "dock:Item". 1 performed, -1 disabled by validation, -2 not found.</summary>
    internal static int PerformMenuItem(string path) { fixed (char* p = path) return N.gpx_menu_perform(p, path.Length); }

    /// <summary>Focus diagnostics as AppKit reports them: "app_active=0|1;key=&lt;title&gt;|-;main=&lt;title&gt;|-;front_is_self=0|1;policy=N;
    /// activations=N;dropped_requests=N" (NSApp.isActive, NSApp.keyWindow, NSApp.mainWindow, whether this process is the frontmost app,
    /// activation policy, <see cref="ActivationCount"/>, <see cref="DroppedActivationRequests"/>). Read-only; tests use it to state what an inactive (GPX_NO_ACTIVATE) app is given.</summary>
    internal static string DescribeFocus()
    {
        var buf = new char[512];
        int n;
        fixed (char* b = buf) n = N.gpx_app_focus_state(b, buf.Length);
        return new string(buf, 0, Math.Min(n, buf.Length));
    }

    /// <summary>How often this process became the active app (NSApplicationDidBecomeActiveNotification) since the platform was
    /// created. Stays 0 in the no-activation modes (GPX_NO_ACTIVATE / Background) unless something activated the app.</summary>
    internal static int ActivationCount => N.gpx_app_activation_count();
    /// <summary>Activation requests AppKit made on its own (e.g. NSAlert sheets call activateIgnoringOtherApps:) that the no-activation
    /// modes dropped. Explicit <see cref="Activate"/> calls are not gated (and are a no-op under GPX_NO_ACTIVATE).</summary>
    internal static int DroppedActivationRequests => N.gpx_app_activation_requests_dropped();

    /// <inheritdoc/>
    internal void Quit()
    {
        _dispatcher.Shutdown();
        _quitNative();
    }
    /// <inheritdoc/>
    internal void Activate(bool ignoringOtherApps) { if (!NoActivate) N.gpx_app_activate(ignoringOtherApps ? 1 : 0); }
    /// <inheritdoc/>
    internal void Hide() => N.gpx_app_hide();
    /// <inheritdoc/>
    internal void OnQuit(Action callback) => _onQuit.Add(callback);
    /// <inheritdoc/>
    internal void OnReopen(Action callback) => _onReopen.Add(callback);

    /// <inheritdoc/>
    internal IPlatformWindow OpenWindow(WindowOptions options)
    {
        // Upstream gpui_macos rejects WindowKind::AnchoredPopup in open_window (no native implementation on macOS).
        if (options.Kind == WindowKind.AnchoredPopup) throw new PopupNotSupportedException();
        var w = new MacWindow(this, options);
        _windows.Add(w);
        // Only a fully constructed window can start an AppKit fullscreen transition.
        if (options.StartState == WindowStartState.Fullscreen) w.ToggleFullscreen();
        LastOpenedPlatformWindow = w;
        return w;
    }
    internal void WindowGone(MacWindow w) { _windows.Remove(w); UpdateSecureEventInput(); }
    /// <summary>M3: re-evaluates secure event input (see MacSecureEventInput) after a window's key status or focused input changed.</summary>
    internal void UpdateSecureEventInput() => MacSecureEventInput.Update(_windows);

    /// <summary>Processes pending AppKit events without waiting for new input.</summary>
    public void PumpEvents() => PumpEvents(0);

    /// <summary>Processes AppKit events for up to <paramref name="seconds"/> without entering Run (tests/tools).</summary>
    internal int PumpEvents(double seconds) => _pumpNative(seconds);

    // ------------------------------------------------------------------ menus
    /// <summary>The menus installed when the app never calls SetMenus: App (About, Hide, Hide Others, Show All, Quit ⌘Q),
    /// Edit (Undo/Redo/Cut/Copy/Paste/Select All forwarded to the focused element as ⌘-keystrokes), Window.</summary>
    internal static IReadOnlyList<PlatformMenu> DefaultMenus(string appName) =>
    [
        new(appName, [
            new("About " + appName, OsAction: "about"),
            PlatformMenuItem.Separator,
            new("Services", OsAction: "services"),
            PlatformMenuItem.Separator,
            new("Hide " + appName, KeyEquivalent: "cmd-h", OsAction: "hide"),
            new("Hide Others", KeyEquivalent: "alt-cmd-h", OsAction: "hideOthers"),
            new("Show All", OsAction: "showAll"),
            PlatformMenuItem.Separator,
            new("Quit " + appName, KeyEquivalent: "cmd-q", OsAction: "quit"),
        ]),
        new("Edit", [
            new("Undo", KeyEquivalent: "cmd-z", OsAction: "undo"),
            new("Redo", KeyEquivalent: "shift-cmd-z", OsAction: "redo"),
            PlatformMenuItem.Separator,
            new("Cut", KeyEquivalent: "cmd-x", OsAction: "cut"),
            new("Copy", KeyEquivalent: "cmd-c", OsAction: "copy"),
            new("Paste", KeyEquivalent: "cmd-v", OsAction: "paste"),
            new("Select All", KeyEquivalent: "cmd-a", OsAction: "selectAll"),
        ]),
        new("Window", [
            new("Minimize", KeyEquivalent: "cmd-m", OsAction: "minimize"),
            new("Zoom", OsAction: "zoom"),
            new("Close Window", KeyEquivalent: "cmd-w", OsAction: "close"),
        ]),
    ];

    /// <inheritdoc/>
    internal void SetMenus(IReadOnlyList<PlatformMenu> menus)
    {
        _menusSet = true;
        InstallMenus(menus);
    }

    static int OsActionCode(string? os) => os switch
    {
        null or "" => 0,
        "quit" => 1, "hide" => 2, "hideOthers" or "hide_others" => 3, "showAll" or "show_all" => 4, "about" => 5,
        "minimize" => 6, "zoom" => 7, "close" => 8, "undo" => 9, "redo" => 10, "cut" => 11, "copy" => 12, "paste" => 13,
        "selectAll" or "select_all" => 14, "services" => 15, "fullscreen" or "toggleFullScreen" => 16,
        _ => throw new ArgumentException($"unknown OsAction '{os}'"),
    };

    void InstallMenus(IReadOnlyList<PlatformMenu> menus)
    {
        s_menuOwner = this;
        _menuActions.Clear();
        N.gpx_menu_begin();
        foreach (var menu in menus)
        {
            fixed (char* t = menu.Name) N.gpx_menu_add_menu(t, menu.Name.Length);
            foreach (var item in menu.Items) AddMenuItem(item, _menuActions, 0);
        }
        N.gpx_menu_end();
    }

    static void AddMenuItem(PlatformMenuItem item, List<IAction?> actions, int tagBase)
    {
                if (item.Action is null && item.OsAction is null && item.Title == "-") { N.gpx_menu_add_separator(); return; }
                string key = ""; uint mods = 0;
                if (!string.IsNullOrEmpty(item.KeyEquivalent))
                {
                    var ks = Keystroke.Parse(item.KeyEquivalent);
                    key = KeyEquivalentChar(ks.Key);
                    if (ks.Modifiers.Control) mods |= Ev.Ctrl;
                    if (ks.Modifiers.Alt) mods |= Ev.Alt;
                    if (ks.Modifiers.Shift) mods |= Ev.Shift;
                    if (ks.Modifiers.Platform) mods |= Ev.Cmd;
                    if (ks.Modifiers.Function) mods |= Ev.Fn;
                }
                int tag = tagBase + actions.Count;
                actions.Add(item.Action);
                fixed (char* t = item.Title)
                fixed (char* k = key)
                    N.gpx_menu_add_item(t, item.Title.Length, k, key.Length, mods, tag, OsActionCode(item.OsAction));
    }

    static string KeyEquivalentChar(string key) => key switch
    {
        "enter" => "\r", "tab" => "\t", "escape" => "\u001b", "backspace" => "\b", "space" => " ", "delete" => "\u007f",
        "up" => "", "down" => "", "left" => "", "right" => "",
        _ => key,
    };

    // ------------------------------------------------------------------ clipboard / cursor
    /// <inheritdoc/>
    internal string? ReadClipboardText()
    {
        ushort* text; int len;
        return N.gpx_clipboard_read(&text, &len) != 0 ? N.TakeString(text, len) : null;
    }

    /// <inheritdoc/>
    internal void WriteClipboardText(string text)
    {
        fixed (char* t = text) N.gpx_clipboard_write(t, text.Length);
    }

    CursorStyle? _cursor;
    /// <inheritdoc/>
    internal void SetCursorStyle(CursorStyle style)
    {
        if (_cursor == style) return;
        _cursor = style;
        N.gpx_cursor_set((int)style);
    }

    /// <summary>Which NSCursor a CursorStyle maps to, e.g. "crosshair|not-arrow" or "frameResize:topLeft|not-arrow" (tests/docs).</summary>
    internal static string DescribeCursor(CursorStyle style)
    {
        var buf = stackalloc byte[256];
        int n = N.gpx_cursor_describe((int)style, buf, 256);
        return n <= 0 ? "" : System.Text.Encoding.UTF8.GetString(buf, Math.Min(n, 255));
    }
}

/// <summary>Main-thread dispatcher over the GCD main queue (GPUI: MacDispatcher).</summary>
internal sealed class MacDispatcher : IPlatformDispatcher
{
    readonly DispatcherTimers _timers;
    readonly Func<bool> _isMainThread;

    internal MacDispatcher(TimeProvider? clock = null, Action<Action>? post = null, Func<bool>? isMainThread = null)
    {
        _timers = new DispatcherTimers(clock ?? TimeProvider.System, post ?? PostNative);
        _isMainThread = isMainThread ?? IsNativeMainThread;
    }

    static bool IsNativeMainThread() => N.gpx_is_main_thread() != 0;

    public bool IsMainThread => _isMainThread();
    public void DispatchOnMainThread(Action action) => _timers.Post(action);
    public void DispatchAfter(TimeSpan delay, Action action) => _timers.Schedule(delay, action);

    internal void Shutdown()
    {
        try { _timers.Close(); }
        finally
        {
            if (!_timers.Gate.IsHeldByCurrentThread) DispatcherLifecycle.Stop(this);
            else ThreadPool.UnsafeQueueUserWorkItem(static (MacDispatcher dispatcher) =>
            {
                lock (dispatcher._timers.Gate) { }
                DispatcherLifecycle.Stop(dispatcher);
            }, this, preferLocal: false);
        }
    }

    static void PostNative(Action action)
    {
        Interlocked.Increment(ref MacDiagnostics.s_pendingDispatch);
        N.gpx_dispatch_main(GCHandle.ToIntPtr(GCHandle.Alloc(action)));
    }
}
