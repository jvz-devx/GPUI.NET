namespace Gpx.Analyzers;

/// <summary>The render-phase and cache rules' view of the Gpx symbols (GPX6xxx, GPX7xxx): the shared <see cref="GpxSymbols"/> plus the
/// few element and text types only these rules need. Null when the compilation does not reference Gpx or its Gpx lacks <c>Window</c>,
/// <c>Ui</c> or <c>IInteractiveElement</c>.</summary>
internal sealed class RenderPhaseSymbols
{
    RenderPhaseSymbols(GpxSymbols gpx, Compilation compilation, INamedTypeSymbol window, INamedTypeSymbol ui, INamedTypeSymbol interactive)
    {
        Gpx = gpx;
        Window = window;
        Ui = ui;
        InteractiveElement = interactive;
        Core = window.ContainingAssembly;
        ListElement = compilation.GetTypeByMetadataName("Gpx.ListElement");
        ShapedLine = compilation.GetTypeByMetadataName("Gpx.ShapedLine");
        WrappedLine = compilation.GetTypeByMetadataName("Gpx.WrappedLine");
        Enumerable = compilation.GetTypeByMetadataName("System.Linq.Enumerable");
        ListOfT = compilation.GetTypeByMetadataName("System.Collections.Generic.List`1");
        Array = compilation.GetSpecialType(SpecialType.System_Array);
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
    public INamedTypeSymbol? ListElement { get; }
    public INamedTypeSymbol? ShapedLine { get; }
    public INamedTypeSymbol? WrappedLine { get; }

    /// <summary><c>System.Linq.Enumerable</c>, <c>List&lt;T&gt;</c> and <c>System.Array</c>: their callbacks (<c>Select</c>,
    /// <c>ForEach</c>) run once per item.</summary>
    public INamedTypeSymbol? Enumerable { get; }
    public INamedTypeSymbol? ListOfT { get; }
    public INamedTypeSymbol Array { get; }

    /// <summary>Interactive Gpx elements that start without an id: <c>Div</c>, <c>Img</c>, <c>Svg</c>, <c>SurfaceElement</c> and
    /// <c>ListElement</c>. <c>UniformList</c> is not one: its constructor takes the id.</summary>
    public ImmutableArray<INamedTypeSymbol> IdlessElements { get; }

    static readonly CompilationCache<RenderPhaseSymbols> s_cache = new(Create);
    public static RenderPhaseSymbols? TryCreate(Compilation compilation) => s_cache.Get(compilation);

    static RenderPhaseSymbols? Create(Compilation compilation)
    {
        if (GpxSymbols.TryCreate(compilation) is not { Window: { } window, Ui: { } ui, IInteractiveElement: { } interactive } gpx) return null;
        return new RenderPhaseSymbols(gpx, compilation, window, ui, interactive);
    }

    /// <summary>True for a symbol declared in the Gpx core assembly.</summary>
    public bool IsCore(ISymbol symbol) => SymbolEqualityComparer.Default.Equals(symbol.ContainingAssembly, Core);
}
