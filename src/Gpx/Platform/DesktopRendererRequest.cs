[assembly: System.Runtime.CompilerServices.InternalsVisibleTo("Gpx.Windows.Tests")]

namespace Gpx;

internal readonly record struct DesktopRendererRequest(string Choice)
{
    public bool IsAutomatic => Choice == "auto";
    public bool UsesWgpu => Choice is "auto" or "wgpu";
    public bool UsesCpu => Choice is "cg" or "software" or "cpu";
    public string FactoryName => IsAutomatic ? "wgpu" : Choice;

    public static DesktopRendererRequest Parse(string? environmentOverride, RendererPreference preference) =>
        new(Normalize(environmentOverride) ?? (preference switch
        {
            RendererPreference.Wgpu => "wgpu",
            RendererPreference.Metal => "metal",
            RendererPreference.Direct3D11 => "d3d11",
            RendererPreference.CoreGraphics => "cg",
            _ => "auto",
        }));

    public static string? Normalize(string? value) => value?.Trim().ToLowerInvariant() switch
    {
        null or "" => null,
        "coregraphics" => "cg",
        var choice => choice,
    };

    public IRendererFactory? ResolveFactory(IRendererFactory? factory, SurfaceKind surface, out string? reason)
    {
        try
        {
            reason = factory is null ? $"no \"{FactoryName}\" IRendererFactory registered (Renderers.Register)"
                : !factory.Supports(surface) ? $"{FactoryName} factory does not support {surface} surfaces" : null;
        }
        catch (Exception exception) when (UsesWgpu)
        {
            reason = $"{FactoryName} Supports({surface}) failed: {exception.Message}";
        }
        if (reason is null) return factory;
        if (!UsesWgpu) throw new InvalidOperationException(reason);
        return null;
    }

    public IRenderer? TryCreate(IRendererFactory factory, Func<IRendererFactory, IRenderer> create,
        out string? reason, out Exception? failure)
    {
        reason = null;
        failure = null;
        try { return create(factory); }
        catch (Exception exception) when (UsesWgpu)
        {
            reason = $"{FactoryName} CreateForSurface failed: {exception.Message}";
            failure = exception;
            return null;
        }
    }

    public IRenderer CreateFallback(string? reason, Func<string?, IRenderer> create)
    {
        var renderer = create(reason);
        ReportFallback(reason, renderer.Info.Renderer);
        return renderer;
    }

    public void ReportFallback(string? reason, string actualRenderer)
    {
        if (!IsAutomatic && !UsesCpu && reason is not null)
            Console.Error.WriteLine($"[gpx] renderer '{Choice}' requested; {reason}; falling back to '{actualRenderer}'.");
    }
}
