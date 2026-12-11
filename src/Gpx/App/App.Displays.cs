// Display hot-plug observers and open_with_system. GPUI: App::observe_displays, DisplayEvent, DisplayChanges
// (gpui/src/app.rs, gpui/src/platform.rs) and App::open_with_system (@7c643f45). Behaviour mirrored, code written fresh.
namespace Gpx;

/// <summary>What happened to a display (see <see cref="DisplayEvent"/>).</summary>
public enum DisplayEventKind
{
    /// <summary>A display was connected.</summary>
    Added,
    /// <summary>A display was disconnected; the platform moves windows on it to another display.</summary>
    Removed,
    /// <summary>A connected display's bounds or refresh rate changed (<see cref="DisplayEvent.Changes"/> says which).</summary>
    Changed,
}

/// <summary>Which properties of a display a <see cref="DisplayEventKind.Changed"/> event reports (GPUI: DisplayChanges).</summary>
[Flags]
public enum DisplayChanges
{
    /// <summary>Nothing (Added and Removed events).</summary>
    None = 0,
    /// <summary><see cref="PlatformDisplay.Bounds"/> changed.</summary>
    Bounds = 1,
    /// <summary><see cref="PlatformDisplay.RefreshHz"/> changed (GPUI: REFRESH_INTERVAL).</summary>
    RefreshRate = 2,
}

/// <summary>One display that was added, removed or changed; <see cref="App.ObserveDisplays(Action{DisplayEvent, App})"/> callbacks receive it (GPUI: DisplayEvent).</summary>
/// <param name="Kind">Added, removed or changed.</param>
/// <param name="DisplayId">The display (<see cref="PlatformDisplay.Id"/>).</param>
/// <param name="Changes">For Changed: which properties changed; None otherwise.</param>
public readonly record struct DisplayEvent(DisplayEventKind Kind, uint DisplayId, DisplayChanges Changes = DisplayChanges.None);

public partial class App
{
    /// <summary>
    /// Calls f on the main thread for every display that was connected, disconnected or whose bounds or refresh rate changed (GPUI:
    /// observe_displays). Removed displays are reported first, then added and changed ones. Read <see cref="Displays"/> inside f for
    /// the new state. Platforms report changes through IPlatformBackend.OnDisplaysChange; the headless platform simulates them.
    /// </summary>
    /// <param name="f">Called on the UI thread once per changed display.</param>
    /// <returns>A subscription: dispose it to stop. Made through a <see cref="Context{T}"/>, it also ends when that entity is released.</returns>
    /// <exception cref="InvalidOperationException">Called off the UI thread.</exception>
    public Subscription ObserveDisplays(Action<DisplayEvent, App> f)
    {
        Core.CheckThread("ObserveDisplays");
        return Core.AddListObserver(Core.DisplayObservers, (arg, app) => f((DisplayEvent)arg!, app), OwnerSlot);
    }

    /// <summary>Opens a file or directory with the system's default application (GPUI: open_with_system). Returns at once; the platform
    /// launches the application in the background. Throws ArgumentException for an empty path.</summary>
    /// <param name="path">The file or directory to open.</param>
    /// <exception cref="ArgumentException"><paramref name="path"/> is null or empty.</exception>
    /// <exception cref="InvalidOperationException">Called off the UI thread.</exception>
    public void OpenWithSystem(string path)
    {
        Core.CheckThread(nameof(OpenWithSystem));
        if (string.IsNullOrEmpty(path)) throw new ArgumentException("OpenWithSystem needs a path. Fix: pass the file or directory to open.", nameof(path));
        Core.Platform.OpenWithSystem(path);
    }
}
