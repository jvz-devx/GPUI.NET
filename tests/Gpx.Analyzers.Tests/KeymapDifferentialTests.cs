using Gpx.Testing;

namespace Gpx.Analyzers.Tests;

/// <summary>GPX0101/GPX0102 check constants with src/Gpx/Keymap/KeymapSyntax.cs compiled into the analyzer (netstandard2.0), while the
/// app runs the same file compiled into Gpx.dll (net11.0). These properties feed generated text to the public runtime entry points and
/// to the analyzer's check and require the same verdict and the same reason, so an edit that only one build sees (a #if, a BCL API
/// that behaves differently on netstandard2.0) fails here.</summary>
public static class KeymapDifferentialTests
{
    const int Cases = 2000;

    static readonly string[] ModifierTokens = ["ctrl", "Ctrl", "control", "alt", "OPTION", "shift", "cmd", "super", "win", "platform", "fn", "secondary", "Secondary"];
    static readonly string[] Typos = ["shfit", "ctl", "cmdd", "opt", "", "x", "unknown", "f1"];
    static readonly string[] KeyTokens =
    [
        "a", "A", "Z", "1", "-", "", " ", "enter", "Enter", "PAGEUP", "f1", "F12", "f35", "f36", "f0", "f", "unknown-12", "unknown-", "Unknown-x",
        "😀", "\u0001", "\u0085", "\u00a0", "é", "\ud800", "secondary", "ctrl", "cmd", "fn", "function", "space", "tab", "ab", "?",
    ];

    sealed record Probe : IAction;

    public static void Register(TestRegistry t) => t.Group("keymap syntax", t =>
    {
        t.Test("Keystroke.Parse and the analyzer agree on every keystroke, for both secondaryIsPlatform values", () =>
            Prop.ForAll(g => (Keystroke(g), g.Bool()), input =>
            {
                var (text, secondaryIsPlatform) = input;
                string? runtime = Runtime(() => global::Gpx.Keystroke.Parse(text, secondaryIsPlatform));
                string? analyzer = KeymapText.Check(text, KeymapTextKind.Keystroke, secondaryIsPlatform, out _);
                Agree(runtime, analyzer is null ? null : $"Invalid keystroke '{text}': {analyzer}.");
                // Validity never depends on what "secondary" stands for; the analyzer relies on it when the argument is not constant.
                Assert.Equal(analyzer is null, KeymapText.Check(text, KeymapTextKind.Keystroke, !secondaryIsPlatform, out _) is null, "secondaryIsPlatform changed the verdict");
            }, Cases));

        t.Test("the parsed modifiers and key are the ones Keystroke.Parse returns", () =>
            Prop.ForAll(g => (Keystroke(g), g.Bool()), input =>
            {
                var (text, secondaryIsPlatform) = input;
                var parsed = KeymapSyntax.ParseKeystroke(text, secondaryIsPlatform);
                if (parsed.Error is not null) return;
                var keystroke = global::Gpx.Keystroke.Parse(text, secondaryIsPlatform);
                Assert.Equal(keystroke.Key, parsed.Key);
                Assert.Equal(keystroke.Modifiers, new Modifiers(parsed.Control, parsed.Alt, parsed.Shift, parsed.Platform, parsed.Function));
            }, Cases));

        t.Test("new KeyBinding and the analyzer agree on every keystroke sequence", () =>
            Prop.ForAll(g => (string.Join(g.Pick(" ", "  ", " \t"), g.List(0, 3, Keystroke)), g.Bool()), input =>
            {
                var (text, secondaryIsPlatform) = input;
                string? runtime = Runtime(() => new KeyBinding(text, new Probe(), null, secondaryIsPlatform));
                Agree(runtime is null, KeymapText.Check(text, KeymapTextKind.Sequence, secondaryIsPlatform, out _) is null, text);
            }, Cases));

        t.Test("KeyBindingContextPredicate.Parse and the analyzer agree on every predicate, with the same message", () =>
            Prop.ForAll(Predicate, text =>
            {
                Agree(Runtime(() => KeyBindingContextPredicate.Parse(text)), KeymapText.Check(text, KeymapTextKind.Predicate, false, out _));
                Agree(Runtime(() => new KeyBinding("a", new Probe(), text)), KeymapText.Check(text, KeymapTextKind.BindingContext, false, out _));
            }, Cases));

        t.Test("KeyContext parsing and the analyzer agree on every key context, with the same message", () =>
            Prop.ForAll(KeyContextText, text =>
            {
                string? analyzer = KeymapText.Check(text, KeymapTextKind.KeyContext, false, out _);
                Agree(Runtime(() => KeyContext.Parse(text)), analyzer);
                Agree(Runtime(() => new KeyContext(text)), analyzer);
                Agree(Runtime(() => { KeyContext converted = text; }), analyzer);
            }, Cases));

        t.Test("every modifier name the typo fix offers parses as a modifier, once", () =>
        {
            foreach (string name in KeymapSyntax.ModifierNames)
            {
                Assert.Equal(null, KeymapSyntax.ParseKeystroke(name + "-a", false).Error, name);
                Assert.True(KeymapSyntax.ParseKeystroke(name + "-" + name + "-a", false) is { UnknownModifier: false, Error: not null }, name + " twice");
            }
        });
    });

    static string Keystroke(Gen g)
    {
        if (g.Chance(0.15)) return g.String(0, 8, "-ctrlshifab1 😀");
        var parts = g.List(0, 3, g => g.Chance(0.85) ? g.Pick(ModifierTokens) : g.Pick(Typos));
        parts.Add(g.Pick(KeyTokens));
        return string.Join(g.Chance(0.95) ? "-" : "--", parts);
    }

    static string Predicate(Gen g) => string.Concat(g.List(0, 8, g => g.Pick(
        "a", "Editor", "mode", "full", "x-y", "_k", "é", "1", "&&", "||", ">", "==", "!=", "!", "(", ")", "=", "&", "|", " ", "\t", " && ", " > ")));

    static string KeyContextText(Gen g) => string.Concat(g.List(0, 6, g => g.Pick("Editor", "mode", "a-b", "_", "é", "=", " = ", " ", "\t", "&", "(", "!", ",")));

    /// <summary>Null when <paramref name="parse"/> succeeds, else the FormatException message (any other exception fails the test).</summary>
    static string? Runtime(Action parse)
    {
        try { parse(); return null; }
        catch (FormatException e) { return e.Message; }
    }

    static string? Runtime<T>(Func<T> parse) => Runtime(() => { _ = parse(); });

    static void Agree(string? runtime, string? analyzer)
    {
        if (runtime is null != analyzer is null || (runtime is not null && !runtime.StartsWith(analyzer!, StringComparison.Ordinal)))
            Assert.Fail($"runtime: {runtime ?? "accepted"}\n  analyzer: {analyzer ?? "accepted"}");
    }

    static void Agree(bool runtimeAccepts, bool analyzerAccepts, string text) =>
        Assert.Equal(runtimeAccepts, analyzerAccepts, $"'{text}': runtime {(runtimeAccepts ? "accepts" : "rejects")}");
}
