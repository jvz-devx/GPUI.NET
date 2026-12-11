using System.Text;
using System.Text.Json;
using Gpx.Testing;
using P = Gpx.KeyBindingContextPredicate;

namespace Gpx.Input.Tests;

// Fuzzing of the keymap text parsers (R12-FUZZ): Keystroke.Parse, KeyContext.Parse, KeyBindingContextPredicate.Parse and Eval,
// KeyBinding and KeymapFile.Parse on arbitrary and damaged text. Their documented failure is FormatException (KeymapFile also
// lets JsonException through for a document that is not JSON); anything else, a hang or a stack overflow is a bug.
static class FuzzKeymapTests
{
    static readonly TimeSpan Hang = TimeSpan.FromSeconds(10);
    const int WindowsMainStack = 1 << 20;

    static readonly string[] StrokePieces = ["ctrl", "CTRL", "control", "alt", "option", "shift", "cmd", "super", "win", "platform", "fn",
        "secondary", "SECONDARY", "a", "Z", "1", "-", "+", "enter", "F12", "f36", "unknown-", "unknown-42", "é", "😀", "漢", " ", "\t", "",
        "\0", "​", "\uD800", "ß", "Ⅻ"];
    static readonly string[] ModifierPieces = ["ctrl", "control", "alt", "option", "shift", "cmd", "super", "win", "platform", "fn", "function",
        "secondary", "Secondary", "a"];
    static readonly string[] PredicatePieces = ["a", "b", "mode", "full", "x-y", "é", "_", "==", "!=", "&&", "||", ">", "!", "(", ")", " ",
        "=", "&", "|", "!!", "((", "))", "\t", "1", "\0"];

