using Gpx;
using Gpx.DevTools;
using Gpx.Headless;
using Gpx.Styling;
using Gpx.Testing;
using static Gpx.Ui;

namespace Gpx.DevTools.Tests;

sealed class TestView(Func<Window, Context<TestView>, IIntoElement> render) : IRender<TestView>
{
    public IIntoElement Render(Window window, Context<TestView> cx) => render(window, cx);
}

/// <summary>A known tree: root (padding 20) > card (100x50, accent background, focusable, clickable) > label text.</summary>
sealed class Fixture
{
    public readonly TestAppContext Cx;
    public readonly Window Window;
    public FocusHandle? Focus;
    public int Clicks;
    public Rgba CardColor;

    public Fixture()
    {
        Cx = TestAppContext.New(new Size(600, 400));
        var h = Cx.OpenWindow(() => new TestView((w, c) =>
        {
            Focus ??= c.FocusHandle().TabStop(true);
            CardColor = c.Theme().Colors.Accent;
            return Div().Id("root").Size(Length.Full).P(Length.Px(20)).Bg(Rgba.FromRgb(0xffffff))
                .Child(Div().Id("card").W(Length.Px(100)).H(Length.Px(50)).P(Length.Px(8)).Bg(CardColor).KeyContext("Card")
                    .TrackFocus(Focus).OnClick((_, _, _) => Clicks++)
                    .Child(Text("label")));
        }));
        Cx.SimulateWindowActivation(true);
        Window = Cx.Window!;
    }

    public void Frame() { Window.Refresh(); Cx.RunUntilParked(); Cx.Draw(); }
}

static class InspectorTests
{
#if DEBUG
    sealed class Sample : IRender<Sample>
    {
        public int Value, Renders;
        public IIntoElement Render(Window window, Context<Sample> cx)
        {
            Renders++;
            return Div().Id("sample").Size(60).Bg(Value == 0 ? Rgba.Black : Rgba.White).Child(Value.ToString());
        }
    }

    static WindowHandle<TestView> OpenSample(TestAppContext cx, Entity<Sample> child, int interval) =>
        cx.OpenWindow((w, app) =>
        {
            w.ViewReuse = true;
            w.Diagnostics.CheckViewReuse = interval;
            return app.New(() => new TestView((_, _) => Div().SizeFull().Child(child)));
        });
#endif

    static (int R, int G, int B, int A) Px(RgbaImage img, int x, int y)
    {
        int i = (y * img.Width + x) * 4;
        return (img.Pixels[i], img.Pixels[i + 1], img.Pixels[i + 2], img.Pixels[i + 3]);
    }

