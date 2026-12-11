// Host contract shared by the macOS, Windows, Linux and headless implementations.
// The backend contract (IPlatformBackend, IPlatformWindow, IPlatformDispatcher, ...) is internal: only the in-tree platform
// packages implement it. Apps hold a platform through the opaque IPlatform handle.
namespace Gpx;

/// <summary>An opaque handle to a host platform (<c>new MacPlatform()</c>, <c>new WindowsPlatform()</c>, <c>new LinuxPlatform()</c>,
/// <c>new HeadlessPlatform()</c>). Pass it to <see cref="Application.New(IPlatform)"/>; the app reaches platform services through
/// <see cref="App"/>. Only the platform packages that ship with Gpx implement it.</summary>
public interface IPlatform
{
    /// <summary>Short id for logs/benchmarks, e.g. "macos-appkit-metal" or "headless".</summary>
    string Name { get; }
}

/// <summary>Host OS services: run loop, windows, text system, clipboard, menus.</summary>
internal interface IPlatformBackend : IPlatform
{
    /// <summary>Main-thread scheduling and the clock.</summary>
    IPlatformDispatcher Dispatcher { get; }
    /// <summary>Font loading, shaping and glyph rasterization.</summary>
    IPlatformTextSystem TextSystem { get; }
    /// <summary>Starts the native run loop and calls onFinishLaunching on the main thread. Returns after Quit().</summary>
    void Run(Action onFinishLaunching);
    /// <summary>Requests the run loop to stop; Run returns afterwards.</summary>
    void Quit();
    void Activate(bool ignoringOtherApps);
    void Hide();
    IPlatformWindow OpenWindow(WindowOptions options);
    /// <summary>Called when the app is about to quit (any reason).</summary>
    void OnQuit(Action callback);
    /// <summary>Called when the app is re-activated with no windows (Dock click on macOS).</summary>
    void OnReopen(Action callback);
    /// <summary>Installs the application menu bar. Selecting an item calls OnMenuAction with the item's action.</summary>
    void SetMenus(IReadOnlyList<PlatformMenu> menus);
    /// <summary>Set by the app; called when a menu item with an action is chosen.</summary>
    Action<IAction>? OnMenuAction { get; set; }
    /// <summary>Dock menu items (macOS Dock icon menu; GPUI: set_dock_menu). Selecting one calls OnMenuAction. Default: ignored.</summary>
    void SetDockMenu(IReadOnlyList<PlatformMenuItem> items) { }
    /// <summary>Decides whether an app menu item is enabled; asked before a menu is shown (GPUI: on_validate_app_menu_command).
    /// Default: not stored (items always enabled).</summary>
    Func<IAction, bool>? OnValidateMenuAction { get => null; set { } }
    /// <summary>Plain-text clipboard. On macOS the general pasteboard unless GPX_PASTEBOARD_NAME selects a private one.</summary>
    string? ReadClipboardText();
    /// <summary>Writes plain text to the clipboard (see ReadClipboardText for which pasteboard).</summary>
    void WriteClipboardText(string text);

    // Clipboard items (GPUI Platform read_from_clipboard / write_to_clipboard / read_from_clipboard_async /
    // read_from_find_pasteboard / write_to_find_pasteboard / read_from_primary / write_to_primary @7c643f45). Additive defaults: a
    // platform that only has plain text gets text items through ReadClipboardText/WriteClipboardText.
    /// <summary>The clipboard as a typed item: text with metadata, an image, or file paths (GPUI: read_from_clipboard). Default: the
    /// plain text as a one-string item, or null.</summary>
    ClipboardItem? ReadFromClipboard() => ReadClipboardText() is { } t ? ClipboardItem.FromString(t) : null;
    /// <summary>Replaces the clipboard with <paramref name="item"/> (GPUI: write_to_clipboard). No entries clears it. Default: writes
    /// <see cref="ClipboardItem.CombinedString"/> as plain text ("" for an empty item); image- or path-only items are ignored.</summary>
    void WriteToClipboard(ClipboardItem item)
    {
        if (item.Entries.Count == 0) WriteClipboardText("");
        else if (item.CombinedString() is { } s) WriteClipboardText(s.Text);
    }
    /// <summary>Reads the clipboard, completing once the contents are available (GPUI: read_from_clipboard_async). Platforms whose
    /// clipboard is asynchronous or permission-gated fail the task with <see cref="ClipboardReadException"/>. Default: a completed
    /// task with <see cref="ReadFromClipboard"/>.</summary>
    Task<ClipboardItem?> ReadFromClipboardAsync()
    {
        try { return Task.FromResult(ReadFromClipboard()); }
        catch (Exception e) { return Task.FromException<ClipboardItem?>(e); }
    }
    /// <summary>The macOS Find pasteboard, which apps share the current search string through (GPUI: read_from_find_pasteboard, macOS
    /// only). Default null (no find pasteboard).</summary>
    ClipboardItem? ReadFromFindPasteboard() => null;
    /// <summary>Writes the macOS Find pasteboard (GPUI: write_to_find_pasteboard, macOS only). Default: ignored.</summary>
    void WriteToFindPasteboard(ClipboardItem item) { }
    /// <summary>X11/Wayland PRIMARY selection as text (GPUI: read_from_primary, Linux only). Default null (no primary selection).
    /// </summary>
    string? ReadPrimaryText() => null;
    /// <summary>Owns the PRIMARY selection with text (GPUI: write_to_primary, Linux only). Default: ignored.</summary>
    void WritePrimaryText(string text) { }
    /// <summary>The PRIMARY selection as an item (GPUI: read_from_primary). Default: <see cref="ReadPrimaryText"/> as a text item.</summary>
    ClipboardItem? ReadFromPrimary() => ReadPrimaryText() is { } t ? ClipboardItem.FromString(t) : null;
    /// <summary>Writes the PRIMARY selection (GPUI: write_to_primary). Default: the item's combined string through WritePrimaryText.</summary>
    void WriteToPrimary(ClipboardItem item) { if (item.CombinedString() is { } s) WritePrimaryText(s.Text); }

