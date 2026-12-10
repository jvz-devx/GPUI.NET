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

    // The Gpx types the rules key on (RULE-CATALOG "GpxSymbols"). Null when the defining assembly is not referenced; Kit, Testing
    // and Headless are optional, the Gpx ones are present whenever App is.

    /// <summary><c>Gpx.Entity&lt;T&gt;</c> (unconstructed).</summary>
    public INamedTypeSymbol? Entity { get; private set; }

    /// <summary><c>Gpx.WeakEntity&lt;T&gt;</c> (unconstructed).</summary>
    public INamedTypeSymbol? WeakEntity { get; private set; }

    /// <summary><c>Gpx.AnyEntity</c>.</summary>
    public INamedTypeSymbol? AnyEntity { get; private set; }

    /// <summary><c>Gpx.Window</c>.</summary>
    public INamedTypeSymbol? Window { get; private set; }

    /// <summary><c>Gpx.AnyWindowHandle</c>.</summary>
    public INamedTypeSymbol? AnyWindowHandle { get; private set; }

    /// <summary><c>Gpx.WindowHandle&lt;V&gt;</c> (unconstructed).</summary>
    public INamedTypeSymbol? WindowHandle { get; private set; }

    /// <summary><c>Gpx.IRender&lt;T&gt;</c> (unconstructed).</summary>
    public INamedTypeSymbol? IRender { get; private set; }

    /// <summary><c>Gpx.IRenderOnce</c>.</summary>
    public INamedTypeSymbol? IRenderOnce { get; private set; }

    /// <summary><c>Gpx.Element&lt;TLayout, TPrepaint&gt;</c> (unconstructed).</summary>
    public INamedTypeSymbol? Element { get; private set; }

    /// <summary><c>Gpx.AnyElement</c>.</summary>
    public INamedTypeSymbol? AnyElement { get; private set; }

    /// <summary><c>Gpx.Subscription</c>.</summary>
    public INamedTypeSymbol? Subscription { get; private set; }

    /// <summary><c>Gpx.FocusHandle</c>.</summary>
    public INamedTypeSymbol? FocusHandle { get; private set; }

    /// <summary><c>Gpx.BackgroundExecutor</c>.</summary>
    public INamedTypeSymbol? BackgroundExecutor { get; private set; }

    /// <summary><c>Gpx.SurfaceSource</c>.</summary>
    public INamedTypeSymbol? SurfaceSource { get; private set; }

    /// <summary><c>Gpx.SurfaceFrame</c>.</summary>
    public INamedTypeSymbol? SurfaceFrame { get; private set; }

    /// <summary><c>Gpx.IAction</c>.</summary>
    public INamedTypeSymbol? IAction { get; private set; }

    /// <summary><c>Gpx.ActionRegistry</c>.</summary>
    public INamedTypeSymbol? ActionRegistry { get; private set; }

    /// <summary><c>Gpx.KeyBinding</c>.</summary>
    public INamedTypeSymbol? KeyBinding { get; private set; }

    /// <summary><c>Gpx.Keystroke</c>.</summary>
    public INamedTypeSymbol? Keystroke { get; private set; }

    /// <summary><c>Gpx.KeyContext</c>.</summary>
    public INamedTypeSymbol? KeyContext { get; private set; }

    /// <summary><c>Gpx.KeyBindingContextPredicate</c>.</summary>
    public INamedTypeSymbol? KeyBindingContextPredicate { get; private set; }

    /// <summary><c>Gpx.ListState</c>.</summary>
    public INamedTypeSymbol? ListState { get; private set; }

    /// <summary><c>Gpx.UniformListScrollHandle</c>.</summary>
    public INamedTypeSymbol? UniformListScrollHandle { get; private set; }

    /// <summary><c>Gpx.ScrollHandle</c>.</summary>
    public INamedTypeSymbol? ScrollHandle { get; private set; }

    /// <summary><c>Gpx.Ui</c>.</summary>
    public INamedTypeSymbol? Ui { get; private set; }

    /// <summary><c>Gpx.Div</c>.</summary>
    public INamedTypeSymbol? Div { get; private set; }

    /// <summary><c>Gpx.IInteractiveElement</c>.</summary>
    public INamedTypeSymbol? IInteractiveElement { get; private set; }

    /// <summary><c>Gpx.ComponentKit.Kit</c>, when Gpx.Kit is referenced.</summary>
    public INamedTypeSymbol? Kit { get; private set; }

    /// <summary><c>Gpx.Testing.UiSession</c>, when Gpx.Testing is referenced.</summary>
    public INamedTypeSymbol? UiSession { get; private set; }

    /// <summary><c>Gpx.Headless.TestAppContext</c>, when Gpx.Platform.Headless is referenced.</summary>
    public INamedTypeSymbol? TestAppContext { get; private set; }

    /// <summary><c>Gpx.Headless.VisualTestContext</c>, when Gpx.Platform.Headless is referenced.</summary>
    public INamedTypeSymbol? VisualTestContext { get; private set; }

    /// <summary><c>Gpx.IIntoElement</c>.</summary>
    public INamedTypeSymbol? IIntoElement { get; private set; }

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
        var symbols = new GpxSymbols(app, compilation.GetTypeByMetadataName("Gpx.Context`1"), compilation.GetTypeByMetadataName("System.ObsoleteAttribute"),
            family.ToImmutable(), tasks.ToImmutable(), compilation.GetTypeByMetadataName("System.Runtime.CompilerServices.AsyncMethodBuilderAttribute"));
        symbols.Entity = compilation.GetTypeByMetadataName("Gpx.Entity`1");
        symbols.WeakEntity = compilation.GetTypeByMetadataName("Gpx.WeakEntity`1");
        symbols.AnyEntity = compilation.GetTypeByMetadataName("Gpx.AnyEntity");
        symbols.Window = compilation.GetTypeByMetadataName("Gpx.Window");
        symbols.AnyWindowHandle = compilation.GetTypeByMetadataName("Gpx.AnyWindowHandle");
        symbols.WindowHandle = compilation.GetTypeByMetadataName("Gpx.WindowHandle`1");
        symbols.IRender = compilation.GetTypeByMetadataName("Gpx.IRender`1");
        symbols.IRenderOnce = compilation.GetTypeByMetadataName("Gpx.IRenderOnce");
        symbols.Element = compilation.GetTypeByMetadataName("Gpx.Element`2");
        symbols.AnyElement = compilation.GetTypeByMetadataName("Gpx.AnyElement");
        symbols.Subscription = compilation.GetTypeByMetadataName("Gpx.Subscription");
        symbols.FocusHandle = compilation.GetTypeByMetadataName("Gpx.FocusHandle");
        symbols.BackgroundExecutor = compilation.GetTypeByMetadataName("Gpx.BackgroundExecutor");
        symbols.SurfaceSource = compilation.GetTypeByMetadataName("Gpx.SurfaceSource");
        symbols.SurfaceFrame = compilation.GetTypeByMetadataName("Gpx.SurfaceFrame");
        symbols.IAction = compilation.GetTypeByMetadataName("Gpx.IAction");
        symbols.ActionRegistry = compilation.GetTypeByMetadataName("Gpx.ActionRegistry");
        symbols.KeyBinding = compilation.GetTypeByMetadataName("Gpx.KeyBinding");
        symbols.Keystroke = compilation.GetTypeByMetadataName("Gpx.Keystroke");
        symbols.KeyContext = compilation.GetTypeByMetadataName("Gpx.KeyContext");
        symbols.KeyBindingContextPredicate = compilation.GetTypeByMetadataName("Gpx.KeyBindingContextPredicate");
        symbols.ListState = compilation.GetTypeByMetadataName("Gpx.ListState");
        symbols.UniformListScrollHandle = compilation.GetTypeByMetadataName("Gpx.UniformListScrollHandle");
        symbols.ScrollHandle = compilation.GetTypeByMetadataName("Gpx.ScrollHandle");
        symbols.Ui = compilation.GetTypeByMetadataName("Gpx.Ui");
        symbols.Div = compilation.GetTypeByMetadataName("Gpx.Div");
        symbols.IInteractiveElement = compilation.GetTypeByMetadataName("Gpx.IInteractiveElement");
        symbols.Kit = compilation.GetTypeByMetadataName("Gpx.ComponentKit.Kit");
        symbols.UiSession = compilation.GetTypeByMetadataName("Gpx.Testing.UiSession");
        symbols.TestAppContext = compilation.GetTypeByMetadataName("Gpx.Headless.TestAppContext");
        symbols.VisualTestContext = compilation.GetTypeByMetadataName("Gpx.Headless.VisualTestContext");
        symbols.IIntoElement = compilation.GetTypeByMetadataName("Gpx.IIntoElement");
        return symbols;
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

    /// <summary>True when <paramref name="type"/> is <paramref name="definition"/> or a construction of it.</summary>
    public static bool Is(ITypeSymbol? type, INamedTypeSymbol? definition) =>
        definition is not null && SymbolEqualityComparer.Default.Equals(type?.OriginalDefinition, definition);

    /// <summary>True for a constructed <c>Context&lt;T&gt;</c>.</summary>
    public bool IsContext(ITypeSymbol? type) => Context is not null && SymbolEqualityComparer.Default.Equals(type?.OriginalDefinition, Context);

    /// <summary>The <c>T</c> of a <c>Context&lt;T&gt;</c>, else null.</summary>
    public ITypeSymbol? ContextEntityType(ITypeSymbol? type) => IsContext(type) && type is INamedTypeSymbol { TypeArguments.Length: 1 } named ? named.TypeArguments[0] : null;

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
