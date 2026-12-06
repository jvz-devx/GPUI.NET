// PHASE-1 CONTRACT (lead). The replaceable platform seam (GPUI: Platform / PlatformWindow / PlatformDispatcher).
// Implementations: Gpx.Platform.Mac (agent A, AppKit + Metal), Gpx.Platform.Headless (agent B, tests).
// Additive members are allowed (note them in internal design notes); changing or removing members needs the lead.
namespace Gpx;

/// <summary>Host OS services: run loop, windows, text system, clipboard, menus.</summary>
public interface IPlatform
{
    /// <summary>Main-thread scheduling and the clock.</summary>
    IPlatformDispatcher Dispatcher { get; }
    /// <summary>Font loading, shaping and glyph rasterization.</summary>
    IPlatformTextSystem TextSystem { get; }
    /// <summary>Starts the native run loop and calls onFinishLaunching on the main thread. Returns after Quit().</summary>
    void Run(Action onFinishLaunching);
    /// <summary>Requests the run loop to stop; Run returns afterwards.</summary>
    void Quit();
    /// <summary>Brings the app to the front.</summary>
    void Activate(bool ignoringOtherApps);
    /// <summary>Hides the app.</summary>
    void Hide();
    /// <summary>Opens a native window.</summary>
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
    /// <summary>Sets the mouse cursor shape.</summary>
    void SetCursorStyle(CursorStyle style);
    /// <summary>Short id for logs/benchmarks, e.g. "macos-appkit-metal" or "headless".</summary>
    string Name { get; }
    /// <summary>Connected displays, primary first (GPUI: displays/primary_display). Added for PARITY 2.1/3.3 (A); default empty.</summary>
    IReadOnlyList<PlatformDisplay> Displays => Array.Empty<PlatformDisplay>();

    // ---- system services (PARITY 3.3, A; additive defaults so other platforms keep compiling)
    /// <summary>App-wide light/dark appearance (GPUI: window_appearance). Default Light.</summary>
    WindowAppearance Appearance => WindowAppearance.Light;
    /// <summary>Called on the main thread after the appearance changed (system setting or app override). Default: never.</summary>
    void OnAppearanceChange(Action callback) { }
    /// <summary>Opens a URL with the system handler (GPUI: open_url). Throws ArgumentException for a string that is not an absolute URL. Default no-op.</summary>
    void OpenUrl(string url) { }
    /// <summary>Shows a file or directory in the file manager (GPUI: reveal_path). Default no-op.</summary>
    void RevealPath(string path) { }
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
    /// (GPUI decodes with the image crate; Mac: ImageIO). Default null. Added by A (PARITY 2.13).</summary>
    DecodedImage? DecodeImage(ReadOnlySpan<byte> data) => null;
    /// <summary>Rasterizes an SVG document to straight-alpha RGBA at the given pixel size; null if unsupported (GPUI: resvg;
    /// Mac: NSImage). Default null. Added by A (PARITY 2.13).</summary>
    RgbaImage? RasterizeSvg(ReadOnlySpan<byte> svg, IntSize size) => null;
    /// <summary>
    /// Rasterizes an SVG through an affine transform (GPUI: svg().with_transformation). unitToOutput maps the unit box (0,0)–(1,1), the
    /// box the two-argument overload fits the SVG into, to pixel coordinates of the returned image, which has the given size.
    /// Default: renders with the two-argument overload at the size the unit box maps to and resamples it in software
    /// (SvgTransformRaster: right geometry, bilinear edges). A platform with a vector rasterizer may override it for sharper rotated
    /// edges. Null if unsupported. Added by B (PARITY 2.13, lead decision 02:00, option b).
    /// </summary>
    RgbaImage? RasterizeSvg(ReadOnlySpan<byte> svg, IntSize size, TransformationMatrix unitToOutput) =>
        SvgTransformRaster.Rasterize(this, svg, size, unitToOutput);
}

/// <summary>Main-thread scheduling (GPUI: PlatformDispatcher). All UI state is single-threaded on the main thread.</summary>
public interface IPlatformDispatcher
{
    /// <summary>True on the main (UI) thread.</summary>
    bool IsMainThread { get; }
    /// <summary>Thread-safe. Queues action to run on the main thread (next run-loop turn).</summary>
    void DispatchOnMainThread(Action action);
    /// <summary>Thread-safe. Runs action on the main thread after the delay.</summary>
    void DispatchAfter(TimeSpan delay, Action action);
    /// <summary>Monotonic time (animations, timers). Default: the process Stopwatch. Headless: virtual time advanced by
    /// AdvanceClock. Added 2026-12-06 (B, PARITY 2.12), additive.</summary>
    TimeSpan Now => System.Diagnostics.Stopwatch.GetElapsedTime(0);
}

