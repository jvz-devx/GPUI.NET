using Gpx.Testing;
using Gpx.Platform.Linux.Rendering;

namespace Gpx.Linux.Tests;

static class LinuxRendererSelectionTests
{
    public static void Register(TestRegistry tests) => tests.Test("linux renderer: Linux honors a registered explicit renderer and rejects an unknown name", () =>
    {
        const string name = "r6-external-renderer";
        Renderers.Register(new NamedFactory(name));
        foreach (var surface in new[] { SurfaceKind.XlibWindow, SurfaceKind.WaylandSurface })
        {
            IRenderer Create(IRendererFactory factory) => factory.CreateForSurface(new PlatformSurface(surface, 0, 0), new IntSize(4, 4), 1);
            IRenderer NoFallback(string? reason) => throw new Exception("unexpected fallback: " + reason);
            IRenderer Select(string name) => LinuxRendererSelection.Create(name, RendererPreference.Auto, surface, null, Create, NoFallback, out _);
            using var renderer = Select(" R6-EXTERNAL-RENDERER ");
            Assert.Equal(name, renderer.Info.Renderer);
            var error = Assert.Throws<InvalidOperationException>(() => Select("r6-not-registered"));
            Assert.True(error.Message.Contains("IRendererFactory registered", StringComparison.Ordinal));
        }
    });

    sealed class NamedFactory(string name) : IRendererFactory
    {
        public string Name => name;
        public bool Supports(SurfaceKind kind) => true;
        public IRenderer CreateForSurface(PlatformSurface surface, IntSize devicePixels, float scaleFactor) => new FakeRenderer(name);
        public IRenderer CreateOffscreen(IntSize devicePixels, float scaleFactor) => throw new NotSupportedException();
    }

    sealed class FakeRenderer(string name) : IRenderer
    {
        public RendererInfo Info => new(name, "None", "", "Unknown", false, "");
        public IPlatformAtlas Atlas => throw new NotSupportedException();
        public void Resize(IntSize devicePixels, float scaleFactor) { }
        public void Draw(Scene scene) { }
        public RgbaImage? Capture() => null;
        public void Dispose() { }
    }
}
