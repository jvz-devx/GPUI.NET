using Gpx;
using Gpx.Testing;

namespace Gpx.Input.Tests;

// Mutation testing (R11) found these keymap, keystroke and key-context behaviours reachable by no test: the documented errors of
// the parsers, Modifiers.Any per flag, the keymap's Version and first-key index, BindingsForAction with same-type actions and
// unrelated later bindings, and the predicate evaluator on an empty path, under Not and in nested descendants.
static class KeymapProperties
{
    static List<KeyContext> Ctx(params string[] s) => s.Select(KeyContext.Parse).ToList();
    static KeyBindingContextPredicate P(string s) => KeyBindingContextPredicate.Parse(s);

    public static void Register(TestRegistry t)
    {
        t.Test("regress/keystroke: Modifiers.Any is set by each flag alone, and Command is the platform key alone", () =>
        {
            for (int bits = 0; bits < 32; bits++)
            {
                var m = new Modifiers((bits & 1) != 0, (bits & 2) != 0, (bits & 4) != 0, (bits & 8) != 0, (bits & 16) != 0);
                Assert.Equal(bits != 0, m.Any, $"flags {bits}");
            }
            Assert.Equal(new Modifiers(Platform: true), Modifiers.Command);
        });

        t.Test("regress/keystroke parse: null throws ArgumentNullException; a bare unknown- prefix, non-digit unknown codes and secondary with ctrl or cmd throw FormatException", () =>
        {
            Assert.Throws<ArgumentNullException>(() => Keystroke.Parse(null!));
            foreach (var bad in new[] { "unknown-", "ctrl-unknown-", "unknown-x1", "unknown-a", "ctrl-unknown-1a", "ctrl-secondary", "cmd-secondary", "super-secondary" })
                Assert.Throws<FormatException>(() => Keystroke.Parse(bad, secondaryIsPlatform: false));
            Assert.Equal("unknown-42", Keystroke.Parse("ctrl-unknown-42").Key);
        });

        t.Test("regress/keymap syntax: f1 to f35 and one-scalar keys parse, other f-names, dangling dashes, bad later modifiers and a 257th term are rejected with their reasons", () =>
        {
            for (int n = 1; n <= 35; n++) Assert.Equal($"f{n}", Keystroke.Parse($"ctrl-f{n}").Key, $"f{n}");
            foreach (var bad in new[] { "f0", "f00", "f36", "f39", "f40", "f45", "f1a", "f2/", "f3a", "f3/", "fa", "a1", "g10", "f10x" })
            {
                var e = Assert.Throws<FormatException>(() => Keystroke.Parse("ctrl-" + bad));
                Assert.True(e.Message.Contains("unknown key"), $"{bad}: {e.Message}");
            }
            // A surrogate pair is one character key, with or without modifiers.
            string emoji = char.ConvertFromUtf32(0x1F600);
            Assert.Equal(emoji, Keystroke.Parse("cmd-" + emoji).Key);
            Assert.Equal(emoji, Keystroke.Parse(emoji).Key);
            // These constants are invalid on purpose: the test checks the runtime messages that GPX0101 front-runs.
#pragma warning disable GPX0101
            var missing = Assert.Throws<FormatException>(() => Keystroke.Parse("cmd-"));
            var later = Assert.Throws<FormatException>(() => Keystroke.Parse("ctrl-foo-a"));
#pragma warning restore GPX0101
            Assert.True(missing.Message.Contains("missing key"), missing.Message);
            Assert.True(later.Message.Contains("modifier 'foo'"), later.Message);
            string terms256 = string.Join(" && ", Enumerable.Repeat("a", 256));
            Assert.True(P(terms256).Eval([new KeyContext("a")]), "256 terms parse");
            Assert.Throws<FormatException>(() => P(terms256 + " && a"));
        });

        t.Test("regress/key binding: null arguments throw ArgumentNullException and an empty keystroke sequence throws FormatException", () =>
        {
            Assert.Throws<ArgumentNullException>(() => new KeyBinding("a", null!));
            Assert.Throws<ArgumentNullException>(() => new KeyBinding(null!, new Alpha()));
            // These constants are invalid on purpose: the test checks the runtime FormatException that GPX0101 front-runs.
#pragma warning disable GPX0101
            Assert.Throws<FormatException>(() => new KeyBinding("", new Alpha()));
            Assert.Throws<FormatException>(() => new KeyBinding("   ", new Alpha()));
#pragma warning restore GPX0101
        });

        t.Test("regress/keymap: Version grows on every change, and bindings added after a lookup are found", () =>
        {
            var keymap = new Keymap();
            var exported = keymap.Bindings;
            int v = keymap.Version;
            var typed = new List<Keystroke> { Keystroke.Parse("ctrl-a") };
            Assert.Equal(0, keymap.BindingsForInput(typed, Ctx("A")).Bindings.Count);
            keymap.Add(new KeyBinding("ctrl-a", new Alpha()));
            Assert.True(keymap.Version > v, "Add(binding)"); v = keymap.Version;
            Assert.Equal(1, keymap.BindingsForInput(typed, Ctx("A")).Bindings.Count);
            // A downcast used to let callers invalidate the first-key index without changing Version.
            if (exported is IList<KeyBinding> bindings)
                Assert.Throws<NotSupportedException>(() => bindings.Clear());
            if (exported[0].Keystrokes is IList<Keystroke> strokes)
                Assert.Throws<NotSupportedException>(() => strokes[0] = Keystroke.Parse("ctrl-b"));
            Assert.Equal(v, keymap.Version);
            Assert.SequenceEqual(exported, keymap.BindingsForInput(typed, Ctx("A")).Bindings);
            keymap.Add([new KeyBinding("ctrl-a", new Beta())]);
            Assert.True(keymap.Version > v, "Add(bindings)"); v = keymap.Version;
            Assert.Equal(2, keymap.BindingsForInput(typed, Ctx("A")).Bindings.Count);
            keymap.Clear();
            Assert.True(keymap.Version > v, "Clear");
            Assert.Equal(0, exported.Count);
            Assert.Equal(0, keymap.BindingsForInput(typed, Ctx("A")).Bindings.Count);
        });

        // R13-REVIEW5 finding 4: Add(IEnumerable) appended a lazy sequence's items before it threw and never bumped Version, so after
        // a lookup had built the first-key index those bindings were listed but never dispatched.
        t.Test("regress/keymap: an Add whose sequence throws leaves the keymap as it was, and every listed binding dispatches", () =>
            Prop.ForAll(g => g.List(1, 10, g => (Op: g.Int(0, 4), Keys: g.List(1, 5, g => g.Pick("ctrl-a", "ctrl-b", "x", "?")), ThrowAt: g.Int(0, 5))), ops =>
            {
                var keymap = new Keymap();
                foreach (var (op, keys, throwAt) in ops)
                {
                    var before = keymap.Bindings.ToArray();
                    int version = keymap.Version;
                    var bindings = keys.Select((k, i) => new KeyBinding(k, new MoveBy(i))).ToArray();
                    switch (op)
                    {
                        case 0: keymap.Add(bindings[0]); break;
                        case 1: keymap.Add(bindings.ToList()); break;
                        case 2: keymap.Add(bindings.Select(b => b)); break; // lazy, completes
                        case 3: keymap.BindingsForInput([Keystroke.Parse(keys[0])], Ctx("A")); break; // builds the first-key index
                        default: // lazy, throws after throwAt items (a bad shortcut in user settings)
                            IEnumerable<KeyBinding> Failing() { for (int i = 0; i < bindings.Length; i++) { if (i == throwAt) throw new FormatException("bad shortcut"); yield return bindings[i]; } }
                            if (throwAt >= bindings.Length) { keymap.Add(Failing()); break; }
                            Assert.Throws<FormatException>(() => keymap.Add(Failing()));
                            Assert.SequenceEqual(before, keymap.Bindings, "the keymap is unchanged after a throwing Add");
                            Assert.Equal(version, keymap.Version, "Version is unchanged after a throwing Add");
                            break;
                    }
                    // Every listed binding dispatches: one keystroke finds exactly the listed bindings on it, newest first.
                    foreach (var key in new[] { "ctrl-a", "ctrl-b", "x", "?" })
                    {
                        var typed = Keystroke.Parse(key);
                        var expected = keymap.Bindings.Where(b => b.Keystrokes.Count == 1 && b.Keystrokes[0].Equals(typed)).Reverse();
                        Assert.SequenceEqual(expected, keymap.BindingsForInput([typed], Ctx("A")).Bindings, $"bindings dispatched for {key}");
                    }
                }
            }));

        // KeystrokeMatching: "?" matches a shift-/ press whose KeyChar is "?", also when no binding is on the "/" key itself.
        t.Test("regress/keymap: a binding on the typed character matches when no binding uses the typed key", () =>
        {
            var keymap = new Keymap();
            keymap.Add(new KeyBinding("?", new Alpha()));
            var typed = new List<Keystroke> { new(new Modifiers(Shift: true), "/", "?") };
            Assert.SequenceEqual(new IAction[] { new Alpha() }, keymap.BindingsForInput(typed, Ctx("A")).Bindings.Select(b => b.Action));
        });

        t.Test("regress/keymap: BindingsForAction matches the action's value, skips disablers, and only a later disabler on the same keys hides a binding", () =>
        {
            var keymap = new Keymap();
            keymap.Add(new KeyBinding("ctrl-1", new MoveBy(1)));
            keymap.Add(new KeyBinding("ctrl-2", new MoveBy(2)));
            keymap.Add(new KeyBinding("ctrl-a", new Alpha()));
            keymap.Add(new KeyBinding("ctrl-b", new Beta()));            // unrelated binding between
            keymap.Add(new KeyBinding("ctrl-x", new NoAction()));        // disabler on other keys
            Assert.SequenceEqual(new[] { "ctrl-2" }, keymap.BindingsForAction(new MoveBy(2)).Select(b => b.Keystrokes[0].ToString()), "same type, other value");
            Assert.Equal(1, keymap.BindingsForAction(new Alpha()).Count(), "a NoAction on other keys hides nothing");
            Assert.Equal(0, keymap.BindingsForAction(new NoAction()).Count(), "disablers are never listed");
            keymap.Add(new KeyBinding("ctrl-a", new NoAction()));
            Assert.Equal(0, keymap.BindingsForAction(new Alpha()).Count(), "a later NoAction on the same keys, after an unrelated binding");
        });

        // R13-REVIEW5 nit 6: e8695d5c's negation memo allocated a dictionary per evaluation of any "!", which runs per binding per
        // keystroke and per menu render.
        t.Test("regress/predicate: a predicate with one negation evaluates without allocating", () =>
        {
            var path = Ctx("Workspace", "Pane", "Editor mode=full");
            foreach (var text in new[] { "!menu", "Editor && !menu", "!(menu || popup)", "Pane && !Editor || mode == full && !x" })
            {
                var predicate = P(text);
                bool eval = predicate.Eval(path);
                int? depth = predicate.DepthOf(path);
                long before = GC.GetAllocatedBytesForCurrentThread();
                for (int i = 0; i < 200; i++) { eval ^= predicate.Eval(path); depth = predicate.DepthOf(path); }
                long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
                Assert.Equal(0L, allocated, $"bytes allocated by 200 Eval and DepthOf calls of '{text}' ({eval}, {depth})");
            }
            Assert.Equal(2, P("Pane && !menu").DepthOf(path), "the inline memo still answers");
            Assert.Null(P("Pane && !Editor").DepthOf(path), "a negation of a deeper context");
            Assert.Equal(3, P("!(!Pane) && !(!Workspace)").DepthOf(path), "four negations, all but the first in the dictionary");
        });

        // R13-REVIEW5 nit 8: 86c1e616 dropped the null check from Equal ("the value is never null"), so new Equal("mode", null!) matched
        // every context without a mode. Equal is a public record, so the value can be null; it matches nothing, as before.
        t.Test("regress/predicate: an Equal with a null value matches no context", () =>
        {
            var equal = new KeyBindingContextPredicate.Equal("mode", null!);
            foreach (var path in new[] { Ctx("Editor"), Ctx("Editor mode=full"), Ctx("Workspace", "Editor"), Ctx() })
            {
                Assert.False(equal.Eval(path), $"Eval on {string.Join(" > ", path)}");
                Assert.Null(equal.DepthOf(path), $"DepthOf on {string.Join(" > ", path)}");
            }
            Assert.True(new KeyBindingContextPredicate.Equal("mode", "full").Eval(Ctx("Editor mode=full")), "a value still matches");
        });

        t.Test("regress/key context: parsing skips whitespace, rejects stray characters, chains Add and Set, and keeps entries, Primary, Extend, equality and text", () =>
        {
            var c = new KeyContext("  E  mode = full x ");
            Assert.SequenceEqual(new[] { new ContextEntry("E", null), new ContextEntry("mode", "full"), new ContextEntry("x", null) }, c.Entries);
            Assert.Equal(("E mode=full x", false), (c.ToString(), c.IsEmpty));
            Assert.Equal(new ContextEntry("E", null), c.Primary);
            Assert.Null(new KeyContext("k=v").Primary);
            Assert.True(new KeyContext().IsEmpty && new KeyContext("   ").IsEmpty);
            // These constants are invalid on purpose: the test checks the runtime FormatException that GPX0102 front-runs.
#pragma warning disable GPX0102
            Assert.Throws<FormatException>(() => new KeyContext("Editor !"));
            Assert.Throws<FormatException>(() => new KeyContext("=v"));
#pragma warning restore GPX0102
            var chained = new KeyContext().Add("a").Set("k", "v").Add("a");
            Assert.Equal("a k=v", chained.ToString());
            chained.Extend(new KeyContext("b k=w a"));
            Assert.Equal("a k=v b", chained.ToString(), "Extend adds only new keys");
            KeyContext converted = "a k=v b";
            Assert.True(converted.Equals(chained) && converted.GetHashCode() == chained.GetHashCode(), "equal contexts, equal hashes");
            Assert.False(converted.Equals(new KeyContext("a b k=v")), "order matters");
        });

        t.Test("regress/context predicate: whitespace anywhere, precedence and left associativity, Not text, and errors for a lone ! or a missing operand", () =>
        {
            var a = new KeyBindingContextPredicate.Identifier("a");
            var b = new KeyBindingContextPredicate.Identifier("b");
            var c = new KeyBindingContextPredicate.Identifier("c");
            Assert.Equal(P("a&&b||c"), P("  a && b ||  c "));
            Assert.Equal(new KeyBindingContextPredicate.Or(new KeyBindingContextPredicate.And(a, b), c), P("a && b || c"));
            Assert.Equal(new KeyBindingContextPredicate.Or(a, new KeyBindingContextPredicate.And(b, c)), P("a || b && c"));
            Assert.Equal(new KeyBindingContextPredicate.Or(new KeyBindingContextPredicate.Or(a, b), c), P("a || b || c"));
            Assert.Equal(new KeyBindingContextPredicate.Descendant(new KeyBindingContextPredicate.Descendant(a, b), c), P("a > b > c"));
            Assert.Equal(new KeyBindingContextPredicate.Not(new KeyBindingContextPredicate.Or(a, b)), P("! ( a || b )"));
            Assert.Equal(("!a", "!(a || b)"), (P("!a").ToString(), P("!(a||b)").ToString()));
            foreach (var bad in new[] { "!", "! ", "a &&", "(a", "a b", "== b", "a ==" })
                Assert.Throws<FormatException>(() => P(bad));
            // "!=" where an operand is due is no Not: the error names the '!'.
            foreach (var bad in new[] { "!=", "a && !=", "!=b" })
            {
                var e = Assert.Throws<FormatException>(() => P(bad));
                Assert.True(e.Message.Contains("unexpected character '!'"), $"{bad}: {e.Message}");
            }
        });

        t.Test("regress/context predicate: an empty path matches nothing, == needs the value, and Not and nested descendants look at the right levels", () =>
        {
            Assert.False(P("a").Eval([]) || P("!a").Eval([]) || P("a > b").Eval([]), "empty path");
            Assert.Null(P("a").DepthOf([]));
            Assert.False(P("mode == full").Eval(Ctx("x mode=split")), "another value");
            Assert.False(P("mode == full").Eval(Ctx("x")), "missing key");
            // !(a > b) is false wherever a > b holds on some prefix of the path.
            Assert.False(P("!(a > b)").Eval(Ctx("a", "b", "c")));
            Assert.True(P("!(a > b)").Eval(Ctx("b", "a")));
            // The child of a descendant only sees the levels below the parent's match.
            Assert.False(P("a > (a > b)").Eval(Ctx("a", "b")));
            Assert.True(P("a > (a > b)").Eval(Ctx("a", "a", "b")));
            Assert.True(P("a > !a").Eval(Ctx("a", "b")));
            Assert.False(P("a > !a").Eval(Ctx("a", "a")));
            // Or on the superset side, either half covering the other predicate.
            Assert.True(P("a || b").IsSuperset(P("b")) && P("a || b").IsSuperset(P("a")) && !P("a || b").IsSuperset(P("c")));
        });

        t.Test("regress/context predicate: a predicate type the keymap does not know holds nowhere, so its negation holds everywhere", () =>
        {
            var own = new OwnPredicate();
            Assert.False(own.Eval(Ctx("a", "b")), "own predicate");
            Assert.Null(own.DepthOf(Ctx("a", "b")));
            Assert.True(new KeyBindingContextPredicate.Not(own).Eval(Ctx("a", "b")), "its negation");
        });

        t.Test("regress/input handler: a platform input handler that does not say otherwise is not a secure field", () =>
            Assert.False(((IPlatformInputHandler)new PlainHandler()).IsSecure, "the default IsSecure"));
    }

    // Implements only what the interface requires, so IsSecure is its default.
    sealed class PlainHandler : IPlatformInputHandler
    {
        public Utf16Selection? SelectedTextRange(bool ignoreDisabledInput) => null;
        public Utf16Range? MarkedTextRange() => null;
        public string? TextForRange(Utf16Range range, out Utf16Range adjustedRange) { adjustedRange = range; return null; }
        public void ReplaceTextInRange(Utf16Range? replacementRange, string text) { }
        public void ReplaceAndMarkTextInRange(Utf16Range? range, string newText, Utf16Range? newSelectedRange) { }
        public void UnmarkText() { }
        public Bounds? BoundsForRange(Utf16Range range) => null;
        public int? CharacterIndexForPoint(Point point) => null;
        public bool AcceptsTextInput => true;
    }

    // The predicate record is public and abstract, so an app can derive its own.
    sealed record OwnPredicate : KeyBindingContextPredicate;
}
