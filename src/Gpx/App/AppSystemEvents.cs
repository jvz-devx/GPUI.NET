namespace Gpx;

/// <summary>App-wide platform changes: appearance, keyboard layout, thermal state, power mode and displays (App.System.cs,
/// App.Displays.cs). Each change runs in a batch: every open window handles it first, then the app's observers.
/// Talks only to <see cref="AppCore"/>, never to another app unit (GPA008).</summary>
internal sealed class AppSystemEvents
{
    readonly AppCore _core;
    readonly List<SubEntry> _appearance = new(), _keyboardLayout = new(), _scrollbarSettings = new(), _thermalState = new(), _powerMode = new(), _displays = new();
    List<(uint Id, Bounds Bounds, float RefreshHz)> _displaySnapshot;

    internal AppSystemEvents(AppCore core, IPlatformBackend platform)
    {
        _core = core;
        platform.OnAppearanceChange(() => core.Batch(() => NotifyWindowsThenObservers(static w => w.PlatformAppearanceChanged(), _appearance)));
        platform.OnKeyboardLayoutChange(() => core.Batch(() => core.RunListObservers(_keyboardLayout)));
        platform.OnScrollbarSettingsChange(() => core.Batch(() => NotifyWindowsThenObservers(static w => w.PlatformScrollbarSettingsChanged(), _scrollbarSettings)));
        platform.OnThermalStateChange(() => core.Batch(() => NotifyWindowsThenObservers(static w => w.RetryDeferredFrameNow(), _thermalState)));
        platform.OnPowerModeChange(() => core.Batch(() => NotifyWindowsThenObservers(static w => w.RetryDeferredFrameNow(), _powerMode)));
        _displaySnapshot = ReadDisplays(platform);
        platform.OnDisplaysChange(() => core.Batch(DisplaysChanged));
    }

    internal Subscription ObserveAppearance(Action<App> f, EntitySlot? owner) => _core.AddListObserver(_appearance, f, owner);
    internal Subscription ObserveKeyboardLayout(Action<App> f, EntitySlot? owner) => _core.AddListObserver(_keyboardLayout, f, owner);
    internal Subscription ObserveScrollbarSettings(Action<App> f, EntitySlot? owner) => _core.AddListObserver(_scrollbarSettings, f, owner);
    internal Subscription OnThermalStateChange(Action<App> f, EntitySlot? owner) => _core.AddListObserver(_thermalState, f, owner);
    internal Subscription OnPowerModeChange(Action<App> f, EntitySlot? owner) => _core.AddListObserver(_powerMode, f, owner);
    internal Subscription ObserveDisplays(Action<DisplayEvent, App> f, EntitySlot? owner) =>
        _core.AddListObserver(_displays, (arg, app) => f((DisplayEvent)arg!, app), owner);

    /// <summary>An app-wide platform change: each window handles it, then the app's observers run. On a thermal or power-mode
    /// change, frames waiting out a limit are re-checked at once (a lifted limit must not delay them).</summary>
    void NotifyWindowsThenObservers(Action<Window> notify, List<SubEntry> observers)
    {
        var errors = new CallbackErrors();
        var windows = _core.Windows;
        for (int i = 0; i < windows.Count; i++)
        {
            var window = windows[i];
            errors.Run(() => notify(window));
        }
        _core.RunListObservers(observers, null, ref errors);
        errors.ThrowPrimary();
    }

    static List<(uint Id, Bounds Bounds, float RefreshHz)> ReadDisplays(IPlatformBackend p) => [.. p.Displays.Select(d => (d.Id, d.Bounds, d.RefreshHz))];

    /// <summary>Compares the platform's displays with the last snapshot and reports removed, then added or changed displays to the
    /// display observers (GPUI: App::displays_changed / display_events). Bounds and refresh rate count as changes, as upstream.</summary>
    internal void DisplaysChanged()
    {
        var previous = _displaySnapshot;
        var current = ReadDisplays(_core.Platform);
        _displaySnapshot = current;
        var events = new List<DisplayEvent>();
        foreach (var p in previous) if (!current.Exists(c => c.Id == p.Id)) events.Add(new DisplayEvent(DisplayEventKind.Removed, p.Id));
        foreach (var c in current)
        {
            int i = previous.FindIndex(p => p.Id == c.Id);
            if (i < 0) { events.Add(new DisplayEvent(DisplayEventKind.Added, c.Id)); continue; }
            var changes = DisplayChanges.None;
            if (previous[i].Bounds != c.Bounds) changes |= DisplayChanges.Bounds;
            if (previous[i].RefreshHz != c.RefreshHz) changes |= DisplayChanges.RefreshRate;
            if (changes != DisplayChanges.None) events.Add(new DisplayEvent(DisplayEventKind.Changed, c.Id, changes));
        }
        var errors = new CallbackErrors();
        foreach (var change in events) _core.RunListObservers(_displays, change, ref errors);
        errors.ThrowPrimary();
    }
}
