using Gpx.Headless;
using Gpx.Testing;

namespace Gpx.Core.Tests;

/// <summary>Property tests that pin bugs where a cached view or reused layout showed stale content. Each compares the cached
/// window with a reference that redraws everything, or with the model it shows, and names its fixing commit.</summary>
static class RegressCachedPropertyTests
{
    sealed class Model { public float Width = 12; }

    public static void Register(TestRegistry tests) => tests.Group("regress", g =>
    {
        // 633da17. Steps stay where the list's prepaint keeps the scroll position, so render order cannot matter: a Bottom list
        // starts at its end and follows the tail, and the readout shows only the getter under test.
        g.Test("cached-list-readout: a cached view reading list scroll state shows what a full redraw shows", () => Prop.ForAll(r => (
                Bottom: r.Bool(),
                Steps: r.List(1, 6, x => (Kind: x.Int(0, 1), Index: x.Int(0, 17), Offset: x.Float(0, 19), Dy: x.Float(-120, -1)))),
            c => SameFrames(cached =>
            {
                var cx = TestAppContext.New(new Size(120, 80));
                var state = new ListState(20, c.Bottom ? ListAlignment.Bottom : ListAlignment.Top);
                var readout = cx.New(() => new FnView((_, _, _) => Ui.Div().SizeFull()
                    .Bg(c.Bottom ? new Rgba(state.IsFollowingTail ? 1 : 0, 0, 0.5f, 1) : new Rgba(state.LogicalScrollTop.ItemIndex / 20f, 1, 0.5f, 1))));
                var window = cx.OpenWindow(() => new FnView((_, _, _) => Ui.Div().SizeFull().Flex().FlexRow()
                    .Child(Ui.List(state, (_, _, _) => Ui.Div().H(20)).W(60).H(40))
                    .Child(cached ? readout.ToAnyView().Cached(s => s.Size(40)) : Ui.Div().Size(40).Child(readout.ToAnyView())))).Window;
                var steps = c.Steps.Select(s => (Action)(() =>
                {
                    if (s.Kind == 0) state.ScrollTo(new ListOffset(s.Index, s.Offset)); else state.ScrollBy(s.Dy);
                })).ToList();
                return (cx, window, steps, null);
            }), cases: 40));

        // a29df8d
        g.Test("cached-scroll-readout: a cached view reading a scroll offset before its container attaches shows what a full redraw shows", () =>
            Prop.ForAll(r => (ReadoutFirst: r.Bool(), Offsets: r.List(1, 5, x => x.Float(-40, 0))),
            c => SameFrames(cached =>
            {
                var cx = TestAppContext.New(new Size(100, 40));
                var scroll = new ScrollHandle();
                var readout = cx.New(() => new FnView((_, _, _) => Ui.Div().SizeFull().Bg(new Rgba(-scroll.Offset.Y / 40f, 0.25f, 0.5f, 1))));
                var window = cx.OpenWindow(() => new FnView((_, _, _) =>
                {
                    IIntoElement view = cached ? readout.ToAnyView().Cached(s => s.W(40).H(40)) : Ui.Div().W(40).H(40).Child(readout.ToAnyView());
                    var container = Ui.Div().W(60).H(40).OverflowYScroll().TrackScroll(scroll).Child(Ui.Div().H(80));
                    var root = Ui.Div().SizeFull().Flex();
                    return c.ReadoutFirst ? root.Child(view).Child(container) : root.Child(container).Child(view);
                })).Window;
                var steps = c.Offsets.Select(y => (Action)(() => scroll.Offset = new Point(0, y))).ToList();
                return (cx, window, steps, null);
            }), cases: 40));

        // ac8eadc
        g.Test("cached-opacity: a cached view under a translucent div, list, uniform list or image fallback replays at that opacity", () =>
            Prop.ForAll(r => (Wrapper: r.Int(0, 3), Opacities: r.List(1, 4, x => x.Pick(1f, 0.5f, 0.25f, x.Float(0.1f, 1)))),
            c => SameFrames(cached =>
            {
                var cx = TestAppContext.New(new Size(100, 100));
                float opacity = 1;
                var list = new ListState(1);
                var image = ImageSource.Bytes("regress-opacity-fallback", []);
                if (c.Wrapper == 3)
                {
                    cx.Platform.ImageDecoder = _ => null;
                    cx.Update(app => app.PreloadImage(image));
                    cx.RunUntilParked();
                }
                var pane = cx.New(() => new FnView((_, _, _) => Ui.Div().Size(30).FlexNone().Bg(new Rgba(0.9f, 0.2f, 0.1f, 1))));
                IIntoElement Embed() => cached ? pane.ToAnyView().Cached(s => s.Size(30).FlexNone()) : pane.ToAnyView();
                IIntoElement Wrapper() => c.Wrapper switch
                {
                    0 => Ui.Div().Size(40).FlexNone().Bg(Rgba.Black).Opacity(opacity).Child(Embed()),
                    1 => Ui.List(list, (_, _, _) => Embed()).Size(40).FlexNone().Opacity(opacity),
                    2 => Ui.UniformList("wrapper", 1, (range, _, _) => range.Select(_ => Embed())).Size(40).FlexNone().Opacity(opacity),
                    _ => Ui.Img(image).Size(40).FlexNone().Opacity(opacity).WithFallback(Embed),
                };
                var handle = cx.OpenWindow(() => new FnView((_, _, _) => Ui.Div().SizeFull().Bg(Rgba.White).Child(Wrapper())));
                var steps = c.Opacities.Select(o => (Action)(() => { opacity = o; cx.Update(handle.RootView.Notify); })).ToList();
                return (cx, handle.Window, steps, null);
            }), cases: 40));

        // 26a4d43. The window with replay off is the reference; a scroll that moves the rows must still run the hidden or invisible
        // container's prepaint, so its handle keeps the bounds the reference computes.
        g.Test("scroll-move-replay: a cached row holding a hidden or invisible scroll container keeps its handle and pixels as without replay", () =>
            Prop.ForAll(r => (Hidden: r.Bool(), Row: r.Int(0, 5), Offsets: r.List(1, 5, x => (float)x.Int(-60, 0))),
            c => SameFrames(replay =>
            {
                var cx = TestAppContext.New(new Size(300, 200));
                var outer = new ScrollHandle();
                var inner = new ScrollHandle();
                var rows = Enumerable.Range(0, 8).Select(i => cx.New(() => new FnView((_, _, _) =>
                {
                    var row = Ui.Div().W(240).H(40).Flex().Gap(4).P(4).Bg(new Rgba(i / 8f, 0.4f, 0.6f, 1));
                    if (i != c.Row) return row.Child(Ui.Div().W(24).H(24).Bg(Rgba.White));
                    var container = Ui.Div().W(20).H(20).OverflowYScroll().TrackScroll(inner).Child(Ui.Div().W(20).H(30).Bg(Rgba.Black));
                    return row.Child(c.Hidden ? container.Hidden() : container.Invisible());
                }))).ToList();
                var window = cx.OpenWindow(() => new FnView((_, _, _) => Ui.Div().SizeFull().Child(Ui.Div().W(280).H(180).OverflowYScroll()
                    .TrackScroll(outer).FlexCol().Gap(4).Children(rows.Select(v => v.ToAnyView().Cached(s => s.W(240).H(40).FlexNone())))))).Window;
                window.CachedViewReplay = replay;
                var steps = c.Offsets.Select(y => (Action)(() => outer.Offset = new Point(0, y))).ToList();
                return (cx, window, steps, () => inner.Bounds.ToString());
            }), cases: 40));

        // 633da17. Setting RemSize schedules no frame, so every step scrolls to a new offset or notifies the root.
        g.Test("cached-rem: a cached view after a rem change and a scroll or notify shows what a full redraw shows", () =>
            Prop.ForAll(r => r.List(1, 5, x => (Rem: (float)x.Int(8, 32), Scroll: x.Bool(), Offset: (float)x.Int(-50, -1))),
            changes => SameFrames(replay =>
            {
                var cx = TestAppContext.New(new Size(120, 80));
                var scroll = new ScrollHandle();
                var pane = cx.New(() => new FnView((_, _, _) => Ui.Div().SizeFull().Bg(new Rgba(0.9f, 0.1f, 0.1f, 1))
                    .Child(Ui.Div().W(Length.Rems(2)).H(Length.Rems(1)).Bg(new Rgba(0.1f, 0.8f, 0.2f, 1)))));
                var handle = cx.OpenWindow(() => new FnView((_, _, _) => Ui.Div().SizeFull().Flex().FlexRow()
                    .Child(Ui.Div().W(60).H(40).OverflowYScroll().TrackScroll(scroll).Children(Enumerable.Range(0, 3)
                        .Select(i => Ui.Div().H(30).Bg(new Rgba(0.2f, i / 3f, 0.9f, 1)))))
                    .Child(pane.ToAnyView().Cached(s => s.Size(40)))));
                var window = handle.Window;
                window.CachedViewReplay = replay;
                var steps = changes.Select(ch => (Action)(() =>
                {
                    window.RemSize = ch.Rem;
                    if (ch.Scroll) scroll.Offset = new Point(0, scroll.Offset.Y == ch.Offset ? 0 : ch.Offset); else cx.Update(handle.RootView.Notify);
                })).ToList();
                return (cx, window, steps, null);
            }), cases: 40));

        // 1baa7aa
        g.Test("layout-reuse: a top-level keyed measure that reads an entity always lays out at the entity's current value", () =>
            Prop.ForAll(r => r.List(1, 6, x => (Tick: x.Bool(), Width: (float)x.Int(1, 90))),
            steps =>
            {
                using var cx = TestAppContext.New(new Size(150, 100));
                var source = cx.New(() => new Model());
                float measured = 0;
                var handle = cx.OpenWindow(() => new FnView((_, _, _) => new Measured(app => source.Read(app).Width, w => measured = w)));
                foreach (var (tick, width) in steps)
                {
                    if (tick) { handle.RootView.Notify(cx.App); cx.RunUntilParked(); }
                    source.Update(cx.App, (model, app) => { model.Width = width; app.Notify(); });
                    cx.RunUntilParked();
                    Assert.Equal(width, measured, $"after width {width}");
                }
            }, cases: 60));
    });

