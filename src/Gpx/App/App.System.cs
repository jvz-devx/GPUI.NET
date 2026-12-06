// App-level system services (PARITY 3.3; platform side is A's, core facade is B's). GPUI: App::window_appearance,
// observe_window_appearance (per window), displays/primary_display/find_display, open_url, reveal_path, prompt_for_paths,
// prompt_for_new_path, keyboard_layout/on_keyboard_layout_change, should_auto_hide_scrollbars (gpui/src/app.rs).
namespace Gpx;

public partial class App
{
    /// <summary>App-wide light/dark appearance (GPUI: window_appearance).</summary>
    public WindowAppearance Appearance => Core.Platform.Appearance;
    /// <summary>Calls f on the main thread after the system (or app) appearance changed. Windows whose appearance changed re-render
    /// and run their <see cref="Window.ObserveAppearance"/> observers first.</summary>
    public Subscription ObserveAppearance(Action<App> f) => Core.AddListObserver(Core.AppearanceObservers, f);
    /// <summary>Connected displays, primary first (GPUI: displays). Empty when the platform does not report them.</summary>
    public IReadOnlyList<PlatformDisplay> Displays => Core.Platform.Displays;
    /// <summary>The primary display (GPUI: primary_display), or null when unknown.</summary>
    public PlatformDisplay? PrimaryDisplay
    {
        get
        {
            var all = Core.Platform.Displays;
            foreach (var d in all) if (d.IsPrimary) return d;
            return all.Count > 0 ? all[0] : null;
        }
    }
    /// <summary>The display with id (GPUI: find_display), or null.</summary>
    public PlatformDisplay? FindDisplay(uint id)
    {
        foreach (var d in Core.Platform.Displays) if (d.Id == id) return d;
        return null;
    }
    /// <summary>
    /// Bounds of size centered on a display's visible area (GPUI: Bounds::centered): the display with displayId, else the primary
    /// display; at the origin when the platform reports no displays. Use it for WindowOptions.Bounds.
    /// </summary>
    public Bounds CenteredBounds(Size size, uint? displayId = null)
    {
        var d = (displayId is { } id ? FindDisplay(id) : null) ?? PrimaryDisplay;
        if (d is null) return new Bounds(Point.Zero, size);
        var v = d.VisibleBounds;
        return new Bounds(new Point(v.Left + (v.Width - size.Width) / 2, v.Top + (v.Height - size.Height) / 2), size);
    }
    /// <summary>Opens an absolute URL with the system handler (GPUI: open_url). Throws ArgumentException for a relative or malformed URL.</summary>
    public void OpenUrl(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out _))
            throw new ArgumentException($"'{url}' is not an absolute URL. Fix: include the scheme, e.g. https://example.com or file:///path.", nameof(url));
        Core.Platform.OpenUrl(url);
    }
    /// <summary>Shows a file or directory in the file manager (GPUI: reveal_path).</summary>
    public void RevealPath(string path) => Core.Platform.RevealPath(path);
    /// <summary>Shows an open panel (GPUI: prompt_for_paths). Completes with null when cancelled; await it inside cx.Spawn.</summary>
    public Task<IReadOnlyList<string>?> PromptForPaths(PathPromptOptions options) => Core.Platform.PromptForPaths(options);
    /// <summary>Shows a save panel (GPUI: prompt_for_new_path). Completes with null when cancelled.</summary>
    public Task<string?> PromptForNewPath(string directory, string? suggestedName = null) => Core.Platform.PromptForNewPath(directory, suggestedName);
    /// <summary>Current keyboard layout (GPUI: keyboard_layout).</summary>
    public KeyboardLayout KeyboardLayout => Core.Platform.KeyboardLayout;
    /// <summary>Calls f on the main thread after the keyboard layout changed (GPUI: on_keyboard_layout_change).</summary>
    public Subscription ObserveKeyboardLayout(Action<App> f) => Core.AddListObserver(Core.KeyboardLayoutObservers, f);
    /// <summary>True when the system wants overlay (auto-hiding) scrollbars (GPUI: should_auto_hide_scrollbars).</summary>
    public bool ShouldAutoHideScrollbars => Core.Platform.ShouldAutoHideScrollbars;

    /// <summary>Sets the Dock icon menu (GPUI: set_dock_menu). Choosing an item dispatches its action like an app menu item.</summary>
    public void SetDockMenu(IReadOnlyList<PlatformMenuItem> items) => Core.Platform.SetDockMenu(items);

    /// <summary>
    /// Whether a menu item for action should be enabled (GPUI: the app's menu-command validation): true when a listener for it exists
    /// on the active window's focused path or at App level, the same route menu dispatch takes. The platform asks this before it
    /// shows a menu.
    /// </summary>
    public bool IsMenuActionAvailable(IAction action)
    {
        var w = ActiveWindow ?? (Windows.Count > 0 ? Windows[0] : null);
        return w is not null ? w.IsActionAvailable(action, this) : GlobalActionListeners(action.GetType()).Length > 0;
    }
}
