using System.Runtime.InteropServices.JavaScript;
using Gpx.Rendering;

namespace Gpx.Platform.Web;

internal sealed partial class WebWindow : IPlatformWindow, IWindowAccessibility, ISurfaceHost
{
    readonly SoftwarePresenterCore _presenter = new("software-canvas", "SoftwareRaster + putImageData");
    bool _closed, _requested;
    public Size ContentSize { get; private set; }
    public float ScaleFactor { get; private set; }
    public bool IsActive { get; private set; }
    public Point MousePosition { get; private set; }
    public Modifiers Modifiers { get; private set; }
    public string Title { get; private set; } = "";
    readonly WebGpu? _gpu = WebGpu.Available() ? new WebGpu() : null;
    bool _gpuFrame;
    public string RendererName => RendererInfo.Renderer;
    public RendererInfo RendererInfo => _gpuFrame ? WebGpu.Info : _presenter.Info;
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

    readonly Dictionary<SurfaceId, (IntSize Size, byte[] Pixels)> _surfaces = [];
    public ISurfaceHost SurfaceHost => this;

    public void UploadSurface(SurfaceId id, ulong generation, IntSize size, ReadOnlySpan<byte> rgba)
    {
        if (!_surfaces.TryGetValue(id, out var current) || current.Size != size)
            _surfaces[id] = current = (size, new byte[rgba.Length]);
        rgba.CopyTo(current.Pixels);
    }

    public void DestroySurface(SurfaceId id) => _surfaces.Remove(id);
    (IntSize, byte[])? Lookup(SurfaceId id) => _surfaces.TryGetValue(id, out var frame) ? frame : null;

    public unsafe void Draw(Scene scene)
    {
        _gpuFrame = _gpu?.TryDraw(scene, _presenter.Atlas, _surfaces) == true;
        if (_gpuFrame) return;
        var frame = _presenter.Render(scene, _surfaces.Count == 0 ? null : Lookup);
        // Consume synchronously. A later allocation or memory growth can invalidate a JS view over WASM memory.
        fixed (byte* pixels = frame.Pixels) Present((int)pixels, frame.Width, frame.Height);
        _presenter.Show();
    }
    public RgbaImage? CaptureFrame() => _gpuFrame ? _gpu!.Capture() : _presenter.Capture();

    [JSExport]
    internal static void DeviceLost() => WebPlatform.Dispatch(w => w.OnRequestFrame?.Invoke(new(false, true)));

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

    [JSExport]
    internal static bool Wheel(double x, double y, double dx, double dy, int mode, int flags)
    {
        var result = DispatchEventResult.Unhandled;
        WebPlatform.Dispatch(w =>
        {
            w.MousePosition = new((float)x, (float)y);
            w.Modifiers = WebInput.Decode(flags);
            var delta = WebInput.Wheel(new((float)dx, (float)dy), mode, w.ContentSize);
            result = w.OnInput?.Invoke(new ScrollWheelEvent(w.MousePosition, delta, w.Modifiers)) ?? result;
        });
        return !result.Propagate || result.DefaultPrevented;
    }

    IPlatformInputHandler? _editor;
    int _field;

    public void SetInputHandler(IPlatformInputHandler? handler)
    {
        if (_editor == null && handler == null) return;
        // A new wrapper is installed each frame. Retain the IME session only while the same field owns focus.
        if (_editor is not PlatformInputHandler old || handler is not PlatformInputHandler next ||
            old.FocusIdentity != next.FocusIdentity) _field++;
        _editor = handler;
        if (handler is not { AcceptsTextInput: true } || handler.SelectedTextRange(false) is not { } selection)
        {
            SyncEditor(0, 0, 0, false);
            return;
        }
        int caret = selection.Reversed ? selection.Range.Start : selection.Range.End;
        var bounds = handler.BoundsForRange(new(caret, caret)) ?? default;
        SyncEditor(_field, bounds.Left, bounds.Top, handler.IsSecure);
    }

    [JSExport]
    internal static void Edit(int field, string operation, string text) => WebPlatform.Dispatch(w =>
    {
        if (field == w._field) WebInput.Edit(w._editor, operation, text);
    });

    [JSImport("syncEditor", "gpx")]
    static partial void SyncEditor(int field, double x, double y, bool secure);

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
        _surfaces.Clear();
        Accessibility = null;
        _presenter.Release();
    }

    [JSImport("viewport", "gpx")] private static partial double[] Viewport();
    [JSImport("title", "gpx")] private static partial void SetDocumentTitle(string title);
    [JSImport("focus", "gpx")] private static partial void FocusCanvas();
    [JSImport("schedule", "gpx")] private static partial void Schedule();
    [JSImport("present", "gpx")] private static partial void Present(int address, int width, int height);
}
