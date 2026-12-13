// Explicit implementations of the internal backend contracts. The members they forward to are internal, so the
// public type exposes no backend SPI.
namespace Gpx.Platform.Mac;

public sealed partial class MacPlatform
{
    IPlatformDispatcher IPlatformBackend.Dispatcher => Dispatcher;
    void IPlatformBackend.Quit() => Quit();
    IPlatformWindow IPlatformBackend.OpenWindow(WindowOptions options) => OpenWindow(options);
    void IPlatformBackend.SetMenus(IReadOnlyList<PlatformMenu> menus) => SetMenus(menus);
    Action<IAction>? IPlatformBackend.OnMenuAction { get => OnMenuAction; set => OnMenuAction = value; }
    Func<IAction, bool>? IPlatformBackend.OnValidateMenuAction { get => OnValidateMenuAction; set => OnValidateMenuAction = value; }
    string? IPlatformBackend.ReadClipboardText() => ReadClipboardText();
    void IPlatformBackend.WriteClipboardText(string text) => WriteClipboardText(text);
    void IPlatformBackend.OnThermalStateChange(Action callback) => OnThermalStateChange(callback);
    void IPlatformBackend.OnPowerModeChange(Action callback) => OnPowerModeChange(callback);
    IReadOnlyList<PlatformDisplay> IPlatformBackend.Displays => Displays;
    WindowAppearance IPlatformBackend.Appearance => Appearance;
    void IPlatformBackend.OnAppearanceChange(Action callback) => OnAppearanceChange(callback);
    void IPlatformBackend.OpenUrl(string url) => OpenUrl(url);
    void IPlatformBackend.RevealPath(string path) => RevealPath(path);
    KeyboardLayout IPlatformBackend.KeyboardLayout => KeyboardLayout;
    bool IPlatformBackend.ShouldAutoHideScrollbars => ShouldAutoHideScrollbars;
    ScrollbarSettings IPlatformBackend.ScrollbarSettings => ScrollbarSettings;
    void IPlatformBackend.OnScrollbarSettingsChange(Action callback) => OnScrollbarSettingsChange(callback);
    DecodedImage? IPlatformBackend.DecodeImage(ReadOnlySpan<byte> data) => DecodeImage(data);
    RgbaImage? IPlatformBackend.RasterizeSvg(ReadOnlySpan<byte> svg, IntSize size) => RasterizeSvg(svg, size);
    RgbaImage? IPlatformBackend.RasterizeSvg(ReadOnlySpan<byte> svg, IntSize size, TransformationMatrix unitToOutput) => RasterizeSvg(svg, size, unitToOutput);
}
