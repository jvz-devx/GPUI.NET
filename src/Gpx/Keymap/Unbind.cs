// Owner: lane C4. Targeted unbinding (GPUI: zed::Unbind and is_unbind in gpui/src/action.rs, used by Keymap in gpui/src/keymap.rs @7c643f45).
// Behaviour mirrored, code written fresh.
namespace Gpx;

/// <summary>
/// A binding target that removes bindings of lower precedence for the same keystrokes, but only those that dispatch the named action
/// (GPUI: Unbind). Unlike <see cref="NoAction"/>, other actions bound to the same keystrokes still apply. The unbind's own context
/// decides where it is active; the context of the binding it removes does not matter.
/// <code>new KeyBinding("tab", new Unbind("editor::Indent"), "Editor &amp;&amp; showing_completions")</code>
/// In keymap JSON: <c>"tab": ["gpx::Unbind", "editor::Indent"]</c>. The name is compared with <see cref="IAction.Name"/> of the bound action.
/// </summary>
/// <param name="ActionName">Name of the action whose bindings are removed (<see cref="IAction.Name"/>).</param>
public sealed record Unbind(string ActionName) : IAction
{
    /// <summary>The keymap name of this action: "gpx::Unbind".</summary>
    public const string KeymapName = "gpx::Unbind";
    /// <summary>"gpx::Unbind".</summary>
    public string Name => KeymapName;
}

internal static class BindingDisabling
{
    /// <summary>NoAction or Unbind: a binding that only disables others (GPUI: is_no_action || is_unbind).</summary>
    public static bool IsDisabler(this KeyBinding b) => b.Action is NoAction or Unbind;

    /// <summary>The unbind binding removes binding: same keystrokes and the named action (GPUI: binding_is_unbound).</summary>
    public static bool Unbinds(this KeyBinding unbind, KeyBinding binding) =>
        unbind.Action is Unbind u && u.ActionName == binding.Action.Name && SameKeystrokes(unbind, binding);

    public static bool SameKeystrokes(KeyBinding a, KeyBinding b)
    {
        if (a.Keystrokes.Count != b.Keystrokes.Count) return false;
        for (int i = 0; i < a.Keystrokes.Count; i++) if (!a.Keystrokes[i].Equals(b.Keystrokes[i])) return false;
        return true;
    }

    /// <summary>For BindingsForAction: a disabling binding applies to binding when it has no context, or its context is a superset of
    /// the binding's context (GPUI: disabled_binding_matches_context).</summary>
    public static bool ContextCovers(KeyBinding disabler, KeyBinding binding) => (disabler.Predicate, binding.Predicate) switch
    {
        (null, _) => true,
        (_, null) => false,
        var (d, b) => d.IsSuperset(b),
    };
}
