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
    void IPlatformBackend.SetDockMenu(IReadOnlyList<PlatformMenuItem> items) => SetDockMenu(items);
    Func<IAction, bool>? IPlatformBackend.OnValidateMenuAction { get => OnValidateMenuAction; set => OnValidateMenuAction = value; }
    string? IPlatformBackend.ReadClipboardText() => ReadClipboardText();
    void IPlatformBackend.WriteClipboardText(string text) => WriteClipboardText(text);
    ClipboardItem? IPlatformBackend.ReadFromClipboard() => ReadFromClipboard();
    void IPlatformBackend.WriteToClipboard(ClipboardItem item) => WriteToClipboard(item);
    Task<ClipboardItem?> IPlatformBackend.ReadFromClipboardAsync() => ReadFromClipboardAsync();
    ClipboardItem? IPlatformBackend.ReadFromFindPasteboard() => ReadFromFindPasteboard();
    void IPlatformBackend.WriteToFindPasteboard(ClipboardItem item) => WriteToFindPasteboard(item);
    string? IPlatformBackend.ReadPrimaryText() => ReadPrimaryText();
    void IPlatformBackend.WritePrimaryText(string text) => WritePrimaryText(text);
    ClipboardItem? IPlatformBackend.ReadFromPrimary() => ReadFromPrimary();
    void IPlatformBackend.WriteToPrimary(ClipboardItem item) => WriteToPrimary(item);
    ThermalState IPlatformBackend.ThermalState => ThermalState;
    void IPlatformBackend.OnThermalStateChange(Action callback) => OnThermalStateChange(callback);
    PowerMode IPlatformBackend.PowerMode => PowerMode;
    void IPlatformBackend.OnPowerModeChange(Action callback) => OnPowerModeChange(callback);
    void IPlatformBackend.SetCursorStyle(CursorStyle style) => SetCursorStyle(style);
    bool IPlatformBackend.RequiresRecordingConsent => RequiresRecordingConsent;
    bool IPlatformBackend.UsesDesktopQuitPolicy => UsesDesktopQuitPolicy;
    bool IPlatformBackend.ThrottlesFramesByDefault => ThrottlesFramesByDefault;
    IReadOnlyList<PlatformDisplay> IPlatformBackend.Displays => Displays;
    void IPlatformBackend.OnDisplaysChange(Action callback) => OnDisplaysChange(callback);
    WindowAppearance IPlatformBackend.Appearance => Appearance;
    void IPlatformBackend.OnAppearanceChange(Action callback) => OnAppearanceChange(callback);
    void IPlatformBackend.OpenUrl(string url) => OpenUrl(url);
    void IPlatformBackend.RevealPath(string path) => RevealPath(path);
    void IPlatformBackend.OpenWithSystem(string path) => OpenWithSystem(path);
    Task<IReadOnlyList<string>?> IPlatformBackend.PromptForPaths(PathPromptOptions options) => PromptForPaths(options);
    Task<string?> IPlatformBackend.PromptForNewPath(string directory, string? suggestedName) => PromptForNewPath(directory, suggestedName);
    KeyboardLayout IPlatformBackend.KeyboardLayout => KeyboardLayout;
    void IPlatformBackend.OnKeyboardLayoutChange(Action callback) => OnKeyboardLayoutChange(callback);
    bool IPlatformBackend.ShouldAutoHideScrollbars => ShouldAutoHideScrollbars;
    DecodedImage? IPlatformBackend.DecodeImage(ReadOnlySpan<byte> data) => DecodeImage(data);
    RgbaImage? IPlatformBackend.RasterizeSvg(ReadOnlySpan<byte> svg, IntSize size) => RasterizeSvg(svg, size);
}
