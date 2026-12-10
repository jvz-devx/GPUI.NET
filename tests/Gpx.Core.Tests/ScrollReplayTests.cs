using System.Reflection;
using System.Text;
using Gpx.Headless;
using Gpx.Testing;

namespace Gpx.Core.Tests;

// Cached-view replay in frames that used to paint every cached view again: a frame after RefreshPaint replays views whose
// subtree reads only tracked state, and a scroll by whole device pixels replays views of divs moved. Every test runs the same
// steps in two windows, one with CachedViewReplay on and one with it off, and compares pixels, scene primitives, hitboxes and
// input registrations after each step.
static class ScrollReplayTests
{
    static readonly Rgba[] Palette =
    [
        Rgba.FromRgb(0x336699), Rgba.FromRgb(0x993366), Rgba.FromRgb(0x669933), Rgba.FromRgb(0x996633),
        Rgba.FromRgb(0x339999), Rgba.FromRgb(0x999933), Rgba.FromRgb(0x663399), Rgba.FromRgb(0xcc6633),
    ];
    static readonly Rgba HoverColor = Rgba.FromRgb(0xffcc00);
    static readonly FieldInfo RenderedInput = typeof(Window).GetField("_renderedInput", BindingFlags.NonPublic | BindingFlags.Instance)!;

    // One window of a pair. Views and state live per arm so the arms never share an entity.
    sealed class Arm : IDisposable
    {
        public required TestAppContext Cx;
        public Window Window = null!;
        public Entity<FnView> Root = null!;
        public readonly ScrollHandle Scroll = new();
        public readonly ScrollHandle InnerScroll = new();
        public readonly ScrollHandle RowScroll = new();
        public readonly List<Entity<FnView>> Views = [];
        public Rgba CanvasColor = Palette[0];
        public int Drops;
        public readonly List<string> Clicks = [];

        public Entity<FnView> View(Func<FnView, Window, Context<FnView>, IIntoElement> render)
        {
            var view = Cx.New(() => new FnView(render));
            Views.Add(view);
            return view;
        }

        public void Notify(Entity<FnView> view) => Cx.Update(app => view.Notify(app));
        public void Dispose() => Cx.Dispose();
    }

    sealed class Pair : IDisposable
    {
        public readonly Arm On, Off;
        readonly bool _offCulls;

        // offCulls false: the Off window also skips offscreen subtree culling (Div.CullOffscreenChildren), so it paints everything.
        public Pair(Size size, float scale, Action<Arm> setup, Func<Arm, IIntoElement> root, bool offCulls = true)
        {
            _offCulls = offCulls;
            On = Open(size, scale, setup, root, replay: true);
            Off = OnOff(() => Open(size, scale, setup, root, replay: false));
            Same("first frame");
        }

        T OnOff<T>(Func<T> action)
        {
            bool was = Div.CullOffscreenChildren;
            Div.CullOffscreenChildren = _offCulls;
            try { return action(); }
            finally { Div.CullOffscreenChildren = was; }
        }

        static Arm Open(Size size, float scale, Action<Arm> setup, Func<Arm, IIntoElement> root, bool replay)
        {
            var arm = new Arm { Cx = TestAppContext.New(size, scale) };
            setup(arm);
            var handle = arm.Cx.OpenWindow(() => new FnView((_, _, _) => root(arm)));
            arm.Window = handle.Window;
            arm.Root = handle.RootView;
            arm.Window.CachedViewReplay = replay;
            arm.Cx.RunUntilParked();
            return arm;
        }

        public int Replays => On.Window.CachedViewReplays;
        public int Moves => On.Window.CachedViewTranslations;

        public void Step(string label, Action<Arm> act)
        {
            act(On);
            On.Cx.RunUntilParked();
            long culled = Div.CulledChildren;
            OnOff(() =>
            {
                act(Off);
                Off.Cx.RunUntilParked();
                return 0;
            });
            if (!_offCulls) Assert.Equal(culled, Div.CulledChildren, $"{label}: the Off window culls nothing");
            Same(label);
        }

