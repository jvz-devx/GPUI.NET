using Gpx;
using Gpx.Testing;

namespace Gpx.Input.Tests;

sealed record Undo : IAction;
sealed record Redo : IAction;
sealed record Alpha : IAction;
sealed record Beta : IAction;
sealed record Gamma : IAction;
sealed record Top : IAction;
sealed record MoveBy(int Lines) : IAction;

static class KeymapTests
{
    static List<KeyContext> Ctx(params string[] s) => s.Select(KeyContext.Parse).ToList();
    static List<Keystroke> Ks(string s) => s.Split(' ').Select(Keystroke.Parse).ToList();

    public static void Register(TestRegistry t) => t.Group("keymap", t =>
    {
        t.Test("parse/secondary- is cmd on macOS and ctrl on Windows/Linux (GPUI keystroke.rs)", () =>
        {
            var mac = Keystroke.Parse("secondary-shift-p", secondaryIsPlatform: true);
            Assert.True(mac.Modifiers.Platform && mac.Modifiers.Shift && !mac.Modifiers.Control, "mac: cmd-shift-p, got " + mac);
            Assert.Equal("shift-cmd-p", mac.ToString());
            var other = Keystroke.Parse("secondary-k", secondaryIsPlatform: false);
            Assert.True(other.Modifiers.Control && !other.Modifiers.Platform, "windows/linux: ctrl-k, got " + other);
            Assert.Equal("ctrl-k", other.ToString());
            Assert.Equal(OperatingSystem.IsMacOS(), Keystroke.Parse("secondary-a").Modifiers.Platform, "default follows the host OS");
            Assert.Equal("secondary", Keystroke.Parse("secondary").Key, "a lone 'secondary' is a key name, not a modifier");
        });

        t.Test("context/parse identifiers and pairs", () =>
        {
            var c = KeyContext.Parse("Editor mode = full  vim");
            Assert.True(c.Contains("Editor")); Assert.True(c.Contains("vim"));
            Assert.Equal("full", c.Get("mode"));
            Assert.Equal("Editor mode=full vim", c.ToString());
        });
        t.Test("predicate/identifier, ==, !=, !, &&, ||", () =>
        {
            var ed = Ctx("Workspace", "Pane", "Editor mode=full");
            Assert.True(KeyBindingContextPredicate.Parse("Editor").Eval(ed));
            Assert.False(KeyBindingContextPredicate.Parse("Pane").Eval(ed), "identifier checks the innermost context only");
            Assert.True(KeyBindingContextPredicate.Parse("mode == full").Eval(ed));
            Assert.False(KeyBindingContextPredicate.Parse("mode != full").Eval(ed));
            Assert.True(KeyBindingContextPredicate.Parse("mode != auto").Eval(ed));
            Assert.True(KeyBindingContextPredicate.Parse("Editor && mode == full").Eval(ed));
            Assert.True(KeyBindingContextPredicate.Parse("Terminal || Editor").Eval(ed));
            Assert.False(KeyBindingContextPredicate.Parse("!Editor").Eval(ed));
            Assert.False(KeyBindingContextPredicate.Parse("!Workspace").Eval(ed), "! fails when an ancestor matches");
            Assert.True(KeyBindingContextPredicate.Parse("!Terminal").Eval(ed));
            Assert.True(KeyBindingContextPredicate.Parse("(Terminal || Editor) && !vim").Eval(ed));
        });
        t.Test("predicate/descendant >", () =>
        {
            var ed = Ctx("Workspace", "Pane", "Editor");
            Assert.True(KeyBindingContextPredicate.Parse("Workspace > Editor").Eval(ed));
            Assert.True(KeyBindingContextPredicate.Parse("Pane > Editor").Eval(ed));
            Assert.False(KeyBindingContextPredicate.Parse("Editor > Pane").Eval(ed));
            Assert.False(KeyBindingContextPredicate.Parse("Terminal > Editor").Eval(ed));
        });
        t.Test("predicate/precedence and errors", () =>
        {
            Assert.Equal("a > (b && c)", KeyBindingContextPredicate.Parse("a > b && c").ToString());
            Assert.Equal("a || (b && c)", KeyBindingContextPredicate.Parse("a || b && c").ToString());
            Assert.True(KeyBindingContextPredicate.Parse("a > b && c") is KeyBindingContextPredicate.Descendant, "> binds loosest");
            Assert.Throws<FormatException>(() => KeyBindingContextPredicate.Parse("a &&"));
            Assert.Throws<FormatException>(() => KeyBindingContextPredicate.Parse("(a"));
            Assert.Throws<FormatException>(() => KeyBindingContextPredicate.Parse("a == (b)"));
        });
        t.Test("predicate/depth_of picks deepest matching level", () =>
        {
            var p = KeyBindingContextPredicate.Parse("Pane");
            Assert.Equal(2, p.DepthOf(Ctx("Workspace", "Pane", "Editor")));
            Assert.Null(KeyBindingContextPredicate.Parse("Terminal").DepthOf(Ctx("Workspace")));
        });
        t.Test("binding/match prefix and complete", () =>
        {
            var b = new KeyBinding("cmd-k left", new Alpha());
            Assert.Equal<bool?>(true, b.Match(Ks("cmd-k")));
            Assert.Equal<bool?>(false, b.Match(Ks("cmd-k left")));
            Assert.Equal<bool?>(null, b.Match(Ks("cmd-j")));
            Assert.Equal<bool?>(null, b.Match(Ks("cmd-k left right")));
        });
        t.Test("binding/shifted char matches via KeyChar", () =>
        {
            var b = new KeyBinding("?", new Alpha());
            Assert.Equal<bool?>(false, b.Match([new Keystroke(new Modifiers(Shift: true), "/", "?")]));
        });
        t.Test("resolve/deeper context wins, later binding wins at same depth", () =>
        {
            var km = new Keymap();
            km.Add([new KeyBinding("ctrl-a", new Alpha()), new KeyBinding("ctrl-a", new Beta(), "Pane"), new KeyBinding("ctrl-a", new Gamma(), "Editor")]);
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
            var km = new Keymap();
            km.Add([new KeyBinding("g", new Alpha()), new KeyBinding("g g", new Top())]); // the longer binding is newer
            var (b, pending) = km.BindingsForInput(Ks("g"), Ctx("Editor"));
            Assert.True(pending, "a longer binding keeps input pending");
            Assert.Equal(1, b.Count);
            var (b2, p2) = km.BindingsForInput(Ks("g g"), Ctx("Editor"));
            Assert.False(p2); Assert.Equal("Top", b2[0].Action.GetType().Name);
        });
        t.Test("resolve/later single-stroke binding beats older multi-stroke", () =>
        {
            var km = new Keymap();
            km.Add([new KeyBinding("g g", new Top()), new KeyBinding("g", new Alpha())]);
            km.Add(new KeyBinding("g", new Beta())); // added later than "g g" → no longer pending
            // "g g" index 0 < first complete match index (2): ignored for pending
            var (b, pending) = km.BindingsForInput(Ks("g"), Ctx("Editor"));
            Assert.False(pending);
            Assert.Equal("Beta", b[0].Action.GetType().Name);
        });
        t.Test("resolve/NoAction disables lower precedence", () =>
        {
            var km = new Keymap();
            km.Add([new KeyBinding("cmd-w", new Alpha()), new KeyBinding("cmd-w", new NoAction(), "Editor")]);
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