    public static void Register(TestRegistry t) => t.Group("inspector", t =>
    {
#if DEBUG
        t.Test("stale view: a missed notification leaves a warning for the inspector", () =>
        {
            using var cx = TestAppContext.New(new Size(300, 240));
            var child = cx.New(() => new Sample());
            var root = OpenSample(cx, child, 1);
            var window = root.Window;
            child.Update(cx.App, (v, _) => v.Value = 1);
            root.RootView.Notify(cx.App);
            cx.RunUntilParked();
            string warning = window.Diagnostics.LastStaleViewWarning ?? throw new AssertionException("no stale-view warning");
            foreach (var part in new[] { "Sample", "Notify()", "Observe", "quad" })
                Assert.True(warning.Contains(part, StringComparison.Ordinal), warning);
            var inspector = Inspector.Install(window);
            inspector.Activate();
            window.Refresh();
            cx.RunUntilParked();
            inspector.SelectById("sample");
            Assert.True(inspector.Rows(cx.App).Any(row => row.Section == "frame" && row.Key == "stale view" && row.Value == warning),
                "warning survives inspector activation");
        });

        t.Test("stale view: sampling checks clean renders and accepts notified changes", () =>
        {
            using var cx = TestAppContext.New(new Size(300, 240));
            var child = cx.New(() => new Sample());
            var root = OpenSample(cx, child, 2);
            int before = child.Read(cx.App).Renders;
            for (int i = 0; i < 4; i++)
            {
                root.RootView.Notify(cx.App);
                cx.RunUntilParked();
            }
            Assert.Equal(2, child.Read(cx.App).Renders - before, "sampled renders out of four eligible frames");
            child.Update(cx.App, (v, c) => { v.Value = 1; c.Notify(); });
            cx.RunUntilParked();
            root.RootView.Notify(cx.App);
            cx.RunUntilParked();
            Assert.Null(root.Window.Diagnostics.LastStaleViewWarning);
        });

        t.Test("stale view: a nested text change names the leaf, not its parent", () =>
        {
            using var cx = TestAppContext.New(new Size(300, 240));
            var child = cx.New(() => new Sample { Value = 1 });
            var parent = cx.New(() => new TestView((_, _) => Div().Size(80).Child(child)));
            var root = cx.OpenWindow((w, app) =>
            {
                w.ViewReuse = true;
                w.Diagnostics.CheckViewReuse = 1;
                return app.New(() => new TestView((_, _) => Div().SizeFull().Child(parent)));
            });
            child.Update(cx.App, (v, _) => v.Value = 2);
            root.RootView.Notify(cx.App);
            cx.RunUntilParked();
            string warning = root.Window.Diagnostics.LastStaleViewWarning ?? throw new AssertionException("no glyph warning");
            Assert.True(warning.Contains("Sample", StringComparison.Ordinal) && warning.Contains("glyph", StringComparison.Ordinal), warning);
        });
#endif

        t.Test("installed but inactive: no inspector hook, no node capture, app input untouched", () =>
        {
            var f = new Fixture();
            var ins = Inspector.Install(f.Window);
            f.Frame();
            Assert.Null(f.Window.Inspector);
            Assert.False(f.Window.CollectInputNodes, "no input node collection while inactive");
            Assert.Null(ins.LastFrame);
            f.Cx.SimulateClick(new Point(40, 40));
            Assert.Equal(1, f.Clicks);
        });

        t.Test("model: known tree -> bounds, style, theme token, constraints, scene, frame stats", () =>
        {
            var f = new Fixture();
            var ins = Inspector.Install(f.Window);
            ins.Activate();
            f.Frame();
            var frame = Assert.NotNull(ins.LastFrame);
            var card = Assert.NotNull(InspectorModel.FindById(frame.Nodes, "card"), "card node");
            Assert.Equal(new Bounds(20, 20, 100, 50), card.Bounds);
            Assert.Equal("Div", card.ElementType);
            var root = frame.Nodes[card.Parent];
            Assert.Equal("root", root.Id!.Last.ToString());
            Assert.True(card.SceneCount >= 2, $"card painted its quad and text: {card.SceneCount}");
            Assert.Equal(card.Index, ins.SelectById("card")!.Index);
            var rows = ins.Rows(f.Cx.App);
            string Row(string s, string k) => rows.FirstOrDefault(r => r.Section == s && r.Key == k)?.Value ?? throw new AssertionException($"no row {s}.{k}:\n{InspectorModel.Format(rows)}");
            Assert.Equal("x 20 y 20 w 100 h 50", Row("layout", "bounds"));
            Assert.Equal("no", Row("layout", "clipped"));
            Assert.True(Row("layout", "size").StartsWith("w 100px h 50px", StringComparison.Ordinal) || Row("layout", "size").Contains("100"), Row("layout", "size"));
            Assert.True(Row("layout", "padding").Contains('8'), Row("layout", "padding"));
            Assert.True(Row("element", "path").EndsWith("Div#root > Div#card", StringComparison.Ordinal), Row("element", "path"));
            Assert.True(Row("frame", "scene").Contains("quads"), Row("frame", "scene"));
            Assert.True(Row("frame", "nodes").Contains("elements " + frame.Nodes.Count), Row("frame", "nodes"));
            Assert.True(Row("frame", "reason").Length > 0);
            // S's provenance names the theme token of the card background.
            var tokenRows = rows.Where(r => r.Section == "tokens").ToList();
            Assert.True(tokenRows.Any(r => r.Value.Contains("Colors.Accent", StringComparison.Ordinal)), InspectorModel.Format(tokenRows));
        });

        t.Test("frame reason: a refresh with an explicit reason shows up", () =>
        {
            var f = new Fixture();
            var ins = Inspector.Install(f.Window);
            ins.Activate();
            f.Frame();
            f.Window.Refresh(new InvalidationReason(InvalidationKind.Refresh, null, "test-reason"));
            f.Cx.Draw();   // draw this invalidation directly (RunUntilParked would draw it first and leave an empty-reason frame last)
            Assert.True(ins.LastFrame!.Reasons.Any(r => r.Detail == "test-reason"), string.Join(", ", ins.LastFrame.Reasons));
        });

        t.Test("state + focus: C's per-node state and focus path join on the element id", () =>
        {
            var f = new Fixture();
            var ins = Inspector.Install(f.Window);
            ins.Activate();
            f.Frame();
            f.Cx.Update(_ => f.Focus!.Focus(f.Window)); f.Cx.RunUntilParked();
            f.Frame();
            ins.SelectById("card");
            var rows = ins.Rows(f.Cx.App);
            var focus = rows.First(r => r.Section == "state" && r.Key == "focus").Value;
            Assert.True(focus.StartsWith("focused yes", StringComparison.Ordinal), focus);
            Assert.Equal("Card", rows.First(r => r.Key == "key context").Value);
            Assert.True(rows.First(r => r.Key == "listeners").Value.Contains("Click", StringComparison.OrdinalIgnoreCase), InspectorModel.Format(rows));
            Assert.True(rows.First(r => r.Section == "focus" && r.Key == "path").Value.Contains("card"), InspectorModel.Format(rows));
        });

        t.Test("tokens: Layer and Source come from the node's Interactivity (hover preset), and the disabled flag is reported", () =>
        {
            var cx = TestAppContext.New(new Size(400, 300));
            cx.OpenWindow(() => new TestView((w, c) => Div().Id("root").Size(Length.Full).P(Length.Px(20))
                .Child(Div().Id("card").Apply(c.Theme().Card()).Hover(c.Theme().CardHover()).W(Length.Px(120)).H(Length.Px(40)))
                .Child(Div().Id("off").W(Length.Px(60)).H(Length.Px(20)).Disabled(true))));
            cx.SimulateWindowActivation(true);
            var win = cx.Window!;
            bool wasEnabled = StyleProvenance.Enabled;
            try
            {
                var ins = Inspector.Install(win);
                ins.Activate();                  // turns provenance on; the next render records the presets' names
                win.Refresh(); cx.RunUntilParked(); cx.Draw();
                cx.SimulateMouseMove(new Point(30, 30)); cx.Draw();
                ins.SelectById("card");
                var rows = ins.Rows(cx.App);
                var bg = rows.FirstOrDefault(r => r.Section == "tokens" && r.Key == "Background");
                Assert.True(bg is not null && bg.Value.Contains("Colors.SurfaceRaised", StringComparison.Ordinal)
                    && bg.Value.Contains("ThemeStyles.CardHover", StringComparison.Ordinal) && bg.Value.Contains("[hover]", StringComparison.Ordinal),
                    InspectorModel.Format(rows));
                Assert.Equal("no", rows.First(r => r.Section == "state" && r.Key == "disabled").Value);
                ins.SelectById("off");
                Assert.Equal("yes", ins.Rows(cx.App).First(r => r.Section == "state" && r.Key == "disabled").Value);
            }
            finally { StyleProvenance.Enabled = wasEnabled; }
        });

        t.Test("pick mode: hover highlights, click selects and does not reach the app; next click does", () =>
        {
            var f = new Fixture();
            var ins = Inspector.Install(f.Window);
            ins.Activate(pick: true);
            f.Frame();
            f.Cx.SimulateMouseMove(new Point(22, 22)); f.Cx.Draw();
            Assert.Equal("card", ins.Hovered?.Id?.Last.ToString());
            f.Cx.SimulateClick(new Point(22, 22)); f.Cx.Draw();
            Assert.Equal("card", ins.Selected?.Id?.Last.ToString());
            Assert.False(ins.PickMode);
            Assert.Equal(0, f.Clicks);
            f.Cx.SimulateClick(new Point(22, 22));
            Assert.Equal(1, f.Clicks);
        });

        t.Test("hotkey cmd-alt-i toggles pick mode; Escape leaves pick, then (with a selection) turns the inspector off", () =>
        {
            var f = new Fixture();
            var ins = Inspector.Install(f.Window);
            f.Frame();
            f.Cx.SimulateKeystrokes("cmd-alt-i");
            Assert.True(ins.Active && ins.PickMode);
            Assert.True(ReferenceEquals(f.Window.Inspector, ins));
            f.Cx.SimulateKeystrokes("escape");
            Assert.True(ins.Active && !ins.PickMode);
            // Active with nothing picked or selected: Escape is the app's (M2-R: an armed inspector must not eat app keys).
            var r = f.Cx.SimulateKeystroke(Keystroke.Parse("escape"));
            Assert.True(r.Propagate && ins.Active, $"escape reached the app ({r}), inspector still on");
            f.Frame();
            Assert.NotNull(ins.SelectById("card"));
            f.Cx.SimulateKeystrokes("escape");
            Assert.False(ins.Active);
            Assert.Null(f.Window.Inspector);
        });

        t.Test("overlay: selected bounds outlined in the frame; panel nodes are never picked", () =>
        {
            var f = new Fixture();
            var ins = Inspector.Install(f.Window);
            ins.Activate();
            f.Frame();
            ins.SelectById("card");
            f.Frame();
            var img = Assert.NotNull(f.Cx.Capture(), "headless capture");
            float s = img.Width / 600f;
            var edge = Px(img, (int)(20 * s) + 1, (int)(45 * s));
            Assert.True(edge.R > 200 && edge.G < 60 && edge.B > 200, $"left edge of the card is the selection color, got {edge}");
            var inner = Px(img, (int)(60 * s), (int)(62 * s));
            Assert.False(inner.R > 200 && inner.G < 60 && inner.B > 200, $"card interior is not outlined: {inner}");
            var nodes = ins.LastFrame!.Nodes;
            var mask = InspectorModel.DevToolsMask(nodes);
            Assert.True(mask.Any(m => m), "panel nodes were captured in the frame");
            var panelNode = nodes[Array.IndexOf(mask, true)];
            var p = panelNode.Bounds.Center;
            var picked = InspectorModel.Pick(nodes, p);
            Assert.True(picked is null || !mask[picked.Index], $"pick at the panel ({p}) returned {picked?.ElementType}");
        });

        t.Test("panel placement never covers the node when a free corner or band exists", () =>
        {
            var vp = new Size(1024, 700);
            var small = new Size(420, 200);
            var node = new Bounds(16, 50, 992, 58);                     // full-width row near the top (the Mac self-test case)
            var (o1, h1) = Inspector.PanelPlacement(vp, small, node);
            Assert.False(new Bounds(o1, small).Intersects(node), $"small panel at {o1}");
            Assert.Null(h1);
            var tall = new Size(420, 900);                             // taller than the window: goes below the node, capped
            var (o2, h2) = Inspector.PanelPlacement(vp, tall, node);
            Assert.NotNull(h2 is null ? null : (object)h2.Value, "height capped");
            Assert.False(new Bounds(o2, new Size(420, h2!.Value)).Intersects(node), $"tall panel at {o2} h {h2}");
            Assert.True(o2.Y + h2.Value <= vp.Height, "fits in the window");
            var bottomNode = new Bounds(16, 600, 992, 58);              // node near the bottom: panel goes above
            var (o3, h3) = Inspector.PanelPlacement(vp, tall, bottomNode);
            Assert.False(new Bounds(o3, new Size(420, h3 ?? tall.Height)).Intersects(bottomNode), $"above: {o3} h {h3}");
        });

        t.Test("long frames: the frame section shows the last frame's profile and the last long frame, and names its slowest phase", () =>
        {
            var f = new Fixture();
            var ins = Inspector.Install(f.Window);
            ins.Activate();
            Assert.True(f.Window.Diagnostics.ProfileFrames, "activating the inspector profiles frames");
            f.Window.Diagnostics.LongFrameBudget = TimeSpan.FromMilliseconds(10);
            long ticks = 1_000_000;
            FrameProfiler.TestClock = () => ticks;
            try
            {
                f.Frame();
                f.Window.OnNextFrame((_, _) => ticks += 30 * System.Diagnostics.Stopwatch.Frequency / 1000);
                f.Frame();
            }
            finally { FrameProfiler.TestClock = null; }
            ins.SelectById("card");
            var rows = ins.Rows(f.Cx.App);
            string Row(string s, string k) => rows.FirstOrDefault(r => r.Section == s && r.Key == k)?.Value ?? throw new AssertionException($"no row {s}.{k}:\n{InspectorModel.Format(rows)}");
            Assert.True(Row("frame", "profile ms").Contains("ms /", StringComparison.Ordinal), Row("frame", "profile ms"));
            Assert.True(Row("frame", "long frame ms").Contains("slowest app", StringComparison.Ordinal), Row("frame", "long frame ms"));
            ins.Deactivate();
            Assert.False(f.Window.Diagnostics.ProfileFrames, "deactivating restores the window's setting");
        });

        t.Test("deactivate detaches: no frames recorded afterwards", () =>
        {
            var f = new Fixture();
            var ins = Inspector.Install(f.Window);
            ins.Activate();
            f.Frame();
            ins.Deactivate();
            f.Frame();
            Assert.Null(ins.LastFrame);
            Assert.Null(f.Window.Inspector);
            Assert.False(f.Window.CollectInputNodes);
        });
    });
}
