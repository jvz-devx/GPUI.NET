// Fluent interactivity methods (GPUI: InteractiveElement / StatefulInteractiveElement in div.rs).
// Generic self type so chains keep the concrete element type: div().Id("x").OnClick(..).Hover(s => s.Bg(..)).
namespace Gpx;

/// <summary>Fluent interactivity builders for any element with <see cref="IInteractiveElement"/> (Div, Surface, UniformList...): state styles, focus, keys, mouse, scroll, drag and drop.</summary>
public static class InteractiveElementExtensions
{
    /// <summary>Gives the element an id (needed for click, active, drag, Focusable and overflow scroll state).</summary>
    /// <typeparam name="T">The element type, kept so the call chains.</typeparam>
    /// <param name="e">The element.</param>
    /// <param name="id">The id, unique among the element's siblings; state kept between frames (pressed, scroll, focus, tooltip) is keyed by the path of ids from the root.</param>
    /// <returns><paramref name="e"/>, for chaining.</returns>
    public static T Id<T>(this T e, ElementId id) where T : IInteractiveElement { e.Interactivity.ElementId = id; return e; }
    /// <summary>Names a hover/active group; descendants use GroupHover/GroupActive with the same name.</summary>
    /// <typeparam name="T">The element type, kept so the call chains.</typeparam>
    /// <param name="e">The element.</param>
    /// <param name="name">The group name.</param>
    /// <returns><paramref name="e"/>, for chaining.</returns>
    public static T Group<T>(this T e, string name) where T : IInteractiveElement { e.Interactivity.Group = name; return e; }

    // ---- style refinements
    // A refinement already set may be shared by other elements (Gpx.Kit shares its state styles per theme), so a second call edits a copy.
    static StyleRefinement Apply(StyleRefinement? existing, Func<StyleRefinement, StyleRefinement> f)
    {
        if (existing is null) return f(new StyleRefinement());
        var copy = existing.Clone();
        Styling.StyleProvenance.CopyRecords(existing, copy);
        return f(copy);
    }
    /// <summary>Style while the pointer is over the element (not while a drag is active or in keyboard modality).</summary>
    /// <typeparam name="T">The element type, kept so the call chains.</typeparam>
    /// <param name="e">The element.</param>
    /// <param name="f">Refines the style; it receives the refinement set by an earlier call (a copy), or an empty one.</param>
    /// <returns><paramref name="e"/>, for chaining.</returns>
    public static T Hover<T>(this T e, Func<StyleRefinement, StyleRefinement> f) where T : IInteractiveElement { var i = e.Interactivity; i.HoverStyle = Apply(i.HoverStyle, f); return e; }
    /// <summary>Style while the element is pressed (mouse down on it, until release). Needs .Id(...).</summary>
    /// <typeparam name="T">The element type, kept so the call chains.</typeparam>
    /// <param name="e">The element.</param>
    /// <param name="f">Refines the style; it receives the refinement set by an earlier call (a copy), or an empty one.</param>
    /// <returns><paramref name="e"/>, for chaining.</returns>
    /// <remarks>Without an <see cref="Id{T}(T, ElementId)"/> the frame that lays the element out throws <see cref="InvalidOperationException"/> naming the fix.</remarks>
    public static T Active<T>(this T e, Func<StyleRefinement, StyleRefinement> f) where T : IInteractiveElement { var i = e.Interactivity; i.ActiveStyle = Apply(i.ActiveStyle, f); return e; }
    /// <summary>Style while the element's focus handle is focused (needs .TrackFocus or .TabIndex).</summary>
    /// <typeparam name="T">The element type, kept so the call chains.</typeparam>
    /// <param name="e">The element.</param>
    /// <param name="f">Refines the style; it receives the refinement set by an earlier call (a copy), or an empty one.</param>
    /// <returns><paramref name="e"/>, for chaining.</returns>
    public static T Focus<T>(this T e, Func<StyleRefinement, StyleRefinement> f) where T : IInteractiveElement { var i = e.Interactivity; i.FocusStyle = Apply(i.FocusStyle, f); return e; }
    /// <summary>Style while this element or a descendant has focus.</summary>
    /// <typeparam name="T">The element type, kept so the call chains.</typeparam>
    /// <param name="e">The element.</param>
    /// <param name="f">Refines the style; it receives the refinement set by an earlier call (a copy), or an empty one.</param>
    /// <returns><paramref name="e"/>, for chaining.</returns>
    public static T InFocus<T>(this T e, Func<StyleRefinement, StyleRefinement> f) where T : IInteractiveElement { var i = e.Interactivity; i.InFocusStyle = Apply(i.InFocusStyle, f); return e; }
    /// <summary>Style while focused and the last input was the keyboard (GPUI: focus_visible).</summary>
    /// <typeparam name="T">The element type, kept so the call chains.</typeparam>
    /// <param name="e">The element.</param>
    /// <param name="f">Refines the style; it receives the refinement set by an earlier call (a copy), or an empty one.</param>
    /// <returns><paramref name="e"/>, for chaining.</returns>
    public static T FocusVisible<T>(this T e, Func<StyleRefinement, StyleRefinement> f) where T : IInteractiveElement { var i = e.Interactivity; i.FocusVisibleStyle = Apply(i.FocusVisibleStyle, f); return e; }
    /// <summary>Uses <paramref name="style"/> as the hover refinement. The element keeps this instance (no copy, no allocation), so one
    /// refinement can be shared by many elements; don't change it after handing it over.</summary>
    /// <typeparam name="T">The element type, kept so the call chains.</typeparam>
    /// <param name="e">The element.</param>
    /// <param name="style">The refinement, kept by reference.</param>
    /// <returns><paramref name="e"/>, for chaining.</returns>
    public static T Hover<T>(this T e, StyleRefinement style) where T : IInteractiveElement { e.Interactivity.HoverStyle = style; return e; }
    /// <summary>Uses <paramref name="style"/> as the pressed refinement, kept by reference like <see cref="Hover{T}(T, StyleRefinement)"/>. Needs .Id(...).</summary>
    /// <typeparam name="T">The element type, kept so the call chains.</typeparam>
    /// <param name="e">The element.</param>
    /// <param name="style">The refinement, kept by reference.</param>
    /// <returns><paramref name="e"/>, for chaining.</returns>
    /// <remarks>Without an <see cref="Id{T}(T, ElementId)"/> the frame that lays the element out throws <see cref="InvalidOperationException"/> naming the fix.</remarks>
    public static T Active<T>(this T e, StyleRefinement style) where T : IInteractiveElement { e.Interactivity.ActiveStyle = style; return e; }
    /// <summary>Uses <paramref name="style"/> as the focused refinement, kept by reference like <see cref="Hover{T}(T, StyleRefinement)"/>.</summary>
    /// <typeparam name="T">The element type, kept so the call chains.</typeparam>
    /// <param name="e">The element.</param>
    /// <param name="style">The refinement, kept by reference.</param>
    /// <returns><paramref name="e"/>, for chaining.</returns>
    public static T Focus<T>(this T e, StyleRefinement style) where T : IInteractiveElement { e.Interactivity.FocusStyle = style; return e; }
    /// <summary>Uses <paramref name="style"/> as the focus-within refinement, kept by reference like <see cref="Hover{T}(T, StyleRefinement)"/>.</summary>
    /// <typeparam name="T">The element type, kept so the call chains.</typeparam>
    /// <param name="e">The element.</param>
    /// <param name="style">The refinement, kept by reference.</param>
    /// <returns><paramref name="e"/>, for chaining.</returns>
    public static T InFocus<T>(this T e, StyleRefinement style) where T : IInteractiveElement { e.Interactivity.InFocusStyle = style; return e; }
    /// <summary>Uses <paramref name="style"/> as the keyboard-focus refinement, kept by reference like <see cref="Hover{T}(T, StyleRefinement)"/>.</summary>
    /// <typeparam name="T">The element type, kept so the call chains.</typeparam>
    /// <param name="e">The element.</param>
    /// <param name="style">The refinement, kept by reference.</param>
    /// <returns><paramref name="e"/>, for chaining.</returns>
    public static T FocusVisible<T>(this T e, StyleRefinement style) where T : IInteractiveElement { e.Interactivity.FocusVisibleStyle = style; return e; }
    /// <summary>Style while the pointer is over the nearest ancestor named group (see .Group(name)).</summary>
    /// <typeparam name="T">The element type, kept so the call chains.</typeparam>
    /// <param name="e">The element.</param>
    /// <param name="group">The group name, as given to <see cref="Group{T}(T, string)"/> on an ancestor.</param>
    /// <param name="f">Builds the refinement from an empty one. A second call replaces the first.</param>
    /// <returns><paramref name="e"/>, for chaining.</returns>
    public static T GroupHover<T>(this T e, string group, Func<StyleRefinement, StyleRefinement> f) where T : IInteractiveElement { e.Interactivity.GroupHoverStyle = (group, f(new StyleRefinement())); return e; }
    /// <summary>Style while the named group ancestor is pressed.</summary>
    /// <typeparam name="T">The element type, kept so the call chains.</typeparam>
    /// <param name="e">The element.</param>
    /// <param name="group">The group name, as given to <see cref="Group{T}(T, string)"/> on an ancestor.</param>
    /// <param name="f">Builds the refinement from an empty one. A second call replaces the first.</param>
    /// <returns><paramref name="e"/>, for chaining.</returns>
    public static T GroupActive<T>(this T e, string group, Func<StyleRefinement, StyleRefinement> f) where T : IInteractiveElement { e.Interactivity.GroupActiveStyle = (group, f(new StyleRefinement())); return e; }

