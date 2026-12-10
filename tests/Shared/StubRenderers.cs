using Gpx.Testing;

namespace Gpx.TestShared;

// Stateless renderer and factory stand-ins for the renderer-selection tests. Linked into Core, Linux, Windows and Testing.Tests;
// fakes that model a specific lifetime stay in their own suites.

/// <summary>A renderer that draws nothing and only reports its name and whether it is a software renderer.</summary>
sealed class StubRenderer(string name = "wgpu", bool software = false) : IRenderer
{
    public RendererInfo Info { get; } = new(name, "Fake", "Fake", "Unknown", software, "");
    public IPlatformAtlas Atlas => throw new NotSupportedException();
    public void Resize(IntSize devicePixels, float scaleFactor) { }
    public void Draw(Scene scene) { }
    public RgbaImage? Capture() => null;
    public void Dispose() { }
}

/// <summary>A factory registered under name that supports every surface and creates a <see cref="StubRenderer"/> with that name.</summary>
sealed class NamedFactory(string name) : IRendererFactoryBackend
{
    public string Name => name;
    public bool Supports(SurfaceKind kind) => true;
    public IRenderer CreateForSurface(PlatformSurface surface, IntSize devicePixels, float scaleFactor) => new StubRenderer(name);
    public IRenderer CreateOffscreen(IntSize devicePixels, float scaleFactor) => throw new NotSupportedException();
}

/// <summary>A "wgpu" factory that supports one surface kind, counts support checks and creations, and returns
/// <see cref="Renderer"/> or throws (failure as an InvalidOperationException, or <see cref="StartupFailure"/> as is).</summary>
sealed class StubFactory(SurfaceKind supportedSurface, string? failure = null) : IRendererFactoryBackend
{
    public string Name => "wgpu";
    public readonly IRenderer Renderer = new StubRenderer();
    public int SupportChecks, Created;
    public Exception? StartupFailure { get; init; }
    public bool Supports(SurfaceKind kind) { SupportChecks++; return kind == supportedSurface; }
    public IRenderer CreateForSurface(PlatformSurface surface, IntSize devicePixels, float scaleFactor)
    {
        Assert.Equal(supportedSurface, surface.Kind);
        Created++;
        if (StartupFailure is not null) throw StartupFailure;
        return failure is null ? Renderer : throw new InvalidOperationException(failure);
    }
    public IRenderer CreateOffscreen(IntSize devicePixels, float scaleFactor) => throw new NotSupportedException();
}

static class RendererSelectionConformance
{
    /// <summary>The body of each desktop suite's "honors a registered explicit renderer and rejects an unknown name" test (each
    /// suite keeps its own id): an explicit name selects the registered factory, case- and whitespace-insensitively, and an
    /// unregistered explicit name fails instead of falling back.</summary>
    public static void HonorsExplicit(string prefix, Func<string, IRenderer> select)
    {
        var name = prefix + "-external-renderer";
        Renderers.Register(new NamedFactory(name));
        using (var renderer = select(" " + name.ToUpperInvariant() + " "))
            Assert.Equal(name, renderer.Info.Renderer);
        var error = Assert.Throws<InvalidOperationException>(() => select(prefix + "-not-registered"));
        Assert.True(error.Message.Contains("IRendererFactory registered", StringComparison.Ordinal), error.Message);
    }
}
