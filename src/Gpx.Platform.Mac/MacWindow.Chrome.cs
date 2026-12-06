using System.Runtime.InteropServices;
using Gpx.Platform.Mac.Native;

namespace Gpx.Platform.Mac;

// M2 window chrome (lead, 2026-12-06). GPUI PlatformWindow members as gpui_macos window.rs @7c643f45 implements them; see
// docs/WINDOW-CHROME.md for each member's macOS behavior and what is not done.
public sealed unsafe partial class MacWindow
{
    static string ReadString(Func<nint, int> call)
    {
        int n = call(0);
        if (n <= 0) return "";
        var buf = new char[n];
        fixed (char* b = buf) n = Math.Min(n, call((nint)b));
        return new string(buf, 0, n);
    }

    /// <inheritdoc/>
    public string Title => _closed || _native == 0 ? "" : ReadString(b => N.gpx_window_get_title(_native, (char*)b, b == 0 ? 0 : int.MaxValue));
    /// <inheritdoc/>
    public bool IsResizable => _options.Resizable && _options.Kind != WindowKind.PopUp;
    /// <inheritdoc/>
    public bool IsMinimizable => _options.Minimizable && _options.Kind is WindowKind.Normal or WindowKind.Floating;
    /// <inheritdoc/>
    public void SetDocumentPath(string? path)
    {
        if (_closed || _native == 0) return;
        var p = path ?? "";
        fixed (char* c = p) N.gpx_window_set_document_path(_native, c, p.Length);
    }
    /// <inheritdoc/>
    public string? DocumentPath
    {
        get
        {
            if (_closed || _native == 0) return null;
            var s = ReadString(b => N.gpx_window_get_document_path(_native, (char*)b, b == 0 ? 0 : int.MaxValue));
            return s.Length == 0 ? null : s;
        }
    }

    /// <summary>The user's titlebar double-click setting (NSGlobalDomain "AppleActionOnDoubleClick": "Maximize", "Fill", "Minimize",
    /// "None"), or "" when it was never changed (AppKit then zooms). Read-only; Gpx never writes user defaults.</summary>
    public static string TitlebarDoubleClickSetting => ReadString(b => N.gpx_titlebar_double_click_action((char*)b, b == 0 ? 0 : int.MaxValue));

    /// <inheritdoc/>
    public void TitlebarDoubleClick(bool resizable, bool minimizable) => PerformTitlebarAction(TitlebarDoubleClickSetting, resizable, minimizable);

    /// <summary>What TitlebarDoubleClick does for a given setting value (upstream titlebar_double_click): "None" nothing; "Minimize"
    /// minimizes when minimizable; anything else ("Maximize", "Fill", unset) zooms when resizable. "Fill" uses the public zoom:
    /// (upstream calls the private _zoomFill:, which honors the tiling-margin setting). Returns the action taken: "zoom", "minimize"
    /// or "none". Synchronous (upstream defers it to the next run-loop turn).</summary>
    public string PerformTitlebarAction(string setting, bool resizable, bool minimizable)
    {
        if (_closed || _native == 0) return "none";
        if (_simpleFullscreen is not null) return "none";   // M5: upstream titlebar_double_click does nothing in simple fullscreen
        switch (setting)
        {
            case "None": return "none";
            case "Minimize": if (!minimizable) return "none"; Minimize(); return "minimize";
            default: if (!resizable) return "none"; Zoom(); return "zoom";
        }
    }

    /// <inheritdoc/>
    public void SetTrafficLightPosition(Point position) { if (!_closed && _native != 0) N.gpx_window_set_traffic_light_position(_native, position.X, position.Y); }
    /// <inheritdoc/>
    public void SetNativeTitlebarVisible(bool visible) { if (!_closed && _native != 0) N.gpx_window_set_native_titlebar_visible(_native, visible ? 1 : 0); }
    /// <summary>Whether the titlebar container view is hidden now (true/false), or null when the window has no titlebar (pop-ups).</summary>
    public bool? NativeTitlebarHidden => _closed || _native == 0 ? null : N.gpx_window_titlebar_container_hidden(_native) switch { 1 => true, 0 => false, _ => null };

    /// <summary>macOS: every control (upstream returns the default WindowControls; the buttons themselves follow the style mask).</summary>
    public WindowControls WindowControls => new();
    /// <summary>macOS: always Server (the system draws the frame); RequestDecorations is ignored, as upstream.</summary>
    public Decorations Decorations => Decorations.Server;

