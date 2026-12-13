// Explicit implementations of the internal backend contracts. The members they forward to are internal, so the
// public type exposes no backend SPI.
namespace Gpx.Headless;

public sealed partial class HeadlessPlatform
{
    IPlatformDispatcher IPlatformBackend.Dispatcher => Dispatcher;
    IPlatformTextSystem IPlatformBackend.TextSystem => TextSystem;
    void IPlatformBackend.Run(Action onFinishLaunching) => Run(onFinishLaunching);
    void IPlatformBackend.Quit() => Quit();
    void IPlatformBackend.Activate(bool ignoringOtherApps) => Activate(ignoringOtherApps);
    void IPlatformBackend.Hide() => Hide();
    IPlatformWindow IPlatformBackend.OpenWindow(WindowOptions options) => OpenWindow(options);
    void IPlatformBackend.OnQuit(Action callback) => OnQuit(callback);
    void IPlatformBackend.OnReopen(Action callback) => OnReopen(callback);
    void IPlatformBackend.SetMenus(IReadOnlyList<PlatformMenu> menus) => SetMenus(menus);
    Action<IAction>? IPlatformBackend.OnMenuAction { get => OnMenuAction; set => OnMenuAction = value; }
    Func<IAction, bool>? IPlatformBackend.OnValidateMenuAction { get => OnValidateMenuAction; set => OnValidateMenuAction = value; }
    string? IPlatformBackend.ReadClipboardText() => ReadClipboardText();
    void IPlatformBackend.WriteClipboardText(string text) => WriteClipboardText(text);
    ThermalState IPlatformBackend.ThermalState => ThermalState;
    PowerMode IPlatformBackend.PowerMode => PowerMode;
    void IPlatformBackend.SetCursorStyle(CursorStyle style) => SetCursorStyle(style);
    bool IPlatformBackend.RequiresRecordingConsent => RequiresRecordingConsent;
    bool IPlatformBackend.UsesDesktopQuitPolicy => UsesDesktopQuitPolicy;
    bool IPlatformBackend.ThrottlesFramesByDefault => ThrottlesFramesByDefault;
    WindowAppearance IPlatformBackend.Appearance => Appearance;
    KeyboardLayout IPlatformBackend.KeyboardLayout => KeyboardLayout;
    bool IPlatformBackend.ShouldAutoHideScrollbars => ShouldAutoHideScrollbars;
    ScrollbarSettings IPlatformBackend.ScrollbarSettings => ScrollbarSettings;
}