    // Power and thermal state (GPUI Platform thermal_state / on_thermal_state_change / power_mode / on_power_mode_change).
    /// <summary>The system's thermal pressure (GPUI: thermal_state; macOS: NSProcessInfo.thermalState). Default Nominal.</summary>
    ThermalState ThermalState => ThermalState.Nominal;
    /// <summary>Called on the main thread, after the notification returned, whenever the platform reports a thermal-state change (GPUI:
    /// on_thermal_state_change). Read <see cref="ThermalState"/> in the callback. Default: never.</summary>
    void OnThermalStateChange(Action callback) { }
    /// <summary>The OS energy/performance preference (GPUI: power_mode; macOS: LowPower when NSProcessInfo.lowPowerModeEnabled, else
    /// Unknown because macOS does not tell Automatic from High Power). Default Unknown.</summary>
    PowerMode PowerMode => PowerMode.Unknown;
    /// <summary>Called on the main thread, after the notification returned, whenever the platform reports a power-mode change (GPUI:
    /// on_power_mode_change). Default: never.</summary>
    void OnPowerModeChange(Action callback) { }
    void SetCursorStyle(CursorStyle style);
    /// <summary>Whether recording input requires explicit consent. Only synthetic-input platforms should opt out.</summary>
    bool RequiresRecordingConsent => true;
    /// <summary>Whether the default quit mode follows the host desktop. When false, closing the last window keeps the app running.</summary>
    bool UsesDesktopQuitPolicy => true;
    /// <summary>Whether windows apply frame-rate limits by default.</summary>
    bool ThrottlesFramesByDefault => true;
    /// <summary>Connected displays, primary first (GPUI: displays/primary_display). Default empty.</summary>
    IReadOnlyList<PlatformDisplay> Displays => Array.Empty<PlatformDisplay>();
    /// <summary>Called on the main thread after a display was connected, disconnected or changed (GPUI: on_displays_changed). The app
    /// then re-reads <see cref="Displays"/> and reports the difference through App.ObserveDisplays. Default: never.</summary>
    void OnDisplaysChange(Action callback) { }

    // ---- system services (additive defaults so other platforms keep compiling)
    /// <summary>App-wide light/dark appearance (GPUI: window_appearance). Default Light.</summary>
    WindowAppearance Appearance => WindowAppearance.Light;
    /// <summary>Called on the main thread after the appearance changed (system setting or app override). Default: never.</summary>
    void OnAppearanceChange(Action callback) { }
    /// <summary>Opens a URL with the system handler (GPUI: open_url). Throws ArgumentException for a string that is not an absolute URL. Default no-op.</summary>
    void OpenUrl(string url) { }
    /// <summary>Shows a file or directory in the file manager (GPUI: reveal_path). Default no-op.</summary>
    void RevealPath(string path) { }
    /// <summary>Opens a file or directory with the system's default application, without waiting for it (GPUI: open_with_system).
    /// Default: ignored.</summary>
    void OpenWithSystem(string path) { }
    /// <summary>Open panel (GPUI: prompt_for_paths). Null when cancelled. Default: null (no UI).</summary>
    Task<IReadOnlyList<string>?> PromptForPaths(PathPromptOptions options) => Task.FromResult<IReadOnlyList<string>?>(null);
    /// <summary>Save panel (GPUI: prompt_for_new_path). Null when cancelled. Default: null (no UI).</summary>
    Task<string?> PromptForNewPath(string directory, string? suggestedName = null) => Task.FromResult<string?>(null);
    /// <summary>Current keyboard layout (GPUI: keyboard_layout). Default empty.</summary>
    KeyboardLayout KeyboardLayout => new("", "");
    /// <summary>Called on the main thread when the keyboard layout changes. Default: never.</summary>
    void OnKeyboardLayoutChange(Action callback) { }
    /// <summary>True when the system wants overlay (auto-hiding) scrollbars (GPUI: should_auto_hide_scrollbars). Default false.</summary>
    bool ShouldAutoHideScrollbars => false;
    /// <summary>Decodes an encoded image (PNG, JPEG, GIF/APNG frames, …) to straight-alpha RGBA frames; null if unsupported
    /// (GPUI decodes with the image crate; Mac: ImageIO). Default null.</summary>
    DecodedImage? DecodeImage(ReadOnlySpan<byte> data) => null;
    /// <summary>Rasterizes an SVG document to straight-alpha RGBA at the given pixel size; null if unsupported (GPUI: resvg;
    /// Mac: NSImage). Default null.</summary>
    RgbaImage? RasterizeSvg(ReadOnlySpan<byte> svg, IntSize size) => null;
    /// <summary>
    /// Rasterizes an SVG through an affine transform (GPUI: svg().with_transformation). unitToOutput maps the unit box (0,0)–(1,1), the
    /// box the two-argument overload fits the SVG into, to pixel coordinates of the returned image, which has the given size.
    /// Default: renders with the two-argument overload at the size the unit box maps to and resamples it in software
    /// (SvgTransformRaster: right geometry, bilinear edges). A platform with a vector rasterizer may override it for sharper rotated
    /// edges. Null if unsupported.
    /// </summary>
    RgbaImage? RasterizeSvg(ReadOnlySpan<byte> svg, IntSize size, TransformationMatrix unitToOutput) =>
        SvgTransformRaster.Rasterize(this, svg, size, unitToOutput);
}

/// <summary>Main-thread scheduling (GPUI: PlatformDispatcher). All UI state is single-threaded on the main thread.</summary>
internal interface IPlatformDispatcher
{
    bool IsMainThread { get; }
    /// <summary>Thread-safe. Queues action to run on the main thread (next run-loop turn).
    /// A closed dispatcher silently drops submissions. Headless remains open for manual pumping after Quit.</summary>
    void DispatchOnMainThread(Action action);
    /// <summary>Thread-safe. Runs action on the main thread no earlier than the requested delay.
    /// Due timers run in deadline order, with registration order breaking ties. Nonpositive delays count as zero.
    /// Headless runs timers when its virtual clock is advanced. A closed dispatcher silently drops submissions.</summary>
    /// <exception cref="ArgumentOutOfRangeException">The delay exceeds 4,294,967,294 milliseconds, or the Headless deadline
    /// would exceed the virtual clock's <see cref="TimeSpan.MaxValue"/>.</exception>
    void DispatchAfter(TimeSpan delay, Action action);
    /// <summary>Monotonic time (animations, timers). Default: the process Stopwatch. Headless: virtual time advanced by
    /// AdvanceClock.</summary>
    TimeSpan Now => System.Diagnostics.Stopwatch.GetElapsedTime(0);
}

