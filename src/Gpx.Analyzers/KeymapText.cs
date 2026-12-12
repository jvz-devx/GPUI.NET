using Microsoft.CodeAnalysis.CSharp;

namespace Gpx.Analyzers;

/// <summary>What a string parameter of a keymap API holds, and so which parser checks it.</summary>
internal enum KeymapTextKind
{
    /// <summary>One keystroke (<c>Keystroke.Parse</c>).</summary>
    Keystroke,
    /// <summary>A space-separated keystroke sequence (<c>KeyBinding</c>'s keystrokes).</summary>
    Sequence,
    /// <summary>A binding's context: blank means none, anything else is a predicate (<c>KeyBinding</c>'s context).</summary>
    BindingContext,
    /// <summary>A context predicate (<c>KeyBindingContextPredicate.Parse</c>).</summary>
    Predicate,
    /// <summary>A key context (<c>KeyContext.Parse</c>, its constructor and string conversion, <c>.KeyContext("...")</c>).</summary>
    KeyContext,
}

/// <summary>The Gpx members whose string arguments are keymap text, resolved once per compilation (GPX0101, GPX0102), and the checks
/// that run that text through <see cref="KeymapSyntax"/>, the parser Gpx itself compiles.</summary>
internal sealed class KeymapText
{
    /// <summary>Predicates longer than this are not checked: the recursive-descent parser recurses once per nesting level, and the
    /// analyzer must not overflow the compiler's stack on a pathological constant.</summary>
    const int MaxPredicateLength = 1024;

    readonly Dictionary<IMethodSymbol, ImmutableArray<(int Ordinal, KeymapTextKind Kind)>> _methods;

    KeymapText(Dictionary<IMethodSymbol, ImmutableArray<(int, KeymapTextKind)>> methods, IMethodSymbol? keyContextConversion)
    {
        _methods = methods;
        KeyContextConversion = keyContextConversion;
    }

    /// <summary><c>KeyContext.op_Implicit(string)</c>.</summary>
    public IMethodSymbol? KeyContextConversion { get; }

    static readonly CompilationCache<KeymapText> s_cache = new(Create);

    public static void Register(AnalysisContext context, bool keystrokes) =>
        context.OnCompilation(s_cache.Get, (start, apis) =>
        {
            start.RegisterOperationAction(operation =>
            {
                var (method, arguments) = Call(operation.Operation);
                if (method is null || !apis._methods.TryGetValue(method.OriginalDefinition, out var roles)) return;
                List<(string, IOperation)>? constants = null;
                foreach (var argument in arguments)
                {
                    if (argument.ArgumentKind == ArgumentKind.DefaultValue || argument.Parameter is null) continue;
                    foreach (var (ordinal, kind) in roles)
                        if (argument.Parameter.Ordinal == ordinal && keystrokes == (kind is KeymapTextKind.Keystroke or KeymapTextKind.Sequence))
                            Report(operation, argument.Value, kind, keystrokes && SecondaryIsPlatform(arguments), constants ??= []);
                }
            }, OperationKind.Invocation, OperationKind.ObjectCreation);

            if (!keystrokes && apis.KeyContextConversion is { } conversion)
                start.RegisterOperationAction(operation =>
                {
                    var op = (IConversionOperation)operation.Operation;
                    if (SymbolEqualityComparer.Default.Equals(op.OperatorMethod, conversion))
                        Report(operation, op.Operand, KeymapTextKind.KeyContext, false, []);
                }, OperationKind.Conversion);
        });

