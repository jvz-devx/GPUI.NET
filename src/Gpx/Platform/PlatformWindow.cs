namespace Gpx;

/// <summary>A native window with a GPU (or fallback) renderer. Callbacks are invoked on the main thread.</summary>
internal interface IPlatformWindow : IDisposable, IWindowInput, IWindowPresentation
{
    /// <summary>Content size in logical pixels.</summary>
    Size ContentSize { get; }
    /// <summary>Device pixels per logical pixel (2 on Retina).</summary>
    float ScaleFactor { get; }
    bool IsActive { get; }
    void SetTitle(string title);
    /// <summary>Makes the window key and brings it to the front.</summary>
    void Activate();
    void Minimize();
    void Zoom();
    /// <summary>Resizes the content area (logical px).</summary>
    void Resize(Size contentSize);
    bool IsFullscreen => false;
    void ToggleFullscreen() { }
    /// <summary>Whether the window is in simple (borderless) fullscreen (GPUI: is_simple_fullscreen). Default false (upstream: always
    /// false outside macOS).</summary>
    bool IsSimpleFullscreen => false;
    /// <summary>Enters or leaves simple fullscreen: the window, without its frame, covers its whole screen including the menu bar,
    /// in the current Space (GPUI: toggle_simple_fullscreen; macOS only). Ignored while the window is in native fullscreen. Default
    /// no-op.</summary>
    void ToggleSimpleFullscreen() { }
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
}

internal interface IWindowInput
{
    /// <summary>Last known mouse position in window content coordinates.</summary>
    Point MousePosition { get; }
    Modifiers Modifiers { get; }
    /// <summary>Opens the system character palette (emoji and symbols) for the focused text input (GPUI:
    /// PlatformWindow::show_character_palette; macOS: NSApp orderFrontCharacterPalette:). Default no-op.</summary>
    void ShowCharacterPalette() { }
    /// <summary>The focused element's IME bridge, or null when nothing accepts text.</summary>
    void SetInputHandler(IPlatformInputHandler? handler);
    /// <summary>Set by the Window; called for every input event.</summary>
    Func<PlatformInput, DispatchEventResult>? OnInput { get; set; }
}

internal interface IWindowPresentation
{
    /// <summary>"metal", "coregraphics", "headless" ... reported in logs/benchmarks.</summary>
    string RendererName { get; }
    /// <summary>Full renderer/adapter description (added for the wgpu seam; default derives from RendererName).</summary>
    RendererInfo RendererInfo => new(RendererName, "Unknown", "Unknown", "Unknown", false, "");
    /// <summary>Why the window fell back to another renderer, or null when no fallback occurred. Explicitly choosing software is not a fallback.</summary>
    string? FallbackReason => null;
    /// <summary>Native surface handles so an external IRenderer (wgpu) can attach. Default: none.</summary>
    PlatformSurface Surface => PlatformSurface.None;
    /// <summary>The renderer's surface capability, or null when SurfaceSprites cannot be drawn (core then reports
    /// SurfaceStatus.Unsupported). Default null; MacWindow forwards its IRenderer when it implements ISurfaceHost.</summary>
    ISurfaceHost? SurfaceHost => null;
    /// <summary>Ask the platform for an OnRequestFrame callback at the next display refresh. Idle windows must not spin.</summary>
    void RequestFrame();
    /// <summary>Ask for a frame because an animation is running (next display refresh). Default: RequestFrame. Headless
    /// delivers it one virtual frame interval later, so running animations advance only with the virtual clock.</summary>
    void RequestAnimationFrame() => RequestFrame();
    /// <summary>Render and present a completed scene (device-pixel coordinates).</summary>
    void Draw(Scene scene);
    /// <summary>Glyph/image atlas whose tiles the renderer can sample (GPUI: PlatformAtlas).</summary>
    IPlatformAtlas SpriteAtlas { get; }
    /// <summary>Reads back the last presented frame (RGBA8, device pixels). For tests/smoke; needs no OS permission.</summary>
    RgbaImage? CaptureFrame();
    /// <summary>Set by the Window; called at a display refresh after RequestFrame (or when the OS needs a redraw).</summary>
    Action<RequestFrameOptions>? OnRequestFrame { get; set; }
}

// Optional capabilities. Only the backends that implement these features opt in.
internal interface IWindowAccessibility
{
    /// <summary>Accessibility bridge: set by the core window; the platform mirrors its tree to the OS accessibility API.</summary>
    IPlatformAccessibility? Accessibility { get; set; }
}

internal interface IWindowTitlebar
{
    /// <summary>Sets the file the window represents, or null for none (GPUI: set_document_path; macOS: representedFilename, which shows the
    /// proxy icon and sets AXDocument).</summary>
    void SetDocumentPath(string? path);
    /// <summary>The file the window represents, or null.</summary>
    string? DocumentPath { get; }
    /// <summary>Performs the system's titlebar double-click action (GPUI: titlebar_double_click; macOS: the "AppleActionOnDoubleClick"
    /// user setting: Maximize/Fill → zoom when resizable, Minimize → minimize when minimizable, None → nothing). For custom titlebars:
    /// call it from a double-click handler.</summary>
    void TitlebarDoubleClick(bool resizable, bool minimizable);
    /// <summary>Moves the macOS window buttons (traffic lights) to position, window px from the top-left (GPUI: set_traffic_light_position).</summary>
    void SetTrafficLightPosition(Point position);
    /// <summary>Shows or hides the native titlebar including the window buttons (GPUI: set_native_titlebar_visibility).</summary>
    void SetNativeTitlebarVisible(bool visible);
}

internal interface IWindowTabs
{
    /// <summary>The windows in this window's native tab group, in tab order, including this one; null when the platform has no native
    /// tabs (GPUI: tabbed_windows).</summary>
    IReadOnlyList<IPlatformWindow>? TabbedWindows { get; }
    /// <summary>Whether the native tab bar is shown (GPUI: tab_bar_visible).</summary>
    bool TabBarVisible { get; }
    /// <summary>Merges every window with the same tabbing identifier into this window's tab group (GPUI: merge_all_windows; asynchronous
    /// on macOS).</summary>
    void MergeAllWindows();
    /// <summary>Moves this window's tab out into its own window (GPUI: move_tab_to_new_window).</summary>
    void MoveTabToNewWindow();
    /// <summary>Shows or hides the native tab overview (GPUI: toggle_window_tab_overview).</summary>
    void ToggleWindowTabOverview();
    /// <summary>Sets the native tabbing identifier, or null to stop automatic tabbing (GPUI: set_tabbing_identifier).</summary>
    void SetTabbingIdentifier(string? identifier);
    /// <summary>The native tabbing identifier, or null.</summary>
    string? TabbingIdentifier { get; }
    /// <summary>Set by the core window: called after the system performed a native tab action on this window (Window menu or its
    /// shortcuts; GPUI on_move_tab_to_new_window, on_merge_all_windows, on_select_next_tab, on_select_previous_tab, on_toggle_tab_bar).
    /// </summary>
    Action<SystemWindowTabAction>? OnSystemWindowTabAction { get; set; }
}

internal interface IWindowRestoration
{
    /// <summary>The window's native restorable state as an opaque blob (GPUI: native_window_state; macOS: NSWindow restorable state, keyed
    /// archive), or null when the platform has none or the window is fullscreen.</summary>
    byte[]? NativeWindowState();
    /// <summary>Restores a blob from NativeWindowState (GPUI: restore_native_window_state). Empty or invalid data is ignored.</summary>
    void RestoreNativeWindowState(ReadOnlySpan<byte> state);
}
