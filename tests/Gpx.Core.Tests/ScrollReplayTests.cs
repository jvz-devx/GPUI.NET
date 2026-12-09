using System.Reflection;
using System.Text;
using Gpx.Headless;
using Gpx.Testing;

namespace Gpx.Core.Tests;

// Cached-view replay in frames that used to paint every cached view again: a frame after RefreshPaint replays views whose
// subtree reads only tracked state. Every test runs the same steps in two windows, one with CachedViewReplay on and one with it
// off, and compares pixels, scene primitives, hitboxes and input registrations after each step.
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
        public readonly List<Entity<FnView>> Views = [];
        public Rgba CanvasColor = Palette[0];
        public int Drops;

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

        public Pair(Size size, float scale, Action<Arm> setup, Func<Arm, IIntoElement> root)
        {
            On = Open(size, scale, setup, root, replay: true);
            Off = Open(size, scale, setup, root, replay: false);
            Same("first frame");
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

        public void Step(string label, Action<Arm> act)
        {
            act(On);
            On.Cx.RunUntilParked();
            act(Off);
            Off.Cx.RunUntilParked();
            Same(label);
        }

        public void Same(string label)
        {
            Assert.True(On.Cx.Capture(On.Window)!.Pixels.AsSpan().SequenceEqual(Off.Cx.Capture(Off.Window)!.Pixels), $"{label}: pixels differ");
            Assert.Equal(SceneText(Off.Cx.Scene(Off.Window)!), SceneText(On.Cx.Scene(On.Window)!), $"{label}: scene");
            Assert.Equal(InputText(Off.Window), InputText(On.Window), $"{label}: input");
        }

        public void Dispose()
        {
            On.Dispose();
            Off.Dispose();
        }
    }

    // Every primitive field but Order and Tile (ids that depend on frame history), per kind, plus the kinds in paint order.
    static string SceneText(Scene scene)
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

    // Hitbox geometry in order (ids differ between the arms), registration counts and what the mouse hovers.
    static string InputText(Window window)
    {
        var input = (InputFrame)RenderedInput.GetValue(window)!;
        var text = new StringBuilder();
        foreach (var hitbox in input.Hitboxes) text.Append(hitbox.Bounds).Append('|').Append(hitbox.ContentMask).Append('|').Append(hitbox.Behavior).Append(';');
        var snapshot = window.InputSnapshot();
        text.Append($"\nlisteners={input.MouseListeners.Count} cursors={input.Cursors.Count} watches={input.HoverWatches.Count}");
        text.Append($" dispatch={input.Dispatch.Count} tabs={window.TabOrder.Count} hovered={snapshot.HoveredHitboxes.Count} cursor={snapshot.Cursor}");
        return text.ToString();
    }

    // A row of divs and text: background, border, rounded corners, a hover color and a clipped child.
    static Div Row(int index, int value) => Ui.Div().W(240).H(40).Flex().Gap(4).P(4).Bg(Palette[(index + value) % Palette.Length])
        .Border(2).BorderColor(Palette[(index + 3) % Palette.Length]).Rounded(6)
        .Child(Ui.Div().W(24).H(24).Bg(Palette[(index + 5) % Palette.Length]).Hover(s => s.Bg(HoverColor)))
        .Child(Ui.Div().W(60).H(28).OverflowHidden().Child(Ui.Div().W(90).H(12).Bg(Palette[(index + 6) % Palette.Length])))
        .Child($"row {index}");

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
    });
}
