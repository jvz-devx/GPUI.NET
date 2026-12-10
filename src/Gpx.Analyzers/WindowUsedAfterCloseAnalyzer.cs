using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.FlowAnalysis;
using Microsoft.CodeAnalysis.Operations;

namespace Gpx.Analyzers;

/// <summary>GPX5003: a call that throws on a closed window, reached after <c>Window.Close()</c> on the same window in the same method,
/// lambda or local function. The window is named by a local, parameter or field (<c>w.Close(); w.Focus(h);</c>) or by a handle
/// (<c>h.Window.Close(); h.Update(...)</c>). Throwing calls: <c>Window.Focus</c>, <c>Window.ReplaceRoot</c>, <c>AnyWindowHandle.Update</c>,
/// <c>WindowHandle&lt;V&gt;.Update</c> and <c>WindowHandle&lt;V&gt;.Read</c>. Error when every path from the Close reaches such a call,
/// Warning when some path does. The control flow graph decides reachability; a reassignment of the variable ends the path.</summary>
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
                    foreach (var operationBlock in end.OperationBlocks)
                    {
                        var root = operationBlock;
                        while (root.Parent is not null) root = root.Parent;
                        if (root is IMethodBodyOperation or IConstructorBodyOperation or IBlockOperation or IFieldInitializerOperation or IPropertyInitializerOperation &&
                            roots.Add(root))
                            Analyze(end.GetControlFlowGraph(operationBlock), gpx, end.ReportDiagnostic, end.CancellationToken);
                    }
                });
            });
        });
    }

    sealed class StrongBox { public volatile bool Seen; }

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
            return NotifyFlow.Key(property.Instance) is { } handle ? new Target(handle, true) : null;
        return NotifyFlow.Key(window) is { } symbol ? new Target(symbol, false) : null;
    }

    /// <summary>The window a throwing call uses, or null for any other call.</summary>
    static Target? UseTarget(IInvocationOperation invocation, NotifySymbols gpx)
    {
        var method = invocation.TargetMethod;
        if (NotifySymbols.Is(method, gpx.Window, "Focus") || NotifySymbols.Is(method, gpx.Window, "ReplaceRoot"))
            return WindowTarget(invocation.Instance, gpx);
        if ((method.Name == "Update" && (NotifySymbols.Is(method, gpx.AnyWindowHandle, "Update") || NotifySymbols.Is(method, gpx.WindowHandle, "Update"))) ||
            NotifySymbols.Is(method, gpx.WindowHandle, "Read"))
            return NotifyFlow.Key(invocation.Instance) is { } handle ? new Target(handle, true) : null;
        return null;
    }

    static void Analyze(ControlFlowGraph cfg, NotifySymbols gpx, Action<Diagnostic> report, CancellationToken cancellation)
    {
        foreach (var block in cfg.Blocks)
        {
            var operations = Operations(block);
            for (int i = 0; i < operations.Length; i++)
                foreach (var operation in operations[i].DescendantsAndSelf())
                {
                    if (operation is IFlowAnonymousFunctionOperation function)
                        Analyze(cfg.GetAnonymousFunctionControlFlowGraph(function, cancellation), gpx, report, cancellation);
                    else if (operation is IInvocationOperation invocation && CloseTarget(invocation, gpx) is { } target)
                        ReportUses(cfg, block, i, invocation, target, gpx, report);
                }
        }
        foreach (var local in cfg.LocalFunctions)
            Analyze(cfg.GetLocalFunctionControlFlowGraph(local, cancellation), gpx, report, cancellation);
    }

    static ImmutableArray<IOperation> Operations(BasicBlock block) =>
        block.BranchValue is { } branch ? block.Operations.Add(branch) : block.Operations;

    /// <summary>Walks every path from the Close at <paramref name="block"/>[<paramref name="index"/>]. A path ends at the first use
    /// of the closed window (reported), at a reassignment of the variable, at an IsOpen/IsClosed check of it, or at the exit. The uses are errors when no path reaches
    /// the exit or a reassignment without passing a use.</summary>
    static void ReportUses(ControlFlowGraph cfg, BasicBlock block, int index, IInvocationOperation close, Target target, NotifySymbols gpx, Action<Diagnostic> report)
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
            switch (Scan(current, start, target, gpx, uses))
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
        var severity = escapes ? DiagnosticSeverity.Warning : DiagnosticSeverity.Error;
        string paths = escapes ? "on some paths" : "on every path";
        foreach (var use in uses.Distinct())
            report(Diagnostic.Create(GpxRules.WindowUsedAfterClose, use.Syntax.GetLocation(), severity, ImmutableArray.Create(close.Syntax.GetLocation()),
                null, use.TargetMethod.Name, target.Symbol.Name, paths));
    }

    enum Outcome { Continue, Used, Reassigned }

    static Outcome Scan(BasicBlock block, int start, Target target, NotifySymbols gpx, List<IInvocationOperation> uses)
    {
        var operations = Operations(block);
        for (int i = start; i < operations.Length; i++)
        {
            // Operations run in evaluation order: children (arguments, receivers) before the call itself.
            foreach (var operation in PostOrder(operations[i]))
            {
                if (operation is IInvocationOperation invocation && UseTarget(invocation, gpx) is { } used && used == target)
                {
                    uses.Add(invocation);
                    return Outcome.Used;
                }
                // A check of h.IsOpen or w.IsClosed guards what follows; the path ends without a report.
                if (operation is IPropertyReferenceOperation { Property.Name: "IsOpen" or "IsClosed" } check &&
                    (gpx.IsWindowHandle(check.Property.ContainingType) || gpx.IsWindow(check.Property.ContainingType)) &&
                    WindowTarget(check.Instance, gpx) is { } checkedWindow && Same(checkedWindow, check, target, gpx))
                    return Outcome.Reassigned;
                if (operation is ISimpleAssignmentOperation or ICompoundAssignmentOperation or IDeconstructionAssignmentOperation &&
                    SymbolEqualityComparer.Default.Equals(NotifyFlow.Key(((IAssignmentOperation)operation).Target), target.Symbol))
                    return Outcome.Reassigned;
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