internal static class DispatcherLifecycle
{
    static readonly System.Runtime.CompilerServices.ConditionalWeakTable<IPlatformDispatcher, CancellationTokenSource> Lifetimes = new();

    internal static CancellationToken ShutdownToken(IPlatformDispatcher dispatcher) => Lifetimes.GetOrCreateValue(dispatcher).Token;
    internal static void Stop(IPlatformDispatcher dispatcher) => Lifetimes.GetOrCreateValue(dispatcher).Cancel();
}

/// <summary>Kind of window.</summary>
public enum WindowKind { /** <summary>A regular titled window.</summary> */ Normal, /** <summary>A borderless pop-up above other windows.</summary> */ PopUp,
    /** <summary>A titled window that floats above normal windows (GPUI: WindowKind::Floating).</summary> */ Floating,
    /** <summary>A dialog (GPUI: WindowKind::Dialog). macOS: attached as a sheet to the app's main window when there is one, else a
    /// titled, non-minimizable window at normal level.</summary> */ Dialog,
    /** <summary>A platform-native popup positioned relative to a parent window (GPUI: WindowKind::AnchoredPopup); placement in
    /// <see cref="WindowOptions.Popup"/>, size from Bounds (origin ignored). Upstream implements it on Wayland only; macOS and the headless
    /// platform reject it with <see cref="PopupNotSupportedException"/> as upstream does, so callers fall back to an in-window
    /// <c>Ui.Anchored</c> overlay.</summary> */ AnchoredPopup }

/// <summary>The point of the anchor rectangle a native popup is anchored to (GPUI: popup::PopupAnchor).</summary>
public enum PopupAnchor
{
    /** <summary>Center of the rectangle.</summary> */ Center,
    /** <summary>Center of the top edge.</summary> */ Top,
    /** <summary>Center of the bottom edge.</summary> */ Bottom,
    /** <summary>Center of the left edge.</summary> */ Left,
    /** <summary>Center of the right edge.</summary> */ Right,
    /** <summary>Top-left corner.</summary> */ TopLeft,
    /** <summary>Bottom-left corner.</summary> */ BottomLeft,
    /** <summary>Top-right corner.</summary> */ TopRight,
    /** <summary>Bottom-right corner.</summary> */ BottomRight,
}

/// <summary>The direction a native popup extends away from its anchor point (GPUI: popup::PopupGravity).</summary>
public enum PopupGravity
{
    /** <summary>Centered over the anchor point.</summary> */ Center,
    /** <summary>Upwards.</summary> */ Top,
    /** <summary>Downwards.</summary> */ Bottom,
    /** <summary>To the left.</summary> */ Left,
    /** <summary>To the right.</summary> */ Right,
    /** <summary>Up and to the left.</summary> */ TopLeft,
    /** <summary>Down and to the left.</summary> */ BottomLeft,
    /** <summary>Up and to the right.</summary> */ TopRight,
    /** <summary>Down and to the right.</summary> */ BottomRight,
}

/// <summary>How the platform may adjust a native popup that would end up off-screen (GPUI: popup::PopupConstraintAdjustment). None:
/// placed exactly as requested.</summary>
[Flags]
public enum PopupConstraintAdjustment
{
    /** <summary>No adjustment.</summary> */ None = 0,
    /** <summary>May slide horizontally.</summary> */ SlideX = 1,
    /** <summary>May slide vertically.</summary> */ SlideY = 2,
    /** <summary>May flip anchor and gravity horizontally.</summary> */ FlipX = 4,
    /** <summary>May flip anchor and gravity vertically.</summary> */ FlipY = 8,
    /** <summary>May shrink horizontally.</summary> */ ResizeX = 16,
    /** <summary>May shrink vertically.</summary> */ ResizeY = 32,
}

/// <summary>Placement of a <see cref="WindowKind.AnchoredPopup"/> window (GPUI: popup::PopupOptions). Logical pixels.</summary>
/// <param name="Parent">The window the popup is anchored to.</param>
/// <param name="AnchorRect">The rectangle the popup is positioned against, in the parent window's coordinates (e.g. the bounds of the
/// button that opened a dropdown).</param>
/// <param name="Anchor">Which point of AnchorRect the popup attaches to.</param>
/// <param name="Gravity">Which way the popup extends from that point.</param>
/// <param name="ConstraintAdjustment">What the platform may change to keep it on-screen.</param>
/// <param name="Offset">Extra offset after anchoring.</param>
/// <param name="Grab">Menu-like input grab (keyboard focus, dismissed by clicks in other apps).</param>
public sealed record PopupOptions(AnyWindowHandle Parent, Bounds AnchorRect, PopupAnchor Anchor = PopupAnchor.Center,
    PopupGravity Gravity = PopupGravity.Center, PopupConstraintAdjustment ConstraintAdjustment = PopupConstraintAdjustment.None,
    Point Offset = default, bool Grab = false);

/// <summary>Thrown when a platform has no native <see cref="WindowKind.AnchoredPopup"/> (GPUI: PopupNotSupportedError). Fall back to an
/// in-window overlay (<c>Ui.Deferred(Ui.Anchored()...)</c>).</summary>
public sealed class PopupNotSupportedException : NotSupportedException
{
    /// <summary>Creates the exception with a message that names the window kind and the overlay alternative.</summary>
    public PopupNotSupportedException() : base("this platform cannot open WindowKind.AnchoredPopup windows; use an in-window overlay instead") { }
}

/// <summary>A native tab action from the system Window menu or its shortcuts (GPUI PlatformWindow on_move_tab_to_new_window,
/// on_merge_all_windows, on_select_next_tab, on_select_previous_tab, on_toggle_tab_bar).</summary>
public enum SystemWindowTabAction
{
    /** <summary>Window &gt; Move Tab to New Window.</summary> */ MoveTabToNewWindow,
    /** <summary>Window &gt; Merge All Windows.</summary> */ MergeAllWindows,
    /** <summary>Window &gt; Show Next Tab (Ctrl-Tab).</summary> */ SelectNextTab,
    /** <summary>Window &gt; Show Previous Tab (Ctrl-Shift-Tab).</summary> */ SelectPreviousTab,
    /** <summary>View &gt; Show/Hide Tab Bar.</summary> */ ToggleTabBar,
}

