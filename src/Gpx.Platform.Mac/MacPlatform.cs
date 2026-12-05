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
    /// <summary>"metal" (default) or "cg" (CoreGraphics CPU fallback). Default comes from GPX_RENDERER.</summary>
    public string? Renderer { get; init; }
    /// <summary>Open windows without activating/keying them, ordered behind other windows (tests/smoke runs).
    /// Default: GPX_BACKGROUND=1.</summary>
    public bool? Background { get; init; }
    /// <summary>Install the default App/Edit/Window menus at launch (replaced by any SetMenus call). Default true.</summary>
    public bool InstallDefaultMenus { get; init; } = true;
}

public enum MacActivationPolicy { Regular = 0, Accessory = 1, Prohibited = 2 }

/// <summary>
/// macOS AppKit platform (agent A): NSApplication run loop, main-thread dispatcher, windows rendered with Metal,
/// CoreText text system, menus, clipboard, cursors. Behavior mirrors gpui_macos/src/platform.rs; implementation is original.
/// </summary>
public sealed unsafe partial class MacPlatform : IPlatform
{
    internal static MacPlatform? Current { get; private set; }

    readonly MacDispatcher _dispatcher = new();
    MacTextSystem? _text;
    readonly List<Action> _onQuit = [], _onReopen = [];
    readonly List<IAction?> _menuActions = [];
    readonly List<MacWindow> _windows = [];
    Action? _onFinishLaunching;
    bool _menusSet;

    public MacPlatformOptions Options { get; }
    public string Name => "macos-appkit-metal";
    public IPlatformDispatcher Dispatcher => _dispatcher;
    public IPlatformTextSystem TextSystem => _text ??= new MacTextSystem();
    public Action<IAction>? OnMenuAction { get; set; }
    /// <summary>Open windows (not yet closed).</summary>
    public IReadOnlyList<MacWindow> Windows => _windows;

