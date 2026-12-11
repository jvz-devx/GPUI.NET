// Key contexts and binding predicates.
// Behavior mirrors gpui/src/keymap/context.rs (KeyContext / KeyBindingContextPredicate): identifiers, key=value entries,
// predicate grammar with !, ==, !=, &&, ||, > (descendant) and parentheses.
using System.Text;

namespace Gpx;

/// <summary>One entry of a key context: an identifier (Value null) or a key=value pair.</summary>
public readonly record struct ContextEntry(string Key, string? Value);

/// <summary>
/// The key context of one element in the dispatch tree (GPUI: KeyContext), e.g. <c>"Editor mode=full"</c>.
/// Set it on an element with <c>.KeyContext("Editor")</c>; bindings with a context predicate only match when the focused
/// element's context path satisfies the predicate.
/// </summary>
public sealed class KeyContext
{
    readonly List<ContextEntry> _entries = [];

    /// <summary>An empty context.</summary>
    public KeyContext() { }
    /// <summary>Parses identifiers and key=value pairs, e.g. "Editor mode=full".</summary>
    public KeyContext(string source) { ParseInto(source, this); }

    /// <summary>Identifiers (Value null) and key=value pairs in order.</summary>
    public IReadOnlyList<ContextEntry> Entries => _entries;
    /// <summary>True when the context has no entries.</summary>
    public bool IsEmpty => _entries.Count == 0;

    /// <summary>Parses whitespace-separated identifiers and key=value pairs: <c>"Editor mode = full"</c>.</summary>
    public static KeyContext Parse(string source) => new(source);
    /// <summary>Parses a context from text (same as the string constructor).</summary>
    public static implicit operator KeyContext(string source) => new(source);

    static void ParseInto(string source, KeyContext ctx)
    {
        var sink = new Sink(ctx);
        KeymapSyntax.ParseKeyContext(source, ref sink);
    }

    readonly struct Sink(KeyContext ctx) : IKeyContextSink
    {
        public void Add(string identifier) => ctx.Add(identifier);
        public void Set(string key, string value) => ctx.Set(key, value);
    }

    /// <summary>Adds an identifier unless the key already exists.</summary>
    public KeyContext Add(string identifier) { if (!Contains(identifier)) _entries.Add(new(identifier, null)); return this; }
    /// <summary>Sets key=value unless the key already exists.</summary>
    public KeyContext Set(string key, string value) { if (!Contains(key)) _entries.Add(new(key, value)); return this; }
    /// <summary>True when the context has the identifier or key.</summary>
    public bool Contains(string key) { foreach (var e in _entries) if (e.Key == key) return true; return false; }
    /// <summary>The value of key (null for a bare identifier or when missing).</summary>
    public string? Get(string key) { foreach (var e in _entries) if (e.Key == key) return e.Value; return null; }
    /// <summary>Adds entries of other whose keys are not present yet.</summary>
    public void Extend(KeyContext other) { foreach (var e in other._entries) if (!Contains(e.Key)) _entries.Add(e); }
    /// <summary>Removes every entry.</summary>
    public void Clear() => _entries.Clear();
    /// <summary>The first identifier entry (usually the component name).</summary>
    public ContextEntry? Primary { get { foreach (var e in _entries) if (e.Value is null) return e; return null; } }

    /// <summary>Text form, e.g. "Editor mode=full".</summary>
    public override string ToString()
    {
        var sb = new StringBuilder();
        foreach (var e in _entries)
        {
            if (sb.Length > 0) sb.Append(' ');
            sb.Append(e.Key);
            if (e.Value is not null) sb.Append('=').Append(e.Value);
        }
        return sb.ToString();
    }

    /// <summary>Equal when both have the same entries in the same order.</summary>
    public override bool Equals(object? obj) => obj is KeyContext o && _entries.SequenceEqual(o._entries);
    /// <summary>Hash over the entries.</summary>
    public override int GetHashCode() { var h = new HashCode(); foreach (var e in _entries) h.Add(e); return h.ToHashCode(); }
}

