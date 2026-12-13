using System.Runtime.InteropServices.JavaScript;
using System.Runtime.Versioning;

[assembly: SupportedOSPlatform("browser")]

namespace Gpx.Platform.Web;

// Browser callbacks outlive Main. Application.Run would shut down the AppCore before the first animation frame.
internal sealed partial class WebPlatform : IPlatformBackend, IPlatformDispatcher
{
    static WebPlatform? _current;
    readonly DispatcherTimers _timers;
    readonly AppCore _core;
    WebWindow? _window;
    Action? _quit;
    string? _eventText;
    bool _clipboardEvent;

    WebPlatform()
    {
        _timers = new(TimeProvider.System, action => Post(() => Invoke(action)));
        _core = new(this);
    }

    internal static void Start(Action<App> open)
    {
        if (_current != null) throw new InvalidOperationException("Gpx is already running on this page.");
        var host = _current = new WebPlatform();
        host.OnQuit(host._core.Shutdown);
        try
        {
            host.Invoke(() =>
            {
                host._core.Batch(host._core.DisplaysChanged);
                host._core.Batch(() => open(host._core.Root));
            });
        }
        catch { host.Quit(); throw; }
    }

    void Invoke(Action action)
    {
        if (_core.ShutDown) return;
        var previous = SynchronizationContext.Current;
        try
        {
            SynchronizationContext.SetSynchronizationContext(_core.SyncContext);
            action();
        }
        finally { SynchronizationContext.SetSynchronizationContext(previous); }
    }

    internal static void Dispatch(Action<WebWindow> action)
    {
        if (_current is { _window: { } window } host) host.Invoke(() => action(window));
    }

    [JSExport]
    internal static void Stop() => _current?.Quit();

    public string Name => "browser-wasm";
    public IPlatformDispatcher Dispatcher => this;
    public IPlatformTextSystem TextSystem { get; } = new WebTextSystem();
    public bool IsMainThread => true; // Single-threaded browser-wasm only.
    public void DispatchOnMainThread(Action action) => _timers.Post(action);
    public void DispatchAfter(TimeSpan delay, Action action) => _timers.Schedule(delay, action);
    public void Run(Action launch) => throw new NotSupportedException("The browser owns the event loop.");
    public void OnQuit(Action callback) => _quit += callback;
    public void Quit()
    {
        if (_current != this) return;
        _current = null;
        try { _quit?.Invoke(); }
        finally
        {
            _timers.Close();
            DispatcherLifecycle.Stop(this);
            _window?.Dispose();
            _window = null;
        }
    }

    public IPlatformWindow OpenWindow(WindowOptions options)
    {
        if (options.Kind == WindowKind.AnchoredPopup) throw new PopupNotSupportedException();
        if (_window != null) throw new NotSupportedException("The browser host supports one window.");
        return _window = new WebWindow(options);
    }

    public void Activate(bool ignoringOtherApps) => _window?.Activate();
    public void Hide() { }
    public void OnReopen(Action callback) { }
    public void SetMenus(IReadOnlyList<PlatformMenu> menus) { }
    public Action<IAction>? OnMenuAction { get; set; }
    // Clipboard events are the only synchronous access browsers provide. Never reuse a previous paste.
    public string? ReadClipboardText() => _eventText;
    public void WriteClipboardText(string text)
    {
        if (_clipboardEvent) _eventText = text;
        else WriteText(text);
    }

    public async Task<ClipboardItem?> ReadFromClipboardAsync()
    {
        try { return ClipboardItem.FromString(await ReadText()); }
        catch (JSException error) { throw new ClipboardReadException(ClipboardReadError.Denied, error.Message); }
    }

    [JSExport]
    internal static string? Clipboard(string key, string? text)
    {
        if (_current is not { } host) return null;
        host._eventText = text;
        host._clipboardEvent = true;
        try
        {
            WebWindow.Key(key, 1, true, false);
            return host._eventText;
        }
        finally
        {
            host._clipboardEvent = false;
            host._eventText = null;
        }
    }

    [JSImport("writeText", "gpx")] static partial void WriteText(string text);
    [JSImport("readText", "gpx")] private static partial Task<string> ReadText();
    public void SetCursorStyle(CursorStyle style) => Cursor(style switch
    {
        CursorStyle.PointingHand => "pointer", CursorStyle.IBeam => "text",
        CursorStyle.OpenHand => "grab", CursorStyle.ClosedHand => "grabbing",
        CursorStyle.ResizeLeftRight => "ew-resize", CursorStyle.ResizeUpDown => "ns-resize",
        CursorStyle.ResizeColumn => "col-resize", CursorStyle.ResizeRow => "row-resize",
        CursorStyle.ResizeLeft => "w-resize", CursorStyle.ResizeRight => "e-resize",
        CursorStyle.ResizeUp => "n-resize", CursorStyle.ResizeDown => "s-resize",
        CursorStyle.ResizeUpLeftDownRight => "nwse-resize", CursorStyle.ResizeUpRightDownLeft => "nesw-resize",
        CursorStyle.IBeamCursorForVerticalLayout => "vertical-text", CursorStyle.OperationNotAllowed => "not-allowed",
        CursorStyle.Crosshair => "crosshair", CursorStyle.DragLink => "alias",
        CursorStyle.DragCopy => "copy", CursorStyle.ContextualMenu => "context-menu", _ => "default",
    });

    [JSImport("post", "gpx")]
    static partial void Post([JSMarshalAs<JSType.Function>] Action action);
    [JSImport("cursor", "gpx")]
    static partial void Cursor(string css);
}
