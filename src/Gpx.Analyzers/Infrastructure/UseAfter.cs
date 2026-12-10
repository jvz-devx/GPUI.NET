using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.FlowAnalysis;
using Microsoft.CodeAnalysis.Operations;
using Microsoft.CodeAnalysis.Text;

namespace Gpx.Analyzers;

/// <summary>The control-flow "use after" helper (RULE-CATALOG "Use-after helper"), for GPX1006, GPX5003, GPX3002, GPX4002 and GPX4003:
/// is operation <c>then</c> reached after operation <c>first</c> in the same function, on some path or on every path, with no write
/// to a given symbol in between?
/// <para>It works on the <see cref="ControlFlowGraph"/> of the innermost function containing both (method, lambda or local function).
/// Operations in different functions are never "after" each other: a lambda body runs when the delegate is invoked, not where it is
/// written. Within one basic block, source order decides; across blocks, the graph's branches (loops included) do.</para></summary>
internal static class UseAfter
{
    /// <summary>True when <paramref name="then"/> can run after <paramref name="first"/> (on some path, or on every path from
    /// <paramref name="first"/> to the function's exit when <paramref name="onEveryPath"/>), without passing a write to
    /// <paramref name="symbol"/> first. A null symbol means nothing resets the state. Both operations must come from the same
    /// operation tree (one GetOperation or one operation action).</summary>
    public static bool IsReachedAfter(IOperation first, IOperation then, ISymbol? symbol, bool onEveryPath, CancellationToken cancellation = default)
    {
        if (Graph(first, cancellation) is not { } graph) return false;
        var from = Locate(graph, first.Syntax.Span);
        var to = Locate(graph, then.Syntax.Span);
        if (from is null || to is null) return false;
        return Search(graph, from.Value, to.Value, symbol, onEveryPath);
    }

    /// <summary>The graph of the innermost method, lambda or local function that contains <paramref name="operation"/>.</summary>
    public static ControlFlowGraph? Graph(IOperation operation, CancellationToken cancellation = default)
    {
        IOperation? function = null;
        var root = operation;
        for (var current = operation.Parent; current is not null; current = current.Parent)
        {
            if (function is null && current is IAnonymousFunctionOperation or ILocalFunctionOperation) function = current;
            root = current;
        }
        ControlFlowGraph? graph = root switch
        {
            IMethodBodyOperation body => ControlFlowGraph.Create(body, cancellation),
            IConstructorBodyOperation body => ControlFlowGraph.Create(body, cancellation),
            IBlockOperation block when block.SemanticModel is { } model && model.GetDeclaredSymbol(block.Syntax.Parent!) is IMethodSymbol =>
                ControlFlowGraph.Create(block.Syntax.Parent!, model, cancellation),
            _ => null,
        };
        if (graph is null || function is null) return graph;
        // Descend to the function's own graph: through each enclosing lambda or local function, outermost first.
        var chain = new Stack<IOperation>();
        for (var current = function; current is not null; current = current.Parent)
            if (current is IAnonymousFunctionOperation or ILocalFunctionOperation) chain.Push(current);
        while (chain.Count > 0 && graph is not null)
        {
            var next = chain.Pop();
            graph = next switch
            {
                ILocalFunctionOperation local => graph.LocalFunctions.Contains(local.Symbol) ? graph.GetLocalFunctionControlFlowGraph(local.Symbol, cancellation) : null,
                _ => FlowFunction(graph, next.Syntax) is { } flow ? graph.GetAnonymousFunctionControlFlowGraph(flow, cancellation) : null,
            };
        }
        return graph;
    }

    static IFlowAnonymousFunctionOperation? FlowFunction(ControlFlowGraph graph, SyntaxNode syntax)
    {
        foreach (var block in graph.Blocks)
            foreach (var operation in Operations(block))
                foreach (var flow in operation.DescendantsAndSelf().OfType<IFlowAnonymousFunctionOperation>())
                    if (flow.Syntax == syntax) return flow;
        return null;
    }

    static IEnumerable<IOperation> Operations(BasicBlock block)
    {
        foreach (var operation in block.Operations) yield return operation;
        if (block.BranchValue is { } branch) yield return branch;
    }

