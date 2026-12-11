// Keystroke, key-context and context-predicate syntax, without the runtime types. Keystroke.Parse, KeyBinding, KeyContext and
// KeyBindingContextPredicate parse through this file, and Gpx.Analyzers compiles the same file (linked source) to check constant
// arguments (GPX0101, GPX0102), so the analyzer accepts exactly what the runtime accepts. Keep it netstandard2.0-clean: no spans,
// ranges, Rune or other newer BCL APIs, or the analyzer build fails.
namespace Gpx;

/// <summary>The result of <see cref="KeymapSyntax.ParseKeystroke"/>: the modifiers and key, or the reason the text is invalid.</summary>
internal readonly struct KeystrokeSyntax
{
    public KeystrokeSyntax(bool control, bool alt, bool shift, bool platform, bool function, string key)
    {
        Control = control; Alt = alt; Shift = shift; Platform = platform; Function = function; Key = key;
    }

    public KeystrokeSyntax(string error, int tokenStart = -1, int tokenLength = 0, bool unknownModifier = false)
    {
        Error = error; TokenStart = tokenStart; TokenLength = tokenLength; UnknownModifier = unknownModifier;
    }

    public bool Control { get; }
    public bool Alt { get; }
    public bool Shift { get; }
    public bool Platform { get; }
    public bool Function { get; }
    /// <summary>The key name or character; null when <see cref="Error"/> is set.</summary>
    public string? Key { get; }
    /// <summary>Why the text is invalid (the reason part of the FormatException message), or null.</summary>
    public string? Error { get; }
    /// <summary>For a bad modifier: where the token starts in the source (else -1), and its length.</summary>
    public int TokenStart { get; }
    public int TokenLength { get; }
    /// <summary>The bad modifier is not a modifier name at all (as opposed to a repeated one).</summary>
    public bool UnknownModifier { get; }
}

/// <summary>Builds a predicate tree from <see cref="KeymapSyntax.ParsePredicate{T, TBuilder}"/>.</summary>
internal interface IPredicateBuilder<T>
{
    T Identifier(string name);
    T Equal(string key, string value);
    T NotEqual(string key, string value);
    T Descendant(T parent, T child);
    T Not(T inner);
    T And(T left, T right);
    T Or(T left, T right);
}

/// <summary>Receives the entries of a key context from <see cref="KeymapSyntax.ParseKeyContext{TSink}"/>.</summary>
internal interface IKeyContextSink
{
    void Add(string identifier);
    void Set(string key, string value);
}

internal static class KeymapSyntax
{
    /// <summary>Every modifier spelling the keystroke parser accepts (lowercase). The analyzer's typo fix picks from these.</summary>
    public static readonly string[] ModifierNames =
        ["ctrl", "control", "alt", "option", "shift", "cmd", "super", "win", "platform", "fn", "secondary"];

    /// <summary>The reason for an empty <see cref="SplitSequence"/> in a binding.</summary>
    public const string EmptySequence = "empty keystroke sequence";

    static readonly char[] s_sequenceSeparator = [' '];

    /// <summary>The keystrokes of a binding sequence ("cmd-k left"): space-separated, empty parts dropped.</summary>
    public static string[] SplitSequence(string keystrokes) => keystrokes.Split(s_sequenceSeparator, StringSplitOptions.RemoveEmptyEntries);

    /// <summary>A binding's context: null (global binding) when blank, else the predicate text.</summary>
    public static string? BindingContext(string? context) => string.IsNullOrWhiteSpace(context) ? null : context;

