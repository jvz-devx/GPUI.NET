namespace Gpx.Platform.Linux.Accessibility;

internal sealed class WaylandAtspiHost(IPlatformWindow window, IPlatformBackend platform, Func<IPlatformInputHandler?> getInputHandler) : IAtspiWindowHost
{
    public string Title => window.Title;
    public bool IsActive => window.IsActive;
    public float ScaleFactor => window.ScaleFactor;
    // Wayland clients know their local geometry. The compositor owns desktop placement.
    public (int X, int Y) ClientOriginOnScreen() => (0, 0);
    public Size ContentSize => window.ContentSize;
    public IPlatformInputHandler? InputHandler => getInputHandler();
    public bool IsUiThread => platform.Dispatcher.IsMainThread;
    public string? ReadClipboardText() => platform.ReadClipboardText();
    public bool TryWriteClipboardText(string text)
    {
        platform.WriteClipboardText(text);
        return platform.ReadClipboardText() == text;
    }
}
