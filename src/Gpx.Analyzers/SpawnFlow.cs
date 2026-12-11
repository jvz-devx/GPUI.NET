using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.FlowAnalysis;
using Microsoft.CodeAnalysis.Operations;

namespace Gpx.Analyzers;

/// <summary>What GPX4002 and GPX4003 need about one Spawn body: its operations and what runs after an await, from the shared
/// helpers (the callback-timing table says what a Spawn body is; <see cref="UseAfter.ReachedAfter"/> what runs after its awaits).</summary>
internal sealed class SpawnFlow
{
    public IAnonymousFunctionOperation Body { get; }
    /// <summary>The direct operations of the body (nested lambdas excluded).</summary>
    public List<IOperation> Operations { get; }
    /// <summary>The direct operations plus those of nested lambdas that run on the main thread after the Spawn body made them (see
    /// <see cref="NestedLambdas"/>): the operations the rules check.</summary>
    public List<IOperation> Uses { get; }
    readonly UseAfter.Reach _afterAwait;
    readonly IParameterSymbol? _scopedWeak;
    readonly GpxSymbols _gpx;
    readonly ControlFlowGraph _graph;
    readonly List<IAwaitOperation> _awaits;
    readonly Dictionary<IOperation, IAnonymousFunctionOperation> _nestedIn = new();
    readonly Dictionary<IOperation, List<IOperation>> _calledFrom = new();
    readonly Dictionary<ILocalSymbol, UseAfter.Reach> _localReach = new(SymbolEqualityComparer.Default);

    SpawnFlow(IAnonymousFunctionOperation body, List<IOperation> operations, ControlFlowGraph graph, List<IAwaitOperation> awaits,
        IParameterSymbol? scopedWeak, GpxSymbols gpx)
    {
        Body = body;
        Operations = operations;
        _graph = graph;
        _awaits = awaits;
        _afterAwait = UseAfter.ReachedAfter(graph, awaits);
        _scopedWeak = scopedWeak;
        _gpx = gpx;
        Uses = new List<IOperation>(operations);
        foreach (var lambda in NestedLambdas(operations))
            foreach (var nested in Inside(lambda))
            {
                _nestedIn[nested] = lambda;
                Uses.Add(nested);
            }
        // A local function of the body runs where it is called (or turned into a delegate): its operations take the places of those
        // call sites, so one called after an await runs after it.
        var placedSoFar = new List<IOperation>(Uses);
        foreach (var local in operations.SelectMany(o => o.ChildOperations).OfType<ILocalFunctionOperation>())
        {
            if (local.Body is null) continue;
            var sites = placedSoFar.Where(o => o is IInvocationOperation call && SymbolEqualityComparer.Default.Equals(call.TargetMethod.OriginalDefinition, local.Symbol) ||
                o is IMethodReferenceOperation reference && SymbolEqualityComparer.Default.Equals(reference.Method.OriginalDefinition, local.Symbol)).ToList();
            if (sites.Count == 0) continue;
            var direct = ThreadSymbols.Direct(local.Body).ToList();
            foreach (var inner in direct.Concat(NestedLambdas(direct).SelectMany(Inside)))
            {
                _calledFrom[inner] = sites;
                Uses.Add(inner);
            }
        }
    }

    /// <summary>The lambdas the body creates directly that are not off-thread work (GPX3001's) or Spawn bodies (analyzed on their own).
    /// Whatever they do runs when they are invoked, which is never before they are created: inline (List.ForEach, Update), later on
    /// the main thread (listeners, Defer) or not at all. A lambda created after an await therefore runs after it.</summary>
    static IEnumerable<IAnonymousFunctionOperation> NestedLambdas(IEnumerable<IOperation> operations) =>
        operations.SelectMany(o => o.ChildOperations).OfType<IAnonymousFunctionOperation>().Where(Followed);

    static bool Followed(IAnonymousFunctionOperation lambda) =>
        ExecutionContexts.OfFunction(lambda, CallbackTimingTable.Default).Timing is not (CallbackTiming.OffThread or CallbackTiming.SpawnBody);

    /// <summary>The operations of <paramref name="lambda"/>, and of the followed lambdas inside it.</summary>
    static IEnumerable<IOperation> Inside(IAnonymousFunctionOperation lambda)
    {
        var direct = ThreadSymbols.Direct(lambda.Body).ToList();
        return direct.Concat(NestedLambdas(direct).SelectMany(Inside));
    }