    /// <summary>Parses one keystroke ("cmd-shift-z", "enter", "unknown-42"). "secondary-" is the platform key when
    /// <paramref name="secondaryIsPlatform"/>, else control; whether the text is valid does not depend on it.</summary>
    public static KeystrokeSyntax ParseKeystroke(string source, bool secondaryIsPlatform)
    {
        int keyStart = source == "-" || source.EndsWith("--", StringComparison.Ordinal)
            ? source.Length - 1
            : source.LastIndexOf('-') + 1;
        const string unknownPrefix = "unknown-";
        int unknownStart = keyStart - unknownPrefix.Length;
        bool unknownKey = unknownStart >= 0 && keyStart < source.Length &&
            (unknownStart == 0 || source[unknownStart - 1] == '-') &&
            string.Compare(source, unknownStart, unknownPrefix, 0, unknownPrefix.Length, StringComparison.OrdinalIgnoreCase) == 0 &&
            AllAsciiDigits(source, keyStart);
        if (unknownKey) keyStart = unknownStart;

        bool ctrl = false, alt = false, shift = false, cmd = false, fn = false, secondary = false;
        for (int start = 0; start < keyStart;)
        {
            int end = source.IndexOf('-', start);
            bool repeated;
            switch (source.Substring(start, end - start).ToLowerInvariant())
            {
                case "ctrl" or "control": repeated = ctrl; ctrl = true; break;
                case "alt" or "option": repeated = alt; alt = true; break;
                case "shift": repeated = shift; shift = true; break;
                case "cmd" or "super" or "win" or "platform": repeated = cmd; cmd = true; break;
                case "fn": repeated = fn; fn = true; break;
                case "secondary": repeated = secondary; secondary = true; break;
                default: return BadModifier(source, start, end, unknown: true);
            }
            if (repeated) return BadModifier(source, start, end, unknown: false);
            start = end + 1;
        }

        string key = source.Substring(keyStart);
        if (key.Length == 0) return new KeystrokeSyntax("missing key");
        bool control = ctrl || (secondary && !secondaryIsPlatform), platform = cmd || (secondary && secondaryIsPlatform);
        if (secondary && (ctrl || cmd)) return new KeystrokeSyntax(SecondaryConflict);
        // One printable character (a single UTF-16 unit or one surrogate pair) is a character key.
        bool oneScalar = key.Length == 1 ? !char.IsSurrogate(key[0]) : key.Length == 2 && char.IsSurrogatePair(key[0], key[1]);
        if (oneScalar && !char.IsWhiteSpace(key[0]) && !char.IsControl(key[0]))
        {
            bool any = control || alt || shift || platform || fn;
            return new KeystrokeSyntax(control, alt, shift, platform, fn,
                any && key.Length == 1 && key[0] >= 'A' && key[0] <= 'Z' ? key.ToLowerInvariant() : key);
        }

        string name = key.ToLowerInvariant();
        if ((secondary && name is "ctrl" or "control" or "cmd" or "super" or "win" or "platform") ||
            ((ctrl || cmd) && name == "secondary"))
            return new KeystrokeSyntax(SecondaryConflict);
        // "secondary-secondary" names one modifier twice, the second time as the key. Upstream (keystroke.rs parse_internal at
        // 7c643f45) ORs a repeated modifier and, when every component is a modifier, makes it the key with the modifier cleared, so
        // the stroke equals "secondary" alone. Gpx keeps a lone "secondary" as the key name, so this is the key with no secondary
        // modifier. Before, it was ctrl (or cmd) + "secondary", whose text "ctrl-secondary" does not parse.
        if (secondary && name == "secondary")
        {
            if (secondaryIsPlatform) platform = false;
            else control = false;
        }
        if (unknownKey || name is "enter" or "tab" or "escape" or "backspace" or "delete" or "space" or "left" or "right" or
            "up" or "down" or "home" or "end" or "pageup" or "pagedown" or "insert" or "menu" or
            "shift" or "control" or "ctrl" or "alt" or "platform" or "cmd" or "function" or "fn" or "secondary" ||
            IsFunctionKey(name))
            return new KeystrokeSyntax(control, alt, shift, platform, fn, name);

        return new KeystrokeSyntax($"unknown key '{key}'");
    }

    const string SecondaryConflict = "'secondary' cannot be combined with 'ctrl' or 'cmd'";

    static KeystrokeSyntax BadModifier(string source, int start, int end, bool unknown) =>
        new($"unknown or repeated modifier '{source.Substring(start, end - start)}'", start, end - start, unknown);

    static bool AllAsciiDigits(string s, int start)
    {
        for (int i = start; i < s.Length; i++) if (s[i] < '0' || s[i] > '9') return false;
        return true;
    }

    // f1..f35.
    static bool IsFunctionKey(string name) => name.Length is 2 or 3 && name[0] == 'f' && (name.Length == 2
        ? name[1] >= '1' && name[1] <= '9'
        : ((name[1] is '1' or '2') && name[2] >= '0' && name[2] <= '9') || (name[1] == '3' && name[2] >= '0' && name[2] <= '5'));

    /// <summary>A character of a key-context identifier or value.</summary>
    public static bool IsIdentChar(char c) => char.IsLetterOrDigit(c) || c == '_' || c == '-';

    /// <summary>Parses whitespace-separated identifiers and key=value pairs ("Editor mode = full") into <paramref name="sink"/>.</summary>
    /// <exception cref="FormatException">An entry does not start with an identifier.</exception>
    public static void ParseKeyContext<TSink>(string source, ref TSink sink) where TSink : IKeyContextSink
    {
        int i = 0;
        SkipWs(source, ref i);
        while (i < source.Length)
        {
            var key = Ident(source, ref i);
            if (key.Length == 0) throw new FormatException($"invalid key context '{source}' at {i}");
            SkipWs(source, ref i);
            if (i < source.Length && source[i] == '=')
            {
                i++; SkipWs(source, ref i);
                var value = Ident(source, ref i);
                SkipWs(source, ref i);
                sink.Set(key, value);
            }
            else sink.Add(key);
        }
    }

    static void SkipWs(string s, ref int i) { while (i < s.Length && char.IsWhiteSpace(s[i])) i++; }

