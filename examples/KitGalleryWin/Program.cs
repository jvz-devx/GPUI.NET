using System.Runtime.Versioning;
using Gpx;
using Gpx.Platform.Windows;
using WorkbenchExample;

namespace KitGalleryExample;

[SupportedOSPlatform("windows")]
static class Program
{
    [STAThread]
    static int Main(string[] args) => DesktopGallery.MainLoop(args, "KitGalleryWin", () => new WindowsPlatform(),
        p => new WindowsDriver(((WindowsPlatform)p).LastOpenedWindow!));
}

[SupportedOSPlatform("windows")]
sealed class WindowsDriver(WindowsWindow window) : IKitDriver
{
    public string Name => "windows-sendmessage";
    public string Injection => "Synthetic Win32 messages sent to the gallery HWND with simulated modifier state.";
    public IPlatformWindow Native => window;
    public bool PrivateClipboard => WindowsPlatform.UsesPrivateClipboard;
    public void Click(Point logical) => window.SimulateClick(logical);
    public void Text(string text) => window.SimulateText(text);
    public void Keys(string keys)
    {
        foreach (var k in KitKeys.Parse(keys))
        {
            int vk = k.Key switch
            {
                "tab" => 0x09, "enter" => 0x0d, "escape" => 0x1b, "space" => 0x20, "down" => 0x28,
                { Length: 1 } c => char.ToUpperInvariant(c[0]),
                _ => throw new ArgumentOutOfRangeException(nameof(keys), k.Key, "Unsupported gallery key")
            };
            window.SimulatedModifiers = k.Modifiers;
            try { window.SimulateVirtualKey(vk); }
            finally { window.SimulatedModifiers = null; }
        }
    }
    public async Task<NativeA11ySnapshot?> NativeAccessibility(TimeSpan timeout)
    {
        var summary = await UiaSummary.Collect(window.Hwnd, timeout);
        return new("in-process UIA", summary.Items, summary.Error, summary.Json(summary.Elements));
    }
}
