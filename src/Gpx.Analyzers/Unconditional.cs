using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Operations;

namespace Gpx.Analyzers;

/// <summary>The catalog's unconditional-statement helper (ground rule 5): code that runs every time its member body runs.</summary>
internal static class Unconditional
{
    /// <summary>True when nothing between <paramref name="operation"/> and its member body makes it conditional or deferred: no lambda,
    /// local function, loop, switch arm, catch, <c>if</c> branch, <c>?:</c> branch, right side of <c>??</c>, <c>??=</c>, <c>&amp;&amp;</c> or
    /// <c>||</c>, or <c>?.</c> continuation. Memoized patterns such as <c>st.Handle ??= cx.FocusHandle()</c> are therefore not unconditional.</summary>
    public static bool InBody(IOperation operation)
    {
        IOperation child = operation;
        for (var parent = operation.Parent; parent is not null; child = parent, parent = parent.Parent)
        {
            switch (parent)
            {
                case IAnonymousFunctionOperation or ILocalFunctionOperation or ILoopOperation or ISwitchCaseOperation or ISwitchExpressionArmOperation
                    or ICatchClauseOperation:
                    return false;
                case IConditionalOperation conditional when conditional.Condition != child:
                    return false;
                case ICoalesceOperation coalesce when coalesce.WhenNull == child:
                    return false;
                case ICoalesceAssignmentOperation coalesceAssignment when coalesceAssignment.Value == child:
                    return false;
                case IBinaryOperation { OperatorKind: BinaryOperatorKind.ConditionalAnd or BinaryOperatorKind.ConditionalOr } binary when binary.RightOperand == child:
                    return false;
                case IConditionalAccessOperation access when access.WhenNotNull == child:
                    return false;
                case IMethodBodyBaseOperation:
                    return true;
            }
        }
        return true;
    }
}
