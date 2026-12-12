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
    void IPlatformWindow.Activate() => Activate();
    void IPlatformWindow.Minimize() => Minimize();
    void IPlatformWindow.Zoom() => Zoom();
    bool IPlatformWindow.IsFullscreen => IsFullscreen;
    Bounds IPlatformWindow.ScreenBounds => ScreenBounds;
    void IPlatformWindow.SetScreenPosition(Point origin) => SetScreenPosition(origin);
    bool IPlatformWindow.IsMinimized => IsMinimized;
    Bounds IPlatformWindow.RestoreBounds => RestoreBounds;
    WindowAppearance IPlatformWindow.Appearance => Appearance;
    bool IPlatformWindow.IsEdited => IsEdited;
    void IPlatformWindow.Close() => Close();
    void IWindowPresentation.RequestFrame() => RequestFrame();
    void IWindowPresentation.Draw(Scene scene) => Draw(scene);
    RgbaImage? IWindowPresentation.CaptureFrame() => CaptureFrame();
    Action<RequestFrameOptions>? IWindowPresentation.OnRequestFrame { get => OnRequestFrame; set => OnRequestFrame = value; }
    Func<PlatformInput, DispatchEventResult>? IWindowInput.OnInput { get => OnInput; set => OnInput = value; }
    Action<bool>? IPlatformWindow.OnActiveStatusChange { get => OnActiveStatusChange; set => OnActiveStatusChange = value; }
    Action<Size, float>? IPlatformWindow.OnResize { get => OnResize; set => OnResize = value; }
    Func<bool>? IPlatformWindow.OnShouldClose { get => OnShouldClose; set => OnShouldClose = value; }
    Action? IPlatformWindow.OnClose { get => OnClose; set => OnClose = value; }
    Action? IPlatformWindow.OnMoved { get => OnMoved; set => OnMoved = value; }
    string IPlatformWindow.Title => Title;
    string? IWindowTitlebar.DocumentPath => DocumentPath;
    WindowVisibility IPlatformWindow.Visibility => Visibility;
    Action<WindowVisibility>? IPlatformWindow.OnVisibilityChange { get => OnVisibilityChange; set => OnVisibilityChange = value; }
    IReadOnlyList<IPlatformWindow>? IWindowTabs.TabbedWindows => TabbedWindows;
    bool IWindowTabs.TabBarVisible => TabBarVisible;
    void IWindowTabs.MergeAllWindows() => MergeAllWindows();
    void IWindowTabs.MoveTabToNewWindow() => MoveTabToNewWindow();
    string? IWindowTabs.TabbingIdentifier => TabbingIdentifier;
    Action<SystemWindowTabAction>? IWindowTabs.OnSystemWindowTabAction { get => OnSystemWindowTabAction; set => OnSystemWindowTabAction = value; }
}
