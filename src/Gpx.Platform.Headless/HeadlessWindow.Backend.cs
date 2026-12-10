// Explicit implementations of the internal backend contracts. The members they forward to are internal, so the
// public type exposes no backend SPI.
namespace Gpx.Headless;

public sealed partial class HeadlessWindow
{
    Size IPlatformWindow.ContentSize => ContentSize;
    float IPlatformWindow.ScaleFactor => ScaleFactor;
    Point IPlatformWindow.MousePosition => MousePosition;
    Modifiers IPlatformWindow.Modifiers => Modifiers;
    bool IPlatformWindow.IsActive => IsActive;
    string IPlatformWindow.RendererName => RendererName;
    void IPlatformWindow.SetTitle(string title) => SetTitle(title);
    void IPlatformWindow.Activate() => Activate();
    void IPlatformWindow.Minimize() => Minimize();
    void IPlatformWindow.Zoom() => Zoom();
    void IPlatformWindow.Resize(Size contentSize) => Resize(contentSize);
    ISurfaceHost? IPlatformWindow.SurfaceHost => SurfaceHost;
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
    void IPlatformWindow.RequestFrame() => RequestFrame();
    void IPlatformWindow.RequestAnimationFrame() => RequestAnimationFrame();
    void IPlatformWindow.Draw(Scene scene) => Draw(scene);
    IPlatformAtlas IPlatformWindow.SpriteAtlas => SpriteAtlas;
    void IPlatformWindow.SetInputHandler(IPlatformInputHandler? handler) => SetInputHandler(handler);
    RgbaImage? IPlatformWindow.CaptureFrame() => CaptureFrame();
    Action<RequestFrameOptions>? IPlatformWindow.OnRequestFrame { get => OnRequestFrame; set => OnRequestFrame = value; }
    Func<PlatformInput, DispatchEventResult>? IPlatformWindow.OnInput { get => OnInput; set => OnInput = value; }
    Action<bool>? IPlatformWindow.OnActiveStatusChange { get => OnActiveStatusChange; set => OnActiveStatusChange = value; }
    Action<Size, float>? IPlatformWindow.OnResize { get => OnResize; set => OnResize = value; }
    Func<bool>? IPlatformWindow.OnShouldClose { get => OnShouldClose; set => OnShouldClose = value; }
    Action? IPlatformWindow.OnClose { get => OnClose; set => OnClose = value; }
    Action? IPlatformWindow.OnMoved { get => OnMoved; set => OnMoved = value; }
    string IPlatformWindow.Title => Title;
    bool IPlatformWindow.IsResizable => IsResizable;
    bool IPlatformWindow.IsMinimizable => IsMinimizable;
    void IPlatformWindow.SetDocumentPath(string? path) => SetDocumentPath(path);
    string? IPlatformWindow.DocumentPath => DocumentPath;
    void IPlatformWindow.TitlebarDoubleClick(bool resizable, bool minimizable) => TitlebarDoubleClick(resizable, minimizable);
    void IPlatformWindow.SetTrafficLightPosition(Point position) => SetTrafficLightPosition(position);
    void IPlatformWindow.SetNativeTitlebarVisible(bool visible) => SetNativeTitlebarVisible(visible);
    Decorations IPlatformWindow.Decorations => Decorations;
    void IPlatformWindow.RequestDecorations(WindowDecorations decorations) => RequestDecorations(decorations);
    void IPlatformWindow.RequestAttention() => RequestAttention();
    WindowVisibility IPlatformWindow.Visibility => Visibility;
    Action<WindowVisibility>? IPlatformWindow.OnVisibilityChange { get => OnVisibilityChange; set => OnVisibilityChange = value; }
    IReadOnlyList<IPlatformWindow>? IPlatformWindow.TabbedWindows => TabbedWindows;
    bool IPlatformWindow.TabBarVisible => TabBarVisible;
    void IPlatformWindow.MergeAllWindows() => MergeAllWindows();
    void IPlatformWindow.MoveTabToNewWindow() => MoveTabToNewWindow();
    void IPlatformWindow.ToggleWindowTabOverview() => ToggleWindowTabOverview();
    void IPlatformWindow.SetTabbingIdentifier(string? identifier) => SetTabbingIdentifier(identifier);
    string? IPlatformWindow.TabbingIdentifier => TabbingIdentifier;
    byte[]? IPlatformWindow.NativeWindowState() => NativeWindowState();
    void IPlatformWindow.RestoreNativeWindowState(ReadOnlySpan<byte> state) => RestoreNativeWindowState(state);
    Action<SystemWindowTabAction>? IPlatformWindow.OnSystemWindowTabAction { get => OnSystemWindowTabAction; set => OnSystemWindowTabAction = value; }
}
public sealed partial class HeadlessWindow
{

}
public sealed partial class HeadlessWindow
{

}