/// <summary>
/// A predicate over the key-context path (root first) of the focused element (GPUI: KeyBindingContextPredicate).
/// Grammar (lowest to highest precedence): <c>a &gt; b</c> (b inside a), <c>a || b</c>, <c>a &amp;&amp; b</c>,
/// <c>k == v</c> / <c>k != v</c>, <c>!a</c>, identifiers and parentheses.
/// </summary>
public abstract record KeyBindingContextPredicate
{
    /// <summary>Matches a context that has the identifier.</summary>
    public sealed record Identifier(string Name) : KeyBindingContextPredicate { /** <summary>The predicate in keymap syntax.</summary> */ public override string ToString() => Name; }
    /// <summary>Matches when key has this value ("mode == full").</summary>
    public sealed record Equal(string Key, string Value) : KeyBindingContextPredicate { /** <summary>The predicate in keymap syntax.</summary> */ public override string ToString() => $"{Key} == {Value}"; }
    /// <summary>Matches when key is missing or has another value.</summary>
    public sealed record NotEqual(string Key, string Value) : KeyBindingContextPredicate { /** <summary>The predicate in keymap syntax.</summary> */ public override string ToString() => $"{Key} != {Value}"; }
    /// <summary>Matches when Child matches at some level below a level where Parent matches ("Workspace > Editor").</summary>
    public sealed record Descendant(KeyBindingContextPredicate Parent, KeyBindingContextPredicate Child) : KeyBindingContextPredicate { /** <summary>The predicate in keymap syntax.</summary> */ public override string ToString() => $"{WrapOp(Parent)} > {WrapOp(Child)}"; }
    /// <summary>Negation ("!Editor").</summary>
    public sealed record Not(KeyBindingContextPredicate Inner) : KeyBindingContextPredicate { /** <summary>The predicate in keymap syntax.</summary> */ public override string ToString() => Inner is Identifier ? $"!{Inner}" : $"!({Inner})"; }
    /// <summary>Both sides match ("a &amp;&amp; b").</summary>
    public sealed record And(KeyBindingContextPredicate Left, KeyBindingContextPredicate Right) : KeyBindingContextPredicate { /** <summary>The predicate in keymap syntax.</summary> */ public override string ToString() => $"{Wrap(Left, this)} && {Wrap(Right, this)}"; }
    /// <summary>Either side matches ("a || b").</summary>
    public sealed record Or(KeyBindingContextPredicate Left, KeyBindingContextPredicate Right) : KeyBindingContextPredicate { /** <summary>The predicate in keymap syntax.</summary> */ public override string ToString() => $"{Wrap(Left, this)} || {Wrap(Right, this)}"; }

    static string Wrap(KeyBindingContextPredicate p, KeyBindingContextPredicate parent) =>
        (p is Or && parent is And) || (p is And && parent is Or) || p is Descendant ? $"({p})" : p.ToString()!;

    static string WrapOp(KeyBindingContextPredicate p) => p is And or Or or Descendant ? $"({p})" : p.ToString()!;

    /// <summary>Parses a predicate. Throws FormatException on invalid input, including a predicate of more than 256 terms
    /// (identifiers, negations and parenthesized groups).</summary>
    public static KeyBindingContextPredicate Parse(string source) => KeymapSyntax.ParsePredicate<KeyBindingContextPredicate, Builder>(source, default);

    readonly struct Builder : IPredicateBuilder<KeyBindingContextPredicate>
    {
        public KeyBindingContextPredicate Identifier(string name) => new Identifier(name);
        public KeyBindingContextPredicate Equal(string key, string value) => new Equal(key, value);
        public KeyBindingContextPredicate NotEqual(string key, string value) => new NotEqual(key, value);
        public KeyBindingContextPredicate Descendant(KeyBindingContextPredicate parent, KeyBindingContextPredicate child) => new Descendant(parent, child);
        public KeyBindingContextPredicate Not(KeyBindingContextPredicate inner) => new Not(inner);
        public KeyBindingContextPredicate And(KeyBindingContextPredicate left, KeyBindingContextPredicate right) => new And(left, right);
        public KeyBindingContextPredicate Or(KeyBindingContextPredicate left, KeyBindingContextPredicate right) => new Or(left, right);
    }