    /// <summary>The block and the index of the operation within it (the branch value counts as the last) that covers the span.</summary>
    static (int Block, int Index)? Locate(ControlFlowGraph graph, TextSpan span)
    {
        (int, int)? best = null;
        int bestLength = int.MaxValue;
        foreach (var block in graph.Blocks)
        {
            int index = 0;
            foreach (var operation in Operations(block))
            {
                // Skip lambdas and local functions nested in this graph: their bodies belong to their own graphs.
                if (operation.Syntax.Span.Contains(span) && operation.Syntax.Span.Length < bestLength && !InNestedFunction(operation, span))
                {
                    best = (block.Ordinal, index);
                    bestLength = operation.Syntax.Span.Length;
                }
                index++;
            }
        }
        return best;
    }

    static bool InNestedFunction(IOperation operation, TextSpan span) =>
        operation.DescendantsAndSelf().Any(o => o is IFlowAnonymousFunctionOperation && o.Syntax.Span.Contains(span));

    static bool Search(ControlFlowGraph graph, (int Block, int Index) from, (int Block, int Index) to, ISymbol? symbol, bool onEveryPath)
    {
        // Same block, later operation: reached if nothing in between writes the symbol.
        if (from.Block == to.Block && from.Index < to.Index)
            return !Writes(graph.Blocks[from.Block], from.Index + 1, to.Index, symbol);
        // Leave the first block; a write after `first` in its own block ends every path.
        if (Writes(graph.Blocks[from.Block], from.Index + 1, int.MaxValue, symbol)) return false;
        var visited = new HashSet<int>();
        var pending = new Stack<int>();
        foreach (int next in Successors(graph.Blocks[from.Block])) pending.Push(next);
        bool reached = false;
        while (pending.Count > 0)
        {
            int ordinal = pending.Pop();
            if (!visited.Add(ordinal)) continue;
            var block = graph.Blocks[ordinal];
            if (ordinal == to.Block && !Writes(block, 0, to.Index, symbol))
            {
                reached = true;
                if (!onEveryPath) return true;
                continue;  // this path ends at `then`
            }
            if (block.Kind == BasicBlockKind.Exit || Writes(block, 0, int.MaxValue, symbol))
            {
                if (onEveryPath) return false;  // a path that never reaches `then`
                continue;
            }
            foreach (int next in Successors(block)) pending.Push(next);
        }
        return reached;
    }

    static IEnumerable<int> Successors(BasicBlock block)
    {
        if (block.FallThroughSuccessor?.Destination is { } fall) yield return fall.Ordinal;
        if (block.ConditionalSuccessor?.Destination is { } conditional) yield return conditional.Ordinal;
    }

    static bool Writes(BasicBlock block, int start, int end, ISymbol? symbol)
    {
        if (symbol is null) return false;
        int index = 0;
        foreach (var operation in Operations(block))
        {
            if (index >= start && index < end && operation.DescendantsAndSelf().Any(o => IsWrite(o, symbol))) return true;
            index++;
        }
        return false;
    }

    static bool IsWrite(IOperation operation, ISymbol symbol) => operation switch
    {
        IAssignmentOperation assignment => Refers(assignment.Target, symbol),
        IArgumentOperation { Parameter.RefKind: RefKind.Ref or RefKind.Out } argument => Refers(argument.Value, symbol),
        IDeclarationPatternOperation { DeclaredSymbol: { } declared } => SymbolEqualityComparer.Default.Equals(declared, symbol),
        _ => false,
    };

    static bool Refers(IOperation target, ISymbol symbol) => target switch
    {
        ILocalReferenceOperation local => SymbolEqualityComparer.Default.Equals(local.Local, symbol),
        IParameterReferenceOperation parameter => SymbolEqualityComparer.Default.Equals(parameter.Parameter, symbol),
        IFieldReferenceOperation field => SymbolEqualityComparer.Default.Equals(field.Field, symbol),
        IPropertyReferenceOperation property => SymbolEqualityComparer.Default.Equals(property.Property, symbol),
        ITupleOperation tuple => tuple.Elements.Any(e => Refers(e, symbol)),
        IDeclarationExpressionOperation declaration => Refers(declaration.Expression, symbol),
        _ => false,
    };
}
