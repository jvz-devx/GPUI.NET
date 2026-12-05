// Owner: agent C. Action plumbing (GPUI: Action, DispatchPhase, gpui/src/action.rs + window.rs dispatch). Clean-room implementation.
namespace Gpx;

/// <summary>Event dispatch phase (GPUI: DispatchPhase). Capture runs root→target first, then Bubble target→root.</summary>
public enum DispatchPhase { Bubble, Capture }

public static class DispatchPhaseExtensions
{
    public static bool IsBubble(this DispatchPhase p) => p == DispatchPhase.Bubble;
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
    public sealed record FocusNext : IAction { public string Name => "gpx::FocusNext"; }
    /// <summary>Move focus to the previous tab stop (default binding: shift-tab).</summary>
    public sealed record FocusPrev : IAction { public string Name => "gpx::FocusPrev"; }
}