    // ---- hitbox behavior
    /// <summary>Blocks mouse interaction (hover, clicks, scroll) with everything painted behind this element.</summary>
    /// <typeparam name="T">The element type, kept so the call chains.</typeparam>
    /// <param name="e">The element.</param>
    /// <returns><paramref name="e"/>, for chaining.</returns>
    public static T Occlude<T>(this T e) where T : IInteractiveElement { e.Interactivity.HitboxBehavior = HitboxBehavior.BlockMouse; return e; }
    /// <summary>Blocks hover/clicks behind this element but lets scroll events through.</summary>
    /// <typeparam name="T">The element type, kept so the call chains.</typeparam>
    /// <param name="e">The element.</param>
    /// <returns><paramref name="e"/>, for chaining.</returns>
    public static T BlockMouseExceptScroll<T>(this T e) where T : IInteractiveElement { e.Interactivity.HitboxBehavior = HitboxBehavior.BlockMouseExceptScroll; return e; }

    // ---- focus / keyboard
    /// <summary>Attaches a focus handle: the element becomes focusable, joins tab order when the handle is a tab stop, and receives key events while focused. A press focuses it.
    /// Key bindings for this element's <c>KeyContext</c> fire only while the handle (or a descendant) is focused, so call this on any element that has a KeyContext and should react to keys.
    /// <code>Ui.Div().Id("editor").KeyContext("Editor").TrackFocus(_focus).OnAction&lt;Save&gt;((a, w, cx) =&gt; Save())</code></summary>
    /// <typeparam name="T">The element type, kept so the call chains.</typeparam>
    /// <param name="e">The element.</param>
    /// <param name="handle">The focus handle, usually created once with <c>cx.FocusHandle()</c> and kept in the view.</param>
    /// <returns><paramref name="e"/>, for chaining.</returns>
    public static T TrackFocus<T>(this T e, FocusHandle handle) where T : IInteractiveElement { e.Interactivity.TrackedFocusHandle = handle; return e; }
    /// <summary>Makes the element focusable with a handle kept in its element state (needs an id).</summary>
    /// <typeparam name="T">The element type, kept so the call chains.</typeparam>
    /// <param name="e">The element.</param>
    /// <returns><paramref name="e"/>, for chaining.</returns>
    /// <remarks>Without an <see cref="Id{T}(T, ElementId)"/> the frame that lays the element out throws <see cref="InvalidOperationException"/> naming the fix.</remarks>
    public static T Focusable<T>(this T e) where T : IInteractiveElement { e.Interactivity.Focusable = true; return e; }
    /// <summary>Makes the element a tab stop at this tab index (lower first, then document order). Needs .Id(...) unless .TrackFocus is used.</summary>
    /// <typeparam name="T">The element type, kept so the call chains.</typeparam>
    /// <param name="e">The element.</param>
    /// <param name="index">The tab index; lower comes first, equal indexes follow document order.</param>
    /// <returns><paramref name="e"/>, for chaining.</returns>
    /// <remarks>Also makes the element focusable and, unless <see cref="TabStop{T}(T, bool)"/> said otherwise, a tab stop. Without an
    /// id or <see cref="TrackFocus{T}(T, FocusHandle)"/> the frame that lays the element out throws <see cref="InvalidOperationException"/>.</remarks>
    public static T TabIndex<T>(this T e, int index) where T : IInteractiveElement { var i = e.Interactivity; i.Focusable = true; i.TabIndex = index; i.TabStop ??= true; return e; }
    /// <summary>Includes or excludes the element from Tab traversal.</summary>
    /// <typeparam name="T">The element type, kept so the call chains.</typeparam>
    /// <param name="e">The element.</param>
    /// <param name="tabStop">True to include the element in Tab traversal, false to skip it.</param>
    /// <returns><paramref name="e"/>, for chaining.</returns>
    public static T TabStop<T>(this T e, bool tabStop) where T : IInteractiveElement { e.Interactivity.TabStop = tabStop; return e; }
    /// <summary>Descendant tab stops are ordered as one group at this element's TabIndex.</summary>
    /// <typeparam name="T">The element type, kept so the call chains.</typeparam>
    /// <param name="e">The element.</param>
    /// <returns><paramref name="e"/>, for chaining.</returns>
    public static T TabGroup<T>(this T e) where T : IInteractiveElement { e.Interactivity.TabGroup = true; return e; }
    /// <summary>Adds a key context ("Editor", "mode=full") used by key binding predicates while focus is at or below this element.</summary>
    /// <typeparam name="T">The element type, kept so the call chains.</typeparam>
    /// <param name="e">The element.</param>
    /// <param name="context">The context; replaces one set earlier on this element.</param>
    /// <returns><paramref name="e"/>, for chaining.</returns>
    public static T KeyContext<T>(this T e, KeyContext context) where T : IInteractiveElement { e.Interactivity.KeyContext = context; return e; }
    /// <summary>Adds a key context parsed from text ("Editor mode=full"). Throws FormatException with the position on invalid input.</summary>
    /// <typeparam name="T">The element type, kept so the call chains.</typeparam>
    /// <param name="e">The element.</param>
    /// <param name="context">Space-separated identifiers and <c>key=value</c> pairs; replaces a context set earlier on this element.</param>
    /// <returns><paramref name="e"/>, for chaining.</returns>
    /// <exception cref="FormatException"><paramref name="context"/> is not a valid key context; the message gives the position.</exception>
    public static T KeyContext<T>(this T e, string context) where T : IInteractiveElement { e.Interactivity.KeyContext = Gpx.KeyContext.Parse(context); return e; }

