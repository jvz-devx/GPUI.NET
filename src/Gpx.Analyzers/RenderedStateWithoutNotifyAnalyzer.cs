using System.Collections.Concurrent;

namespace Gpx.Analyzers;

using Bodies = ConcurrentDictionary<ISymbol, ImmutableArray<IOperation>>;

/// <summary>GPX2001: the first write in each handler or Context method with a path that
/// changes state read by Render but neither notifies that entity nor refreshes the window.</summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class RenderedStateWithoutNotifyAnalyzer() : GpxAnalyzer([GpxRules.RenderedStateWithoutNotify],
    OnCompilation(GpxSymbols.TryCreate, Register))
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

    // Each view can be checked at symbol end. Model reads and writes can live in different
    // types or files, so join those by member symbol at compilation end.
    static void Register(CompilationStartAnalysisContext start, GpxSymbols gpx)
    {
        if (gpx.IRender is null) return;
        var reads = new ConcurrentDictionary<ISymbol, byte>(SymbolEqualityComparer.Default);
        var candidates = new ConcurrentBag<Write>();
        start.RegisterSymbolStartAction(symbol =>
        {
            var type = (INamedTypeSymbol)symbol.Symbol;
            bool view = gpx.RendersItself(type);
            if (!view && !type.GetMembers().OfType<IMethodSymbol>().Any(m => OwnContext(m.Parameters, type, gpx) is not null)) return;
            var bodies = new Bodies(SymbolEqualityComparer.Default);
            symbol.RegisterOperationBlockAction(block =>
            {
                if (SymbolEqualityComparer.Default.Equals(block.OwningSymbol.ContainingType, type))
                    bodies.TryAdd(block.OwningSymbol, block.OperationBlocks);
            });
            symbol.RegisterSymbolEndAction(end =>
            {
                var helpers = new HashSet<ISymbol>(SymbolEqualityComparer.Default);
                var rendered = new HashSet<ISymbol>(SymbolEqualityComparer.Default);
                var local = new List<Write>();
                if (view) CollectReads(type, bodies, helpers, rendered, reads, gpx);
                foreach (var pair in bodies)
                {
                    if (pair.Key is IMethodSymbol { MethodKind: MethodKind.Constructor or MethodKind.StaticConstructor }) continue;
                    bool helper = helpers.Contains(pair.Key);
                    foreach (var operation in Operations(pair.Value))
                    {
                        // Inline Update callbacks run during Render too. Only deferred handlers
                        // registered here should notify, never code building the current frame.
                        if (helper && !Deferred(operation, CallbackTimingTable.Default)) continue;
                        if (Written(operation) is not IMemberReferenceOperation { Member.ContainingType: { } state } target) continue;
                        bool own = GpxSymbols.Is(state, type);
                        // Only cross the type boundary for writes through a leased model parameter.
                        if (!own && (target.Instance is not IParameterReferenceOperation || gpx.RendersItself(state))) continue;
                        if (StateMember(target, state) is not { } member || own && view && !rendered.Contains(member)) continue;
                        if (Owner(operation, pair.Key, NotifyFlow.Unwrap(target.Instance), state, gpx, CallbackTimingTable.Default) is not { } site) continue;
                        var write = new Write(operation, member, site.Body, site.Context, site.Function, pair.Key, state, bodies);
                        if (own && view) local.Add(write);
                        else candidates.Add(write);
                    }
                }
                Report(local, gpx, end.ReportDiagnostic);
            });
        }, SymbolKind.NamedType);

        start.RegisterCompilationEndAction(end =>
            Report(candidates.Where(w => reads.ContainsKey(w.Member)), gpx, end.ReportDiagnostic));
    }

    static void CollectReads(INamedTypeSymbol type, Bodies bodies, HashSet<ISymbol> helpers, HashSet<ISymbol> rendered,
        ConcurrentDictionary<ISymbol, byte> reads, GpxSymbols gpx)
    {
        var pending = new Stack<IMethodSymbol>(bodies.Keys.OfType<IMethodSymbol>().Where(m => gpx.RenderInterfaceMethod(m) is not null));
        while (pending.Count != 0)
        {
            var method = pending.Pop();
            if (!helpers.Add(method) || !bodies.TryGetValue(method, out var blocks)) continue;
            foreach (var operation in Operations(blocks))
            {
                if (Deferred(operation, CallbackTimingTable.Default)) continue;
                if (operation is IInvocationOperation call && (IsThis(call.Instance) || call.Instance is null) &&
                    GpxSymbols.Is(call.TargetMethod.ContainingType, type)) pending.Push(call.TargetMethod.OriginalDefinition);
                if (operation is not IMemberReferenceOperation reference || !IsRead(reference)) continue;
                if (IsThis(reference.Instance))
                {
                    if (reference is IPropertyReferenceOperation { Property.GetMethod: { } getter } && Mine(getter, type))
                        pending.Push(getter.OriginalDefinition);
                    if (StateMember(reference, type) is { } member) rendered.Add(member);
                }
                else if (reference.Member.ContainingType is { } model && !gpx.RendersItself(model) &&
                    ModelRead(reference.Instance, gpx) && StateMember(reference, model) is { } state)
                    reads.TryAdd(state, 0);
            }
        }
    }

    static bool ModelRead(IOperation? instance, GpxSymbols gpx)
    {
        var receiver = NotifyFlow.Unwrap(instance);
        if (receiver is ILocalReferenceOperation local) receiver = Statements.AliasOf(local);
        if (receiver is IInvocationOperation call) return GpxSymbols.Is(call.TargetMethod, gpx.Entity, "Read");
        return receiver is IParameterReferenceOperation { Parameter.Ordinal: 0 } parameter &&
            NotifyFlow.EnclosingFunction(parameter) is IAnonymousFunctionOperation lambda &&
            SymbolEqualityComparer.Default.Equals(parameter.Parameter.ContainingSymbol, lambda.Symbol) &&
            ExecutionContexts.OfFunction(lambda, CallbackTimingTable.Default).Method is { } method &&
            (GpxSymbols.Is(method, gpx.Entity, "Read") || GpxSymbols.Is(method, gpx.WeakEntity, "Read"));
    }

    sealed class Write(IOperation operation, ISymbol member, IOperation body, IParameterSymbol? context,
        ISymbol function, ISymbol owner, INamedTypeSymbol type, Bodies bodies)
    {
        public readonly IOperation Operation = operation;
        public readonly ISymbol Member = member;
        public readonly IOperation Body = body;
        public readonly IParameterSymbol? Context = context;
        public readonly ISymbol Function = function;
        public readonly ISymbol Owner = owner;
        public readonly INamedTypeSymbol Type = type;
        public readonly Bodies Bodies = bodies;
    }

    static void Report(IEnumerable<Write> writes, GpxSymbols gpx, Action<Diagnostic> report)
    {
        foreach (var group in writes.GroupBy(w => w.Body))
        {
            foreach (var site in group.OrderBy(w => w.Operation.Syntax.SpanStart))
            {
                var function = site.Function;
                var context = site.Context;
                var type = site.Type;
                if (Covered(site.Body, site.Operation, type, context, gpx, site.Bodies) ||
                    CallersNotify(function, type, site.Bodies, gpx)) continue;
                var properties = context is not null && Fixable(site.Body, function) ? ImmutableDictionary<string, string?>.Empty.Add(ContextProperty, context.Name)
                    .Add(RenameProperty, context.IsDiscard ? "true" : "false") : ImmutableDictionary<string, string?>.Empty;
                string where = function is IMethodSymbol { MethodKind: MethodKind.AnonymousFunction } ? $"The callback in '{site.Owner.Name}'" : $"'{function.Name}'";
                string fix = context is null
                    ? (WindowParameter(function, gpx) is { } window ? $"call {window}.Refresh() after the change, or register the listener with cx.Listener and call Notify() on its context"
                        : "register the callback with cx.Listener (or update the entity) and call Notify() on its context after the change")
                    : $"call {(context.IsDiscard ? "cx" : context.Name)}.Notify() after the change";
                report(Diagnostic.Create(GpxRules.RenderedStateWithoutNotify, site.Operation.Syntax.GetLocation(),
                    new[] { FunctionSyntax(site.Body).GetLocation() }, properties, where, site.Member.Name, type.Name, fix));
                break;
            }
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
            IPropertyReferenceOperation { Property: { IsStatic: false, IsIndexer: false } property } when NotifyFlow.IsAutoProperty(property) => property,
            _ => null,
        };
        member = member?.OriginalDefinition;
        return member is not null && SymbolEqualityComparer.Default.Equals(member.ContainingType, type.OriginalDefinition) ? member : null;
    }

    /// <summary>True unless the reference is only the target of a plain assignment.</summary>
    static bool IsRead(IOperation reference) =>
        reference.Parent is not ISimpleAssignmentOperation assignment || !ReferenceEquals(assignment.Target, reference);

    /// <summary>The member reference <paramref name="operation"/> writes: the target of an assignment, <c>++</c> or <c>??=</c>, the
    /// collection of an element store or of a mutating BCL collection call.</summary>
    static IOperation? Written(IOperation operation)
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
    static (IOperation Body, IParameterSymbol? Context, ISymbol Function)? Owner(IOperation write, ISymbol member, IOperation? instance, INamedTypeSymbol type, GpxSymbols gpx, CallbackTimingTable table)
    {
        switch (NotifyFlow.EnclosingFunction(write))
        {
            case null:
                if (member is not IMethodSymbol { IsStatic: false, MethodKind: MethodKind.Ordinary or MethodKind.ExplicitInterfaceImplementation } method ||
                    !IsThis(instance) || OwnContext(method.Parameters, type, gpx) is not { } methodContext)
                    return null;
                return Statements.MemberBody(write) is { } body ? (body, methodContext, method) : null;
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
    static string? WindowParameter(ISymbol function, GpxSymbols gpx) =>
        function is IMethodSymbol method && method.Parameters.FirstOrDefault(p => GpxSymbols.Is(p.Type, gpx.Window)) is { IsDiscard: false, Name: not "_" } window ? window.Name : null;

    static IParameterSymbol? OwnContext(ImmutableArray<IParameterSymbol> parameters, INamedTypeSymbol type, GpxSymbols gpx) =>
        parameters.FirstOrDefault(p => gpx.IsContext(p.Type) && SymbolEqualityComparer.Default.Equals(((INamedTypeSymbol)p.Type).TypeArguments[0], type));

    /// <summary>True for the callback of <c>cx.ObserveSelf</c> or <c>cx.Observe(cx.Entity, ...)</c>: it runs because the entity just
    /// notified, so the window is already dirty, and a notify there would loop (GPX2003).</summary>
    static bool SelfObserver(IAnonymousFunctionOperation lambda, GpxSymbols gpx)
    {
        IOperation? current = lambda.Parent;
        while (current is IDelegateCreationOperation or IConversionOperation or IParenthesizedOperation) current = current.Parent;
        if (current is not IArgumentOperation { Parent: IInvocationOperation call }) return false;
        var method = call.TargetMethod;
        if (GpxSymbols.Is(method, gpx.Context, "ObserveSelf")) return true;
        if (!GpxSymbols.Is(method, gpx.Context, "Observe") && !GpxSymbols.Is(method, gpx.Context, "ObserveIn")) return false;
        return NotifyFlow.Unwrap(NotifyFlow.Argument(call, 0)) is IPropertyReferenceOperation { Property.Name: "Entity" } owner &&
            gpx.IsContext(owner.Property.ContainingType) &&
            SymbolEqualityComparer.Default.Equals(NotifyFlow.Key(owner.Instance), NotifyFlow.Key(call.Instance));
    }

    static bool Covered(IOperation body, IOperation? write, INamedTypeSymbol type, IParameterSymbol? context,
        GpxSymbols gpx, Bodies bodies, int depth = 0, Dictionary<ISymbol, bool>? summaries = null)
    {
        var barriers = new List<IOperation>();
        foreach (var call in Statements.Direct(body).OfType<IInvocationOperation>())
        {
            if (ReferenceEquals(call, write)) continue;
            var method = call.TargetMethod;
            if (gpx.IsNotify(call, out var notified, out var entity))
            {
                if (context is not null)
                {
                    if (SymbolEqualityComparer.Default.Equals(Statements.EntitySymbol(notified ?? entity, gpx), context))
                        barriers.Add(call);
                }
                else if ((notified ?? entity)?.Type is INamedTypeSymbol { TypeArguments.Length: 1 } handle &&
                    SymbolEqualityComparer.Default.Equals(handle.TypeArguments[0], type)) barriers.Add(call);
                continue;
            }
            if (method.Name is "Refresh" or "RequestAnimationFrame" && gpx.IsWindow(method.ContainingType) ||
                method.Name is "Refresh" or "RefreshWindows" && GpxSymbols.Is(method.ContainingType, gpx.App) ||
                method.Name is "SetKitTheme" or "SetKitThemeOverride" && gpx.IsGpx(method) && method.ContainingType.Name == "KitThemeExtensions")
            {
                barriers.Add(call);
                continue;
            }
            if (depth >= 8 || method.IsAsync) continue;
            var parameter = OwnContext(method.OriginalDefinition.Parameters, type, gpx);
            if (parameter is not null && context is not null &&
                !SymbolEqualityComparer.Default.Equals(Statements.EntitySymbol(NotifyFlow.Argument(call, parameter.Ordinal), gpx), context)) continue;
            if (method.MethodKind != MethodKind.LocalFunction && !bodies.ContainsKey(method.OriginalDefinition)) continue;
            // A recursive cycle proves nothing. Cache completed summaries too: a fan-out of repeated
            // helper calls should not multiply the size of the walk at each level.
            summaries ??= new(SymbolEqualityComparer.Default);
            if (summaries.TryGetValue(method.OriginalDefinition, out bool known))
            {
                if (known) barriers.Add(call);
                continue;
            }
            summaries[method.OriginalDefinition] = false;
            bool covered;
            if (method.MethodKind == MethodKind.LocalFunction)
            {
                var local = Statements.Root(call).Descendants().OfType<ILocalFunctionOperation>()
                    .FirstOrDefault(f => SymbolEqualityComparer.Default.Equals(f.Symbol, method.OriginalDefinition));
                covered = local?.Body is { } inner && Covered(inner, null, type, parameter ?? context, gpx, bodies, depth + 1, summaries);
            }
            else covered = bodies[method.OriginalDefinition].Any(block => Covered(block, null, type, parameter, gpx, bodies, depth + 1, summaries));
            summaries[method.OriginalDefinition] = covered;
            if (covered) barriers.Add(call);
        }
        return UseAfter.Covered(body, write, barriers);
    }

    static bool IsThis(IOperation? instance) => instance is IInstanceReferenceOperation { ReferenceKind: InstanceReferenceKind.ContainingTypeInstance };

    /// <summary>True for a private method of T that T calls, where every call sits in a body that notifies T or refreshes (the call
    /// itself handing on the context does not count): <c>void Start(Context&lt;T&gt; cx) { _x = ...; }</c> called as
    /// <c>Start(cx); cx.Notify();</c>. One level: the callers' own callers are not followed.</summary>
    static bool CallersNotify(ISymbol function, INamedTypeSymbol type, Bodies bodies, GpxSymbols gpx)
    {
        if (function is not IMethodSymbol { DeclaredAccessibility: Accessibility.Private, MethodKind: MethodKind.Ordinary } method) return false;
        int calls = 0;
        foreach (var pair in bodies)
            foreach (var operation in Operations(pair.Value))
            {
                if (operation is not IInvocationOperation call || !SymbolEqualityComparer.Default.Equals(call.TargetMethod.OriginalDefinition, method.OriginalDefinition)) continue;
                calls++;
                var parameter = OwnContext(method.Parameters, type, gpx)!;
                var argument = Statements.EntitySymbol(NotifyFlow.Argument(call, parameter.Ordinal), gpx) as IParameterSymbol;
                if (CallerBody(call) is not { } body || !Covered(body, call, type, argument, gpx, bodies)) return false;
            }
        return calls > 0;
    }

    /// <summary>The body of the innermost lambda or member around <paramref name="operation"/>; null inside a local function.</summary>
    static IOperation? CallerBody(IOperation operation)
    {
        switch (NotifyFlow.EnclosingFunction(operation))
        {
            case IAnonymousFunctionOperation lambda: return lambda.Body;
            case null: return Statements.MemberBody(operation);
            default: return null;
        }
    }

    /// <summary>True when a statement appended to the body runs on every path: the function returns void and has no explicit
    /// return (yield, throw and goto included).</summary>
    static bool Fixable(IOperation body, ISymbol function) =>
        function is IMethodSymbol { ReturnsVoid: true, IsAsync: false } && !NotifyFlow.HasJump(body);

    /// <summary>The lambda or method declaration whose body <paramref name="body"/> is.</summary>
    static SyntaxNode FunctionSyntax(IOperation body)
    {
        var syntax = body.Syntax;
        return syntax.Parent ?? syntax;
    }
}
