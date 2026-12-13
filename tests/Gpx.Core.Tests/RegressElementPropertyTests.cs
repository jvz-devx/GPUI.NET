namespace Gpx.Core.Tests;

/// <summary>Property tests that pin bugs fixed in elements (lists, text, images, culling). Each names its fixing commit.</summary>
static class RegressElementPropertyTests
{
    static readonly float[] NonFinite = [float.NaN, float.PositiveInfinity, float.NegativeInfinity];

    public static void Register(TestRegistry tests) => tests.Group("regress", g =>
    {
        g.Test("element-id: caller mutations cannot change retained dictionary keys", () =>
            Prop.ForAll(r => r.List(1, 10, x => new ElementId(x.String(1, 8), x.Int(0, 100))).ToArray(), path =>
            {
                var key = new GlobalElementId(path);
                var lookup = GlobalElementId.FromPath(path);
                var state = new Dictionary<GlobalElementId, int> { [key] = 7 };
                Array.Fill(path, new ElementId("changed"));
                Assert.Equal(lookup, key);
                Assert.Equal(7, state[lookup]);
                Assert.False(key.Path is ElementId[], "the read-only path must not expose the original array");
                if (key.Path is IList<ElementId> list)
                    Assert.Throws<NotSupportedException>(() => list[0] = "changed");
                Assert.SequenceEqual(lookup.Path, key.Path);
            }));

        // A padded Workbench sidebar used to show a scrollbar even with several hundred pixels to spare.
        g.Test("scroll extent: trailing padding only scrolls when the padded content overflows", () =>
            Prop.ForAll(r => (Padding: r.Int(1, 16), Border: r.Int(0, 3), Extra: r.Int(-48, 48)), input =>
            {
                var scroll = new ScrollHandle();
                int child = 100 - 2 * (input.Padding + input.Border) + input.Extra;
                var cx = H.Window(out _, (_, _, _) => Ui.Div().Size(100).P(input.Padding).Border(input.Border)
                    .OverflowScroll().TrackScroll(scroll).Child(Ui.Div().Size(child).FlexNone()), 100, 100);
                using (cx)
                {
                    float overflow = Math.Max(0, input.Extra);
                    Assert.Equal(new Size(overflow, overflow), scroll.MaxOffset);
                    scroll.ScrollBy(new Point(-100, -100));
                    Assert.Equal(new Point(-overflow, -overflow), scroll.Offset);
                }
            }, cases: 48));

        // R11-INV counterexample: Splice shifted the logical top of an empty list past its new items, so a top-aligned list filled
        // from empty opened scrolled to its end.
        g.Test("list-splice: the logical top stays on an existing item, and a list filled from empty starts at its first item", () =>
        {
            Prop.ForAll(r => (Count: r.Int(0, 6), Ops: r.List(1, 10, x => (Op: x.Int(0, 3), A: x.Int(0, 8), B: x.Int(0, 8), Dy: x.Float(-80, 80)))), c =>
            {
                var state = new ListState(c.Count);
                foreach (var (op, a, b, dy) in c.Ops)
                {
                    int n = state.ItemCount, start = Math.Min(a, n);
                    if (op == 0) state.Splice(start, Math.Min(b, n - start), b % 4);
                    else if (op == 1) state.Splice(start, n - start, a);   // replace the tail, often the whole list
                    else if (op == 2) state.ScrollTo(new ListOffset(a, 3));
                    else state.ScrollBy(dy);
                    int top = state.LogicalScrollTop.ItemIndex;
                    Assert.True(top >= 0 && top <= Math.Max(0, state.ItemCount - 1), $"top item {top} of {state.ItemCount} after op {op}({a}, {b})");
                }
            });
            Prop.ForAll(r => r.Int(1, 60), n =>
            {
                var state = new ListState(0);
                using var cx = H.Window(out _, (_, _, _) => Ui.Div().W(Units.Px(200)).H(Units.Px(100)).Child(
                    Ui.List(state, (_, _, _) => Ui.Div().W(Units.Px(200)).H(Units.Px(20))).SizeFull()), 200, 100);
                state.Splice(0, 0, n);
                cx.RunUntilParked();
                Assert.Equal(0, state.VisibleRange.Start, $"{n} items spliced into an empty list");
            }, cases: 40);
        });

        // d4f6a98 (non-finite deltas); huge finite deltas once summed past float.MaxValue to an infinite offset
        g.Test("list-scroll: any wheel delta leaves a finite, in-range logical scroll top", () => Prop.ForAll(r => (
                Count: r.Int(1, 40),
                Heights: r.List(0, 10, x => (x.Int(0, 39), x.Float(1, 80))),
                Deltas: r.List(1, 8, x => x.Chance(0.4) ? x.Pick(NonFinite) : x.Chance(0.3) ? x.Pick(float.MaxValue, -float.MaxValue) : x.Float(-500, 500))),
            c =>
            {
                var state = new ListState(c.Count);
                foreach (var (ix, h) in c.Heights) if (ix < c.Count) state.SetHeight(ix, h);
                foreach (var dy in c.Deltas)
                {
                    var (before, following) = (state.LogicalScrollTop, state.IsFollowingTail);
                    state.ScrollBy(dy);
                    var top = state.LogicalScrollTop;
                    if (!float.IsFinite(dy)) Assert.True(top == before && state.IsFollowingTail == following, $"ScrollBy({dy}) moved {before} to {top}");
                    Assert.True(top.ItemIndex >= 0 && top.ItemIndex < c.Count, $"item {top.ItemIndex} after ScrollBy({dy})");
                    Assert.True(float.IsFinite(top.OffsetInItem) && top.OffsetInItem >= 0, $"offset {top.OffsetInItem} after ScrollBy({dy})");
                }
            }));

        // d4b5258 (non-finite sizes), 26a4d43 (negative sizes)
        g.Test("cull: a clipped list paints the same primitives with and without culling for huge, infinite and negative children", () =>
            Prop.ForAll(r =>
            {
                float size = r.Pick<Func<Gen, float>>(x => x.Float(5, 400), _ => float.MaxValue, _ => float.PositiveInfinity, x => -x.Float(1, 150))(r);
                // A negative box always gets a blurred shadow: Window.PaintShadows draws it around the box's origin (26a4d43).
                var shadow = size < 0 || r.Chance(0.5)
                    ? new BoxShadow(new Rgba(0, 0, 0, 1), new Point(r.Int(-30, 30), r.Int(-30, 30)), size < 0 ? r.Int(1, 12) : r.Int(0, 12), r.Int(-4, 8))
                    : (BoxShadow?)null;
                // Nested: the box sits in a small wrapper outside the mask and reaches back across it with a negative margin, so the
                // wrapper misses the mask and only CanCull's walk into its children can keep the box (d4b5258's descendant check).
                return (Scale: r.Pick(1f, 1.5f, 2f), Wide: r.Bool(), Size: size, Shadow: shadow, Nested: r.Chance(0.4), Rows: r.Int(3, 15));
            },
            c =>
            {
                Div Root()
                {
                    var huge = Ui.Div().FlexNone().Bg(Rgba.FromRgb(0x2040FF));
                    huge = c.Wide ? huge.H(10).W(c.Size) : huge.W(10).H(c.Size);
                    if (c.Size < 0) huge = c.Wide ? huge.MinW(-1000).Px(-60) : huge.MinH(-1000).Py(-60);
                    if (c.Shadow is { } s) huge.Shadow(s);
                    var list = Ui.Div().W(100).H(60).OverflowHidden();
                    list = c.Wide ? list.FlexCol() : list.FlexRow();
                    var second = huge;
                    if (c.Nested)
                    {
                        huge = c.Wide ? huge.Ml(-1000) : huge.Mt(-1000);
                        second = Ui.Div().Size(10).FlexNone().Child(huge);
                        second = c.Wide ? second.Ml(300) : second.Mt(300);
                    }
                    list.Child(Ui.Div().Size(10).FlexNone().Bg(Rgba.FromRgb(0x10A010))).Child(second);
                    for (int i = 0; i < c.Rows; i++) list.Child(Ui.Div().Size(10).FlexNone().Bg(new Rgba(i / 16f, 0.5f, 0.5f, 1)));
                    return Ui.Div().SizeFull().P(8).Child(list);
                }
                var culled = CullScene(true, c.Scale, Root);
                var reference = CullScene(false, c.Scale, Root);
                Same("quads", reference.Quads.AsSpan(), culled.Quads.AsSpan());
                Same("shadows", reference.Shadows.AsSpan(), culled.Shadows.AsSpan());
            }, cases: 80));

        // 9be8e87
        g.Test("image-tile: a decoded image tile fits the atlas tile limit and keeps its aspect ratio", () => Prop.ForAll(r => (
                W: r.Int(1, 300), H: r.Int(1, 300), Max: r.Int(1, 300)),
            c =>
            {
                var (size, pixels) = Window.BuildImageTile(new RgbaImage(c.W, c.H, new byte[c.W * c.H * 4]), c.Max);
                Assert.True(size.Width >= 1 && size.Height >= 1 && Math.Max(size.Width, size.Height) <= Math.Max(c.Max, 1), $"tile {size}");
                Assert.Equal(size.Width * size.Height * 4, pixels.Length);
                if (Math.Max(c.W, c.H) <= c.Max) Assert.Equal(new IntSize(c.W, c.H), size);
                else Assert.True(Math.Abs((double)size.Width * c.H - (double)size.Height * c.W) <= Math.Max(c.W, c.H), $"tile {size} for {c.W}x{c.H}");
            }));

        // dbd3f88
        g.Test("list-thread: a worker call on list or uniform-list scroll state throws and changes nothing", () => Prop.ForAll(r => (
                Op: r.Int(0, 8), Index: r.Int(-3, 12), Amount: r.Float(-200, 200), Count: r.Int(0, 12), Strategy: r.Pick(Enum.GetValues<ScrollStrategy>())),
            c =>
            {
                using var test = Gpx.Headless.TestAppContext.New();
                var window = test.OpenWindow(() => new FnView((_, _, _) => Ui.Div())).Window;
                var list = new ListState(10) { Window = window };
                list.SetHeight(0, 20);
                list.ScrollTo(new ListOffset(2, 5));
                list.ScrollToRevealItem(3);
                var uniform = new UniformListScrollHandle();
                uniform.Base.Window = window;
                uniform.ScrollToItem(2, ScrollStrategy.Center);
                var before = (list.ItemCount, list.MeasuredCount, list.LogicalScrollTop, list.IsFollowingTail, uniform.Deferred);
                Action call = c.Op switch
                {
                    0 => () => list.Reset(c.Count),
                    1 => () => list.Splice(Math.Clamp(c.Index, 0, 10), 0, c.Count),
                    2 => list.Remeasure,
                    3 => () => list.RemeasureItems(new ItemRange(c.Index, c.Index + c.Count)),
                    4 => () => list.ScrollTo(new ListOffset(c.Index, MathF.Abs(c.Amount))),
                    5 => () => list.ScrollToRevealItem(c.Index),
                    6 => () => list.ScrollBy(c.Amount == 0 ? 1 : c.Amount),
                    7 => () => uniform.ScrollToItem(c.Index, c.Strategy),
                    _ => () => uniform.ScrollToItemStrict(c.Index, c.Strategy),
                };
                RejectWorker(call);
                Assert.Equal(before, (list.ItemCount, list.MeasuredCount, list.LogicalScrollTop, list.IsFollowingTail, uniform.Deferred));
                Assert.Equal(3, list.TakeReveal());
            }, cases: 60));

        // e103686
        g.Test("scroll-thread: a worker write to a scroll handle throws and changes nothing", () => Prop.ForAll(r => (
                Op: r.Int(0, 6), Detached: r.Bool(), X: r.Float(-300, 50), Y: r.Float(-300, 50)),
            c =>
            {
                using var test = Gpx.Headless.TestAppContext.New();
                var attached = new ScrollHandle();
                var window = test.OpenWindow(() => new FnView((_, _, _) => Ui.Div().SizeFull().OverflowScroll()
                    .TrackScroll(attached).Child(Ui.Div().W(900).H(900)))).Window;
                test.RunUntilParked();
                var scroll = c.Detached ? new ScrollHandle() : attached;
                var before = (scroll.Offset, scroll.Bounds, scroll.ContentSize, scroll.Window);
                var delta = new Point(c.X, c.Y);
                Action call = c.Op switch
                {
                    0 => () => scroll.Offset = delta,
                    1 => () => scroll.SetOffsetDuringPrepaint(delta),
                    2 => () => scroll.SetLayout(new Bounds(0, 0, 10, 10), new Size(c.X + 400, c.Y + 400)),
                    3 => () => scroll.ScrollBy(delta),
                    4 => scroll.ScrollToBottom,
                    5 => () => scroll.Window = c.Detached ? window : null,
                    _ => () => scroll.Offset = new Point(-1, -1),
                };
                RejectWorker(call);
                Assert.Equal(before, (scroll.Offset, scroll.Bounds, scroll.ContentSize, scroll.Window));
            }, cases: 60));

        // db14292
        g.Test("image-cache: images shown over the decode budget settle without decoding again, and DropImage reports each", () => Prop.ForAll(r => (
                Count: r.Int(2, 5), Side: r.Int(4, 32), Budget: r.Float(0, 0.99f), Refreshes: r.Int(1, 4), Drop: r.Int(0, 31)),
            c =>
            {
                using var cx = Gpx.Headless.TestAppContext.New(seed: 2);
                int decodes = 0;
                cx.Platform.ImageDecoder = _ =>
                {
                    decodes++;
                    return new DecodedImage([new ImageFrame(new RgbaImage(c.Side, c.Side, new byte[c.Side * c.Side * 4]), TimeSpan.Zero)]);
                };
                cx.App.DecodedImageCacheBudget = (long)(c.Side * c.Side * 4L * c.Count * c.Budget);
                var sources = Enumerable.Range(0, c.Count).Select(i => ImageSource.Bytes($"regress-budget-{i}", [(byte)i])).ToArray();
                var window = cx.OpenWindow(() => new FnView((_, _, _) =>
                    Ui.Div().Children(sources.Select(s => (IIntoElement)Ui.Img(s).W(8).H(8))))).Window;
                cx.RunUntilParked();
                Assert.Equal(c.Count, decodes, "first load");
                long frames = window.FrameCount;
                for (int i = 0; i < c.Refreshes; i++) { window.Refresh(); cx.RunUntilParked(); }
                Assert.Equal(c.Count, decodes, "decodes after refreshes");
                Assert.Equal(frames + c.Refreshes, window.FrameCount, "one frame per refresh");
                var dropped = sources.Where((_, i) => (c.Drop >> i & 1) != 0).ToArray();
                foreach (var source in dropped) Assert.True(cx.App.DropImage(source), $"DropImage({source})");
                cx.RefreshAndDrain(window);
                Assert.Equal(c.Count + dropped.Length, decodes, "each dropped image decodes once more");
            }, cases: 60));

        // 8cd3c5c
        g.Test("image-thread: a worker call to the image cache or image painting throws and changes nothing", () => Prop.ForAll(r => (
                Op: r.Int(0, 5), Budget: r.Int(0, 1 << 20)),
            c =>
            {
                using var cx = Gpx.Headless.TestAppContext.New();
                var window = cx.OpenWindow(() => new FnView((_, _, _) => Ui.Div())).Window;
                var source = ImageSource.Image(new RgbaImage(2, 2, new byte[16]), "regress-thread");
                cx.App.PreloadImage(source);
                var app = cx.App;
                var before = (app.CachedImageCount, app.DecodedImageCacheBudget, app.ImageTileCacheBudget, app.ImageState(source));
                Action call = c.Op switch
                {
                    0 => () => app.PreloadImage(ImageSource.Image(new RgbaImage(1, 1, new byte[4]), "regress-thread-2")),
                    1 => () => app.DropImage(source),
                    2 => () => app.DecodedImageCacheBudget = c.Budget,
                    3 => () => window.PaintImage(new Bounds(0, 0, 2, 2), default, new RgbaImage(2, 2, new byte[16]), 7),
                    4 => () => window.PaintSvg(new Bounds(0, 0, 2, 2), "svg", [], Rgba.White),
                    _ => () => window.PaintSvg(new Bounds(0, 0, 2, 2), "svg", [], Rgba.White, null),
                };
                RejectWorker(call);
                RejectWorker(() => app.ImageTileCacheBudget = c.Budget);
                RejectWorker(app.ClearImageTileCache);
                Assert.Equal(before, (app.CachedImageCount, app.DecodedImageCacheBudget, app.ImageTileCacheBudget, app.ImageState(source)));
            }, cases: 30));

        // e0d7cd0
        g.Test("element-app: every element phase rejects the App of another application", () => Prop.ForAll(r => (
                Phase: r.Int(0, 3), Kind: r.Int(0, 2)),
            c =>
            {
                using var owner = Gpx.Headless.TestAppContext.New();
                using var other = Gpx.Headless.TestAppContext.New();
                var window = owner.OpenWindow(() => new FnView((_, _, _) => Ui.Div())).Window;
                IIntoElement element = c.Kind switch { 0 => Ui.Div().Size(4), 1 => Ui.Text("x"), _ => Ui.Div().Child(Ui.Div()) };
                var any = element.IntoElement();
                Action call = c.Phase switch
                {
                    0 => () => any.RequestLayout(window, other.App),
                    1 => () => any.Prepaint(window, other.App),
                    2 => () => any.Paint(window, other.App),
                    _ => () => any.PrepaintAt(Point.Zero, window, other.App),
                };
                var error = Assert.Throws<InvalidOperationException>(call);
                Assert.True(error.Message.Contains("different application", StringComparison.Ordinal), error.Message);
            }, cases: 40));

        // 5643e63 (Text.cs prepaint slack, E-B-text-wrap-regression)
        g.Test("text-wrap: content-sized text in flex rows stays on one line on measured and layout-reusing frames", () => Prop.ForAll(r => (
                Scale: r.Pick(1f, 1.25f, 1.5f, 2f, 3f), FontSize: r.Float(9, 20),
                Texts: r.List(1, 8, x => x.String(1, 24, "abcdefghijklmnopqrstuvwxyz0123456789"))),
            c =>
            {
                using var cx = Gpx.Headless.TestAppContext.New(new Size(500, 400));
                var texts = new List<StyledText>();
                var handle = cx.OpenWindow(() => new FnView((_, _, _) =>
                {
                    texts.Clear();
                    var root = Ui.Div().SizeFull().Flex().FlexCol().Gap2().P4().TextSize(Units.Px(c.FontSize));
                    for (int i = 0; i < c.Texts.Count; i++)
                    {
                        StyledText label = Ui.Text($"row {i}"), text = Ui.Text(c.Texts[i]);
                        texts.Add(label); texts.Add(text);
                        root.Child(Ui.Div().Flex().Gap2().Child(label).Child(text));
                    }
                    return root;
                }));
                cx.PlatformWindow(handle.Window).SimulateResize(new Size(500, 400), c.Scale);
                cx.RunUntilParked();
                var diagnostics = handle.Window.Diagnostics;
                for (int frame = 0; frame < 2; frame++)
                {
                    foreach (var text in texts)
                        Assert.Equal(1, text.Layout.Paragraphs.Sum(line => line.LineCount), $"frame {frame}: \"{text.Text}\" wrapped");
                    long reuses = diagnostics.LayoutReuses;
                    cx.UpdateAndDrain(app => handle.RootView.Notify(app));
                    Assert.Equal(reuses + 1, diagnostics.LayoutReuses, "the root notify reuses layout");
                }
            }, cases: 60));

    });

    static void RejectWorker(Action call)
    {
        var error = Task.Run(() => Assert.Throws<InvalidOperationException>(call)).GetAwaiter().GetResult();
        Assert.True(error.Message.Contains("not the main (UI) thread", StringComparison.Ordinal), error.Message);
    }

    static Scene CullScene(bool cull, float scale, Func<Div> root)
    {
        bool was = Div.CullOffscreenChildren;
        Div.CullOffscreenChildren = cull;
        try
        {
            var cx = H.Window(out _, (_, _, _) => root(), 140, 100, scale);
            using (cx) return cx.Scene()!;
        }
        finally { Div.CullOffscreenChildren = was; }
    }

    static void Same<T>(string name, ReadOnlySpan<T> reference, ReadOnlySpan<T> culled) where T : struct
    {
        Assert.Equal(reference.Length, culled.Length, $"{name} count");
        for (int i = 0; i < reference.Length; i++)
            Assert.True(EqualityComparer<T>.Default.Equals(reference[i], culled[i]), $"{name}[{i}] differs");
    }
}
