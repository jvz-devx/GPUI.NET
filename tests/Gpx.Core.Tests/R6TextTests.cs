using Gpx.Headless;
using Gpx.Testing;

namespace Gpx.Core.Tests;

static class R6TextTests
{
    public static void Register(TestRegistry tests)
    {
        tests.Test("r6-text: paint-only frames do not reshape after layout reuse or notify", PaintOnlyReuse);
    }

    sealed class Grid : IRender<Grid>
    {
        public int Tick;

        public IIntoElement Render(Window window, Context<Grid> cx)
        {
            var root = Ui.Div().FlexCol().SizeFull();
            for (int row = 0; row < 20; row++)
            {
                var line = Ui.Div().FlexRow();
                for (int col = 0; col < 50; col++)
                    line.Child(Ui.Div().W(Length.Px(12)).H(Length.Px(10)).Bg(Tick % 2 == 0 ? Rgba.White : Rgba.Black).Child("label"));
                root.Child(line);
            }
            return root;
        }
    }

    static void PaintOnlyReuse()
    {
        using var app = TestAppContext.New(new Size(1000, 800));
        var view = app.OpenWindow(() => new Grid());
        var window = view.Window;
        var text = window.TextSystem;

        void Paint()
        {
            app.Update(_ => window.RefreshPaint());
            app.RunUntilParked();
        }

        (long Lookups, long BytesPerFrame) MeasurePaint()
        {
            const int frames = 20;
            for (int warmup = 0; warmup < frames; warmup++) Paint();
            long lookups = text.CacheHits + text.CacheMisses;
            long paintFrames = window.Diagnostics.PaintOnlyFrames;
            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int frame = 0; frame < frames; frame++) Paint();
            long bytes = GC.GetAllocatedBytesForCurrentThread() - before;
            Assert.Equal((long)frames, window.Diagnostics.PaintOnlyFrames - paintFrames);
            return (text.CacheHits + text.CacheMisses - lookups, bytes / frames);
        }

        var opened = MeasurePaint();
        long reuses = window.Diagnostics.LayoutReuses;
        app.Update(_ => window.Refresh());
        app.RunUntilParked();
        Assert.Equal(reuses + 1, window.Diagnostics.LayoutReuses);
        var refreshed = MeasurePaint();

        app.Update(appContext => view.RootView.Update(appContext, (state, context) => { state.Tick++; context.Notify(); }));
        app.RunUntilParked();
        Assert.Equal(reuses + 2, window.Diagnostics.LayoutReuses);
        var notified = MeasurePaint();

        Console.WriteLine($"r6-text paint-only: open {opened}; refresh {refreshed}; notify {notified} (lookups/20 frames, bytes/frame)");
        Assert.Equal(0L, opened.Lookups);
        Assert.Equal(0L, refreshed.Lookups);
        Assert.Equal(0L, notified.Lookups);
        Assert.True(refreshed.BytesPerFrame <= opened.BytesPerFrame + 4096);
        Assert.True(notified.BytesPerFrame <= opened.BytesPerFrame + 4096);
    }
}