    static KeymapText? Create(Compilation compilation)
    {
        if (GpxSymbols.TryCreate(compilation) is not { } gpx) return null;
        var methods = new Dictionary<IMethodSymbol, ImmutableArray<(int, KeymapTextKind)>>(SymbolEqualityComparer.Default);
        IMethodSymbol? conversion = null;
        void Add(INamedTypeSymbol? type, Func<IMethodSymbol, bool> match, Func<IParameterSymbol, KeymapTextKind?> kind)
        {
            if (type is null) return;
            foreach (var member in type.GetMembers())
                if (member is IMethodSymbol method && match(method))
                {
                    var roles = method.Parameters.Where(p => p.Type.SpecialType == SpecialType.System_String)
                        .Select(p => (p.Ordinal, Kind: kind(p))).Where(r => r.Kind is not null).Select(r => (r.Ordinal, r.Kind!.Value)).ToImmutableArray();
                    if (!roles.IsEmpty) methods[method] = roles;
                }
        }
        Add(gpx.Keystroke, m => m.IsStatic && m.Name == "Parse", _ => KeymapTextKind.Keystroke);
        Add(gpx.KeyBinding, m => m.MethodKind == MethodKind.Constructor,
            p => p.Ordinal == 0 ? KeymapTextKind.Sequence : KeymapTextKind.BindingContext);
        Add(gpx.KeyBindingContextPredicate, m => m.IsStatic && m.Name == "Parse", _ => KeymapTextKind.Predicate);
        var keyContext = gpx.KeyContext;
        Add(keyContext, m => (m.IsStatic && m.Name == "Parse") || m.MethodKind == MethodKind.Constructor, _ => KeymapTextKind.KeyContext);
        // .KeyContext(string) on elements; the KeyContext-typed overload goes through the string conversion instead.
        Add(compilation.GetTypeByMetadataName("Gpx.InteractiveElementExtensions"), m => m.Name == "KeyContext", _ => KeymapTextKind.KeyContext);
        if (keyContext is not null)
            foreach (var member in keyContext.GetMembers(WellKnownMemberNames.ImplicitConversionName))
                if (member is IMethodSymbol { Parameters.Length: 1 } op && op.Parameters[0].Type.SpecialType == SpecialType.System_String) conversion = op;
        return methods.Count == 0 && conversion is null ? null : new KeymapText(methods, conversion);
    }

    /// <summary>The called method and arguments of an invocation or object creation.</summary>
    public static (IMethodSymbol? Method, ImmutableArray<IArgumentOperation> Arguments) Call(IOperation operation) => operation switch
    {
        IInvocationOperation call => (call.TargetMethod, call.Arguments),
        IObjectCreationOperation creation => (creation.Constructor, creation.Arguments),
        _ => (null, ImmutableArray<IArgumentOperation>.Empty),
    };

    static void Report(OperationAnalysisContext context, IOperation argument, KeymapTextKind kind, bool secondaryIsPlatform,
        List<(string, IOperation)> constants)
    {
        constants.Clear();
        Constants(argument, constants);
        foreach (var (text, value) in constants)
        {
            if (Check(text, kind, secondaryIsPlatform, out string? fixedText) is not { } reason) continue;
            if (kind is KeymapTextKind.Keystroke or KeymapTextKind.Sequence)
            {
                var properties = fixedText is not null && IsStringLiteral(value)
                    ? ImmutableDictionary<string, string?>.Empty.Add(KeystrokeAnalyzer.FixedTextProperty, fixedText)
                    : ImmutableDictionary<string, string?>.Empty;
                context.ReportDiagnostic(Diagnostic.Create(GpxRules.InvalidKeystroke, value.Syntax.GetLocation(), properties, Show(text), reason));
            }
            else
                context.ReportDiagnostic(Diagnostic.Create(GpxRules.InvalidKeyContext, value.Syntax.GetLocation(),
                    kind == KeymapTextKind.KeyContext ? "Key context" : "Context predicate", Show(text), reason));
        }
    }

    /// <summary>The constant strings <paramref name="value"/> can evaluate to, each with the operation to report on: the constant itself,
    /// or the constant branches of <c>?:</c> and <c>??</c>.</summary>
    public static void Constants(IOperation value, List<(string Text, IOperation Operation)> into)
    {
        if (value.ConstantValue.HasValue)
        {
            if (value.ConstantValue.Value is string text) into.Add((text, value));
            return;
        }
        switch (value)
        {
            case IConversionOperation { OperatorMethod: null } conversion:
                Constants(conversion.Operand, into);
                break;
            case IConditionalOperation { WhenFalse: { } whenFalse } conditional:
                Constants(conditional.WhenTrue, into);
                Constants(whenFalse, into);
                break;
            case ICoalesceOperation coalesce:
                Constants(coalesce.WhenNull, into);
                break;
        }
    }

    /// <summary>The value of the <c>secondaryIsPlatform</c> argument when it is a constant. Whether text parses does not depend on it
    /// (the differential tests check both values); it only picks the modifier "secondary" stands for.</summary>
    public static bool SecondaryIsPlatform(ImmutableArray<IArgumentOperation> arguments)
    {
        foreach (var argument in arguments)
            if (argument.Parameter?.Type.SpecialType == SpecialType.System_Boolean && argument.Value.ConstantValue is { HasValue: true, Value: true })
                return true;
        return false;
    }