    /// <summary>Connected displays, primary first (screen coordinates: top-left of the primary display, y down).</summary>
    public IReadOnlyList<PlatformDisplay> Displays
    {
        get
        {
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
    public IAction? LastMenuAction { get; private set; }
    internal bool UseCoreGraphics { get; }
    internal bool Background { get; }

    public MacPlatform(MacPlatformOptions? options = null)
    {
        Options = options ?? new MacPlatformOptions();
        Callbacks.EnsureInstalled();
        var renderer = (Options.Renderer ?? Environment.GetEnvironmentVariable("GPX_RENDERER"))?.Trim().ToLowerInvariant();
        // Other values (e.g. "wgpu") name a registered IRendererFactory; MacWindow resolves them per window.
        if (renderer is "cg" or "coregraphics") UseCoreGraphics = true;
        else if (MetalContext.Shared is null)
        {
            if (renderer == "metal")
                throw new PlatformNotSupportedException("GPX_RENDERER=metal but no Metal device is available (MTLCreateSystemDefaultDevice returned nil, or the shader library failed to load; see stderr). Unset GPX_RENDERER to fall back to CoreGraphics.");
            UseCoreGraphics = true;
            MacDiagnostics.FallbackReason = "Metal device unavailable";
            Console.Error.WriteLine("[gpx] Metal device unavailable: falling back to the CoreGraphics CPU renderer; set GPX_RENDERER=metal to fail instead.");
        }
        NoActivate = Environment.GetEnvironmentVariable("GPX_NO_ACTIVATE") == "1";
        Background = Options.Background ?? (Environment.GetEnvironmentVariable("GPX_BACKGROUND") == "1" || NoActivate);
        var pb = Environment.GetEnvironmentVariable("GPX_PASTEBOARD_NAME");
        if (!string.IsNullOrEmpty(pb))
            fixed (char* p = pb) N.gpx_clipboard_use_named(p, pb.Length);
        N.gpx_app_init((int)Options.ActivationPolicy);
        Current = this;
        if (Environment.GetEnvironmentVariable("GPX_DEBUG") == "1")
            Console.Error.WriteLine("[gpx] diagnostics (GPX_DEBUG=1)\n" + Diagnostics);
    }

    /// <summary>Built-in lane for new windows ("metal" or "coregraphics"); an external renderer (wgpu) may replace it per window
    /// — see MacWindow.RendererInfo.</summary>
    public string RendererName => UseCoreGraphics ? "coregraphics" : "metal";
    /// <summary>GPX_NO_ACTIVATE=1: Activate() is a no-op and windows open in background mode (benchmarks, smoke runs).</summary>
    public bool NoActivate { get; }
    /// <summary>Renderer/backend/driver info (DX5). Also logged at startup with GPX_DEBUG=1.</summary>
    public PlatformDiagnostics Diagnostics => MacDiagnostics.Collect(RendererName);
    /// <summary>Native live objects + AppKit handler counters.</summary>
    public static NativeCounters DebugCounters() => MacDiagnostics.Counters();

    public string AppName => Options.AppName ?? (Path.GetFileNameWithoutExtension(Environment.ProcessPath) is { Length: > 0 } n ? n : "Gpx");

    public void Run(Action onFinishLaunching)
    {
        if (!_dispatcher.IsMainThread) throw new InvalidOperationException("MacPlatform.Run must be called on the main thread");
        Current = this;
        _onFinishLaunching = onFinishLaunching;
        try { N.gpx_app_run(); }
        finally { N.gpx_clipboard_release(); }
    }

    internal void HandleFinishLaunching()
    {
        if (Options.InstallDefaultMenus && !_menusSet) InstallMenus(DefaultMenus(AppName));
        var f = _onFinishLaunching; _onFinishLaunching = null;
        f?.Invoke();
    }

    internal void HandleWillTerminate()
    {
        foreach (var cb in _onQuit.ToArray())
            try { cb(); } catch (Exception e) { MacDiagnostics.ReportException(e); }
    }

    internal void HandleReopen() { foreach (var cb in _onReopen.ToArray()) cb(); }

    internal void HandleMenuAction(int tag)
    {
        if (tag < 0 || tag >= _menuActions.Count || _menuActions[tag] is not { } a) return;
        LastMenuAction = a;
        OnMenuAction?.Invoke(a);
    }

    public void Quit() => N.gpx_app_quit();
    public void Activate(bool ignoringOtherApps) { if (!NoActivate) N.gpx_app_activate(ignoringOtherApps ? 1 : 0); }
    public void Hide() => N.gpx_app_hide();
    public void OnQuit(Action callback) => _onQuit.Add(callback);
    public void OnReopen(Action callback) => _onReopen.Add(callback);

    public IPlatformWindow OpenWindow(WindowOptions options)
    {
        var w = new MacWindow(this, options);
        _windows.Add(w);
        return w;
    }
    internal void WindowGone(MacWindow w) => _windows.Remove(w);

    /// <summary>Processes AppKit events for up to <paramref name="seconds"/> without entering Run (tests/tools).</summary>
    public int PumpEvents(double seconds) => N.gpx_app_pump(seconds);

    // ------------------------------------------------------------------ menus
    /// <summary>The menus installed when the app never calls SetMenus: App (About, Hide, Hide Others, Show All, Quit ⌘Q),
    /// Edit (Undo/Redo/Cut/Copy/Paste/Select All forwarded to the focused element as ⌘-keystrokes), Window.</summary>
    public static IReadOnlyList<PlatformMenu> DefaultMenus(string appName) =>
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

    public void SetMenus(IReadOnlyList<PlatformMenu> menus)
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
        _menuActions.Clear();
        N.gpx_menu_begin();
        foreach (var menu in menus)
        {
            fixed (char* t = menu.Name) N.gpx_menu_add_menu(t, menu.Name.Length);
            foreach (var item in menu.Items)
            {
                if (item.Action is null && item.OsAction is null && item.Title == "-") { N.gpx_menu_add_separator(); continue; }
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
                int tag = _menuActions.Count;
                _menuActions.Add(item.Action);
                fixed (char* t = item.Title)
                fixed (char* k = key)
                    N.gpx_menu_add_item(t, item.Title.Length, k, key.Length, mods, tag, OsActionCode(item.OsAction));
            }
        }
        N.gpx_menu_end();
    }

    static string KeyEquivalentChar(string key) => key switch
    {
        "enter" => "\r", "tab" => "\t", "escape" => "\u001b", "backspace" => "\b", "space" => " ", "delete" => "\u007f",
        "up" => "", "down" => "", "left" => "", "right" => "",
        _ => key,
    };

    // ------------------------------------------------------------------ clipboard / cursor
    public string? ReadClipboardText()
    {
        ushort* text; int len;
        return N.gpx_clipboard_read(&text, &len) != 0 ? N.TakeString(text, len) : null;
    }

    public void WriteClipboardText(string text)
    {
        fixed (char* t = text) N.gpx_clipboard_write(t, text.Length);
    }

    CursorStyle? _cursor;
    public void SetCursorStyle(CursorStyle style)
    {
        if (_cursor == style) return;
        _cursor = style;
        N.gpx_cursor_set((int)style);
    }
}

/// <summary>Main-thread dispatcher over the GCD main queue (GPUI: MacDispatcher).</summary>
internal sealed class MacDispatcher : IPlatformDispatcher
{
    public bool IsMainThread => N.gpx_is_main_thread() != 0;
    public void DispatchOnMainThread(Action action)
    {
        Interlocked.Increment(ref MacDiagnostics.s_pendingDispatch);
        N.gpx_dispatch_main(GCHandle.ToIntPtr(GCHandle.Alloc(action)));
    }
    public void DispatchAfter(TimeSpan delay, Action action)
    {
        Interlocked.Increment(ref MacDiagnostics.s_pendingDispatch);
        N.gpx_dispatch_after(Math.Max(0, delay.TotalSeconds), GCHandle.ToIntPtr(GCHandle.Alloc(action)));
    }
}