        public void Same(string label)
        {
            var offPixels = OnOff(() => Off.Cx.Capture(Off.Window)!.Pixels);
            Assert.True(On.Cx.Capture(On.Window)!.Pixels.AsSpan().SequenceEqual(offPixels), $"{label}: pixels differ");
            Assert.Equal(OnOff(() => SceneText(Off.Cx.Scene(Off.Window)!)), SceneText(On.Cx.Scene(On.Window)!), $"{label}: scene");
            // Culled subtrees register no bare dispatch nodes, so the count is compared only when both windows cull.
            Assert.Equal(InputText(Off.Window, _offCulls), InputText(On.Window, _offCulls), $"{label}: input");
        }

        public void Dispose()
        {
            On.Dispose();
            Off.Dispose();
        }
    }

    // Every primitive field but Order and Tile (ids that depend on frame history), per kind, plus the kinds in paint order.
    internal static string SceneText(Scene scene)
    {
        var text = new StringBuilder();
        var order = new List<(uint Order, char Kind)>();
        foreach (var s in scene.Shadows.AsSpan())
            Add('S', s.Order, $"{s.Bounds}{s.ContentMask}{s.CornerRadii}{s.Color}{s.BlurRadius}");
        foreach (var q in scene.Quads.AsSpan())
            Add('Q', q.Order, $"{q.Bounds}{q.ContentMask}{q.Background}{q.BorderColor}{q.CornerRadii}{q.BorderWidths}{q.BorderStyle}");
        foreach (var u in scene.Underlines.AsSpan())
            Add('U', u.Order, $"{u.Bounds}{u.ContentMask}{u.Color}{u.Thickness}{u.Wavy}");
        foreach (var m in scene.MonochromeSprites.AsSpan())
            Add('M', m.Order, $"{m.Bounds}{m.ContentMask}{m.Color}");
        foreach (var p in scene.PolychromeSprites.AsSpan())
            Add('P', p.Order, $"{p.Bounds}{p.ContentMask}{p.CornerRadii}{p.Opacity}{p.Grayscale}");
        foreach (var i in scene.InsetShadows.AsSpan())
            Add('I', i.Order, $"{i.Bounds}{i.ContentMask}{i.CornerRadii}{i.Color}{i.BlurRadius}{i.HoleBounds}{i.HoleCornerRadii}");
        foreach (var p in scene.Paths.AsSpan()) Add('A', p.Order, $"{p.Bounds}{p.ContentMask}{p.VertexCount}");
        foreach (var f in scene.Surfaces.AsSpan()) Add('F', f.Order, $"{f.Bounds}{f.ContentMask}");
        order.Sort();
        text.Append('\n');
        foreach (var (_, kind) in order) text.Append(kind);
        return text.ToString();

        void Add(char kind, uint at, string fields)
        {
            text.Append(kind).Append(fields).Append('\n');
            order.Add((at, kind));
        }
    }

    static void SameTree(Pair pair, string label)
    {
        AccessibilityTree on = pair.On.Window.AccessibilityTree, off = pair.Off.Window.AccessibilityTree;
        Assert.True(on.Nodes.Count > 0, $"{label}: the tree has nodes");
        Assert.True(on.SameAs(off), $"{label}: accessibility trees differ\non:\n{string.Join("\n", on.Nodes)}\noff:\n{string.Join("\n", off.Nodes)}");
    }

    // Hitbox geometry in order (ids differ between the arms), registration counts and what the mouse hovers.
    internal static string InputText(Window window, bool dispatch = true)
    {
        var input = (InputFrame)RenderedInput.GetValue(window)!;
        var text = new StringBuilder();
        foreach (var hitbox in input.Hitboxes) text.Append(hitbox.Bounds).Append('|').Append(hitbox.ContentMask).Append('|').Append(hitbox.Behavior).Append(';');
        var snapshot = window.InputSnapshot();
        text.Append($"\nlisteners={input.MouseListeners.Count} cursors={input.Cursors.Count} watches={input.HoverWatches.Count}");
        text.Append($" dispatch={(dispatch ? input.Dispatch.Count : -1)} tabs={window.TabOrder.Count} hovered={snapshot.HoveredHitboxes.Count} cursor={snapshot.Cursor}");
        return text.ToString();
    }

