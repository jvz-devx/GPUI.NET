using System.Collections.Immutable;
using Microsoft.CodeAnalysis;

namespace Gpx.Analyzers;

/// <summary>The Gpx and BCL symbols the rules key on, resolved once per compilation in a CompilationStartAction. Rules compare
/// symbols, never names, so a user type called <c>App</c> or a namespace alias changes nothing. <see cref="TryCreate"/> returns
/// null when the compilation does not reference Gpx, and the rule registers no further actions.</summary>
internal sealed class GpxSymbols
{
    readonly ImmutableArray<IAssemblySymbol> _family;
    readonly ImmutableArray<INamedTypeSymbol> _taskTypes;
    readonly INamedTypeSymbol? _asyncMethodBuilder;

    GpxSymbols(INamedTypeSymbol app, INamedTypeSymbol? context, INamedTypeSymbol? obsolete, ImmutableArray<IAssemblySymbol> family,
        ImmutableArray<INamedTypeSymbol> taskTypes, INamedTypeSymbol? asyncMethodBuilder)
    {
        App = app;
        Context = context;
        Obsolete = obsolete;
        _family = family;
        _taskTypes = taskTypes;
        _asyncMethodBuilder = asyncMethodBuilder;
    }

    /// <summary><c>Gpx.App</c>.</summary>
    public INamedTypeSymbol App { get; }

    /// <summary><c>Gpx.Context&lt;T&gt;</c> (unconstructed).</summary>
    public INamedTypeSymbol? Context { get; }

    /// <summary><c>System.ObsoleteAttribute</c>.</summary>
    public INamedTypeSymbol? Obsolete { get; }

    public static GpxSymbols? TryCreate(Compilation compilation)
    {
        var app = compilation.GetTypeByMetadataName("Gpx.App");
        if (app is null) return null;
        // The assemblies whose public callbacks the rules guard: Gpx, Gpx.Components and Gpx.Kit, found through a type each declares.
        var family = ImmutableArray.CreateBuilder<IAssemblySymbol>();
        foreach (var anchor in new[] { app, compilation.GetTypeByMetadataName("Gpx.Components.TextInput"), compilation.GetTypeByMetadataName("Gpx.ComponentKit.Kit") })
            if (anchor?.ContainingAssembly is { } assembly && !family.Contains(assembly, SymbolEqualityComparer.Default)) family.Add(assembly);
        var tasks = ImmutableArray.CreateBuilder<INamedTypeSymbol>();
        foreach (var name in new[] { "System.Threading.Tasks.Task", "System.Threading.Tasks.Task`1", "System.Threading.Tasks.ValueTask", "System.Threading.Tasks.ValueTask`1" })
            if (compilation.GetTypeByMetadataName(name) is { } type) tasks.Add(type);
        return new GpxSymbols(app, compilation.GetTypeByMetadataName("Gpx.Context`1"), compilation.GetTypeByMetadataName("System.ObsoleteAttribute"),
            family.ToImmutable(), tasks.ToImmutable(), compilation.GetTypeByMetadataName("System.Runtime.CompilerServices.AsyncMethodBuilderAttribute"));
    }

    /// <summary>True for a symbol declared in Gpx, Gpx.Components or Gpx.Kit.</summary>
    public bool IsGpx(ISymbol symbol) => symbol.ContainingAssembly is { } assembly && _family.Contains(assembly, SymbolEqualityComparer.Default);

    /// <summary>True for <c>App</c> and every type derived from it (<c>Context&lt;T&gt;</c>).</summary>
    public bool IsApp(ITypeSymbol? type)
    {
        for (var t = type as INamedTypeSymbol; t is not null; t = t.BaseType)
            if (SymbolEqualityComparer.Default.Equals(t, App)) return true;
        return false;
    }

    /// <summary>True for a constructed <c>Context&lt;T&gt;</c>.</summary>
    public bool IsContext(ITypeSymbol? type) => Context is not null && SymbolEqualityComparer.Default.Equals(type?.OriginalDefinition, Context);

    /// <summary>True for Task, Task&lt;T&gt;, ValueTask, ValueTask&lt;T&gt; and any other awaitable type an async method can return
    /// (a type with [AsyncMethodBuilder]). A type parameter is not task-like: its argument is chosen by the caller.</summary>
    public bool IsTaskLike(ITypeSymbol type)
    {
        if (type is not INamedTypeSymbol named) return false;
        if (_taskTypes.Contains(named.OriginalDefinition, SymbolEqualityComparer.Default)) return true;
        return _asyncMethodBuilder is not null && named.GetAttributes().Any(a => SymbolEqualityComparer.Default.Equals(a.AttributeClass, _asyncMethodBuilder));
    }

    /// <summary>True when the symbol carries <c>[Obsolete(message, error: true)]</c>: the compiler already rejects every use (CS0619).</summary>
    public bool IsObsoleteError(ISymbol symbol)
    {
        if (Obsolete is null) return false;
        foreach (var attribute in symbol.GetAttributes())
            if (SymbolEqualityComparer.Default.Equals(attribute.AttributeClass, Obsolete) &&
                attribute.ConstructorArguments.Length == 2 && attribute.ConstructorArguments[1].Value is true)
                return true;
        return false;
    }
}