    /// <summary>
    /// True when this predicate holds wherever other holds, judged by structure (GPUI: is_superset): equal predicates, either side of an
    /// Or here, the child of a Descendant there, or either side of an And there. Used to decide whether a NoAction/Unbind with this
    /// context hides a binding with the other context from <see cref="Keymap.BindingsForAction"/>.
    /// </summary>
    public bool IsSuperset(KeyBindingContextPredicate other)
    {
        if (Equals(other)) return true;
        if (this is Or or) return or.Left.IsSuperset(other) || or.Right.IsSuperset(other);
        return other switch
        {
            Descendant d => IsSuperset(d.Child),
            And a => IsSuperset(a.Left) || IsSuperset(a.Right),
            _ => false,
        };
    }

    /// <summary>True when the predicate holds for the context path (root first, focused element last).</summary>
    public bool Eval(IReadOnlyList<KeyContext> contexts)
    {
        Negations negations = default;
        return EvalOn(contexts, 0, contexts.Count, contexts, ref negations);
    }

    /// <summary>
    /// The deepest prefix length d (1..n) of the context path for which the predicate holds, or null. Used for binding precedence:
    /// a binding matching deeper in the tree wins over one matching closer to the root.
    /// </summary>
    public int? DepthOf(IReadOnlyList<KeyContext> contexts)
    {
        Negations negations = default; // shared: a negation's value depends only on the whole path
        for (int d = contexts.Count; d >= 1; d--)
            if (EvalOn(contexts, 0, d, contexts, ref negations)) return d;
        return null;
    }

    // The value of each Not already evaluated against the whole path (by reference). The first is held inline, so a predicate with
    // one negation ("Editor && !menu", evaluated per binding per keystroke) allocates nothing; nested ones share a dictionary.
    struct Negations
    {
        Not? _first;
        bool _firstHolds;
        Dictionary<Not, bool>? _more;

        public readonly bool TryGet(Not not, out bool holds)
        {
            if (ReferenceEquals(_first, not)) { holds = _firstHolds; return true; }
            holds = false;
            return _more is not null && _more.TryGetValue(not, out holds);
        }

        public void Set(Not not, bool holds)
        {
            if (_first is null) (_first, _firstHolds) = (not, holds);
            else (_more ??= new(ReferenceEqualityComparer.Instance))[not] = holds;
        }
    }

    // Evaluates against contexts[start..end) (the "current" element is end-1).
    bool EvalOn(IReadOnlyList<KeyContext> ctx, int start, int end, IReadOnlyList<KeyContext> all, ref Negations negations)
    {
        if (end <= start) return false;
        var last = ctx[end - 1];
        switch (this)
        {
            case Identifier id: return last.Contains(id.Name);
            case Equal eq: return last.Get(eq.Key) is { } value && value == eq.Value; // a null Value (public record) matches nothing
            case NotEqual ne: { var v = last.Get(ne.Key); return v is null || v != ne.Value; }
            case Not not:
            {
                // "!x" holds when x holds at no level of the whole path (an ancestor match also negates). That depends only on all,
                // so each negation is evaluated once per path; nested ones would otherwise cost path length ^ nesting.
                if (negations.TryGet(not, out bool known)) return known;
                bool holds = true;
                for (int i = 1; i <= all.Count && holds; i++) holds = !not.Inner.EvalOn(all, 0, i, all, ref negations);
                negations.Set(not, holds);
                return holds;
            }
            case Descendant d:
                for (int i = start; i < end - 1; i++)
                    if (d.Parent.EvalOn(ctx, start, i + 1, all, ref negations) && d.Child.EvalOnSuffix(ctx, i + 1, end))
                        return true;
                return false;
            case And a: return a.Left.EvalOn(ctx, start, end, all, ref negations) && a.Right.EvalOn(ctx, start, end, all, ref negations);
            case Or o: return o.Left.EvalOn(ctx, start, end, all, ref negations) || o.Right.EvalOn(ctx, start, end, all, ref negations);
            default: return false;
        }
    }

    bool EvalOnSuffix(IReadOnlyList<KeyContext> ctx, int start, int end)
    {
        var suffix = new List<KeyContext>(end - start);
        for (int i = start; i < end; i++) suffix.Add(ctx[i]);
        Negations negations = default; // a new path: negations are evaluated afresh against it
        return EvalOn(suffix, 0, suffix.Count, suffix, ref negations);
    }
}
