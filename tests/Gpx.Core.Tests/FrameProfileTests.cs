using System.Diagnostics;

namespace Gpx.Core.Tests;

// Frame profiles (WindowDiagnostics.ProfileFrames): each phase's time comes from a fake clock that only the code under test advances,
// so "which phase was slow" is exact.
static class FrameProfileTests
{
    sealed class FakeClock : IDisposable
    {
        long _ticks = 1_000_000;
        public FakeClock() => FrameProfiler.TestClock = () => _ticks;
        public void Advance(double ms) => _ticks += (long)(ms * Stopwatch.Frequency / 1000);
        public void Dispose() => FrameProfiler.TestClock = null;
    }

    // Runs code in each element phase; measure runs while the layout is computed.
    sealed class PhaseProbe(Action? measure = null, Action<Window>? prepaint = null, Action<Window>? paint = null) : Element<bool, bool>
    {
        public override (LayoutId, bool) RequestLayout(GlobalElementId? id, Window window, App app) =>
            (window.RequestMeasuredLayout(new Style(), app, (_, _, _, _) => { measure?.Invoke(); return new Size(20, 10); }), true);
        public override bool Prepaint(GlobalElementId? id, Bounds bounds, ref bool layout, Window window, App app) { prepaint?.Invoke(window); return true; }
        public override void Paint(GlobalElementId? id, Bounds bounds, ref bool layout, ref bool prepaint, Window window, App app) =>
            paint?.Invoke(window);
    }

    static Window Open(TestAppContext cx, Func<IIntoElement> root)
    {
        var window = cx.OpenWindow(() => new FnView((_, _, _) => root())).Window;
        window.Diagnostics.ProfileFrames = true;
        window.Diagnostics.LongFrameBudget = TimeSpan.FromMilliseconds(10);
        cx.UpdateAndDrain(_ => window.Refresh());
        return window;
    }

    static void Slowest(FrameProfile? profile, FrameProfilePhase phase, double ms)
    {
        Assert.True(profile is not null, "no profile recorded");
        Assert.Equal(phase, profile!.Slowest, profile.ToString());
        Assert.True(Math.Abs(profile.Phase(phase) - ms) < 0.01, profile.ToString());
        Assert.True(profile.IsLong && profile.TotalMs >= ms, profile.ToString());
    }

