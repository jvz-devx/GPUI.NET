// Stutter guards for Inbox (docs/PERFORMANCE.md, "Stutter guards"): scripted flows after a warm-up, checked against the work
// counters of each frame's FrameProfile instead of wall-clock time, so they give the same answer on every machine. Measured
// steps go through TestAppContext input and draws (not UiSession, whose locator frames turn view reuse off). Steps that count
// allocations run inside a no-GC region (Alloc.Measure), where the thread's allocation counter is exact.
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

        t.Test("scrolling back over warm rows builds no atlas tiles", () =>
        {
            using var f = new Flow();
            f.Scroll(Down, Steps);
            f.Scroll(Up, Steps);
            var frames = f.Scroll(Down, Steps);
            frames.AddRange(f.Scroll(Up, Steps));
            Assert.True(frames.Count >= 2 * Steps);
            foreach (var p in frames)
                Assert.True(p.AtlasTiles == 0 && p.AtlasTextures == 0, $"scrolling over warm rows built tiles: {p}");
        });

        t.Test("reopening a photo builds no atlas tiles", () =>
        {
            using var f = new Flow();
            var photo = f.H.First(x => x.Photo is not null);
            var other = f.H.First(x => x.Photo is null);
            f.H.Open(photo);
            f.Log.Take("open");
            f.H.Open(other);
            f.Log.Take("away");
            Assert.Equal(other.Id, f.H.Selected.Id);
            var frames = f.Log.Step("reopen", () => f.H.Open(photo));
            Assert.Equal(photo.Id, f.H.Selected.Id);
            Assert.True(frames.Count > 0);
            Console.WriteLine($"    reopen: {frames.Sum(p => p.AtlasTiles)} tiles, {frames.Sum(p => p.AtlasBytes)} bytes");
            foreach (var p in frames)
                Assert.True(p.AtlasTiles == 0 && p.AtlasTextures == 0, $"reopening a photo built tiles: {p}");
        });

        t.Test("starring a message keeps the window's layout", () =>
        {
            using var f = new Flow();
            var star = f.H.Detail.GetByRole(R.Button, "Star").Element().Bounds.Center;
            f.Log.Take("locator");
            for (int i = 0; i < 2; i++) f.Log.Step("warm-up", () => f.H.Cx.SimulateClick(star, window: f.W));
            var frames = new List<FrameProfile>();
            for (int i = 0; i < 4; i++) frames.AddRange(f.Log.Step("star", () => f.H.Cx.SimulateClick(star, window: f.W)));
            Console.WriteLine($"    star: {Show(frames)}");
            Assert.False(f.H.Selected.Starred, "four clicks star and unstar the message twice");
            Assert.True(frames.Any(p => p.ViewsRendered > 0), "the click re-renders the view");
            // Ui.List lays out every visible row each frame (a redraw computes as many node sizes), so only the window's own
            // layout can be kept.
            foreach (var p in frames)
                Assert.False(p.LayoutComputed, $"starring one message computed the window's layout again: {p}");
        });

        t.Test("opening a photo builds its tile once, and redraws while it is on screen build no tile", () =>
        {
            using var f = new Flow();
            var m = f.H.First(x => x.Photo is not null);
            const long photoBytes = 480 * 288 * 4;
            // Opening goes through locators (UiSession); their frames are profiled too. No no-GC region: opening is not
            // repeatable, and the photo stays on screen, so its tile is referenced by every frame's scene.
            f.H.Open(m);
            var open = f.Log.Take("open");
            var redraws = new List<FrameProfile>();
            for (int i = 0; i < 3; i++) redraws.AddRange(f.Redraw());
            Console.WriteLine($"    open: {Show(open.Where(p => p.AtlasTiles > 0))}\n    redraws: {Show(redraws)}");
            Assert.Equal(1, open.Count(p => p.AtlasBytes >= photoBytes), "frames that uploaded the photo");
            foreach (var p in redraws)
                Assert.True(p.AtlasTiles == 0 && p.AtlasTextures == 0, $"a redraw with the photo on screen built atlas tiles: {p}");
        });
    });
}
