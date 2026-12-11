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
        int i = 0;
        void SkipWs() { while (i < source.Length && char.IsWhiteSpace(source[i])) i++; }
        string Ident()
        {
            int s = i;
            while (i < source.Length && KeyBindingContextPredicate.IsIdentChar(source[i])) i++;
            return source[s..i];
        }
        SkipWs();
        while (i < source.Length)
        {
            var key = Ident();
            if (key.Length == 0) throw new FormatException($"invalid key context '{source}' at {i}");
            SkipWs();
            if (i < source.Length && source[i] == '=')
            {
                i++; SkipWs();
                var value = Ident();
                SkipWs();
                ctx.Set(key, value);
            }
            else ctx.Add(key);
        }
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

    const int PrecChild = 1, PrecOr = 2, PrecAnd = 3, PrecEq = 4, PrecNot = 5;

    internal static bool IsIdentChar(char c) => char.IsLetterOrDigit(c) || c == '_' || c == '-';

    // Parsing, evaluating and printing recurse once per level; this keeps any predicate far from the end of a 1 MB thread stack
    // (a chain of 2,000 to 4,000 terms or 1,000 to 2,000 nested ones overflowed it).
    internal const int MaxTerms = 256;

    /// <summary>Parses a predicate. Throws FormatException on invalid input, including a predicate of more than 256 terms
    /// (identifiers, negations and parenthesized groups).</summary>
    public static KeyBindingContextPredicate Parse(string source)
    {
        var p = new Parser(source);
        p.SkipWs();
        var result = p.Expr(0); // Expr stops after skipping whitespace
        if (!p.AtEnd) throw new FormatException($"unexpected character '{source[p.Pos]}' in context predicate '{source}'");
        return result;
    }

    sealed class Parser(string s)
    {
        public int Pos;
        int _terms;
        public bool AtEnd => Pos >= s.Length;
        public void SkipWs() { while (Pos < s.Length && char.IsWhiteSpace(s[Pos])) Pos++; }
        bool StartsWith(string op) => string.CompareOrdinal(s, Pos, op, 0, op.Length) == 0;

        public KeyBindingContextPredicate Expr(int minPrec)
        {
            var left = Primary();
            while (true)
            {
                SkipWs();
                if (AtEnd) break;
                (string op, int prec)? found = null;
                foreach (var cand in new[] { (">", PrecChild), ("&&", PrecAnd), ("||", PrecOr), ("==", PrecEq), ("!=", PrecEq) })
                    if (StartsWith(cand.Item1) && cand.Item2 >= minPrec) { found = cand; break; }
                if (found is not { } f) break;
                Pos += f.op.Length; SkipWs();
                // The right side of == / != is a bare identifier (a value), never a sub-expression.
                var right = f.prec == PrecEq ? BareIdentifier() : Expr(f.prec + 1);
                left = f.op switch
                {
                    ">" => new Descendant(left, right),
                    "&&" => new And(left, right),
                    "||" => new Or(left, right),
                    "==" => left is Identifier l && right is Identifier r ? new Equal(l.Name, r.Name) : throw new FormatException($"the left side of == in context predicate '{s}' is not a key name"),
                    _ => left is Identifier l2 && right is Identifier r2 ? new NotEqual(l2.Name, r2.Name) : throw new FormatException($"the left side of != in context predicate '{s}' is not a key name"),
                };
            }
            return left;
        }

        Identifier BareIdentifier()
        {
            int start = Pos;
            while (Pos < s.Length && IsIdentChar(s[Pos])) Pos++;
            if (Pos == start) throw new FormatException($"expected a value after == or != at position {start} in context predicate '{s}'");
            return new Identifier(s[start..Pos]);
        }

        // Every caller of Expr skips whitespace first, and Expr returns only after skipping it.
        KeyBindingContextPredicate Primary()
        {
            if (++_terms > MaxTerms) throw new FormatException($"context predicate '{s}' has more than {MaxTerms} terms");
            if (AtEnd) throw new FormatException($"unexpected end of context predicate '{s}'");
            char c = s[Pos];
            if (c == '(')
            {
                Pos++; SkipWs();
                var inner = Expr(0);
                if (AtEnd || s[Pos] != ')') throw new FormatException($"expected ')' in context predicate '{s}'");
                Pos++;
                return inner;
            }
            if (c == '!' && !(Pos + 1 < s.Length && s[Pos + 1] == '='))
            {
                Pos++; SkipWs();
                return new Not(Expr(PrecNot));
            }
            if (IsIdentChar(c))
            {
                int start = Pos;
                while (Pos < s.Length && IsIdentChar(s[Pos])) Pos++;
                return new Identifier(s[start..Pos]);
            }
            throw new FormatException($"unexpected character '{c}' in context predicate '{s}'");
        }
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
        Dictionary<Not, bool>? negations = null;
        return EvalOn(contexts, 0, contexts.Count, contexts, ref negations);
    }

    /// <summary>
    /// The deepest prefix length d (1..n) of the context path for which the predicate holds, or null. Used for binding precedence:
    /// a binding matching deeper in the tree wins over one matching closer to the root.
    /// </summary>
    public int? DepthOf(IReadOnlyList<KeyContext> contexts)
    {
        Dictionary<Not, bool>? negations = null; // shared: a negation's value depends only on the whole path
        for (int d = contexts.Count; d >= 1; d--)
            if (EvalOn(contexts, 0, d, contexts, ref negations)) return d;
        return null;
    }

    // Evaluates against contexts[start..end) (the "current" element is end-1). negations holds the value of each Not already
    // evaluated against all (by reference).
    bool EvalOn(IReadOnlyList<KeyContext> ctx, int start, int end, IReadOnlyList<KeyContext> all, ref Dictionary<Not, bool>? negations)
    {
        if (end <= start) return false;
        var last = ctx[end - 1];
        switch (this)
        {
            case Identifier id: return last.Contains(id.Name);
            case Equal eq: return last.Get(eq.Key) == eq.Value; // the value is never null
            case NotEqual ne: { var v = last.Get(ne.Key); return v is null || v != ne.Value; }
            case Not not:
            {
                // "!x" holds when x holds at no level of the whole path (an ancestor match also negates). That depends only on all,
                // so each negation is evaluated once per path; nested ones would otherwise cost path length ^ nesting.
                if (negations is not null && negations.TryGetValue(not, out bool known)) return known;
                bool holds = true;
                for (int i = 1; i <= all.Count && holds; i++) holds = !not.Inner.EvalOn(all, 0, i, all, ref negations);
                (negations ??= new(ReferenceEqualityComparer.Instance))[not] = holds;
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
        Dictionary<Not, bool>? negations = null; // a new path: negations are evaluated afresh against it
        return EvalOn(suffix, 0, suffix.Count, suffix, ref negations);
    }
}