/// <summary>How the window background shows through transparent pixels (GPUI: WindowBackgroundAppearance).</summary>
public enum WindowBackgroundAppearance { /** <summary>Opaque: BackgroundColor fills the window.</summary> */ Opaque,
    /** <summary>Transparent: the desktop shows where the scene's alpha is below 1.</summary> */ Transparent,
    /** <summary>Transparent with the system blur behind it (macOS: NSVisualEffectView, behind-window blending).</summary> */ Blurred }

/// <summary>Titlebar options (GPUI: TitlebarOptions). The title text is WindowOptions.Title.</summary>
/// <param name="AppearsTransparent">Content extends under a transparent titlebar; the title text is hidden.</param>
/// <param name="TrafficLightPosition">Top-left of the window buttons (close/minimize/zoom) in window logical px, or null for the default.</param>
public sealed record TitlebarOptions(bool AppearsTransparent = false, Point? TrafficLightPosition = null);

/// <summary>Options for opening a window (GPUI: WindowOptions). Bounds are logical pixels; null = platform default centered.</summary>
public sealed record WindowOptions
{
    /// <summary>Window title.</summary>
    public string Title { get; init; } = "Gpx";
    /// <summary>Window icon for X11, in straight-alpha RGBA8. Defaults to null. Other platforms ignore it.</summary>
    public RgbaImage? Icon { get; init; }
    /// <summary>Content bounds in screen coordinates, or null for the platform default (centered).</summary>
    public Bounds? Bounds { get; init; }
    /// <summary>Minimum content size, if any.</summary>
    public Size? MinSize { get; init; }
    /// <summary>Make the window key (active) when opened.</summary>
    public bool Focus { get; init; } = true;
    /// <summary>Show the window when opened.</summary>
    public bool Show { get; init; } = true;
    /// <summary>The user can resize the window.</summary>
    public bool Resizable { get; init; } = true;
    /// <summary>The user can move the window.</summary>
    public bool Movable { get; init; } = true;
    /// <summary>Normal or pop-up window.</summary>
    public WindowKind Kind { get; init; } = WindowKind.Normal;
    /// <summary>Opaque background color the platform clears to before the scene (avoids flashes on resize).</summary>
    public Rgba BackgroundColor { get; init; } = Rgba.White;
    /// <summary>Renderer choice (see Renderer.cs). GPX_RENDERER env overrides it.</summary>
    public RendererPreference Renderer { get; init; } = RendererPreference.Auto;
    /// <summary>Opaque, transparent or blurred background (GPUI: window_background).</summary>
    public WindowBackgroundAppearance WindowBackground { get; init; } = WindowBackgroundAppearance.Opaque;
    /// <summary>Titlebar options; null = the standard titlebar (ignored for PopUp).</summary>
    public TitlebarOptions? Titlebar { get; init; }
    /// <summary>Open windowed, maximized or fullscreen (GPUI: WindowBounds::Windowed/Maximized/Fullscreen); Bounds is then the restore
    /// bounds.</summary>
    public WindowStartState StartState { get; init; } = WindowStartState.Windowed;
    /// <summary>Display to open on (PlatformDisplay.Id) when Bounds is null: the window is centered on it (GPUI: display_id). Null = the
    /// platform default.</summary>
    public uint? DisplayId { get; init; }
    /// <summary>The user can minimize the window (GPUI: is_minimizable).</summary>
    public bool Minimizable { get; init; } = true;
    /// <summary>Application id that desktop environments group windows by (GPUI: app_id; Linux/Wayland).</summary>
    public string? AppId { get; init; }
    /// <summary>Windows with the same identifier open as native tabs of each other (GPUI: tabbing_identifier; macOS).</summary>
    public string? TabbingIdentifier { get; init; }
    /// <summary>Server- or client-side decorations (GPUI: window_decorations; X11/Wayland, others may ignore it).</summary>
    public WindowDecorations Decorations { get; init; } = WindowDecorations.Server;
    /// <summary>Render in the Display P3 color space (GPUI: use_display_p3; macOS only: the window's CAMetalLayer is tagged Display P3, so
    /// scene colors are read as P3 values). Default false (sRGB).</summary>
    public bool UseDisplayP3 { get; init; }
    /// <summary>The app drags the window from its own titlebar (GPUI: app_owns_titlebar_drag; macOS only, other platforms ignore it).
    /// When true, the Mac view reports its full bounds as the rectangle AppKit must leave alone under the titlebar. Mouse-downs there
    /// reach the app at once: AppKit starts no window move of its own and does not hold the click back to check for a double click.
    /// Call <see cref="Window.StartWindowMove"/> from a mouse-down handler to move the window. Independent of <see cref="Movable"/>.
    /// Default false: the view reports an empty rectangle and AppKit's own titlebar dragging applies.</summary>
    public bool AppOwnsTitlebarDrag { get; init; }
    /// <summary>Placement of a <see cref="WindowKind.AnchoredPopup"/> window (GPUI: the PopupOptions inside WindowKind::AnchoredPopup);
    /// ignored for other kinds.</summary>
    public PopupOptions? Popup { get; init; }
    /// <summary>Shortest time between frames while the window is inactive without sustained high-rate input (GPUI: inactive_frame_interval;
    /// default 33.333 ms ≈ 30 fps; null disables the limit). The longest applicable limit wins (see <see cref="FrameIntervalPolicy"/>).
    /// The core frame loop applies this policy.
    /// </summary>
    public TimeSpan? InactiveFrameInterval { get; init; } = FrameIntervalPolicy.DefaultInactive;
    /// <summary>Shortest time between frames while the platform reports <see cref="PowerMode.LowPower"/> (GPUI: low_power_frame_interval;
    /// default 33.333 ms; null disables it).</summary>
    public TimeSpan? LowPowerFrameInterval { get; init; } = FrameIntervalPolicy.DefaultLowPower;
    /// <summary>Shortest time between frames at <see cref="ThermalState.Serious"/> or <see cref="ThermalState.Critical"/> (GPUI:
    /// thermal_frame_interval; default 16.667 ms ≈ 60 fps; null disables it).</summary>
    public TimeSpan? ThermalFrameInterval { get; init; } = FrameIntervalPolicy.DefaultThermal;
}

