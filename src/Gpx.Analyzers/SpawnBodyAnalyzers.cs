using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Operations;

namespace Gpx.Analyzers;

/// <summary>GPX4001: a Spawn body that reaches entity state around the lease instead of through its WeakEntity:
/// <list type="bullet">
/// <item>a captured <c>Context&lt;T&gt;</c> parameter of an enclosing method or callback, or a captured <c>Context&lt;T&gt;</c>
/// local declared outside the body (<c>var c = cx;</c>);</item>
/// <item>a write (assignment, compound assignment, ++/--, deconstruction, <c>ref</c>/<c>out</c> argument) through the captured state parameter of an enclosing leased callback (one
/// that receives both a <c>T</c> and a <c>Context&lt;T&gt;</c>, such as <c>Update</c>, <c>Listener</c> or an observer);</item>
/// <item>a write to a field or property of <c>this</c> when <c>this</c> is the entity: the Spawn is started from a
/// <c>Context&lt;ThisType&gt;</c>, or the type implements <c>IRender&lt;ThisType&gt;</c>.</item>
/// </list>
/// Only the direct statements of the body; nested lambdas (<c>weak.TryUpdate(app, (self, c) =&gt; ...)</c>) are leased again.</summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class CapturedLeaseAnalyzer : DiagnosticAnalyzer
{
    /// <inheritdoc/>
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics { get; } = ImmutableArray.Create(GpxRules.CapturedLease);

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
                var spawn = (IInvocationOperation)operation.Operation;
                if (symbols.SpawnBody(spawn) is not { } body) return;
                // The entity type when `this` is the entity: Spawn started from a Context<ThisType>, or ThisType renders itself.
                var self = operation.ContainingSymbol.ContainingType;
                bool thisIsEntity = self is not null && (spawn.Instance?.Type is INamedTypeSymbol { TypeArguments.Length: 1 } receiver &&
                    symbols.IsContext(receiver) && SymbolEqualityComparer.Default.Equals(receiver.TypeArguments[0], self) || symbols.RendersItself(self));
                foreach (var candidate in ThreadSymbols.Direct(body))
                {
                    if (candidate is IParameterReferenceOperation { Parameter: { } context } reference && symbols.IsContext(context.Type) &&
                        !SymbolEqualityComparer.Default.Equals(context.ContainingSymbol, body.Symbol))
                        Report(operation, reference, $"the context '{context.Name}'");
                    else if (candidate is ILocalReferenceOperation { Local: { } local } captured && symbols.IsContext(local.Type) && !Declares(body, local))
                        Report(operation, captured, $"the context '{local.Name}'");
                    else
                        foreach (var target in WriteTargets(candidate))
                        {
                            if (Root(target) is not { } root) continue;
                            if (root is IParameterReferenceOperation { Parameter: { } state } && IsLeasedState(state, symbols) &&
                                !SymbolEqualityComparer.Default.Equals(state.ContainingSymbol, body.Symbol))
                                Report(operation, target, $"the state '{state.Name}'");
                            else if (root is IInstanceReferenceOperation { ReferenceKind: InstanceReferenceKind.ContainingTypeInstance } && thisIsEntity)
                                Report(operation, target, "the entity's own state (this)");
                        }
                }
            }, OperationKind.Invocation);
        });
    }

    static void Report(OperationAnalysisContext context, IOperation at, string what) =>
        context.ReportDiagnostic(Diagnostic.Create(GpxRules.CapturedLease, at.Syntax.GetLocation(), what));

    /// <summary>The members written by an assignment, compound assignment, increment, deconstruction (<c>(A, B) = ...</c>) or a
    /// <c>ref</c> or <c>out</c> argument (<c>Interlocked.Increment(ref A)</c>).</summary>
    static IEnumerable<IOperation> WriteTargets(IOperation operation)
    {
        var written = operation switch
        {
            IAssignmentOperation assignment => assignment.Target,
            IIncrementOrDecrementOperation increment => increment.Target,
            IArgumentOperation { Parameter.RefKind: RefKind.Ref or RefKind.Out } argument => argument.Value,
            _ => null,
        };
        var pending = new Stack<IOperation>();
        if (written is not null) pending.Push(written);
        while (pending.Count > 0)
        {
            var target = pending.Pop();
            if (target is IMemberReferenceOperation) yield return target;
            else if (target is ITupleOperation tuple)
                foreach (var element in tuple.Elements) pending.Push(ThreadSymbols.Unwrap(element));
        }
    }

    static bool Declares(IAnonymousFunctionOperation body, ILocalSymbol local) =>
        local.DeclaringSyntaxReferences.Any(r => r.SyntaxTree == body.Syntax.SyntaxTree && body.Syntax.Span.Contains(r.Span));

    /// <summary>The start of a member chain: <c>state</c> in <c>state.A.B</c>, <c>this</c> (explicit or implicit) in <c>Count</c>.</summary>
    static IOperation? Root(IOperation operation)
    {
        while (operation is IMemberReferenceOperation { Instance: { } instance }) operation = ThreadSymbols.Unwrap(instance);
        return operation is IMemberReferenceOperation ? null : operation;
    }

    /// <summary>True for a parameter of type T of a lambda or method that also takes a <c>Context&lt;T&gt;</c>: the state an update,
    /// listener or observer callback is lent.</summary>
    static bool IsLeasedState(IParameterSymbol state, ThreadSymbols symbols) =>
        state.ContainingSymbol is IMethodSymbol method && method.Parameters.Any(p =>
            p.Type is INamedTypeSymbol { TypeArguments.Length: 1 } context && symbols.IsContext(context) &&
            SymbolEqualityComparer.Default.Equals(context.TypeArguments[0], state.Type));
}

