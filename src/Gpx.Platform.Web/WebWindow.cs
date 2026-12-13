using System.Runtime.InteropServices.JavaScript;
using Gpx.Rendering;

namespace Gpx.Platform.Web;

internal sealed partial class WebWindow : IPlatformWindow
{
    readonly SoftwarePresenterCore _presenter = new("software-canvas", "SoftwareRaster + putImageData");
    bool _closed, _requested;
    public Size ContentSize { get; private set; }
    public float ScaleFactor { get; private set; }
    public bool IsActive { get; private set; }
    public Point MousePosition { get; private set; }
    public Modifiers Modifiers { get; private set; }
    public string Title { get; private set; } = "";
    public string RendererName => _presenter.Info.Renderer;
    public RendererInfo RendererInfo => _presenter.Info;
    public IPlatformAtlas SpriteAtlas => _presenter.Atlas;
    public Action<RequestFrameOptions>? OnRequestFrame { get; set; }
    public Action<bool>? OnActiveStatusChange { get; set; }
    public Action<Size, float>? OnResize { get; set; }
    public Func<bool>? OnShouldClose { get; set; }
    public Action? OnClose { get; set; }
    public Func<PlatformInput, DispatchEventResult>? OnInput { get; set; }

    internal WebWindow(WindowOptions options)
    {
        SetTitle(options.Title);
        if (options.Focus) Activate();
        var viewport = Viewport();
        ContentSize = new((float)viewport[0], (float)viewport[1]);
        ScaleFactor = (float)viewport[2];
        IsActive = viewport[3] != 0;
    }

    public void RequestFrame()
    {
        if (_requested || _closed) return;
        _requested = true;
        Schedule();
    }

    [JSExport]
    internal static void Frame() => WebPlatform.Dispatch(w =>
    {
        w._requested = false;
        if (!w._closed) w.OnRequestFrame?.Invoke(default);
    });

    public unsafe void Draw(Scene scene)
    {
        var frame = _presenter.Render(scene);
        // Consume synchronously. A later allocation or memory growth can invalidate a JS view over WASM memory.
        fixed (byte* pixels = frame.Pixels) Present((int)pixels, frame.Width, frame.Height);
        _presenter.Show();
    }
    public RgbaImage? CaptureFrame() => _presenter.Capture();

    [JSExport]
    internal static void ResizeCanvas(double width, double height, double scale) => WebPlatform.Dispatch(w =>
    {
        var size = new Size((float)width, (float)height);
        if (w.ContentSize == size && w.ScaleFactor == (float)scale) return;
        w.ContentSize = size;
        w.ScaleFactor = (float)scale;
        w.OnResize?.Invoke(size, w.ScaleFactor);
    });

    [JSExport]
    internal static void Focus(bool active) => WebPlatform.Dispatch(w =>
    {
        if (active == w.IsActive) return;
        w.IsActive = active;
        if (!active) w.Modifiers = default;
        w.OnActiveStatusChange?.Invoke(active);
    });

    [JSExport]
    internal static void Pointer(string type, double x, double y, int button, int buttons, int flags, int clicks)
        => WebPlatform.Dispatch(w =>
        {
            var p = w.MousePosition = new((float)x, (float)y);
            var m = w.Modifiers = WebInput.Decode(flags);
            w.OnInput?.Invoke(type switch
            {
                "pointerdown" => new MouseDownEvent(WebInput.Button(button), p, m, clicks),
                "pointerup" => new MouseUpEvent(WebInput.Button(button), p, m, clicks),
                "pointermove" => new MouseMoveEvent(p, WebInput.Pressed(buttons), m),
                _ => new MouseExitEvent(p, WebInput.Pressed(buttons), m),
            });
        });

    [JSExport]
    internal static bool Key(string key, int flags, bool down, bool repeat)
    {
        var result = DispatchEventResult.Unhandled;
        WebPlatform.Dispatch(w =>
        {
            w.Modifiers = WebInput.Decode(flags);
            result = w.OnInput?.Invoke(WebInput.Key(key, flags, down, repeat)) ?? result;
        });
        return !result.Propagate || result.DefaultPrevented;
    }

    public void SetInputHandler(IPlatformInputHandler? handler) { }
    public void SetTitle(string title) => SetDocumentTitle(Title = title);
    public void Activate() => FocusCanvas();
    public void Minimize() { }
    public void Zoom() { }
    public void Resize(Size size) { } // The host page owns the viewport.
    public void Close()
    {
        if (_closed) return;
        _closed = true;
        OnClose?.Invoke();
    }
    public void Dispose()
    {
        _closed = true;
        _presenter.Release();
    }

    [JSImport("viewport", "gpx")] private static partial double[] Viewport();
    [JSImport("title", "gpx")] private static partial void SetDocumentTitle(string title);
    [JSImport("focus", "gpx")] private static partial void FocusCanvas();
    [JSImport("schedule", "gpx")] private static partial void Schedule();
    [JSImport("present", "gpx")] private static partial void Present(int address, int width, int height);
}
