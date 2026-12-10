using System.Collections.Immutable;
using Microsoft.CodeAnalysis;

namespace Gpx.Analyzers;

/// <summary>The Gpx symbols the render-phase and cache rules (GPX6xxx, GPX7xxx) key on, resolved once per compilation. Null when the
/// compilation does not reference Gpx or the Gpx it references lacks <c>Window</c>, <c>Ui</c> or <c>IInteractiveElement</c>.</summary>
internal sealed class RenderPhaseSymbols
{
    RenderPhaseSymbols(GpxSymbols gpx, Compilation compilation, INamedTypeSymbol window, INamedTypeSymbol ui, INamedTypeSymbol interactive)
    {
        Gpx = gpx;
        Window = window;
        Ui = ui;
        InteractiveElement = interactive;
        Core = window.ContainingAssembly;
        IRender = compilation.GetTypeByMetadataName("Gpx.IRender`1");
        IRenderOnce = compilation.GetTypeByMetadataName("Gpx.IRenderOnce");
        Element = compilation.GetTypeByMetadataName("Gpx.Element`2");
        Entity = compilation.GetTypeByMetadataName("Gpx.Entity`1");
        WeakEntity = compilation.GetTypeByMetadataName("Gpx.WeakEntity`1");
        Canvas = compilation.GetTypeByMetadataName("Gpx.Canvas`1");
        ListElement = compilation.GetTypeByMetadataName("Gpx.ListElement");
        UniformList = compilation.GetTypeByMetadataName("Gpx.UniformList");
        ContainerQuery = compilation.GetTypeByMetadataName("Gpx.ContainerQuery");
        ShapedLine = compilation.GetTypeByMetadataName("Gpx.ShapedLine");
        WrappedLine = compilation.GetTypeByMetadataName("Gpx.WrappedLine");
        var roots = ImmutableArray.CreateBuilder<INamedTypeSymbol>();
        foreach (string name in new[] { "Gpx.Div", "Gpx.Img", "Gpx.Svg", "Gpx.SurfaceElement", "Gpx.ListElement" })
            if (compilation.GetTypeByMetadataName(name) is { } type) roots.Add(type);
        IdlessElements = roots.ToImmutable();
    }

    public GpxSymbols Gpx { get; }

    /// <summary>The Gpx core assembly (the one that declares <c>Gpx.Window</c>).</summary>
    public IAssemblySymbol Core { get; }

    public INamedTypeSymbol Window { get; }
    public INamedTypeSymbol Ui { get; }
    public INamedTypeSymbol InteractiveElement { get; }
    public INamedTypeSymbol? IRender { get; }
    public INamedTypeSymbol? IRenderOnce { get; }
    public INamedTypeSymbol? Element { get; }
    public INamedTypeSymbol? Entity { get; }
    public INamedTypeSymbol? WeakEntity { get; }
    public INamedTypeSymbol? Canvas { get; }
    public INamedTypeSymbol? ListElement { get; }
    public INamedTypeSymbol? UniformList { get; }
    public INamedTypeSymbol? ContainerQuery { get; }
    public INamedTypeSymbol? ShapedLine { get; }
    public INamedTypeSymbol? WrappedLine { get; }

    /// <summary>Interactive Gpx elements that start without an id: <c>Div</c>, <c>Img</c>, <c>Svg</c>, <c>SurfaceElement</c> and
    /// <c>ListElement</c>. <c>UniformList</c> is not one: its constructor takes the id.</summary>
    public ImmutableArray<INamedTypeSymbol> IdlessElements { get; }

    public static RenderPhaseSymbols? TryCreate(Compilation compilation)
    {
        if (GpxSymbols.TryCreate(compilation) is not { } gpx) return null;
        if (compilation.GetTypeByMetadataName("Gpx.Window") is not { } window || compilation.GetTypeByMetadataName("Gpx.Ui") is not { } ui ||
            compilation.GetTypeByMetadataName("Gpx.IInteractiveElement") is not { } interactive)
            return null;
        return new RenderPhaseSymbols(gpx, compilation, window, ui, interactive);
    }

    /// <summary>True for a symbol declared in the Gpx core assembly.</summary>
    public bool IsCore(ISymbol symbol) => SymbolEqualityComparer.Default.Equals(symbol.ContainingAssembly, Core);

    public static bool Is(ITypeSymbol? type, INamedTypeSymbol? expected) =>
        expected is not null && SymbolEqualityComparer.Default.Equals(type?.OriginalDefinition, expected);
}