/// <summary>Kind of window.</summary>
public enum WindowKind { /** <summary>A regular titled window.</summary> */ Normal, /** <summary>A borderless pop-up above other windows.</summary> */ PopUp,
    /** <summary>A titled window that floats above normal windows (GPUI: WindowKind::Floating). Added by A (PARITY 3.2).</summary> */ Floating }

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
    /// <summary>Opaque, transparent or blurred background (GPUI: window_background). Added by A (PARITY 3.2).</summary>
    public WindowBackgroundAppearance WindowBackground { get; init; } = WindowBackgroundAppearance.Opaque;
    /// <summary>Titlebar options; null = the standard titlebar (ignored for PopUp). Added by A (PARITY 3.2).</summary>
    public TitlebarOptions? Titlebar { get; init; }
    /// <summary>Open windowed, maximized or fullscreen (GPUI: WindowBounds::Windowed/Maximized/Fullscreen); Bounds is then the restore
    /// bounds. Added by B (PARITY 2.1.6).</summary>
    public WindowStartState StartState { get; init; } = WindowStartState.Windowed;
    /// <summary>Display to open on (PlatformDisplay.Id) when Bounds is null: the window is centered on it (GPUI: display_id). Null = the
    /// platform default. Added by B (PARITY 2.1.6).</summary>
    public uint? DisplayId { get; init; }
    /// <summary>The user can minimize the window (GPUI: is_minimizable). Added by B (PARITY 2.1.6).</summary>
    public bool Minimizable { get; init; } = true;
    /// <summary>Application id that desktop environments group windows by (GPUI: app_id; Linux/Wayland). Added by B (PARITY 2.1.6).</summary>
    public string? AppId { get; init; }
    /// <summary>Windows with the same identifier open as native tabs of each other (GPUI: tabbing_identifier; macOS). Added by B (PARITY 2.1.6).</summary>
    public string? TabbingIdentifier { get; init; }
    /// <summary>Server- or client-side decorations (GPUI: window_decorations; X11/Wayland, others may ignore it). Added by B (PARITY 2.1.6).</summary>
    public WindowDecorations Decorations { get; init; } = WindowDecorations.Server;
}

/// <summary>State a window opens in (GPUI: the WindowBounds variants). Added by B (PARITY 2.1.6).</summary>
public enum WindowStartState
{
    /// <summary>A normal window with WindowOptions.Bounds.</summary>
    Windowed,
    /// <summary>Maximized (zoomed); WindowOptions.Bounds is the restore size.</summary>
    Maximized,
    /// <summary>Fullscreen; WindowOptions.Bounds is the restore size.</summary>
    Fullscreen,
}

/// <summary>Who draws the window frame (GPUI: WindowDecorations). Added by B (PARITY 2.1.6).</summary>
public enum WindowDecorations
{
    /// <summary>The system draws the frame and titlebar.</summary>
    Server,
    /// <summary>The app draws them (client-side decorations).</summary>
    Client,
}

/// <summary>Frame request details (GPUI: RequestFrameOptions).</summary>
public readonly record struct RequestFrameOptions(bool RequireMouseMoveUpdate, bool ForceRender);

