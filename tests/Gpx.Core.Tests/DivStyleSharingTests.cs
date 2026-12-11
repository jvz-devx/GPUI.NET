using Gpx.Headless;
using Gpx.Styling;
using Gpx.Testing;

namespace Gpx.Core.Tests;

static class DivStyleSharingTests
{
    static readonly Rgba Blue = Rgba.FromRgb(0x0000ff);

    public static void Register(TestRegistry tests) => tests.Group("div style sharing", tests =>
    {
        tests.Test("4000 distinct div styles stay within 2000 bytes per div on full frames",
            () => VerifyAllocations(paintOnly: false, limit: 2000));
        tests.Test("4000 distinct div styles stay within 250 bytes per div on paint-only frames",
            () => VerifyAllocations(paintOnly: true, limit: 250));
        tests.Test("divs with the same shadow preset share one cached style across frames", () =>
        {
            using var cx = TestAppContext.New(new Size(100, 40));
            Div a = null!, b = null!, plain = null!, custom = null!;
            var window = cx.OpenWindow(() => new FnView((_, _, _) =>
            {
                a = Ui.Div().Size(20).Bg(Rgba.Black).ShadowMd();
                b = Ui.Div().Size(20).Bg(Rgba.Black).ShadowMd();
                plain = Ui.Div().Size(20).Bg(Rgba.Black);
                custom = Ui.Div().Size(20).Bg(Rgba.Black).Shadow(new BoxShadow(Rgba.Black, new Point(0, 1), 2));
                return Ui.Div().FlexRow().SizeFull().Child(a).Child(b).Child(plain).Child(custom);
            })).Window;
            // Outside a frame every lookup checks the refinement against the cache the frames filled.
            Style Resolve(Div div) => window.ResolveDivBaseStyle(div.Style, null);
            var first = Resolve(a);
            Assert.True(ReferenceEquals(first, Resolve(b)), "same preset, same fields: one style");
            Assert.False(ReferenceEquals(first, Resolve(plain)), "a plain div keeps its own style");
            Assert.False(ReferenceEquals(first, Resolve(custom)), "a different shadow list misses");
            Assert.True(ReferenceEquals(new StyleRefinement().ShadowMd().BoxShadows, a.Style.BoxShadows), "presets are one shared list");
            Assert.Equal(5, cx.Scene(window)!.Shadows.Count, "2 + 2 preset layers, 1 custom; the plain div has none");

            cx.Update(_ => window.Refresh());
            cx.RunUntilParked();
            Assert.True(ReferenceEquals(first, Resolve(a)), "rebuilt divs find the style cached on the first frame");
            Assert.True(ReferenceEquals(first, Resolve(b)));
            Assert.Equal(5, cx.Scene(window)!.Shadows.Count);
            Assert.False(first.BoxShadows is BoxShadow[] or List<BoxShadow>, "a shared preset is not a mutable array or list");
        });

        tests.Test("a shadow preset adds no style allocation per div on full and paint-only frames", () =>
        {
            static Div Card(int index) => Ui.Div().W(12).H(10).Bg(Rgba.FromRgb((uint)(index % 16) * 2654435761u & 0xffffffu));
            foreach (bool paintOnly in new[] { false, true })
            {
                double plain = BytesPerDiv(2000, Card, paintOnly).Frame, shadowed = BytesPerDiv(2000, index => Card(index).ShadowMd(), paintOnly).Frame;
                Console.WriteLine($"shadowed div allocations ({(paintOnly ? "paint-only" : "full")}): {plain:F1} B/div plain, {shadowed:F1} B/div with ShadowMd");
                // Before shared presets a shadowed div built a Style (about 1 KB with its text refinement) on every full frame.
                Assert.True(shadowed - plain <= 64, $"ShadowMd adds {shadowed - plain:F1} B/div per frame; budget 64");
            }
        });

        tests.Test("focus, hover and active layers refine a copy and leave the base style shared with a sibling unchanged", () =>
        {
            using var cx = TestAppContext.New(new Size(100, 40));
            FocusHandle focus = null!;
            cx.Update(app => focus = app.FocusHandle());
            var target = Ui.Div().Id("s").Size(20).Bg(Rgba.Black).TrackFocus(focus).OnClick((_, _, _) => { })
                .Focus(s => s.Rounded(Units.Px(4))).Hover(s => s.Bg(Rgba.White)).Active(s => s.Bg(Blue));
            var window = cx.OpenWindow(() => new FnView((_, _, _) => Ui.Div().FlexRow().SizeFull()
                .Child(target).Child(Ui.Div().Size(20).Bg(Rgba.Black)))).Window;
            void Verify(Rgba color, float radius)
            {
                var quads = cx.Scene(window)!.Quads.AsSpan();
                Assert.Equal(2, quads.Length);
                Assert.Equal(color, quads[0].Background.Color0);
                Assert.Equal(Corners.All(radius), quads[0].CornerRadii);
                Assert.Equal(Rgba.Black, quads[1].Background.Color0, "the sibling keeps the shared base style");
                Assert.Equal(Corners.Zero, quads[1].CornerRadii);
            }

            cx.SimulateMouseMove(new Point(90, 30));
            Verify(Rgba.Black, 0);
            cx.Update(_ => window.Focus(focus));
            cx.RunUntilParked();
            Verify(Rgba.Black, 4);
            cx.SimulateMouseMove(new Point(10, 10));
            Verify(Rgba.White, 4);
            cx.SimulateMouseDown(new Point(10, 10));
            Verify(Blue, 4);
            cx.SimulateMouseUp(new Point(10, 10));
            Verify(Rgba.White, 4);
            cx.Update(_ => window.Blur());
            cx.RunUntilParked();
            Verify(Rgba.White, 0);
            cx.SimulateMouseMove(new Point(90, 30));
            Verify(Rgba.Black, 0);
            cx.Draw(window);
            Verify(Rgba.Black, 0);
        });

        tests.Test("state-styled divs allocate no style per frame while no state applies", () =>
        {
            // Paint-only frames keep the refinements, so the difference is what prepaint and paint allocate per div. Before,
            // any div with an active, focus or group layer refined a new Style on each call.
            static StyleRefinement Pressed(StyleRefinement s) => s.Bg(Blue);
            static Div Cell(int index) => Ui.Div().Id(index).W(24).H(20).Bg(Rgba.FromRgb((uint)(index % 16) * 2654435761u & 0xffffffu))
                .OnClick(static (_, _, _) => { });
            double plain = BytesPerDiv(1000, Cell, paintOnly: true).Frame;
            double styled = BytesPerDiv(1000, index => Cell(index).Hover(Pressed).Active(Pressed).GroupHover("g", Pressed), paintOnly: true).Frame;
            Console.WriteLine($"state-styled div allocations (paint-only): {plain:F1} B/div without state styles, {styled:F1} B/div with them");
            Assert.True(styled - plain <= 64, $"state styles add {styled - plain:F1} B/div per paint-only frame; budget 64");
        });

        tests.Test("a state style set again edits a copy, so a refinement shared with other divs keeps its values", () =>
        {
            var red = Rgba.FromRgb(0xFF0000);
            var blue = Rgba.FromRgb(0x0000FF);
            var shared = new StyleRefinement().Bg(red);
            var a = Ui.Div();
            var other = Ui.Div();
            var i = a.Interactivity;
            a.Hover(shared).Active(shared).Focus(shared).InFocus(shared).FocusVisible(shared);
            other.Hover(shared);
            foreach (var (name, style) in new[] { ("hover", i.HoverStyle), ("active", i.ActiveStyle), ("focus", i.FocusStyle), ("in-focus", i.InFocusStyle), ("focus-visible", i.FocusVisibleStyle) })
                Assert.True(ReferenceEquals(shared, style), $"{name}: the StyleRefinement overload keeps the instance");
            a.Hover(s => s.Opacity(0.5f)).Active(s => s.Bg(blue)).Focus(s => s.Opacity(0.25f)).InFocus(s => s.Opacity(0.75f))
                .FocusVisible(s => s.Bg(blue));
            Assert.Equal(red, shared.Background?.Color0, "the shared refinement keeps its background");
            Assert.Null(shared.Opacity, "the shared refinement gets no opacity");
            Assert.True(ReferenceEquals(shared, other.Interactivity.HoverStyle), "another div's state style is untouched");
            foreach (var (name, style) in new[] { ("hover", i.HoverStyle), ("active", i.ActiveStyle), ("focus", i.FocusStyle), ("in-focus", i.InFocusStyle), ("focus-visible", i.FocusVisibleStyle) })
                Assert.False(ReferenceEquals(shared, style), $"{name}: edited on a copy");
            Assert.Equal(red, i.HoverStyle!.Background?.Color0, "a copy keeps the values set before");
            Assert.Equal(0.5f, i.HoverStyle.Opacity);
            Assert.Equal(blue, i.ActiveStyle!.Background?.Color0, "and takes the new ones");

            bool was = StyleProvenance.Enabled;
            StyleProvenance.Enabled = true;
            try
            {
                var card = Ui.Div().Hover(Theme.Light.CardHover()).Hover(s => s.Opacity(0.5f));
                var bg = StyleProvenance.Of(card.Interactivity.HoverStyle!).Single(e => e.Field == "Background");
                Assert.Equal("ThemeStyles.CardHover", bg.Source, "the copy keeps the provenance recorded on the first refinement");
            }
            finally { StyleProvenance.Enabled = was; }
        });

        tests.Test("div style refinements do not leak to siblings sharing a base style", () =>
        {
            using var cx = TestAppContext.New(new Size(100, 100));
            var window = cx.OpenWindow(() => new FnView((_, _, _) => Ui.Div().FlexRow().SizeFull()
                .Child(Ui.Div().Id("hover").Size(20).Bg(Rgba.Black).Hover(style => style.Bg(Rgba.White).Rounded(Units.Px(8))))
                .Child(Ui.Div().Size(20).Bg(Rgba.Black))
                .Child(Ui.Div().Size(20).Bg(Rgba.Black).Rounded(Units.Px(3))))).Window;
            void Verify(bool hovered)
            {
                var quads = cx.Scene(window)!.Quads.AsSpan();
                Assert.Equal(3, quads.Length);
                Assert.Equal(hovered ? Rgba.White : Rgba.Black, quads[0].Background.Color0);
                Assert.Equal(hovered ? Corners.All(8) : Corners.Zero, quads[0].CornerRadii);
                Assert.Equal(Rgba.Black, quads[1].Background.Color0);
                Assert.Equal(Corners.Zero, quads[1].CornerRadii);
                Assert.Equal(Rgba.Black, quads[2].Background.Color0);
                Assert.Equal(Corners.All(3), quads[2].CornerRadii);
            }

            cx.SimulateMouseMove(new Point(90, 90));
            Verify(hovered: false);
            long paintFrames = window.Diagnostics.PaintOnlyFrames;
            cx.SimulateMouseMove(new Point(10, 10));
            Assert.Equal(paintFrames + 1, window.Diagnostics.PaintOnlyFrames);
            Verify(hovered: true);
            cx.Draw(window);
            Verify(hovered: true);
            cx.SimulateMouseMove(new Point(90, 90));
            Verify(hovered: false);
        });
    });

