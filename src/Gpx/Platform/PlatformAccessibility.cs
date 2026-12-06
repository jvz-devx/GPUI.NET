// Contract addition (agent A, PARITY 3.4; additive, logged in internal design notes). The bridge between a core window's accessibility
// tree (agent C: src/Gpx/Interactivity/Accessibility.cs) and the OS accessibility API (Mac: NSAccessibility, agent A).
namespace Gpx;

/// <summary>A window's accessibility tree as seen by the platform layer. The core window hands one to
/// <see cref="IPlatformWindow.Accessibility"/>; the platform sets <see cref="Active"/> when an assistive client first asks,
/// mirrors <see cref="Tree"/> after every <see cref="TreeChanged"/>, and routes the client's actions through <see cref="Perform"/>.
/// All members are used on the main thread.</summary>
public interface IPlatformAccessibility
{
    /// <summary>Turns tree collection on (off by default: no cost until an assistive client asks).</summary>
    bool Active { get; set; }
    /// <summary>The tree of the last frame.</summary>
    AccessibilityTree Tree { get; }
    /// <summary>Raised after a frame whose tree differs from the previous one.</summary>
    event Action<AccessibilityTree>? TreeChanged;
    /// <summary>Runs an assistive-technology action on the node with this id; false when the node or action is gone.</summary>
    bool Perform(string nodeId, AccessibilityAction action);
}
