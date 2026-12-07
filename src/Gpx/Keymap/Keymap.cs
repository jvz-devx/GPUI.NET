// Owner: agent C. Keymap resolution (GPUI: Keymap::bindings_for_input in gpui/src/keymap.rs). Clean-room implementation.
// Precedence rules (observable behavior mirrored from GPUI):
//  * a binding whose predicate matches deeper in the focused element's context path wins;
//    bindings without a context count as matching at the deepest level;
//  * at equal depth the binding added later wins (user bindings after defaults);
//  * a NoAction binding for the same keystrokes disables bindings of lower precedence;
//  * an Unbind binding disables lower-precedence bindings for the same keystrokes that dispatch the action it names (lane C4);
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
            var match = b.Classify(input);
            if (match == KeySequenceMatch.None) continue;
            int? depth = b.Predicate is null ? contexts.Count : b.Predicate.DepthOf(contexts);
            if (depth is null) continue;
            if (match == KeySequenceMatch.Complete) matched.Add((depth.Value, i, b));
            else pending.Add((i, b));
        }
        matched.Sort((a, b) => a.Depth != b.Depth ? b.Depth.CompareTo(a.Depth) : b.Index.CompareTo(a.Index));
        var result = new List<KeyBinding>();
        int? firstIndex = null;
        List<KeyBinding>? unbinds = null;
        foreach (var (_, ix, b) in matched)
        {
            if (b.Action is NoAction) break; // disables everything of lower precedence
            if (b.Action is Unbind) { (unbinds ??= []).Add(b); continue; } // disables lower ones that dispatch the named action
            if (unbinds is not null && unbinds.Exists(u => u.Unbinds(b))) continue;
            result.Add(b);
            firstIndex ??= ix;
        }
        // Pending multi-stroke bindings in the order they were added: a later NoAction/Unbind for the same keystrokes cancels the
        // pending state of earlier ones (GPUI: resolve_bindings_for_input).
        HashSet<string>? pendingKeys = null;
        for (int k = pending.Count - 1; k >= 0; k--)
        {
            var (ix, b) = pending[k];
            if (firstIndex is { } f && f > ix) continue; // a later-added complete binding wins over an older multi-stroke one
            var key = string.Join(" ", b.Keystrokes);
            if (b.IsDisabler()) { pendingKeys?.Remove(key); continue; }
            (pendingKeys ??= new(StringComparer.Ordinal)).Add(key);
        }
        return (result, pendingKeys is { Count: > 0 });
    }

    /// <summary>Bindings whose action equals the given action, in the order they were added (last = highest precedence). A binding is
    /// left out when a NoAction or a matching Unbind for the same keystrokes was added after it with no context or a context that
    /// covers the binding's context (GPUI: bindings_for_action).</summary>
    public IEnumerable<KeyBinding> BindingsForAction(IAction action)
    {
        for (int ix = 0; ix < _bindings.Count; ix++)
        {
            var b = _bindings[ix];
            if (b.IsDisabler() || b.Action.GetType() != action.GetType() || !b.Action.Equals(action)) continue;
            if (!IsDisabledLater(ix, b)) yield return b;
        }
    }

    bool IsDisabledLater(int ix, KeyBinding b)
    {
        for (int d = ix + 1; d < _bindings.Count; d++)
        {
            var disabler = _bindings[d];
            if (!disabler.IsDisabler() || !BindingDisabling.SameKeystrokes(disabler, b) || !BindingDisabling.ContextCovers(disabler, b)) continue;
            if (disabler.Action is NoAction || disabler.Unbinds(b)) return true;
        }
        return false;
    }
}