    public static void Register(TestRegistry t)
    {
        t.Group("fuzz", t =>
        {
            // Half the inputs are modifier names only, joined with '-', so repeated modifiers and a modifier as the key are common
            // ("secondary-secondary" parsed to ctrl + "secondary", whose text "ctrl-secondary" did not parse).
            t.Test("keystroke: Parse takes any text and returns a keystroke that reparses from its text, or throws FormatException", () =>
                Prop.ForAll(g => (Text: g.Int(0, 9) switch
                {
                    < 2 => g.String(0, 12),
                    < 5 => Join(g, StrokePieces, g.Pick("-", "--", "", " "), 1, 5),
                    _ => Join(g, ModifierPieces, "-", 1, 4),
                }, Platform: g.Bool()), c =>
                {
                    var o = Fuzz.Run(() => Keystroke.Parse(c.Text, c.Platform), Hang);
                    if (o.Error is FormatException) return;
                    var k = Fuzz.NoThrow(o, 1 << 20, "Keystroke.Parse")!;
                    Keystroke again;
                    try { again = Keystroke.Parse(k.ToString(), c.Platform); }
                    catch (FormatException e) { throw new AssertionException($"'{c.Text}' parsed to '{k}', which does not parse: {e.Message}"); }
                    Assert.Equal(k, again, $"parse(ToString(parse('{c.Text}')))");
                }, cases: 600, seed: 0x52313246555a5a20));

            t.Test("key-context: KeyContext.Parse takes any text and returns a context that reparses from its text, or throws FormatException", () =>
                Prop.ForAll(g => g.Chance(0.3) ? g.String(0, 16) : Join(g, ["a", "b", "mode", "=", " ", "  ", "x-y", "_", "é", "==", "\t", "!", "\0"], "", 0, 8), text =>
                {
                    var o = Fuzz.Run(() => KeyContext.Parse(text), Hang);
                    if (o.Error is FormatException) return;
                    var context = Fuzz.NoThrow(o, 1 << 20, "KeyContext.Parse")!;
                    Assert.Equal(context, KeyContext.Parse(context.ToString()), $"reparse of '{context}'");
                }, cases: 400, seed: 0x52313246555a5a21));

            t.Test("predicate: Parse takes any text and returns a predicate that reparses from its text and evaluates alike, or throws FormatException", () =>
                Prop.ForAll(g => (Text: g.Chance(0.15) ? g.String(0, 16) : Join(g, PredicatePieces, g.Pick("", " "), 0, 14), Path: Path(g)), c =>
                {
                    var o = Fuzz.Run(() => P.Parse(c.Text), Hang);
                    if (o.Error is FormatException) return;
                    var p = Fuzz.NoThrow(o, 1 << 20, "KeyBindingContextPredicate.Parse")!;
                    var again = P.Parse(p.ToString()!);
                    Assert.Equal(p.Eval(c.Path), again.Eval(c.Path), $"Eval of '{p}' and its reparse");
                    Assert.Equal(p.DepthOf(c.Path), again.DepthOf(c.Path), $"DepthOf of '{p}' and its reparse");
                    Assert.Equal(RefEval(p, c.Path), p.Eval(c.Path), $"Eval of '{p}' against the reference");
                }, cases: 600, seed: 0x52313246555a5a22));

            t.Test("keymap-file: Parse takes damaged keymap JSON and returns bindings and errors, or throws FormatException or JsonException", () =>
                Prop.ForAll(KeymapText, json =>
                {
                    var registry = new ActionRegistry();
                    registry.Register("editor::Undo", () => new Undo());
                    registry.Register("editor::MoveBy", args => new MoveBy(args?.GetProperty("lines").GetInt32() ?? 1));
                    var errors = new List<string>();
                    var o = Fuzz.Run(() => KeymapFile.Parse(json, registry, errors), Hang);
                    if (o.Error is FormatException or JsonException) return;
                    Fuzz.NoThrow(o, 64L * json.Length + (1 << 20), "KeymapFile.Parse");
                }, cases: 400, seed: 0x52313246555a5a23));
        });

        // R12-FUZZ KeymapFile.Parse: a section that is not an object (`true`, `1`, `[]`) threw InvalidOperationException from
        // TryGetProperty instead of landing in errors (fuzz/keymap-file seed 0xebab98d12d982382).
        t.Test("regress/keymap-file-section: a section that is not an object is one error and the other sections still load", () =>
            Prop.ForAll(g => g.List(0, 6, g => g.Chance(0.5) ? g.Pick("1", "true", "false", "null", "\"x\"", "[]", "[{}]", "-0.5") : null), sections =>
            {
                var registry = new ActionRegistry();
                registry.Register("editor::Undo", () => new Undo());
                string json = "[" + string.Join(",", sections.Select(s => s ?? """{"bindings": {"ctrl-z": "editor::Undo"}}""")) + "]";
                var errors = new List<string>();
                var bindings = Fuzz.NoThrow(Fuzz.Run(() => KeymapFile.Parse(json, registry, errors), Hang), long.MaxValue, json)!;
                Assert.Equal(sections.Count(s => s is null), bindings.Count, $"bindings from {json}");
                Assert.Equal(sections.Count(s => s is not null), errors.Count, $"errors from {json}: {string.Join("; ", errors)}");
            }, cases: 200, seed: 0x52313246555a5a27));

        // R12-FUZZ KeymapFile.Parse: a key, context or action name holding an escaped lone surrogate threw InvalidOperationException
        // from System.Text.Json instead of landing in errors (fuzz/keymap-file seed 0x96cde2f2269dfb23).
        t.Test("regress/keymap-file-utf16: a lone surrogate in a context, key or action name is one error and the rest still loads", () =>
            Prop.ForAll(g => g.List(0, 4, g => (BadContext: g.Chance(0.25), Bindings: g.List(0, 4, g => g.Int(0, 3)))), sections =>
            {
                var registry = new ActionRegistry();
                registry.Register("editor::Undo", () => new Undo());
                string Binding(int kind, int i) => kind switch
                {
                    0 => $"\"ctrl-{i}\": \"editor::Undo\"",
                    1 => $"\"ctrl-\\ud800{i}\": \"editor::Undo\"",
                    2 => $"\"ctrl-{i}\": \"editor::Undo\\udc00\"",
                    _ => $"\"ctrl-{i}\": [\"gpx::Unbind\", \"\\ud83d{i}\"]",
                };
                string json = "[" + string.Join(",", sections.Select(s => "{\"context\": \"" + (s.BadContext ? "Editor\\ud800" : "Editor") +
                    "\", \"bindings\": {" + string.Join(",", s.Bindings.Select((k, i) => Binding(k, i))) + "}}")) + "]";
                var errors = new List<string>();
                var bindings = Fuzz.NoThrow(Fuzz.Run(() => KeymapFile.Parse(json, registry, errors), Hang), long.MaxValue, json)!;
                var good = sections.Where(s => !s.BadContext).ToList();
                Assert.Equal(good.Sum(s => s.Bindings.Count(k => k == 0)), bindings.Count, $"bindings from {json}");
                Assert.Equal(sections.Count(s => s.BadContext) + good.Sum(s => s.Bindings.Count(k => k != 0)), errors.Count,
                    $"errors from {json}: {string.Join("; ", errors)}");
            }, cases: 200, seed: 0x52313246555a5a28));

        // R12-FUZZ: "(" or "!" nested 2,000 deep, or a 4,000-term "a && a && ..." chain, overflowed a 1 MB stack (Parse, then Eval and
        // DepthOf; 10,000 deep on the 8 MB Linux main thread), which kills the process.
        t.Test("regress/predicate-size: predicates of up to 256 terms parse and evaluate on a 1 MB stack, larger ones throw FormatException", () =>
            Prop.ForAll(g =>
            {
                int n = g.Int(200, 330);
                return g.Int(0, 4) switch
                {
                    0 => (Text: new string('(', n - 1) + "a" + new string(')', n - 1), Terms: n),
                    1 => (Text: new string('!', n - 1) + "a", Terms: n),
                    2 => (Text: string.Join(g.Pick(" && ", " || ", "&&"), Enumerable.Repeat("a", n)), Terms: n),
                    3 => (Text: string.Join(" > ", Enumerable.Repeat("a", n)), Terms: n),
                    _ => (Text: string.Concat(Enumerable.Repeat("!(a && ", n / 3)) + "a" + new string(')', n / 3), Terms: n / 3 * 3 + 1),
                };
            }, c =>
            {
                var o = Fuzz.Run(() =>
                {
                    var p = P.Parse(c.Text);
                    var path = new List<KeyContext> { new("a"), new("a b"), new("a") };
                    _ = (p.Eval(path), p.DepthOf(path), p.ToString(), p.GetHashCode(), p.Equals(P.Parse(c.Text)), p.IsSuperset(P.Parse(c.Text)));
                    _ = new KeyBinding("ctrl-a", new Undo(), c.Text);
                    return p;
                }, Hang, WindowsMainStack);
                if (c.Terms > 256) Assert.True(o.Error is FormatException, $"{c.Terms} terms: expected FormatException, got {o.Error?.GetType().Name ?? "a predicate"}");
                else Fuzz.NoThrow(o, long.MaxValue, $"{c.Terms} terms");
            }, cases: 60, seed: 0x52313246555a5a24));

        // R12-FUZZ: a negation re-evaluated its inner predicate for every prefix of the path, so nested ones cost path length ^ (nesting / 2):
        // "!" x 24 + "a" took 1.9 s on a 4-level path, "!" x 1000 never returned.
        t.Test("regress/predicate-not: nested negations evaluate in time linear in the path, with the reference result", () =>
            Prop.ForAll(g =>
            {
                // At most 121 and 254 terms, inside the size cap.
                string text = g.Bool() ? new string('!', g.Int(30, 120)) + "a" : string.Concat(Enumerable.Repeat("!(b || ", g.Int(30, 84))) + "!a";
                text += new string(')', text.Count(ch => ch == '('));
                return (Text: text, Path: Enumerable.Range(0, g.Int(3, 10)).Select(i => new KeyContext(g.Pick("a", "a c", "a mode=x"))).ToList());
            }, c =>
            {
                var p = P.Parse(c.Text);
                var o = Fuzz.Run(() => (p.Eval(c.Path), p.DepthOf(c.Path)), TimeSpan.FromSeconds(5));
                var (holds, depth) = Fuzz.NoThrow(o, long.MaxValue, "Eval and DepthOf");
                // Every context has "a" and none has "b", so each "!" flips the result and "!(b || x)" is "!x".
                int bangs = c.Text.Count(ch => ch == '!');
                Assert.Equal(bangs % 2 == 0, holds, "Eval");
                Assert.Equal(holds ? c.Path.Count : null, depth, "DepthOf");
            }, cases: 40, seed: 0x52313246555a5a25));

        // R12-FUZZ: Eval keeps one value per negation and path; a value used across a descendant's suffix path would be wrong.
        t.Test("regress/predicate-eval: Eval and DepthOf match the reference evaluation for any predicate and path", () =>
            Prop.ForAll(g => (Predicate: Tree(g, 4), Path: Path(g)), c =>
            {
                Assert.Equal(RefEval(c.Predicate, c.Path), c.Predicate.Eval(c.Path), $"Eval of {c.Predicate} on {string.Join(" / ", c.Path)}");
                Assert.Equal(RefDepth(c.Predicate, c.Path), c.Predicate.DepthOf(c.Path), $"DepthOf of {c.Predicate} on {string.Join(" / ", c.Path)}");
            }, cases: 1000, seed: 0x52313246555a5a26));
    }

