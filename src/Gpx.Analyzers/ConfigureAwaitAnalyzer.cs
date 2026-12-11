using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Operations;

namespace Gpx.Analyzers;

/// <summary>GPX3002: a main-thread Gpx member that the control-flow graph reaches after <c>await ... ConfigureAwait(false)</c> in the
/// same async method, lambda or local function. Functions passed to an off-thread API are left to GPX3001. Each diagnostic carries the
/// <c>ConfigureAwait</c> calls that reach it as additional locations, for the code fix; the property <c>Spawn</c> marks a Spawn body,
/// the only place where removing <c>ConfigureAwait(false)</c> is known to bring the continuation back to the main thread.</summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class ConfigureAwaitAnalyzer : DiagnosticAnalyzer
{
    /// <summary>Diagnostic property set (to "true") when the function is a Spawn body.</summary>
    public const string SpawnProperty = "Spawn";

    /// <inheritdoc/>
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics { get; } = ImmutableArray.Create(GpxRules.ConfigureAwaitFalse);

    /// <inheritdoc/>
    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterCompilationStartAction(start =>
        {
            if (ThreadSymbols.TryCreate(start.Compilation) is not { } symbols) return;
            start.RegisterOperationAction(operation =>
            {
                switch (operation.Operation)
                {
                    case IAnonymousFunctionOperation { Symbol.IsAsync: true } function when !symbols.IsOffThreadFunction(function):
                        Analyze(operation, symbols, function, function.Syntax, symbols.SpawnOf(function) is not null);
                        break;
                    case ILocalFunctionOperation { Symbol.IsAsync: true } local:
                        Analyze(operation, symbols, local, local.Syntax, spawn: false);
                        break;
                    case IMethodBodyOperation body when operation.ContainingSymbol is IMethodSymbol { IsAsync: true }:
                        Analyze(operation, symbols, body, null, spawn: false);
                        break;
                }
            }, OperationKind.AnonymousFunction, OperationKind.LocalFunction, OperationKind.MethodBody);
        });
    }

    static void Analyze(OperationAnalysisContext context, ThreadSymbols symbols, IOperation function, SyntaxNode? syntax, bool spawn)
    {
        var awaits = AwaitFlow.Direct(function).OfType<IAwaitOperation>()
            .Select(a => (Await: a, Call: symbols.ConfigureAwaitFalse(a))).Where(a => a.Call is not null).ToList();
        if (awaits.Count == 0) return;
        if (AwaitFlow.GraphOf(context.GetControlFlowGraph(), syntax, context.CancellationToken) is not { } graph) return;
        var candidates = AwaitFlow.Direct(function)
            .Where(c => symbols.MainThreadMember(c, null) is not null && !symbols.ReceiverReported(c, null)).ToList();
        if (candidates.Count == 0) return;
        var reachedBy = new Dictionary<IOperation, List<Location>>();
        foreach (var (await, call) in awaits)
        {
            var after = AwaitFlow.After(graph, a => a.Syntax == await.Syntax);
            foreach (var candidate in candidates)
                if (after.Contains(candidate.Syntax))
                {
                    if (!reachedBy.TryGetValue(candidate, out var list)) reachedBy[candidate] = list = [];
                    list.Add(call!.Syntax.GetLocation());
                }
        }
        var properties = spawn ? ImmutableDictionary<string, string?>.Empty.Add(SpawnProperty, "true") : ImmutableDictionary<string, string?>.Empty;
        foreach (var candidate in candidates)
            if (reachedBy.TryGetValue(candidate, out var calls))
                context.ReportDiagnostic(Diagnostic.Create(GpxRules.ConfigureAwaitFalse, OffThreadAnalyzer.Location(candidate), calls, properties,
                    symbols.MainThreadMember(candidate, null)!.ToDisplayString(ThreadSymbols.MemberFormat)));
    }
}
