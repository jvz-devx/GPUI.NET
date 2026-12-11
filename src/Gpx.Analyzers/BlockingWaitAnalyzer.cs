using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Operations;

namespace Gpx.Analyzers;

/// <summary>GPX3003: a blocking wait on a task that needs the main thread to finish, from code on the main thread. Waits:
/// <c>.Wait(...)</c> (every overload: a timed wait always times out, because the task can't start while the thread waits),
/// <c>.Result</c>, <c>.GetAwaiter().GetResult()</c> (also after <c>ConfigureAwait</c>) and <c>Task.WaitAll</c>/<c>Task.WaitAny</c>.
/// Tasks: a <c>Spawn(...)</c> or <c>BackgroundExecutor.Timer(...)</c> call, directly or through a local declared with it in the same
/// function and never reassigned, also inside <c>Task.WhenAll(...)</c> or <c>task.WaitAsync(...)</c>. Reported when the wait is known to run on the main thread:
/// <list type="bullet">
/// <item>a Spawn task, directly or through a local whose declaration is followed by the wait with no call, <c>new</c> or await in
/// between: anywhere except off-thread code (Spawn checks the thread, so the code is on the main thread, and nothing between can have
/// pumped the dispatcher);</item>
/// <item>any Spawn or Timer task inside a known main-thread callback: a lambda passed to a Gpx callback parameter (Spawn bodies
/// included), or a Render, RequestLayout, Prepaint or Paint implementation.</item>
/// </list>
/// Waits under an <c>IsCompleted</c> or <c>Status</c> check (or a <c>Task.WhenAny</c> winner comparison) are left alone, so is a wait on a
/// local the function awaited on every path from its declaration (control-flow graph), and so is a test body that pumps the dispatcher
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
                var function = ThreadSymbols.EnclosingFunction(operation.Operation);
                if (function is IAnonymousFunctionOperation lambda && symbols.IsOffThreadFunction(lambda)) return;
                bool mainThread = function switch
                {
                    IAnonymousFunctionOperation f => symbols.IsMainThreadCallback(f),
                    IMethodBodyOperation => operation.ContainingSymbol is IMethodSymbol m && symbols.IsMainThreadMethod(m),
                    _ => false,
                };
                foreach (var (form, task) in waits)
                    if (Blocks(task, adjacentSoFar: true, depth: 0) is { } blocked)
                    {
                        operation.ReportDiagnostic(Diagnostic.Create(GpxRules.BlockingWait, OffThreadAnalyzer.Location(operation.Operation), form, blocked));
                        return;
                    }

                // The kind of main-thread task the wait blocks on ("Spawn", "BackgroundExecutor.Timer"), or null. A composite task
                // (Task.WhenAll of the tasks, task.WaitAsync(...)) blocks when one of its parts does.
                string? Blocks(IOperation task, bool adjacentSoFar, int depth)
                {
                    var source = ThreadSymbols.Unwrap(task);
                    bool adjacent = adjacentSoFar;
                    (ILocalSymbol Local, IOperation Declarator)? declared = null;
                    if (UnderCompletionCheck(operation.Operation, function, (source as ILocalReferenceOperation)?.Local, symbols)) return null;
                    if (source is ILocalReferenceOperation local)
                    {
                        if (AdjacentAssignment(local.Local, operation.Operation) is { } assigned) source = assigned;
                        else if (function is null || ThreadSymbols.SingleInitializer(function, local.Local) is not var (initializer, declarator)) return null;
                        else
                        {
                            source = initializer;
                            adjacent = adjacentSoFar && NothingBetween(declarator, operation.Operation);
                            declared = (local.Local, declarator);
                        }
                    }
                    if (source is not IInvocationOperation call) return null;
                    if (Parts(call, symbols) is { } parts)
                    {
                        if (depth >= 3) return null;
                        string? found = null;
                        foreach (var part in parts)
                            if ((found = Blocks(part, adjacent, depth + 1)) is not null) break;
                        if (found is null) return null;
                        return declared is var (whole, at) && !adjacent && AwaitedOnEveryPath(operation, whole, at, symbols) ? null : found;
                    }
                    string? kind = symbols.IsSpawn(call.TargetMethod) ? "Spawn" : symbols.IsTimer(call.TargetMethod) ? "BackgroundExecutor.Timer" : null;
                    if (kind is null || !(mainThread || adjacent && kind == "Spawn")) return null;
                    // A task the function awaited on every path from its declaration to the wait has finished: the wait returns at once.
                    if (declared is var (held, from) && !adjacent && AwaitedOnEveryPath(operation, held, from, symbols)) return null;
                    return kind;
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

    /// <summary>The tasks a composite task finishes with: every task of <c>Task.WhenAll(...)</c> (an array, a collection expression or
    /// the params list) and the receiver of <c>task.WaitAsync(...)</c>; else null. <c>Task.WhenAny</c> is not composite here: it
    /// finishes with whichever task ends first.</summary>
    static IEnumerable<IOperation>? Parts(IInvocationOperation call, ThreadSymbols symbols)
    {
        var method = call.TargetMethod;
        if (method is { Name: "WaitAsync", IsStatic: false } && call.Instance is { } inner && IsTaskType(method.ContainingType, symbols))
            return new[] { inner };
        if (method is not { Name: "WhenAll", IsStatic: true } || !IsTaskType(method.ContainingType, symbols)) return null;
        var parts = new List<IOperation>();
        foreach (var argument in call.Arguments)
        {
            var value = ThreadSymbols.Unwrap(argument.Value);
            if (value is IArrayCreationOperation { Initializer: { } elements }) parts.AddRange(elements.ElementValues);
            else if (value is ICollectionExpressionOperation collection) parts.AddRange(collection.Elements);
            else if (IsTaskType(value.Type, symbols)) parts.Add(value);
        }
        return parts;
    }

    static bool IsTaskType(ITypeSymbol? type, ThreadSymbols symbols) =>
        SymbolEqualityComparer.Default.Equals(type?.OriginalDefinition, symbols.Task) || SymbolEqualityComparer.Default.Equals(type?.OriginalDefinition, symbols.TaskOfT);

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

    /// <summary>True when every path through the function from <paramref name="declarator"/> (where <paramref name="local"/> gets its task)
    /// to the wait passes an await that completes the task: <c>await t</c> (also through <c>ConfigureAwait</c> or <c>WaitAsync</c>, which
    /// return normally only once <c>t</c> finished) or <c>await Task.WhenAll(..., t, ...)</c>. Decided on the control-flow graph, so an
    /// await in one branch, or in a loop body that may run no times, does not count. Exception paths count as paths: an exception thrown
    /// inside a <c>try</c> reaches its handlers, and from there the wait, whether or not the try's await had run.</summary>
    static bool AwaitedOnEveryPath(OperationAnalysisContext context, ILocalSymbol local, IOperation declarator, ThreadSymbols symbols)
    {
        if (UseAfter.Graph(context.GetControlFlowGraph(), context.Operation, context.CancellationToken) is not { } graph ||
            !UseAfter.InGraph(graph, declarator) || !UseAfter.InGraph(graph, context.Operation))
            return false;
        return !UseAfter.ReachedAfter(graph, new[] { declarator }, o => Completes(o, local, symbols)).Contains(context.Operation);
    }

    /// <summary>True for an await that, when it returns normally, leaves <paramref name="local"/>'s task finished.</summary>
    static bool Completes(IOperation operation, ILocalSymbol local, ThreadSymbols symbols)
    {
        if (operation is not IAwaitOperation await) return false;
        var awaited = ThreadSymbols.Unwrap(await.Operation);
        while (awaited is IInvocationOperation { TargetMethod.Name: "ConfigureAwait" or "WaitAsync", Instance: { } instance } wrapper && symbols.IsTask(wrapper.TargetMethod.ContainingType))
            awaited = ThreadSymbols.Unwrap(instance);
        if (IsLocal(awaited, local)) return true;
        return awaited is IInvocationOperation { TargetMethod: { Name: "WhenAll", IsStatic: true } whenAll } all && IsTaskType(whenAll.ContainingType, symbols) &&
               all.Arguments.Any(argument => Names(argument.Value, local));
    }

    /// <summary>True when <paramref name="value"/> is <paramref name="local"/> or an array, collection or params list that holds it.</summary>
    static bool Names(IOperation value, ILocalSymbol local)
    {
        value = ThreadSymbols.Unwrap(value);
        return value switch
        {
            ILocalReferenceOperation => IsLocal(value, local),
            IArrayCreationOperation { Initializer: { } initializer } => initializer.ElementValues.Any(e => Names(e, local)),
            IArrayInitializerOperation initializer => initializer.ElementValues.Any(e => Names(e, local)),
            ICollectionExpressionOperation collection => collection.Elements.Any(e => Names(e, local)),
            _ => false,
        };
    }

    static bool IsLocal(IOperation operation, ILocalSymbol local) =>
        ThreadSymbols.Unwrap(operation) is ILocalReferenceOperation reference && SymbolEqualityComparer.Default.Equals(reference.Local, local);

    /// <summary>True for <c>await Task.WhenAny(...)</c>, directly or through a local declared with it and never reassigned.</summary>
    static bool IsWhenAnyResult(IOperation operation, IOperation function, ThreadSymbols symbols)
    {
        var value = ThreadSymbols.Unwrap(operation);
        if (value is ILocalReferenceOperation local && ThreadSymbols.SingleInitializer(function, local.Local) is var (initializer, _)) value = initializer;
        if (value is not IAwaitOperation await) return false;
        var awaited = ThreadSymbols.Unwrap(await.Operation);
        if (awaited is IInvocationOperation { TargetMethod.Name: "ConfigureAwait", Instance: { } instance }) awaited = ThreadSymbols.Unwrap(instance);
        return awaited is IInvocationOperation { TargetMethod: { Name: "WhenAny", IsStatic: true } whenAny } && IsTaskType(whenAny.ContainingType, symbols);
    }

    /// <summary>True under a condition (if, ?:, &amp;&amp;) that reads IsCompleted, IsCompletedSuccessfully, IsFaulted, IsCanceled or Status,
    /// or that compares the waited local with the task an <c>await Task.WhenAny(...)</c> returned (<c>if (winner == t)</c>).</summary>
    static bool UnderCompletionCheck(IOperation operation, IOperation? function, ILocalSymbol? waited, ThreadSymbols symbols)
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
            if (condition is not null && waited is not null && function is not null && condition.DescendantsAndSelf().OfType<IBinaryOperation>()
                    .Any(b => b.OperatorKind == BinaryOperatorKind.Equals && (IsLocal(b.LeftOperand, waited) && IsWhenAnyResult(b.RightOperand, function, symbols) ||
                                                                              IsLocal(b.RightOperand, waited) && IsWhenAnyResult(b.LeftOperand, function, symbols))))
                return true;
        }
        return false;
    }
}
