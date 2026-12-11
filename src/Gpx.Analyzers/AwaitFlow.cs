using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.FlowAnalysis;
using Microsoft.CodeAnalysis.Operations;

namespace Gpx.Analyzers;

/// <summary>Intra-procedural "runs after this await" over a function's control-flow graph, for the GPX3002 and GPX4002/GPX4003 rules.
/// Private to those rules until the shared use-after helper lands.</summary>
internal static class AwaitFlow
{
    /// <summary>The direct operations of a function body: every descendant except the bodies of nested lambdas, anonymous methods and
    /// local functions, which run at another time (or on another thread).</summary>
    public static IEnumerable<IOperation> Direct(IOperation body)
    {
        var stack = new Stack<IOperation>();
        stack.Push(body);
        while (stack.Count > 0)
        {
            var operation = stack.Pop();
            yield return operation;
            foreach (var child in operation.ChildOperations)
                if (child is not (IAnonymousFunctionOperation or ILocalFunctionOperation)) stack.Push(child);
        }
    }

    /// <summary>The graph of <paramref name="function"/> (a lambda or local function nested anywhere in the block <paramref name="root"/>
    /// describes), or <paramref name="root"/> itself when <paramref name="function"/> is null.</summary>
    public static ControlFlowGraph? GraphOf(ControlFlowGraph root, SyntaxNode? function, CancellationToken cancellation)
    {
        if (function is null) return root;
        var pending = new Stack<ControlFlowGraph>();
        pending.Push(root);
        while (pending.Count > 0)
        {
            var graph = pending.Pop();
            foreach (var local in graph.LocalFunctions)
            {
                var nested = graph.GetLocalFunctionControlFlowGraph(local, cancellation);
                if (local.DeclaringSyntaxReferences.Any(r => r.GetSyntax(cancellation) == function)) return nested;
                pending.Push(nested);
            }
            foreach (var block in graph.Blocks)
                foreach (var operation in Operations(block))
                    foreach (var lambda in operation.DescendantsAndSelf().OfType<IFlowAnonymousFunctionOperation>())
                    {
                        var nested = graph.GetAnonymousFunctionControlFlowGraph(lambda, cancellation);
                        if (lambda.Syntax == function) return nested;
                        pending.Push(nested);
                    }
        }
        return null;
    }

    static IEnumerable<IOperation> Operations(BasicBlock block)
    {
        foreach (var operation in block.Operations) yield return operation;
        if (block.BranchValue is { } branch) yield return branch;
    }

    /// <summary>The syntax of every operation in <paramref name="graph"/> that can run after one of the awaits <paramref name="isStart"/>
    /// selects resumed: the rest of that await's statement (including the operations that contain the await, which complete after it),
    /// the later operations of its block, every block reachable from there (loops included) and the catch and finally handlers of the
    /// try regions on the way. Operations inside nested lambdas are not part of the graph.</summary>
    public static HashSet<SyntaxNode> After(ControlFlowGraph graph, Func<IAwaitOperation, bool> isStart)
    {
        var reached = new HashSet<SyntaxNode>();
        var visited = new bool[graph.Blocks.Length];
        var pending = new Stack<BasicBlock>();
        foreach (var block in graph.Blocks)
        {
            var operations = Operations(block).ToList();
            for (int i = 0; i < operations.Count; i++)
                foreach (var await in operations[i].DescendantsAndSelf().OfType<IAwaitOperation>())
                {
                    if (!isStart(await)) continue;
                    int end = await.Syntax.Span.End;
                    foreach (var operation in operations[i].DescendantsAndSelf())
                        if (operation.Syntax.SpanStart >= end) reached.Add(operation.Syntax);
                    for (var parent = await.Parent; parent is not null; parent = parent.Parent)
                    {
                        reached.Add(parent.Syntax);
                        if (parent == operations[i]) break;
                    }
                    for (int j = i + 1; j < operations.Count; j++) AddAll(operations[j], reached);
                    Successors(graph, block, pending);
                }
        }
        while (pending.Count > 0)
        {
            var block = pending.Pop();
            if (visited[block.Ordinal]) continue;
            visited[block.Ordinal] = true;
            foreach (var operation in Operations(block)) AddAll(operation, reached);
            Successors(graph, block, pending);
        }
        return reached;
    }

    static void AddAll(IOperation operation, HashSet<SyntaxNode> reached)
    {
        foreach (var descendant in operation.DescendantsAndSelf()) reached.Add(descendant.Syntax);
    }

    static void Successors(ControlFlowGraph graph, BasicBlock block, Stack<BasicBlock> pending)
    {
        if (block.FallThroughSuccessor?.Destination is { } next) pending.Push(next);
        if (block.ConditionalSuccessor?.Destination is { } branch) pending.Push(branch);
        // An exception after the await, or leaving the try, runs the handlers of every enclosing try. The region chain of a lambda's or
        // local function's graph continues into the regions of the graph that contains it, so the walk stops at this graph's root.
        for (var region = block.EnclosingRegion; region is not null && region != graph.Root; region = region.EnclosingRegion)
        {
            if (region.Kind != ControlFlowRegionKind.Try || region.EnclosingRegion is not { } tryStatement) continue;
            foreach (var handler in tryStatement.NestedRegions)
                if (handler != region && handler.FirstBlockOrdinal >= 0 && handler.FirstBlockOrdinal < graph.Blocks.Length)
                    pending.Push(graph.Blocks[handler.FirstBlockOrdinal]);
        }
    }
}
