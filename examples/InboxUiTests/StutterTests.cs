// Stutter guards for Inbox (docs/PERFORMANCE.md, "Stutter guards"): scripted flows after a warm-up, checked against the work
// counters of each frame's FrameProfile instead of wall-clock time, so they give the same answer on every machine. Measured
// steps go through TestAppContext input and draws (not UiSession, whose locator frames turn view reuse off). Steps that count
// allocations or image tiles run inside a no-GC region (Alloc.Measure): a background GC can add a few KB to the thread's
// allocation counter, and on GPU renderers an image tile lives only while something references it until the next collection.
using Gpx;
using Gpx.Testing;
using Gpx.TestShared;
using InboxExample;
using R = Gpx.AccessibilityRole;

namespace InboxUiTests;

static class InboxStutter
{
    const int Steps = 30;
    static readonly Point Down = new(0, -90), Up = new(0, 90);

    // Measured on Linux x64 with .NET 11 when the guards were set (headless, 1180x760): a scroll frame lays out 165-221 nodes
    // with 841-1,213 visits (5.0-5.7 per node); a warm scroll frame allocates up to 384 KB on the UI thread (mean 294 KB), since
    // Ui.List builds and lays out every visible row each frame. The bounds sit 10-20% above the measured values.
    const int MaxScrollNodes = 260;
    const int MaxVisitsPerNode = 7;
    const long MaxScrollFrameBytes = 450_000;
    const long MeanScrollFrameBytes = 330_000;

    sealed class Flow : IDisposable
    {
        public readonly InboxHarness H = new("stutter");
        public readonly Window W;
        public readonly FrameLog Log;
        public readonly Point ListCenter;

        public Flow()
        {
            W = H.Main.Window;
            ListCenter = H.List.Element().Bounds.Center;
            Log = new FrameLog(W);
        }

        public List<FrameProfile> Scroll(Point delta, int steps)
        {
            var frames = new List<FrameProfile>();
            for (int i = 0; i < steps; i++) frames.AddRange(Log.Step("scroll", () => H.Cx.SimulateScroll(ListCenter, delta, window: W)));
            return frames;
        }

        public List<FrameProfile> Redraw() => Log.Step("redraw", () => { W.Refresh(); H.Cx.RunUntilParked(); });

        public void Dispose() => H.Dispose();
    }

    static string Show(IEnumerable<FrameProfile> frames) => string.Join("\n    ", frames);

    // Runs body in a no-GC region (Alloc.Measure); setup resets what body fills, since an interrupted region runs body again.
    static void NoGc(Action setup, Action body) => Alloc.Measure(body, setup, regionBytes: 96L << 20);

    public static void Register(TestRegistry t) => t.Group("stutter", t =>
    {
        t.Test("scrolling lays out only the rows on screen, wherever the list is scrolled to", () =>
        {
            using var f = new Flow();
            f.Scroll(Down, 5); // warm-up
            var near = f.Scroll(Down, Steps);
            f.H.Cx.Update(_ => f.H.View.List.ScrollToRevealItem(f.H.View.Rows.Count / 2));
            f.Redraw();
            var far = f.Scroll(Down, Steps);
            Console.WriteLine($"    scroll near the top: {Show(near)}\n    scroll half way: {Show(far)}");
            foreach (var p in near.Concat(far))
            {
                Assert.True(p.LayoutNodes <= MaxScrollNodes, $"a scroll frame laid out {p.LayoutNodes} nodes (bound {MaxScrollNodes}): {p}");
                Assert.True(p.LayoutVisits <= MaxVisitsPerNode * p.LayoutNodes,
                    $"a scroll frame computed {p.LayoutVisits} node sizes for {p.LayoutNodes} nodes: {p}");
            }
            Assert.True(far.Max(p => p.LayoutNodes) <= near.Max(p => p.LayoutNodes) * 1.25,
                $"half way down the list a frame lays out about as many nodes as near the top: {far.Max(p => p.LayoutNodes)} vs {near.Max(p => p.LayoutNodes)}");
        });

        t.Test("a steady scroll frame allocates within its budget", () =>
        {
            using var f = new Flow();
            f.Scroll(Down, Steps); // warm-up: rows, tiles and caches of this range
            f.Scroll(Up, Steps);
            List<FrameProfile> frames = [];
            NoGc(() => frames.Clear(), () => { frames.AddRange(f.Scroll(Down, Steps)); f.Scroll(Up, Steps); });
            long max = frames.Max(p => p.AllocatedBytes);
            Console.WriteLine($"    scroll frame allocations, B: max {max:N0}, mean {frames.Average(p => p.AllocatedBytes):N0} (budget {MaxScrollFrameBytes:N0}, mean {MeanScrollFrameBytes:N0})");
            foreach (var p in frames)
                Assert.True(p.AllocatedBytes <= MaxScrollFrameBytes, $"a scroll frame allocated {p.AllocatedBytes:N0} B (budget {MaxScrollFrameBytes:N0}): {p}");
            Assert.True(frames.Average(p => p.AllocatedBytes) <= MeanScrollFrameBytes,
                $"scroll frames allocated {frames.Average(p => p.AllocatedBytes):N0} B on average (budget {MeanScrollFrameBytes:N0})");
        });

        t.Test("starring a message keeps the window's layout; the list lays out its rows as a redraw does", () =>
        {
            using var f = new Flow();
            var star = f.H.Detail.GetByRole(R.Button, "Star").Element().Bounds.Center;
            f.Log.Take("locator");
            for (int i = 0; i < 2; i++) f.Log.Step("warm-up", () => f.H.Cx.SimulateClick(star, window: f.W));
            int redraw = f.Redraw().Max(p => p.LayoutVisits);
            var frames = new List<FrameProfile>();
            for (int i = 0; i < 4; i++) frames.AddRange(f.Log.Step("star", () => f.H.Cx.SimulateClick(star, window: f.W)));
            Console.WriteLine($"    redraw: {redraw} visits; star: {Show(frames)}");
            Assert.False(f.H.Selected.Starred, "four clicks star and unstar the message twice");
            Assert.True(frames.Any(p => p.ViewsRendered > 0), "the click re-renders the view");
            foreach (var p in frames)
            {
                Assert.False(p.LayoutComputed, $"starring one message computed the window's layout again: {p}");
                // Ui.List lays out every visible row each frame; a starred row has one more node (the star icon).
                Assert.True(p.LayoutVisits <= redraw * 1.05, $"starring one message computed {p.LayoutVisits} node sizes, a redraw {redraw}: {p}");
            }
        });

        t.Test("opening a photo builds its tile once, and redraws while it is on screen build no tile", () =>
        {
            using var f = new Flow();
            var m = f.H.First(x => x.Photo is not null);
            const long photoBytes = 480 * 288 * 4;
            List<FrameProfile> open = [], redraws = [];
            NoGc(() => { open.Clear(); redraws.Clear(); }, () =>
            {
                // Opening goes through locators (UiSession); their frames are profiled too.
                f.H.Open(m);
                open.AddRange(f.Log.Take("open"));
                for (int i = 0; i < 3; i++) redraws.AddRange(f.Redraw());
            });
            Console.WriteLine($"    open: {Show(open.Where(p => p.AtlasTiles > 0))}\n    redraws: {Show(redraws)}");
            Assert.Equal(1, open.Count(p => p.AtlasBytes >= photoBytes), "frames that uploaded the photo");
            foreach (var p in redraws)
                Assert.True(p.AtlasTiles == 0 && p.AtlasTextures == 0, $"a redraw with the photo on screen built atlas tiles: {p}");
        });
    });
}