/// <summary>Whether the platform presents the window's frames (GPUI: WindowVisibility). Hidden = fully covered, minimized, or on a
/// sleeping display (macOS: NSWindow occlusion state).</summary>
public enum WindowVisibility
{
    /** <summary>At least part of the window is presented.</summary> */ Visible,
    /** <summary>No part of the window is presented.</summary> */ Hidden,
}

/// <summary>Window controls the platform supports (GPUI: WindowControls; default: all). Apps drawing client-side decorations show
/// only these buttons.</summary>
/// <param name="Fullscreen">The window can enter fullscreen.</param>
/// <param name="Maximize">The window can be maximized (zoomed).</param>
/// <param name="Minimize">The window can be minimized.</param>
/// <param name="WindowMenu">A window menu can be shown (Linux).</param>
public sealed record WindowControls(bool Fullscreen = true, bool Maximize = true, bool Minimize = true, bool WindowMenu = true);

/// <summary>Which edges of a client-decorated window are tiled against another window or the screen edge (GPUI: Tiling).</summary>
/// <param name="Top">Top edge tiled.</param>
/// <param name="Left">Left edge tiled.</param>
/// <param name="Right">Right edge tiled.</param>
/// <param name="Bottom">Bottom edge tiled.</param>
public readonly record struct Tiling(bool Top = false, bool Left = false, bool Right = false, bool Bottom = false);

/// <summary>The decorations a window actually has (GPUI: Decorations): Server (the system draws the frame) or Client with the window's
/// tiling. macOS always reports Server.</summary>
/// <param name="Kind">Server or Client.</param>
/// <param name="Tiling">Tiled edges (Client only).</param>
public readonly record struct Decorations(WindowDecorations Kind, Tiling Tiling = default)
{
    /// <summary>System-drawn decorations.</summary>
    public static Decorations Server => new(WindowDecorations.Server);
    /// <summary>App-drawn decorations with the given tiling.</summary>
    public static Decorations Client(Tiling tiling = default) => new(WindowDecorations.Client, tiling);
}

/// <summary>State a window opens in (GPUI: the WindowBounds variants).</summary>
public enum WindowStartState
{
    /** <summary>A normal window with WindowOptions.Bounds.</summary> */ Windowed,
    /** <summary>Maximized (zoomed); WindowOptions.Bounds is the restore size.</summary> */ Maximized,
    /** <summary>Fullscreen; WindowOptions.Bounds is the restore size.</summary> */ Fullscreen,
}

/// <summary>Who draws the window frame (GPUI: WindowDecorations).</summary>
public enum WindowDecorations
{
    /** <summary>The system draws the frame and titlebar.</summary> */ Server,
    /** <summary>The app draws them (client-side decorations).</summary> */ Client,
}

/// <summary>Frame request details (GPUI: RequestFrameOptions).</summary>
internal readonly record struct RequestFrameOptions(bool RequireMouseMoveUpdate, bool ForceRender);

/// <summary>A native window with a GPU (or fallback) renderer. Callbacks are invoked on the main thread.</summary>
internal interface IPlatformWindow : IDisposable
{
    /// <summary>Content size in logical pixels.</summary>
    Size ContentSize { get; }
    /// <summary>Device pixels per logical pixel (2 on Retina).</summary>
    float ScaleFactor { get; }
    /// <summary>Last known mouse position in window content coordinates.</summary>
    Point MousePosition { get; }
    Modifiers Modifiers { get; }
    bool IsActive { get; }
    /// <summary>"metal", "coregraphics", "headless" ... reported in logs/benchmarks.</summary>
    string RendererName { get; }
    /// <summary>Full renderer/adapter description (added for the wgpu seam; default derives from RendererName).</summary>
    RendererInfo RendererInfo => new(RendererName, "Unknown", "Unknown", "Unknown", false, "");
    /// <summary>Why the window fell back to another renderer, or null when no fallback occurred. Explicitly choosing software is not a fallback.</summary>
    string? FallbackReason => null;
    /// <summary>Native surface handles so an external IRenderer (wgpu) can attach. Default: none.</summary>
    PlatformSurface Surface => PlatformSurface.None;
    void SetTitle(string title);
    /// <summary>Makes the window key and brings it to the front.</summary>
    void Activate();
    void Minimize();
    void Zoom();
    /// <summary>Resizes the content area (logical px).</summary>
    void Resize(Size contentSize);
    /// <summary>The renderer's surface capability, or null when SurfaceSprites cannot be drawn (core then reports
    /// SurfaceStatus.Unsupported). Default null; MacWindow forwards its IRenderer when it implements ISurfaceHost.</summary>
    ISurfaceHost? SurfaceHost => null;
    bool IsFullscreen => false;
    void ToggleFullscreen() { }
    /// <summary>Whether the window is in simple (borderless) fullscreen (GPUI: is_simple_fullscreen). Default false (upstream: always
    /// false outside macOS).</summary>
    bool IsSimpleFullscreen => false;
    /// <summary>Enters or leaves simple fullscreen: the window, without its frame, covers its whole screen including the menu bar,
    /// in the current Space (GPUI: toggle_simple_fullscreen; macOS only). Ignored while the window is in native fullscreen. Default
    /// no-op.</summary>
    void ToggleSimpleFullscreen() { }
    /// <summary>Opens the system character palette (emoji and symbols) for the focused text input (GPUI:
    /// PlatformWindow::show_character_palette; macOS: NSApp orderFrontCharacterPalette:). Default no-op.</summary>
    void ShowCharacterPalette() { }
    /// <summary>Content area in screen coordinates: logical px, origin at the top-left of the primary display, y down
    /// (same space as <see cref="WindowOptions.Bounds"/>). Default: origin 0 with ContentSize.</summary>
    Bounds ScreenBounds => new(Point.Zero, ContentSize);
    /// <summary>Moves the window so its content area's top-left is at <paramref name="origin"/> (screen coordinates). Default no-op.</summary>
    void SetScreenPosition(Point origin) { }
    /// <summary>Minimized to the Dock / taskbar (GPUI: is_minimized). Default false.</summary>
    bool IsMinimized => false;
    /// <summary>Zoomed/maximized (GPUI: is_maximized). Default false.</summary>
    bool IsMaximized => false;
    /// <summary>Id of the display the window is mostly on (<see cref="PlatformDisplay.Id"/>), 0 if unknown.</summary>
    uint DisplayId => 0;
    /// <summary>Bounds the window returns to when it leaves maximized/fullscreen (screen coordinates; GPUI: window_bounds().get_bounds()).
    /// Default: ScreenBounds.</summary>
    Bounds RestoreBounds => ScreenBounds;
    /// <summary>Plays the system alert sound (GPUI: play_system_bell; macOS NSBeep). Default: nothing.</summary>
    void PlaySystemBell() { }
    /// <summary>
    /// Shows a native modal dialog with message, detail and one button per answer, and completes with the index of the
    /// button the user picked (GPUI: PlatformWindow::prompt). Return null when the platform has no native prompt:
    /// Window.Prompt then draws one inside the window. Default: null.
    /// </summary>
    Task<int>? Prompt(PromptLevel level, string message, string? detail, IReadOnlyList<PromptButton> answers) => null;
    /// <summary>The window's effective appearance (may differ from the app's). Default Light.</summary>
    WindowAppearance Appearance => WindowAppearance.Light;
    /// <summary>Accessibility bridge: set by the core window; the platform mirrors its tree to the OS accessibility API.
    /// Default: not stored (platforms without accessibility support ignore it).</summary>
    IPlatformAccessibility? Accessibility { get => null; set { } }
    /// <summary>Changes the background appearance after opening (GPUI: set_background_appearance). Default no-op.</summary>
    void SetBackgroundAppearance(WindowBackgroundAppearance appearance) { }
    /// <summary>Starts a window drag with the current mouse-down (GPUI: start_window_move), for custom titlebars. Call from a
    /// mouse-down handler; no-op otherwise. Default no-op.</summary>
    void StartWindowMove() { }
    /// <summary>Marks the window's document as edited (macOS: dot in the close button; GPUI: set_edited). Default no-op.</summary>
    void SetEdited(bool edited) { }
    bool IsEdited => false;
    /// <summary>Close the window (OnClose fires).</summary>
    void Close();
    /// <summary>Ask the platform for an OnRequestFrame callback at the next display refresh. Idle windows must not spin.</summary>
    void RequestFrame();
    /// <summary>Ask for a frame because an animation is running (next display refresh). Default: RequestFrame. Headless
    /// delivers it one virtual frame interval later, so running animations advance only with the virtual clock.</summary>
    void RequestAnimationFrame() => RequestFrame();
    /// <summary>Render and present a completed scene (device-pixel coordinates).</summary>
    void Draw(Scene scene);
    /// <summary>Glyph/image atlas whose tiles the renderer can sample (GPUI: PlatformAtlas).</summary>
    IPlatformAtlas SpriteAtlas { get; }
    /// <summary>The focused element's IME bridge, or null when nothing accepts text.</summary>
    void SetInputHandler(IPlatformInputHandler? handler);
    /// <summary>Reads back the last presented frame (RGBA8, device pixels). For tests/smoke; needs no OS permission.</summary>
    RgbaImage? CaptureFrame();

