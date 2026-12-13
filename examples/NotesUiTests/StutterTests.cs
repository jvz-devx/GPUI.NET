// Stutter guards for Notes (docs/PERFORMANCE.md, "Stutter guards"): scripted flows after a warm-up, checked against the work
// counters of each frame's FrameProfile instead of wall-clock time, so they give the same answer on every machine. Measured
// steps go through TestAppContext input and draws (not UiSession, whose locator frames turn view reuse off) and run inside a
// no-GC region (Alloc.Measure), where the thread's allocation counter is exact. Notes draws no images, so every atlas tile is
// a glyph: once a flow has drawn its text, doing it again must build none.
using Gpx;
using Gpx.Testing;
using Gpx.TestShared;
using R = Gpx.AccessibilityRole;

namespace NotesUiTests;

static class NotesStutter
{
    const int Steps = 30;
    static readonly Point Down = new(0, -60), Up = new(0, 60);

    // Measured on Linux x64 with .NET 11 when the guards were set (headless, 1000x700): a typed character's frame allocates
    // 159-174 KB (mean 163 KB) and a warm scroll frame of the notes list 95-106 KB (mean 101 KB); a scroll frame lays out
    // 100-103 nodes with 216-228 visits. The budgets sit 10-20% above the measured values.
    const long MaxTypingFrameBytes = 200_000, MeanTypingFrameBytes = 180_000;
    const long MaxScrollFrameBytes = 125_000, MeanScrollFrameBytes = 112_000;
    const int MaxScrollNodes = 130, MaxVisitsPerNode = 3;

    sealed class Flow : IDisposable
    {
        public readonly NotesHarness H = new("stutter");
        public readonly Window W;
        public readonly FrameLog Log;

        public Flow()
        {
            W = H.Main.Window;
            Log = new FrameLog(W);
        }

        public List<FrameProfile> Scroll(Point at, Point delta, int steps)
        {
            var frames = new List<FrameProfile>();
            for (int i = 0; i < steps; i++) frames.AddRange(Log.Step("scroll", () => H.Cx.SimulateScroll(at, delta, window: W)));
            return frames;
        }

        public List<FrameProfile> Keys(string keys)
        {
            var frames = new List<FrameProfile>();
            foreach (var key in keys.Split(' ')) frames.AddRange(Log.Step(key, () => H.Cx.SimulateKeystrokes(key, W)));
            return frames;
        }

        public List<FrameProfile> Resize(Size size) => Log.Step("resize", () =>
        {
            H.Cx.PlatformWindow(W).SimulateResize(size, 1);
            H.Cx.RunUntilParked();
        });

        public void Dispose() => H.Dispose();
    }

    static string Show(IEnumerable<FrameProfile> frames) => string.Join("\n    ", frames);

    // Alloc.Measure runs body again if another thread ends the region early, so setup clears what body collects.
    static void NoGc(Action setup, Action body) => Alloc.Measure(body, setup, regionBytes: 96L << 20);

    static void Budget(List<FrameProfile> frames, string what, long max, long mean)
    {
        Console.WriteLine($"    {what} allocations, B: max {frames.Max(p => p.AllocatedBytes):N0} (budget {max:N0}), " +
            $"mean {frames.Average(p => p.AllocatedBytes):N0} (budget {mean:N0})");
        foreach (var p in frames) Assert.True(p.AllocatedBytes <= max, $"a {what} frame allocated {p.AllocatedBytes:N0} B (budget {max:N0}): {p}");
        Assert.True(frames.Average(p => p.AllocatedBytes) <= mean,
            $"{what} frames allocated {frames.Average(p => p.AllocatedBytes):N0} B on average (budget {mean:N0})");
    }

