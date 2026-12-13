// App-level system services. GPUI: App::window_appearance,
// observe_window_appearance (per window), displays/primary_display/find_display, open_url, reveal_path, prompt_for_paths,
// prompt_for_new_path, keyboard_layout/on_keyboard_layout_change, should_auto_hide_scrollbars (gpui/src/app.rs).
namespace Gpx;

public partial class App
{
    /// <summary>App-wide light/dark appearance (GPUI: window_appearance).</summary>
    public WindowAppearance Appearance => Core.Platform.Appearance;
    /// <summary>Calls f on the main thread after the system (or app) appearance changed. Windows whose appearance changed re-render
    /// and run their <see cref="Window.ObserveAppearance(Action{Window, App})"/> observers first.</summary>
    /// <param name="f">Called on the UI thread after each appearance change; read <see cref="Appearance"/> inside it.</param>
    /// <returns>A subscription: dispose it to stop. Made through a <see cref="Context{T}"/>, it also ends when that entity is released.</returns>
    /// <exception cref="InvalidOperationException">Called off the UI thread.</exception>
    public Subscription ObserveAppearance(Action<App> f) => Core.ObserveAppearance(f, OwnerSlot);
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
    /// <param name="id">A display id from <see cref="PlatformDisplay.Id"/>.</param>
    /// <returns>The connected display with that id, or null when none has it.</returns>
    public PlatformDisplay? FindDisplay(uint id)
    {
        foreach (var d in Core.Platform.Displays) if (d.Id == id) return d;
        return null;
    }
    /// <summary>
    /// Bounds of size centered on a display's visible area (GPUI: Bounds::centered): the display with displayId, else the primary
    /// display; at the origin when the platform reports no displays. Use it for WindowOptions.Bounds.
    /// </summary>
    /// <param name="size">The window size in logical pixels.</param>
    /// <param name="displayId">The display to center on; null, or an id no connected display has, means the primary display.</param>
    /// <returns>Bounds of <paramref name="size"/> in screen coordinates (logical pixels), centered on the display's visible area (the
    /// area without the menu bar and dock or taskbar). The bounds can extend past that area when <paramref name="size"/> is larger.</returns>
    public Bounds CenteredBounds(Size size, uint? displayId = null)
    {
        var d = (displayId is { } id ? FindDisplay(id) : null) ?? PrimaryDisplay;
        if (d is null) return new Bounds(Point.Zero, size);
        var v = d.VisibleBounds;
        return new Bounds(new Point(v.Left + (v.Width - size.Width) / 2, v.Top + (v.Height - size.Height) / 2), size);
    }
    /// <summary>Opens an absolute URL with the system handler (GPUI: open_url). Throws ArgumentException for a relative or malformed URL.</summary>
    /// <param name="url">An absolute URI, scheme included (https://, mailto:, file:///...).</param>
    /// <exception cref="ArgumentException"><paramref name="url"/> is null, relative or malformed.</exception>
    /// <exception cref="InvalidOperationException">Called off the UI thread.</exception>
    public void OpenUrl(string url)
    {
        Core.CheckThread(nameof(OpenUrl));
        if (!Uri.TryCreate(url, UriKind.Absolute, out _))
            throw new ArgumentException($"'{url}' is not an absolute URL. Fix: include the scheme, e.g. https://example.com or file:///path.", nameof(url));
        Core.Platform.OpenUrl(url);
    }
    /// <summary>Shows a file or directory in the file manager (GPUI: reveal_path).</summary>
    /// <param name="path">The file or directory to show.</param>
    /// <exception cref="InvalidOperationException">Called off the UI thread.</exception>
    public void RevealPath(string path) { Core.CheckThread(nameof(RevealPath)); Core.Platform.RevealPath(path); }
    /// <summary>Shows an open panel (GPUI: prompt_for_paths). Completes with null when cancelled; await it inside cx.Spawn.</summary>
    /// <param name="options">Whether files, directories or several items may be chosen, the start directory and the prompt text.</param>
    /// <returns>A task that completes with the chosen paths, or with null when the user cancelled.</returns>
    /// <exception cref="InvalidOperationException">Called off the UI thread.</exception>
    public Task<IReadOnlyList<string>?> PromptForPaths(PathPromptOptions options) { Core.CheckThread(nameof(PromptForPaths)); return Core.Platform.PromptForPaths(options); }
    /// <summary>Shows a save panel (GPUI: prompt_for_new_path). Completes with null when cancelled.</summary>
    /// <param name="directory">The directory the panel starts in.</param>
    /// <param name="suggestedName">The file name filled in at the start, or null for none.</param>
    /// <returns>A task that completes with the chosen path, or with null when the user cancelled.</returns>
    /// <exception cref="InvalidOperationException">Called off the UI thread.</exception>
    public Task<string?> PromptForNewPath(string directory, string? suggestedName = null)
    {
        Core.CheckThread(nameof(PromptForNewPath));
        return Core.Platform.PromptForNewPath(directory, suggestedName);
    }
    /// <summary>Current keyboard layout (GPUI: keyboard_layout).</summary>
    public KeyboardLayout KeyboardLayout => Core.Platform.KeyboardLayout;
    /// <summary>Calls f on the main thread after the keyboard layout changed (GPUI: on_keyboard_layout_change).</summary>
    /// <param name="f">Called on the UI thread after each layout change; read <see cref="KeyboardLayout"/> inside it.</param>
    /// <returns>A subscription: dispose it to stop. Made through a <see cref="Context{T}"/>, it also ends when that entity is released.</returns>
    /// <exception cref="InvalidOperationException">Called off the UI thread.</exception>
    public Subscription ObserveKeyboardLayout(Action<App> f) => Core.ObserveKeyboardLayout(f, OwnerSlot);
    /// <summary>True when the system wants overlay (auto-hiding) scrollbars (GPUI: should_auto_hide_scrollbars).</summary>
    public bool ShouldAutoHideScrollbars => Core.Platform.ScrollbarSettings.AutoHide;
    /// <summary>System scrollbar preferences (auto-hide and track-click behavior).</summary>
    public ScrollbarSettings ScrollbarSettings => Core.Platform.ScrollbarSettings;
    /// <summary>Calls f on the main thread after the platform's scrollbar settings changed. Open windows repaint their scrollbars first.</summary>
    /// <param name="f">Called on the UI thread after each change; read <see cref="ScrollbarSettings"/> inside it.</param>
    /// <returns>A subscription: dispose it to stop. Made through a <see cref="Context{T}"/>, it also ends when that entity is released.</returns>
    /// <exception cref="InvalidOperationException">Called off the UI thread.</exception>
    public Subscription ObserveScrollbarSettings(Action<App> f) => Core.ObserveScrollbarSettings(f, OwnerSlot);

