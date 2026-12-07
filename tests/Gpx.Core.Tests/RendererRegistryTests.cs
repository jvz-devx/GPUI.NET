using Gpx.Testing;

namespace Gpx.Core.Tests;

static class RendererRegistryTests
{
    sealed class Factory(string name) : IRendererFactory
    {
        public string Name => name;
        public bool Supports(SurfaceKind kind) => false;
        public IRenderer CreateForSurface(PlatformSurface surface, IntSize devicePixels, float scaleFactor) => throw new NotSupportedException();
        public IRenderer CreateOffscreen(IntSize devicePixels, float scaleFactor) => throw new NotSupportedException();
    }

    public static void Register(TestRegistry tests) => tests.Test("renderer-registry/replaces a differently cased registration", () =>
    {
        var first = new Factory("registry-test");
        var second = new Factory("REGISTRY-TEST");
        Renderers.Register(first);
        Renderers.Register(second);
        Assert.SequenceEqual(new[] { second }, Renderers.All.Where(factory => string.Equals(factory.Name, first.Name, StringComparison.OrdinalIgnoreCase)));
        Assert.Equal<IRendererFactory?>(second, Renderers.Find("Registry-Test"));
    });
}
