// Owner: agent C. Element-level input events (GPUI: ClickEvent, MouseClickEvent, KeyboardClickEvent in interactive.rs).
namespace Gpx;

/// <summary>Which key activated a keyboard click.</summary>
public enum KeyboardButton { /** <summary>Return/Enter.</summary> */ Enter, /** <summary>Space bar.</summary> */ Space }

/// <summary>
/// A click: a mouse down + up on the same hitbox (Down/Up set), or Enter/Space on a focused element (Keyboard set).
/// </summary>
public sealed record ClickEvent
{
    /// <summary>The mouse down of a mouse click (null for keyboard and accessibility clicks).</summary>
    public MouseDownEvent? Down { get; init; }
    /// <summary>The mouse up of a mouse click.</summary>
    public MouseUpEvent? Up { get; init; }
    /// <summary>The key of a keyboard click (Enter/Space on a focused element).</summary>
    public KeyboardButton? Keyboard { get; init; }
    /// <summary>True when an assistive technology pressed the element (Window.PerformAccessibilityAction).</summary>
    public bool IsAccessibility { get; init; }
    /// <summary>Bounds of the clicked element (window logical px).</summary>
    public Bounds Bounds { get; init; }

    /// <summary>True for Enter/Space activation.</summary>
    public bool IsKeyboard => Keyboard is not null;
    /// <summary>Mouse up position, or the element center for keyboard clicks.</summary>
    public Point Position => Up?.Position ?? Bounds.Center;
    /// <summary>Click count from the platform (2 = double click); 1 for keyboard clicks.</summary>
    public int ClickCount => Up?.ClickCount ?? Down?.ClickCount ?? 1;
    /// <summary>Modifiers held at mouse up (none for keyboard clicks).</summary>
    public Modifiers Modifiers => Up?.Modifiers ?? Modifiers.None;
    /// <summary>The pressed mouse button (Left for keyboard clicks).</summary>
    public MouseButton Button => Down?.Button ?? MouseButton.Left;
    /// <summary>True for right/middle/other mouse buttons.</summary>
    public bool IsAux => Down is not null && Down.Button != MouseButton.Left;
}