    /// <summary>The flow of <paramref name="operation"/>'s lambda when the timing table says it is a Spawn body and it awaits, else null.</summary>
    public static SpawnFlow? Of(OperationAnalysisContext operation, ThreadSymbols symbols)
    {
        if (operation.Operation is not IAnonymousFunctionOperation body) return null;
        var context = ExecutionContexts.OfFunction(body, CallbackTimingTable.Default);
        if (context.Timing != CallbackTiming.SpawnBody || context.Method is null || symbols.Gpx.IsObsoleteError(context.Method)) return null;
        var operations = ThreadSymbols.Direct(body).ToList();
        var awaits = operations.OfType<IAwaitOperation>().ToList();
        if (awaits.Count == 0) return null;
        if (UseAfter.Graph(operation.GetControlFlowGraph(), body, operation.CancellationToken) is not { } graph) return null;
        bool entityScoped = symbols.IsContext(context.Method.ContainingType);
        return new SpawnFlow(body, operations, graph, awaits, entityScoped ? ScopedWeak(body, operations, symbols) : null, symbols.Gpx);
    }

    /// <summary>The weak-handle parameter of a <c>Context&lt;T&gt;.Spawn</c> body, when the body never reassigns it and no await or await foreach
    /// in it uses ConfigureAwait(false). Releasing the entity cancels the Spawn's scope in the same call, and a cancelled scope drops every
    /// continuation, so the body never resumes normally once that handle's entity is gone (pinned by the GPX4002/runtime tests). Only a
    /// catch or finally block, which runs as the cancelled await unwinds, still sees the released entity.</summary>
    static IParameterSymbol? ScopedWeak(IAnonymousFunctionOperation body, List<IOperation> operations, ThreadSymbols symbols)
    {
        if (body.Symbol.Parameters.Length != 2) return null;
        var weak = body.Symbol.Parameters[0];
        if (!symbols.IsWeakEntity(weak.Type)) return null;
        foreach (var operation in operations)
        {
            if (operation is IAwaitOperation await && symbols.ConfigureAwaitFalse(await) is not null) return null;
            if (operation is IForEachLoopOperation loop && ThreadSymbols.ConfigureAwaitFalse(loop) is not null) return null;
            if (operation is IParameterReferenceOperation reference && SymbolEqualityComparer.Default.Equals(reference.Parameter, weak) && IsWritten(reference))
                return null;
        }
        return weak;

        static bool IsWritten(IOperation reference) => reference.Parent switch
        {
            IAssignmentOperation assignment => assignment.Target == reference,
            IArgumentOperation { Parameter.RefKind: RefKind.Ref or RefKind.Out } => true,
            ITupleOperation => true,
            _ => false,
        };
    }

    /// <summary>True when <paramref name="instance"/> is the entity-scoped Spawn's own weak handle (see <see cref="ScopedWeak"/>) and
    /// <paramref name="use"/> is outside every catch and finally block of the body, so it only runs while that entity is alive.</summary>
    public bool ScopeKeepsAlive(IOperation instance, IOperation use)
    {
        if (instance is IConditionalAccessInstanceOperation)
            for (var parent = instance.Parent; parent is not null; parent = parent.Parent)
                if (parent is IConditionalAccessOperation access) { instance = access.Operation; break; }
        if (_scopedWeak is null || !SymbolEqualityComparer.Default.Equals(SymbolOf(instance), _scopedWeak)) return false;
        return OutsideHandlers(use);
    }

    /// <summary>True when <paramref name="entity"/> is the entity that owns this entity-scoped Spawn (the receiving
    /// <c>Context&lt;T&gt;</c>'s entity, by <see cref="Statements.IsSameEntity"/>) and <paramref name="use"/> is outside every catch
    /// and finally block. The same scope that keeps the Spawn's own weak handle alive (<see cref="ScopeKeepsAlive"/>) ends the body
    /// when that entity is released, so a captured strong handle to it cannot be used after release either.</summary>
    public bool OwnerKeepsAlive(IOperation entity, IOperation use) =>
        _scopedWeak is not null && Owner(Body) is { } owner && Statements.IsSameEntity(entity, owner, _gpx, CallbackTimingTable.Default) &&
        OutsideHandlers(use);