    /// <summary>Set by the Window; called at a display refresh after RequestFrame (or when the OS needs a redraw).</summary>
    Action<RequestFrameOptions>? OnRequestFrame { get; set; }
    /// <summary>Set by the Window; called for every input event.</summary>
    Func<PlatformInput, DispatchEventResult>? OnInput { get; set; }
    /// <summary>Set by the Window; called with true/false when the window becomes active/inactive.</summary>
    Action<bool>? OnActiveStatusChange { get; set; }
    /// <summary>(new content size in logical px, new scale factor).</summary>
    Action<Size, float>? OnResize { get; set; }
    /// <summary>Set by the Window; asked before a user close; false keeps the window open.</summary>
    Func<bool>? OnShouldClose { get; set; }
    /// <summary>Set by the Window; called once after the window closed.</summary>
    Action? OnClose { get; set; }
    /// <summary>Set by the Window; call it after the window moved on screen without a size change (GPUI: on_moved → bounds observers).
    /// Default: not stored, so platforms without it simply never call it.</summary>
    Action? OnMoved { get => null; set { } }

    // ---- window chrome (GPUI PlatformWindow, upstream @7c643f45). All additive with defaults that keep today's
    // behavior; docs/WINDOW-CHROME.md says what each one does on macOS, headless, and the other platforms.
    /// <summary>The window title as the platform has it (GPUI: get_title). Default "".</summary>
    string Title => "";
    /// <summary>The user can resize the window (GPUI: Window::is_resizable). Default true.</summary>
    bool IsResizable => true;
    /// <summary>The user can minimize the window (GPUI: Window::is_minimizable). Default true.</summary>
    bool IsMinimizable => true;
    /// <summary>Sets the file the window represents, or null for none (GPUI: set_document_path; macOS: representedFilename, which shows the
    /// proxy icon and sets AXDocument). Default no-op.</summary>
    void SetDocumentPath(string? path) { }
    /// <summary>The file the window represents, or null. Default null.</summary>
    string? DocumentPath => null;
    /// <summary>Performs the system's titlebar double-click action (GPUI: titlebar_double_click; macOS: the "AppleActionOnDoubleClick"
    /// user setting: Maximize/Fill → zoom when resizable, Minimize → minimize when minimizable, None → nothing). For custom titlebars:
    /// call it from a double-click handler. Default no-op.</summary>
    void TitlebarDoubleClick(bool resizable, bool minimizable) { }
    /// <summary>Moves the macOS window buttons (traffic lights) to position, window px from the top-left (GPUI: set_traffic_light_position).
    /// Default no-op.</summary>
    void SetTrafficLightPosition(Point position) { }
    /// <summary>Shows or hides the native titlebar including the window buttons (GPUI: set_native_titlebar_visibility). Default no-op.</summary>
    void SetNativeTitlebarVisible(bool visible) { }
    /// <summary>Window controls the platform supports (GPUI: window_controls). Default: all.</summary>
    WindowControls WindowControls => new();
    /// <summary>The decorations the window has (GPUI: window_decorations). Default Server.</summary>
    Decorations Decorations => Decorations.Server;
    /// <summary>Asks for server- or client-side decorations (GPUI: request_decorations; X11/Wayland). Default no-op (macOS ignores it).</summary>
    void RequestDecorations(WindowDecorations decorations) { }
    /// <summary>Asks the OS to draw the user's attention to the window when it is not active (GPUI: request_attention; macOS: an
    /// informational Dock bounce). Default no-op.</summary>
    void RequestAttention() { }
    /// <summary>Whether the platform presents the window's frames (GPUI: visibility). Default Visible.</summary>
    WindowVisibility Visibility => WindowVisibility.Visible;
    /// <summary>Set by the core window: call it when Visibility changed. Default: not stored.</summary>
    Action<WindowVisibility>? OnVisibilityChange { get => null; set { } }
    /// <summary>The windows in this window's native tab group, in tab order, including this one; null when the platform has no native
    /// tabs (GPUI: tabbed_windows). Default null.</summary>
    IReadOnlyList<IPlatformWindow>? TabbedWindows => null;
    /// <summary>Whether the native tab bar is shown (GPUI: tab_bar_visible). Default false.</summary>
    bool TabBarVisible => false;
    /// <summary>Merges every window with the same tabbing identifier into this window's tab group (GPUI: merge_all_windows; asynchronous
    /// on macOS). Default no-op.</summary>
    void MergeAllWindows() { }
    /// <summary>Moves this window's tab out into its own window (GPUI: move_tab_to_new_window). Default no-op.</summary>
    void MoveTabToNewWindow() { }
    /// <summary>Shows or hides the native tab overview (GPUI: toggle_window_tab_overview). Default no-op.</summary>
    void ToggleWindowTabOverview() { }
    /// <summary>Sets the native tabbing identifier, or null to stop automatic tabbing (GPUI: set_tabbing_identifier). Default no-op.</summary>
    void SetTabbingIdentifier(string? identifier) { }
    /// <summary>The native tabbing identifier, or null. Default null.</summary>
    string? TabbingIdentifier => null;
    /// <summary>The window's native restorable state as an opaque blob (GPUI: native_window_state; macOS: NSWindow restorable state, keyed
    /// archive), or null when the platform has none or the window is fullscreen. Default null.</summary>
    byte[]? NativeWindowState() => null;
    /// <summary>Restores a blob from NativeWindowState (GPUI: restore_native_window_state). Empty or invalid data is ignored. Default no-op.</summary>
    void RestoreNativeWindowState(ReadOnlySpan<byte> state) { }
    /// <summary>Set by the core window: called after the system performed a native tab action on this window (Window menu or its
    /// shortcuts; GPUI on_move_tab_to_new_window, on_merge_all_windows, on_select_next_tab, on_select_previous_tab, on_toggle_tab_bar).
    /// Default: not stored (no native tabs).</summary>
    Action<SystemWindowTabAction>? OnSystemWindowTabAction { get => null; set { } }
}