    /// <summary>Key down while focus is at or below this element (bubble phase: deepest element first).</summary>
    /// <typeparam name="T">The element type, kept so the call chains.</typeparam>
    /// <param name="e">The element.</param>
    /// <param name="l">Called on the UI thread with the event, the window and the app. Each call adds a listener.</param>
    /// <returns><paramref name="e"/>, for chaining.</returns>
    public static T OnKeyDown<T>(this T e, Action<KeyDownEvent, Window, App> l) where T : IInteractiveElement
    { e.Interactivity.KeyDownListeners.Add((ev, p, w, cx) => { if (p == DispatchPhase.Bubble) l(ev, w, cx); }); return e; }
    /// <summary>Key down in the capture phase (root first, before descendants).</summary>
    /// <typeparam name="T">The element type, kept so the call chains.</typeparam>
    /// <param name="e">The element.</param>
    /// <param name="l">Called on the UI thread with the event, the window and the app. Each call adds a listener.</param>
    /// <returns><paramref name="e"/>, for chaining.</returns>
    public static T CaptureKeyDown<T>(this T e, Action<KeyDownEvent, Window, App> l) where T : IInteractiveElement
    { e.Interactivity.KeyDownListeners.Add((ev, p, w, cx) => { if (p == DispatchPhase.Capture) l(ev, w, cx); }); return e; }
    /// <summary>Key up while focus is at or below this element (bubble phase).</summary>
    /// <typeparam name="T">The element type, kept so the call chains.</typeparam>
    /// <param name="e">The element.</param>
    /// <param name="l">Called on the UI thread with the event, the window and the app. Each call adds a listener.</param>
    /// <returns><paramref name="e"/>, for chaining.</returns>
    public static T OnKeyUp<T>(this T e, Action<KeyUpEvent, Window, App> l) where T : IInteractiveElement
    { e.Interactivity.KeyUpListeners.Add((ev, p, w, cx) => { if (p == DispatchPhase.Bubble) l(ev, w, cx); }); return e; }
    /// <summary>Key up in the capture phase.</summary>
    /// <typeparam name="T">The element type, kept so the call chains.</typeparam>
    /// <param name="e">The element.</param>
    /// <param name="l">Called on the UI thread with the event, the window and the app. Each call adds a listener.</param>
    /// <returns><paramref name="e"/>, for chaining.</returns>
    public static T CaptureKeyUp<T>(this T e, Action<KeyUpEvent, Window, App> l) where T : IInteractiveElement
    { e.Interactivity.KeyUpListeners.Add((ev, p, w, cx) => { if (p == DispatchPhase.Capture) l(ev, w, cx); }); return e; }
    /// <summary>Modifier keys changed while focus is at or below this element.</summary>
    /// <typeparam name="T">The element type, kept so the call chains.</typeparam>
    /// <param name="e">The element.</param>
    /// <param name="l">Called on the UI thread with the event, the window and the app. Each call adds a listener.</param>
    /// <returns><paramref name="e"/>, for chaining.</returns>
    public static T OnModifiersChanged<T>(this T e, Action<ModifiersChangedEvent, Window, App> l) where T : IInteractiveElement
    { e.Interactivity.ModifiersChangedListeners.Add(l); return e; }

    /// <summary>Type-erased action listener (GPUI: on_boxed_action).</summary>
    /// <typeparam name="T">The element type, kept so the call chains.</typeparam>
    /// <param name="e">The element.</param>
    /// <param name="action">An instance of the action type to handle; only its runtime type is used.</param>
    /// <param name="l">Called on the UI thread, in the bubble phase, with the dispatched action, the window and the app.</param>
    /// <returns><paramref name="e"/>, for chaining.</returns>
    public static T OnBoxedAction<T>(this T e, IAction action, Action<IAction, Window, App> l) where T : IInteractiveElement
    { e.Interactivity.ActionListeners.Add((action.GetType(), (a, p, w, cx) => { if (p == DispatchPhase.Bubble) l(a, w, cx); })); return e; }

