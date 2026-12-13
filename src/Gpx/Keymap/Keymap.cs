// Keymap resolution (GPUI: Keymap::bindings_for_input in gpui/src/keymap.rs).
// Precedence rules (observable behavior mirrored from GPUI):
//  * a binding whose predicate matches deeper in the focused element's context path wins;
//    bindings without a context count as matching at the deepest level;
//  * at equal depth the binding added later wins (user bindings after defaults);
//  * a NoAction binding for the same keystrokes disables bindings of lower precedence;
// * an Unbind binding disables lower-precedence bindings for the same keystrokes that dispatch the action it names;
//  * a multi-stroke binding keeps input pending unless a complete binding added later already matched.
namespace Gpx;

/// <summary>A binding target that disables other bindings for the same keystrokes (GPUI: NoAction / "x": null).</summary>
public sealed record NoAction : IAction;

/// <summary>The application's key bindings (GPUI: Keymap). Owned by App; add with <c>cx.BindKeys(...)</c>.</summary>
public sealed class Keymap
{
    readonly List<KeyBinding> _bindings = [];
    FirstKeyIndex? _index;
    /// <summary>Creates an empty keymap.</summary>
    public Keymap() => Bindings = _bindings.AsReadOnly();

    /// <summary>Incremented on every change (caches compare it).</summary>
    public int Version { get; private set; }
    /// <summary>Live read-only view of every binding, oldest first (insertion order).</summary>
    public IReadOnlyList<KeyBinding> Bindings { get; }

    /// <summary>Adds bindings (later ones win at equal context depth). All or nothing: when enumerating the sequence throws, the
    /// keymap is unchanged.</summary>
    public void Add(IEnumerable<KeyBinding> bindings)
    {
        // Enumerated before anything changes: a lazy sequence (bindings parsed from settings) that throws partway would otherwise
        // leave its first items listed under the old Version, where the first-key index never sees them.
        KeyBinding[] added = [.. bindings];
        _bindings.AddRange(added);
        Version++; RenderTaint.Note();
    }
    /// <summary>Adds one binding.</summary>
    public void Add(KeyBinding binding) { _bindings.Add(binding); Version++; RenderTaint.Note(); }
    /// <summary>Removes every binding.</summary>
    public void Clear() { _bindings.Clear(); Version++; RenderTaint.Note(); }

    /// <summary>Resolves typed input against the context path (root first). Returns matching bindings in precedence order and
    /// whether a longer binding could still match (pending).</summary>
    public (IReadOnlyList<KeyBinding> Bindings, bool Pending) BindingsForInput(IReadOnlyList<Keystroke> input, IReadOnlyList<KeyContext> contexts)
        => BindingsForInputCore(input, contexts);

    /// <summary>BindingsForInput returning the concrete list, so dispatch enumerates it without an interface enumerator.</summary>
    internal (List<KeyBinding> Bindings, bool Pending) BindingsForInputCore(IReadOnlyList<Keystroke> input, IReadOnlyList<KeyContext> contexts)
    {
        List<(int Depth, int Index, KeyBinding Binding)>? matched = null;
        List<(int Index, KeyBinding Binding)>? pending = null;
        if (input.Count > 0 && input[0] is { Key: { } typedKey } typed)
        {
            // Only bindings whose first keystroke has the typed key, or the typed character (the shift rule in KeystrokeMatching), can
            // match. Visit both buckets newest first, as the full scan does.
            var buckets = Index().Buckets;
            buckets.TryGetValue(typedKey, out var byKey);
            int[]? byChar = null;
            if (typed.KeyChar is { Length: > 0 } ch && ch != typedKey) buckets.TryGetValue(ch, out byChar);
            int k = (byKey?.Length ?? 0) - 1, c = (byChar?.Length ?? 0) - 1;
            while (k >= 0 || c >= 0)
            {
                int i = c < 0 || (k >= 0 && byKey![k] > byChar![c]) ? byKey![k--] : byChar![c--];
                Collect(i, input, contexts, ref matched, ref pending);
            }
        }
        else
        {
            for (int i = _bindings.Count - 1; i >= 0; i--) Collect(i, input, contexts, ref matched, ref pending);
        }
        var result = new List<KeyBinding>();
        int? firstIndex = null;
        if (matched is not null)
        {
            matched.Sort((a, b) => a.Depth != b.Depth ? b.Depth.CompareTo(a.Depth) : b.Index.CompareTo(a.Index));
            List<KeyBinding>? unbinds = null;
            foreach (var (_, ix, b) in matched)
            {
                if (b.Action is NoAction) break; // disables everything of lower precedence
                if (b.Action is Unbind) { (unbinds ??= []).Add(b); continue; } // disables lower ones that dispatch the named action
                if (unbinds is not null && AnyUnbinds(unbinds, b)) continue;
                result.Add(b);
                firstIndex ??= ix;
            }
        }
        if (pending is null) return (result, false);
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

    void Collect(int i, IReadOnlyList<Keystroke> input, IReadOnlyList<KeyContext> contexts,
        ref List<(int Depth, int Index, KeyBinding Binding)>? matched, ref List<(int Index, KeyBinding Binding)>? pending)
    {
        var b = _bindings[i];
        var match = b.Classify(input);
        if (match == KeySequenceMatch.None) return;
        int? depth = b.Predicate is null ? contexts.Count : b.Predicate.DepthOf(contexts);
        if (depth is null) return;
        if (match == KeySequenceMatch.Complete) (matched ??= []).Add((depth.Value, i, b));
        else (pending ??= []).Add((i, b));
    }

    static bool AnyUnbinds(List<KeyBinding> unbinds, KeyBinding binding)
    {
        foreach (var u in unbinds) if (u.Unbinds(binding)) return true;
        return false;
    }

    // Binding indexes by the key of their first keystroke, each bucket ascending. Rebuilt on first use after the keymap changes.
    sealed class FirstKeyIndex(int version, Dictionary<string, int[]> buckets)
    {
        public readonly int Version = version;
        public readonly Dictionary<string, int[]> Buckets = buckets;
    }

    FirstKeyIndex Index()
    {
        var index = _index;
        if (index is not null && index.Version == Version) return index; // every change bumps Version
        var lists = new Dictionary<string, List<int>>(StringComparer.Ordinal);
        for (int i = 0; i < _bindings.Count; i++)
        {
            string key = _bindings[i].FirstKey;
            if (!lists.TryGetValue(key, out var bucket)) lists.Add(key, bucket = []);
            bucket.Add(i);
        }
        var buckets = new Dictionary<string, int[]>(lists.Count, StringComparer.Ordinal);
        foreach (var (key, bucket) in lists) buckets.Add(key, bucket.ToArray());
        index = new FirstKeyIndex(Version, buckets);
        _index = index;
        return index;
    }

    /// <summary>Bindings whose action equals <paramref name="action"/>, oldest first (the last one has the highest precedence). A binding is
    /// left out when a NoAction or a matching Unbind for the same keystrokes was added after it with no context or a context that
    /// covers the binding's context (GPUI: bindings_for_action).</summary>
    /// <param name="action">The action to look up; a binding matches when its action has the same type and is equal.</param>
    /// <returns>The bindings, computed lazily as the sequence is enumerated.</returns>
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