    // A JSON string literal; control characters and lone surrogates go in as \u escapes.
    static string Json(string s)
    {
        var sb = new StringBuilder("\"");
        foreach (char c in s)
        {
            if (c is '"' or '\\') sb.Append('\\').Append(c);
            else if (c < 0x20 || char.IsSurrogate(c)) sb.Append($"\\u{(int)c:X4}");
            else sb.Append(c);
        }
        return sb.Append('"').ToString();
    }

    static string Join(Gen g, string[] pieces, string separator, int min, int max) =>string.Join(separator, g.List(min, max, g => g.Pick(pieces)));

    static List<KeyContext> Path(Gen g) => g.List(0, 6, g =>
    {
        var context = new KeyContext();
        foreach (var entry in g.List(0, 3, g => g.Pick("a", "b", "c", "mode=x", "mode=y")))
            if (entry.Split('=') is [var key, var value]) context.Set(key, value); else context.Add(entry);
        return context;
    });

    static P Tree(Gen g, int depth)
    {
        if (depth == 0 || g.Chance(0.25))
            return g.Int(0, 2) switch { 0 => new P.Identifier(g.Pick("a", "b", "c")), 1 => new P.Equal("mode", g.Pick("x", "y")), _ => new P.NotEqual("mode", g.Pick("x", "y")) };
        return g.Int(0, 3) switch
        {
            0 => new P.Not(Tree(g, depth - 1)),
            1 => new P.And(Tree(g, depth - 1), Tree(g, depth - 1)),
            2 => new P.Or(Tree(g, depth - 1), Tree(g, depth - 1)),
            _ => new P.Descendant(Tree(g, depth - 1), Tree(g, depth - 1)),
        };
    }

