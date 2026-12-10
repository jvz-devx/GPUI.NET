using Gpx.Platform.Mac;
using Gpx.Platform.Mac.Testing;
using Gpx.Testing;

namespace Gpx.Render.Tests;

static class MacWindowConstructionTests
{
    sealed class FactoryFailure : Exception;

    sealed class FailingFactory(IRenderer? renderer = null) : IRendererFactoryBackend
    {
        public string Name => "construction-test";
        public bool Supports(SurfaceKind kind) => kind == SurfaceKind.MetalLayer;
        public IRenderer CreateForSurface(PlatformSurface surface, IntSize devicePixels, float scaleFactor) => renderer ?? throw new FactoryFailure();
        public IRenderer CreateOffscreen(IntSize devicePixels, float scaleFactor) => throw new NotSupportedException();
    }

    sealed class BrokenRenderer : IRenderer
    {
        public MacCounterSnapshot? AtDisposal { get; private set; }
        public RendererInfo Info => throw new FactoryFailure();
        public IPlatformAtlas Atlas => throw new NotSupportedException();
        public RgbaImage? Capture() => throw new NotSupportedException();
        public void Draw(Scene scene) => throw new NotSupportedException();
        public void Resize(IntSize devicePixels, float scaleFactor) => throw new NotSupportedException();
        public void Dispose() => AtDisposal = MacTestDiagnostics.Counters();
    }

    public static void Register(TestRegistry tests) => tests.Group("window-construction", group =>
    {
        if (Environment.GetEnvironmentVariable("GPX_SKIP_WINDOW") == "1") { group.Skip("all", "GPX_SKIP_WINDOW=1"); return; }
        group.Test("invalid lane does not acquire a handle or window", () => CheckRollback(null));
        group.Test("forced factory failure releases the native window and handle", () => CheckRollback(new()));
        group.Test("renderer teardown precedes native window and handle release", () =>
        {
            var renderer = new BrokenRenderer();
            var before = CheckRollback(new FailingFactory(renderer));
            var during = Assert.NotNull(renderer.AtDisposal);
            Assert.Equal((before.WindowsLive + 1, before.ManagedHandles + 1), (during.WindowsLive, during.ManagedHandles));
        });
    });

    static MacCounterSnapshot CheckRollback(FailingFactory? factory)
    {
        var platform = WindowTests.P;
        var previous = Renderers.EnvironmentOverride;
        var before = MacTestDiagnostics.Counters();
        try
        {
            if (factory is not null) Renderers.Register(factory);
            Environment.SetEnvironmentVariable("GPX_RENDERER", factory?.Name ?? "unregistered-construction-test");
            void Open() => platform.OpenWindow(new WindowOptions { Show = false, Focus = false });
            if (factory is not null) Assert.Throws<FactoryFailure>(Open);
            else Assert.Throws<InvalidOperationException>(Open);
            var after = MacTestDiagnostics.Counters();
            Assert.Equal(before.WindowsCreated + (factory is null ? 0 : 1), after.WindowsCreated);
            Assert.Equal((before.WindowsLive, before.ManagedHandles), (after.WindowsLive, after.ManagedHandles), "live native windows, managed handles");
            return before;
        }
        finally { Environment.SetEnvironmentVariable("GPX_RENDERER", previous); }
    }
}