    // ---- mouse
    /// <summary>Mouse button pressed over the element (bubble phase).</summary>
    /// <typeparam name="T">The element type, kept so the call chains.</typeparam>
    /// <param name="e">The element.</param>
    /// <param name="button">The button to react to.</param>
    /// <param name="l">Called on the UI thread with the event, the window and the app. Each call adds a listener.</param>
    /// <returns><paramref name="e"/>, for chaining.</returns>
    public static T OnMouseDown<T>(this T e, MouseButton button, Action<MouseDownEvent, Window, App> l) where T : IInteractiveElement
    { e.Interactivity.MouseDownListeners.Add((ev, p, h, w, cx) => { if (p == DispatchPhase.Bubble && ev.Button == button && h.IsHovered(w)) l(ev, w, cx); }); return e; }
    /// <summary>Any mouse button pressed over the element (bubble phase).</summary>
    /// <typeparam name="T">The element type, kept so the call chains.</typeparam>
    /// <param name="e">The element.</param>
    /// <param name="l">Called on the UI thread with the event, the window and the app. Each call adds a listener.</param>
    /// <returns><paramref name="e"/>, for chaining.</returns>
    public static T OnAnyMouseDown<T>(this T e, Action<MouseDownEvent, Window, App> l) where T : IInteractiveElement
    { e.Interactivity.MouseDownListeners.Add((ev, p, h, w, cx) => { if (p == DispatchPhase.Bubble && h.IsHovered(w)) l(ev, w, cx); }); return e; }
    /// <summary>Any mouse button pressed over the element, capture phase (before descendants).</summary>
    /// <typeparam name="T">The element type, kept so the call chains.</typeparam>
    /// <param name="e">The element.</param>
    /// <param name="l">Called on the UI thread with the event, the window and the app. Each call adds a listener.</param>
    /// <returns><paramref name="e"/>, for chaining.</returns>
    public static T CaptureAnyMouseDown<T>(this T e, Action<MouseDownEvent, Window, App> l) where T : IInteractiveElement
    { e.Interactivity.MouseDownListeners.Add((ev, p, h, w, cx) => { if (p == DispatchPhase.Capture && h.IsHovered(w)) l(ev, w, cx); }); return e; }
    /// <summary>Mouse button released over the element (bubble phase).</summary>
    /// <typeparam name="T">The element type, kept so the call chains.</typeparam>
    /// <param name="e">The element.</param>
    /// <param name="button">The button to react to.</param>
    /// <param name="l">Called on the UI thread with the event, the window and the app. Each call adds a listener.</param>
    /// <returns><paramref name="e"/>, for chaining.</returns>
    public static T OnMouseUp<T>(this T e, MouseButton button, Action<MouseUpEvent, Window, App> l) where T : IInteractiveElement
    { e.Interactivity.MouseUpListeners.Add((ev, p, h, w, cx) => { if (p == DispatchPhase.Bubble && ev.Button == button && h.IsHovered(w)) l(ev, w, cx); }); return e; }
    /// <summary>Any mouse button released over the element (bubble phase).</summary>
    /// <typeparam name="T">The element type, kept so the call chains.</typeparam>
    /// <param name="e">The element.</param>
    /// <param name="l">Called on the UI thread with the event, the window and the app. Each call adds a listener.</param>
    /// <returns><paramref name="e"/>, for chaining.</returns>
    public static T OnAnyMouseUp<T>(this T e, Action<MouseUpEvent, Window, App> l) where T : IInteractiveElement
    { e.Interactivity.MouseUpListeners.Add((ev, p, h, w, cx) => { if (p == DispatchPhase.Bubble && h.IsHovered(w)) l(ev, w, cx); }); return e; }
    /// <summary>Any mouse button released over the element, capture phase.</summary>
    /// <typeparam name="T">The element type, kept so the call chains.</typeparam>
    /// <param name="e">The element.</param>
    /// <param name="l">Called on the UI thread with the event, the window and the app. Each call adds a listener.</param>
    /// <returns><paramref name="e"/>, for chaining.</returns>
    public static T CaptureAnyMouseUp<T>(this T e, Action<MouseUpEvent, Window, App> l) where T : IInteractiveElement
    { e.Interactivity.MouseUpListeners.Add((ev, p, h, w, cx) => { if (p == DispatchPhase.Capture && h.IsHovered(w)) l(ev, w, cx); }); return e; }
    /// <summary>Mouse down anywhere outside this element (capture phase). Not called while an in-window prompt is shown, so a click on
    /// the prompt does not close popovers behind it (GPUI: on_mouse_down_out checks has_active_prompt).</summary>
    /// <typeparam name="T">The element type, kept so the call chains.</typeparam>
    /// <param name="e">The element.</param>
    /// <param name="l">Called on the UI thread with the event, the window and the app. Each call adds a listener. "Outside" means outside the element's bounds.</param>
    /// <returns><paramref name="e"/>, for chaining.</returns>
    public static T OnMouseDownOut<T>(this T e, Action<MouseDownEvent, Window, App> l) where T : IInteractiveElement
    { e.Interactivity.MouseDownListeners.Add((ev, p, h, w, cx) => { if (p == DispatchPhase.Capture && !w.HasActivePrompt && !h.Bounds.Contains(ev.Position)) l(ev, w, cx); }); return e; }
    /// <summary>Mouse button released outside the element (for example to close a popover).</summary>
    /// <typeparam name="T">The element type, kept so the call chains.</typeparam>
    /// <param name="e">The element.</param>
    /// <param name="l">Called on the UI thread with the event, the window and the app. Each call adds a listener. "Outside" means outside the element's bounds; it runs in the capture phase.</param>
    /// <returns><paramref name="e"/>, for chaining.</returns>
    public static T OnMouseUpOut<T>(this T e, Action<MouseUpEvent, Window, App> l) where T : IInteractiveElement
    { e.Interactivity.MouseUpListeners.Add((ev, p, h, w, cx) => { if (p == DispatchPhase.Capture && !h.Bounds.Contains(ev.Position)) l(ev, w, cx); }); return e; }
    /// <summary>Mouse moves while this element is hovered. See <see cref="OnAnyMouseMove{T}(T, Action{MouseMoveEvent, Window, App})"/> for window-wide moves.</summary>
    /// <typeparam name="T">The element type, kept so the call chains.</typeparam>
    /// <param name="e">The element.</param>
    /// <param name="l">Called on the UI thread with the event, the window and the app. Each call adds a listener.</param>
    /// <returns><paramref name="e"/>, for chaining.</returns>
    public static T OnMouseMove<T>(this T e, Action<MouseMoveEvent, Window, App> l) where T : IInteractiveElement
    { e.Interactivity.MouseMoveListeners.Add((ev, p, h, w, cx) => { if (p == DispatchPhase.Bubble && h.IsHovered(w)) l(ev, w, cx); }); return e; }
    /// <summary>Mouse moves anywhere in the window (bubble), e.g. to track drags that leave the element.</summary>
    /// <typeparam name="T">The element type, kept so the call chains.</typeparam>
    /// <param name="e">The element.</param>
    /// <param name="l">Called on the UI thread with the event, the window and the app. Each call adds a listener.</param>
    /// <returns><paramref name="e"/>, for chaining.</returns>
    public static T OnAnyMouseMove<T>(this T e, Action<MouseMoveEvent, Window, App> l) where T : IInteractiveElement
    { e.Interactivity.MouseMoveListeners.Add((ev, p, h, w, cx) => { if (p == DispatchPhase.Bubble) l(ev, w, cx); }); return e; }
    /// <summary>The pointer left the window. Called for every painted element with this listener, wherever the pointer was
    /// (the listener does no hit test); read the event's position, or use <see cref="OnHover{T}(T, Action{bool, Window, App})"/>,
    /// to react only when the pointer was over the element.</summary>
    /// <typeparam name="T">The element type, kept so the call chains.</typeparam>
    /// <param name="e">The element.</param>
    /// <param name="l">Called on the UI thread with the event, the window and the app. Each call adds a listener.</param>
    /// <returns><paramref name="e"/>, for chaining.</returns>
    public static T OnMouseExit<T>(this T e, Action<MouseExitEvent, Window, App> l) where T : IInteractiveElement
    { e.Interactivity.MouseExitListeners.Add((ev, p, h, w, cx) => { if (p == DispatchPhase.Bubble) l(ev, w, cx); }); return e; }
    /// <summary>Scroll wheel or trackpad scroll over the element.</summary>
    /// <typeparam name="T">The element type, kept so the call chains.</typeparam>
    /// <param name="e">The element.</param>
    /// <param name="l">Called on the UI thread with the event, the window and the app. Each call adds a listener.</param>
    /// <returns><paramref name="e"/>, for chaining.</returns>
    public static T OnScrollWheel<T>(this T e, Action<ScrollWheelEvent, Window, App> l) where T : IInteractiveElement
    { e.Interactivity.ScrollWheelListeners.Add((ev, p, h, w, cx) => { if (p == DispatchPhase.Bubble && h.ShouldHandleScroll(w)) l(ev, w, cx); }); return e; }

    /// <summary>Called with true/false when the mouse enters/leaves the element (needs an id).</summary>
    /// <typeparam name="T">The element type, kept so the call chains.</typeparam>
    /// <param name="e">The element.</param>
    /// <param name="l">Called on the UI thread with true when the pointer enters and false when it leaves. While a press that started on the element or a drag is in progress the element counts as not hovered. A second call replaces the first.</param>
    /// <returns><paramref name="e"/>, for chaining.</returns>
    /// <remarks>Without an id the listener is never called (no error is raised).</remarks>
    public static T OnHover<T>(this T e, Action<bool, Window, App> l) where T : IInteractiveElement { e.Interactivity.HoverListener = l; return e; }

    // ---- stateful (need .Id)
    /// <summary>Left-button click (down and up on this element), or Enter/Space while it is focused.</summary>
    /// <typeparam name="T">The element type, kept so the call chains.</typeparam>
    /// <param name="e">The element.</param>
    /// <param name="l">Called on the UI thread with the event, the window and the app. Each call adds a listener.</param>
    /// <returns><paramref name="e"/>, for chaining.</returns>
    /// <remarks>Without an <see cref="Id{T}(T, ElementId)"/> the frame that lays the element out throws <see cref="InvalidOperationException"/> naming the fix.</remarks>
    /// <example>
    /// Inside a view's Render: the element needs an id to receive clicks.
    /// <code>
    /// .Child(Ui.Div().Id("increment").Role(AccessibilityRole.Button).AriaLabel("Increment").Child("+")
    ///     .OnClick(cx.Listener&lt;ClickEvent&gt;((self, e, window, cx) =&gt;
    ///     {
    ///         self.Count++;
    ///         cx.Notify();
    ///     })));
    /// </code>
    /// </example>
    public static T OnClick<T>(this T e, Action<ClickEvent, Window, App> l) where T : IInteractiveElement { e.Interactivity.ClickListeners.Add(l); return e; }
    /// <summary>Right/middle-button click.</summary>
    /// <typeparam name="T">The element type, kept so the call chains.</typeparam>
    /// <param name="e">The element.</param>
    /// <param name="l">Called on the UI thread with the event, the window and the app. Each call adds a listener.</param>
    /// <returns><paramref name="e"/>, for chaining.</returns>
    /// <remarks>Without an <see cref="Id{T}(T, ElementId)"/> the frame that lays the element out throws <see cref="InvalidOperationException"/> naming the fix.</remarks>
    public static T OnAuxClick<T>(this T e, Action<ClickEvent, Window, App> l) where T : IInteractiveElement { e.Interactivity.AuxClickListeners.Add(l); return e; }

