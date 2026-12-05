// Owner: agent C. Input/focus state exported for inspectors (PARITY-PLAN DX10, C part). Plain records, no reflection.
namespace Gpx;

/// <summary>Input state of one interactive element in the last drawn frame (DX10).</summary>
/// <param name="Id">Global element id (null for elements without .Id).</param>
/// <param name="Bounds">Element bounds, window logical px.</param>
/// <param name="Hitbox">Hitbox registered for the element, if any.</param>
/// <param name="HitboxBehavior">Normal, BlockMouse (Occlude) or BlockMouseExceptScroll.</param>
/// <param name="Hovered">Mouse over the element and not blocked (false during keyboard modality, like GPUI).</param>
/// <param name="Active">Pressed (mouse down on it, not yet released).</param>
/// <param name="Focus">The tracked focus handle id.</param>
/// <param name="Focused">The element's handle is the window's focused handle.</param>
/// <param name="FocusVisible">Focused and the last input was the keyboard (focus ring shown).</param>
/// <param name="ContainsFocus">The focused element is this one or a descendant.</param>
/// <param name="TabStop">Takes part in Tab traversal.</param>
/// <param name="TabIndex">Tab index of its focus handle.</param>
/// <param name="KeyContext">Key context set on the element (e.g. "Editor mode=full").</param>
/// <param name="Group">Hover/active group name.</param>
/// <param name="Cursor">Cursor style shown while hovering.</param>
/// <param name="Listeners">Registered listener kinds (MouseDown, Click, KeyDown×2, Drag, Tooltip...).</param>
/// <param name="Actions">Action types handled here.</param>
/// <param name="ScrollOffset">Scroll offset when the element scrolls.</param>
/// <param name="ScrollMax">Maximum scroll distance per axis when the element scrolls.</param>
public sealed record InputNodeInfo(GlobalElementId? Id, Bounds Bounds, HitboxId? Hitbox, HitboxBehavior? HitboxBehavior,
    bool Hovered, bool Active, FocusId? Focus, bool Focused, bool FocusVisible, bool ContainsFocus, bool TabStop, int TabIndex,
    string? KeyContext, string? Group, CursorStyle? Cursor, IReadOnlyList<string> Listeners, IReadOnlyList<string> Actions,
    Point? ScrollOffset, Size? ScrollMax);

/// <summary>Window-wide input state after the last frame (DX10), from <see cref="Window.InputSnapshot"/>.</summary>
/// <param name="Focused">Focused handle id, or null.</param>
/// <param name="FocusRendered">False when the focused handle is not attached to any painted element (missing .TrackFocus).</param>
/// <param name="DispatchPath">Key-context path used for key/action dispatch, e.g. "Workspace > Editor (focus #3)".</param>
/// <param name="KeyboardModality">Last input was the keyboard (focus-visible styles apply, hover styles don't).</param>
/// <param name="PendingKeystrokes">Typed prefix of a multi-keystroke binding.</param>
/// <param name="CapturedHitbox">Hitbox holding pointer capture.</param>
/// <param name="HoveredHitboxes">Hitboxes under the mouse, topmost first.</param>
/// <param name="MousePosition">Last mouse position, window logical px.</param>
/// <param name="Cursor">Cursor currently set on the platform.</param>
/// <param name="TabOrder">Tab stops in traversal order.</param>
/// <param name="Dragging">Type name of the dragged value, when a drag is active.</param>
/// <param name="Tooltip">A tooltip is shown.</param>
/// <param name="Nodes">Per-element state (only when Window.CollectInputNodes was on for that frame).</param>
public sealed record InputSnapshot(FocusId? Focused, bool FocusRendered, string DispatchPath, bool KeyboardModality,
    IReadOnlyList<Keystroke> PendingKeystrokes, HitboxId? CapturedHitbox, IReadOnlyList<HitboxId> HoveredHitboxes,
    Point MousePosition, CursorStyle Cursor, IReadOnlyList<FocusId> TabOrder, string? Dragging, bool Tooltip,
    IReadOnlyList<InputNodeInfo> Nodes);