    // The evaluation as it was before negations were memoized (KeyContext.cs at dedaf1d), kept as the reference.
    static bool RefEval(P p, IReadOnlyList<KeyContext> path) => RefOn(p, path, 0, path.Count, path);

    static int? RefDepth(P p, IReadOnlyList<KeyContext> path)
    {
        for (int d = path.Count; d >= 1; d--) if (RefOn(p, path, 0, d, path)) return d;
        return null;
    }

    static bool RefOn(P p, IReadOnlyList<KeyContext> ctx, int start, int end, IReadOnlyList<KeyContext> all)
    {
        if (end <= start) return false;
        var last = ctx[end - 1];
        switch (p)
        {
            case P.Identifier id: return last.Contains(id.Name);
            case P.Equal eq: return last.Get(eq.Key) == eq.Value && last.Get(eq.Key) is not null;
            case P.NotEqual ne: { var v = last.Get(ne.Key); return v is null || v != ne.Value; }
            case P.Not not:
                for (int i = 1; i <= all.Count; i++) if (RefOn(not.Inner, all, 0, i, all)) return false;
                return true;
            case P.Descendant d:
                for (int i = start; i < end - 1; i++)
                {
                    var suffix = new List<KeyContext>();
                    for (int j = i + 1; j < end; j++) suffix.Add(ctx[j]);
                    if (RefOn(d.Parent, ctx, start, i + 1, all) && RefOn(d.Child, suffix, 0, suffix.Count, suffix)) return true;
                }
                return false;
            case P.And a: return RefOn(a.Left, ctx, start, end, all) && RefOn(a.Right, ctx, start, end, all);
            case P.Or o: return RefOn(o.Left, ctx, start, end, all) || RefOn(o.Right, ctx, start, end, all);
            default: return false;
        }
    }

    static string KeymapText(Gen g)
    {
        var sb = new StringBuilder("[");
        foreach (int s in Enumerable.Range(0, g.Int(0, 4)))
        {
            if (s > 0) sb.Append(',');
            if (g.Chance(0.15)) { sb.Append(g.Pick("1", "\"x\"", "null", "[]", "true", "{}", "[{}]")); continue; }
            sb.Append('{');
            if (g.Chance(0.6)) sb.Append("\"context\": ").Append(Json(Join(g, PredicatePieces, " ", 0, 6))).Append(", ");
            sb.Append("\"bindings\": ");
            if (g.Chance(0.1)) sb.Append(g.Pick("1", "[]", "null", "\"x\""));
            else
            {
                sb.Append('{');
                foreach (int b in Enumerable.Range(0, g.Int(0, 4)))
                {
                    if (b > 0) sb.Append(',');
                    sb.Append(Json(Join(g, StrokePieces, g.Pick("-", " "), 1, 4))).Append(": ");
                    sb.Append(g.Pick("\"editor::Undo\"", "null", "[\"editor::MoveBy\", {\"lines\": 3}]", "[\"editor::MoveBy\", {\"lines\": \"x\"}]",
                        "[\"editor::MoveBy\"]", "[\"gpx::Unbind\", \"editor::Undo\"]", "[\"gpx::Unbind\"]", "[\"gpx::Unbind\", 1]", "\"nope::Missing\"",
                        "1", "[]", "[1]", "{}", "[\"editor::MoveBy\", [1]]"));
                }
                sb.Append('}');
            }
            sb.Append('}');
        }
        sb.Append(']');
        var json = sb.ToString();
        return g.Chance(0.25) ? Encoding.UTF8.GetString(Fuzz.Mutate(g, Encoding.UTF8.GetBytes(json))) : json;
    }
}
