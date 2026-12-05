// Owner: agent C. Element-level input events (GPUI: ClickEvent, MouseClickEvent, KeyboardClickEvent in interactive.rs).
namespace Gpx;

/// <summary>Which key activated a keyboard click.</summary>
public enum KeyboardButton { Enter, Space }

/// <summary>
/// A click: a mouse down + up on the same hitbox (Down/Up set), or Enter/Space on a focused element (Keyboard set).
/// </summary>
public sealed record ClickEvent
{
    public MouseDownEvent? Down { get; init; }
    public MouseUpEvent? Up { get; init; }
    public KeyboardButton? Keyboard { get; init; }
    /// <summary>True when an assistive technology pressed the element (Window.PerformAccessibilityAction).</summary>
    public bool IsAccessibility { get; init; }
    /// <summary>Bounds of the clicked element (window logical px).</summary>
    public Bounds Bounds { get; init; }

    public bool IsKeyboard => Keyboard is not null;
    /// <summary>Mouse up position, or the element center for keyboard clicks.</summary>
    public Point Position => Up?.Position ?? Bounds.Center;
    /// <summary>Click count from the platform (2 = double click); 1 for keyboard clicks.</summary>
    public int ClickCount => Up?.ClickCount ?? Down?.ClickCount ?? 1;
    public Modifiers Modifiers => Up?.Modifiers ?? Modifiers.None;
    public MouseButton Button => Down?.Button ?? MouseButton.Left;
    /// <summary>True for right/middle/other mouse buttons.</summary>
    public bool IsAux => Down is not null && Down.Button != MouseButton.Left;
}