    // ---- scroll
    /// <summary>Uses your ScrollHandle for this scroll container (read or set its offset, ScrollToItem...).</summary>
    /// <typeparam name="T">The element type, kept so the call chains.</typeparam>
    /// <param name="e">The element.</param>
    /// <param name="handle">The handle that holds this container's scroll offset; keep it across frames.</param>
    /// <returns><paramref name="e"/>, for chaining.</returns>
    public static T TrackScroll<T>(this T e, ScrollHandle handle) where T : IInteractiveElement { e.Interactivity.TrackedScrollHandle = handle; return e; }
    /// <summary>Scrolls this container only along the axis of the input (GPUI: restrict_scroll_to_axis): a vertical wheel no longer scrolls
    /// a horizontal-only container (the outer container gets it instead), and a trackpad gesture keeps the axis it started on unless it
    /// clearly turns. Use it for horizontally scrolling rows inside a vertical list.</summary>
    /// <typeparam name="T">The element type, kept so the call chains.</typeparam>
    /// <param name="e">The element.</param>
    /// <returns><paramref name="e"/>, for chaining.</returns>
    public static T RestrictScrollToAxis<T>(this T e) where T : IInteractiveElement { e.Interactivity.BaseStyle.RestrictScrollToAxis = true; return e; }

    // ---- drag & drop
    /// <summary>Shows build's view near the mouse after it rests on this element for <see cref="Window.TooltipDelay"/>
    /// (GPUI: .tooltip()). The element needs an .Id(..).</summary>
    /// <remarks>An entity created and returned by <paramref name="build"/> is released when the tooltip hides or the window closes.
    /// To reuse a tooltip entity across hovers, create and retain it outside the builder.</remarks>
    /// <typeparam name="T">The element type, kept so the call chains.</typeparam>
    /// <param name="e">The element.</param>
    /// <param name="build">Called on the UI thread each time the tooltip shows; returns its view. A second call replaces the tooltip.</param>
    /// <returns><paramref name="e"/>, for chaining.</returns>
    public static T Tooltip<T>(this T e, Func<Window, App, AnyView> build) where T : IInteractiveElement { e.Interactivity.TooltipBuilder = build; return e; }
    /// <summary>Like <see cref="Tooltip{T}(T, Func{Window, App, AnyView})"/>, but the tooltip itself can be hovered and clicked: it stays
    /// while the mouse is over the element or the tooltip, a press inside it does not hide it, and it hides
    /// <see cref="Window.HoverableTooltipHideDelay"/> after the mouse left both (GPUI: hoverable_tooltip). The element needs an .Id(..).</summary>
    /// <remarks>An entity created and returned by <paramref name="build"/> is released when the tooltip hides or the window closes.
    /// To reuse a tooltip entity across hovers, create and retain it outside the builder.</remarks>
    /// <typeparam name="T">The element type, kept so the call chains.</typeparam>
    /// <param name="e">The element.</param>
    /// <param name="build">Called on the UI thread each time the tooltip shows; returns its view. Replaces a tooltip set earlier.</param>
    /// <returns><paramref name="e"/>, for chaining.</returns>
    public static T HoverableTooltip<T>(this T e, Func<Window, App, AnyView> build) where T : IInteractiveElement
    { e.Interactivity.TooltipBuilder = build; e.Interactivity.TooltipHoverable = true; return e; }
    /// <summary>How long the mouse must rest on this element before its tooltip shows (GPUI: tooltip_show_delay). Default
    /// <see cref="Window.TooltipDelay"/>.</summary>
    /// <typeparam name="T">The element type, kept so the call chains.</typeparam>
    /// <param name="e">The element.</param>
    /// <param name="delay">The time the pointer must rest on the element (default 500 ms).</param>
    /// <returns><paramref name="e"/>, for chaining.</returns>
    public static T TooltipShowDelay<T>(this T e, TimeSpan delay) where T : IInteractiveElement { e.Interactivity.TooltipShowDelay = delay; return e; }
    /// <summary>A plain text tooltip (small rounded box). The element needs an .Id(..).</summary>
    /// <typeparam name="T">The element type, kept so the call chains.</typeparam>
    /// <param name="e">The element.</param>
    /// <param name="text">The tooltip text. Each showing creates a <see cref="TextTooltip"/> entity, released when it hides. Replaces a tooltip set earlier.</param>
    /// <returns><paramref name="e"/>, for chaining.</returns>
    /// <remarks>Without an <see cref="Id{T}(T, ElementId)"/> the frame that lays the element out throws <see cref="InvalidOperationException"/> naming the fix.</remarks>
    public static T Tooltip<T>(this T e, string text) where T : IInteractiveElement
    { e.Interactivity.TooltipBuilder = (w, cx) => cx.New<TextTooltip>(_ => new TextTooltip(text)).ToAnyView(); return e; }
    /// <summary>Rejects asynchronous callbacks.</summary>
    [System.ComponentModel.EditorBrowsable(System.ComponentModel.EditorBrowsableState.Never), Obsolete(SynchronousCallback.UseSpawn, error: true)]
    public static T OnKeyDown<T>(this T e, Func<KeyDownEvent, Window, App, ValueTask> l) where T : IInteractiveElement => throw new NotSupportedException(SynchronousCallback.UseSpawn);
    /// <summary>Rejects asynchronous callbacks.</summary>
    [System.ComponentModel.EditorBrowsable(System.ComponentModel.EditorBrowsableState.Never), Obsolete(SynchronousCallback.UseSpawn, error: true)]
    public static T CaptureKeyDown<T>(this T e, Func<KeyDownEvent, Window, App, ValueTask> l) where T : IInteractiveElement => throw new NotSupportedException(SynchronousCallback.UseSpawn);
    /// <summary>Rejects asynchronous callbacks.</summary>
    [System.ComponentModel.EditorBrowsable(System.ComponentModel.EditorBrowsableState.Never), Obsolete(SynchronousCallback.UseSpawn, error: true)]
    public static T OnKeyUp<T>(this T e, Func<KeyUpEvent, Window, App, ValueTask> l) where T : IInteractiveElement => throw new NotSupportedException(SynchronousCallback.UseSpawn);
    /// <summary>Rejects asynchronous callbacks.</summary>
    [System.ComponentModel.EditorBrowsable(System.ComponentModel.EditorBrowsableState.Never), Obsolete(SynchronousCallback.UseSpawn, error: true)]
    public static T CaptureKeyUp<T>(this T e, Func<KeyUpEvent, Window, App, ValueTask> l) where T : IInteractiveElement => throw new NotSupportedException(SynchronousCallback.UseSpawn);
    /// <summary>Rejects asynchronous callbacks.</summary>
    [System.ComponentModel.EditorBrowsable(System.ComponentModel.EditorBrowsableState.Never), Obsolete(SynchronousCallback.UseSpawn, error: true)]
    public static T OnModifiersChanged<T>(this T e, Func<ModifiersChangedEvent, Window, App, ValueTask> l) where T : IInteractiveElement => throw new NotSupportedException(SynchronousCallback.UseSpawn);
    /// <summary>Rejects asynchronous callbacks.</summary>
    [System.ComponentModel.EditorBrowsable(System.ComponentModel.EditorBrowsableState.Never), Obsolete(SynchronousCallback.UseSpawn, error: true)]
    public static T OnBoxedAction<T>(this T e, IAction action, Func<IAction, Window, App, ValueTask> l) where T : IInteractiveElement => throw new NotSupportedException(SynchronousCallback.UseSpawn);
    /// <summary>Rejects asynchronous callbacks.</summary>
    [System.ComponentModel.EditorBrowsable(System.ComponentModel.EditorBrowsableState.Never), Obsolete(SynchronousCallback.UseSpawn, error: true)]
    public static T OnMouseDown<T>(this T e, MouseButton button, Func<MouseDownEvent, Window, App, ValueTask> l) where T : IInteractiveElement => throw new NotSupportedException(SynchronousCallback.UseSpawn);
    /// <summary>Rejects asynchronous callbacks.</summary>
    [System.ComponentModel.EditorBrowsable(System.ComponentModel.EditorBrowsableState.Never), Obsolete(SynchronousCallback.UseSpawn, error: true)]
    public static T OnAnyMouseDown<T>(this T e, Func<MouseDownEvent, Window, App, ValueTask> l) where T : IInteractiveElement => throw new NotSupportedException(SynchronousCallback.UseSpawn);
    /// <summary>Rejects asynchronous callbacks.</summary>
    [System.ComponentModel.EditorBrowsable(System.ComponentModel.EditorBrowsableState.Never), Obsolete(SynchronousCallback.UseSpawn, error: true)]
    public static T CaptureAnyMouseDown<T>(this T e, Func<MouseDownEvent, Window, App, ValueTask> l) where T : IInteractiveElement => throw new NotSupportedException(SynchronousCallback.UseSpawn);
    /// <summary>Rejects asynchronous callbacks.</summary>
    [System.ComponentModel.EditorBrowsable(System.ComponentModel.EditorBrowsableState.Never), Obsolete(SynchronousCallback.UseSpawn, error: true)]
    public static T OnMouseUp<T>(this T e, MouseButton button, Func<MouseUpEvent, Window, App, ValueTask> l) where T : IInteractiveElement => throw new NotSupportedException(SynchronousCallback.UseSpawn);
    /// <summary>Rejects asynchronous callbacks.</summary>
    [System.ComponentModel.EditorBrowsable(System.ComponentModel.EditorBrowsableState.Never), Obsolete(SynchronousCallback.UseSpawn, error: true)]
    public static T OnAnyMouseUp<T>(this T e, Func<MouseUpEvent, Window, App, ValueTask> l) where T : IInteractiveElement => throw new NotSupportedException(SynchronousCallback.UseSpawn);
    /// <summary>Rejects asynchronous callbacks.</summary>
    [System.ComponentModel.EditorBrowsable(System.ComponentModel.EditorBrowsableState.Never), Obsolete(SynchronousCallback.UseSpawn, error: true)]
    public static T CaptureAnyMouseUp<T>(this T e, Func<MouseUpEvent, Window, App, ValueTask> l) where T : IInteractiveElement => throw new NotSupportedException(SynchronousCallback.UseSpawn);
    /// <summary>Rejects asynchronous callbacks.</summary>
    [System.ComponentModel.EditorBrowsable(System.ComponentModel.EditorBrowsableState.Never), Obsolete(SynchronousCallback.UseSpawn, error: true)]
    public static T OnMouseDownOut<T>(this T e, Func<MouseDownEvent, Window, App, ValueTask> l) where T : IInteractiveElement => throw new NotSupportedException(SynchronousCallback.UseSpawn);
    /// <summary>Rejects asynchronous callbacks.</summary>
    [System.ComponentModel.EditorBrowsable(System.ComponentModel.EditorBrowsableState.Never), Obsolete(SynchronousCallback.UseSpawn, error: true)]
    public static T OnMouseUpOut<T>(this T e, Func<MouseUpEvent, Window, App, ValueTask> l) where T : IInteractiveElement => throw new NotSupportedException(SynchronousCallback.UseSpawn);
    /// <summary>Rejects asynchronous callbacks.</summary>
    [System.ComponentModel.EditorBrowsable(System.ComponentModel.EditorBrowsableState.Never), Obsolete(SynchronousCallback.UseSpawn, error: true)]
    public static T OnMouseMove<T>(this T e, Func<MouseMoveEvent, Window, App, ValueTask> l) where T : IInteractiveElement => throw new NotSupportedException(SynchronousCallback.UseSpawn);
    /// <summary>Rejects asynchronous callbacks.</summary>
    [System.ComponentModel.EditorBrowsable(System.ComponentModel.EditorBrowsableState.Never), Obsolete(SynchronousCallback.UseSpawn, error: true)]
    public static T OnAnyMouseMove<T>(this T e, Func<MouseMoveEvent, Window, App, ValueTask> l) where T : IInteractiveElement => throw new NotSupportedException(SynchronousCallback.UseSpawn);
    /// <summary>Rejects asynchronous callbacks.</summary>
    [System.ComponentModel.EditorBrowsable(System.ComponentModel.EditorBrowsableState.Never), Obsolete(SynchronousCallback.UseSpawn, error: true)]
    public static T OnMouseExit<T>(this T e, Func<MouseExitEvent, Window, App, ValueTask> l) where T : IInteractiveElement => throw new NotSupportedException(SynchronousCallback.UseSpawn);
    /// <summary>Rejects asynchronous callbacks.</summary>
    [System.ComponentModel.EditorBrowsable(System.ComponentModel.EditorBrowsableState.Never), Obsolete(SynchronousCallback.UseSpawn, error: true)]
    public static T OnScrollWheel<T>(this T e, Func<ScrollWheelEvent, Window, App, ValueTask> l) where T : IInteractiveElement => throw new NotSupportedException(SynchronousCallback.UseSpawn);
    /// <summary>Rejects asynchronous callbacks.</summary>
    [System.ComponentModel.EditorBrowsable(System.ComponentModel.EditorBrowsableState.Never), Obsolete(SynchronousCallback.UseSpawn, error: true)]
    public static T OnHover<T>(this T e, Func<bool, Window, App, ValueTask> l) where T : IInteractiveElement => throw new NotSupportedException(SynchronousCallback.UseSpawn);
    /// <summary>Rejects asynchronous callbacks.</summary>
    [System.ComponentModel.EditorBrowsable(System.ComponentModel.EditorBrowsableState.Never), Obsolete(SynchronousCallback.UseSpawn, error: true)]
    public static T OnClick<T>(this T e, Func<ClickEvent, Window, App, ValueTask> l) where T : IInteractiveElement => throw new NotSupportedException(SynchronousCallback.UseSpawn);
    /// <summary>Rejects asynchronous callbacks.</summary>
    [System.ComponentModel.EditorBrowsable(System.ComponentModel.EditorBrowsableState.Never), Obsolete(SynchronousCallback.UseSpawn, error: true)]
    public static T OnAuxClick<T>(this T e, Func<ClickEvent, Window, App, ValueTask> l) where T : IInteractiveElement => throw new NotSupportedException(SynchronousCallback.UseSpawn);