    /// <summary>Why <paramref name="text"/> does not parse as <paramref name="kind"/>, or null when it does (or when it is too long to
    /// check). For keystroke text, <paramref name="fixedText"/> is the text with an unknown modifier replaced by the one modifier name
    /// within edit distance 2, when that makes the whole text parse.</summary>
    public static string? Check(string text, KeymapTextKind kind, bool secondaryIsPlatform, out string? fixedText)
    {
        fixedText = null;
        switch (kind)
        {
            case KeymapTextKind.Keystroke:
            {
                var parsed = KeymapSyntax.ParseKeystroke(text, secondaryIsPlatform);
                if (parsed.Error is null) return null;
                fixedText = FixModifier(text, 0, parsed, secondaryIsPlatform, kind);
                return parsed.Error;
            }
            case KeymapTextKind.Sequence:
            {
                var parts = KeymapSyntax.SplitSequence(text);
                if (parts.Length == 0) return KeymapSyntax.EmptySequence;
                int position = 0;
                foreach (string part in parts)
                {
                    position = text.IndexOf(part, position, StringComparison.Ordinal);
                    var parsed = KeymapSyntax.ParseKeystroke(part, secondaryIsPlatform);
                    if (parsed.Error is not null)
                    {
                        fixedText = FixModifier(text, position, parsed, secondaryIsPlatform, kind);
                        return $"'{part}': {parsed.Error}";
                    }
                    position += part.Length;
                }
                return null;
            }
            case KeymapTextKind.BindingContext:
                return KeymapSyntax.BindingContext(text) is { } context ? CheckPredicate(context) : null;
            case KeymapTextKind.Predicate:
                return CheckPredicate(text);
            default:
                try
                {
                    var sink = new NoSink();
                    KeymapSyntax.ParseKeyContext(text, ref sink);
                    return null;
                }
                catch (FormatException e) { return e.Message; }
        }
    }

    static string? CheckPredicate(string text)
    {
        if (text.Length > MaxPredicateLength) return null;
        try
        {
            KeymapSyntax.ParsePredicate<bool, NoBuilder>(text, default);
            return null;
        }
        catch (FormatException e) { return e.Message; }
    }

    /// <summary>The whole text with the unknown modifier of the keystroke at <paramref name="partStart"/> replaced, when exactly one
    /// modifier name is closest to it (distance 1 or 2) and the result parses; else null.</summary>
    static string? FixModifier(string text, int partStart, KeystrokeSyntax parsed, bool secondaryIsPlatform, KeymapTextKind kind)
    {
        if (!parsed.UnknownModifier || parsed.TokenLength < 3) return null;
        string token = text.Substring(partStart + parsed.TokenStart, parsed.TokenLength).ToLowerInvariant();
        string? best = null;
        int bestDistance = 3;
        bool tie = false;
        foreach (string name in KeymapSyntax.ModifierNames)
        {
            int distance = Distance(token, name);
            if (distance < bestDistance) { best = name; bestDistance = distance; tie = false; }
            else if (distance == bestDistance) tie = true;
        }
        if (best is null || tie) return null;
        string candidate = text.Substring(0, partStart + parsed.TokenStart) + best + text.Substring(partStart + parsed.TokenStart + parsed.TokenLength);
        return Check(candidate, kind, secondaryIsPlatform, out _) is null ? candidate : null;
    }

    static int Distance(string a, string b)
    {
        var previous = new int[b.Length + 1];
        var current = new int[b.Length + 1];
        for (int j = 0; j <= b.Length; j++) previous[j] = j;
        for (int i = 1; i <= a.Length; i++)
        {
            current[0] = i;
            for (int j = 1; j <= b.Length; j++)
                current[j] = Math.Min(Math.Min(current[j - 1] + 1, previous[j] + 1), previous[j - 1] + (a[i - 1] == b[j - 1] ? 0 : 1));
            (previous, current) = (current, previous);
        }
        return previous[b.Length];
    }

    /// <summary>Text for messages: the constant as written, shortened when long.</summary>
    public static string Show(string text) => text.Length <= 80 ? text : text.Substring(0, 77) + "...";

    /// <summary>True when <paramref name="operation"/> is a plain string literal, which the GPX0101 code fix can replace.</summary>
    public static bool IsStringLiteral(IOperation operation) => operation.Syntax.IsKind(SyntaxKind.StringLiteralExpression);

    struct NoSink : IKeyContextSink
    {
        public void Add(string identifier) { }
        public void Set(string key, string value) { }
    }

    struct NoBuilder : IPredicateBuilder<bool>
    {
        public bool Identifier(string name) => true;
        public bool Equal(string key, string value) => true;
        public bool NotEqual(string key, string value) => true;
        public bool Descendant(bool parent, bool child) => true;
        public bool Not(bool inner) => true;
        public bool And(bool left, bool right) => true;
        public bool Or(bool left, bool right) => true;
    }
}
