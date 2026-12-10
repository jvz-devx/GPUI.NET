using System.Collections.Immutable;
using Microsoft.CodeAnalysis;

namespace Gpx.Analyzers;

/// <summary>The entity, window and test-host types the 1xxx ownership rules key on, resolved once per compilation. Null when the
/// compilation does not reference Gpx. Private to the 1xxx rules until GpxSymbols carries these types (R10-FOUNDATION entry 2); then
/// the lookups move there.</summary>
internal sealed class BorrowSymbols
{
    readonly ImmutableArray<IAssemblySymbol> _family;

    BorrowSymbols(GpxSymbols gpx, Compilation compilation, INamedTypeSymbol entity, INamedTypeSymbol weakEntity, INamedTypeSymbol context)
    {
        Gpx = gpx;
        Entity = entity;
        WeakEntity = weakEntity;
        Context = context;
        AnyEntity = compilation.GetTypeByMetadataName("Gpx.AnyEntity");
        Window = compilation.GetTypeByMetadataName("Gpx.Window");
        AnyWindowHandle = compilation.GetTypeByMetadataName("Gpx.AnyWindowHandle");
        WindowHandle = compilation.GetTypeByMetadataName("Gpx.WindowHandle`1");
        IRender = compilation.GetTypeByMetadataName("Gpx.IRender`1");
        IRenderOnce = compilation.GetTypeByMetadataName("Gpx.IRenderOnce");
        IIntoElement = compilation.GetTypeByMetadataName("Gpx.IIntoElement");
        TestAppContext = compilation.GetTypeByMetadataName("Gpx.Headless.TestAppContext");
        VisualTestContext = compilation.GetTypeByMetadataName("Gpx.Headless.VisualTestContext");
        UiSession = compilation.GetTypeByMetadataName("Gpx.Testing.UiSession");
        // The assemblies whose callbacks hand out leased contexts: Gpx, Gpx.Components, Gpx.Kit, and the headless and testing hosts.
        var family = ImmutableArray.CreateBuilder<IAssemblySymbol>();
        foreach (var anchor in new[] { gpx.App, compilation.GetTypeByMetadataName("Gpx.Components.TextInput"), compilation.GetTypeByMetadataName("Gpx.ComponentKit.Kit"), TestAppContext, UiSession })
            if (anchor?.ContainingAssembly is { } assembly && !family.Contains(assembly, SymbolEqualityComparer.Default)) family.Add(assembly);
        _family = family.ToImmutable();
    }

    public GpxSymbols Gpx { get; }
    public INamedTypeSymbol Entity { get; }
    public INamedTypeSymbol WeakEntity { get; }
    public INamedTypeSymbol Context { get; }
    public INamedTypeSymbol App => Gpx.App;
    public INamedTypeSymbol? AnyEntity { get; }
    public INamedTypeSymbol? Window { get; }
    public INamedTypeSymbol? AnyWindowHandle { get; }
    public INamedTypeSymbol? WindowHandle { get; }
    public INamedTypeSymbol? IRender { get; }
    public INamedTypeSymbol? IRenderOnce { get; }
    public INamedTypeSymbol? IIntoElement { get; }
    public INamedTypeSymbol? TestAppContext { get; }
    public INamedTypeSymbol? VisualTestContext { get; }
    public INamedTypeSymbol? UiSession { get; }

    public static BorrowSymbols? TryCreate(Compilation compilation)
    {
        if (GpxSymbols.TryCreate(compilation) is not { } gpx) return null;
        var entity = compilation.GetTypeByMetadataName("Gpx.Entity`1");
        var weak = compilation.GetTypeByMetadataName("Gpx.WeakEntity`1");
        var context = compilation.GetTypeByMetadataName("Gpx.Context`1");
        return entity is null || weak is null || context is null ? null : new BorrowSymbols(gpx, compilation, entity, weak, context);
    }

    /// <summary>True when <paramref name="type"/> is <paramref name="definition"/> or a construction of it.</summary>
    public static bool Is(ITypeSymbol? type, INamedTypeSymbol? definition) =>
        definition is not null && type is not null && SymbolEqualityComparer.Default.Equals(type.OriginalDefinition, definition);

    /// <summary>True for a symbol declared in Gpx, Gpx.Components, Gpx.Kit, Gpx.Platform.Headless or Gpx.Testing.</summary>
    public bool InFamily(ISymbol symbol) => symbol.ContainingAssembly is { } assembly && _family.Contains(assembly, SymbolEqualityComparer.Default);

    /// <summary>The <c>T</c> of a <c>Context&lt;T&gt;</c>, else null.</summary>
    public ITypeSymbol? ContextEntityType(ITypeSymbol? type) =>
        Is(type, Context) && type is INamedTypeSymbol { TypeArguments.Length: 1 } named ? named.TypeArguments[0] : null;
}
