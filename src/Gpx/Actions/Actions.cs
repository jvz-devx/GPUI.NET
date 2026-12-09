// Action plumbing (GPUI: Action, DispatchPhase, gpui/src/action.rs + window.rs dispatch).
namespace Gpx;

/// <summary>Event dispatch phase (GPUI: DispatchPhase). Capture runs root→target first, then Bubble target→root.</summary>
public enum DispatchPhase { /** <summary>Leaf to root (default for handlers).</summary> */ Bubble, /** <summary>Root to leaf, before descendants.</summary> */ Capture }

/// <summary>Built-in actions the window handles when nothing else does.</summary>
public static class WindowActions
{
    /// <summary>Move focus to the next tab stop (default binding: tab).</summary>
    public sealed record FocusNext : IAction { /** <summary>"gpx::FocusNext".</summary> */ public string Name => "gpx::FocusNext"; }
    /// <summary>Move focus to the previous tab stop (default binding: shift-tab).</summary>
    public sealed record FocusPrev : IAction { /** <summary>"gpx::FocusPrev".</summary> */ public string Name => "gpx::FocusPrev"; }
}
