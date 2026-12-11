// Pointer and focus semantics for app-drawn surfaces. A surface producer renders in
// device pixels, so pointer events are delivered in surface-local device px (origin = the element's top-left, scaled by the
// window's scale factor). Not an upstream GPUI API (gpui's surface element is macOS video only and takes no input).
namespace Gpx;

/// <summary>What happened in a <see cref="SurfacePointerEvent"/>.</summary>
public enum SurfacePointerKind
{
    /// <summary>The pointer entered the surface.</summary>
    Enter,
    /// <summary>The pointer left the surface (also sent when a press ends outside).</summary>
    Leave,
    /// <summary>A button was pressed over the surface.</summary>
    Down,
    /// <summary>A button was released (delivered even outside the surface when the press started inside).</summary>
    Up,
    /// <summary>The pointer moved over the surface, or anywhere while a press that started inside is held (drag).</summary>
    Move,
    /// <summary>A scroll wheel / trackpad scroll over the surface.</summary>
    Scroll,
}

/// <summary>
/// A pointer event for a surface element, in surface-local <b>device</b> pixels (what the producer renders in).
/// <see cref="Inside"/> is false for moves/ups outside the surface during a drag that started inside.
/// </summary>
/// <param name="Kind">What happened.</param>
/// <param name="Position">Surface-local position in device px: (window point - element origin) * scale factor.</param>
/// <param name="WindowPosition">The same point in window logical px.</param>
/// <param name="ScaleFactor">Device px per logical px.</param>
/// <param name="SurfaceSize">The element's size in device px (the size the producer renders at).</param>
/// <param name="Button">Pressed/released button (Down/Up), or the held button during a drag Move.</param>
/// <param name="ClickCount">Click count for Down/Up.</param>
/// <param name="Modifiers">Held modifier keys.</param>
/// <param name="ScrollDelta">Scroll delta: device px when <paramref name="PreciseScroll"/>, else lines.</param>
/// <param name="PreciseScroll">True for pixel (trackpad) deltas.</param>
/// <param name="Inside">Whether the point is inside the surface's visible (clipped) bounds.</param>
public sealed record SurfacePointerEvent(SurfacePointerKind Kind, Point Position, Point WindowPosition, float ScaleFactor, Size SurfaceSize,
    MouseButton? Button, int ClickCount, Modifiers Modifiers, Point ScrollDelta, bool PreciseScroll, bool Inside);

/// <summary>Surface input on any interactive element (usually <c>Ui.Surface(source)</c>).</summary>
public static class SurfaceInputExtensions
{
    /// <summary>Rejects asynchronous callbacks.</summary>
    [System.ComponentModel.EditorBrowsable(System.ComponentModel.EditorBrowsableState.Never), Obsolete(SynchronousCallback.UseSpawn, error: true)]
    public static T OnSurfacePointer<T>(this T e, Func<SurfacePointerEvent, Window, App, ValueTask> listener) where T : IInteractiveElement
        => throw new NotSupportedException(SynchronousCallback.UseSpawn);

    /// <summary>
    /// Receives pointer events in surface-local device px. Needs <c>.Id("...")</c> (the press/hover state is kept between
    /// frames). Presses that start inside keep delivering Move/Up until release, even outside. Make the surface focusable with
    /// <c>.TrackFocus(handle)</c> (a press focuses it) and read keys with <c>.OnKeyDown(...)</c> or actions:
    /// <code>
    /// Ui.Surface(chart).Id("chart").Size(Length.Full).TrackFocus(focus)
    ///     .OnSurfacePointer((e, w, cx) =&gt; { if (e.Kind == SurfacePointerKind.Down) producer.Pick(e.Position); })
    /// </code>
    /// </summary>
    public static T OnSurfacePointer<T>(this T e, Action<SurfacePointerEvent, Window, App> listener) where T : IInteractiveElement
    {
        e.Interactivity.SurfacePointerListeners.Add(listener);
        return e;
    }
}

public sealed partial class Interactivity
{
    internal List<Action<SurfacePointerEvent, Window, App>> SurfacePointerListeners => Rare.SurfacePointerListeners ??= new(1);

    void PaintSurfacePointerListeners(Hitbox? hitbox, InteractiveElementState? state, Window window)
    {
        if (_rare?.SurfacePointerListeners is not { Count: > 0 } listeners || hitbox is null || state is null) return;
        PaintSurfacePointerListeners(listeners.ToArray(), hitbox, state, window);
    }

    // Separate from the check above so the closures over hitbox and state are made only for elements with surface listeners.
    static void PaintSurfacePointerListeners(Action<SurfacePointerEvent, Window, App>[] listeners, Hitbox hitbox, InteractiveElementState state, Window window)
    {
        void Emit(SurfacePointerKind kind, Point p, Window w, App cx, MouseButton? button = null, int clicks = 0, Modifiers mods = default,
                  Point delta = default, bool precise = false)
        {
            var b = hitbox.Bounds;
            float s = w.ScaleFactor;
            bool inside = hitbox.Bounds.Intersect(hitbox.ContentMask).Contains(p);
            var ev = new SurfacePointerEvent(kind, new Point((p.X - b.Origin.X) * s, (p.Y - b.Origin.Y) * s), p, s,
                new Size(b.Size.Width * s, b.Size.Height * s), button, clicks, mods, precise ? new Point(delta.X * s, delta.Y * s) : delta, precise, inside);
            foreach (var l in listeners) l(ev, w, cx);
        }
        window.OnMouseEvent<MouseMoveEvent>((e, phase, w, cx) =>
        {
            if (phase != DispatchPhase.Bubble) return;
            bool hovered = hitbox.IsHovered(w);
            // While a press that started inside is held, Enter/Leave wait for the release (the surface owns the drag).
            if (hovered != state.SurfaceHovered && !state.SurfacePressed)
            {
                state.SurfaceHovered = hovered;
                Emit(hovered ? SurfacePointerKind.Enter : SurfacePointerKind.Leave, e.Position, w, cx, mods: e.Modifiers);
            }
            if (hovered || state.SurfacePressed) Emit(SurfacePointerKind.Move, e.Position, w, cx, e.PressedButton, 0, e.Modifiers);
        });
        window.OnMouseEvent<MouseDownEvent>((e, phase, w, cx) =>
        {
            if (phase != DispatchPhase.Bubble || !hitbox.IsHovered(w)) return;
            state.SurfacePressed = true;
            state.SurfaceHovered = true;
            Emit(SurfacePointerKind.Down, e.Position, w, cx, e.Button, e.ClickCount, e.Modifiers);
        });
        window.OnMouseEvent<MouseUpEvent>((e, phase, w, cx) =>
        {
            if (phase != DispatchPhase.Bubble || !(state.SurfacePressed || hitbox.IsHovered(w))) return;
            bool wasPressed = state.SurfacePressed;
            state.SurfacePressed = false;
            Emit(SurfacePointerKind.Up, e.Position, w, cx, e.Button, e.ClickCount, e.Modifiers);
            if (wasPressed && !hitbox.IsHovered(w) && state.SurfaceHovered)
            {
                state.SurfaceHovered = false;
                Emit(SurfacePointerKind.Leave, e.Position, w, cx, mods: e.Modifiers);
            }
        });
        window.OnMouseEvent<ScrollWheelEvent>((e, phase, w, cx) =>
        {
            if (phase != DispatchPhase.Bubble || !hitbox.IsHovered(w)) return;
            Emit(SurfacePointerKind.Scroll, e.Position, w, cx, mods: e.Modifiers, delta: e.Delta.Delta, precise: e.Delta.Precise);
        });
    }
}
