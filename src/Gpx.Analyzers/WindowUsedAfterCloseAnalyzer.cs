using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.FlowAnalysis;
using Microsoft.CodeAnalysis.Operations;

namespace Gpx.Analyzers;

/// <summary>GPX5003: a call that throws on a closed window, reached after <c>Window.Close()</c> on the same window in the same method,
/// lambda or local function. The window is named by a local, parameter or field (<c>w.Close(); w.Focus(h);</c>) or by a handle
/// (<c>h.Window.Close(); h.Update(...)</c>), or by a local copy of either that nothing writes again (<c>var w2 = w;</c>). Throwing
/// calls: <c>Window.Focus</c>, <c>Window.ReplaceRoot</c>, <c>AnyWindowHandle.Update</c>, <c>WindowHandle&lt;V&gt;.Update</c> and
/// <c>WindowHandle&lt;V&gt;.Read</c>. The control flow graph decides reachability; a write
/// to the variable (assignment, deconstruction, ref or out argument, a pattern that declares it) ends the path.
/// <para>Error only when every path reaches such a call and nothing else can change the variable: a by-value local or parameter
/// that no other function writes and no ref local aliases (one captured from an enclosing function must not be written at all).
/// Fields, auto-properties, ref parameters and such shared locals can be reassigned by code the method calls, including callbacks
/// that Close itself runs (entity release, when Close is called outside an update), so for them
/// any call or object creation between Close and the use ends the path, and a report is at most a Warning. Computed properties
/// are not followed: each read can return a different window.</para></summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class WindowUsedAfterCloseAnalyzer : DiagnosticAnalyzer
{
    /// <inheritdoc/>
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics { get; } = ImmutableArray.Create(GpxRules.WindowUsedAfterClose);

    /// <inheritdoc/>
    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterCompilationStartAction(start =>
        {
            if (NotifySymbols.TryCreate(start.Compilation) is not { Window: not null } gpx) return;
            start.RegisterOperationBlockStartAction(block =>
            {
                // Build control flow graphs only for bodies that close a window.
                var closes = new StrongBox();
                block.RegisterOperationAction(operation =>
                {
                    if (CloseTarget((IInvocationOperation)operation.Operation, gpx) is not null) closes.Seen = true;
                }, OperationKind.Invocation);
                block.RegisterOperationBlockEndAction(end =>
                {
                    if (!closes.Seen) return;
                    // A method's body block has the IMethodBodyOperation as parent; one graph per root.
                    var roots = new HashSet<IOperation>();
                    var body = new Body(end.OperationBlocks);
                    foreach (var operationBlock in end.OperationBlocks)
                    {
                        var root = operationBlock;
                        while (root.Parent is not null) root = root.Parent;
                        if (root is IMethodBodyOperation or IConstructorBodyOperation or IBlockOperation or IFieldInitializerOperation or IPropertyInitializerOperation &&
                            roots.Add(root))
                            Analyze(end.GetControlFlowGraph(operationBlock), null, gpx, body, end.ReportDiagnostic, end.CancellationToken);
                    }
                });
            });
        });
    }

    sealed class StrongBox { public volatile bool Seen; }

    /// <summary>The member's operation trees, for the question whether a variable is written outside the function that closes it.</summary>
    sealed class Body(ImmutableArray<IOperation> blocks)
    {
        /// <summary>True when only the function that closes the window (<paramref name="function"/>: a lambda or local function, or
        /// null for the member itself) can change the variable while it runs: a by-value local or parameter that no other function
        /// writes and no ref local aliases. A variable captured from an enclosing function must not be written at all: two runs of
        /// the closing function (an async lambda awaiting between Close and the use) share it.</summary>
        public bool IsPrivate(ISymbol symbol, ISymbol? function)
        {
            if (symbol is not (ILocalSymbol { RefKind: RefKind.None } or IParameterSymbol { RefKind: RefKind.None })) return false;
            var owner = symbol.ContainingSymbol is IMethodSymbol { MethodKind: MethodKind.AnonymousFunction or MethodKind.LocalFunction } nested ? nested : null;
            bool captured = !SymbolEqualityComparer.Default.Equals(owner, function);
            foreach (var block in blocks)
                foreach (var operation in block.DescendantsAndSelf())
                {
                    if (IsWrite(operation, symbol) && (captured || !SymbolEqualityComparer.Default.Equals(Function(operation), function))) return false;
                    if (operation is IVariableDeclaratorOperation { Symbol.RefKind: not RefKind.None, Initializer.Value: var value } &&
                        SymbolEqualityComparer.Default.Equals(NotifyFlow.Key(value), symbol)) return false;
                }
            return true;
        }

        /// <summary><paramref name="symbol"/> and the locals that hold the same window or handle for the whole member: a by-value
        /// local declared from another such variable (<c>var w2 = window;</c>), either way round and transitively, where neither is
        /// ever written after its declaration. Fields and properties are never aliases: a call can change them.</summary>
        public ImmutableHashSet<ISymbol> SameWindow(ISymbol symbol)
        {
            var same = ImmutableHashSet.Create<ISymbol>(SymbolEqualityComparer.Default, symbol);
            if (!Fixed(symbol)) return same;
            var declarations = blocks.SelectMany(b => b.DescendantsAndSelf()).OfType<IVariableDeclaratorOperation>()
                .Select(d => (Local: (ISymbol)d.Symbol, Source: (ISymbol?)NotifyFlow.Key(d.Initializer?.Value ?? (d.Parent as IVariableDeclarationOperation)?.Initializer?.Value)))
                .Where(d => d.Source is not null && Fixed(d.Local) && Fixed(d.Source)).ToList();
            for (bool grew = true; grew;)
            {
                grew = false;
                foreach (var (local, source) in declarations)
                    if (same.Contains(local) != same.Contains(source!))
                    {
                        same = same.Add(local).Add(source!);
                        grew = true;
                    }
            }
            return same;
        }

        /// <summary>A by-value local or parameter that nothing in the member writes after its declaration.</summary>
        bool Fixed(ISymbol symbol) =>
            symbol is ILocalSymbol { RefKind: RefKind.None } or IParameterSymbol { RefKind: RefKind.None } &&
            !blocks.Any(b => b.DescendantsAndSelf().Any(o => IsWrite(o, symbol) ||
                o is IVariableDeclaratorOperation { Symbol.RefKind: not RefKind.None, Initializer.Value: var value } &&
                SymbolEqualityComparer.Default.Equals(NotifyFlow.Key(value), symbol)));

        static ISymbol? Function(IOperation operation)
        {
            for (var current = operation.Parent; current is not null; current = current.Parent)
                switch (current)
                {
                    case IAnonymousFunctionOperation lambda: return lambda.Symbol;
                    case ILocalFunctionOperation local: return local.Symbol;
                }
            return null;
        }
    }

    /// <summary>The window a call closes: (variable, false) for <c>w.Close()</c>, (handle, true) for <c>h.Window.Close()</c>.</summary>
    readonly struct Target(ISymbol symbol, bool viaHandle) : IEquatable<Target>
    {
        public ISymbol Symbol { get; } = symbol;
        public bool ViaHandle { get; } = viaHandle;
        public bool Equals(Target other) => ViaHandle == other.ViaHandle && SymbolEqualityComparer.Default.Equals(Symbol, other.Symbol);
        public override bool Equals(object? obj) => obj is Target other && Equals(other);
        public override int GetHashCode() => SymbolEqualityComparer.Default.GetHashCode(Symbol) * 2 + (ViaHandle ? 1 : 0);
        public static bool operator ==(Target left, Target right) => left.Equals(right);
        public static bool operator !=(Target left, Target right) => !left.Equals(right);
    }

    static Target? CloseTarget(IInvocationOperation invocation, NotifySymbols gpx) =>
        NotifySymbols.Is(invocation.TargetMethod, gpx.Window, "Close") && invocation.Arguments.Length == 0 ? WindowTarget(invocation.Instance, gpx) : null;

    static Target? WindowTarget(IOperation? window, NotifySymbols gpx)
    {
        window = NotifyFlow.Unwrap(window);
        if (window is IPropertyReferenceOperation { Property.Name: "Window" } property && gpx.IsWindowHandle(property.Property.ContainingType))
            return Variable(property.Instance) is { } handle ? new Target(handle, true) : null;
        return Variable(window) is { } symbol ? new Target(symbol, false) : null;
    }

    /// <summary>The local, parameter, field or auto-property the operation reads, or null. A computed property is not a variable:
    /// <c>Window Current => _open[^1]</c> can return another window on the next read.</summary>
    static ISymbol? Variable(IOperation? operation) => NotifyFlow.Key(operation) switch
    {
        IPropertySymbol property => IsAutoProperty(property) ? property : null,
        var symbol => symbol,
    };

    static bool IsAutoProperty(IPropertySymbol property) =>
        property.ContainingType.GetMembers().Any(member => member is IFieldSymbol field && SymbolEqualityComparer.Default.Equals(field.AssociatedSymbol, property));

    /// <summary>The window a throwing call uses, or null for any other call.</summary>
    static Target? UseTarget(IInvocationOperation invocation, NotifySymbols gpx)
    {
        var method = invocation.TargetMethod;
        if (NotifySymbols.Is(method, gpx.Window, "Focus") || NotifySymbols.Is(method, gpx.Window, "ReplaceRoot"))
            return WindowTarget(invocation.Instance, gpx);
        if ((method.Name == "Update" && (NotifySymbols.Is(method, gpx.AnyWindowHandle, "Update") || NotifySymbols.Is(method, gpx.WindowHandle, "Update"))) ||
            NotifySymbols.Is(method, gpx.WindowHandle, "Read"))
            return Variable(invocation.Instance) is { } handle ? new Target(handle, true) : null;
        return null;
    }

    /// <summary>True when <paramref name="operation"/> writes <paramref name="symbol"/>: <see cref="UseAfter.IsWrite"/>, or a recursive or
    /// list pattern that declares it (<c>x is { } w</c>).</summary>
    static bool IsWrite(IOperation operation, ISymbol symbol) =>
        UseAfter.IsWrite(operation, symbol) || operation switch
        {
            IRecursivePatternOperation { DeclaredSymbol: { } declared } => SymbolEqualityComparer.Default.Equals(declared, symbol),
            IListPatternOperation { DeclaredSymbol: { } declared } => SymbolEqualityComparer.Default.Equals(declared, symbol),
            _ => false,
        };

    static void Analyze(ControlFlowGraph cfg, ISymbol? function, NotifySymbols gpx, Body body, Action<Diagnostic> report, CancellationToken cancellation)
    {
        foreach (var block in cfg.Blocks)
        {
            var operations = Operations(block);
            for (int i = 0; i < operations.Length; i++)
                foreach (var operation in operations[i].DescendantsAndSelf())
                {
                    if (operation is IFlowAnonymousFunctionOperation lambda)
                        Analyze(cfg.GetAnonymousFunctionControlFlowGraph(lambda, cancellation), lambda.Symbol, gpx, body, report, cancellation);
                    else if (operation is IInvocationOperation invocation && CloseTarget(invocation, gpx) is { } target)
                        ReportUses(block, i, invocation, target, body.SameWindow(target.Symbol), body.IsPrivate(target.Symbol, function), gpx, report);
                }
        }
        foreach (var local in cfg.LocalFunctions)
            Analyze(cfg.GetLocalFunctionControlFlowGraph(local, cancellation), local, gpx, body, report, cancellation);
    }

    static ImmutableArray<IOperation> Operations(BasicBlock block) =>
        block.BranchValue is { } branch ? block.Operations.Add(branch) : block.Operations;

    /// <summary>Walks every path from the Close at <paramref name="block"/>[<paramref name="index"/>]. A path ends at the first use
    /// of the closed window (reported), at a write to the variable, at an IsOpen/IsClosed check of it, or at the exit; for a variable
    /// that is not <paramref name="isPrivate"/>, also at any call or object creation. The uses are errors when the variable is private
    /// and no path reaches the exit or a write without passing a use.</summary>
    static void ReportUses(BasicBlock block, int index, IInvocationOperation close, Target target, ImmutableHashSet<ISymbol> same, bool isPrivate,
        NotifySymbols gpx, Action<Diagnostic> report)
    {
        var uses = new List<IInvocationOperation>();
        bool escapes = false;
        var visited = new HashSet<int>();
        var pending = new Stack<(BasicBlock Block, int Start)>();
        pending.Push((block, index + 1));
        while (pending.Count > 0)
        {
            var (current, start) = pending.Pop();
            if (start == 0 && !visited.Add(current.Ordinal)) continue;
            switch (Scan(current, start, target, same, isPrivate, gpx, uses))
            {
                case Outcome.Used: continue;
                case Outcome.Reassigned: escapes = true; continue;
            }
            if (current.Kind == BasicBlockKind.Exit) { escapes = true; continue; }
            bool any = false;
            foreach (var branch in new[] { current.FallThroughSuccessor, current.ConditionalSuccessor })
                if (branch?.Destination is { } next) { pending.Push((next, 0)); any = true; }
            if (!any) escapes = true; // throw or rethrow: this path never reaches a use
        }
        if (uses.Count == 0) return;
        var severity = escapes || !isPrivate ? DiagnosticSeverity.Warning : DiagnosticSeverity.Error;
        string paths = escapes ? "on some paths" : "on every path";
        foreach (var use in uses.Distinct())
            report(Diagnostic.Create(GpxRules.WindowUsedAfterClose, use.Syntax.GetLocation(), severity, ImmutableArray.Create(close.Syntax.GetLocation()),
                null, use.TargetMethod.Name, target.Symbol.Name, paths));
    }

    enum Outcome { Continue, Used, Reassigned }

    static Outcome Scan(BasicBlock block, int start, Target target, ImmutableHashSet<ISymbol> same, bool isPrivate, NotifySymbols gpx,
        List<IInvocationOperation> uses)
    {
        var operations = Operations(block);
        for (int i = start; i < operations.Length; i++)
        {
            // Operations run in evaluation order: children (arguments, receivers) before the call itself.
            foreach (var operation in PostOrder(operations[i]))
            {
                // The closed variable, or a local that holds the same window or handle (SameWindow).
                if (operation is IInvocationOperation invocation && UseTarget(invocation, gpx) is { } used && used.ViaHandle == target.ViaHandle &&
                    same.Contains(used.Symbol))
                {
                    uses.Add(invocation);
                    return Outcome.Used;
                }
                // A check of h.IsOpen or w.IsClosed guards what follows; the path ends without a report.
                if (operation is IPropertyReferenceOperation { Property.Name: "IsOpen" or "IsClosed" } check &&
                    (gpx.IsWindowHandle(check.Property.ContainingType) || gpx.IsWindow(check.Property.ContainingType)) &&
                    WindowTarget(check.Instance, gpx) is { } checkedWindow && Same(checkedWindow, check, target, gpx))
                    return Outcome.Reassigned;
                // A write to the variable or to a copy of it, such as a loop's next iteration declaring the copy again, ends the path.
                if (same.Any(symbol => IsWrite(operation, symbol))) return Outcome.Reassigned;
                // A shared variable: a call (user code, or Gpx code that runs callbacks) can reassign it.
                if (!isPrivate && operation is IInvocationOperation or IObjectCreationOperation) return Outcome.Reassigned;
            }
        }
        return Outcome.Continue;
    }

    /// <summary>True when the IsOpen/IsClosed check reads the closed window: <c>w.IsClosed</c> for (w, false); <c>h.IsOpen</c>,
    /// <c>h.Window.IsClosed</c> for (h, true).</summary>
    static bool Same(Target checkedWindow, IPropertyReferenceOperation check, Target target, NotifySymbols gpx) =>
        gpx.IsWindowHandle(check.Property.ContainingType)
            ? NotifyFlow.Key(check.Instance) is { } handle && target.ViaHandle && SymbolEqualityComparer.Default.Equals(handle, target.Symbol)
            : checkedWindow == target;

    static IEnumerable<IOperation> PostOrder(IOperation operation)
    {
        foreach (var child in operation.ChildOperations)
            if (child is not IFlowAnonymousFunctionOperation)
                foreach (var descendant in PostOrder(child)) yield return descendant;
        yield return operation;
    }
}
