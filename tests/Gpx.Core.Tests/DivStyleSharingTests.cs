using Gpx.Headless;
using Gpx.Styling;
using Gpx.Testing;

namespace Gpx.Core.Tests;

static class DivStyleSharingTests
{
    public static void Register(TestRegistry tests) => tests.Group("div style sharing", tests =>
    {
        tests.Test("4000 distinct div styles stay within 2000 bytes per div on full frames",
            () => VerifyAllocations(paintOnly: false, limit: 2000));
        tests.Test("4000 distinct div styles stay within 250 bytes per div on paint-only frames",
            () => VerifyAllocations(paintOnly: true, limit: 250));
        tests.Test("a state style set again edits a copy, so a refinement shared with other divs keeps its values", () =>
        {
            var red = Rgba.FromRgb(0xFF0000);
            var blue = Rgba.FromRgb(0x0000FF);
            var shared = new StyleRefinement().Bg(red);
            var a = Ui.Div();
            var other = Ui.Div();
            var i = a.Interactivity;
            i.HoverStyle = i.ActiveStyle = i.FocusStyle = i.InFocusStyle = i.FocusVisibleStyle = other.Interactivity.HoverStyle = shared;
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
        const int count = 4000, sampleFrames = 20;
        using var cx = TestAppContext.New(new Size(1280, 800));
        var window = cx.OpenWindow(() => new FnView(static (_, _, _) =>
        {
            var children = new IIntoElement[count];
            for (int index = 0; index < count; index++)
                children[index] = Ui.Div().W(12).H(10).Bg(Rgba.FromRgb((uint)index * 2654435761u & 0xffffffu));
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
        long start = GC.GetAllocatedBytesForCurrentThread();
        for (int frame = 0; frame < sampleFrames; frame++) scene.Clone();
        long cloneBytes = GC.GetAllocatedBytesForCurrentThread() - start;

        long frames = window.Diagnostics.Frames, paintFrames = window.Diagnostics.PaintOnlyFrames;
        start = GC.GetAllocatedBytesForCurrentThread();
        for (int frame = 0; frame < sampleFrames; frame++) Draw();
        double perDiv = (GC.GetAllocatedBytesForCurrentThread() - start - cloneBytes) / (double)(sampleFrames * count);

        Assert.Equal((long)sampleFrames, window.Diagnostics.Frames - frames);
        Assert.Equal(paintOnly ? sampleFrames : 0L, window.Diagnostics.PaintOnlyFrames - paintFrames);
        Console.WriteLine($"div style allocations ({(paintOnly ? "paint-only" : "full")}): {perDiv:F1} B/div");
        Assert.True(perDiv <= limit, $"allocated {perDiv:F1} B/div; budget {limit} B/div");
    }
}
