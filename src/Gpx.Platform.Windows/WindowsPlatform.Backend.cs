namespace Gpx.Platform.Windows;

public sealed partial class WindowsPlatform
{
    IPlatformDispatcher IPlatformBackend.Dispatcher => Dispatcher;
    IPlatformTextSystem IPlatformBackend.TextSystem => TextSystem;
    void IPlatformBackend.Run(Action onFinishLaunching) => Run(onFinishLaunching);
    void IPlatformBackend.Quit() => Quit();
    IPlatformWindow IPlatformBackend.OpenWindow(WindowOptions options) => OpenWindow(options);
    void IPlatformBackend.OnQuit(Action callback) => OnQuit(callback);
    void IPlatformBackend.SetMenus(IReadOnlyList<PlatformMenu> menus) => SetMenus(menus);
    Action<IAction>? IPlatformBackend.OnMenuAction { get => OnMenuAction; set => OnMenuAction = value; }
    Func<IAction, bool>? IPlatformBackend.OnValidateMenuAction { get => OnValidateMenuAction; set => OnValidateMenuAction = value; }
    string? IPlatformBackend.ReadClipboardText() => ReadClipboardText();
    void IPlatformBackend.WriteClipboardText(string text) => WriteClipboardText(text);
    IReadOnlyList<PlatformDisplay> IPlatformBackend.Displays => Displays;
    WindowAppearance IPlatformBackend.Appearance => Appearance;
    void IPlatformBackend.OnAppearanceChange(Action callback) => OnAppearanceChange(callback);
    KeyboardLayout IPlatformBackend.KeyboardLayout => KeyboardLayout;
    void IPlatformBackend.OnKeyboardLayoutChange(Action callback) => OnKeyboardLayoutChange(callback);
    bool IPlatformBackend.ShouldAutoHideScrollbars => ShouldAutoHideScrollbars;
    ScrollbarSettings IPlatformBackend.ScrollbarSettings => ScrollbarSettings;
    void IPlatformBackend.OnScrollbarSettingsChange(Action callback) => OnScrollbarSettingsChange(callback);
    DecodedImage? IPlatformBackend.DecodeImage(ReadOnlySpan<byte> data) => DecodeImage(data);
    RgbaImage? IPlatformBackend.RasterizeSvg(ReadOnlySpan<byte> svg, IntSize size) => RasterizeSvg(svg, size);
    RgbaImage? IPlatformBackend.RasterizeSvg(ReadOnlySpan<byte> svg, IntSize size, TransformationMatrix unitToOutput) => RasterizeSvg(svg, size, unitToOutput);
}