/// <summary>A native window with a GPU (or fallback) renderer. Callbacks are invoked on the main thread.</summary>
public interface IPlatformWindow : IDisposable
{
    /// <summary>Content size in logical pixels.</summary>
    Size ContentSize { get; }
    /// <summary>Device pixels per logical pixel (2 on Retina).</summary>
    float ScaleFactor { get; }
    /// <summary>Last known mouse position in window content coordinates.</summary>
    Point MousePosition { get; }
    /// <summary>Currently pressed modifier keys.</summary>
    Modifiers Modifiers { get; }
    /// <summary>True when this is the key (active) window.</summary>
    bool IsActive { get; }
    /// <summary>"metal", "coregraphics", "headless" ... reported in logs/benchmarks.</summary>
    string RendererName { get; }
    /// <summary>Full renderer/adapter description (added for the wgpu seam; default derives from RendererName).</summary>
    RendererInfo RendererInfo => new(RendererName, "Unknown", "Unknown", "Unknown", false, "");
    /// <summary>Native surface handles so an external IRenderer (wgpu) can attach. Default: none.</summary>
    PlatformSurface Surface => PlatformSurface.None;
    /// <summary>Sets the window title.</summary>
    void SetTitle(string title);
    /// <summary>Makes the window key and brings it to the front.</summary>
    void Activate();
    /// <summary>Minimizes the window.</summary>
    void Minimize();
    /// <summary>Toggles zoom (maximize).</summary>
    void Zoom();
    /// <summary>Resizes the content area (logical px).</summary>
    void Resize(Size contentSize);
    /// <summary>The renderer's surface capability (DX13), or null when SurfaceSprites cannot be drawn (core then reports
    /// SurfaceStatus.Unsupported). Default null; MacWindow forwards its IRenderer when it implements ISurfaceHost.</summary>
    ISurfaceHost? SurfaceHost => null;
    /// <summary>Whether the window is fullscreen (added for PARITY 2.1; default false).</summary>
    bool IsFullscreen => false;
    /// <summary>Enter/leave fullscreen (added for PARITY 2.1; default no-op).</summary>
    void ToggleFullscreen() { }
    /// <summary>Opens the system character palette (emoji and symbols) for the focused text input (GPUI:
    /// PlatformWindow::show_character_palette; macOS: NSApp orderFrontCharacterPalette:). Added for PARITY 2.11 (C); default no-op.</summary>
    void ShowCharacterPalette() { }
    /// <summary>Content area in screen coordinates: logical px, origin at the top-left of the primary display, y down
    /// (same space as <see cref="WindowOptions.Bounds"/>). Added for PARITY 2.1 (A); default: origin 0 with ContentSize.</summary>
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
    /// Default: ScreenBounds. Added by B (PARITY 2.1.6).</summary>
    Bounds RestoreBounds => ScreenBounds;
    /// <summary>Plays the system alert sound (GPUI: play_system_bell; macOS NSBeep). Default: nothing. Added by B.</summary>
    void PlaySystemBell() { }
    /// <summary>
    /// Shows a native modal dialog with message, detail and one button per answer, and completes with the index of the
    /// button the user picked (GPUI: PlatformWindow::prompt). Return null when the platform has no native prompt:
    /// Window.Prompt then draws one inside the window. Default: null. Added by B (PARITY 3.3.4).
    /// </summary>
    Task<int>? Prompt(PromptLevel level, string message, string? detail, IReadOnlyList<PromptButton> answers) => null;
    /// <summary>The window's effective appearance (may differ from the app's). Default Light.</summary>
    WindowAppearance Appearance => WindowAppearance.Light;
    /// <summary>Accessibility bridge (PARITY 3.4): set by the core window; the platform mirrors its tree to the OS accessibility API.
    /// Default: not stored (platforms without accessibility support ignore it).</summary>
    IPlatformAccessibility? Accessibility { get => null; set { } }
    /// <summary>Changes the background appearance after opening (GPUI: set_background_appearance). Default no-op.</summary>
    void SetBackgroundAppearance(WindowBackgroundAppearance appearance) { }
    /// <summary>Starts a window drag with the current mouse-down (GPUI: start_window_move), for custom titlebars. Call from a
    /// mouse-down handler; no-op otherwise. Default no-op.</summary>
    void StartWindowMove() { }
    /// <summary>Marks the window's document as edited (macOS: dot in the close button; GPUI: set_edited). Default no-op.</summary>
    void SetEdited(bool edited) { }
    /// <summary>Whether the window is marked edited. Default false.</summary>
    bool IsEdited => false;
    /// <summary>Close the window (OnClose fires).</summary>
    void Close();
    /// <summary>Ask the platform for an OnRequestFrame callback at the next display refresh. Idle windows must not spin.</summary>
    void RequestFrame();
    /// <summary>Ask for a frame because an animation is running (next display refresh). Default: RequestFrame. Headless
    /// delivers it one virtual frame interval later, so running animations advance only with the virtual clock.
    /// Added 2026-12-06 (B, PARITY 2.12), additive.</summary>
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
    /// Added 2026-12-06 (B, PARITY 2.1), additive; default: not stored, so platforms without it simply never call it.</summary>
    Action? OnMoved { get => null; set { } }
}

/// <summary>Tightly packed RGBA8 image (straight alpha), row-major, top row first.</summary>
public sealed record RgbaImage(int Width, int Height, byte[] Pixels)
{
    /// <summary>Premultiplied BGRA8 copy, the pixel format of Polychrome atlas tiles (images drawn as PolychromeSprite).
    /// Added by A (PARITY 2.13).</summary>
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
    public Rgba GetPixel(int x, int y)
    {
        int i = (y * Width + x) * 4;
        return new Rgba(Pixels[i] / 255f, Pixels[i + 1] / 255f, Pixels[i + 2] / 255f, Pixels[i + 3] / 255f);
    }
}

/// <summary>Application menu (GPUI: Menu / MenuItem).</summary>
public sealed record PlatformMenu(string Name, IReadOnlyList<PlatformMenuItem> Items);
/// <summary>Separator when Action is null and Title is "-". OsAction maps to native items (e.g. "quit", "hide", "copy").</summary>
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

/// <summary>Open-panel options (GPUI: PathPromptOptions). Directory/Prompt are optional starting folder and button title.</summary>
public sealed record PathPromptOptions(bool Files = true, bool Directories = false, bool Multiple = false, string? Directory = null, string? Prompt = null);

/// <summary>Keyboard layout identity (GPUI: PlatformKeyboardLayout): Id e.g. "com.apple.keylayout.US", Name e.g. "U.S.".</summary>
public sealed record KeyboardLayout(string Id, string Name);

/// <summary>One decoded frame and how long it shows (zero for still images). Added by A (PARITY 2.13).</summary>
public sealed record ImageFrame(RgbaImage Image, TimeSpan Delay);

/// <summary>A decoded image: one frame, or several for animations (GIF/APNG). Added by A (PARITY 2.13).</summary>
public sealed record DecodedImage(IReadOnlyList<ImageFrame> Frames)
{
    /// <summary>The first frame.</summary>
    public RgbaImage First => Frames[0].Image;
}
