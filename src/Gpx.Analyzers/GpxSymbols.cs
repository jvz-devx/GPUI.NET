namespace Gpx.Analyzers;

/// <summary>The Gpx and BCL symbols the rules key on, resolved once per compilation in a CompilationStartAction. Rules compare
/// symbols, never names, so a user type called <c>App</c> or a namespace alias changes nothing. <see cref="TryCreate"/> returns
/// null when the compilation does not reference Gpx, and the rule registers no further actions.</summary>
internal sealed partial class GpxSymbols(Compilation compilation, INamedTypeSymbol app)
{
    static readonly CompilationCache<GpxSymbols> s_cache = new(c =>
        c.GetTypeByMetadataName("Gpx.App") is { } app ? new GpxSymbols(c, app) : null);

    public static GpxSymbols? TryCreate(Compilation compilation) => s_cache.Get(compilation);

    public Compilation Compilation { get; } = compilation;
    public INamedTypeSymbol App { get; } = app;

    // Key each type by its metadata name, including arity. Optional assemblies may be absent.
    public INamedTypeSymbol? Context { get; } = compilation.GetTypeByMetadataName("Gpx.Context`1");
    public INamedTypeSymbol? Obsolete { get; } = compilation.GetTypeByMetadataName("System.ObsoleteAttribute");
    public INamedTypeSymbol? Entity { get; } = compilation.GetTypeByMetadataName("Gpx.Entity`1");
    public INamedTypeSymbol? WeakEntity { get; } = compilation.GetTypeByMetadataName("Gpx.WeakEntity`1");
    public INamedTypeSymbol? AnyEntity { get; } = compilation.GetTypeByMetadataName("Gpx.AnyEntity");
    public INamedTypeSymbol? Window { get; } = compilation.GetTypeByMetadataName("Gpx.Window");
    public INamedTypeSymbol? AnyWindowHandle { get; } = compilation.GetTypeByMetadataName("Gpx.AnyWindowHandle");
    public INamedTypeSymbol? WindowHandle { get; } = compilation.GetTypeByMetadataName("Gpx.WindowHandle`1");
    public INamedTypeSymbol? IRender { get; } = compilation.GetTypeByMetadataName("Gpx.IRender`1");
    public INamedTypeSymbol? IRenderOnce { get; } = compilation.GetTypeByMetadataName("Gpx.IRenderOnce");
    public INamedTypeSymbol? Element { get; } = compilation.GetTypeByMetadataName("Gpx.Element`2");
    public INamedTypeSymbol? AnyElement { get; } = compilation.GetTypeByMetadataName("Gpx.AnyElement");
    public INamedTypeSymbol? Subscription { get; } = compilation.GetTypeByMetadataName("Gpx.Subscription");
    public INamedTypeSymbol? FocusHandle { get; } = compilation.GetTypeByMetadataName("Gpx.FocusHandle");
    public INamedTypeSymbol? BackgroundExecutor { get; } = compilation.GetTypeByMetadataName("Gpx.BackgroundExecutor");
    public INamedTypeSymbol? SurfaceSource { get; } = compilation.GetTypeByMetadataName("Gpx.SurfaceSource");
    public INamedTypeSymbol? SurfaceFrame { get; } = compilation.GetTypeByMetadataName("Gpx.SurfaceFrame");
    public INamedTypeSymbol? IAction { get; } = compilation.GetTypeByMetadataName("Gpx.IAction");
    public INamedTypeSymbol? ActionRegistry { get; } = compilation.GetTypeByMetadataName("Gpx.ActionRegistry");
    public INamedTypeSymbol? KeyBinding { get; } = compilation.GetTypeByMetadataName("Gpx.KeyBinding");
    public INamedTypeSymbol? Keystroke { get; } = compilation.GetTypeByMetadataName("Gpx.Keystroke");
    public INamedTypeSymbol? KeyContext { get; } = compilation.GetTypeByMetadataName("Gpx.KeyContext");
    public INamedTypeSymbol? KeyBindingContextPredicate { get; } = compilation.GetTypeByMetadataName("Gpx.KeyBindingContextPredicate");
    public INamedTypeSymbol? ListState { get; } = compilation.GetTypeByMetadataName("Gpx.ListState");
    public INamedTypeSymbol? UniformListScrollHandle { get; } = compilation.GetTypeByMetadataName("Gpx.UniformListScrollHandle");
    public INamedTypeSymbol? ScrollHandle { get; } = compilation.GetTypeByMetadataName("Gpx.ScrollHandle");
    public INamedTypeSymbol? Ui { get; } = compilation.GetTypeByMetadataName("Gpx.Ui");
    public INamedTypeSymbol? Div { get; } = compilation.GetTypeByMetadataName("Gpx.Div");
    public INamedTypeSymbol? IInteractiveElement { get; } = compilation.GetTypeByMetadataName("Gpx.IInteractiveElement");
    public INamedTypeSymbol? Kit { get; } = compilation.GetTypeByMetadataName("Gpx.ComponentKit.Kit");
    public INamedTypeSymbol? UiSession { get; } = compilation.GetTypeByMetadataName("Gpx.Testing.UiSession");
    public INamedTypeSymbol? TestAppContext { get; } = compilation.GetTypeByMetadataName("Gpx.Headless.TestAppContext");
    public INamedTypeSymbol? VisualTestContext { get; } = compilation.GetTypeByMetadataName("Gpx.Headless.VisualTestContext");
    public INamedTypeSymbol? IIntoElement { get; } = compilation.GetTypeByMetadataName("Gpx.IIntoElement");
    public INamedTypeSymbol? ContextExtensions { get; } = compilation.GetTypeByMetadataName("Gpx.ContextExtensions");
    public INamedTypeSymbol? ThemeExtensions { get; } = compilation.GetTypeByMetadataName("Gpx.Styling.ThemeExtensions");
    public INamedTypeSymbol? ActiveTheme { get; } = compilation.GetTypeByMetadataName("Gpx.Styling.ActiveTheme");
    public INamedTypeSymbol? SystemWindowTabController { get; } = compilation.GetTypeByMetadataName("Gpx.SystemWindowTabController");
    public INamedTypeSymbol? Task { get; } = compilation.GetTypeByMetadataName("System.Threading.Tasks.Task");
    public INamedTypeSymbol? TaskOfT { get; } = compilation.GetTypeByMetadataName("System.Threading.Tasks.Task`1");

