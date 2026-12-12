namespace Gpx.Analyzers;

/// <summary>GPX3002: a main-thread Gpx member that the control-flow graph reaches after <c>await ... ConfigureAwait(false)</c> in the
/// same async method, lambda or local function. Functions passed to an off-thread API are left to GPX3001. Each diagnostic carries the
/// <c>ConfigureAwait</c> calls that reach it as additional locations, for the code fix; the property <c>Spawn</c> marks a Spawn body,
/// the only place where removing <c>ConfigureAwait(false)</c> is known to bring the continuation back to the main thread.</summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class ConfigureAwaitAnalyzer() : GpxAnalyzer([GpxRules.ConfigureAwaitFalse],
    OnOperation(ThreadSymbols.TryCreate, AnalyzeOperation, OperationKind.AnonymousFunction, OperationKind.LocalFunction, OperationKind.MethodBody))
{
    /// <summary>Diagnostic property set (to "true") when the function is a Spawn body.</summary>
    public const string SpawnProperty = "Spawn";

    static void AnalyzeOperation(OperationAnalysisContext operation, ThreadSymbols symbols)
    {
        switch (operation.Operation)
        {
            case IAnonymousFunctionOperation { Symbol.IsAsync: true } function:
                // Off-thread functions are GPX3001's; the timing table says which lambdas those are, and which are Spawn bodies.
                var timing = ExecutionContexts.OfFunction(function, CallbackTimingTable.Default).Timing;
                if (timing != CallbackTiming.OffThread) Analyze(operation, symbols, function, timing == CallbackTiming.SpawnBody);
                break;
            case ILocalFunctionOperation { Symbol.IsAsync: true } local:
                Analyze(operation, symbols, local, spawn: false);
                break;
            case IMethodBodyOperation body when operation.ContainingSymbol is IMethodSymbol { IsAsync: true }:
                Analyze(operation, symbols, body, spawn: false);
                break;
        }
    }

    static void Analyze(OperationAnalysisContext context, ThreadSymbols symbols, IOperation function, bool spawn)
    {
        // Each await of a ConfigureAwait(false) task, and each await foreach over a ConfigureAwait(false) async enumerable (its
        // body and what follows the loop run after the configured MoveNextAsync).
        var operations = Statements.Direct(function).ToList();
        var awaits = operations.OfType<IAwaitOperation>()
            .Select(a => (Await: (IOperation)a, Call: symbols.ConfigureAwaitFalse(a, operations)))
            .Concat(operations.OfType<IForEachLoopOperation>()
                .Select(l => (Await: l.Collection, Call: ThreadSymbols.ConfigureAwaitFalse(l))))
            .Where(a => a.Call is not null).ToList();
        if (awaits.Count == 0) return;
        if (UseAfter.Graph(context.GetControlFlowGraph(), function, context.CancellationToken) is not { } graph) return;
        var candidates = symbols.MainThreadUses(operations, null).ToList();
        if (candidates.Count == 0) return;
        var reachedBy = new Dictionary<IOperation, List<Location>>();
        foreach (var (await, call) in awaits)
        {
            var after = UseAfter.ReachedAfter(graph, [await]);
            foreach (var (candidate, _) in candidates)
                if (after.Contains(candidate))
                {
                    if (!reachedBy.TryGetValue(candidate, out var list)) reachedBy[candidate] = list = [];
                    list.Add(call!.Syntax.GetLocation());
                }
        }
        // Removing ConfigureAwait(false) from `ConfiguredTaskAwaitable t = x.ConfigureAwait(false);` would not compile: fix `var` only.
        spawn &= awaits.All(a => a.Call!.Syntax.Parent is not Microsoft.CodeAnalysis.CSharp.Syntax.EqualsValueClauseSyntax
            { Parent.Parent: Microsoft.CodeAnalysis.CSharp.Syntax.VariableDeclarationSyntax { Type.IsVar: false } });
        var properties = spawn ? ImmutableDictionary<string, string?>.Empty.Add(SpawnProperty, "true") : ImmutableDictionary<string, string?>.Empty;
        foreach (var (candidate, member) in candidates)
            if (reachedBy.TryGetValue(candidate, out var calls))
                context.ReportDiagnostic(Diagnostic.Create(GpxRules.ConfigureAwaitFalse, OffThreadAnalyzer.Location(candidate), calls, properties,
                    member.ToDisplayString(ThreadSymbols.MemberFormat)));
    }
}