    /// <summary>The system's thermal pressure (GPUI: thermal_state). Windows limit their frame rate at Serious and Critical
    /// (WindowOptions.ThermalFrameInterval).</summary>
    public ThermalState ThermalState => Core.Platform.ThermalState;
    /// <summary>Calls f on the main thread after the platform reported a thermal-state change (GPUI: on_thermal_state_change). Read
    /// <see cref="ThermalState"/> inside f.</summary>
    /// <param name="f">Called on the UI thread after each reported change.</param>
    /// <returns>A subscription: dispose it to stop. Made through a <see cref="Context{T}"/>, it also ends when that entity is released.</returns>
    /// <exception cref="InvalidOperationException">Called off the UI thread.</exception>
    public Subscription OnThermalStateChange(Action<App> f) => Core.OnThermalStateChange(f, OwnerSlot);
    /// <summary>The OS energy/performance preference, or Unknown (GPUI: power_mode). Windows limit their frame rate in LowPower
    /// (WindowOptions.LowPowerFrameInterval).</summary>
    public PowerMode PowerMode => Core.Platform.PowerMode;
    /// <summary>Calls f on the main thread after the platform reported a power-mode change (.NET extension; upstream updates its cached
    /// power_mode from the same platform callback without app observers).</summary>
    /// <param name="f">Called on the UI thread after each reported change; read <see cref="PowerMode"/> inside it.</param>
    /// <returns>A subscription: dispose it to stop. Made through a <see cref="Context{T}"/>, it also ends when that entity is released.</returns>
    /// <exception cref="InvalidOperationException">Called off the UI thread.</exception>
    public Subscription OnPowerModeChange(Action<App> f) => Core.OnPowerModeChange(f, OwnerSlot);

    /// <summary>The app-wide record of native window tab groups (GPUI: the SystemWindowTabController global).</summary>
    public SystemWindowTabController SystemWindowTabs => Core.WindowTabs;
    /// <summary>Calls f (deferred to the end of the current update) after the recorded tab groups, order, titles or visibility
    /// changed (GPUI: observe_global::&lt;SystemWindowTabController&gt;). Called on a Context, it stops when that entity is released,
    /// like upstream's Context::observe_global.</summary>
    public Subscription ObserveSystemWindowTabs(Action<App> f) => Core.WindowTabs.Observe(f, OwnerSlot);

