using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Operations;

namespace Gpx.Analyzers;

/// <summary>GPX7003: <c>Global&lt;G&gt;</c>, <c>TryGlobal&lt;G&gt;</c>, <c>GlobalOrDefault&lt;G&gt;</c> or <c>HasGlobal&lt;G&gt;</c> read
/// while a view type <c>T</c> renders (its Render body, or a callback that runs in its layout), when the compilation renders <c>T</c>
/// through <c>entity.ToAnyView().Cached(...)</c> and no member of <c>T</c> or its base types calls <c>ObserveGlobal&lt;G&gt;</c>. A
/// cached view renders again only when an entity it read notifies; global reads are not recorded, so the cached frame keeps the old
/// value.</summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class CachedViewGlobalAnalyzer : DiagnosticAnalyzer
{
    static readonly HashSet<string> s_reads = ["Global", "TryGlobal", "GlobalOrDefault", "HasGlobal"];

    /// <inheritdoc/>
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics { get; } = ImmutableArray.Create(GpxRules.CachedViewReadsUnobservedGlobal);

    /// <inheritdoc/>
    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterCompilationStartAction(start =>
        {
            if (GpxSymbols.TryCreate(start.Compilation) is not { Entity: { } entity } gpx) return;
            if (start.Compilation.GetTypeByMetadataName("Gpx.AnyView") is not { } anyView) return;
            var cached = new ConcurrentDictionary<ITypeSymbol, byte>(SymbolEqualityComparer.Default);
            var observed = new ConcurrentDictionary<(ITypeSymbol View, ITypeSymbol Global), byte>(Pairs.Instance);
            var reads = new ConcurrentBag<(INamedTypeSymbol View, ITypeSymbol Global, Location Location, string What)>();
            start.RegisterOperationAction(operation =>
            {
                var call = (IInvocationOperation)operation.Operation;
                var method = call.TargetMethod;
                if (method.Name == "Cached" && SymbolEqualityComparer.Default.Equals(method.ContainingType, anyView))
                {
                    if (Unwrap(call.Instance) is IInvocationOperation { TargetMethod: { Name: "ToAnyView", ContainingType: { } owner } } &&
                        GpxSymbols.Is(owner, entity) && owner.TypeArguments.Length == 1 && owner.TypeArguments[0] is INamedTypeSymbol view)
                        cached.TryAdd(view.OriginalDefinition, 0);
                    return;
                }
                if (!method.IsGenericMethod || method.TypeArguments.Length != 1 || !gpx.IsApp(method.ContainingType)) return;
                var global = method.TypeArguments[0];
                if (global is ITypeParameterSymbol) return;
                if (method.Name == "ObserveGlobal")
                {
                    if (operation.ContainingSymbol.ContainingType is { } type) observed.TryAdd((type.OriginalDefinition, global), 0);
                    // An observer in another type counts for every view its callback reaches through an Entity<V>, WeakEntity<V> or
                    // Context<V> (`cx.ObserveGlobal<G>(app => sidebar.Update(app, (s, c) => c.Notify()))`).
                    foreach (var argument in call.Arguments)
                        foreach (var inner in argument.Value.DescendantsAndSelf())
                            if (inner.Type is INamedTypeSymbol { TypeArguments.Length: 1 } handle && handle.TypeArguments[0] is INamedTypeSymbol view &&
                                (GpxSymbols.Is(handle, entity) || GpxSymbols.Is(handle, gpx.WeakEntity) || gpx.IsContext(handle)))
                                observed.TryAdd((view.OriginalDefinition, global), 0);
                    return;
                }
                if (!s_reads.Contains(method.Name)) return;
                if (operation.ContainingSymbol is not IMethodSymbol { ContainingType: { } viewType } body ||
                    CallbackTimingTable.Default.ForBody(body) != CallbackTiming.FrameLayout) return;
                // The view's layout work: its Render body, an inline callback there, or an element builder it passes (list rows,
                // ContainerQuery). Listeners, Spawn bodies and Canvas callbacks are not.
                if (ExecutionContexts.Effective(call, CallbackTimingTable.Default).Timing is not (CallbackTiming.FrameLayout or
                    CallbackTiming.FrameLayoutOrPrepaint)) return;
                reads.Add((viewType, global, CallName.Location(call), $"{method.Name}<{global.Name}>()"));
            }, OperationKind.Invocation);
            start.RegisterCompilationEndAction(end =>
            {
                foreach (var (view, global, location, what) in reads)
                {
                    if (!cached.ContainsKey(view.OriginalDefinition)) continue;
                    bool watched = false;
                    for (INamedTypeSymbol? type = view; type is not null && !watched; type = type.BaseType)
                        watched = observed.ContainsKey((type.OriginalDefinition, global));
                    if (!watched)
                        end.ReportDiagnostic(Diagnostic.Create(GpxRules.CachedViewReadsUnobservedGlobal, location, what, view.Name, global.ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat)));
                }
            });
        });
    }

    static IOperation? Unwrap(IOperation? operation)
    {
        while (operation is IConversionOperation or IParenthesizedOperation)
            operation = operation is IConversionOperation conversion ? conversion.Operand : ((IParenthesizedOperation)operation).Operand;
        return operation;
    }

    sealed class Pairs : IEqualityComparer<(ITypeSymbol View, ITypeSymbol Global)>
    {
        public static readonly Pairs Instance = new();
        public bool Equals((ITypeSymbol View, ITypeSymbol Global) x, (ITypeSymbol View, ITypeSymbol Global) y) =>
            SymbolEqualityComparer.Default.Equals(x.View, y.View) && SymbolEqualityComparer.Default.Equals(x.Global, y.Global);
        public int GetHashCode((ITypeSymbol View, ITypeSymbol Global) pair) =>
            SymbolEqualityComparer.Default.GetHashCode(pair.View) * 31 + SymbolEqualityComparer.Default.GetHashCode(pair.Global);
    }
}