    // A row of divs and text: background, border, rounded corners, a hover color and a clipped child.
    static Div Row(int index, int value) => Ui.Div().W(240).H(40).Flex().Gap(4).P(4).Bg(Palette[(index + value) % Palette.Length])
        .Border(2).BorderColor(Palette[(index + 3) % Palette.Length]).Rounded(6)
        .Child(Ui.Div().W(24).H(24).Bg(Palette[(index + 5) % Palette.Length]).Hover(s => s.Bg(HoverColor)))
        .Child(Ui.Div().W(60).H(28).OverflowHidden().Child(Ui.Div().W(90).H(12).Bg(Palette[(index + 6) % Palette.Length])))
        .Child($"row {index}");

    // A row of divs only (what a scroll can move): the Row without its text, plus a pointer-cursor dot and a half-transparent box.
    // Every size and offset is an even number of pixels, so the layout is exact at scale 1.5 too.
    static Div DivRow(int index, int value) => Ui.Div().W(240).H(40).Flex().Gap(4).P(4).Bg(Palette[(index + value) % Palette.Length])
        .Border(2).BorderColor(Palette[(index + 3) % Palette.Length]).Rounded(6)
        .Child(Ui.Div().W(24).H(24).Bg(Palette[(index + 5) % Palette.Length]).Hover(s => s.Bg(HoverColor)))
        .Child(Ui.Div().W(60).H(28).OverflowHidden().Child(Ui.Div().W(90).H(12).Bg(Palette[(index + 6) % Palette.Length])))
        .Child(Ui.Div().W(20).H(20).Rounded(10).Bg(Palette[(index + 7) % Palette.Length]).CursorPointer())
        .Child(Ui.Div().W(30).H(16).Opacity(0.5f).Bg(Palette[(index + 2) % Palette.Length]));

    static IEnumerable<IIntoElement> CachedRows(Arm arm) => arm.Views.Select(v => (IIntoElement)v.ToAnyView().Cached(s => s.W(240).H(40).FlexNone()));

    // A scrolling column of cached rows, 280x180 at the window origin.
    static Div Column(Arm arm, ScrollHandle scroll, IEnumerable<IIntoElement> rows) =>
        Ui.Div().Id("column").W(280).H(180).OverflowYScroll().TrackScroll(scroll).FlexCol().Gap(4).Children(rows);

    static void Offset(Pair pair, float y) => pair.Step($"offset {y}", arm => arm.Scroll.Offset = new Point(0, y));

