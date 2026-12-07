using Gpx.Headless;
using Gpx.Testing;

namespace Gpx.Core.Tests;

static class TextAllocationTests
{
    public static void Register(TestRegistry tests) => tests.Group("text cache allocations", group =>
    {
        group.Test("single font layout hits allocate nothing", () =>
        {
            var text = new TextSystem(new HeadlessTextSystem());
            FontRun[] runs = [new(7, text.ResolveFont(new Font(Font.SystemUi)))];
            for (int warmup = 0; warmup < 1000; warmup++) text.LayoutLine("example", 16, runs);
            long start = GC.GetAllocatedBytesForCurrentThread();
            for (int hit = 0; hit < 10_000; hit++) text.LayoutLine("example", 16, runs);
            long bytes = GC.GetAllocatedBytesForCurrentThread() - start;
            Assert.Equal(1L, text.CacheMisses);
            Assert.Equal(0L, bytes);
        });
        group.Test("warm glyph atlas hits allocate nothing", () =>
        {
            using var app = TestAppContext.New(new Size(100, 100));
            var view = app.AddEmptyWindow();
            var atlas = view.PlatformWindow.Atlas;
            int builds = atlas.BuildCount;
            long bytes = -1;
            for (int frame = 0; frame < 16 && bytes != 0; frame++)
                view.Draw((window, cx) => Ui.Canvas((bounds, w, c) => 0, (bounds, state, w, c) =>
                {
                    long start = GC.GetAllocatedBytesForCurrentThread();
                    for (int glyph = 0; glyph < 10_000; glyph++) w.PaintGlyph(new Point(2, 20), new FontId(0), new GlyphId(65), 16, Rgba.Black);
                    bytes = GC.GetAllocatedBytesForCurrentThread() - start;
                }).SizeFull());
            Assert.Equal(1, atlas.BuildCount - builds);
            Assert.Equal(0L, bytes);
        });
    });
}
