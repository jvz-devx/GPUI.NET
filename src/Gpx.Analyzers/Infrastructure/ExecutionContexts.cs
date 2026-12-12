namespace Gpx.Analyzers;

/// <summary>Where an operation runs: the <see cref="CallbackTiming"/> of its innermost function, and what decided it.</summary>
internal readonly struct ExecutionContext
{
    public ExecutionContext(CallbackTiming timing, IOperation? function, IParameterSymbol? parameter, IMethodSymbol? method)
    {
        Timing = timing;
        Function = function;
        Parameter = parameter;
        Method = method;
    }

    /// <summary>The timing; <see cref="CallbackTiming.Unknown"/> when nothing proves one.</summary>
    public CallbackTiming Timing { get; }

    /// <summary>The innermost lambda, anonymous method or local function around the operation (the IAnonymousFunctionOperation or
    /// ILocalFunctionOperation), or null when the operation is directly in a method body.</summary>
    public IOperation? Function { get; }

    /// <summary>The callback parameter the function was passed for, when a table entry for it decided the timing.</summary>
    public IParameterSymbol? Parameter { get; }

    /// <summary>The method whose body decided the timing (a Render or Element override), or that the callback was passed to.</summary>
    public IMethodSymbol? Method { get; }

    public bool IsKnown => Timing != CallbackTiming.Unknown;

    public override string ToString() => $"{Timing}{(Parameter is null ? "" : $" via {Parameter.ContainingSymbol.Name}({Parameter.Name})")}";
}

/// <summary>The execution-context classifier (RULE-CATALOG "ExecutionContext classifier"). It answers "when does this code run" for an
/// operation, from the callback-timing table only:
/// <list type="bullet">
/// <item>Inside a lambda or anonymous method: the timing of the parameter it is passed to (through conversions, casts, <c>?:</c> and
/// <c>??</c>), or of the property or event it is assigned to. A lambda stored in a local or passed to a non-table method is
/// <see cref="CallbackTiming.Unknown"/>: it could run anywhere.</item>
/// <item>Inside a local function: the common timing of every place that calls it or uses it as a method group, when they all agree;
/// else Unknown.</item>
/// <item>Directly in a method body: the <c>&lt;body&gt;</c> timing of the member it overrides or implements (Render, Element.Paint, ...);
/// else Unknown.</item>
/// </list>
/// The innermost function decides: a listener lambda inside Render is Deferred, not FrameLayout. Rules fire only on a known context
/// (catalog ground rule 2), so Unknown means silence.</summary>
internal static class ExecutionContexts
{
    /// <summary>True when <paramref name="operation"/> is directly in the body of a method that runs on every frame's layout (Render or
    /// an <c>Element.RequestLayout</c> override), not in a lambda or local function, and not under a branch or loop.</summary>
    public static bool IsUnconditionalInRender(IOperation operation)
    {
        var context = Classify(operation, CallbackTimingTable.Default);
        return context is { Function: null, Timing: CallbackTiming.FrameLayout } && Statements.IsUnconditional(operation);
    }

    /// <summary>The context of <paramref name="operation"/>.</summary>
    public static ExecutionContext Classify(IOperation operation, CallbackTimingTable table) => Classify(operation, table, depth: 0);

    /// <summary>The contexts from the innermost outward, through inline callbacks: while a context is
    /// <see cref="CallbackTiming.InlineLeased"/> or <see cref="CallbackTiming.InlineUnleased"/>, the next one is the context of the call
    /// that runs it (an <c>Update</c> lambda inside Render yields InlineLeased, then FrameLayout). The last element is the first
    /// context that is not inline (Unknown when the chain ends in a plain method). Rules that care about the phase or thread use the
    /// last element; borrow rules read the leases along the chain.</summary>
    public static IEnumerable<ExecutionContext> Chain(IOperation operation, CallbackTimingTable table)
    {
        var context = Classify(operation, table);
        for (int i = 0; i < 16; i++)
        {
            yield return context;
            if (context.Timing is not (CallbackTiming.InlineLeased or CallbackTiming.InlineUnleased) || context.Function is not IAnonymousFunctionOperation function)
                yield break;
            // The call that receives the lambda: classify it where it stands.
            IOperation? call = function.Parent;
            while (call is not null and not IInvocationOperation and not IObjectCreationOperation) call = call.Parent;
            if (call is null) yield break;
            context = Classify(call, table);
        }
    }

    /// <summary>The first context that is not an inline callback (the last of <see cref="Chain"/>).</summary>
    public static ExecutionContext Effective(IOperation operation, CallbackTimingTable table) => Chain(operation, table).Last();

