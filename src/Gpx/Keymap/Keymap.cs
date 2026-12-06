// Owner: agent C. Keymap resolution (GPUI: Keymap::bindings_for_input in gpui/src/keymap.rs). Clean-room implementation.
// Precedence rules (observable behavior mirrored from GPUI):
//  * a binding whose predicate matches deeper in the focused element's context path wins;
//    bindings without a context count as matching at the deepest level;
//  * at equal depth the binding added later wins (user bindings after defaults);
//  * a NoAction binding for the same keystrokes disables bindings of lower precedence;
//  * a multi-stroke binding keeps input pending unless a complete binding added later already matched.
namespace Gpx;

/// <summary>A binding target that disables other bindings for the same keystrokes (GPUI: NoAction / "x": null).</summary>
public sealed record NoAction : IAction;

/// <summary>The application's key bindings (GPUI: Keymap). Owned by App; add with <c>cx.BindKeys(...)</c>.</summary>
public sealed class Keymap
{
    readonly List<KeyBinding> _bindings = [];
    /// <summary>Incremented on every change (caches compare it).</summary>
    public int Version { get; private set; }
    /// <summary>All bindings in the order they were added.</summary>
    public IReadOnlyList<KeyBinding> Bindings => _bindings;

    /// <summary>Adds bindings (later ones win at equal context depth).</summary>
    public void Add(IEnumerable<KeyBinding> bindings) { _bindings.AddRange(bindings); Version++; }
    /// <summary>Adds one binding.</summary>
    public void Add(KeyBinding binding) { _bindings.Add(binding); Version++; }
    /// <summary>Removes every binding.</summary>
    public void Clear() { _bindings.Clear(); Version++; }

    /// <summary>Resolves typed input against the context path (root first). Returns matching bindings in precedence order and
    /// whether a longer binding could still match (pending).</summary>
    public (List<KeyBinding> Bindings, bool Pending) BindingsForInput(IReadOnlyList<Keystroke> input, IReadOnlyList<KeyContext> contexts)
    {
        var matched = new List<(int Depth, int Index, KeyBinding Binding)>();
        var pending = new List<(int Index, KeyBinding Binding)>();
        for (int i = _bindings.Count - 1; i >= 0; i--)
        {
            var b = _bindings[i];
            var m = b.Match(input);
            if (m is null) continue;
            int? depth = b.Predicate is null ? contexts.Count : b.Predicate.DepthOf(contexts);
            if (depth is null) continue;
            if (m == false) matched.Add((depth.Value, i, b));
            else pending.Add((i, b));
        }
        matched.Sort((a, b) => a.Depth != b.Depth ? b.Depth.CompareTo(a.Depth) : b.Index.CompareTo(a.Index));
        var result = new List<KeyBinding>();
        int? firstIndex = null;
        foreach (var (_, ix, b) in matched)
        {
            if (b.Action is NoAction) break; // disables everything of lower precedence
            result.Add(b);
            firstIndex ??= ix;
        }
        bool isPending = false;
        foreach (var (ix, b) in pending)
        {
            if (firstIndex is { } f && f > ix) continue; // a later-added complete binding wins over an older multi-stroke one
            if (b.Action is NoAction) continue;
            isPending = true; break;
        }
        return (result, isPending);
    }

    /// <summary>Bindings whose action equals the given action, in the order they were added (last = highest precedence).</summary>
    public IEnumerable<KeyBinding> BindingsForAction(IAction action)
    {
        foreach (var b in _bindings)
            if (b.Action.GetType() == action.GetType() && b.Action.Equals(action)) yield return b;
    }
}
