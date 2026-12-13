// Explicit implementations of the internal backend contracts. The members they forward to are internal, so the
// public type exposes no backend SPI.
namespace Gpx.Platform.Linux;

public sealed partial class LinuxPlatform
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
    string? IPlatformBackend.ReadClipboardText() => ReadClipboardText();
    void IPlatformBackend.WriteClipboardText(string text) => WriteClipboardText(text);
    string? IPlatformBackend.ReadPrimaryText() => ReadPrimaryText();
    void IPlatformBackend.WritePrimaryText(string text) => WritePrimaryText(text);
    void IPlatformBackend.SetCursorStyle(CursorStyle style) => SetCursorStyle(style);
    IReadOnlyList<PlatformDisplay> IPlatformBackend.Displays => Displays;
    WindowAppearance IPlatformBackend.Appearance => Appearance;
    void IPlatformBackend.OnAppearanceChange(Action callback) => OnAppearanceChange(callback);
    bool IPlatformBackend.ShouldAutoHideScrollbars => ScrollbarSettings.AutoHide;
    ScrollbarSettings IPlatformBackend.ScrollbarSettings => ScrollbarSettings;
    void IPlatformBackend.OnScrollbarSettingsChange(Action callback) => OnScrollbarSettingsChange(callback);
    Task<IReadOnlyList<string>?> IPlatformBackend.PromptForPaths(PathPromptOptions options) => PromptForPaths(options);
    Task<string?> IPlatformBackend.PromptForNewPath(string directory, string? suggestedName) => PromptForNewPath(directory, suggestedName);
    DecodedImage? IPlatformBackend.DecodeImage(ReadOnlySpan<byte> data) => DecodeImage(data);
    RgbaImage? IPlatformBackend.RasterizeSvg(ReadOnlySpan<byte> svg, IntSize size) => RasterizeSvg(svg, size);
    RgbaImage? IPlatformBackend.RasterizeSvg(ReadOnlySpan<byte> svg, IntSize size, TransformationMatrix unitToOutput) => RasterizeSvg(svg, size, unitToOutput);
}
