// Window-level platform state (PARITY 2.1 / 3.3): screen position, minimized/maximized, display, appearance.
// GPUI: Window::bounds, is_maximized, display, appearance, observe_window_appearance (gpui/src/window.rs).
namespace Gpx;

/// <summary>A window's state and the bounds it returns to from maximized/fullscreen (GPUI: WindowBounds).</summary>
public readonly record struct WindowBounds(WindowStartState State, Bounds Restore);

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
    /// <summary>
    /// The window's state and restore bounds (GPUI: window_bounds()), for saving and reopening it the same way:
    /// <c>new WindowOptions { Bounds = wb.Restore, StartState = wb.State }</c>.
    /// </summary>
    public WindowBounds WindowBounds() => new(
        PlatformWindow.IsFullscreen ? WindowStartState.Fullscreen : PlatformWindow.IsMaximized ? WindowStartState.Maximized : WindowStartState.Windowed,
        PlatformWindow.RestoreBounds);
    /// <summary>Plays the system alert sound (GPUI: play_system_bell). Platforms without one do nothing.</summary>
    public void PlaySystemBell() => PlatformWindow.PlaySystemBell();
    /// <summary>Runs f with rem size set to rem (GPUI: with_rem_size); null keeps the current size. Rem-based lengths in elements
    /// laid out inside f use it.</summary>
    public R WithRemSize<R>(float? rem, Func<R> f)
    {
        if (rem is not { } r) return f();
        float prev = RemSize; RemSize = r;
        try { return f(); } finally { RemSize = prev; }
    }
    /// <summary>Runs f with rem size set to rem (GPUI: with_rem_size).</summary>
    public void WithRemSize(float? rem, Action f) => WithRemSize(rem, () => { f(); return 0; });
    /// <summary>Rounds a logical length to the device pixel grid (GPUI: pixel_snap).</summary>
    public float PixelSnap(float value) => MathF.Round(value * _scale) / _scale;
    /// <summary>Rounds a point to the device pixel grid (GPUI: pixel_snap_point).</summary>
    public Point PixelSnap(Point p) => new(PixelSnap(p.X), PixelSnap(p.Y));
    /// <summary>Rounds bounds to the device pixel grid: edges snap, so adjacent bounds stay adjacent (GPUI: pixel_snap_bounds).</summary>
    public Bounds PixelSnap(Bounds b)
    {
        float l = PixelSnap(b.Left), t = PixelSnap(b.Top), r = PixelSnap(b.Left + b.Width), btm = PixelSnap(b.Top + b.Height);
        return new Bounds(new Point(l, t), new Size(r - l, btm - t));
    }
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