    public static void Register(TestRegistry tests) => tests.Group("scroll replay", tests =>
    {
        tests.Test("a RefreshPaint frame replays cached views of divs and text and paints what a window without replay paints", () =>
        {
            using var pair = new Pair(new Size(300, 200), 1, arm =>
            {
                for (int i = 0; i < 3; i++)
                {
                    int index = i;
                    arm.View((view, _, _) => Row(index, view.Value));
                }
            }, arm => Ui.Div().SizeFull().FlexCol().Gap(4).Children(arm.Views.Select(v => v.ToAnyView().Cached(s => s.W(240).H(40).FlexNone()))));

            int replays = pair.Replays;
            for (int i = 0; i < 3; i++) pair.Step($"RefreshPaint {i}", arm => arm.Window.RefreshPaint());
            Assert.Equal(replays + 9, pair.Replays, "three views replay in each of three RefreshPaint frames");
            pair.Step("hover the first row's swatch", arm => arm.Cx.SimulateMouseMove(new Point(20, 20), window: arm.Window));
            pair.Step("RefreshPaint while hovered", arm => arm.Window.RefreshPaint());
            pair.Step("leave", arm => arm.Cx.SimulateMouseMove(new Point(290, 190), window: arm.Window));
            pair.Step("notify the second row", arm =>
            {
                arm.Cx.Update(app => arm.Views[1].Update(app, (view, cx) => { view.Value++; cx.Notify(); }));
            });
            replays = pair.Replays;
            pair.Step("RefreshPaint after the notify", arm => arm.Window.RefreshPaint());
            Assert.Equal(replays + 3, pair.Replays, "all three views replay again");
            pair.Step("RefreshPaint absorbed by a full frame", arm =>
            {
                arm.Window.RefreshPaint();
                arm.Notify(arm.Root);
            });
        });

        tests.Test("a RefreshPaint frame paints a cached view with other elements again; its pure siblings replay", () =>
        {
            using var pair = new Pair(new Size(200, 100), 1, arm =>
            {
                arm.View((_, _, _) => Ui.Canvas(static (_, _, _) => true, (bounds, _, window, _) => window.PaintQuad(Ui.Fill(bounds, arm.CanvasColor))).Size(40));
                arm.View((_, _, _) => Row(1, 0));
            }, arm => Ui.Div().SizeFull().Flex().Child(arm.Views[0].ToAnyView().Cached(s => s.Size(40)))
                .Child(arm.Views[1].ToAnyView().Cached(s => s.W(240).H(40))));

            foreach (var color in Palette.Skip(1).Take(3))
            {
                int replays = pair.Replays;
                pair.Step($"canvas color {color}", arm =>
                {
                    arm.CanvasColor = color;   // not tracked: only a repaint shows it
                    arm.Window.RefreshPaint();
                });
                Assert.Equal(replays + 1, pair.Replays, "only the row replays");
                Assert.Equal(color, pair.On.Cx.Capture(pair.On.Window)!.GetPixel(10, 10), "the canvas shows the new color");
            }
        });

        tests.Test("a RefreshPaint frame during a drag paints cached views again", () =>
        {
            using var pair = new Pair(new Size(300, 120), 1, arm => arm.View((_, _, _) => Row(2, 0)),
                arm => Ui.Div().SizeFull().FlexCol()
                    .Child(Ui.Div().Flex()
                        .Child(Ui.Div().Id("source").W(60).H(30).Bg(Palette[0]).OnDrag("payload", (_, _, _, app) => app.New(() => new FnView((_, _, _) => Ui.Empty()))))
                        .Child(Ui.Div().Id("target").W(60).H(30).Bg(Palette[1]).OnDrop<string>((_, _, _) => arm.Drops++)))
                    .Child(arm.Views[0].ToAnyView().Cached(s => s.W(240).H(40))));

            pair.Step("press", arm => arm.Cx.SimulateMouseDown(new Point(10, 10), window: arm.Window));
            pair.Step("start the drag", arm => arm.Cx.SimulateMouseMove(new Point(30, 10), MouseButton.Left, window: arm.Window));
            Assert.NotNull(pair.On.Window.ActiveDrag, "dragging");
            int replays = pair.Replays;
            pair.Step("RefreshPaint while dragging", arm => arm.Window.RefreshPaint());
            Assert.Equal(replays, pair.Replays, "no replay during a drag");
            pair.Step("drop", arm =>
            {
                arm.Cx.SimulateMouseMove(new Point(80, 10), MouseButton.Left, window: arm.Window);
                arm.Cx.SimulateMouseUp(new Point(80, 10), window: arm.Window);
            });
            Assert.Equal(1, pair.On.Drops);
            replays = pair.Replays;
            pair.Step("RefreshPaint after the drop", arm => arm.Window.RefreshPaint());
            Assert.Equal(replays + 1, pair.Replays, "the row replays once the drag ended");
        });

        tests.Test("a view painted while input nodes were collected or an inspector was attached does not replay afterwards", () =>
        {
            using var pair = new Pair(new Size(300, 120), 1, arm => arm.View((_, _, _) => Row(3, 0)),
                arm => Ui.Div().SizeFull().Child(arm.Views[0].ToAnyView().Cached(s => s.W(240).H(40))));

            pair.Step("collect input nodes", arm => { arm.Window.CollectInputNodes = true; arm.Window.RefreshPaint(); });
            int replays = pair.Replays;
            pair.Step("stop collecting, RefreshPaint", arm => { arm.Window.CollectInputNodes = false; arm.Window.RefreshPaint(); });
            Assert.Equal(replays, pair.Replays, "the record painted while collecting does not replay");
            pair.Step("RefreshPaint", arm => arm.Window.RefreshPaint());
            Assert.Equal(replays + 1, pair.Replays, "the record painted after it does");

            pair.Step("attach an inspector", arm => { arm.Window.Inspector = new RecordingInspector(true); arm.Window.RefreshPaint(); });
            replays = pair.Replays;
            pair.Step("detach it, RefreshPaint", arm => { arm.Window.Inspector = null; arm.Window.RefreshPaint(); });
            Assert.Equal(replays, pair.Replays, "the record painted under the inspector does not replay");
            pair.Step("notify the root", arm => arm.Notify(arm.Root));
            Assert.Equal(replays + 1, pair.Replays, "the next record does");
        });

        foreach (var scale in new[] { 1f, 1.5f, 2f })
            tests.Test($"a whole-pixel scroll at scale {scale.ToString(System.Globalization.CultureInfo.InvariantCulture)} replays cached div rows moved and paints what a window without replay paints", () =>
            {
                using var pair = new Pair(new Size(300, 200), scale, arm =>
                {
                    for (int i = 0; i < 12; i++)
                    {
                        int index = i;
                        arm.View((view, _, _) => DivRow(index, view.Value));
                    }
                }, arm => Ui.Div().SizeFull().Child(Column(arm, arm.Scroll, CachedRows(arm))));

                pair.Step("park the mouse outside the column", arm => arm.Cx.SimulateMouseMove(new Point(290, 190), window: arm.Window));
                foreach (var y in new[] { -14f, -28f, -42f, -28f, -2f })
                {
                    int before = pair.Moves;
                    Offset(pair, y);
                    Assert.True(pair.Moves > before, $"offset {y}: rows moved without painting again");
                }
                // Long jumps: rows that cross the column's edge or jump from inside it to outside paint again.
                foreach (var y in new[] { -100f, -344f, -330f, 0f }) Offset(pair, y);
                for (int i = 0; i < 3; i++) pair.Step($"wheel down {i}", arm => arm.Cx.SimulateScroll(new Point(100, 100), new Point(0, -20), window: arm.Window));
                pair.Step("wheel up", arm => arm.Cx.SimulateScroll(new Point(100, 100), new Point(0, 34), window: arm.Window));
                pair.Step("hover a moved row's swatch", arm => arm.Cx.SimulateMouseMove(new Point(20, 30), window: arm.Window));
                pair.Step("onto a moved row's pointer dot", arm => arm.Cx.SimulateMouseMove(new Point(110, 30), window: arm.Window));
                Assert.Equal(CursorStyle.PointingHand, pair.On.Window.InputSnapshot().Cursor, "the moved dot sets the cursor");
                pair.Step("scroll under the mouse", arm => arm.Scroll.Offset = arm.Scroll.Offset + new Point(0, -44));
                pair.Step("leave", arm => arm.Cx.SimulateMouseMove(new Point(290, 190), window: arm.Window));
                pair.Step("notify a row", arm => arm.Cx.Update(app => arm.Views[3].Update(app, (view, cx) => { view.Value++; cx.Notify(); })));
                Offset(pair, -60);
                pair.Step("RefreshPaint", arm => arm.Window.RefreshPaint());
                Offset(pair, -16);
            });

        tests.Test("a scroll by part of a device pixel, or of rows off the exact pixel grid, paints moved rows again", () =>
        {
            // (scale, offset step, space above the column): a 1px space puts the rows at y = 4/3 + 44k at scale 1.5, where moving the
            // painted floats is not exact even though steps of 2px are whole device pixels.
            foreach (var (scale, step, space) in new[] { (1f, 0.5f, 0f), (1.5f, 1f, 0f), (2f, 0.25f, 0f), (1.5f, 2f, 1f) })
            {
                using var pair = new Pair(new Size(300, 200), scale, arm =>
                {
                    for (int i = 0; i < 6; i++)
                    {
                        int index = i;
                        arm.View((view, _, _) => DivRow(index, view.Value));
                    }
                }, arm => Ui.Div().SizeFull().FlexCol().Child(Ui.Div().H(space).FlexNone()).Child(Column(arm, arm.Scroll, CachedRows(arm)).FlexNone()));
                int moves = pair.Moves;
                for (int i = 1; i <= 3; i++) Offset(pair, -step * i);
                Assert.Equal(moves, pair.Moves, $"scale {scale}, steps of {step}, space {space}: no moved replay");
            }
        });

        tests.Test("rows with text, listeners, shadows or a hovered hitbox under the mouse paint again; their div siblings move", () =>
        {
            using var pair = new Pair(new Size(300, 200), 1, arm =>
            {
                for (int i = 0; i < 10; i++)
                {
                    int index = i;
                    arm.View((view, _, _) => (index % 5) switch
                    {
                        1 => DivRow(index, view.Value).Child("text"),
                        2 => DivRow(index, view.Value).Id($"row{index}").OnClick((_, _, _) => arm.Clicks.Add($"row{index}")),
                        3 => DivRow(index, view.Value).ShadowSm(),
                        _ => DivRow(index, view.Value),
                    });
                }
            }, arm => Ui.Div().SizeFull().Child(Column(arm, arm.Scroll, CachedRows(arm))));

            pair.Step("park the mouse outside", arm => arm.Cx.SimulateMouseMove(new Point(290, 190), window: arm.Window));
            int moves = pair.Moves;
            Offset(pair, -14);
            Offset(pair, -28);
            Assert.True(pair.Moves > moves, "the plain rows move");
            pair.Step("click the row with a listener", arm => arm.Cx.SimulateClick(new Point(150, 70), window: arm.Window));
            Assert.Equal("row2", string.Join(",", pair.On.Clicks), "the click reaches the row under the mouse");
            Assert.Equal(string.Join(",", pair.Off.Clicks), string.Join(",", pair.On.Clicks));
            pair.Step("hover row 4's swatch", arm => arm.Cx.SimulateMouseMove(new Point(20, 160), window: arm.Window));
            Offset(pair, -18);
            Offset(pair, -16);
            pair.Step("click after the scrolls", arm => arm.Cx.SimulateClick(new Point(150, 104), window: arm.Window));
            Assert.Equal("row2,row2", string.Join(",", pair.On.Clicks), "both clicks landed on the listener row");
            Assert.Equal(string.Join(",", pair.Off.Clicks), string.Join(",", pair.On.Clicks));
        });

        tests.Test("cached rows holding a hidden or invisible scroll container paint again and keep its scroll handle current", () =>
        {
            // A hidden scroll container registers no wheel listener, but its prepaint still writes its bounds into the handle.
            foreach (var hidden in new[] { false, true })
            {
                string mode = hidden ? "display none" : "visibility hidden";
                Div Container(Div div) => hidden ? div.Hidden() : div.Invisible();
                using var pair = new Pair(new Size(300, 200), 1, arm =>
                {
                    for (int i = 0; i < 8; i++)
                    {
                        int index = i;
                        arm.View((view, _, _) => index switch
                        {
                            1 => DivRow(index, view.Value).Child(Container(Ui.Div().W(20).H(20).OverflowYScroll().TrackScroll(arm.RowScroll)
                                .Child(Ui.Div().W(20).H(12).Bg(HoverColor)).Child(Ui.Div().W(20).H(12).Bg(HoverColor)))),
                            3 => DivRow(index, view.Value).Child(Container(Ui.Div().Id("hidden-scroll").W(20).H(20).OverflowYScroll()
                                .Child(Ui.Div().W(20).H(30).Bg(HoverColor)))),
                            _ => DivRow(index, view.Value),
                        });
                    }
                }, arm => Ui.Div().SizeFull().Child(Column(arm, arm.Scroll, CachedRows(arm))));

                pair.Step("park the mouse outside the column", arm => arm.Cx.SimulateMouseMove(new Point(290, 190), window: arm.Window));
                foreach (var y in new[] { -14f, -28f, -6f })
                {
                    int before = pair.Moves;
                    Offset(pair, y);
                    Assert.True(pair.Moves > before, $"{mode}, offset {y}: the plain rows move");
                    Assert.Equal(pair.Off.RowScroll.Bounds, pair.On.RowScroll.Bounds, $"{mode}, offset {y}: scroll handle bounds");
                    Assert.Equal(pair.Off.RowScroll.ChildrenCount, pair.On.RowScroll.ChildrenCount, $"{mode}, offset {y}: scroll handle items");
                    for (int item = 0; item < pair.Off.RowScroll.ChildrenCount; item++)
                        Assert.Equal(pair.Off.RowScroll.BoundsForItem(item), pair.On.RowScroll.BoundsForItem(item), $"{mode}, offset {y}: item {item} bounds");
                }

                // Every row holds an untracked one (its handle lives in element state): no row moves.
                using var all = new Pair(new Size(300, 200), 1, arm =>
                {
                    for (int i = 0; i < 8; i++)
                    {
                        int index = i;
                        arm.View((view, _, _) => DivRow(index, view.Value).Child(Container(Ui.Div().Id("hidden-scroll").W(20).H(20).OverflowYScroll()
                            .Child(Ui.Div().W(20).H(30).Bg(HoverColor)))));
                    }
                }, arm => Ui.Div().SizeFull().Child(Column(arm, arm.Scroll, CachedRows(arm))));
                all.Step("park the mouse outside the column", arm => arm.Cx.SimulateMouseMove(new Point(290, 190), window: arm.Window));
                int moves = all.Moves;
                foreach (var y in new[] { -14f, -28f, -6f }) Offset(all, y);
                Assert.Equal(moves, all.Moves, $"{mode}: rows with a scroll container paint again instead of moving");
            }
        });

        tests.Test("culling, moved replay and the incremental accessibility tree together match a window without culling or replay", () =>
        {
            // One scrolling column holds a cached clipped list (culled rows, list items with nodes), plain rows the column culls,
            // cached div rows that move, and a cached row with a button node. The Off window neither culls nor replays.
            foreach (var scale in new[] { 1f, 2f })
            {
                string at = $"scale {scale}";
                using var pair = new Pair(new Size(300, 200), scale, arm =>
                {
                    arm.View((view, _, _) => Ui.Div().Id("list").W(240).H(120).FlexCol().OverflowHidden().Role(AccessibilityRole.List)
                        .AriaLabel($"list {view.Value}").Children(Enumerable.Range(0, 30).Select(i =>
                        {
                            var item = Ui.Div().Id(i).W(240).H(10).FlexNone().Bg(Palette[(i + view.Value) % Palette.Length]);
                            return i % 5 == 0 ? item.Role(AccessibilityRole.ListItem).AriaLabel($"item {i}") : item;
                        })));
                    for (int i = 1; i <= 4; i++)
                    {
                        int index = i;
                        arm.View((view, _, _) => DivRow(index, view.Value));
                    }
                    arm.View((view, _, _) => DivRow(5, view.Value).Id("button").Role(AccessibilityRole.Button).AriaLabel("row button")
                        .OnClick((_, _, _) => arm.Clicks.Add("button")));
                }, arm => Ui.Div().SizeFull().Child(Ui.Div().Id("column").W(280).H(180).OverflowYScroll().TrackScroll(arm.Scroll).FlexCol().Gap(4)
                    .Child(arm.Views[0].ToAnyView().Cached(s => s.W(240).H(120).FlexNone()))
                    .Children(Enumerable.Range(0, 12).Select(i => Ui.Div().W(240).H(10).FlexNone().Bg(Palette[i % Palette.Length])))
                    .Children(CachedRows(arm).Skip(1))), offCulls: false);

                pair.Step($"{at}: accessibility on", arm => arm.Window.AccessibilityActive = true);
                pair.Step($"{at}: park the mouse outside the column", arm => arm.Cx.SimulateMouseMove(new Point(290, 190), window: arm.Window));
                SameTree(pair, $"{at}: first tree");
                long culled = Div.CulledChildren;
                int moves = pair.Moves, replays = pair.Replays;
                foreach (var y in new[] { -14f, -28f, -120f, -134f, -200f, -214f, -220f, -6f })
                {
                    Offset(pair, y);
                    SameTree(pair, $"{at}, offset {y}");
                }
                Assert.True(Div.CulledChildren > culled, $"{at}: the On window culls");
                Assert.True(pair.Moves > moves, $"{at}: div rows move");
                Assert.True(pair.Replays > replays, $"{at}: cached views replay");
                pair.Step($"{at}: RefreshPaint", arm => arm.Window.RefreshPaint());
                SameTree(pair, $"{at}: RefreshPaint");
                pair.Step($"{at}: relabel the list", arm => arm.Cx.Update(app => arm.Views[0].Update(app, (view, cx) => { view.Value++; cx.Notify(); })));
                SameTree(pair, $"{at}: relabelled");
                Offset(pair, -328);   // the bottom: the button row is in view
                SameTree(pair, $"{at}: offset -328");
                pair.Step($"{at}: click the button through its accessibility action", arm =>
                {
                    var node = Assert.NotNull(arm.Window.AccessibilityTree.Nodes.FirstOrDefault(n => n.Label == "row button"), $"{at}: button node");
                    Assert.True(arm.Cx.Update(app => arm.Window.PerformAccessibilityAction(node.Id, AccessibilityAction.Click, app)), $"{at}: click action");
                });
                Assert.Equal("button", string.Join(",", pair.On.Clicks), $"{at}: the button's click action reaches its listener");
                Assert.Equal(string.Join(",", pair.Off.Clicks), string.Join(",", pair.On.Clicks));
                pair.Step($"{at}: wheel up", arm => arm.Cx.SimulateScroll(new Point(100, 100), new Point(0, 60), window: arm.Window));
                SameTree(pair, $"{at}: wheel up");
            }
        });

        tests.Test("nested scrolls, a nested cached view and overlays paint what a window without replay paints", () =>
        {
            foreach (var scale in new[] { 1f, 1.5f, 2f })
            {
                using var pair = new Pair(new Size(300, 200), scale, arm =>
                {
                    for (int i = 0; i < 8; i++)
                    {
                        int index = i;
                        arm.View((view, _, _) => index switch
                        {
                            2 => DivRow(index, view.Value).Child(Ui.Deferred(Ui.Anchored().Child(Ui.Div().W(30).H(12).Bg(HoverColor)))),
                            4 => Ui.Div().W(240).H(40).Child(arm.Views[0].ToAnyView().Cached(s => s.W(240).H(40))),
                            _ => DivRow(index, view.Value),
                        });
                    }
                }, arm => Ui.Div().SizeFull()
                    .Child(Ui.Div().Id("outer").W(290).H(190).OverflowYScroll().TrackScroll(arm.Scroll).FlexCol()
                        .Child(Ui.Div().W(280).H(20).FlexNone().Bg(Palette[2]))
                        .Child(Column(arm, arm.InnerScroll, CachedRows(arm).Skip(1)).H(120).FlexNone())
                        .Child(Ui.Div().W(280).H(200).FlexNone().Bg(Palette[3])))
                    .Child(Ui.Deferred(Ui.Div().Absolute().Top(40).Left(150).W(80).H(40).Bg(Palette[4]).Hover(s => s.Bg(HoverColor)))));

                pair.Step("park the mouse outside", arm => arm.Cx.SimulateMouseMove(new Point(296, 196), window: arm.Window));
                int moves = pair.Moves;
                foreach (var y in new[] { -14f, -28f, -86f, -44f })
                    pair.Step($"inner offset {y}", arm => arm.InnerScroll.Offset = new Point(0, y));
                Assert.True(pair.Moves > moves, $"scale {scale}: rows in the inner column move");
                foreach (var y in new[] { -10f, -24f, -4f })
                    pair.Step($"outer offset {y}", arm => arm.Scroll.Offset = new Point(0, y));
                pair.Step("both", arm => { arm.Scroll.Offset = new Point(0, -12); arm.InnerScroll.Offset = new Point(0, -100); });
                pair.Step("onto the overlay", arm => arm.Cx.SimulateMouseMove(new Point(170, 50), window: arm.Window));
                pair.Step("inner offset under the overlay", arm => arm.InnerScroll.Offset = new Point(0, -58));
                pair.Step("wheel the inner column", arm => arm.Cx.SimulateScroll(new Point(40, 60), new Point(0, -14), window: arm.Window));
                pair.Step("wheel the outer column", arm => arm.Cx.SimulateScroll(new Point(40, 180), new Point(0, 8), window: arm.Window));
                pair.Step("RefreshPaint", arm => arm.Window.RefreshPaint());
            }
        });
    });
}
