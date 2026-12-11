using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Operations;

namespace Gpx.Analyzers;

/// <summary>What GPX4002 and GPX4003 need about one Spawn body: its direct operations and the syntax that runs after an await.</summary>
internal sealed class SpawnFlow
{
    public IAnonymousFunctionOperation Body { get; }
    public List<IOperation> Operations { get; }
    readonly HashSet<SyntaxNode> _afterAwait;
    readonly IParameterSymbol? _scopedWeak;

    SpawnFlow(IAnonymousFunctionOperation body, List<IOperation> operations, HashSet<SyntaxNode> afterAwait, IParameterSymbol? scopedWeak)
    {
        Body = body;
        Operations = operations;
        _afterAwait = afterAwait;
        _scopedWeak = scopedWeak;
    }

    /// <summary>The flow of the Spawn body passed to <paramref name="operation"/>'s invocation, or null when it is not a Spawn call with
    /// a lambda, or the lambda has no await.</summary>
    public static SpawnFlow? Of(OperationAnalysisContext operation, ThreadSymbols symbols)
    {
        var spawn = (IInvocationOperation)operation.Operation;
        if (symbols.SpawnBody(spawn) is not { } body) return null;
        var operations = AwaitFlow.Direct(body).ToList();
        if (!operations.OfType<IAwaitOperation>().Any()) return null;
        if (AwaitFlow.GraphOf(operation.GetControlFlowGraph(), body.Syntax, operation.CancellationToken) is not { } graph) return null;
        return new SpawnFlow(body, operations, AwaitFlow.After(graph, _ => true), ScopedWeak(spawn, body, operations, symbols));
    }

    /// <summary>The weak-handle parameter of a <c>Context&lt;T&gt;.Spawn</c> body, when the body never reassigns it and no await in it
    /// uses ConfigureAwait(false). Releasing the entity cancels the Spawn's scope in the same call, and a cancelled scope drops every
    /// continuation, so the body never resumes normally once that handle's entity is gone (pinned by the GPX4002/runtime tests). Only a
    /// catch or finally block, which runs as the cancelled await unwinds, still sees the released entity.</summary>
    static IParameterSymbol? ScopedWeak(IInvocationOperation spawn, IAnonymousFunctionOperation body, List<IOperation> operations, ThreadSymbols symbols)
    {
        if (!symbols.IsContext(spawn.TargetMethod.ContainingType) || body.Symbol.Parameters.Length != 2) return null;
        var weak = body.Symbol.Parameters[0];
        if (!symbols.IsWeakEntity(weak.Type)) return null;
        foreach (var operation in operations)
        {
            if (operation is IAwaitOperation await && symbols.ConfigureAwaitFalse(await) is not null) return null;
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
        for (var node = use.Syntax; node is not null && node != Body.Syntax; node = node.Parent)
            if (node is CatchClauseSyntax or FinallyClauseSyntax) return false;
        return true;
    }

    /// <summary>True when <paramref name="operation"/> can run after an await of the body resumed.</summary>
    public bool AfterAwait(IOperation operation) => _afterAwait.Contains(operation.Syntax);

    /// <summary>True when <paramref name="use"/> only runs once a check (<paramref name="check"/>: IsReleased, IsOpen, IsClosed, Upgrade)
    /// of <paramref name="symbol"/>, made after the last await before the use, has been evaluated: the use sits in a branch of an
    /// <c>if</c> or <c>?:</c> (or the right of <c>&amp;&amp;</c>/<c>||</c>) whose condition makes the check, or follows
    /// <c>if (check) return;</c> (or break, continue, throw) in an enclosing block. The polarity of the check is not verified.</summary>
    public bool Guarded(ISymbol symbol, IOperation use, Func<IOperation, bool> check)
    {
        int lastAwait = -1;
        foreach (var operation in Operations)
            if (operation is IAwaitOperation && operation.Syntax.Span.End <= use.Syntax.SpanStart) lastAwait = Math.Max(lastAwait, operation.Syntax.Span.End);
        bool Checks(IOperation condition) => condition.DescendantsAndSelf().Any(o =>
            check(o) && SymbolEqualityComparer.Default.Equals(Receiver(o), symbol) && (lastAwait >= 0 ? o.Syntax.SpanStart >= lastAwait : AfterAwait(o)));
        for (var current = use; current.Parent is { } parent && current != Body; current = parent)
        {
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

    /// <summary>The local, parameter, field or property an invocation or member access is made on.</summary>
    public static ISymbol? Receiver(IOperation operation) => operation switch
    {
        IInvocationOperation invocation => invocation.Instance is { } i ? SymbolOf(i) : null,
        IPropertyReferenceOperation property => property.Instance is { } i ? SymbolOf(i) : null,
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
