using Gpx.Headless;
using Gpx.Platform.Linux;
using Gpx.Testing;

namespace Gpx.Linux.Tests;

#pragma warning disable CA1416
static class X11RendererLifetimeTests
{
    // e853036
    public static void Register(TestRegistry tests) => tests.Test(
        "regress/x11-renderer: device loss in any order switches renderers at most once, later on the UI thread, and disposes each renderer once", () =>
        {
            // The examples this property replaced: draw, run the switch twice, late loss; and replacement failure after and before disposal.
            Check(([0, 2, 3, 1], true));
            Check(([0, 2, 3, 1], false));
            Check(([0, 4, 2, 3, 1], false));
            Prop.ForAll(g => (Ops: g.List(0, 10, s => s.Int(0, 4)), Replaces: g.Bool()), Check);
        });

    static void Check((List<int> Ops, bool Replaces) input)
    {
        var source = new FakeRenderer();
        var software = new FakeRenderer();
        var queued = new Queue<Action>();
        Action? last = null;
        int posts = 0, creates = 0, redraws = 0, failures = 0, closes = 0;
        var lifetime = X11Window.StartRendererLifetime(source, action => { posts++; queued.Enqueue(action); }, reason =>
        {
            Assert.Equal("device lost", reason);
            Assert.Equal(1, source.Disposals, "the lost renderer is disposed before its replacement is created");
            creates++;
            return input.Replaces ? software : throw new InvalidOperationException("no X11 GC");
        }, _ => redraws++, (reason, error) =>
        {
            Assert.Equal("device lost", reason);
            Assert.Equal("no X11 GC", error.Message);
            failures++;
        }, () => closes++);
        // Model: a loss reported while the lost renderer is current posts one switch (op 0 draws, 1 raises a loss); the switch
        // replaces that renderer only if it is still current when the UI thread runs it (2 runs the next post, 3 reruns it, 4 disposes).
        IRenderer? current = source;
        bool requested = false;
        int switches = 0;
        foreach (int op in input.Ops)
        {
            if (op is 0 or 1)
            {
                if (op == 0) lifetime.Current?.Draw(new Scene()); else source.RaiseFallback();
                requested |= ReferenceEquals(current, source);
            }
            else if (op is 2 or 3)
            {
                if (op == 2 && queued.Count > 0) last = queued.Dequeue();
                last?.Invoke();
                if (last is not null && ReferenceEquals(current, source))
                {
                    switches++;
                    current = input.Replaces ? software : null;
                }
            }
            else
            {
                lifetime.Dispose();
                current = null;
            }
            Assert.True(ReferenceEquals(current, lifetime.Current), "current renderer after op " + op);
        }
        Assert.Equal(requested ? 1 : 0, posts);
        Assert.Equal(switches, creates);
        Assert.Equal(input.Replaces ? switches : 0, redraws);
        Assert.Equal(input.Replaces ? 0 : switches, failures);
        Assert.Equal(failures, closes);
        lifetime.Dispose();
        Assert.Equal(1, source.Disposals);
        Assert.Equal(input.Replaces ? switches : 0, software.Disposals);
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
