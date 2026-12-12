// Explicit implementations of the internal backend contracts. The members they forward to are internal, so the
// public type exposes no backend SPI.
namespace Gpx.Headless;

public sealed partial class HeadlessWindow
{
    Size IPlatformWindow.ContentSize => ContentSize;
    float IPlatformWindow.ScaleFactor => ScaleFactor;
    Point IWindowInput.MousePosition => MousePosition;
    Modifiers IWindowInput.Modifiers => Modifiers;
    bool IPlatformWindow.IsActive => IsActive;
    string IWindowPresentation.RendererName => RendererName;
    void IPlatformWindow.SetTitle(string title) => SetTitle(title);
    void IPlatformWindow.Activate() => Activate();
    void IPlatformWindow.Minimize() => Minimize();
    void IPlatformWindow.Zoom() => Zoom();
    void IPlatformWindow.Resize(Size contentSize) => Resize(contentSize);
    ISurfaceHost? IWindowPresentation.SurfaceHost => SurfaceHost;
    bool IPlatformWindow.IsFullscreen => IsFullscreen;
    void IPlatformWindow.ToggleFullscreen() => ToggleFullscreen();
    Bounds IPlatformWindow.ScreenBounds => ScreenBounds;
    void IPlatformWindow.SetScreenPosition(Point origin) => SetScreenPosition(origin);
    bool IPlatformWindow.IsMinimized => IsMinimized;
    bool IPlatformWindow.IsMaximized => IsMaximized;
    uint IPlatformWindow.DisplayId => DisplayId;
    Bounds IPlatformWindow.RestoreBounds => RestoreBounds;
    void IPlatformWindow.PlaySystemBell() => PlaySystemBell();
    Task<int>? IPlatformWindow.Prompt(PromptLevel level, string message, string? detail, IReadOnlyList<PromptButton> answers) => Prompt(level, message, detail, answers);
    WindowAppearance IPlatformWindow.Appearance => Appearance;
    void IPlatformWindow.SetBackgroundAppearance(WindowBackgroundAppearance appearance) => SetBackgroundAppearance(appearance);
    void IPlatformWindow.StartWindowMove() => StartWindowMove();
    void IPlatformWindow.SetEdited(bool edited) => SetEdited(edited);
    bool IPlatformWindow.IsEdited => IsEdited;
    void IPlatformWindow.Close() => Close();
    void IWindowPresentation.RequestFrame() => RequestFrame();
    void IWindowPresentation.RequestAnimationFrame() => RequestAnimationFrame();
    void IWindowPresentation.Draw(Scene scene) => Draw(scene);
    IPlatformAtlas IWindowPresentation.SpriteAtlas => SpriteAtlas;
    void IWindowInput.SetInputHandler(IPlatformInputHandler? handler) => SetInputHandler(handler);
    RgbaImage? IWindowPresentation.CaptureFrame() => CaptureFrame();
    Action<RequestFrameOptions>? IWindowPresentation.OnRequestFrame { get => OnRequestFrame; set => OnRequestFrame = value; }
    Func<PlatformInput, DispatchEventResult>? IWindowInput.OnInput { get => OnInput; set => OnInput = value; }
    Action<bool>? IPlatformWindow.OnActiveStatusChange { get => OnActiveStatusChange; set => OnActiveStatusChange = value; }
    Action<Size, float>? IPlatformWindow.OnResize { get => OnResize; set => OnResize = value; }
    Func<bool>? IPlatformWindow.OnShouldClose { get => OnShouldClose; set => OnShouldClose = value; }
    Action? IPlatformWindow.OnClose { get => OnClose; set => OnClose = value; }
    Action? IPlatformWindow.OnMoved { get => OnMoved; set => OnMoved = value; }
    string IPlatformWindow.Title => Title;
    bool IPlatformWindow.IsResizable => IsResizable;
    bool IPlatformWindow.IsMinimizable => IsMinimizable;
    void IWindowTitlebar.SetDocumentPath(string? path) => SetDocumentPath(path);
    string? IWindowTitlebar.DocumentPath => DocumentPath;
    void IWindowTitlebar.TitlebarDoubleClick(bool resizable, bool minimizable) => TitlebarDoubleClick(resizable, minimizable);
    void IWindowTitlebar.SetTrafficLightPosition(Point position) => SetTrafficLightPosition(position);
    void IWindowTitlebar.SetNativeTitlebarVisible(bool visible) => SetNativeTitlebarVisible(visible);
    Decorations IPlatformWindow.Decorations => Decorations;
    void IPlatformWindow.RequestDecorations(WindowDecorations decorations) => RequestDecorations(decorations);
    void IPlatformWindow.RequestAttention() => RequestAttention();
    WindowVisibility IPlatformWindow.Visibility => Visibility;
    Action<WindowVisibility>? IPlatformWindow.OnVisibilityChange { get => OnVisibilityChange; set => OnVisibilityChange = value; }
    IReadOnlyList<IPlatformWindow>? IWindowTabs.TabbedWindows => TabbedWindows;
    bool IWindowTabs.TabBarVisible => TabBarVisible;
    void IWindowTabs.MergeAllWindows() => MergeAllWindows();
    void IWindowTabs.MoveTabToNewWindow() => MoveTabToNewWindow();
    void IWindowTabs.ToggleWindowTabOverview() => ToggleWindowTabOverview();
    void IWindowTabs.SetTabbingIdentifier(string? identifier) => SetTabbingIdentifier(identifier);
    string? IWindowTabs.TabbingIdentifier => TabbingIdentifier;
    byte[]? IWindowRestoration.NativeWindowState() => NativeWindowState();
    void IWindowRestoration.RestoreNativeWindowState(ReadOnlySpan<byte> state) => RestoreNativeWindowState(state);
    Action<SystemWindowTabAction>? IWindowTabs.OnSystemWindowTabAction { get => OnSystemWindowTabAction; set => OnSystemWindowTabAction = value; }
}
