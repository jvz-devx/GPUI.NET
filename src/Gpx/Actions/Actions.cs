// Owner: agent C. Action plumbing (GPUI: Action, DispatchPhase, gpui/src/action.rs + window.rs dispatch). Clean-room implementation.
namespace Gpx;

/// <summary>Event dispatch phase (GPUI: DispatchPhase). Capture runs root→target first, then Bubble target→root.</summary>
public enum DispatchPhase { /** <summary>Leaf to root (default for handlers).</summary> */ Bubble, /** <summary>Root to leaf, before descendants.</summary> */ Capture }

/// <summary>Helpers on <see cref="DispatchPhase"/>.</summary>
public static class DispatchPhaseExtensions
{
    /// <summary>True for the bubble phase (leaf to root).</summary>
    public static bool IsBubble(this DispatchPhase p) => p == DispatchPhase.Bubble;
    /// <summary>True for the capture phase (root to leaf).</summary>
    public static bool IsCapture(this DispatchPhase p) => p == DispatchPhase.Capture;
}

/// <summary>Helpers for IAction values.</summary>
public static class ActionExtensions
{
    /// <summary>The action's display name ("Namespace::Type" by default).</summary>
    public static string ActionName(this IAction action) => action.Name;
}

/// <summary>Built-in actions the window handles when nothing else does.</summary>
public static class WindowActions
{
    /// <summary>Move focus to the next tab stop (default binding: tab).</summary>
    public sealed record FocusNext : IAction { /** <summary>"gpx::FocusNext".</summary> */ public string Name => "gpx::FocusNext"; }
    /// <summary>Move focus to the previous tab stop (default binding: shift-tab).</summary>
    public sealed record FocusPrev : IAction { /** <summary>"gpx::FocusPrev".</summary> */ public string Name => "gpx::FocusPrev"; }
}