    static string Ident(string s, ref int i)
    {
        int start = i;
        while (i < s.Length && IsIdentChar(s[i])) i++;
        return s.Substring(start, i - start);
    }

    /// <summary>Parses a context predicate. Grammar (lowest to highest precedence): <c>a &gt; b</c>, <c>a || b</c>, <c>a &amp;&amp; b</c>,
    /// <c>k == v</c> / <c>k != v</c>, <c>!a</c>, identifiers and parentheses.</summary>
    /// <exception cref="FormatException">The predicate is invalid, including one of more than 256 terms (identifiers, negations and
    /// parenthesized groups).</exception>
    public static T ParsePredicate<T, TBuilder>(string source, TBuilder builder) where TBuilder : IPredicateBuilder<T>
    {
        var p = new PredicateParser<T, TBuilder>(source, builder);
        p.SkipWs();
        var result = p.Expr(0, out _); // Expr stops after skipping whitespace
        if (!p.AtEnd) throw new FormatException($"unexpected character '{source[p.Pos]}' in context predicate '{source}'");
        return result;
    }

    // Parsing, evaluating and printing recurse once per level; this keeps any predicate far from the end of a 1 MB thread stack
    // (a chain of 2,000 to 4,000 terms or 1,000 to 2,000 nested ones overflowed it).
    internal const int MaxTerms = 256;

    const int PrecChild = 1, PrecOr = 2, PrecAnd = 3, PrecEq = 4, PrecNot = 5;

    static readonly (string Op, int Prec)[] s_operators = [(">", PrecChild), ("&&", PrecAnd), ("||", PrecOr), ("==", PrecEq), ("!=", PrecEq)];

    sealed class PredicateParser<T, TBuilder>(string s, TBuilder b) where TBuilder : IPredicateBuilder<T>
    {
        public int Pos;
        int _terms;
        public bool AtEnd => Pos >= s.Length;
        public void SkipWs() { while (Pos < s.Length && char.IsWhiteSpace(s[Pos])) Pos++; }
        bool StartsWith(string op) => string.CompareOrdinal(s, Pos, op, 0, op.Length) == 0;

        /// <summary>Parses an expression of at least <paramref name="minPrec"/>; <paramref name="identifier"/> is its name when it is a
        /// bare identifier (possibly parenthesized), the only valid left side of == and !=.</summary>
        public T Expr(int minPrec, out string? identifier)
        {
            var left = Primary(out identifier);
            while (true)
            {
                SkipWs();
                if (AtEnd) break;
                (string Op, int Prec)? found = null;
                foreach (var cand in s_operators)
                    if (StartsWith(cand.Op) && cand.Prec >= minPrec) { found = cand; break; }
                if (found is not { } f) break;
                Pos += f.Op.Length; SkipWs();
                if (f.Prec == PrecEq)
                {
                    // The right side of == / != is a bare identifier (a value), never a sub-expression.
                    string value = BareIdentifier();
                    if (identifier is null) throw new FormatException($"the left side of {f.Op} in context predicate '{s}' is not a key name");
                    left = f.Op == "==" ? b.Equal(identifier, value) : b.NotEqual(identifier, value);
                }
                else
                {
                    var right = Expr(f.Prec + 1, out _);
                    left = f.Op == ">" ? b.Descendant(left, right) : f.Op == "&&" ? b.And(left, right) : b.Or(left, right);
                }
                identifier = null;
            }
            return left;
        }

        string BareIdentifier()
        {
            int start = Pos;
            while (Pos < s.Length && IsIdentChar(s[Pos])) Pos++;
            if (Pos == start) throw new FormatException($"expected a value after == or != at position {start} in context predicate '{s}'");
            return s.Substring(start, Pos - start);
        }

        // Every caller of Expr skips whitespace first, and Expr returns only after skipping it.
        T Primary(out string? identifier)
        {
            identifier = null;
            if (++_terms > MaxTerms) throw new FormatException($"context predicate '{s}' has more than {MaxTerms} terms");
            if (AtEnd) throw new FormatException($"unexpected end of context predicate '{s}'");
            char c = s[Pos];
            if (c == '(')
            {
                Pos++; SkipWs();
                var inner = Expr(0, out identifier);
                if (AtEnd || s[Pos] != ')') throw new FormatException($"expected ')' in context predicate '{s}'");
                Pos++;
                return inner;
            }
            if (c == '!' && !(Pos + 1 < s.Length && s[Pos + 1] == '='))
            {
                Pos++; SkipWs();
                return b.Not(Expr(PrecNot, out _));
            }
            if (IsIdentChar(c))
            {
                int start = Pos;
                while (Pos < s.Length && IsIdentChar(s[Pos])) Pos++;
                identifier = s.Substring(start, Pos - start);
                return b.Identifier(identifier);
            }
            throw new FormatException($"unexpected character '{c}' in context predicate '{s}'");
        }
    }
}