    // ---- clipboard (GPUI App::read_from_clipboard, write_to_clipboard, read_from_clipboard_async, read_from_primary, write_to_primary,
    // read_from_find_pasteboard, write_to_find_pasteboard)
    /// <summary>The clipboard as a typed item (text with metadata, an image, or file paths), or null when empty (GPUI: read_from_clipboard).</summary>
    /// <returns>The clipboard contents, or null when the clipboard is empty.</returns>
    /// <exception cref="InvalidOperationException">Called off the UI thread.</exception>
    public ClipboardItem? ReadFromClipboard() { Core.CheckThread(nameof(ReadFromClipboard)); return Core.Platform.ReadFromClipboard(); }
    /// <summary>Reads the clipboard, completing once the contents are available (GPUI: read_from_clipboard_async). Prefer it in code that
    /// can await: platforms whose clipboard is asynchronous or permission-gated fail the task with ClipboardReadException.</summary>
    /// <returns>A task that completes with the clipboard contents or null; on platforms that refuse the read it faults with
    /// ClipboardReadException.</returns>
    /// <exception cref="InvalidOperationException">Called off the UI thread.</exception>
    public Task<ClipboardItem?> ReadFromClipboardAsync() { Core.CheckThread(nameof(ReadFromClipboardAsync)); return Core.Platform.ReadFromClipboardAsync(); }
    /// <summary>Replaces the clipboard with item (GPUI: write_to_clipboard).</summary>
    /// <param name="item">The new clipboard contents; a string converts to a text item implicitly.</param>
    /// <exception cref="InvalidOperationException">Called off the UI thread.</exception>
    public void WriteToClipboard(ClipboardItem item) { Core.CheckThread(nameof(WriteToClipboard)); Core.Platform.WriteToClipboard(item); }
    /// <summary>The X11/Wayland PRIMARY selection (the text selected last, pasted with the middle button), or null (GPUI: read_from_primary).
    /// Linux only: upstream compiles it on Linux/FreeBSD only; Gpx has it everywhere and returns null where there is no primary
    /// selection (macOS, Windows).</summary>
    /// <returns>The PRIMARY selection, or null when it is empty or the platform has none.</returns>
    /// <exception cref="InvalidOperationException">Called off the UI thread.</exception>
    public ClipboardItem? ReadFromPrimary() { Core.CheckThread(nameof(ReadFromPrimary)); return Core.Platform.ReadFromPrimary(); }
    /// <summary>Takes the PRIMARY selection with item (GPUI: write_to_primary). Linux only; ignored on other platforms.</summary>
    /// <param name="item">The new selection contents.</param>
    /// <exception cref="InvalidOperationException">Called off the UI thread.</exception>
    public void WriteToPrimary(ClipboardItem item) { Core.CheckThread(nameof(WriteToPrimary)); Core.Platform.WriteToPrimary(item); }
    /// <summary>The PRIMARY selection as text, or null (see <see cref="ReadFromPrimary"/>).</summary>
    /// <returns>The PRIMARY selection's text, or null.</returns>
    /// <exception cref="InvalidOperationException">Called off the UI thread.</exception>
    public string? ReadPrimaryText() { Core.CheckThread(nameof(ReadPrimaryText)); return Core.Platform.ReadPrimaryText(); }
    /// <summary>Takes the PRIMARY selection with text (see <see cref="WriteToPrimary"/>).</summary>
    /// <param name="text">The new selection text.</param>
    /// <exception cref="InvalidOperationException">Called off the UI thread.</exception>
    public void WritePrimaryText(string text) { Core.CheckThread(nameof(WritePrimaryText)); Core.Platform.WritePrimaryText(text); }
    /// <summary>The macOS Find pasteboard, through which apps share the current search string, or null (GPUI: read_from_find_pasteboard;
    /// macOS only, null elsewhere).</summary>
    /// <returns>The Find pasteboard contents, or null (always null outside macOS).</returns>
    /// <exception cref="InvalidOperationException">Called off the UI thread.</exception>
    public ClipboardItem? ReadFromFindPasteboard() { Core.CheckThread(nameof(ReadFromFindPasteboard)); return Core.Platform.ReadFromFindPasteboard(); }
    /// <summary>Writes the macOS Find pasteboard (GPUI: write_to_find_pasteboard; macOS only, ignored elsewhere).</summary>
    /// <param name="item">The new Find pasteboard contents.</param>
    /// <exception cref="InvalidOperationException">Called off the UI thread.</exception>
    public void WriteToFindPasteboard(ClipboardItem item) { Core.CheckThread(nameof(WriteToFindPasteboard)); Core.Platform.WriteToFindPasteboard(item); }

    /// <summary>Sets the Dock icon menu (GPUI: set_dock_menu). Choosing an item dispatches its action like an app menu item.</summary>
    /// <param name="items">The menu items, in order.</param>
    /// <exception cref="InvalidOperationException">Called off the UI thread.</exception>
    public void SetDockMenu(IReadOnlyList<PlatformMenuItem> items) { Core.CheckThread(nameof(SetDockMenu)); Core.Platform.SetDockMenu(items); }

    /// <summary>
    /// Whether a menu item for action should be enabled (GPUI: the app's menu-command validation): true when a listener for it exists
    /// on the active window's focused path or at App level, the same route menu dispatch takes. The platform asks this before it
    /// shows a menu.
    /// </summary>
    /// <param name="action">The action a menu item dispatches.</param>
    /// <returns>True when a listener on the active window's focus path (or, with no active window, the first window's) or an App-level
    /// listener would handle <paramref name="action"/>.</returns>
    /// <exception cref="InvalidOperationException">Called off the UI thread.</exception>
    public bool IsMenuActionAvailable(IAction action)
    {
        Core.CheckThread(nameof(IsMenuActionAvailable));
        var w = ActiveWindow ?? (Windows.Count > 0 ? Windows[0] : null);
        return w is not null ? w.IsActionAvailable(action, this) : GlobalActionListeners(action.GetType()).Length > 0;
    }
}
