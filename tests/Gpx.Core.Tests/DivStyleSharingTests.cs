using Gpx.Headless;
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
