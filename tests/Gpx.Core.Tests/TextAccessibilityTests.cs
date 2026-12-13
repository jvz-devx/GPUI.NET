namespace Gpx.Core.Tests;

// Plain text is in the accessibility tree: each text element becomes a StaticText node named by its text, under the nearest
// container node, unless that node names itself from its content (a button's caption, a list item, a cell, a StaticText).
// R15-NOTES dogfood: the Notes app had to repeat every status line as .Role(StaticText).AriaLabel(text) to be found.
static class TextAccessibilityTests
{
    static string Dump(AccessibilityTree t) => string.Join("; ", t.Nodes.Select(n => $"{n.Index}<{n.Parent} {n.Role}:{n.Label}"));

    static List<AccessibilityNode> Texts(AccessibilityTree t) => t.Nodes.Where(n => n.Role == AccessibilityRole.StaticText).ToList();

    static AccessibilityTree Frame(TestAppContext cx, Window w)
    {
        cx.UpdateAndDrain(_ => w.Refresh());
        return w.AccessibilityTree;
    }

    sealed class Shell : IRender<Shell>
    {
        public required IIntoElement Pane;
        public int Ticks;
        public IIntoElement Render(Window window, Context<Shell> cx) =>
            Ui.Div().SizeFull().Flex().Children(Ui.Div().W(50).H(10 + Ticks % 2), Ui.Div().W(200).H(180).Child(Pane));
    }

    public static void Register(TestRegistry tests) => tests.Group("text-a11y", tests =>
    {
        tests.Test("plain text is a StaticText node named by its whole text, under the nearest container; captions, items and labelled text are not repeated", () =>
        {
            using var cx = TestAppContext.New(new Size(400, 300));
            var w = cx.OpenWindow(() => new FnView((_, _, _) => Ui.Div().FlexCol().Children(
                Ui.Div().Child("Saved"),
                Ui.Div().W(40).TruncateText().Child("A long line that is cut off"),
                Ui.Div().Child("   "),
                Ui.Div().Id("group").Role(AccessibilityRole.Group).AriaLabel("Status").Child(Ui.Div().Child("3 of 10 notes")),
                Ui.Div().Id("save").Role(AccessibilityRole.Button).AriaLabel("Save").Child(Ui.Div().Child("Save")),
                Ui.Div().Id("item").Role(AccessibilityRole.ListItem).AriaLabel("Groceries").Child("Groceries"),
                Ui.Div().Id("count").Role(AccessibilityRole.StaticText).AriaLabel("Count: 1").Child("Count: 1")))).Window;
            w.AccessibilityActive = true;
            cx.RunUntilParked();
            var tree = w.AccessibilityTree;
            var texts = Texts(tree);
            Assert.Equal("Saved|A long line that is cut off|3 of 10 notes|Count: 1", string.Join("|", texts.Select(n => n.Label)), Dump(tree));
            Assert.Equal(-1, texts[0].Parent, "top-level text has no parent node");
            Assert.Equal("Status", tree.Nodes[texts[2].Parent].Label, "text under a group is its child");
            Assert.True(texts[3].Id.EndsWith("count", StringComparison.Ordinal), $"the labelled StaticText element is the only node for its text: {texts[3].Id}");
            Assert.True(texts[0].Bounds.Size.Width > 0 && texts[0].Bounds.Size.Height > 0, $"bounds {texts[0].Bounds}");
            Assert.Equal(AccessibilityActions.None, texts[0].Actions);
            Assert.False(texts[0].Id == texts[1].Id, "each text has its own id");
        });

        tests.Test("text nodes keep their ids and objects over unchanged frames; changed text keeps its id; collection off exports nothing", () =>
        {
            string status = "Edited";
            using var cx = TestAppContext.New(new Size(400, 300));
            var w = cx.OpenWindow(() => new FnView((_, _, _) => Ui.Div().Id("root").W(300).FlexCol().Children(
                Ui.Div().Child("Notes"), Ui.Div().Child(status), Ui.Div().Id("panel").Child("Ready")))).Window;
            Assert.Equal(0, w.AccessibilityTree.Nodes.Count, "nothing while collection is off");
            w.AccessibilityActive = true;
            cx.RunUntilParked();
            var first = w.AccessibilityTree;
            int events = 0;
            w.AccessibilityTreeChanged += (_, _) => events++;
            var again = Frame(cx, w);
            Assert.True(ReferenceEquals(first, again), "an unchanged frame keeps the tree instance");
            Assert.Equal(0, events);
            status = "Saved";
            var changed = Frame(cx, w);
            Assert.Equal(1, events, "changed text changes the tree once");
            Assert.Equal("Saved", changed.Nodes[1].Label);
            Assert.Equal(first.Nodes[1].Id, changed.Nodes[1].Id, "same id for the same place");
            Assert.True(ReferenceEquals(first.Nodes[0], changed.Nodes[0]) && ReferenceEquals(first.Nodes[2], changed.Nodes[2]),
                $"unchanged text nodes keep their objects: {first.Nodes[0]} / {changed.Nodes[0]}");
            Assert.True(changed.Nodes[2].Id.Contains("panel", StringComparison.Ordinal), $"a text's id is under its element's id: {changed.Nodes[2].Id}");
        });

        tests.AppTest("text in a replayed cached view stays in the tree", new Size(300, 200), cx =>
        {
            var h = cx.OpenWindow((w, app) =>
            {
                var pane = app.New(() => new FnView((v, ww, c) => Ui.Div().Id("pane").FlexCol().Children(
                    Ui.Div().Child("First line"), Ui.Div().Child("Second line"))));
                return app.New(() => new Shell { Pane = pane.ToAnyView().Cached(s => s.SizeFull()) });
            });
            var w = h.Window;
            w.AccessibilityActive = true;
            cx.RunUntilParked();
            var tree = w.AccessibilityTree;
            Assert.Equal("First line|Second line", string.Join("|", Texts(tree).Select(n => n.Label)), Dump(tree));
            int replays = w.CachedViewReplays;
            cx.UpdateAndDrain(app => h.RootView.Update(app, (s, c) => { s.Ticks++; c.Notify(); }));
            Assert.Equal(replays + 1, w.CachedViewReplays, "the pane replayed");
            Assert.True(ReferenceEquals(tree, w.AccessibilityTree), "the replayed text nodes match last frame's");
        });
    });
}
