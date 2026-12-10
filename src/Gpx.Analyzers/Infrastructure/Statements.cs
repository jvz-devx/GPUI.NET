using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Operations;

namespace Gpx.Analyzers;

/// <summary>The unconditional-statement and same-entity helpers (RULE-CATALOG ground rule 5 and "same-entity helper").</summary>
internal static class Statements
{
    /// <summary>True when <paramref name="operation"/> runs every time its function body runs (catalog ground rule 5): it is not nested
    /// in an <c>if</c> or <c>?:</c> branch, a <c>switch</c> section or arm, the right side of <c>&amp;&amp;</c>, <c>||</c>, <c>??</c> or
    /// <c>??=</c>, the part after <c>?.</c>, a <c>catch</c>, a loop, a lambda or a local function. Conditions themselves (an <c>if</c>
    /// condition, the left side of <c>&amp;&amp;</c>) are unconditional. The function body is the innermost one (method, lambda or local
    /// function); a statement after an early <c>return</c> is still called unconditional.</summary>
    public static bool IsUnconditional(IOperation operation)
    {
        for (IOperation? child = operation, parent = operation.Parent; parent is not null; child = parent, parent = parent.Parent)
        {
            switch (parent)
            {
                case IAnonymousFunctionOperation or ILocalFunctionOperation or IMethodBodyOperation or IConstructorBodyOperation:
                    return true;
                case IConditionalOperation conditional when !ReferenceEquals(conditional.Condition, child):
                case ISwitchCaseOperation or ISwitchExpressionArmOperation:
                case ILoopOperation:
                case ICatchClauseOperation:
                case ICoalesceOperation coalesce when !ReferenceEquals(coalesce.Value, child):
                case ICoalesceAssignmentOperation coalesceAssignment when ReferenceEquals(coalesceAssignment.Value, child):
                case IConditionalAccessOperation access when !ReferenceEquals(access.Operation, child):
                case IBinaryOperation { OperatorKind: BinaryOperatorKind.ConditionalAnd or BinaryOperatorKind.ConditionalOr } binary
                    when ReferenceEquals(binary.RightOperand, child):
                    return false;
            }
        }
        return true;
    }

    /// <summary>True when <paramref name="a"/> and <paramref name="b"/> denote the same entity: the same local, parameter, or field
    /// (on <c>this</c>, or static), looking through one <c>var e = x;</c> local that is never reassigned, and through
    /// <c>c.Entity</c> / <c>c.WeakEntity</c> of the same <c>Context&lt;T&gt;</c>. A Context parameter of a lambda passed to
    /// <c>x.Update</c> (an <see cref="CallbackTiming.InlineLeased"/> callback on an entity receiver) denotes <c>x</c>. Anything else
    /// is not proven the same.</summary>
    public static bool IsSameEntity(IOperation a, IOperation b, GpxSymbols gpx, CallbackTimingTable table)
    {
        var left = Resolve(a, gpx, table, 0);
        var right = Resolve(b, gpx, table, 0);
        return left is not null && SymbolEqualityComparer.Default.Equals(left, right);
    }

    /// <summary>The symbol an entity expression stands for, or null.</summary>
    static ISymbol? Resolve(IOperation operation, GpxSymbols gpx, CallbackTimingTable table, int depth)
    {
        if (depth > 4) return null;
        while (operation is IConversionOperation or IParenthesizedOperation) operation = operation is IConversionOperation c ? c.Operand : ((IParenthesizedOperation)operation).Operand;
        switch (operation)
        {
            case ILocalReferenceOperation local:
                return AliasOf(local.Local, operation, gpx, table, depth) ?? local.Local;
            case IParameterReferenceOperation parameter:
                return LeasedEntityOf(parameter.Parameter, operation, gpx, table, depth) ?? parameter.Parameter;
            case IFieldReferenceOperation field when field.Instance is null or IInstanceReferenceOperation:
                return field.Field;
            case IPropertyReferenceOperation { Property.Name: "Entity" or "WeakEntity", Instance: { } instance } when gpx.IsContext(instance.Type):
                return Resolve(instance, gpx, table, depth + 1);
            default:
                return null;
        }
    }

    /// <summary>For <c>var e = x;</c> with no other write to <c>e</c> in the body, what <c>x</c> resolves to.</summary>
    static ISymbol? AliasOf(ILocalSymbol local, IOperation reference, GpxSymbols gpx, CallbackTimingTable table, int depth)
    {
        var root = reference;
        while (root.Parent is not null) root = root.Parent;
        IOperation? initializer = null;
        foreach (var operation in root.Descendants())
        {
            if (operation is IVariableDeclaratorOperation declarator && SymbolEqualityComparer.Default.Equals(declarator.Symbol, local))
                initializer = declarator.Initializer?.Value;
            else if (operation is IAssignmentOperation { Target: ILocalReferenceOperation target } && SymbolEqualityComparer.Default.Equals(target.Local, local))
                return null;
        }
        return initializer is null ? null : Resolve(initializer, gpx, table, depth + 1);
    }

    /// <summary>For a Context parameter of a lambda passed as an InlineLeased callback of a call on an entity, that entity.</summary>
    static ISymbol? LeasedEntityOf(IParameterSymbol parameter, IOperation reference, GpxSymbols gpx, CallbackTimingTable table, int depth)
    {
        if (!gpx.IsContext(parameter.Type) || parameter.ContainingSymbol is not IMethodSymbol { MethodKind: MethodKind.AnonymousFunction } lambda) return null;
        for (var current = reference.Parent; current is not null; current = current.Parent)
        {
            if (current is not IAnonymousFunctionOperation function || !SymbolEqualityComparer.Default.Equals(function.Symbol, lambda)) continue;
            var context = ExecutionContexts.OfFunction(function, table);
            if (context.Timing != CallbackTiming.InlineLeased) return null;
            var argument = function.Parent;
            while (argument is not null and not IArgumentOperation) argument = argument.Parent;
            return argument?.Parent is IInvocationOperation { Instance: { } receiver } ? Resolve(receiver, gpx, table, depth + 1) : null;
        }
        return null;
    }
}
