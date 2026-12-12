global using System.Collections.Immutable;
global using Microsoft.CodeAnalysis;
global using Microsoft.CodeAnalysis.Diagnostics;
global using Microsoft.CodeAnalysis.Operations;
using System.Runtime.CompilerServices;

namespace Gpx.Analyzers;

/// <summary>Share immutable symbol lookups across rules, never operation or diagnostic state. A weak key lets
/// the IDE drop old compilations. Only the winning Lazy performs lookups when rules start concurrently.</summary>
internal sealed class CompilationCache<T>(Func<Compilation, T?> create) where T : class
{
    readonly ConditionalWeakTable<Compilation, Lazy<T?>> _entries = new();
    readonly ConditionalWeakTable<Compilation, Lazy<T?>>.CreateValueCallback _factory = c => new(() => create(c));

    public T? Get(Compilation compilation) => _entries.GetValue(compilation, _factory).Value;
}

internal static class Analysis
{
    public static void OnCompilation<T>(this AnalysisContext context, Func<Compilation, T?> symbols,
        Action<CompilationStartAnalysisContext, T> register) where T : class
    {
        context.RegisterCompilationStartAction(start =>
        {
            if (symbols(start.Compilation) is { } resolved) register(start, resolved);
        });
    }

    public static void OnOperation<T>(this AnalysisContext context, Func<Compilation, T?> symbols,
        Action<OperationAnalysisContext, T> analyze, params OperationKind[] kinds) where T : class =>
        context.OnCompilation(symbols, (start, resolved) =>
            start.RegisterOperationAction(operation => analyze(operation, resolved), kinds));
}
