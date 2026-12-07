namespace Gpx.Platform.Linux;

internal interface ILinuxBackend
{
    string Name { get; }
    string DisplayName { get; }
    float ScaleFactor { get; }
    string ScaleSource { get; }
    double FrameIntervalMs { get; }
    string PointerBackend { get; }
    string KeyboardBackend { get; }
    string InputMethod { get; }
    KeyboardLayout KeyboardLayout { get; }
    IReadOnlyList<PlatformDisplay> Displays { get; }
    IPlatformWindow? LastOpenedPlatformWindow { get; }
    string PortalParentWindow { get; }
    XcursorSettings CursorSettings { get; }

    void RunOnce(int maxWaitMs);
    IPlatformWindow OpenWindow(WindowOptions options);
    void Activate();
    void Hide();
    void WatchDisplays();
    void SetCursorStyle(CursorStyle style);
    string CursorSource(CursorStyle style);
    string? ReadClipboardText();
    void WriteClipboardText(string text);
    string? ReadPrimaryText();
    void WritePrimaryText(string text);
    ClipboardItem? ReadFromClipboard();
    Task<ClipboardItem?> ReadFromClipboardAsync();
    void WriteToClipboard(ClipboardItem item);
    ClipboardItem? ReadFromPrimary();
    void WriteToPrimary(ClipboardItem item);
    void OpenWithSystem(string path);
    void OpenUrl(string url);
    void RevealPath(string path);
    void Shutdown(Action<IDisposable?> disposeSharedServices);
}
