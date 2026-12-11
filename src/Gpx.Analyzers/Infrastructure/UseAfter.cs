using System.Collections.Immutable;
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

    /// <summary>A search position: a block, plus where each finally region being run goes when it completes (innermost on top).
    /// A branch out of a try runs the finally regions it leaves before its destination; the last block of a finally ends in a
    /// structured-exception-handling branch with no destination, which continues to the next entry here.</summary>
    sealed class Position(int block, ImmutableStack<int> after)
    {
        public int Block { get; } = block;
        public ImmutableStack<int> After { get; } = after;
        public string Key => Block + "|" + string.Join(",", After);
    }

    static bool Search(ControlFlowGraph graph, (int Block, int Index) from, (int Block, int Index) to, ISymbol? symbol, bool onEveryPath)
    {
        // Same block, later operation: reached if nothing in between writes the symbol.
        if (from.Block == to.Block && from.Index < to.Index)
            return !Writes(graph.Blocks[from.Block], from.Index + 1, to.Index, symbol);
        // Leave the first block; a write after `first` in its own block ends every path.
        if (Writes(graph.Blocks[from.Block], from.Index + 1, int.MaxValue, symbol)) return false;
        var visited = new HashSet<string>();
        var pending = new Stack<Position>();
        bool reached = false;
        // False when a path ends without reaching `then` and every path is required.
        bool Follow(BasicBlock block, ImmutableStack<int> after)
        {
            foreach (var next in Successors(graph, block, after))
            {
                if (next is null)
                {
                    if (onEveryPath) return false;  // a path whose continuation is unknown
                    continue;
                }
                pending.Push(next);
            }
            return true;
        }
        if (!Follow(graph.Blocks[from.Block], ImmutableStack<int>.Empty)) return false;
        while (pending.Count > 0)
        {
            var position = pending.Pop();
            if (!visited.Add(position.Key)) continue;
            var block = graph.Blocks[position.Block];
            if (position.Block == to.Block && !Writes(block, 0, to.Index, symbol))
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
            if (!Follow(block, position.After)) return false;
        }
        return reached;
    }

    /// <summary>The positions after <paramref name="block"/> on normal control flow (exceptions are not followed). A null entry is a
    /// path that ends without a known continuation.</summary>
    static IEnumerable<Position?> Successors(ControlFlowGraph graph, BasicBlock block, ImmutableStack<int> after)
    {
        foreach (var branch in new[] { block.FallThroughSuccessor, block.ConditionalSuccessor })
        {
            if (branch is null) continue;
            if (branch.Semantics == ControlFlowBranchSemantics.StructuredExceptionHandling)
            {
                // The end of a finally (or fault) region: continue where the branch that entered it was going. When the search began
                // inside the region, that branch is unknown: continue wherever any branch through the region goes.
                if (!after.IsEmpty)
                {
                    yield return new Position(after.Peek(), after.Pop());
                    continue;
                }
                var region = block.EnclosingRegion;
                while (region is not null && region.Kind != ControlFlowRegionKind.Finally) region = region.EnclosingRegion;
                if (region is null)
                {
                    yield return null;  // a fault region: only exceptions run it
                    continue;
                }
                foreach (var source in graph.Blocks)
                    foreach (var through in new[] { source.FallThroughSuccessor, source.ConditionalSuccessor })
                        if (through is { Destination: { } target } && through.FinallyRegions.IndexOf(region) is var at and >= 0)
                            yield return at + 1 < through.FinallyRegions.Length
                                ? new Position(through.FinallyRegions[at + 1].FirstBlockOrdinal, ImmutableStack<int>.Empty.Push(target.Ordinal))
                                : new Position(target.Ordinal, ImmutableStack<int>.Empty);
                continue;
            }
            if (branch.Destination is not { } destination) continue;  // throw, rethrow, error
            if (branch.FinallyRegions.IsEmpty)
            {
                yield return new Position(destination.Ordinal, after);
                continue;
            }
            // Run each finally region the branch leaves, innermost first, then go to the destination.
            var next = after.Push(destination.Ordinal);
            for (int i = branch.FinallyRegions.Length - 1; i >= 1; i--) next = next.Push(branch.FinallyRegions[i].FirstBlockOrdinal);
            yield return new Position(branch.FinallyRegions[0].FirstBlockOrdinal, next);
        }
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

    /// <summary>True when <paramref name="operation"/> writes <paramref name="symbol"/>: an assignment (tuple targets included),
    /// a ref or out argument, or a declaration pattern.</summary>
    internal static bool IsWrite(IOperation operation, ISymbol symbol) => operation switch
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

    // ---- R10-THREAD: graph from a root, reusable reach with exception handlers ------------------------------------------------

    /// <summary>The graph of the innermost lambda or local function around <paramref name="operation"/> (or <paramref name="root"/>
    /// itself when there is none), descending from <paramref name="root"/>: typically <c>OperationAnalysisContext.GetControlFlowGraph()</c>,
    /// which the analyzer driver caches and which also covers field initializers and top-level statements.</summary>
    public static ControlFlowGraph? Graph(ControlFlowGraph root, IOperation operation, CancellationToken cancellation = default)
    {
        var chain = new Stack<IOperation>();
        for (var current = operation is IAnonymousFunctionOperation or ILocalFunctionOperation ? operation : operation.Parent; current is not null; current = current.Parent)
            if (current is IAnonymousFunctionOperation or ILocalFunctionOperation) chain.Push(current);
        ControlFlowGraph? graph = root;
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

    /// <summary>Everything in <paramref name="graph"/> that can run after one of <paramref name="starts"/>, on some path, before a
    /// write to <paramref name="symbol"/> (null: nothing resets), computed once for many queries. Unlike
    /// <see cref="IsReachedAfter"/> it also follows exceptions: any point inside a <c>try</c> can continue in that try's
    /// <c>catch</c> and <c>finally</c> handlers. Within one operation, an operation that starts after a start ends, or that
    /// contains it (an argument completes before its call), counts as after it, so <c>Use(await x)</c> has the call after the
    /// await. Starts outside <paramref name="graph"/> (inside nested lambdas) are ignored.</summary>
    public static Reach ReachedAfter(ControlFlowGraph graph, IEnumerable<IOperation> starts, ISymbol? symbol = null) =>
        new(graph, starts, symbol is null ? null : o => Reach.IsReachWrite(o, symbol));

    /// <summary><see cref="ReachedAfter(ControlFlowGraph, IEnumerable{IOperation}, ISymbol?)"/> with any barrier: a path stops at the
    /// first operation of the graph that contains an operation <paramref name="stops"/> accepts (that operation is still reached).
    /// Operations of nested lambdas are not part of the graph, so they never stop a path.</summary>
    public static Reach ReachedAfter(ControlFlowGraph graph, IEnumerable<IOperation> starts, Func<IOperation, bool> stops) => new(graph, starts, stops);

    /// <summary>True when <paramref name="operation"/> sits in <paramref name="graph"/> itself (not in a nested lambda), so reach
    /// queries about it mean something.</summary>
    public static bool InGraph(ControlFlowGraph graph, IOperation operation) => Locate(graph, operation.Syntax.Span) is not null;

    /// <summary>The result of <see cref="ReachedAfter(ControlFlowGraph, IEnumerable{IOperation}, ISymbol?)"/>.</summary>
    public sealed class Reach
    {
        readonly ControlFlowGraph _graph;
        readonly HashSet<(int Block, int Index)> _reached = new();
        readonly List<(int Block, int Index, TextSpan Span)> _starts = new();

        internal Reach(ControlFlowGraph graph, IEnumerable<IOperation> starts, Func<IOperation, bool>? stops)
        {
            _graph = graph;
            var entered = new HashSet<int>();
            var pending = new Stack<int>();
            foreach (var start in starts)
            {
                if (Locate(graph, start.Syntax.Span) is not { } at) continue;
                _starts.Add((at.Block, at.Index, start.Syntax.Span));
                Scan(at.Block, at.Index + 1);
            }
            while (pending.Count > 0)
            {
                int ordinal = pending.Pop();
                if (entered.Add(ordinal)) Scan(ordinal, 0);
            }

            // Marks the block's operations from `from` until a write to the symbol; leaving the block continues in its successors.
            void Scan(int ordinal, int from)
            {
                var block = graph.Blocks[ordinal];
                int index = 0;
                bool written = false;
                foreach (var operation in Operations(block))
                {
                    if (index >= from)
                    {
                        _reached.Add((ordinal, index));
                        if (stops is not null && operation.DescendantsAndSelf().Any(stops)) { written = true; break; }
                    }
                    index++;
                }
                Handlers(block);
                if (written) return;
                foreach (int next in ReachNext(graph, block)) pending.Push(next);
            }

            // An exception anywhere in a try continues in its handlers. A lambda's regions can chain into the enclosing graph's, so the
            // walk stops at this graph's root.
            void Handlers(BasicBlock block)
            {
                for (var region = block.EnclosingRegion; region is not null && region != graph.Root; region = region.EnclosingRegion)
                {
                    if (region.Kind != ControlFlowRegionKind.Try || region.EnclosingRegion is not { } statement) continue;
                    foreach (var handler in statement.NestedRegions)
                        if (handler != region && handler.FirstBlockOrdinal >= 0 && handler.FirstBlockOrdinal < graph.Blocks.Length)
                            pending.Push(handler.FirstBlockOrdinal);
                }
            }
        }

        /// <summary>The blocks after <paramref name="block"/> for the reach (some path, so no record of which branch entered a finally).
        /// The end of a finally region has no destination: it continues where any branch that runs the region goes, either the next
        /// finally that branch runs or its destination.</summary>
        static IEnumerable<int> ReachNext(ControlFlowGraph graph, BasicBlock block)
        {
            foreach (var branch in new[] { block.FallThroughSuccessor, block.ConditionalSuccessor })
            {
                if (branch is null) continue;
                if (branch.Destination is { } destination)
                {
                    yield return branch.FinallyRegions.IsEmpty ? destination.Ordinal : branch.FinallyRegions[0].FirstBlockOrdinal;
                    continue;
                }
                if (branch.Semantics != ControlFlowBranchSemantics.StructuredExceptionHandling) continue;  // throw, rethrow, error
                var region = block.EnclosingRegion;
                while (region is not null && region != graph.Root && region.Kind != ControlFlowRegionKind.Finally) region = region.EnclosingRegion;
                if (region is null || region.Kind != ControlFlowRegionKind.Finally) continue;  // a fault region: only exceptions run it
                foreach (var source in graph.Blocks)
                    foreach (var through in new[] { source.FallThroughSuccessor, source.ConditionalSuccessor })
                        if (through is { Destination: { } target } && through.FinallyRegions.IndexOf(region) is var at and >= 0)
                            yield return at + 1 < through.FinallyRegions.Length ? through.FinallyRegions[at + 1].FirstBlockOrdinal : target.Ordinal;
            }
        }

        /// <summary>A write for the reach: what <see cref="IsWrite"/> counts, plus a declarator and a recursive pattern that declares
        /// the local (<c>x is { } e</c>), which give it a new value each time they run.</summary>
        internal static bool IsReachWrite(IOperation operation, ISymbol symbol) => IsWrite(operation, symbol) || operation switch
        {
            IVariableDeclaratorOperation declarator => SymbolEqualityComparer.Default.Equals(declarator.Symbol, symbol),
            IRecursivePatternOperation { DeclaredSymbol: { } declared } => SymbolEqualityComparer.Default.Equals(declared, symbol),
            _ => false,
        };

        /// <summary>True when <paramref name="operation"/> (an operation of this graph, not of a nested lambda) can run after a start.
        /// For a lambda or anonymous method of this graph, true when it is created after a start.</summary>
        public bool Contains(IOperation operation)
        {
            var located = operation is IAnonymousFunctionOperation or IDelegateCreationOperation { Target: IAnonymousFunctionOperation } ? LocateFunction(_graph, operation.Syntax.Span) : Locate(_graph, operation.Syntax.Span);
            if (located is not { } at) return false;
            if (_reached.Contains(at)) return true;
            var span = operation.Syntax.Span;
            foreach (var start in _starts)
                if (start.Block == at.Block && start.Index == at.Index && (span.Start >= start.Span.End || span.Contains(start.Span) && span != start.Span))
                    return true;
            return false;
        }
    }

    /// <summary>Like <see cref="Locate"/> for a lambda of the graph itself: the smallest operation covering it, skipping only
    /// operations whose nested lambda strictly contains it.</summary>
    static (int Block, int Index)? LocateFunction(ControlFlowGraph graph, TextSpan span)
    {
        (int, int)? best = null;
        int bestLength = int.MaxValue;
        foreach (var block in graph.Blocks)
        {
            int index = 0;
            foreach (var operation in Operations(block))
            {
                if (operation.Syntax.Span.Contains(span) && operation.Syntax.Span.Length < bestLength &&
                    !operation.DescendantsAndSelf().Any(o => o is IFlowAnonymousFunctionOperation && o.Syntax.Span.Contains(span) && o.Syntax.Span != span))
                {
                    best = (block.Ordinal, index);
                    bestLength = operation.Syntax.Span.Length;
                }
                index++;
            }
        }
        return best;
    }
}