/// <summary>Tightly packed RGBA8 image (straight alpha), row-major, top row first.</summary>
/// <param name="Width">Width in pixels.</param>
/// <param name="Height">Height in pixels.</param>
/// <param name="Pixels">The pixel bytes, 4 per pixel (R, G, B, A); expected to hold Width × Height × 4 bytes. The length is
/// not checked.</param>
public sealed record RgbaImage(int Width, int Height, byte[] Pixels)
{
    // The constructor checks the size and the pixel array, so a short array fails here and not later with an
    // IndexOutOfRangeException in image tiling, GetPixel or the software raster (upstream's image::ImageBuffer::from_raw refuses
    // one too). A `with` expression is not checked again; the atlases and the software raster keep their own length checks.
    /// <summary>Width in pixels (0 or more).</summary>
    public int Width { get; init; } = Width >= 0 ? Width : throw new ArgumentOutOfRangeException(nameof(Width), Width, "An image width cannot be negative.");
    /// <summary>Height in pixels (0 or more).</summary>
    public int Height { get; init; } = Height >= 0 ? Height : throw new ArgumentOutOfRangeException(nameof(Height), Height, "An image height cannot be negative.");
    /// <summary>The pixel bytes, 4 per pixel (R, G, B, A); at least Width × Height × 4 of them.</summary>
    public byte[] Pixels { get; init; } = CheckPixels(Width, Height, Pixels);

    static byte[] CheckPixels(int width, int height, byte[] pixels)
    {
        ArgumentNullException.ThrowIfNull(pixels, nameof(Pixels));
        long need = 4L * width * height;
        if (pixels.LongLength < need)
            throw new ArgumentException($"A {width}x{height} RGBA image needs {need} pixel bytes (Width × Height × 4), but the array holds {pixels.LongLength}.", nameof(Pixels));
        return pixels;
    }

    /// <summary>Premultiplied BGRA8 copy, the pixel format of Polychrome atlas tiles (images drawn as PolychromeSprite).</summary>
    public byte[] ToPremultipliedBgra()
    {
        var o = new byte[Pixels.Length];
        for (int i = 0; i + 3 < Pixels.Length; i += 4)
        {
            int a = Pixels[i + 3];
            o[i] = (byte)((Pixels[i + 2] * a + 127) / 255);
            o[i + 1] = (byte)((Pixels[i + 1] * a + 127) / 255);
            o[i + 2] = (byte)((Pixels[i] * a + 127) / 255);
            o[i + 3] = (byte)a;
        }
        return o;
    }
    /// <summary>The pixel at (x, y) as a color (0–1 channels).</summary>
    /// <param name="x">The column, 0 at the left.</param>
    /// <param name="y">The row, 0 at the top.</param>
    /// <returns>The pixel's color with straight alpha.</returns>
    /// <exception cref="IndexOutOfRangeException">The computed byte offset falls outside <see cref="Pixels"/>. Coordinates are not
    /// checked against Width and Height, so an x past the row reads from the next row.</exception>
    public Rgba GetPixel(int x, int y)
    {
        int i = (y * Width + x) * 4;
        return new Rgba(Pixels[i] / 255f, Pixels[i + 1] / 255f, Pixels[i + 2] / 255f, Pixels[i + 3] / 255f);
    }
}

/// <summary>Application menu (GPUI: Menu / MenuItem).</summary>
public sealed record PlatformMenu(string Name, IReadOnlyList<PlatformMenuItem> Items);
/// <summary>Separator when Action is null and Title is "-". OsAction maps to native items (e.g. "quit", "hide", "copy").</summary>
/// <param name="Title">The menu item label.</param>
/// <param name="Action">The action dispatched when the item is selected.</param>
/// <param name="KeyEquivalent">The shortcut for this item. Prefer binding syntax such as <c>ctrl-d</c>.
/// Other text is shown as written in Windows menus, not registered as a shortcut.</param>
/// <param name="OsAction">The native action for a system menu item.</param>
public sealed record PlatformMenuItem(string Title, IAction? Action = null, string? KeyEquivalent = null, string? OsAction = null)
{
    /// <summary>A separator item.</summary>
    public static readonly PlatformMenuItem Separator = new("-");
}

