using Gpx.Headless;
using Gpx.Platform.Linux;
using Gpx.Testing;

namespace Gpx.Linux.Tests;

#pragma warning disable CA1416
static class X11RendererLifetimeTests
{
    public static void Register(TestRegistry tests)
    {
        tests.Test("x11 renderer: X11 device loss defers one switch and requests a full frame", () =>
        {
            var source = new FakeRenderer();
            var software = new FakeRenderer();
            var queued = new Queue<Action>();
            int creates = 0, redraws = 0;
            using var lifetime = X11Window.StartRendererLifetime(source, queued.Enqueue, reason =>
            {
                Assert.Equal("device lost", reason);
                Assert.Equal(1, source.Disposals);
                creates++;
                return software;
            }, _ => redraws++, (_, error) => throw error, () => throw new Exception("unexpected close"));

            lifetime.Current!.Draw(new Scene());
            Assert.Equal(0, source.Disposals);
            Assert.Equal(0, creates);
            Assert.Equal(1, queued.Count);
            var deferred = queued.Dequeue();
            deferred();
            deferred();
            source.RaiseFallback();
            Assert.Equal(0, queued.Count);
            Assert.Equal(1, source.Disposals);
            Assert.Equal(1, creates);
            Assert.Equal(1, redraws);
            Assert.Equal(software, lifetime.Current);
        });

        tests.Test("x11 renderer: X11 ignores stale fallback and closes once on replacement failure", () =>
        {
            foreach (bool disposedBeforeDispatch in new[] { true, false })
            {
                var source = new FakeRenderer();
                var queued = new Queue<Action>();
                int failures = 0, closes = 0;
                using var lifetime = X11Window.StartRendererLifetime(source, queued.Enqueue,
                    _ => throw new InvalidOperationException("no X11 GC"), _ => throw new Exception("unexpected redraw"),
                    (reason, error) =>
                    {
                        Assert.Equal("device lost", reason);
                        Assert.Equal("no X11 GC", error.Message);
                        failures++;
                    }, () => closes++);
                source.Draw(new Scene());
                if (disposedBeforeDispatch) lifetime.Dispose();
                var transition = queued.Dequeue();
                transition();
                transition();
                source.RaiseFallback();
                Assert.Equal(0, queued.Count);
                Assert.Equal(disposedBeforeDispatch ? 0 : 1, failures);
                Assert.Equal(disposedBeforeDispatch ? 0 : 1, closes);
                Assert.Equal(1, source.Disposals);
                Assert.Null(lifetime.Current);
            }
        });
    }

    sealed class FakeRenderer : IRenderer, IPresentGatedRenderer
    {
        bool _drawing;
        public int Disposals { get; private set; }
        public RendererInfo Info => new("fake", "None", "", "Unknown", false, "");
        public IPlatformAtlas Atlas { get; } = new HeadlessAtlas();
        public Func<string?>? PresentPrecondition { get; set; }
        public string? PresentBlockedReason => "device lost";
        public event Action<string>? FallbackRequested;
        public void Resize(IntSize devicePixels, float scaleFactor) { }
        public RgbaImage? Capture() => null;

        public void Draw(Scene scene)
        {
            _drawing = true;
            try { RaiseFallback(); RaiseFallback(); }
            finally { _drawing = false; }
        }

        public void RaiseFallback() => FallbackRequested?.Invoke("device lost");

        public void Dispose()
        {
            Assert.False(_drawing, "renderer disposed inside Draw");
            Disposals++;
        }
    }
}
