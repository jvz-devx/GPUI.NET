// OS file drops, force-touch pressure and pinch (GPUI: FileDropEvent/ExternalPaths, MousePressureEvent, PinchEvent in
// interactive.rs; translation of file drops into drags in window.rs dispatch_event; on_mouse_pressure/on_pinch in elements/div.rs).
namespace Gpx;

/// <summary>An invisible preview for a drag whose visuals are unavailable or drawn by the OS.</summary>
internal sealed class EmptyDragPreview : IRender<EmptyDragPreview>
{
    internal static AnyView Create(App app) => app.New<EmptyDragPreview>(static _ => new EmptyDragPreview()).ToAnyView();

    public IIntoElement Render(Window window, Context<EmptyDragPreview> cx) => Ui.Empty();
}

public sealed partial class Window
{
    DispatchEventResult DispatchFileDrop(FileDropEvent fd, App cx)
    {
        switch (fd.Phase)
        {
            case FileDropPhase.Entered:
                if (ActiveDrag is null)
                {
                    var paths = fd.Paths ?? new ExternalPaths([]);
                    StartDrag(new ActiveDrag(paths, EmptyDragPreview.Create(cx), Point.Zero, null), ownsPreview: true);
                }
                return DispatchPlatformInputCore(new MouseMoveEvent(fd.Position, MouseButton.Left, Modifiers.None), cx);
            case FileDropPhase.Pending:
                return DispatchPlatformInputCore(new MouseMoveEvent(fd.Position, MouseButton.Left, Modifiers.None), cx);
            case FileDropPhase.Submit:
                cx.Activate(true);
                return DispatchPlatformInputCore(new MouseUpEvent(MouseButton.Left, fd.Position, Modifiers.None, 1), cx);
            default:
                if (ActiveDrag?.Value is ExternalPaths) EndActiveDrag();
                return DispatchEventResult.Unhandled;
        }
    }
}

public sealed partial class Interactivity
{
    // Created on first registration, in the rare-members object: most interactive elements never take pressure or pinch input.
    internal List<Action<MousePressureEvent, DispatchPhase, Hitbox, Window, App>> MousePressureListeners => Rare.MousePressureListeners ??= new(1);
    internal List<Action<PinchEvent, DispatchPhase, Hitbox, Window, App>> PinchListeners => Rare.PinchListeners ??= new(1);
}

/// <summary>Force-touch pressure and pinch listeners (GPUI: on_mouse_pressure, capture_mouse_pressure, on_pinch, capture_pinch).</summary>
public static class GestureExtensions
{
    /// <summary>Rejects asynchronous callbacks.</summary>
    [System.ComponentModel.EditorBrowsable(System.ComponentModel.EditorBrowsableState.Never), Obsolete(SynchronousCallback.UseSpawn, error: true)]
    public static T OnMousePressure<T>(this T e, Func<MousePressureEvent, Window, App, ValueTask> l) where T : IInteractiveElement => throw new NotSupportedException(SynchronousCallback.UseSpawn);

    /// <summary>Force-touch pressure changes while the pointer is over the element (bubble). macOS trackpads only.
    /// <code>Ui.Div().Id("link").OnMousePressure((e, w, cx) =&gt; { if (e.Stage == PressureStage.Force) ShowPreview(); })</code></summary>
    public static T OnMousePressure<T>(this T e, Action<MousePressureEvent, Window, App> l) where T : IInteractiveElement
    { e.Interactivity.MousePressureListeners.Add((ev, p, h, w, cx) => { if (p == DispatchPhase.Bubble && h.IsHovered(w)) l(ev, w, cx); }); return e; }
    /// <summary>Rejects asynchronous callbacks.</summary>
    [System.ComponentModel.EditorBrowsable(System.ComponentModel.EditorBrowsableState.Never), Obsolete(SynchronousCallback.UseSpawn, error: true)]
    public static T CaptureMousePressure<T>(this T e, Func<MousePressureEvent, Window, App, ValueTask> l) where T : IInteractiveElement
        => throw new NotSupportedException(SynchronousCallback.UseSpawn);

    /// <summary>Force-touch pressure over the element in the capture phase (before descendants).</summary>
    public static T CaptureMousePressure<T>(this T e, Action<MousePressureEvent, Window, App> l) where T : IInteractiveElement
    { e.Interactivity.MousePressureListeners.Add((ev, p, h, w, cx) => { if (p == DispatchPhase.Capture && h.IsHovered(w)) l(ev, w, cx); }); return e; }
    /// <summary>Rejects asynchronous callbacks.</summary>
    [System.ComponentModel.EditorBrowsable(System.ComponentModel.EditorBrowsableState.Never), Obsolete(SynchronousCallback.UseSpawn, error: true)]
    public static T OnPinch<T>(this T e, Func<PinchEvent, Window, App, ValueTask> l) where T : IInteractiveElement => throw new NotSupportedException(SynchronousCallback.UseSpawn);

    /// <summary>Trackpad pinch over the element (bubble). Delta &gt; 0 zooms in.
    /// <code>Ui.Div().Id("canvas").OnPinch((e, w, cx) =&gt; zoom *= 1 + e.Delta)</code></summary>
    public static T OnPinch<T>(this T e, Action<PinchEvent, Window, App> l) where T : IInteractiveElement
    { e.Interactivity.PinchListeners.Add((ev, p, h, w, cx) => { if (p == DispatchPhase.Bubble && h.IsHovered(w)) l(ev, w, cx); }); return e; }
    /// <summary>Rejects asynchronous callbacks.</summary>
    [System.ComponentModel.EditorBrowsable(System.ComponentModel.EditorBrowsableState.Never), Obsolete(SynchronousCallback.UseSpawn, error: true)]
    public static T CapturePinch<T>(this T e, Func<PinchEvent, Window, App, ValueTask> l) where T : IInteractiveElement
        => throw new NotSupportedException(SynchronousCallback.UseSpawn);

    /// <summary>Every pinch in the window, capture phase (as upstream: no hover check), e.g. to stop a page zoom.</summary>
    public static T CapturePinch<T>(this T e, Action<PinchEvent, Window, App> l) where T : IInteractiveElement
    { e.Interactivity.PinchListeners.Add((ev, p, h, w, cx) => { if (p == DispatchPhase.Capture) l(ev, w, cx); }); return e; }
}