    /// <summary>The receiver of the Spawn call that <paramref name="body"/> is passed to, or null.</summary>
    static IOperation? Owner(IAnonymousFunctionOperation body)
    {
        IOperation? node = body.Parent;
        while (node is IDelegateCreationOperation or IConversionOperation) node = node.Parent;
        return node is IArgumentOperation { Parent: IInvocationOperation { Instance: { } receiver } } ? receiver : null;
    }

    bool OutsideHandlers(IOperation use)
    {
        for (var node = use.Syntax; node is not null && node != Body.Syntax; node = node.Parent)
            if (node is CatchClauseSyntax or FinallyClauseSyntax) return false;
        return true;
    }

    /// <summary>True when <paramref name="operation"/> can run after an await of the body resumed: directly, or inside a nested lambda
    /// created after one.</summary>
    public bool AfterAwait(IOperation operation) => Placed(operation).Any(_afterAwait.Contains);

    /// <summary>Where <paramref name="operation"/> sits in the body's own flow: itself, the nested lambda that holds it, or, inside a
    /// local function of the body, the places of its call sites.</summary>
    IEnumerable<IOperation> Placed(IOperation operation)
    {
        if (_calledFrom.TryGetValue(operation, out var sites)) return sites.SelectMany(Placed);
        return new[] { _nestedIn.TryGetValue(operation, out var lambda) ? lambda : operation };
    }

    /// <summary>For a local of the body declared from <c>weak.Upgrade()</c> (<c>var e = w.Upgrade();</c> or
    /// <c>w.Upgrade() is { } e</c>) and never assigned again, the weak handle it was upgraded from; else null.</summary>
    public IOperation? UpgradedFrom(ILocalSymbol local, ThreadSymbols symbols)
    {
        IOperation? source = null;
        foreach (var operation in Operations)
            switch (operation)
            {
                case IVariableDeclaratorOperation declarator when SymbolEqualityComparer.Default.Equals(declarator.Symbol, local):
                    source = declarator.Initializer?.Value ?? (declarator.Parent as IVariableDeclarationOperation)?.Initializer?.Value;
                    break;
                case IDeclarationPatternOperation { DeclaredSymbol: ILocalSymbol declared } pattern when SymbolEqualityComparer.Default.Equals(declared, local):
                    source = pattern.Parent is IRecursivePatternOperation { Parent: IIsPatternOperation outer } ? outer.Value
                        : pattern.Parent is IIsPatternOperation direct ? direct.Value : null;
                    break;
                case IRecursivePatternOperation { DeclaredSymbol: ILocalSymbol declared } recursive when SymbolEqualityComparer.Default.Equals(declared, local):
                    source = recursive.Parent is IIsPatternOperation isPattern ? isPattern.Value : null;
                    break;
                case IAssignmentOperation { Target: ILocalReferenceOperation target } when SymbolEqualityComparer.Default.Equals(target.Local, local):
                case IArgumentOperation { Parameter.RefKind: RefKind.Ref or RefKind.Out, Value: ILocalReferenceOperation passed } when SymbolEqualityComparer.Default.Equals(passed.Local, local):
                    return null;
            }
        return source is not null && ThreadSymbols.Unwrap(source) is IInvocationOperation { TargetMethod.Name: "Upgrade", Instance: { } weak } upgrade &&
            symbols.IsWeakEntity(upgrade.TargetMethod.ContainingType) ? weak : null;
    }

    /// <summary>True when the value <paramref name="local"/> holds at <paramref name="use"/> can have been read before an await: the
    /// use is reached from an await of the body with no write to the local in between.</summary>
    public bool HeldAcrossAwait(ILocalSymbol local, IOperation use)
    {
        if (!_localReach.TryGetValue(local, out var reach)) _localReach[local] = reach = UseAfter.ReachedAfter(_graph, _awaits, local);
        return Placed(use).Any(reach.Contains);
    }

