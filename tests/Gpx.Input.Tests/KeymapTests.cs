namespace Gpx.Input.Tests;

sealed record Undo : IAction;
sealed record Alpha : IAction;
sealed record Beta : IAction;
sealed record Gamma : IAction;
sealed record Top : IAction;
sealed record MoveBy(int Lines) : IAction;

static class KeymapTests
{
    internal static Keymap Map(params KeyBinding[] bindings)
    {
        var map = new Keymap();
        map.Add(bindings);
        return map;
    }

    internal static List<KeyContext> Ctx(params string[] s) => s.Select(KeyContext.Parse).ToList();
    internal static List<Keystroke> Ks(string s) => s.Split(' ').Select(Keystroke.Parse).ToList();

    public static void Register(TestRegistry t) => t.Group("keymap", t =>
    {
        t.Test("parse/keystrokes: aliases, canonical modifier order, named keys and the '-' key round-trip; secondary- is cmd on macOS and ctrl on Windows/Linux, in Keystroke.Parse and KeyBinding (GPUI keystroke.rs)", () =>
        {
            var k = Keystroke.Parse("cmd-shift-z");
            Assert.True(k.Modifiers.Platform && k.Modifiers.Shift && !k.Modifiers.Control && k.Key == "z", "cmd-shift-z");
            Assert.Equal("shift-cmd-z", k.ToString(), "canonical order ctrl, alt, shift, cmd, fn");
            Assert.Equal(Keystroke.Parse("super-option-control-left"), Keystroke.Parse("ctrl-alt-cmd-left"), "aliases super/option/control");
            Assert.Equal("-", Keystroke.Parse("ctrl--").Key, "the minus key");
            foreach (var s in new[] { "enter", "ctrl-a", "alt-left", "shift-tab", "ctrl-alt-shift-cmd-fn-f12", "cmd--", "pageup", "space" })
                Assert.Equal(s, Keystroke.Parse(s).ToString(), "round trip " + s);
            Assert.Null(Keystroke.Parse("ctrl-a").KeyChar, "parsed keystrokes carry no KeyChar (bindings match on Key)");

            var mac = Keystroke.Parse("secondary-shift-p", secondaryIsPlatform: true);
            Assert.True(mac.Modifiers.Platform && mac.Modifiers.Shift && !mac.Modifiers.Control, "mac: cmd-shift-p, got " + mac);
            Assert.Equal("shift-cmd-p", mac.ToString());
            var other = Keystroke.Parse("secondary-k", secondaryIsPlatform: false);
            Assert.True(other.Modifiers.Control && !other.Modifiers.Platform, "windows/linux: ctrl-k, got " + other);
            Assert.Equal("ctrl-k", other.ToString());
            Assert.Equal(OperatingSystem.IsMacOS(), Keystroke.Parse("secondary-a").Modifiers.Platform, "default follows the host OS");
            Assert.Equal("secondary", Keystroke.Parse("secondary").Key, "a lone 'secondary' is a key name, not a modifier");

            // A KeyBinding resolves secondary- per OS: the host by default, explicitly for another OS's keymap.
            var host = new KeyBinding("secondary-k", new Alpha());
            Assert.Equal(OperatingSystem.IsMacOS() ? "cmd-k" : "ctrl-k", host.Keystrokes[0].ToString());
            Assert.Equal("cmd-k", new KeyBinding("secondary-k", new Alpha(), null, secondaryIsPlatform: true).Keystrokes[0].ToString());
            Assert.Equal("ctrl-shift-z", new KeyBinding("secondary-shift-z", new Alpha(), null, secondaryIsPlatform: false).Keystrokes[0].ToString());
            Assert.Equal("ctrl-k ctrl-s", string.Join(" ", new KeyBinding("secondary-k secondary-s", new Alpha(), null, false).Keystrokes));
        });

        t.Test("context/parse identifiers and pairs", () =>
        {
            var c = KeyContext.Parse("Notes view = split  draft");
            Assert.True(c.Contains("Notes")); Assert.True(c.Contains("draft"));
            Assert.Equal("split", c.Get("view"));
            Assert.Equal("Notes view=split draft", c.ToString());
        });
        t.Test("predicate/identifier, ==, !=, !, &&, ||, descendant >; DepthOf picks the deepest matching level", () =>
        {
            var ed = Ctx("Shell", "Sidebar", "Notes view=split");
            Assert.True(KeyBindingContextPredicate.Parse("Notes").Eval(ed));
            Assert.False(KeyBindingContextPredicate.Parse("Sidebar").Eval(ed), "identifier checks the innermost context only");
            Assert.True(KeyBindingContextPredicate.Parse("view == split").Eval(ed));
            Assert.False(KeyBindingContextPredicate.Parse("view != split").Eval(ed));
            Assert.True(KeyBindingContextPredicate.Parse("view != single").Eval(ed));
            Assert.True(KeyBindingContextPredicate.Parse("Notes && view == split").Eval(ed));
            Assert.True(KeyBindingContextPredicate.Parse("Browser || Notes").Eval(ed));
            Assert.False(KeyBindingContextPredicate.Parse("!Notes").Eval(ed));
            Assert.False(KeyBindingContextPredicate.Parse("!Shell").Eval(ed), "! fails when an ancestor matches");
            Assert.True(KeyBindingContextPredicate.Parse("!Browser").Eval(ed));
            Assert.True(KeyBindingContextPredicate.Parse("(Browser || Notes) && !draft").Eval(ed));

            var path = Ctx("Shell", "Sidebar", "Notes");
            Assert.True(KeyBindingContextPredicate.Parse("Shell > Notes").Eval(path));
            Assert.True(KeyBindingContextPredicate.Parse("Sidebar > Notes").Eval(path));
            Assert.False(KeyBindingContextPredicate.Parse("Notes > Sidebar").Eval(path));
            Assert.False(KeyBindingContextPredicate.Parse("Browser > Notes").Eval(path));

            Assert.Equal(2, KeyBindingContextPredicate.Parse("Sidebar").DepthOf(path));
            Assert.Null(KeyBindingContextPredicate.Parse("Browser").DepthOf(Ctx("Shell")));
        });
        t.Test("predicate/precedence and errors", () =>
        {
            Assert.Equal("row > (cell && editing)", KeyBindingContextPredicate.Parse("row > cell && editing").ToString());
            Assert.Equal("menu || (cell && editing)", KeyBindingContextPredicate.Parse("menu || cell && editing").ToString());
            Assert.True(KeyBindingContextPredicate.Parse("row > cell && editing") is KeyBindingContextPredicate.Descendant, "> binds loosest");
            // These constants are invalid on purpose: the test checks the runtime FormatException that GPX0102 front-runs.
#pragma warning disable GPX0102
            Assert.Throws<FormatException>(() => KeyBindingContextPredicate.Parse("cell &&"));
            Assert.Throws<FormatException>(() => KeyBindingContextPredicate.Parse("(cell"));
            Assert.Throws<FormatException>(() => KeyBindingContextPredicate.Parse("view == (split)"));
            var lhs = Assert.Throws<FormatException>(() => KeyBindingContextPredicate.Parse("(cell && editing) == split"));
#pragma warning restore GPX0102
            Assert.True(lhs.Message.Contains("left side of =="), lhs.Message);
        });
        t.Test("binding/Classify: a prefix is partial, the full sequence completes, a mismatch or overrun is none; a shifted char matches via KeyChar", () =>
        {
            var binding = new KeyBinding("g g", new Alpha());
            var stroke = Keystroke.Parse("g");
            var other = Keystroke.Parse("x");
            Assert.Equal(KeySequenceMatch.None, binding.Classify([other]));
            Assert.Equal(KeySequenceMatch.Partial, binding.Classify([]));
            Assert.Equal(KeySequenceMatch.Partial, binding.Classify([stroke]));
            Assert.Equal(KeySequenceMatch.Complete, binding.Classify([stroke, stroke]));
            Assert.Equal(KeySequenceMatch.None, binding.Classify([stroke, other]));
            Assert.Equal(KeySequenceMatch.None, binding.Classify([stroke, stroke, stroke]));

            var b = new KeyBinding("cmd-k left", new Alpha());
            Assert.Equal(KeySequenceMatch.Partial, b.Classify(Ks("cmd-k")));
            Assert.Equal(KeySequenceMatch.Complete, b.Classify(Ks("cmd-k left")));
            Assert.Equal(KeySequenceMatch.None, b.Classify(Ks("cmd-j")));
            Assert.Equal(KeySequenceMatch.None, b.Classify(Ks("cmd-k left right")));

            var shifted = new KeyBinding("?", new Alpha());
            Assert.Equal(KeySequenceMatch.Complete, shifted.Classify([new Keystroke(new Modifiers(Shift: true), "/", "?")]));
        });
        t.Test("resolve/deeper context wins, later binding wins at same depth", () =>
        {
            var km = Map(new KeyBinding("ctrl-a", new Alpha()), new KeyBinding("ctrl-a", new Beta(), "Pane"), new KeyBinding("ctrl-a", new Gamma(), "Editor"));
            var (b, pending) = km.BindingsForInput(Ks("ctrl-a"), Ctx("Workspace", "Pane", "Editor"));
            Assert.False(pending);
            Assert.SequenceEqual(new[] { "Gamma", "Alpha", "Beta" }, b.Select(x => x.Action.GetType().Name), "global counts as deepest; later added first");
            // Focused on Pane: "Pane" matches at the same depth as a global binding, so the later-added one (Beta) wins.
            var (b2, _) = km.BindingsForInput(Ks("ctrl-a"), Ctx("Workspace", "Pane"));
            Assert.SequenceEqual(new[] { "Beta", "Alpha" }, b2.Select(x => x.Action.GetType().Name));
            var (b3, _) = km.BindingsForInput(Ks("ctrl-a"), Ctx("Workspace"));
            Assert.SequenceEqual(new[] { "Alpha" }, b3.Select(x => x.Action.GetType().Name));
        });
        t.Test("resolve/multi-stroke pending then complete", () =>
        {
            var km = Map(new KeyBinding("g", new Alpha()), new KeyBinding("g g", new Top())); // the longer binding is newer
            var (b, pending) = km.BindingsForInput(Ks("g"), Ctx("Editor"));
            Assert.True(pending, "a longer binding keeps input pending");
            Assert.Equal(1, b.Count);
            var (b2, p2) = km.BindingsForInput(Ks("g g"), Ctx("Editor"));
            Assert.False(p2); Assert.Equal("Top", b2[0].Action.GetType().Name);
        });
        t.Test("resolve/later single-stroke binding beats older multi-stroke", () =>
        {
            var km = Map(new KeyBinding("g g", new Top()), new KeyBinding("g", new Alpha()));
            km.Add(new KeyBinding("g", new Beta())); // added later than "g g" → no longer pending
            // "g g" index 0 < first complete match index (2): ignored for pending
            var (b, pending) = km.BindingsForInput(Ks("g"), Ctx("Editor"));
            Assert.False(pending);
            Assert.Equal("Beta", b[0].Action.GetType().Name);
        });
        t.Test("resolve/NoAction disables lower precedence", () =>
        {
            var km = Map(new KeyBinding("cmd-w", new Alpha()), new KeyBinding("cmd-w", new NoAction(), "Editor"));
            var (b, _) = km.BindingsForInput(Ks("cmd-w"), Ctx("Editor"));
            Assert.Equal(0, b.Count);
            var (b2, _) = km.BindingsForInput(Ks("cmd-w"), Ctx("Pane"));
            Assert.Equal(1, b2.Count);
        });
        t.Test("registry+json/keymap file with args, null and errors", () =>
        {
            var reg = new ActionRegistry();
            reg.Register("editor::Undo", () => new Undo());
            reg.Register("editor::MoveBy", args => new MoveBy(args?.GetProperty("lines").GetInt32() ?? 1));
            var errors = new List<string>();
            var list = KeymapFile.Parse("""
                [ // comment
                  { "bindings": { "cmd-z": "editor::Undo" } },
                  { "context": "Editor", "bindings": { "ctrl-k up": ["editor::MoveBy", {"lines": 3}], "cmd-z": null, "cmd-q": "nope::Missing" } },
                ]
                """, reg, errors);
            Assert.Equal(3, list.Count);
            Assert.Equal(new MoveBy(3), list[1].Action);
            Assert.True(list[2].Action is NoAction);
            Assert.Equal("Editor", list[1].Context);
            Assert.Equal(1, errors.Count);
            Assert.True(errors[0].Contains("nope::Missing"), errors[0]);
        });
    });
}