    public static void Register(TestRegistry t) => t.Group("stutter", t =>
    {
        t.Test("typing text already drawn builds no atlas tiles, and each typed character stays within its allocation budget", () =>
        {
            using var f = new Flow();
            f.H.Editor.Click();
            f.Log.Take("locator");
            const string word = "s t e a d y space";
            const string erase = "backspace backspace backspace backspace backspace backspace backspace";
            var warm = f.Keys(word + " " + erase);
            List<FrameProfile> typed = [];
            NoGc(() => typed.Clear(), () => { typed.AddRange(f.Keys(word)); typed.AddRange(f.Keys(erase)); });
            Console.WriteLine($"    warm-up: {Show(warm.Where(p => p.AtlasTiles > 0))}\n    typed: {Show(typed.Take(3))}");
            Assert.True(warm.Sum(p => p.AtlasTiles) > 0, "the warm-up types glyphs the window had not drawn, so it builds tiles");
            Assert.Equal(14, typed.Count, "one frame per keystroke");
            foreach (var p in typed)
                Assert.True(p.AtlasTiles == 0 && p.AtlasTextures == 0, $"typing glyphs already drawn built atlas tiles: {p}");
            Budget(typed, "typing", MaxTypingFrameBytes, MeanTypingFrameBytes);
        });

        t.Test("scrolling the notes list lays out only the rows on screen and builds no tiles for rows already drawn", () =>
        {
            using var f = new Flow();
            var at = f.H.List.Element().Bounds.Center;
            f.Log.Take("locator");
            List<FrameProfile> first = [], again = [], far = [];
            NoGc(() => { first.Clear(); again.Clear(); far.Clear(); }, () =>
            {
                first.AddRange(f.Scroll(at, Down, Steps));
                f.Scroll(at, Up, Steps);
                again.AddRange(f.Scroll(at, Down, Steps));
                f.Scroll(at, Up, Steps);
            });
            string FirstRow() => f.H.Ui.Frame().Nodes.First(n => n.Role == R.ListItem).Id;
            string top = FirstRow();
            f.Log.Take("locator");
            // Half way down 10,000 notes, then a steady scroll there.
            f.Scroll(at, new Point(0, -140_000), 1);
            far.AddRange(f.Scroll(at, Down, Steps));
            Assert.NotEqual(top, FirstRow(), "the list scrolled away from the top");
            Console.WriteLine($"    near the top: {Show(again.Take(3))}\n    half way: {Show(far.Take(3))}");
            foreach (var p in first.Concat(again).Concat(far))
            {
                Assert.True(p.LayoutNodes <= MaxScrollNodes, $"a scroll frame laid out {p.LayoutNodes} nodes (bound {MaxScrollNodes}): {p}");
                Assert.True(p.LayoutVisits <= MaxVisitsPerNode * p.LayoutNodes,
                    $"a scroll frame computed {p.LayoutVisits} node sizes for {p.LayoutNodes} nodes: {p}");
            }
            foreach (var p in again)
                Assert.True(p.AtlasTiles == 0 && p.AtlasTextures == 0, $"scrolling over rows already drawn built atlas tiles: {p}");
            Budget(again, "scroll", MaxScrollFrameBytes, MeanScrollFrameBytes);
        });

        t.Test("resizing back to sizes already drawn builds no atlas tiles", () =>
        {
            using var f = new Flow();
            List<FrameProfile> warm = [], again = [];
            NoGc(() => { warm.Clear(); again.Clear(); }, () =>
            {
                warm.AddRange(f.Resize(new Size(800, 560)));
                warm.AddRange(f.Resize(new Size(1000, 700)));
                again.AddRange(f.Resize(new Size(800, 560)));
                again.AddRange(f.Resize(new Size(1000, 700)));
            });
            Console.WriteLine($"    again: {Show(again)}");
            Assert.True(again.Count == 2 && again.All(p => p.LayoutComputed), "each resize draws one frame with a new layout");
            foreach (var p in again)
                Assert.True(p.AtlasTiles == 0 && p.AtlasTextures == 0, $"resizing to a size already drawn built atlas tiles: {p}");
        });
    });
}
