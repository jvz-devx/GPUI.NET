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

/// <summary>Each export supplies its descriptors and registration. Only immutable symbols are shared;
/// registration runs separately for each analyzer and compilation.</summary>
public abstract class GpxAnalyzer : DiagnosticAnalyzer
{
    readonly Action<CompilationStartAnalysisContext> _register;

    private protected GpxAnalyzer(ImmutableArray<DiagnosticDescriptor> rules, Action<CompilationStartAnalysisContext> register)
    {
        SupportedDiagnostics = rules;
        _register = register;
    }

    public sealed override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics { get; }

    public sealed override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterCompilationStartAction(_register);
    }

    internal static Action<CompilationStartAnalysisContext> OnCompilation<T>(Func<Compilation, T?> symbols,
        Action<CompilationStartAnalysisContext, T> register) where T : class => start =>
    {
        if (symbols(start.Compilation) is { } resolved) register(start, resolved);
    };

    private protected static Action<CompilationStartAnalysisContext> OnOperation<T>(Func<Compilation, T?> symbols,
        Action<OperationAnalysisContext, T> analyze, params OperationKind[] kinds) where T : class =>
        OnCompilation(symbols, (start, resolved) =>
            start.RegisterOperationAction(operation => analyze(operation, resolved), kinds));
}