    static ExecutionContext Classify(IOperation operation, CallbackTimingTable table, int depth)
    {
        // A lambda or local function itself is created where it stands, so the walk starts at the operation and skips it.
        for (var current = operation; current is not null; current = current.Parent)
        {
            if (!ReferenceEquals(current, operation))
            {
                if (current is IAnonymousFunctionOperation function) return OfFunction(function, table);
                if (current is ILocalFunctionOperation local) return OfLocalFunction(local, table, depth);
            }
            if (current.Parent is null)
            {
                var method = OwningMethod(current);
                var timing = method is null ? null : table.ForBody(method);
                return new ExecutionContext(timing ?? CallbackTiming.Unknown, null, null, method);
            }
        }
        return default;
    }

    /// <summary>The timing of the callback a lambda becomes.</summary>
    public static ExecutionContext OfFunction(IAnonymousFunctionOperation function, CallbackTimingTable table)
    {
        IOperation current = function;
        if (current.Parent is IDelegateCreationOperation creation) current = creation;
        return OfDelegate(current, function, table);
    }

    /// <summary>What a delegate value (a lambda's delegate creation, or a method group's) is passed to or assigned to.</summary>
    static ExecutionContext OfDelegate(IOperation value, IOperation function, CallbackTimingTable table)
    {
        var current = value;
        while (current.Parent is IConversionOperation or IConditionalOperation or IParenthesizedOperation ||
               current.Parent is ICoalesceOperation coalesce && !ReferenceEquals(coalesce.Value, current))
            current = current.Parent;
        IParameterSymbol? parameter = current.Parent switch
        {
            IArgumentOperation { Parameter: { } p } => p,
            ISimpleAssignmentOperation assignment when ReferenceEquals(assignment.Value, current) => assignment.Target switch
            {
                IPropertyReferenceOperation { Property.SetMethod: { } setter } => setter.Parameters.FirstOrDefault(),
                _ => null,
            },
            IEventAssignmentOperation { Adds: true, EventReference: IEventReferenceOperation { Event.AddMethod: { } adder } } => adder.Parameters.FirstOrDefault(),
            _ => null,
        };
        if (parameter is null) return new ExecutionContext(CallbackTiming.Unknown, function, null, null);
        var timing = table.ForParameter(parameter) ?? CallbackTiming.Unknown;
        return new ExecutionContext(timing, function, timing == CallbackTiming.Unknown ? null : parameter, parameter.ContainingSymbol as IMethodSymbol);
    }

    static ExecutionContext OfLocalFunction(ILocalFunctionOperation local, CallbackTimingTable table, int depth)
    {
        var unknown = new ExecutionContext(CallbackTiming.Unknown, local, null, null);
        if (depth > 4) return unknown;
        // Every use of the local function in the enclosing body: calls run in the caller's context, method groups in the context of
        // the delegate they become.
        var root = local.Parent;
        while (root?.Parent is not null) root = root.Parent;
        ExecutionContext? common = null;
        foreach (var use in root?.Descendants() ?? Enumerable.Empty<IOperation>())
        {
            ExecutionContext context;
            if (IsInside(use, local)) continue;
            if (use is IInvocationOperation call && SymbolEqualityComparer.Default.Equals(call.TargetMethod.OriginalDefinition, local.Symbol))
                context = Classify(call, table, depth + 1);
            else if (use is IMethodReferenceOperation reference && SymbolEqualityComparer.Default.Equals(reference.Method.OriginalDefinition, local.Symbol))
                context = reference.Parent is IDelegateCreationOperation creation ? OfDelegate(creation, local, table) : unknown;
            else continue;
            if (!context.IsKnown || common is { } c && c.Timing != context.Timing) return unknown;
            common = context;
        }
        return common is { } found ? new ExecutionContext(found.Timing, local, found.Parameter, found.Method) : unknown;
    }

    static bool IsInside(IOperation operation, IOperation ancestor)
    {
        for (var current = operation.Parent; current is not null; current = current.Parent)
            if (ReferenceEquals(current, ancestor)) return true;
        return false;
    }

    static IMethodSymbol? OwningMethod(IOperation root) => root switch
    {
        IMethodBodyOperation or IConstructorBodyOperation or IBlockOperation => root.SemanticModel?.GetDeclaredSymbol(root.Syntax) as IMethodSymbol
            ?? root.SemanticModel?.GetDeclaredSymbol(root.Syntax.Parent!) as IMethodSymbol,
        _ => root.Syntax.Parent is { } parent ? root.SemanticModel?.GetDeclaredSymbol(parent) as IMethodSymbol : null,
    };
}
