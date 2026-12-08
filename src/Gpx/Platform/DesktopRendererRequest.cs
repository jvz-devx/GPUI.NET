[assembly: System.Runtime.CompilerServices.InternalsVisibleTo("Gpx.Windows.Tests")]
[assembly: System.Runtime.CompilerServices.InternalsVisibleTo("Gpx.Testing.Tests")]

namespace Gpx;

internal readonly record struct DesktopRendererRequest(string Choice)
{
    const string Direct3D11 = "d3d11";

    public bool IsAutomatic => Choice == "auto";
    public bool UsesWgpu => Choice is "auto" or "wgpu";
    public bool UsesCpu => Choice is "cg" or "software" or "cpu";
    public string FactoryName => IsAutomatic ? "wgpu" : Choice;

    public static DesktopRendererRequest Parse(string? environmentOverride, RendererPreference preference) =>
        new(Normalize(environmentOverride) ?? (preference switch
        {
            RendererPreference.Wgpu => "wgpu",
            RendererPreference.Metal => "metal",
            RendererPreference.Direct3D11 => Direct3D11,
            RendererPreference.CoreGraphics => "cg",
            RendererPreference.Software => "software",
            _ => "auto",
        }));

    public static string? Normalize(string? value) => value?.Trim().ToLowerInvariant() switch
    {
        null or "" => null,
        "coregraphics" => "cg",
        var choice => choice,
    };

    public Selection Select(SurfaceKind surface, string? metalFallbackReason, string? cpuReason,
        IRendererFactory? preferredFactory = null, Func<string, IRendererFactory?>? find = null,
        bool autoUsesBuiltIn = false, Func<string?>? preflight = null)
    {
        if (Choice == Direct3D11)
            throw new PlatformNotSupportedException("Direct3D11 is not implemented. Use Wgpu for Direct3D 12 on Windows or Auto for the platform default.");
        if (UsesCpu) return new(this, null, cpuReason);
        if (Choice == "metal") return new(this, null, metalFallbackReason);
        if (IsAutomatic && autoUsesBuiltIn) return new(this, null, null);

        var factory = find is not null ? find(FactoryName)
            : UsesWgpu || string.Equals(preferredFactory?.Name, FactoryName, StringComparison.OrdinalIgnoreCase) ? preferredFactory
            : Renderers.Find(FactoryName);
        factory = ResolveFactory(factory, surface, out var reason);
        if (factory is not null && UsesWgpu && preflight?.Invoke() is { } problem)
            return new(this, null, problem);
        return new(this, factory, reason);
    }

    IRendererFactory? ResolveFactory(IRendererFactory? factory, SurfaceKind surface, out string? reason)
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

    IRenderer? TryCreate(IRendererFactory factory, Func<IRendererFactory, IRenderer> create,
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

    public void ReportFallback(string? reason, string actualRenderer)
    {
        if (!IsAutomatic && !UsesCpu && reason is not null)
            Console.Error.WriteLine($"[gpx] renderer '{Choice}' requested; {reason}; falling back to '{actualRenderer}'.");
    }

    internal readonly record struct Selection(DesktopRendererRequest Request, IRendererFactory? Factory, string? Reason)
    {
        public IRenderer? TryCreate(Func<IRendererFactory, IRenderer> create, out string? reason, out Exception? failure)
        {
            reason = Reason;
            failure = null;
            return Factory is { } factory ? Request.TryCreate(factory, create, out reason, out failure) : null;
        }

        public IRenderer Create(Func<IRendererFactory, IRenderer> create, Func<string?, IRenderer> createFallback, out string? reason)
        {
            if (TryCreate(create, out reason, out _) is { } renderer) return renderer;
            var fallback = createFallback(reason);
            Request.ReportFallback(reason, fallback.Info.Renderer);
            return fallback;
        }
    }
}
