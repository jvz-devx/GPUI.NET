using System.Collections.Concurrent;
using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Operations;

namespace Gpx.Analyzers;

/// <summary>GPX2001: a listener, update or <c>Context&lt;T&gt;</c> method of a view <c>T : IRender&lt;T&gt;</c> that changes state
/// <c>T.Render</c> reads and does not notify. Checked per view type, over the type's own code:
/// <list type="number">
/// <item>R(T): the fields and auto-properties of T that Render reads through <c>this</c>, directly or in a method or property
/// getter of T that Render calls (one level). Reads inside Render's deferred callbacks (listeners, observers, Spawn) do not
/// count: they don't decide what is drawn.</item>
/// <item>Writes to a member of R(T) through <c>this</c> or the callback's state parameter: assignment, compound assignment,
/// <c>++</c>/<c>--</c>, <c>??=</c>, an element store (<c>list[i] = x</c>), or a mutating call on a BCL collection
/// (<c>Add</c>, <c>Remove</c>, <c>Clear</c>, ...). Writes count in a lambda the timing table classifies as InlineLeased or
/// DeferredLeased that takes T and <c>Context&lt;T&gt;</c> (a listener, <c>Update</c>, <c>Observe</c>, ...), and directly in an
/// instance method of T that takes <c>Context&lt;T&gt;</c>. Writes through <c>this</c> also count in a Deferred lambda inside an
/// instance member of T that has no <c>Context&lt;T&gt;</c> (a raw element listener, <c>app.Defer</c>), without a code fix. Render, the helpers of step 1, constructors, local functions and
/// self-observers (<c>ObserveSelf</c>, <c>Observe(cx.Entity, ...)</c>, which run because T just notified) are skipped.</item>
/// <item>The body is silent when it notifies T (<c>Context&lt;T&gt;.Notify</c>, <c>Entity&lt;T&gt;.Notify</c>,
/// <c>App.Notify(id)</c>), refreshes (<c>Window.Refresh</c>, <c>RefreshPaint</c>, <c>RequestAnimationFrame</c>,
/// <c>App.RefreshWindows</c>/<c>Refresh</c>), or passes an App, Context or Window to any call, whose callee may notify.</item>
/// </list>
/// One diagnostic per body, at its first write.</summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class RenderedStateWithoutNotifyAnalyzer : DiagnosticAnalyzer
{
    /// <summary>Diagnostic property: the name of the <c>Context&lt;T&gt;</c> parameter the code fix notifies, present when the body
    /// can take an appended statement (void, no explicit return).</summary>
    public const string ContextProperty = "Context";

    /// <summary>Diagnostic property, with <see cref="ContextProperty"/>: "true" when that parameter is a discard the fix renames.</summary>
    public const string RenameProperty = "Rename";

    static readonly ImmutableHashSet<string> CollectionTypes = ImmutableHashSet.Create(
        "System.Collections.Generic.List`1", "System.Collections.Generic.Dictionary`2", "System.Collections.Generic.HashSet`1",
        "System.Collections.Generic.Queue`1", "System.Collections.Generic.Stack`1", "System.Collections.Generic.SortedSet`1",
        "System.Collections.Generic.SortedDictionary`2", "System.Collections.Generic.SortedList`2", "System.Collections.Generic.LinkedList`1",
        "System.Collections.Generic.ICollection`1", "System.Collections.Generic.IList`1", "System.Collections.Generic.IDictionary`2",
        "System.Collections.Generic.ISet`1", "System.Collections.ObjectModel.Collection`1", "System.Collections.ObjectModel.ObservableCollection`1");

    static readonly ImmutableHashSet<string> Mutators = ImmutableHashSet.Create(
        "Add", "AddRange", "Insert", "InsertRange", "Remove", "RemoveAt", "RemoveAll", "RemoveRange", "RemoveWhere", "Clear", "Sort",
        "Reverse", "Enqueue", "Dequeue", "TryDequeue", "Push", "Pop", "TryPop", "TryAdd", "AddFirst", "AddLast", "RemoveFirst",
        "RemoveLast", "Move", "UnionWith", "IntersectWith", "ExceptWith", "SymmetricExceptWith");

    /// <inheritdoc/>
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics { get; } = ImmutableArray.Create(GpxRules.RenderedStateWithoutNotify);

    /// <inheritdoc/>
    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterCompilationStartAction(start =>
        {
            if (NotifySymbols.TryCreate(start.Compilation) is not { Render: not null } gpx) return;
            var table = CallbackTimingTable.Default;
            start.RegisterSymbolStartAction(symbol =>
            {
                var type = (INamedTypeSymbol)symbol.Symbol;
                if (!IsView(type, gpx)) return;
                var blocks = new ConcurrentBag<(ISymbol Owner, ImmutableArray<IOperation> Blocks)>();
                symbol.RegisterOperationBlockAction(block =>
                {
                    if (SymbolEqualityComparer.Default.Equals(block.OwningSymbol.ContainingType, type)) blocks.Add((block.OwningSymbol, block.OperationBlocks));
                });
                symbol.RegisterSymbolEndAction(end => Analyze(end, type, blocks.ToArray(), gpx, table));
            }, SymbolKind.NamedType);
        });
    }

    /// <summary>True when <paramref name="type"/> implements <c>IRender&lt;type&gt;</c>.</summary>
    static bool IsView(INamedTypeSymbol type, NotifySymbols gpx) =>
        type.AllInterfaces.Any(i => NotifySymbols.IsType(i, gpx.Render) && SymbolEqualityComparer.Default.Equals(i.TypeArguments[0], type));

    static void Analyze(SymbolAnalysisContext end, INamedTypeSymbol type, (ISymbol Owner, ImmutableArray<IOperation> Blocks)[] blocks, NotifySymbols gpx, CallbackTimingTable table)
    {
        var bodies = new Dictionary<ISymbol, ImmutableArray<IOperation>>(SymbolEqualityComparer.Default);
        foreach (var (owner, operations) in blocks)
            if (!bodies.ContainsKey(owner)) bodies.Add(owner, operations);

        // Step 1: Render, the members of T it calls, and what they read.
        var renders = bodies.Keys.OfType<IMethodSymbol>().Where(m => gpx.RenderInterfaceMethod(m) is { } r &&
            SymbolEqualityComparer.Default.Equals(r.ContainingType.TypeArguments[0], type)).ToList();
        if (renders.Count == 0) return;
        var helpers = new HashSet<ISymbol>(renders, SymbolEqualityComparer.Default);
        foreach (var render in renders)
            foreach (var operation in Operations(bodies[render]))
            {
                if (Deferred(operation, table)) continue;
                if (operation is IInvocationOperation { Instance: null or IInstanceReferenceOperation { ReferenceKind: InstanceReferenceKind.ContainingTypeInstance } } call && Mine(call.TargetMethod, type))
                    helpers.Add(call.TargetMethod.OriginalDefinition);
                else if (operation is IPropertyReferenceOperation { Instance: IInstanceReferenceOperation { ReferenceKind: InstanceReferenceKind.ContainingTypeInstance }, Property.GetMethod: { } getter } && Mine(getter, type))
                    helpers.Add(getter.OriginalDefinition);
            }
        var rendered = new HashSet<ISymbol>(SymbolEqualityComparer.Default);
        foreach (var helper in helpers)
            if (bodies.TryGetValue(helper, out var operations))
                foreach (var operation in Operations(operations))
                    if (operation is IMemberReferenceOperation { Instance: IInstanceReferenceOperation { ReferenceKind: InstanceReferenceKind.ContainingTypeInstance } } && !Deferred(operation, table) &&
                        StateMember(operation, type) is { } member && IsRead(operation))
                        rendered.Add(member);
        if (rendered.Count == 0) return;

        // Step 2: writes in leased callbacks and Context<T> methods, grouped by the body they are in.
        var writes = new Dictionary<IOperation, (IOperation Write, ISymbol Member, IParameterSymbol? Context, ISymbol Function)>();
        foreach (var pair in bodies)
        {
            if (pair.Key is IMethodSymbol { MethodKind: MethodKind.Constructor or MethodKind.StaticConstructor }) continue;
            bool helper = helpers.Contains(pair.Key);
            foreach (var operation in Operations(pair.Value))
            {
                if (helper && NotifyFlow.EnclosingFunction(operation) is null) continue;
                if (Written(operation, type) is not { } target || StateMember(target, type) is not { } member || !rendered.Contains(member)) continue;
                var instance = NotifyFlow.Unwrap(target is IMemberReferenceOperation reference ? reference.Instance : null);
                if (Owner(operation, pair.Key, instance, type, gpx, table) is not { } owner) continue;
                if (!writes.TryGetValue(owner.Body, out var first) || operation.Syntax.SpanStart < first.Write.Syntax.SpanStart)
                    writes[owner.Body] = (operation, member, owner.Context, owner.Function);
            }
        }

        // Step 3: report bodies that neither notify, refresh nor hand on an App, Context or Window.
        foreach (var pair in writes)
        {
            var (write, member, context, function) = pair.Value;
            if (Silenced(pair.Key, type, gpx, null) || CallersNotify(function, type, bodies, gpx)) continue;
            var properties = context is not null && Fixable(pair.Key, function) ? ImmutableDictionary<string, string?>.Empty.Add(ContextProperty, context.Name)
                .Add(RenameProperty, context.IsDiscard ? "true" : "false") : ImmutableDictionary<string, string?>.Empty;
            string where = function is IMethodSymbol { MethodKind: MethodKind.AnonymousFunction } ? "This callback" : $"'{function.Name}'";
            string fix = context is null
                ? (WindowParameter(function, gpx) is { } window ? $"call {window}.Refresh() after the change, or register the listener with cx.Listener and call Notify() on its context"
                    : "register the callback with cx.Listener (or update the entity) and call Notify() on its context after the change")
                : $"call {(context.IsDiscard ? "cx" : context.Name)}.Notify() after the change";
            end.ReportDiagnostic(Diagnostic.Create(GpxRules.RenderedStateWithoutNotify, write.Syntax.GetLocation(),
                new[] { FunctionSyntax(pair.Key).GetLocation() }, properties, where, member.Name, type.Name, fix));
        }
    }

    static IEnumerable<IOperation> Operations(ImmutableArray<IOperation> blocks) => blocks.SelectMany(b => b.DescendantsAndSelf());

    static bool Mine(IMethodSymbol method, INamedTypeSymbol type) =>
        !method.IsStatic && SymbolEqualityComparer.Default.Equals(method.ContainingType?.OriginalDefinition, type.OriginalDefinition);

    /// <summary>True inside a lambda that runs after the enclosing body returns (a listener, observer, Spawn body).</summary>
    static bool Deferred(IOperation operation, CallbackTimingTable table)
    {
        for (var parent = operation.Parent; parent is not null; parent = parent.Parent)
            if (parent is IAnonymousFunctionOperation lambda &&
                ExecutionContexts.OfFunction(lambda, table).Timing is CallbackTiming.Deferred or CallbackTiming.DeferredLeased or CallbackTiming.SpawnBody or CallbackTiming.OffThread)
                return true;
        return false;
    }

    /// <summary>The instance field or auto-property of <paramref name="type"/> that a member reference names, or null.</summary>
    static ISymbol? StateMember(IOperation operation, INamedTypeSymbol type)
    {
        ISymbol? member = operation switch
        {
            IFieldReferenceOperation { Field: { IsStatic: false, IsConst: false } field } => field,
            IPropertyReferenceOperation { Property: { IsStatic: false, IsIndexer: false } property } when IsAutoProperty(property) => property,
            _ => null,
        };
        member = member?.OriginalDefinition;
        return member is not null && SymbolEqualityComparer.Default.Equals(member.ContainingType, type.OriginalDefinition) ? member : null;
    }

    static bool IsAutoProperty(IPropertySymbol property) =>
        property.ContainingType.GetMembers().OfType<IFieldSymbol>().Any(f => SymbolEqualityComparer.Default.Equals(f.AssociatedSymbol, property.OriginalDefinition));

    /// <summary>True unless the reference is only the target of a plain assignment.</summary>
    static bool IsRead(IOperation reference) =>
        reference.Parent is not ISimpleAssignmentOperation assignment || !ReferenceEquals(assignment.Target, reference);

    /// <summary>The member reference <paramref name="operation"/> writes: the target of an assignment, <c>++</c> or <c>??=</c>, the
    /// collection of an element store or of a mutating BCL collection call.</summary>
    static IOperation? Written(IOperation operation, INamedTypeSymbol type)
    {
        var target = operation switch
        {
            IAssignmentOperation assignment => assignment.Target,
            IIncrementOrDecrementOperation increment => increment.Target,
            IInvocationOperation call when Mutators.Contains(call.TargetMethod.Name) && IsCollection(call.TargetMethod.ContainingType) => call.Instance,
            _ => null,
        };
        target = NotifyFlow.Unwrap(target);
        return target switch
        {
            IArrayElementReferenceOperation element => NotifyFlow.Unwrap(element.ArrayReference),
            IPropertyReferenceOperation { Property.IsIndexer: true } indexer when IsCollection(indexer.Property.ContainingType) => NotifyFlow.Unwrap(indexer.Instance),
            _ => target,
        };
    }

    static bool IsCollection(INamedTypeSymbol? type)
    {
        for (var t = type; t is not null; t = t.BaseType)
            if (CollectionTypes.Contains(MetadataName(t.OriginalDefinition))) return true;
        return type?.AllInterfaces.Any(i => CollectionTypes.Contains(MetadataName(i.OriginalDefinition))) == true;
    }

    static string MetadataName(INamedTypeSymbol type) =>
        type.ContainingNamespace is { IsGlobalNamespace: false } ns ? ns.ToDisplayString() + "." + type.MetadataName : type.MetadataName;

    /// <summary>The body a write counts in, with the <c>Context&lt;T&gt;</c> parameter in scope and the function that owns it, or null
    /// when the write is not in a leased callback of T or a Context&lt;T&gt; method of T, or not through <c>this</c> or the callback's
    /// state parameter.</summary>
    static (IOperation Body, IParameterSymbol? Context, ISymbol Function)? Owner(IOperation write, ISymbol member, IOperation? instance, INamedTypeSymbol type, NotifySymbols gpx, CallbackTimingTable table)
    {
        switch (NotifyFlow.EnclosingFunction(write))
        {
            case null:
                if (member is not IMethodSymbol { IsStatic: false, MethodKind: MethodKind.Ordinary or MethodKind.ExplicitInterfaceImplementation } method ||
                    !IsThis(instance) || OwnContext(method.Parameters, type, gpx) is not { } methodContext)
                    return null;
                var root = write;
                while (root.Parent is not null) root = root.Parent;
                IOperation? body = root is IMethodBodyOperation bodyOperation ? (IOperation?)bodyOperation.BlockBody ?? bodyOperation.ExpressionBody : root;
                return body is null ? null : (body, methodContext, method);
            case IAnonymousFunctionOperation lambda:
                var timing = ExecutionContexts.OfFunction(lambda, table).Timing;
                // A raw element listener or deferred callback inside T, (e, w, app) => Count++: no Context<T> of its own, so it
                // can only notify through a captured context or refresh its window. Writes through this count; no code fix.
                if (timing == CallbackTiming.Deferred && member is IMethodSymbol { IsStatic: false } && IsThis(instance) && OwnContext(lambda.Symbol.Parameters, type, gpx) is null)
                    return (lambda.Body, null, lambda.Symbol);
                if (timing is not (CallbackTiming.InlineLeased or CallbackTiming.DeferredLeased)) return null;
                if (OwnContext(lambda.Symbol.Parameters, type, gpx) is not { } lambdaContext || SelfObserver(lambda, gpx)) return null;
                bool through = IsThis(instance) ||
                    instance is IParameterReferenceOperation { Parameter: var state } && SymbolEqualityComparer.Default.Equals(state.ContainingSymbol, lambda.Symbol) &&
                    SymbolEqualityComparer.Default.Equals(state.Type, type);
                return through ? (lambda.Body, lambdaContext, lambda.Symbol) : null;
            default:
                return null;
        }
    }

    /// <summary>The name of a callback's <c>Window</c> parameter, unless it is a discard.</summary>
    static string? WindowParameter(ISymbol function, NotifySymbols gpx) =>
        function is IMethodSymbol method && method.Parameters.FirstOrDefault(p => NotifySymbols.IsType(p.Type, gpx.Window)) is { IsDiscard: false, Name: not "_" } window ? window.Name : null;

    static IParameterSymbol? OwnContext(ImmutableArray<IParameterSymbol> parameters, INamedTypeSymbol type, NotifySymbols gpx) =>
        parameters.FirstOrDefault(p => gpx.IsContext(p.Type) && SymbolEqualityComparer.Default.Equals(((INamedTypeSymbol)p.Type).TypeArguments[0], type));

    /// <summary>True for the callback of <c>cx.ObserveSelf</c> or <c>cx.Observe(cx.Entity, ...)</c>: it runs because the entity just
    /// notified, so the window is already dirty, and a notify there would loop (GPX2003).</summary>
    static bool SelfObserver(IAnonymousFunctionOperation lambda, NotifySymbols gpx)
    {
        IOperation? current = lambda.Parent;
        while (current is IDelegateCreationOperation or IConversionOperation or IParenthesizedOperation) current = current.Parent;
        if (current is not IArgumentOperation { Parent: IInvocationOperation call }) return false;
        var method = call.TargetMethod;
        if (NotifySymbols.Is(method, gpx.Context, "ObserveSelf")) return true;
        if (!NotifySymbols.Is(method, gpx.Context, "Observe") && !NotifySymbols.Is(method, gpx.Context, "ObserveIn")) return false;
        return NotifyFlow.Unwrap(NotifyFlow.Argument(call, 0)) is IPropertyReferenceOperation { Property.Name: "Entity" } owner &&
            gpx.IsContext(owner.Property.ContainingType) &&
            SymbolEqualityComparer.Default.Equals(NotifyFlow.Key(owner.Instance), NotifyFlow.Key(call.Instance));
    }

    /// <summary>True when the body notifies T, refreshes a window, or passes an App, Context or Window on.</summary>
    static bool Silenced(IOperation body, INamedTypeSymbol type, NotifySymbols gpx, IOperation? except)
    {
        foreach (var operation in body.DescendantsAndSelf())
        {
            if (Nested(operation, body)) continue;
            if (operation is IInvocationOperation call)
            {
                if (gpx.IsNotify(call, out var context, out var entity))
                {
                    var notified = (context ?? entity)?.Type as INamedTypeSymbol;
                    if (notified is null || notified.TypeArguments.Length == 1 && SymbolEqualityComparer.Default.Equals(notified.TypeArguments[0], type)) return true;
                    continue;
                }
                var method = call.TargetMethod;
                if (method.Name is "Refresh" or "RefreshPaint" or "RequestAnimationFrame" && NotifySymbols.Is(method, gpx.Window, method.Name)) return true;
                if (method.Name is "Refresh" or "RefreshWindows" && NotifySymbols.Is(method, gpx.App, method.Name)) return true;
                if (!ReferenceEquals(call, except) && call.Arguments.Any(a => HandsOn(a.Value, gpx))) return true;
            }
            else if (operation is IObjectCreationOperation creation && creation.Arguments.Any(a => HandsOn(a.Value, gpx))) return true;
        }
        return false;
    }

    static bool IsThis(IOperation? instance) => instance is IInstanceReferenceOperation { ReferenceKind: InstanceReferenceKind.ContainingTypeInstance };

    /// <summary>True for a private method of T that T calls, where every call sits in a body that notifies T or refreshes (the call
    /// itself handing on the context does not count): <c>void Start(Context&lt;T&gt; cx) { _x = ...; }</c> called as
    /// <c>Start(cx); cx.Notify();</c>. One level: the callers' own callers are not followed.</summary>
    static bool CallersNotify(ISymbol function, INamedTypeSymbol type, Dictionary<ISymbol, ImmutableArray<IOperation>> bodies, NotifySymbols gpx)
    {
        if (function is not IMethodSymbol { DeclaredAccessibility: Accessibility.Private, MethodKind: MethodKind.Ordinary } method) return false;
        int calls = 0;
        foreach (var pair in bodies)
            foreach (var operation in Operations(pair.Value))
            {
                if (operation is not IInvocationOperation call || !SymbolEqualityComparer.Default.Equals(call.TargetMethod.OriginalDefinition, method.OriginalDefinition)) continue;
                calls++;
                if (CallerBody(call) is not { } body || !Silenced(body, type, gpx, call)) return false;
            }
        return calls > 0;
    }

    /// <summary>The body of the innermost lambda or member around <paramref name="operation"/>; null inside a local function.</summary>
    static IOperation? CallerBody(IOperation operation)
    {
        switch (NotifyFlow.EnclosingFunction(operation))
        {
            case IAnonymousFunctionOperation lambda: return lambda.Body;
            case null:
                var root = operation;
                while (root.Parent is not null) root = root.Parent;
                return root is IMethodBodyOperation body ? (IOperation?)body.BlockBody ?? body.ExpressionBody : root;
            default: return null;
        }
    }

    static bool HandsOn(IOperation value, NotifySymbols gpx)
    {
        var type = NotifyFlow.Unwrap(value)?.Type;
        return gpx.Gpx.IsApp(type) || NotifySymbols.IsType(type, gpx.Window);
    }

    /// <summary>True when a lambda lies between <paramref name="operation"/> and <paramref name="body"/>.</summary>
    static bool Nested(IOperation operation, IOperation body)
    {
        for (var parent = operation.Parent; parent is not null && !ReferenceEquals(parent, body); parent = parent.Parent)
            if (parent is IAnonymousFunctionOperation) return true;
        return false;
    }

    /// <summary>True when a statement appended to the body runs on every path: the function returns void and has no explicit
    /// return (yield, throw and goto included).</summary>
    static bool Fixable(IOperation body, ISymbol function)
    {
        if (function is not IMethodSymbol { ReturnsVoid: true, IsAsync: false }) return false;
        foreach (var operation in body.DescendantsAndSelf())
            if (!operation.IsImplicit && operation is IReturnOperation or IThrowOperation or IBranchOperation && SameFunction(operation, body))
                return false;
        return true;
    }

    static bool SameFunction(IOperation operation, IOperation body)
    {
        for (var parent = operation.Parent; parent is not null; parent = parent.Parent)
        {
            if (ReferenceEquals(parent, body)) return true;
            if (parent is IAnonymousFunctionOperation or ILocalFunctionOperation) return false;
        }
        return ReferenceEquals(operation, body);
    }

    /// <summary>The lambda or method declaration whose body <paramref name="body"/> is.</summary>
    static SyntaxNode FunctionSyntax(IOperation body)
    {
        var syntax = body.Syntax;
        return syntax.Parent ?? syntax;
    }
}