    readonly INamedTypeSymbol? _textInput = compilation.GetTypeByMetadataName("Gpx.Components.TextInput");
    readonly INamedTypeSymbol? _valueTask = compilation.GetTypeByMetadataName("System.Threading.Tasks.ValueTask");
    readonly INamedTypeSymbol? _valueTaskOfT = compilation.GetTypeByMetadataName("System.Threading.Tasks.ValueTask`1");
    readonly INamedTypeSymbol? _asyncMethodBuilder = compilation.GetTypeByMetadataName("System.Runtime.CompilerServices.AsyncMethodBuilderAttribute");

    /// <summary>True for a symbol declared in Gpx, Gpx.Components or Gpx.Kit.</summary>
    public bool IsGpx(ISymbol symbol) => symbol.ContainingAssembly is { } assembly &&
        (SymbolEqualityComparer.Default.Equals(assembly, App.ContainingAssembly) ||
         SymbolEqualityComparer.Default.Equals(assembly, _textInput?.ContainingAssembly) ||
         SymbolEqualityComparer.Default.Equals(assembly, Kit?.ContainingAssembly));

    public bool RendersItself(INamedTypeSymbol type) =>
        type.AllInterfaces.Any(i => Is(i, IRender) && SymbolEqualityComparer.Default.Equals(i.TypeArguments[0], type));

    public bool IsTask(ITypeSymbol? type) => Is(type, Task) || Is(type, TaskOfT) || Is(type, _valueTask) || Is(type, _valueTaskOfT);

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
    public bool IsContext(ITypeSymbol? type) => Is(type, Context);

    /// <summary>The <c>T</c> of a <c>Context&lt;T&gt;</c>, else null.</summary>
    public ITypeSymbol? ContextEntityType(ITypeSymbol? type) => IsContext(type) && type is INamedTypeSymbol { TypeArguments.Length: 1 } named ? named.TypeArguments[0] : null;

    /// <summary>True for Task, Task&lt;T&gt;, ValueTask, ValueTask&lt;T&gt; and any other awaitable type an async method can return
    /// (a type with [AsyncMethodBuilder]). A type parameter is not task-like: its argument is chosen by the caller.</summary>
    public bool IsTaskLike(ITypeSymbol type)
    {
        if (type is not INamedTypeSymbol named) return false;
        if (IsTask(named)) return true;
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