    /// <summary>Decides whether a dragged value may be dropped here; when false, drag-over styles and drops are skipped.</summary>
    /// <typeparam name="T">The element type, kept so the call chains.</typeparam>
    /// <param name="e">The element.</param>
    /// <param name="predicate">Called on the UI thread with the dragged value; return false to refuse it. A second call replaces the first.</param>
    /// <returns><paramref name="e"/>, for chaining.</returns>
    public static T CanDrop<T>(this T e, Func<object, Window, App, bool> predicate) where T : IInteractiveElement { e.Interactivity.CanDrop = predicate; return e; }
}

/// <summary>Interactivity methods with an extra type parameter (action/drag value type) for any interactive element. With these,
/// C# needs both type arguments when you spell them out (<c>.OnAction&lt;MyElement, Increment&gt;(..)</c>), or none when the lambda
/// has typed parameters (<c>.OnAction((Increment a, Window w, App cx) => ..)</c>). Div and UniformList have one-type-argument
/// overloads in <see cref="DivInteractivityExtensions"/>, so <c>div.OnAction&lt;Increment&gt;(..)</c> works there.</summary>
public static class InteractiveElementGenericExtensions
{
    extension<T>(T e) where T : IInteractiveElement
    {
        /// <summary>Rejects asynchronous callbacks.</summary>
        [System.ComponentModel.EditorBrowsable(System.ComponentModel.EditorBrowsableState.Never), Obsolete(SynchronousCallback.UseSpawn, error: true)]
        public T OnAction<A>(Func<A, Window, App, ValueTask> l) where A : IAction => throw new NotSupportedException(SynchronousCallback.UseSpawn);
        /// <summary>Rejects asynchronous callbacks.</summary>
        [System.ComponentModel.EditorBrowsable(System.ComponentModel.EditorBrowsableState.Never), Obsolete(SynchronousCallback.UseSpawn, error: true)]
        public T CaptureAction<A>(Func<A, Window, App, ValueTask> l) where A : IAction => throw new NotSupportedException(SynchronousCallback.UseSpawn);
        /// <summary>Rejects asynchronous callbacks.</summary>
        [System.ComponentModel.EditorBrowsable(System.ComponentModel.EditorBrowsableState.Never), Obsolete(SynchronousCallback.UseSpawn, error: true)]
        public T OnDragMove<V>(Func<DragMoveEvent<V>, Window, App, ValueTask> l) => throw new NotSupportedException(SynchronousCallback.UseSpawn);
        /// <summary>Rejects asynchronous callbacks.</summary>
        [System.ComponentModel.EditorBrowsable(System.ComponentModel.EditorBrowsableState.Never), Obsolete(SynchronousCallback.UseSpawn, error: true)]
        public T OnDrop<V>(Func<V, Window, App, ValueTask> l) => throw new NotSupportedException(SynchronousCallback.UseSpawn);