/// <summary>A user-defined command dispatched from keystrokes, menus or code (GPUI: Action).
/// Implement with a record: <c>public sealed record Increment : IAction;</c>. Name defaults to "Namespace::Type".</summary>
public interface IAction
{
    /// <summary>Action name used by keymaps and menus ("Namespace::Type" by default).</summary>
    string Name => GetType().Namespace is { } ns ? ns.Split('.')[^1] + "::" + GetType().Name : GetType().Name;
}

/// <summary>A display (GPUI: PlatformDisplay). Bounds are logical px in screen coordinates (top-left of the primary display, y down);
/// VisibleBounds excludes the menu bar and Dock/taskbar.</summary>
public sealed record PlatformDisplay(uint Id, bool IsPrimary, Bounds Bounds, Bounds VisibleBounds, float ScaleFactor, float RefreshHz);

/// <summary>Light/dark appearance (GPUI: WindowAppearance).</summary>
public enum WindowAppearance { /** <summary>Light appearance.</summary> */ Light, /** <summary>Light with vibrancy.</summary> */ VibrantLight, /** <summary>Dark appearance.</summary> */ Dark, /** <summary>Dark with vibrancy.</summary> */ VibrantDark }

/// <summary>The operating system's energy-versus-performance preference (GPUI: PowerMode).</summary>
public enum PowerMode
{
    /** <summary>Not known, or not distinguishable from the other non-low-power modes.</summary> */ Unknown,
    /** <summary>The system favors lower energy use (macOS Low Power Mode).</summary> */ LowPower,
    /** <summary>Balanced energy use and performance.</summary> */ Balanced,
    /** <summary>The system favors performance.</summary> */ HighPower,
}

/// <summary>Thermal pressure on the system (GPUI: ThermalState; macOS NSProcessInfoThermalState).</summary>
public enum ThermalState
{
    /** <summary>No thermal constraints.</summary> */ Nominal,
    /** <summary>Slightly constrained: reduce discretionary work.</summary> */ Fair,
    /** <summary>Moderately constrained: reduce CPU/GPU-heavy work.</summary> */ Serious,
    /** <summary>Critically constrained: minimize resource use.</summary> */ Critical,
}

/// <summary>
/// The frame-rate limit policy behind <see cref="WindowOptions.InactiveFrameInterval"/>, <see cref="WindowOptions.LowPowerFrameInterval"/>
/// and <see cref="WindowOptions.ThermalFrameInterval"/> (GPUI window.rs minimum_frame_interval @7c643f45). Pure function, no scheduling:
/// the core frame loop applies it.
/// </summary>
internal static class FrameIntervalPolicy
{
    /// <summary>Upstream's default for the inactive and low-power limits: 33.333 ms (about 30 fps).</summary>
    public static readonly TimeSpan DefaultInactive = TimeSpan.FromMicroseconds(33_333);
    /// <summary>Upstream's default for the low-power limit: 33.333 ms.</summary>
    public static readonly TimeSpan DefaultLowPower = TimeSpan.FromMicroseconds(33_333);
    /// <summary>Upstream's default for the thermal limit: 16.667 ms (about 60 fps).</summary>
    public static readonly TimeSpan DefaultThermal = TimeSpan.FromMicroseconds(16_667);

    /// <summary>
    /// The shortest time allowed between two frames, or null for no limit. <paramref name="shouldThrottle"/> false (a presentation the
    /// platform requires) means no limit. Otherwise every limit that applies takes part and the longest wins: the inactive limit when the
    /// window is inactive without sustained high-rate input, the low-power limit in <see cref="PowerMode.LowPower"/>, the thermal limit at
    /// <see cref="ThermalState.Serious"/> or <see cref="ThermalState.Critical"/>. A null option disables that limit.
    /// </summary>
    public static TimeSpan? MinimumFrameInterval(bool shouldThrottle, bool inactiveWithoutHighRateInput, TimeSpan? inactive, TimeSpan? lowPower,
        TimeSpan? thermal, ThermalState thermalState, PowerMode powerMode)
    {
        if (!shouldThrottle) return null;
        TimeSpan? best = null;
        void Take(TimeSpan? v) { if (v is { } t && (best is null || t > best)) best = t; }
        if (inactiveWithoutHighRateInput) Take(inactive);
        if (powerMode == PowerMode.LowPower) Take(lowPower);
        if (thermalState is ThermalState.Serious or ThermalState.Critical) Take(thermal);
        return best;
    }

    /// <summary>The same with the three limits taken from <paramref name="options"/>.</summary>
    public static TimeSpan? MinimumFrameInterval(WindowOptions options, bool shouldThrottle, bool inactiveWithoutHighRateInput,
        ThermalState thermalState, PowerMode powerMode) =>
        MinimumFrameInterval(shouldThrottle, inactiveWithoutHighRateInput, options.InactiveFrameInterval, options.LowPowerFrameInterval,
            options.ThermalFrameInterval, thermalState, powerMode);
}

/// <summary>Open-panel options (GPUI: PathPromptOptions). Directory/Prompt are optional starting folder and button title.</summary>
public sealed record PathPromptOptions(bool Files = true, bool Directories = false, bool Multiple = false, string? Directory = null, string? Prompt = null);

/// <summary>Keyboard layout identity (GPUI: PlatformKeyboardLayout): Id e.g. "com.apple.keylayout.US", Name e.g. "U.S.".</summary>
public sealed record KeyboardLayout(string Id, string Name);

/// <summary>One decoded frame and how long it shows (zero for still images).</summary>
public sealed record ImageFrame(RgbaImage Image, TimeSpan Delay);

/// <summary>A decoded image: one frame, or several for animations (GIF/APNG).</summary>
public sealed record DecodedImage(IReadOnlyList<ImageFrame> Frames)
{
    /// <summary>The first frame.</summary>
    public RgbaImage First => Frames[0].Image;
}
