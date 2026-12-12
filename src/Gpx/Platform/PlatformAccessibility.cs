// The platform accessibility bridge exposes the core window's accessibility
// tree to the operating system.
namespace Gpx;

/// <summary>A window's accessibility tree as seen by the platform layer. The core window hands one to
/// <see cref="IWindowAccessibility.Accessibility"/>; the platform sets <see cref="Active"/> when an assistive client first asks,
/// mirrors <see cref="Tree"/> after every <see cref="TreeChanged"/>, and routes the client's actions through <see cref="Perform"/>.
/// All members are used on the main thread.</summary>
internal interface IPlatformAccessibility
{
    /// <summary>Turns tree collection on (off by default: no cost until an assistive client asks).</summary>
    bool Active { get; set; }
    /// <summary>The tree of the last frame. A frame that changes nothing keeps the same instance, so a bridge that compares
    /// references skips mirroring it again.</summary>
    AccessibilityTree Tree { get; }
    /// <summary>Raised after a frame whose tree differs from the previous one.</summary>
    event Action<AccessibilityTree>? TreeChanged;
    /// <summary>Runs an assistive-technology action on the node with this id; false when the node or action is gone.</summary>
    bool Perform(string nodeId, AccessibilityAction action);
}
