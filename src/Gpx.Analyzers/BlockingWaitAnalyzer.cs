using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Operations;

namespace Gpx.Analyzers;

/// <summary>GPX3003: a blocking wait on a task that needs the main thread to finish, from code on the main thread. Waits:
/// <c>.Wait(...)</c> (every overload: a timed wait always times out, because the task can't start while the thread waits),
/// <c>.Result</c>, <c>.GetAwaiter().GetResult()</c> (also after <c>ConfigureAwait</c>) and <c>Task.WaitAll</c>/<c>Task.WaitAny</c>.
/// Tasks: a <c>Spawn(...)</c> or <c>BackgroundExecutor.Timer(...)</c> call, directly or through a local declared with it in the same
/// function and never reassigned. Reported when the wait is known to run on the main thread:
/// <list type="bullet">
/// <item>a Spawn task, directly or through a local whose declaration is followed by the wait with no call, <c>new</c> or await in
/// between: anywhere except off-thread code (Spawn checks the thread, so the code is on the main thread, and nothing between can have
/// pumped the dispatcher);</item>
/// <item>any Spawn or Timer task inside a known main-thread callback: a lambda passed to a Gpx callback parameter (Spawn bodies
/// included), or a Render, RequestLayout, Prepaint or Paint implementation.</item>
/// </list>
/// Waits under an <c>IsCompleted</c> or <c>Status</c> check are left alone, and so is a test body that pumps the dispatcher
/// (<c>RunUntilParked</c>) between the Spawn and the wait.</summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class BlockingWaitAnalyzer : DiagnosticAnalyzer
{
    /// <inheritdoc/>
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics { get; } = ImmutableArray.Create(GpxRules.BlockingWait);

    /// <inheritdoc/>
    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterCompilationStartAction(start =>
        {
            if (ThreadSymbols.TryCreate(start.Compilation) is not { } symbols) return;
            start.RegisterOperationAction(operation =>
            {
                var waits = Waits(operation.Operation, symbols);
                if (waits.Count == 0) return;
                var function = EnclosingFunction(operation.Operation);
                if (function is IAnonymousFunctionOperation lambda && symbols.IsOffThreadFunction(lambda)) return;
                if (UnderCompletionCheck(operation.Operation, function, symbols)) return;
                bool mainThread = function switch
                {
                    IAnonymousFunctionOperation f => symbols.IsMainThreadCallback(f),
                    IMethodBodyOperation => operation.ContainingSymbol is IMethodSymbol m && symbols.IsMainThreadMethod(m),
                    _ => false,
                };
                foreach (var (form, task) in waits)
                {
                    var source = ThreadSymbols.Unwrap(task);
                    bool adjacent = true;
                    if (source is ILocalReferenceOperation local)
                    {
                        if (AdjacentAssignment(local.Local, operation.Operation) is { } assigned) source = assigned;
                        else if (function is null || SingleInitializer(function, local.Local) is not var (initializer, declarator)) continue;
                        else
                        {
                            source = initializer;
                            adjacent = NothingBetween(declarator, operation.Operation);
                        }
                    }
                    if (source is not IInvocationOperation call) continue;
                    string? kind = symbols.IsSpawn(call.TargetMethod) ? "Spawn" : symbols.IsTimer(call.TargetMethod) ? "BackgroundExecutor.Timer" : null;
                    if (kind is null || !(mainThread || adjacent && kind == "Spawn")) continue;
                    operation.ReportDiagnostic(Diagnostic.Create(GpxRules.BlockingWait, OffThreadAnalyzer.Location(operation.Operation), form, kind));
                    return;
                }
            }, OperationKind.Invocation, OperationKind.PropertyReference);
        });
    }

    /// <summary>The blocking form and each task it waits on (several for WaitAll/WaitAny), or none.</summary>
    static List<(string Form, IOperation Task)> Waits(IOperation operation, ThreadSymbols symbols)
    {
        var waits = new List<(string, IOperation)>();
        switch (operation)
        {
            case IInvocationOperation { TargetMethod: { Name: "Wait", IsStatic: false } method, Instance: { } waited } when IsTaskType(method.ContainingType, symbols):
                waits.Add(("Wait()", waited));
                break;
            case IInvocationOperation { TargetMethod: { Name: "WaitAll" or "WaitAny", IsStatic: true } method } call when IsTaskType(method.ContainingType, symbols):
                foreach (var argument in call.Arguments)
                {
                    var value = ThreadSymbols.Unwrap(argument.Value);
                    if (value is IArrayCreationOperation { Initializer: { } elements })
                        foreach (var element in elements.ElementValues) waits.Add(("Task." + method.Name, element));
                    else if (value is ICollectionExpressionOperation collection)
                        foreach (var element in collection.Elements) waits.Add(("Task." + method.Name, element));
                    else if (IsTaskType(value.Type, symbols)) waits.Add(("Task." + method.Name, value));
                }
                break;
            case IPropertyReferenceOperation { Property.Name: "Result", Instance: { } read } result when IsTaskType(result.Property.ContainingType, symbols):
                waits.Add(("Result", read));
                break;
            case IInvocationOperation { TargetMethod.Name: "GetResult", Arguments.Length: 0, Instance: { } awaiter }
                when ThreadSymbols.Unwrap(awaiter) is IInvocationOperation { TargetMethod.Name: "GetAwaiter", Instance: { } awaitable }:
                var task = ThreadSymbols.Unwrap(awaitable);
                if (task is IInvocationOperation { TargetMethod.Name: "ConfigureAwait", Instance: { } configured }) task = configured;
                if (IsTaskType(task.Type, symbols)) waits.Add(("GetAwaiter().GetResult()", task));
                break;
        }
        return waits;
    }

    static bool IsTaskType(ITypeSymbol? type, ThreadSymbols symbols) =>
        SymbolEqualityComparer.Default.Equals(type?.OriginalDefinition, symbols.Task) || SymbolEqualityComparer.Default.Equals(type?.OriginalDefinition, symbols.TaskOfT);

    /// <summary>The innermost lambda, anonymous method, local function or method body around <paramref name="operation"/>.</summary>
    internal static IOperation? EnclosingFunction(IOperation operation)
    {
        for (var current = operation.Parent; current is not null; current = current.Parent)
            if (current is IAnonymousFunctionOperation or ILocalFunctionOperation or IMethodBodyOperation) return current;
        return null;
    }

    /// <summary>The value <paramref name="local"/> is declared with in <paramref name="function"/> and its declarator, when the local is
    /// never assigned again there.</summary>
    static (IOperation Initializer, IOperation Declarator)? SingleInitializer(IOperation function, ILocalSymbol local)
    {
        IOperation? initializer = null, declared = null;
        foreach (var operation in ThreadSymbols.Direct(function))
            switch (operation)
            {
                case IVariableDeclaratorOperation declarator when SymbolEqualityComparer.Default.Equals(declarator.Symbol, local):
                    initializer = declarator.Initializer?.Value ?? (declarator.Parent as IVariableDeclarationOperation)?.Initializer?.Value;
                    declared = declarator;
                    break;
                case IAssignmentOperation { Target: ILocalReferenceOperation target } when SymbolEqualityComparer.Default.Equals(target.Local, local):
                case IArgumentOperation { Parameter.RefKind: RefKind.Ref or RefKind.Out, Value: ILocalReferenceOperation passed } when SymbolEqualityComparer.Default.Equals(passed.Local, local):
                    return null;
            }
        return initializer is null || declared is null ? null : (ThreadSymbols.Unwrap(initializer), declared);
    }

    /// <summary>The value of <c>local = value;</c> when that statement comes earlier in the block of the statement holding
    /// <paramref name="wait"/> and no statement between them makes a call, a <c>new</c> or an await, or mentions the local. This
    /// covers a local declared elsewhere (such as one captured by a callback) and assigned from Spawn right before the wait.</summary>
    static IOperation? AdjacentAssignment(ILocalSymbol local, IOperation wait)
    {
        var statement = wait;
        while (statement.Parent is { } parent and not IBlockOperation) statement = parent;
        if (statement.Parent is not IBlockOperation block) return null;
        for (int i = block.Operations.IndexOf(statement) - 1; i >= 0; i--)
        {
            var previous = block.Operations[i];
            if (previous is IExpressionStatementOperation { Operation: ISimpleAssignmentOperation { Target: ILocalReferenceOperation target } assignment } &&
                SymbolEqualityComparer.Default.Equals(target.Local, local))
                return ThreadSymbols.Unwrap(assignment.Value);
            if (previous.DescendantsAndSelf().Any(o => o is IInvocationOperation or IObjectCreationOperation or IAwaitOperation ||
                o is ILocalReferenceOperation reference && SymbolEqualityComparer.Default.Equals(reference.Local, local)))
                return null;
        }
        return null;
    }

    /// <summary>True when the declaration statement of <paramref name="declarator"/> and the statement holding <paramref name="wait"/>
    /// sit in the same block and every statement between them is free of calls, <c>new</c> and awaits (nothing can have pumped the
    /// dispatcher or finished the task).</summary>
    static bool NothingBetween(IOperation declarator, IOperation wait)
    {
        var declaration = declarator;
        while (declaration.Parent is { } parent and not IBlockOperation) declaration = parent;
        if (declaration.Parent is not IBlockOperation block) return false;
        var statement = wait;
        while (statement.Parent is { } parent && parent != block) statement = parent;
        if (statement.Parent != block) return false;
        int from = block.Operations.IndexOf(declaration), to = block.Operations.IndexOf(statement);
        if (from < 0 || to <= from) return false;
        for (int i = from + 1; i < to; i++)
            if (block.Operations[i].DescendantsAndSelf().Any(o => o is IInvocationOperation or IObjectCreationOperation or IAwaitOperation)) return false;
        return true;
    }

    /// <summary>True under a condition (if, ?:, &amp;&amp;) that reads IsCompleted, IsCompletedSuccessfully, IsFaulted, IsCanceled or Status.</summary>
    static bool UnderCompletionCheck(IOperation operation, IOperation? function, ThreadSymbols symbols)
    {
        for (var current = operation.Parent; current is not null && current != function; current = current.Parent)
        {
            var condition = current switch
            {
                IConditionalOperation conditional => conditional.Condition,
                IBinaryOperation { OperatorKind: BinaryOperatorKind.ConditionalAnd or BinaryOperatorKind.ConditionalOr } binary => binary.LeftOperand,
                _ => null,
            };
            if (condition is not null && condition.DescendantsAndSelf().OfType<IPropertyReferenceOperation>()
                    .Any(p => p.Property.Name is "IsCompleted" or "IsCompletedSuccessfully" or "IsFaulted" or "IsCanceled" or "Status" && symbols.IsTask(p.Property.ContainingType)))
                return true;
        }
        return false;
    }
}