/// <summary>GPX4004: <c>Task.Delay</c> or <c>Task.Run</c> awaited directly in a Spawn body. Left alone when the wait paces a repeating
/// tick, where real time is the point (caret blink, frame pacing) and a virtual-clock timer would keep a headless run from going idle:
/// the await sits in a loop of the body, or the body calls the method that started the Spawn again.</summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class WallClockWaitAnalyzer : DiagnosticAnalyzer
{
    /// <summary>Diagnostic property: "Timer" or "Run", the BackgroundExecutor member the code fix calls; absent when there is no fix
    /// (an overload that takes a CancellationToken or scheduler options).</summary>
    public const string ReplacementProperty = "Replacement";

    /// <inheritdoc/>
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics { get; } = ImmutableArray.Create(GpxRules.WallClockWait);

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
                var spawn = (IInvocationOperation)operation.Operation;
                if (symbols.SpawnBody(spawn) is not { } body) return;
                bool reschedules = operation.ContainingSymbol is IMethodSymbol starter && body.Descendants().OfType<IInvocationOperation>()
                    .Any(i => SymbolEqualityComparer.Default.Equals(i.TargetMethod.OriginalDefinition, starter.OriginalDefinition));
                if (reschedules) return;
                foreach (var await in ThreadSymbols.Direct(body).OfType<IAwaitOperation>())
                {
                    var awaited = ThreadSymbols.Unwrap(await.Operation);
                    if (awaited is IInvocationOperation { TargetMethod.Name: "ConfigureAwait", Instance: { } configured }) awaited = ThreadSymbols.Unwrap(configured);
                    if (awaited is not IInvocationOperation { TargetMethod: { Name: "Delay" or "Run" } method } call ||
                        !SymbolEqualityComparer.Default.Equals(method.ContainingType, symbols.Task) || InLoop(await, body))
                        continue;
                    string replacement = method.Name == "Delay" ? "Timer" : "Run";
                    var properties = method.Parameters.Length == 1
                        ? ImmutableDictionary<string, string?>.Empty.Add(ReplacementProperty, replacement) : ImmutableDictionary<string, string?>.Empty;
                    operation.ReportDiagnostic(Diagnostic.Create(GpxRules.WallClockWait, OffThreadAnalyzer.Location(call), properties, "Task." + method.Name, replacement));
                }
            }, OperationKind.Invocation);
        });
    }

    static bool InLoop(IOperation operation, IOperation body)
    {
        for (var current = operation.Parent; current is not null && current != body; current = current.Parent)
            if (current is ILoopOperation) return true;
        return false;
    }
}