    /// <summary>True when <paramref name="use"/> only runs once a check (<paramref name="check"/>: IsReleased, IsOpen, IsClosed, Upgrade)
    /// of <paramref name="symbol"/>, made after the last await before the use, has been evaluated: the use sits in a branch of an
    /// <c>if</c> or <c>?:</c> (or the right of <c>&amp;&amp;</c>/<c>||</c>) whose condition makes the check, or follows
    /// <c>if (check) return;</c> (or break, continue, throw) in an enclosing block. The polarity of the check is not verified. The
    /// check is on <paramref name="target"/> when it reads the same symbol, or when the shared same-entity helper proves it the same
    /// entity (an alias <c>var e = x;</c>, <c>cx.WeakEntity</c>).</summary>
    public bool Guarded(IOperation target, IOperation use, Func<IOperation, bool> check) =>
        GuardedAt(target, use, check) ||
        // In a local function, a check at every call site that runs after an await guards it as well.
        _calledFrom.TryGetValue(use, out var sites) && sites.Where(AfterAwait).All(site => Guarded(target, site, check));

    bool GuardedAt(IOperation target, IOperation use, Func<IOperation, bool> check)
    {
        var symbol = SymbolOf(target);
        int lastAwait = -1;
        foreach (var operation in Operations)
            if (operation is IAwaitOperation && operation.Syntax.Span.End <= use.Syntax.SpanStart) lastAwait = Math.Max(lastAwait, operation.Syntax.Span.End);
        bool Same(IOperation o) => ReceiverOperation(o) is { } receiver &&
            (symbol is not null && SymbolEqualityComparer.Default.Equals(SymbolOf(receiver), symbol) || Statements.IsSameEntity(receiver, target, _gpx, CallbackTimingTable.Default));
        bool Checks(IOperation condition) => condition.DescendantsAndSelf().Any(o =>
            check(o) && Same(o) && (lastAwait >= 0 ? o.Syntax.SpanStart >= lastAwait : AfterAwait(o)));
        for (var current = use; current.Parent is { } parent && current != Body; current = parent)
        {
            // Where a local function is declared says nothing about when it runs: checks around its call sites count instead.
            if (parent is ILocalFunctionOperation) break;
            switch (parent)
            {
                case IConditionalOperation conditional when current != conditional.Condition && Checks(conditional.Condition):
                case IBinaryOperation { OperatorKind: BinaryOperatorKind.ConditionalAnd or BinaryOperatorKind.ConditionalOr } binary
                    when current == binary.RightOperand && Checks(binary.LeftOperand):
                    return true;
                case IBlockOperation block:
                    foreach (var statement in block.Operations)
                    {
                        if (statement == current) break;
                        if (statement is IConditionalOperation { WhenTrue: { } exit } early && Exits(exit) && Checks(early.Condition)) return true;
                    }
                    break;
            }
        }
        return false;
    }

    static bool Exits(IOperation operation) => operation switch
    {
        IReturnOperation or IBranchOperation or IExpressionStatementOperation { Operation: IThrowOperation } or IThrowOperation => true,
        IBlockOperation { Operations: { Length: > 0 } statements } => Exits(statements[statements.Length - 1]),
        _ => false,
    };

    /// <summary>The value an invocation or member access is made on.</summary>
    static IOperation? ReceiverOperation(IOperation operation) => operation switch
    {
        IInvocationOperation invocation => invocation.Instance,
        IPropertyReferenceOperation property => property.Instance,
        _ => null,
    };

    /// <summary>The local, parameter, field or property <paramref name="operation"/> reads.</summary>
    public static ISymbol? SymbolOf(IOperation operation) => ThreadSymbols.Unwrap(operation) switch
    {
        ILocalReferenceOperation local => local.Local,
        IParameterReferenceOperation parameter => parameter.Parameter,
        IFieldReferenceOperation field => field.Field,
        IPropertyReferenceOperation property => property.Property,
        _ => null,
    };

    /// <summary>True when <paramref name="symbol"/> is a local or parameter declared outside the body, or a field or property: a value
    /// the body captured rather than received.</summary>
    public bool IsCaptured(ISymbol symbol) => symbol switch
    {
        ILocalSymbol local => !local.DeclaringSyntaxReferences.Any(r => Body.Syntax.Span.Contains(r.Span)),
        IParameterSymbol parameter => !SymbolEqualityComparer.Default.Equals(parameter.ContainingSymbol, Body.Symbol),
        IFieldSymbol or IPropertySymbol => true,
        _ => false,
    };

    /// <summary>True when <paramref name="instance"/> is written <c>x!</c> (the null-forgiving operator, which has no IOperation).</summary>
    public static bool IsNullForgiven(IOperation instance) =>
        instance.Syntax.Parent is PostfixUnaryExpressionSyntax postfix && postfix.IsKind(SyntaxKind.SuppressNullableWarningExpression);
}