    static void VerifyAllocations(bool paintOnly, int limit)
    {
        var (bytes, sceneCopy) = BytesPerDiv(4000, static index => Ui.Div().W(12).H(10).Bg(Rgba.FromRgb((uint)index * 2654435761u & 0xffffffu)), paintOnly);
        double perDiv = bytes - sceneCopy;
        Console.WriteLine($"div style allocations ({(paintOnly ? "paint-only" : "full")}): {perDiv:F1} B/div");
        Assert.True(perDiv <= limit, $"allocated {perDiv:F1} B/div; budget {limit} B/div");
    }

    // Bytes allocated per child div per frame for a wrapping flex root with count children, and the bytes per div of one copy
    // of the frame's scene.
    static (double Frame, double SceneCopy) BytesPerDiv(int count, Func<int, Div> child, bool paintOnly)
    {
        const int sampleFrames = 20;
        using var cx = TestAppContext.New(new Size(1280, 800));
        var window = cx.OpenWindow(() => new FnView((_, _, _) =>
        {
            var children = new IIntoElement[count];
            for (int index = 0; index < count; index++) children[index] = child(index);
            return Ui.Div().Flex().FlexWrap().SizeFull().Children(children);
        })).Window;
        Action<App> invalidate = paintOnly ? _ => window.RefreshPaint() : _ => window.Refresh();
        void Draw()
        {
            cx.Update(invalidate);
            cx.RunUntilParked();
        }

        for (int frame = 0; frame < 20; frame++) Draw();
        var scene = cx.Scene(window)!;
        // 20 frames of 4,000 divs allocate up to about 60 MB; the region holds them.
        const long Region = 128L << 20;
        long cloneBytes = Alloc.Measure(() => { for (int frame = 0; frame < sampleFrames; frame++) scene.Clone(); }, regionBytes: Region);

        long frames = 0, paintFrames = 0;
        long frameBytes = Alloc.Measure(() => { for (int frame = 0; frame < sampleFrames; frame++) Draw(); },
            setup: () => { frames = window.Diagnostics.Frames; paintFrames = window.Diagnostics.PaintOnlyFrames; }, regionBytes: Region);

        Assert.Equal((long)sampleFrames, window.Diagnostics.Frames - frames);
        Assert.Equal(paintOnly ? sampleFrames : 0L, window.Diagnostics.PaintOnlyFrames - paintFrames);
        return (frameBytes / (double)(sampleFrames * count), cloneBytes / (double)(sampleFrames * count));
    }
}
