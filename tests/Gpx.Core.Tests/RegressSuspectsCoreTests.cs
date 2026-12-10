using Gpx.Headless;
using Gpx.Testing;

namespace Gpx.Core.Tests;

// Property tests for suspects settled by R12-SUSPECTS: surface buffer sizes that do not fit in one array.
static class RegressSuspectsCoreTests
{
    // A painted surface size whose RGBA byte count either is small or does not fit in an array while its int product wraps to a
    // negative or small value, so code that multiplies in int fails or allocates the wrong size instead of allocating gigabytes.
    static (int W, int H) SurfaceSize(Gen g)
    {
        int Side() => g.Int(0, 2) switch { 0 => g.Int(1, 64), 1 => g.Int(1, 2048), _ => g.Int(1, 1 << 20) };
        while (true)
        {
            int w = Side(), h = Side();
            long bytes = (long)w * h * 4;
            if (bytes <= 1 << 22 || bytes > Array.MaxLength && unchecked(w * h * 4) <= 1 << 22) return (w, h);
        }
    }

    static SurfaceSource Painted(TestAppContext cx, int w, int h)
    {
        var src = SurfaceSource.Create(cx.App);
        cx.OpenWindow(() => new FnView((v, win, c) => Ui.Div().Child(Ui.Surface(src).W(Length.Px(w)).H(Length.Px(h)))));
        cx.RunUntilParked();
        Assert.Equal(new IntSize(w, h), src.Size, "the surface was painted at its element size");
        return src;
    }

    public static void Register(TestRegistry t) => t.Group("regress/surface-size", t =>
    {
        // R12-SUSPECTS item 4: HeadlessNativeTarget sized its pixel array with an int product that wraps
        t.Test("a headless GPU target has a pixel array of its full size, or there is none and the reason says so", () =>
            Prop.ForAll(SurfaceSize, c =>
            {
                using var cx = TestAppContext.New(new Size(100, 100), 1);
                var src = Painted(cx, c.W, c.H);
                var target = src.TryCreateNativeTarget(out var why);
                if ((long)c.W * c.H * 4 <= Array.MaxLength)
                {
                    var hn = Assert.NotNull(target as HeadlessNativeTarget, why ?? "a target");
                    Assert.Equal((long)c.W * c.H * 4, hn.Pixels.Length, "the target holds every pixel");
                }
                else
                {
                    Assert.True(target is null, "no target for a size that does not fit in an array");
                    Assert.True(why is not null && why.Contains("could not create a GPU target", StringComparison.Ordinal), why ?? "no reason");
                }
            }, cases: 100));

        // R12-SUSPECTS item 4 follow-up: SurfaceSource.TryBeginFrame sized its buffer with the same wrapping int product
        t.Test("TryBeginFrame hands out a frame of the full size, or none when that size does not fit in an array", () =>
            Prop.ForAll(SurfaceSize, c =>
            {
                using var cx = TestAppContext.New(new Size(100, 100), 1);
                var src = Painted(cx, c.W, c.H);
                var frame = src.TryBeginFrame();
                if ((long)c.W * c.H * 4 <= Array.MaxLength)
                {
                    var f = Assert.NotNull(frame, "a frame");
                    Assert.Equal((long)c.W * c.H * 4, f.Pixels.Length, "the frame holds every pixel");
                    f.Cancel();
                }
                else
                {
                    Assert.True(frame is null, "no frame for a size that does not fit in an array");
                    Assert.Equal(0, src.InFlight, "a refused frame takes no in-flight slot");
                }
            }, cases: 100));
    });
}
