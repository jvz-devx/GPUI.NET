// Window-level platform state (PARITY 2.1 / 3.3): screen position, minimized/maximized, display, appearance.
// GPUI: Window::bounds, is_maximized, display, appearance, observe_window_appearance (gpui/src/window.rs).
namespace Gpx;

public sealed partial class Window
{
    WindowAppearance _appearance;
    readonly List<SubEntry> _appearanceObservers = new();

    /// <summary>Content area in screen coordinates (logical px, origin at the top-left of the primary display, y down;
    /// GPUI: window.bounds()). Platforms that do not track position report origin 0.</summary>
    public Bounds ScreenBounds => PlatformWindow.ScreenBounds;
    /// <summary>Moves the window so its content area's top-left is at origin (screen coordinates).</summary>
    public void SetScreenPosition(Point origin) => PlatformWindow.SetScreenPosition(origin);
    /// <summary>Minimized to the Dock / taskbar (GPUI: is_minimized).</summary>
    public bool IsMinimized => PlatformWindow.IsMinimized;
    /// <summary>Zoomed / maximized (GPUI: is_maximized).</summary>
    public bool IsMaximized => PlatformWindow.IsMaximized;
    /// <summary>The display the window is mostly on (GPUI: window.display()), or null when the platform does not report displays.</summary>
    public PlatformDisplay? Display => _core.Root.FindDisplay(PlatformWindow.DisplayId);
    /// <summary>Changes how the window background shows through transparent pixels (GPUI: set_background_appearance).</summary>
    public void SetBackgroundAppearance(WindowBackgroundAppearance appearance) => PlatformWindow.SetBackgroundAppearance(appearance);
    /// <summary>Starts dragging the window with the current mouse-down (GPUI: start_window_move); for custom titlebars, call it
    /// from a mouse-down handler.</summary>
    public void StartWindowMove() => PlatformWindow.StartWindowMove();
    /// <summary>Marks the window's document as edited (macOS: dot in the close button; GPUI: set_window_edited).</summary>
    public void SetWindowEdited(bool edited) => PlatformWindow.SetEdited(edited);
    /// <summary>Whether the window is marked edited.</summary>
    public bool IsWindowEdited => PlatformWindow.IsEdited;
    /// <summary>The window's light/dark appearance (GPUI: window.appearance()).</summary>
    public WindowAppearance Appearance => _appearance;

    /// <summary>Calls f after the window's appearance changed (GPUI: observe_window_appearance). The window also re-renders.</summary>
    public Subscription ObserveAppearance(Action<Window, App> f) => AddObs(_appearanceObservers, f);
    internal Subscription AddAppearanceObserver(Action<Window, App> f) => AddObs(_appearanceObservers, f);

    /// <summary>App appearance changed: re-reads the window's appearance; on change re-renders and notifies observers.</summary>
    internal void PlatformAppearanceChanged()
    {
        if (IsClosed) return;
        var a = PlatformWindow.Appearance;
        if (a == _appearance) return;
        _appearance = a;
        MarkDirty(InvalidationKind.Appearance, null, a.ToString());
        RunObservers(_appearanceObservers);
    }
}