    /// <summary>Runs the same steps in a window whose views are cached (or replayed) and in one whose views are not, redrawing the
    /// reference in full with every step, and requires the same pixels, and the same probe text when given, after each.</summary>
    static void SameFrames(Func<bool, (TestAppContext Cx, Window Window, List<Action> Steps, Func<string>? Probe)> open)
    {
        var cached = Frames(true);
        var reference = Frames(false);
        for (int i = 0; i < cached.Count; i++)
        {
            string label = i == 0 ? "first frame" : $"frame after step {i}";
            Assert.True(reference[i].Pixels.AsSpan().SequenceEqual(cached[i].Pixels), $"{label}: pixels differ");
            Assert.Equal(reference[i].Probe, cached[i].Probe, $"{label}: probe");
        }

        List<(byte[] Pixels, string? Probe)> Frames(bool cachedViews)
        {
            var (cx, window, steps, probe) = open(cachedViews);
            using (cx)
            {
                cx.RunUntilParked();
                var frames = new List<(byte[] Pixels, string? Probe)> { (cx.Capture(window)!.Pixels, probe?.Invoke()) };
                foreach (var step in steps)
                {
                    step();
                    if (!cachedViews) window.Refresh();
                    cx.RunUntilParked();
                    frames.Add((cx.Capture(window)!.Pixels, probe?.Invoke()));
                }
                return frames;
            }
        }
    }

    sealed class Measured(Func<App, float> width, Action<float> laidOut) : Element<bool, bool>
    {
        public override (LayoutId, bool) RequestLayout(GlobalElementId? id, Window window, App app) =>
            (window.RequestMeasuredLayout(new Style(), app, (_, _, _, cx) => new Size(width(cx), 10), "stable"), true);

        public override bool Prepaint(GlobalElementId? id, Bounds bounds, ref bool layout, Window window, App app)
        {
            laidOut(bounds.Size.Width);
            return true;
        }

        public override void Paint(GlobalElementId? id, Bounds bounds, ref bool layout, ref bool prepaint, Window window, App app) { }
    }
}
