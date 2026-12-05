// PHASE-1 CONTRACT (lead). The replaceable platform seam (GPUI: Platform / PlatformWindow / PlatformDispatcher).
// Implementations: Gpx.Platform.Mac (agent A, AppKit + Metal), Gpx.Platform.Headless (agent B, tests).
// Additive members are allowed (note them in internal design notes); changing or removing members needs the lead.
namespace Gpx;

/// <summary>Host OS services: run loop, windows, text system, clipboard, menus.</summary>
public interface IPlatform
{
    IPlatformDispatcher Dispatcher { get; }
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
    Action<IAction>? OnMenuAction { get; set; }
    /// <summary>Plain-text clipboard. On macOS the general pasteboard unless GPX_PASTEBOARD_NAME selects a private one.</summary>
    string? ReadClipboardText();
    void WriteClipboardText(string text);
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
}

/// <summary>Main-thread scheduling (GPUI: PlatformDispatcher). All UI state is single-threaded on the main thread.</summary>
public interface IPlatformDispatcher
{
    bool IsMainThread { get; }
    /// <summary>Thread-safe. Queues action to run on the main thread (next run-loop turn).</summary>
    void DispatchOnMainThread(Action action);
    /// <summary>Thread-safe. Runs action on the main thread after the delay.</summary>
    void DispatchAfter(TimeSpan delay, Action action);
    /// <summary>Monotonic time (animations, timers). Default: the process Stopwatch. Headless: virtual time advanced by
    /// AdvanceClock. Added 2026-12-06 (B, PARITY 2.12), additive.</summary>
    TimeSpan Now => System.Diagnostics.Stopwatch.GetElapsedTime(0);
}

public enum WindowKind { Normal, PopUp }

/// <summary>Options for opening a window (GPUI: WindowOptions). Bounds are logical pixels; null = platform default centered.</summary>
public sealed record WindowOptions
{
    public string Title { get; init; } = "Gpx";
    public Bounds? Bounds { get; init; }
    public Size? MinSize { get; init; }
    public bool Focus { get; init; } = true;
    public bool Show { get; init; } = true;
    public bool Resizable { get; init; } = true;
    public bool Movable { get; init; } = true;
    public WindowKind Kind { get; init; } = WindowKind.Normal;
    /// <summary>Opaque background color the platform clears to before the scene (avoids flashes on resize).</summary>
    public Rgba BackgroundColor { get; init; } = Rgba.White;
    /// <summary>Renderer choice (see Renderer.cs). GPX_RENDERER env overrides it.</summary>
    public RendererPreference Renderer { get; init; } = RendererPreference.Auto;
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
    Point MousePosition { get; }
    Modifiers Modifiers { get; }
    bool IsActive { get; }
    /// <summary>"metal", "coregraphics", "headless" ... reported in logs/benchmarks.</summary>
    string RendererName { get; }
    /// <summary>Full renderer/adapter description (added for the wgpu seam; default derives from RendererName).</summary>
    RendererInfo RendererInfo => new(RendererName, "Unknown", "Unknown", "Unknown", false, "");
    /// <summary>Native surface handles so an external IRenderer (wgpu) can attach. Default: none.</summary>
    PlatformSurface Surface => PlatformSurface.None;
    void SetTitle(string title);
    void Activate();
    void Minimize();
    void Zoom();
    void Resize(Size contentSize);
    /// <summary>The renderer's surface capability (DX13), or null when SurfaceSprites cannot be drawn (core then reports
    /// SurfaceStatus.Unsupported). Default null; MacWindow forwards its IRenderer when it implements ISurfaceHost.</summary>
    ISurfaceHost? SurfaceHost => null;
    /// <summary>Whether the window is fullscreen (added for PARITY 2.1; default false).</summary>
    bool IsFullscreen => false;
    /// <summary>Enter/leave fullscreen (added for PARITY 2.1; default no-op).</summary>
    void ToggleFullscreen() { }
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
    /// <summary>The window's effective appearance (may differ from the app's). Default Light.</summary>
    WindowAppearance Appearance => WindowAppearance.Light;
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

    Action<RequestFrameOptions>? OnRequestFrame { get; set; }
    Func<PlatformInput, DispatchEventResult>? OnInput { get; set; }
    Action<bool>? OnActiveStatusChange { get; set; }
    /// <summary>(new content size in logical px, new scale factor).</summary>
    Action<Size, float>? OnResize { get; set; }
    Func<bool>? OnShouldClose { get; set; }
    Action? OnClose { get; set; }
}

/// <summary>Tightly packed RGBA8 image (straight alpha), row-major, top row first.</summary>
public sealed record RgbaImage(int Width, int Height, byte[] Pixels)
{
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
    public static readonly PlatformMenuItem Separator = new("-");
}

/// <summary>A user-defined command dispatched from keystrokes, menus or code (GPUI: Action).
/// Implement with a record: <c>public sealed record Increment : IAction;</c>. Name defaults to "Namespace::Type".</summary>
public interface IAction
{
    string Name => GetType().Namespace is { } ns ? ns.Split('.')[^1] + "::" + GetType().Name : GetType().Name;
}

/// <summary>A display (GPUI: PlatformDisplay). Bounds are logical px in screen coordinates (top-left of the primary display, y down);
/// VisibleBounds excludes the menu bar and Dock/taskbar.</summary>
public sealed record PlatformDisplay(uint Id, bool IsPrimary, Bounds Bounds, Bounds VisibleBounds, float ScaleFactor, float RefreshHz);

/// <summary>Light/dark appearance (GPUI: WindowAppearance).</summary>
public enum WindowAppearance { Light, VibrantLight, Dark, VibrantDark }

/// <summary>Open-panel options (GPUI: PathPromptOptions). Directory/Prompt are optional starting folder and button title.</summary>
public sealed record PathPromptOptions(bool Files = true, bool Directories = false, bool Multiple = false, string? Directory = null, string? Prompt = null);

/// <summary>Keyboard layout identity (GPUI: PlatformKeyboardLayout): Id e.g. "com.apple.keylayout.US", Name e.g. "U.S.".</summary>
public sealed record KeyboardLayout(string Id, string Name);
