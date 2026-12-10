using System.Runtime.InteropServices;
using Gpx.Platform.Mac.Native;

namespace Gpx.Platform.Mac;

// Window chrome as gpui_macos window.rs @7c643f45 implements it; docs/WINDOW-CHROME.md lists per-member behavior and gaps.
internal sealed unsafe partial class MacWindow
{
    static string ReadString(Func<nint, int> call)
    {
        int n = call(0);
        if (n <= 0) return "";
        var buf = new char[n];
        fixed (char* b = buf) n = Math.Min(n, call((nint)b));
        return new string(buf, 0, n);
    }

    public string Title => _closed || _native == 0 ? "" : ReadString(b => N.gpx_window_get_title(_native, (char*)b, b == 0 ? 0 : int.MaxValue));
    public bool IsResizable => _options.Resizable && _options.Kind != WindowKind.PopUp;
    public bool IsMinimizable => _options.Minimizable && _options.Kind is WindowKind.Normal or WindowKind.Floating;
    public void SetDocumentPath(string? path)
    {
        if (_closed || _native == 0) return;
        var p = path ?? "";
        fixed (char* c = p) N.gpx_window_set_document_path(_native, c, p.Length);
    }
    public string? DocumentPath
    {
        get
        {
            if (_closed || _native == 0) return null;
            var s = ReadString(b => N.gpx_window_get_document_path(_native, (char*)b, b == 0 ? 0 : int.MaxValue));
            return s.Length == 0 ? null : s;
        }
    }

    /// <summary>NSGlobalDomain "AppleActionOnDoubleClick", or "" when never changed (AppKit then zooms). Gpx never writes user defaults.</summary>
    public static string TitlebarDoubleClickSetting => ReadString(b => N.gpx_titlebar_double_click_action((char*)b, b == 0 ? 0 : int.MaxValue));

    public void TitlebarDoubleClick(bool resizable, bool minimizable) => PerformTitlebarAction(TitlebarDoubleClickSetting, resizable, minimizable);

    /// <summary>"Fill" uses the public zoom: (upstream calls the private _zoomFill:). Synchronous, unlike upstream, which defers to the
    /// next run-loop turn.</summary>
    internal string PerformTitlebarAction(string setting, bool resizable, bool minimizable)
    {
        if (_closed || _native == 0) return "none";
        if (_simpleFullscreen is not null) return "none";   // upstream titlebar_double_click does nothing in simple fullscreen
        switch (setting)
        {
            case "None": return "none";
            case "Minimize": if (!minimizable) return "none"; Minimize(); return "minimize";
            default: if (!resizable) return "none"; Zoom(); return "zoom";
        }
    }

    public void SetTrafficLightPosition(Point position) { if (!_closed && _native != 0) N.gpx_window_set_traffic_light_position(_native, position.X, position.Y); }
    public void SetNativeTitlebarVisible(bool visible) { if (!_closed && _native != 0) N.gpx_window_set_native_titlebar_visible(_native, visible ? 1 : 0); }
    /// <summary>Null when the window has no titlebar (pop-ups).</summary>
    public bool? NativeTitlebarHidden => _closed || _native == 0 ? null : N.gpx_window_titlebar_container_hidden(_native) switch { 1 => true, 0 => false, _ => null };

    public WindowControls WindowControls => new();
    /// <summary>RequestDecorations is ignored, as upstream.</summary>
    public Decorations Decorations => Decorations.Server;

    /// <summary>Not driven by the tests (visible outside the app).</summary>
    public void RequestAttention() { if (!_closed && _native != 0) N.gpx_window_request_attention(_native); }

    public WindowVisibility Visibility => !_closed && _native != 0 && N.gpx_window_visibility(_native) != 0 ? WindowVisibility.Visible : WindowVisibility.Hidden;
    public Action<WindowVisibility>? OnVisibilityChange { get; set; }
    internal void HandleVisibility(bool visible) { if (!_closed) OnVisibilityChange?.Invoke(visible ? WindowVisibility.Visible : WindowVisibility.Hidden); }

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
    public bool TabBarVisible => !_closed && _native != 0 && N.gpx_window_tab_bar_visible(_native) != 0;
    public void MergeAllWindows() { if (!_closed && _native != 0) N.gpx_window_merge_all_windows(_native); }
    public void MoveTabToNewWindow() { if (!_closed && _native != 0) N.gpx_window_move_tab_to_new_window(_native); }
    public Action<SystemWindowTabAction>? OnSystemWindowTabAction { get; set; }
    internal void HandleSystemWindowTabAction(SystemWindowTabAction action) { if (!_closed) OnSystemWindowTabAction?.Invoke(action); }
    /// <summary>[NSApp sendAction:to:from:] with this window as target; tests use it because menu targeting needs a key window, which a
    /// never-activated app lacks.</summary>
    internal bool SendSystemWindowTabAction(SystemWindowTabAction action) =>
        !_closed && _native != 0 && N.gpx_window_send_tab_action(_native, (int)action) != 0;
    /// <summary>Not driven by the tests (it takes over the window's space on screen).</summary>
    public void ToggleWindowTabOverview() { if (!_closed && _native != 0) N.gpx_window_toggle_tab_overview(_native); }
    string? _tabbingId;
    bool _tabbingSet;
    public string? TabbingIdentifier => _tabbingSet ? _tabbingId : _options.TabbingIdentifier is { Length: > 0 } t ? t : null;
    public void SetTabbingIdentifier(string? identifier)
    {
        if (_closed || _native == 0) return;
        _tabbingSet = true; _tabbingId = identifier;
        if (identifier is null) N.gpx_window_set_tabbing_identifier(_native, null, -1);
        else fixed (char* t = identifier) N.gpx_window_set_tabbing_identifier(_native, t, identifier.Length);
    }

    public byte[]? NativeWindowState()
    {
        if (_closed || _native == 0) return null;
        if (_simpleFullscreen is not null) return null;   // upstream native_window_state is None in simple fullscreen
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
    public void RestoreNativeWindowState(ReadOnlySpan<byte> state)
    {
        if (_closed || _native == 0 || state.IsEmpty) return;
        fixed (byte* d = state) N.gpx_window_restore_native_state(_native, d, state.Length);
    }
}