    /// <summary>Informational Dock bounce while the app is not active (upstream request_attention). Not driven by the tests (visible
    /// outside the app).</summary>
    public void RequestAttention() { if (!_closed && _native != 0) N.gpx_window_request_attention(_native); }

    /// <inheritdoc/>
    public WindowVisibility Visibility => !_closed && _native != 0 && N.gpx_window_visibility(_native) != 0 ? WindowVisibility.Visible : WindowVisibility.Hidden;
    /// <inheritdoc/>
    public Action<WindowVisibility>? OnVisibilityChange { get; set; }
    internal void HandleVisibility(bool visible) { if (!_closed) OnVisibilityChange?.Invoke(visible ? WindowVisibility.Visible : WindowVisibility.Hidden); }

    /// <inheritdoc/>
    public IReadOnlyList<IPlatformWindow>? TabbedWindows
    {
        get
        {
            if (_closed || _native == 0) return null;
            int n = N.gpx_window_tabbed_windows(_native, null, 0);
            if (n < 0) return null;
            var ctx = new nint[Math.Max(n, 1)];
            fixed (nint* c = ctx) n = Math.Min(n, N.gpx_window_tabbed_windows(_native, c, ctx.Length));
            var list = new List<IPlatformWindow>(n);
            for (int i = 0; i < n; i++)
                if (ctx[i] != 0 && GCHandle.FromIntPtr(ctx[i]).Target is MacWindow w) list.Add(w);
            return list;
        }
    }
    /// <inheritdoc/>
    public bool TabBarVisible => !_closed && _native != 0 && N.gpx_window_tab_bar_visible(_native) != 0;
    /// <inheritdoc/>
    public void MergeAllWindows() { if (!_closed && _native != 0) N.gpx_window_merge_all_windows(_native); }
    /// <inheritdoc/>
    public void MoveTabToNewWindow() { if (!_closed && _native != 0) N.gpx_window_move_tab_to_new_window(_native); }
    /// <inheritdoc/>
    public Action<SystemWindowTabAction>? OnSystemWindowTabAction { get; set; }
    internal void HandleSystemWindowTabAction(SystemWindowTabAction action) { if (!_closed) OnSystemWindowTabAction?.Invoke(action); }
    /// <summary>Sends a native tab action to this window with [NSApp sendAction:to:from:], the call a Window menu item makes once AppKit
    /// has chosen its target (the key window). AppKit performs it and the window reports it through OnSystemWindowTabAction. Tests use
    /// this because menu targeting needs a key window, which an app that is never activated does not have. Lane M.</summary>
    public bool SendSystemWindowTabAction(SystemWindowTabAction action) =>
        !_closed && _native != 0 && N.gpx_window_send_tab_action(_native, (int)action) != 0;
    /// <summary>Shows or hides the native tab overview. Not driven by the tests (it takes over the window's space on screen).</summary>
    public void ToggleWindowTabOverview() { if (!_closed && _native != 0) N.gpx_window_toggle_tab_overview(_native); }
    string? _tabbingId;
    bool _tabbingSet;
    /// <inheritdoc/>
    public string? TabbingIdentifier => _tabbingSet ? _tabbingId : _options.TabbingIdentifier is { Length: > 0 } t ? t : null;
    /// <inheritdoc/>
    public void SetTabbingIdentifier(string? identifier)
    {
        if (_closed || _native == 0) return;
        _tabbingSet = true; _tabbingId = identifier;
        if (identifier is null) N.gpx_window_set_tabbing_identifier(_native, null, -1);
        else fixed (char* t = identifier) N.gpx_window_set_tabbing_identifier(_native, t, identifier.Length);
    }

    /// <inheritdoc/>
    public byte[]? NativeWindowState()
    {
        if (_closed || _native == 0) return null;
        if (_simpleFullscreen is not null) return null;   // M5: upstream native_window_state is None in simple fullscreen
        for (int attempt = 0; attempt < 2; attempt++)
        {
            int n = N.gpx_window_native_state(_native, null, 0);
            if (n <= 0) return null;
            var data = new byte[n];
            int m;
            fixed (byte* d = data) m = N.gpx_window_native_state(_native, d, n);
            if (m == n) return data;
        }
        return null;
    }
    /// <inheritdoc/>
    public void RestoreNativeWindowState(ReadOnlySpan<byte> state)
    {
        if (_closed || _native == 0 || state.IsEmpty) return;
        fixed (byte* d = state) N.gpx_window_restore_native_state(_native, d, state.Length);
    }
}