        /// <summary>Handles action A when it is dispatched from the focused element at or below this element (bubble phase).
        /// Handling stops propagation; call cx.Propagate() to let ancestors handle it too.</summary>
        public T OnAction<A>(Action<A, Window, App> l) where A : IAction
        { e.Interactivity.ActionListeners.Add((typeof(A), (a, p, w, cx) => { if (p == DispatchPhase.Bubble) l((A)a, w, cx); })); return e; }
        /// <summary>Handles action A in the capture phase (before descendants).</summary>
        public T CaptureAction<A>(Action<A, Window, App> l) where A : IAction
        { e.Interactivity.ActionListeners.Add((typeof(A), (a, p, w, cx) => { if (p == DispatchPhase.Capture) l((A)a, w, cx); })); return e; }
        /// <summary>Called on every mouse move, inside or outside this element, while a drag whose value has exactly type V is in progress
        /// and this element is painted (capture phase; GPUI: on_drag_move). Use it for resizers and other drags that are not drop
        /// targets. The event carries the move, this element's bounds and the dragged value.</summary>
        public T OnDragMove<V>(Action<DragMoveEvent<V>, Window, App> l)
        {
            e.Interactivity.MouseMoveListeners.Add((ev, p, h, w, cx) =>
            {
                if (p == DispatchPhase.Capture && w.ActiveDrag is { } drag && drag.Value.GetType() == typeof(V))
                    l(new DragMoveEvent<V>(ev, h.Bounds, (V)drag.Value), w, cx);
            });
            return e;
        }
        /// <summary>Accepts a dragged value of type V dropped on this element.</summary>
        public T OnDrop<V>(Action<V, Window, App> l)
        { e.Interactivity.DropListeners.Add((typeof(V), (v, w, cx) => l((V)v, w, cx))); return e; }
        /// <summary>Style while a value of type V is dragged over this element.</summary>
        public T DragOver<V>(Func<StyleRefinement, StyleRefinement> f)
        { e.Interactivity.DragOverStyles.Add((typeof(V), f)); return e; }
        /// <summary>Style while a value of type V is dragged over this element's group (an ancestor with <c>.Group(name)</c>).</summary>
        public T GroupDragOver<V>(string group, Func<StyleRefinement, StyleRefinement> f)
        { e.Interactivity.GroupDragOverStyles.Add((typeof(V), group, f(new StyleRefinement()))); return e; }
        /// <summary>Starts a drag carrying value when the mouse moves more than 2 px with the left button down on this element.
        /// build renders the preview that follows the mouse (cursorOffset = mouse position relative to the element).</summary>
        /// <remarks>An entity created and returned by <paramref name="build"/> is released when the drag ends.
        /// To reuse a preview entity across drags, create and retain it outside the builder.
        /// Returning an already released entity starts the drag without a visible preview.</remarks>
        public T OnDrag<V, W>(V value, Func<V, Point, Window, App, Entity<W>> build) where V : notnull where W : class, IRender<W>
        {
            e.Interactivity.DragListener = new DragSource(value, (v, off, w, cx) => build((V)v, off, w, cx).ToAnyView(), e.Interactivity.BaseStyle.Cursor);
            return e;
        }
    }
}

/// <summary>A mouse move during a drag of a value of type T (GPUI: DragMoveEvent), passed to OnDragMove listeners.</summary>
/// <param name="Event">The mouse move.</param>
/// <param name="Bounds">Bounds of the element that registered the listener (window px).</param>
/// <param name="Drag">The dragged value.</param>
public sealed record DragMoveEvent<T>(MouseMoveEvent Event, Bounds Bounds, T Drag);

/// <summary>Drag source registered by OnDrag.</summary>
internal sealed record DragSource(object Value, Func<object, Point, Window, App, AnyView> Render, CursorStyle? CursorStyle)
{
    public const float Threshold = 2f;
}

/// <summary>The drag in progress in a window (GPUI: AnyDrag).</summary>
internal sealed record ActiveDrag(object Value, AnyView View, Point CursorOffset, CursorStyle? CursorStyle);

