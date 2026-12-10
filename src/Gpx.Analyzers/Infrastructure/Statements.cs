using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Operations;

namespace Gpx.Analyzers;

/// <summary>The unconditional-statement and same-entity helpers (RULE-CATALOG ground rule 5 and "same-entity helper"). The entity
/// resolver (<see cref="EntitySymbol"/>) is shared with the 1xxx borrow rules, which key their leases on it.</summary>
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

    /// <summary>True when <paramref name="a"/> and <paramref name="b"/> denote the same entity (<see cref="EntitySymbol"/>). A Context
    /// parameter of a lambda passed to <c>x.Update</c> (an <see cref="CallbackTiming.InlineLeased"/> callback on an entity receiver)
    /// denotes <c>x</c>. Anything else is not proven the same.</summary>
    public static bool IsSameEntity(IOperation a, IOperation b, GpxSymbols gpx, CallbackTimingTable table)
    {
        var left = Resolve(a, gpx, table, 0);
        var right = Resolve(b, gpx, table, 0);
        return left is not null && SymbolEqualityComparer.Default.Equals(left, right);
    }

    static ISymbol? Resolve(IOperation operation, GpxSymbols gpx, CallbackTimingTable table, int depth)
    {
        if (depth > 4) return null;
        var symbol = EntitySymbol(operation, gpx);
        return symbol is IParameterSymbol parameter ? LeasedEntityOf(parameter, operation, gpx, table, depth) ?? parameter : symbol;
    }

    /// <summary>The symbol that stands for the entity <paramref name="operation"/> evaluates to, or null:
    /// <list type="bullet">
    /// <item>a parameter, a local, or a field or property of <c>this</c> (or static);</item>
    /// <item>for a local declared with an initializer and never written again (no assignment, ref/out, increment), what the
    /// initializer stands for;</item>
    /// <item>for <c>c.Entity</c>, <c>c.WeakEntity</c>, <c>e.Downgrade()</c>, <c>w.Upgrade()</c> and <c>h.RootView</c>, what
    /// <c>c</c>, <c>e</c>, <c>w</c> or the window handle <c>h</c> stands for (a Context stands for its own entity);</item>
    /// <item>through conversions, parentheses, <c>!</c> and the receiver of <c>?.</c>.</item>
    /// </list>
    /// Calls, collection elements and members of other objects give null.</summary>
    public static ISymbol? EntitySymbol(IOperation? operation, GpxSymbols gpx) => EntitySymbol(operation, gpx, 0);

    static ISymbol? EntitySymbol(IOperation? operation, GpxSymbols gpx, int depth)
    {
        while (operation is IConversionOperation or IParenthesizedOperation)
            operation = operation is IConversionOperation conversion ? conversion.Operand : ((IParenthesizedOperation)operation).Operand;
        switch (operation)
        {
            case IPropertyReferenceOperation { Property.Name: "Entity" or "WeakEntity", Instance: { } instance } when gpx.IsContext(instance.Type):
                return EntitySymbol(instance, gpx, depth);
            case IPropertyReferenceOperation { Property.Name: "RootView" } property when GpxSymbols.Is(property.Property.ContainingType, gpx.WindowHandle):
                return EntitySymbol(property.Instance, gpx, depth);
            case IInvocationOperation { TargetMethod.Name: "Downgrade" or "Upgrade", Arguments.Length: 0 } call
                when GpxSymbols.Is(call.TargetMethod.ContainingType, gpx.Entity) || GpxSymbols.Is(call.TargetMethod.ContainingType, gpx.WeakEntity):
                return EntitySymbol(call.Instance, gpx, depth);
            case IConditionalAccessInstanceOperation instance:
                for (var parent = instance.Parent; parent is not null; parent = parent.Parent)
                    if (parent is IConditionalAccessOperation access) return EntitySymbol(access.Operation, gpx, depth);
                return null;
            case IParameterReferenceOperation parameter:
                return parameter.Parameter;
            case ILocalReferenceOperation local:
                return depth < 4 && AliasOf(local) is { } source && EntitySymbol(source, gpx, depth + 1) is { } aliased ? aliased : local.Local;
            case IFieldReferenceOperation field when field.Instance is null or IInstanceReferenceOperation:
                return field.Field;
            case IPropertyReferenceOperation property when property.Arguments.IsEmpty && property.Instance is null or IInstanceReferenceOperation:
                return property.Property;
            default:
                return null;
        }
    }

    /// <summary>The initializer of a local that is declared with one and never written again, else null.</summary>
    static IOperation? AliasOf(ILocalReferenceOperation reference)
    {
        var local = reference.Local;
        if (local.IsRef) return null;
        IOperation root = reference;
        while (root.Parent is not null) root = root.Parent;
        IOperation? initializer = null;
        foreach (var operation in root.Descendants())
        {
            if (operation is IVariableDeclaratorOperation declarator && SymbolEqualityComparer.Default.Equals(declarator.Symbol, local))
                initializer = declarator.Initializer?.Value;
            else if (operation is ILocalReferenceOperation other && SymbolEqualityComparer.Default.Equals(other.Local, local) && IsWrite(other))
                return null;
        }
        return initializer;
    }

    /// <summary>True when <paramref name="symbol"/> is assigned, incremented or passed by ref or out anywhere inside
    /// <paramref name="region"/>.</summary>
    public static bool IsWrittenIn(ISymbol symbol, IOperation region)
    {
        foreach (var operation in region.DescendantsAndSelf())
        {
            ISymbol? referenced = operation switch
            {
                ILocalReferenceOperation local => local.Local,
                IParameterReferenceOperation parameter => parameter.Parameter,
                IFieldReferenceOperation field => field.Field,
                IPropertyReferenceOperation property => property.Property,
                _ => null,
            };
            if (referenced is not null && SymbolEqualityComparer.Default.Equals(referenced, symbol) && IsWrite(operation)) return true;
        }
        return false;
    }

    static bool IsWrite(IOperation reference)
    {
        if (reference is ILocalReferenceOperation { IsDeclaration: true }) return true;
        IOperation current = reference;
        while (current.Parent is ITupleOperation or IConversionOperation) current = current.Parent;
        return current.Parent switch
        {
            IAssignmentOperation assignment => ReferenceEquals(assignment.Target, current),
            IArgumentOperation argument => argument.Parameter?.RefKind is RefKind.Ref or RefKind.Out,
            IIncrementOrDecrementOperation => true,
            _ => false,
        };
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
