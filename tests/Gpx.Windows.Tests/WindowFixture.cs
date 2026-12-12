using System.Runtime.Versioning;

namespace Gpx.Windows.Tests;

[SupportedOSPlatform("windows")]
static class WindowFixture
{
    public static void PumpUntil(Func<bool> cond, int timeoutMs = 2000)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        while (!cond() && sw.ElapsedMilliseconds < timeoutMs) { Shared.Platform.PumpMessages(); Thread.Sleep(2); }
        Shared.Platform.PumpMessages();
    }

    public static WindowsWindow WgpuWindow(string title, Bounds bounds) =>
        (WindowsWindow)Shared.Platform.OpenWindow(new WindowOptions
        {
            Title = title, Show = false, Focus = false, Bounds = bounds, Renderer = RendererPreference.Wgpu,
        });

    public static void DrawSolid(this WindowsWindow w, Rgba c) => w.Draw(new Scene { ViewportSize = w.DevicePixelSize, ClearColor = c, ScaleFactor = w.ScaleFactor });

    public static void CheckCaptureWidth(this WindowsWindow w)
    {
        var img = Assert.NotNull(w.CaptureFrame());
        Assert.Equal(w.DevicePixelSize.Width, img.Width);
    }
}

/// <summary>One hidden core window on the shared UI thread. UIA can request collection before the first frame.</summary>
[SupportedOSPlatform("windows")]
class AppWindow<TView> : IDisposable where TView : class, IRender<TView>
{
    public readonly WindowHandle<TView> Handle;
    public readonly WindowsWindow Native;
    public App App => Shared.Application.App;
    public Window Window => Handle.Window;
    public TView View => Handle.Read(App);

    public AppWindow(string title, Point at, Size size, Func<Context<TView>, TView> make, bool active = false)
    {
        Handle = App.OpenWindow(new WindowOptions { Title = title, Show = false, Focus = false, Bounds = new Bounds(at, size) }, (w, cx) => cx.New(make));
        Native = Shared.Platform.LastOpenedPlatformWindow as WindowsWindow ?? throw new InvalidOperationException("no native window");
        if (active) Window.AccessibilityActive = true;
        Frame();
    }

    public void Frame() { Shared.Pump(); Native.DrawNow(); Shared.Pump(); }
    public void Dispose() { Native.Close(); Shared.Pump(); }
}