    public static void Register(TestRegistry t) => t.Group("frame-profile", t =>
    {
        t.Test("a slow click handler is charged to App in the next frame", () =>
        {
            using var clock = new FakeClock();
            using var cx = TestAppContext.New(new Size(300, 200));
            int clicks = 0;
            var window = Open(cx, () => Ui.Div().Size(300).Child(Ui.Div().Id("button").Size(50)
                .OnClick((_, w, _) => { clock.Advance(40); clicks++; w.Refresh(); })));
            cx.SimulateClick(new Point(10, 10), window: window);
            cx.RunUntilParked();
            Assert.Equal(1, clicks);
            Slowest(window.Diagnostics.LastProfile, FrameProfilePhase.App, 40);
            Assert.Equal(1, window.Diagnostics.LongFrames.Count);
        });

        t.Test("a slow Render is charged to Render, not Layout", () =>
        {
            using var clock = new FakeClock();
            using var cx = TestAppContext.New(new Size(300, 200));
            bool slow = false;
            var window = Open(cx, () => { if (slow) clock.Advance(25); return Ui.Div().Size(100); });
            slow = true;
            cx.UpdateAndDrain(_ => window.Refresh());
            var profile = window.Diagnostics.LastProfile;
            Slowest(profile, FrameProfilePhase.Render, 25);
            Assert.Equal(0.0, profile!.Phase(FrameProfilePhase.Layout), profile.ToString());
            Assert.True(profile.ViewsRendered >= 1 && !profile.PaintOnly, profile.ToString());
        });

        t.Test("a slow measure is charged to Layout", () =>
        {
            using var clock = new FakeClock();
            using var cx = TestAppContext.New(new Size(300, 200));
            double cost = 0;
            var window = Open(cx, () => Ui.Div().Size(200).Child(new PhaseProbe(measure: () => { clock.Advance(cost); cost = 0; })));
            cost = 30;
            cx.UpdateAndDrain(_ => window.Refresh());
            Slowest(window.Diagnostics.LastProfile, FrameProfilePhase.Layout, 30);
        });

        t.Test("slow prepaint and paint are charged to their phases", () =>
        {
            using var clock = new FakeClock();
            using var cx = TestAppContext.New(new Size(300, 200));
            double prepaint = 0, paint = 0;
            var window = Open(cx, () => Ui.Div().Size(200).Child(new PhaseProbe(prepaint: _ => clock.Advance(prepaint), paint: _ => clock.Advance(paint))));
            prepaint = 20;
            cx.UpdateAndDrain(_ => window.RefreshPaint());
            Slowest(window.Diagnostics.LastProfile, FrameProfilePhase.Prepaint, 20);
            Assert.True(window.Diagnostics.LastProfile!.PaintOnly && !window.Diagnostics.LastProfile.LayoutComputed);
            (prepaint, paint) = (0, 15);
            cx.UpdateAndDrain(_ => window.RefreshPaint());
            Slowest(window.Diagnostics.LastProfile, FrameProfilePhase.Paint, 15);
        });

        t.Test("a slow atlas tile build is charged to Atlas and counted, a cached tile is not", () =>
        {
            using var clock = new FakeClock();
            using var cx = TestAppContext.New(new Size(300, 200));
            var key = new AtlasKey(AtlasTextureKind.Monochrome, new RenderGlyphParams(new FontId(77), new GlyphId(3), 12, 0, 0, 1, false));
            bool draw = false;
            var window = Open(cx, () => Ui.Div().Size(200).Child(new PhaseProbe(paint: w =>
            {
                if (draw) w.PlatformWindow.SpriteAtlas.GetOrInsertWith(key, () => { clock.Advance(35); return (new IntSize(4, 4), new byte[16]); });
            })));
            draw = true;
            cx.UpdateAndDrain(_ => window.RefreshPaint());
            var profile = window.Diagnostics.LastProfile!;
            Slowest(profile, FrameProfilePhase.Atlas, 35);
            Assert.Equal(0.0, profile.Phase(FrameProfilePhase.Paint), profile.ToString());
            Assert.True(profile.AtlasTiles == 1 && profile.AtlasBytes == 16, profile.ToString());
            cx.UpdateAndDrain(_ => window.RefreshPaint());
            profile = window.Diagnostics.LastProfile!;
            Assert.True(profile.AtlasTiles == 0 && profile.Phase(FrameProfilePhase.Atlas) == 0 && !profile.IsLong, profile.ToString());
        });

        t.Test("time a renderer adds from its own timestamps leaves the enclosing phase", () =>
        {
            using var clock = new FakeClock();
            using var cx = TestAppContext.New(new Size(300, 200));
            bool slow = false;
            var window = Open(cx, () => Ui.Div().Size(200).Child(new PhaseProbe(paint: _ =>
            {
                if (!slow) return;
                clock.Advance(5);
                long start = FrameProfiler.Now();
                clock.Advance(30);
                FrameProfiler.Add(FrameProfilePhase.Acquire, FrameProfiler.Now() - start);
            })));
            slow = true;
            cx.UpdateAndDrain(_ => window.RefreshPaint());
            var profile = window.Diagnostics.LastProfile!;
            Slowest(profile, FrameProfilePhase.Acquire, 30);
            Assert.True(Math.Abs(profile.Phase(FrameProfilePhase.Paint) - 5) < 0.01, profile.ToString());
            Assert.True(Math.Abs(profile.TotalMs - 35) < 0.01, profile.ToString());
        });

        t.Test("frames within the budget are profiled but not kept as long frames", () =>
        {
            using var clock = new FakeClock();
            using var cx = TestAppContext.New(new Size(300, 200));
            var window = Open(cx, () => Ui.Div().Size(100));
            for (int i = 0; i < 3; i++) { clock.Advance(1); cx.UpdateAndDrain(_ => window.Refresh()); }
            Assert.True(window.Diagnostics.LastProfile is { IsLong: false, BudgetMs: 10 }, window.Diagnostics.LastProfile?.ToString());
            Assert.Equal(0, window.Diagnostics.LongFrames.Count);
        });

        t.Test("off by default; turning it off stops recording and the profiler", () =>
        {
            using var cx = TestAppContext.New(new Size(300, 200));
            var window = cx.OpenWindow(() => new FnView((_, _, _) => Ui.Div().Size(100))).Window;
            cx.UpdateAndDrain(_ => window.Refresh());
            Assert.True(!window.Diagnostics.ProfileFrames && window.Diagnostics.LastProfile is null);
            bool before = FrameProfiler.On;
            window.Diagnostics.ProfileFrames = true;
            Assert.True(FrameProfiler.On);
            cx.UpdateAndDrain(_ => window.Refresh());
            Assert.True(window.Diagnostics.LastProfile is not null);
            window.Diagnostics.ProfileFrames = false;
            Assert.Equal(before, FrameProfiler.On);
            cx.UpdateAndDrain(_ => window.Refresh());
            Assert.True(window.Diagnostics.LastProfile is null);
        });

        t.Test("closing a profiled window turns the profiler off", () =>
        {
            bool before = FrameProfiler.On;
            using (var cx = TestAppContext.New(new Size(300, 200)))
            {
                var window = cx.OpenWindow(() => new FnView((_, _, _) => Ui.Div().Size(100))).Window;
                window.Diagnostics.ProfileFrames = true;
                cx.UpdateAndDrain(_ => window.Close());
            }
            Assert.Equal(before, FrameProfiler.On);
        });

        t.Test("layout visits: a layout reused from the last frame computes no node, a resize computes every node", () =>
        {
            using var cx = TestAppContext.New(new Size(300, 200));
            var window = Open(cx, () => Ui.Div().Flex().FlexCol().SizeFull().Children(Enumerable.Range(0, 10).Select(i => Ui.Div().H(10).Id(i))));
            cx.UpdateAndDrain(_ => window.Refresh());
            Assert.True(window.Diagnostics.LastProfile is { LayoutComputed: false, LayoutVisits: 0, LayoutNodes: 11 }, window.Diagnostics.LastProfile?.ToString());
            cx.PlatformWindow(window).SimulateResize(new Size(240, 180), 1);
            cx.RunUntilParked();
            Assert.True(window.Diagnostics.LastProfile is { LayoutComputed: true, LayoutVisits: >= 11 }, window.Diagnostics.LastProfile?.ToString());
            Assert.True(System.Text.Json.JsonDocument.Parse(window.Diagnostics.LastProfile!.ToJson()).RootElement.GetProperty("layout_visits").GetInt32() >= 11);
        });

        t.Test("the long-frame log line is one JSON object naming the slowest phase", () =>
        {
            var profile = new FrameProfile(new double[FrameProfile.PhaseCount]) { Frame = 7, BudgetMs = 16.667, TotalMs = 20 };
            var json = System.Text.Json.JsonDocument.Parse(profile.ToJson()).RootElement;
            Assert.Equal(7, json.GetProperty("n").GetInt32());
            Assert.Equal("app", json.GetProperty("slowest").GetString());
            Assert.True(json.TryGetProperty("pipeline_ms", out _) && json.TryGetProperty("gc_pause_ms", out _) && json.TryGetProperty("alloc_bytes", out _));
        });
    });
}
