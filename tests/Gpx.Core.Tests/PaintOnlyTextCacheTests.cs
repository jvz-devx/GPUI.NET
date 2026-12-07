using System.Collections;
using System.Reflection;
using Gpx.Headless;
using Gpx.Testing;

namespace Gpx.Core.Tests;

static class PaintOnlyTextCacheTests
{
    public static void Register(TestRegistry tests) => tests.Group("paint-only text cache", group =>
    {
        group.Test("disjoint scrolls age lines without losing adjacent-row reuse", () =>
        {
            using var cx = TestAppContext.New(new Size(300, 200));
            var scroll = new UniformListScrollHandle();
            var handle = cx.OpenWindow(() => new FnView((_, _, _) => Ui.UniformList("list", 100_000,
                (range, _, _) => range.Select(row => Ui.Div().H(20).Child($"Unique row {row:D6}")))
                .TrackScroll(scroll).SizeFull()));
            var text = cx.App.TextSystem;
            var current = typeof(TextSystem).GetField("_current", BindingFlags.NonPublic | BindingFlags.Instance)!;
            var previous = typeof(TextSystem).GetField("_previous", BindingFlags.NonPublic | BindingFlags.Instance)!;
            int Entries() => ((IDictionary)current.GetValue(text)!).Count + ((IDictionary)previous.GetValue(text)!).Count;
            int initial = Entries();
            int peak = initial;
            for (int page = 1; page <= 1000; page++)
            {
                scroll.Offset = new Point(0, -page * 200);
                cx.RunUntilParked();
                peak = Math.Max(peak, Entries());
            }
            Assert.Equal(1, handle.Window.Diagnostics.LayoutPasses);
            Assert.Equal(1000, handle.Window.Diagnostics.PaintOnlyFrames);
            Assert.True(peak <= 2 * initial, $"retained {peak} shaped lines for a viewport of {initial}");

            long misses = text.CacheMisses;
            long hits = text.CacheHits;
            scroll.Offset = new Point(0, -200_020);
            cx.RunUntilParked();
            Assert.Equal(1L, text.CacheMisses - misses);
            Assert.True(text.CacheHits - hits >= initial - 1, "overlapping rows reuse shaped text");
        });
    });
}