/// <summary>
/// One-type-argument forms of the generic interactivity methods for the built-in elements, so the common case reads
/// <c>Ui.Div().OnAction&lt;Increment&gt;((action, window, cx) => ...)</c>.
/// </summary>
public static class DivInteractivityExtensions
{
    /// <summary>Handles action A when it is dispatched from the focused element at or below this element (bubble phase).
    /// Handling stops propagation; call cx.Propagate() inside the handler to let ancestors handle it too.</summary>
    /// <typeparam name="A">The action type; the listener runs only for actions of exactly this type.</typeparam>
    /// <param name="e">The element.</param>
    /// <param name="listener">Called on the UI thread with the action, the window and the app. Each call adds a listener. The
    /// element needs keyboard focus on it or a descendant (for example <c>.TrackFocus(handle)</c>) to be on the dispatch path.</param>
    /// <returns><paramref name="e"/>, for chaining.</returns>
    /// <example>
    /// A view that handles <c>SaveNote</c> while it has focus (bound with <see cref="App.BindKeys(IEnumerable{KeyBinding})"/>):
    /// <code>
    /// public IIntoElement Render(Window window, Context&lt;NotesEditor&gt; cx) =&gt;
    ///     // The "NotesEditor" bindings apply while focus is inside this element.
    ///     Ui.Div().Id("notes").KeyContext("NotesEditor").TrackFocus(_focus).SizeFull()
    ///         .OnAction(cx.Listener&lt;SaveNote&gt;((self, action, window, cx) =&gt; self.Saves++));
    /// </code>
    /// </example>
    public static Div OnAction<A>(this Div e, Action<A, Window, App> listener) where A : IAction => e.OnAction<Div, A>(listener);
    /// <summary>Handles action A in the capture phase (root to focused, before descendants see it).</summary>
    /// <typeparam name="A">The action type; the listener runs only for actions of exactly this type.</typeparam>
    /// <param name="e">The element.</param>
    /// <param name="listener">Called on the UI thread with the action, the window and the app. Each call adds a listener.</param>
    /// <returns><paramref name="e"/>, for chaining.</returns>
    public static Div CaptureAction<A>(this Div e, Action<A, Window, App> listener) where A : IAction => e.CaptureAction<Div, A>(listener);
    /// <summary>Accepts a dragged value of type V dropped on this element.</summary>
    /// <typeparam name="V">The dragged value's type.</typeparam>
    /// <param name="e">The element.</param>
    /// <param name="listener">Called on the UI thread with the dropped value when the mouse is released over the element, unless
    /// a <see cref="InteractiveElementExtensions.CanDrop{T}(T, Func{object, Window, App, bool})"/> predicate refuses it.</param>
    /// <returns><paramref name="e"/>, for chaining.</returns>
    public static Div OnDrop<V>(this Div e, Action<V, Window, App> listener) => e.OnDrop<Div, V>(listener);
    /// <summary>Style while a value of type V is dragged over this element.</summary>
    /// <typeparam name="V">The dragged value's type.</typeparam>
    /// <param name="e">The element.</param>
    /// <param name="style">Builds the refinement from an empty one.</param>
    /// <returns><paramref name="e"/>, for chaining.</returns>
    public static Div DragOver<V>(this Div e, Func<StyleRefinement, StyleRefinement> style) => e.DragOver<Div, V>(style);
    /// <summary>Style while a value of type V is dragged over the named group.</summary>
    /// <typeparam name="V">The dragged value's type.</typeparam>
    /// <param name="e">The element.</param>
    /// <param name="group">The group name, as given to <c>.Group(name)</c> on an ancestor.</param>
    /// <param name="style">Builds the refinement from an empty one.</param>
    /// <returns><paramref name="e"/>, for chaining.</returns>
    public static Div GroupDragOver<V>(this Div e, string group, Func<StyleRefinement, StyleRefinement> style) => e.GroupDragOver<Div, V>(group, style);
    /// <summary>Mouse moves while a value of type V is dragged (see the generic OnDragMove).</summary>
    /// <typeparam name="V">The dragged value's type; the listener runs only when the dragged value has exactly this type.</typeparam>
    /// <param name="e">The element.</param>
    /// <param name="listener">Called on the UI thread, in the capture phase, for every mouse move anywhere in the window while
    /// the drag is in progress and this element is painted.</param>
    /// <returns><paramref name="e"/>, for chaining.</returns>
    public static Div OnDragMove<V>(this Div e, Action<DragMoveEvent<V>, Window, App> listener) => e.OnDragMove<Div, V>(listener);

    /// <inheritdoc cref="OnAction{A}(Div, Action{A, Window, App})"/>
    public static UniformList OnAction<A>(this UniformList e, Action<A, Window, App> listener) where A : IAction => e.OnAction<UniformList, A>(listener);
    /// <inheritdoc cref="CaptureAction{A}(Div, Action{A, Window, App})"/>
    public static UniformList CaptureAction<A>(this UniformList e, Action<A, Window, App> listener) where A : IAction => e.CaptureAction<UniformList, A>(listener);

    /// <summary>Rejects asynchronous callbacks.</summary>
    [System.ComponentModel.EditorBrowsable(System.ComponentModel.EditorBrowsableState.Never), Obsolete(SynchronousCallback.UseSpawn, error: true)]
    public static Div OnAction<A>(this Div e, Func<A, Window, App, ValueTask> listener) where A : IAction => throw new NotSupportedException(SynchronousCallback.UseSpawn);
    /// <summary>Rejects asynchronous callbacks.</summary>
    [System.ComponentModel.EditorBrowsable(System.ComponentModel.EditorBrowsableState.Never), Obsolete(SynchronousCallback.UseSpawn, error: true)]
    public static Div CaptureAction<A>(this Div e, Func<A, Window, App, ValueTask> listener) where A : IAction => throw new NotSupportedException(SynchronousCallback.UseSpawn);
    /// <summary>Rejects asynchronous callbacks.</summary>
    [System.ComponentModel.EditorBrowsable(System.ComponentModel.EditorBrowsableState.Never), Obsolete(SynchronousCallback.UseSpawn, error: true)]
    public static Div OnDrop<V>(this Div e, Func<V, Window, App, ValueTask> listener) => throw new NotSupportedException(SynchronousCallback.UseSpawn);
    /// <summary>Rejects asynchronous callbacks.</summary>
    [System.ComponentModel.EditorBrowsable(System.ComponentModel.EditorBrowsableState.Never), Obsolete(SynchronousCallback.UseSpawn, error: true)]
    public static Div OnDragMove<V>(this Div e, Func<DragMoveEvent<V>, Window, App, ValueTask> listener) => throw new NotSupportedException(SynchronousCallback.UseSpawn);
    /// <summary>Rejects asynchronous callbacks.</summary>
    [System.ComponentModel.EditorBrowsable(System.ComponentModel.EditorBrowsableState.Never), Obsolete(SynchronousCallback.UseSpawn, error: true)]
    public static UniformList OnAction<A>(this UniformList e, Func<A, Window, App, ValueTask> listener) where A : IAction => throw new NotSupportedException(SynchronousCallback.UseSpawn);
    /// <summary>Rejects asynchronous callbacks.</summary>
    [System.ComponentModel.EditorBrowsable(System.ComponentModel.EditorBrowsableState.Never), Obsolete(SynchronousCallback.UseSpawn, error: true)]
    public static UniformList CaptureAction<A>(this UniformList e, Func<A, Window, App, ValueTask> listener) where A : IAction => throw new NotSupportedException(SynchronousCallback.UseSpawn);
}

/// <summary>The view behind <c>.Tooltip("text")</c>: a small dark rounded box with the text.</summary>
public sealed class TextTooltip(string text) : IRender<TextTooltip>
{
    /// <summary>The tooltip text.</summary>
    public string Text => text;
    /// <inheritdoc/>
    public IIntoElement Render(Window window, Context<TextTooltip> cx) =>
        Ui.Div().Px(8).Py(4).Rounded(4).Bg(new Rgba(0.12f, 0.12f, 0.14f, 0.95f)).TextColor(Rgba.White).TextSm().Child(text);
}
