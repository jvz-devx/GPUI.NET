using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Operations;

namespace Gpx.Analyzers;

/// <summary>An entity lease held where an operation runs: the symbols that denote the leased entity (the receiver of the outer
/// <c>Update</c>, the leased <c>Context&lt;T&gt;</c> parameter, an aliased handle), plus the state and context the lease handed out.</summary>
internal sealed class Lease(ImmutableArray<ISymbol> keys, string holder, IOperation region, IParameterSymbol? state, bool stateIsThis, IParameterSymbol? context)
{
    /// <summary>Symbols that denote the leased entity (<see cref="Statements.EntitySymbol"/>): Context parameters stand for their own
    /// entity, handles for theirs.</summary>
    public ImmutableArray<ISymbol> Keys { get; } = keys;

    /// <summary>Who holds the lease, for the message: "the 'Update' callback", "Render".</summary>
    public string Holder { get; } = holder;

    /// <summary>The callback body or method body the lease covers.</summary>
    public IOperation Region { get; } = region;

    /// <summary>The leased state as a parameter of the callback (the <c>s</c> of <c>(s, c) =&gt; ...</c>), when it has a usable name.</summary>
    public IParameterSymbol? State { get; } = state;

    /// <summary>True in Render of the view type itself: <c>this</c> is the leased state.</summary>
    public bool StateIsThis { get; } = stateIsThis;

    /// <summary>The leased <c>Context&lt;T&gt;</c> parameter, when it has a usable name.</summary>
    public IParameterSymbol? Context { get; } = context;
}

/// <summary>Which entities are leased where an operation runs, derived from how Gpx calls the enclosing callbacks.
/// <para>Gpx hands a <c>Context&lt;T&gt;</c> to a callback only while T's entity is leased: Update, the New builders, Render,
/// listeners, observers and subscriptions all run inside <c>Entity.Update</c> (src/Gpx/App/Context.cs, App.cs, Entity.cs), and the
/// unleased callbacks (Spawn, OnRelease, ObserveRelease, OnAppQuit) get an <c>App</c> instead. So a lambda bound to a Gpx callback
/// parameter that has a <c>Context&lt;T&gt;</c> parameter runs under that context's lease, and a method implementing a Gpx
/// interface member with a <c>Context&lt;T&gt;</c> parameter (<c>IRender&lt;T&gt;.Render</c>, <c>IEntityInputHandler</c>) does too.</para>
/// <para>Leases stack while callbacks run inline: inside <c>a.Update(cx, (s, c) =&gt; b.Update(c, ...))</c> both a and b are
/// leased. The walk outward follows <see cref="ExecutionContexts.Chain"/>: it keeps collecting through the callbacks the timing table
/// lists as inline and stops at any other lambda: a deferred callback (listener, observer, Spawn), a non-Gpx delegate or a user
/// method that might run anywhere. A local function counts only when it is never converted to a delegate, and then only the leases
/// held at every one of its call sites.</para></summary>
internal static class Leases
{
    const int MaxDepth = 4;

    /// <summary>The leases held where <paramref name="operation"/> runs, innermost first.</summary>
    public static ImmutableArray<Lease> At(IOperation operation, GpxSymbols gpx, CancellationToken cancellation) =>
        Collect(operation, gpx, 0, cancellation);

    /// <summary>Reads the leases along <see cref="ExecutionContexts.Chain"/>: every callback in it may add one, the chain stops at the
    /// first callback that does not run inline, and a local function or method body at its end adds theirs.</summary>
    static ImmutableArray<Lease> Collect(IOperation operation, GpxSymbols gpx, int depth, CancellationToken cancellation)
    {
        var leases = ImmutableArray.CreateBuilder<Lease>();
        foreach (var context in ExecutionContexts.Chain(operation, CallbackTimingTable.Default))
        {
            cancellation.ThrowIfCancellationRequested();
            switch (context.Function)
            {
                case IAnonymousFunctionOperation function:
                    if (Callback(function, context, gpx) is { } lease) leases.Add(lease);
                    break;
                case ILocalFunctionOperation local:
                    leases.AddRange(LocalFunction(local, gpx, depth, cancellation));
                    return leases.ToImmutable();
                default:
                    if (MethodLease(operation, Root(operation), gpx, cancellation) is { } method) leases.Add(method);
                    return leases.ToImmutable();
            }
        }
        return leases.ToImmutable();
    }

    /// <summary>The lease a callback holds, if any: its own <c>Context&lt;T&gt;</c> parameter, plus the entity the call leases on top of
    /// it (the receiver of Update, the entity argument of ListenerFor, the context a listener or observer was registered on).</summary>
    static Lease? Callback(IAnonymousFunctionOperation function, ExecutionContext timing, GpxSymbols gpx)
    {
        if (Binding(function) is not { } binding || binding.Parameter.ContainingSymbol is not IMethodSymbol method) return null;
        if (!timing.IsKnown && !gpx.IsGpx(method)) return null;
        IParameterSymbol? context = null, state = null;
        foreach (var p in function.Symbol.Parameters)
            if (gpx.ContextEntityType(p.Type) is { } entityType)
            {
                context = p;
                state = function.Symbol.Parameters.FirstOrDefault(s => SymbolEqualityComparer.Default.Equals(s.Type, entityType));
            }
        var keys = ImmutableArray.CreateBuilder<ISymbol>();
        if (context is not null) keys.Add(context);
        if ((context is not null || LeasesReceiver(method, timing.Timing, gpx)) &&
            EntityOperand(binding.Call, method, gpx) is { } operand && Statements.EntitySymbol(operand, gpx) is { } key &&
            !keys.Contains(key, SymbolEqualityComparer.Default))
            keys.Add(key);
        Expand(keys, function.SemanticModel, gpx);
        return keys.Count == 0 ? null : new Lease(keys.ToImmutable(), $"the '{method.Name}' callback", function.Body, Usable(state), false, Usable(context));
    }

    /// <summary>True when the call leases its receiver or entity argument even for a callback without a Context parameter: the
    /// <see cref="CallbackTiming.InlineLeased"/> callbacks of entity and window-handle calls (Update, TryUpdate), and
    /// <c>VisualTestContext.Update&lt;T, R&gt;(entity, ...)</c>, whose table line also covers the overloads that lease nothing.</summary>
    static bool LeasesReceiver(IMethodSymbol method, CallbackTiming timing, GpxSymbols gpx)
    {
        var type = method.ContainingType;
        if (GpxSymbols.Is(type, gpx.Entity) || GpxSymbols.Is(type, gpx.WeakEntity) || GpxSymbols.Is(type, gpx.WindowHandle))
            return timing == CallbackTiming.InlineLeased;
        return GpxSymbols.Is(type, gpx.VisualTestContext) && method.Name == "Update" && method.TypeParameters.Length == 2;
    }

    /// <summary>Adds what a Context parameter key stands for when that parameter belongs to an entity or window-handle Update callback:
    /// inside <c>counter.Update(app, (s, cx) =&gt; cx.ObserveSelf(...))</c> the observer leases cx's entity, which is <c>counter</c>.</summary>
    static void Expand(ImmutableArray<ISymbol>.Builder keys, SemanticModel? model, GpxSymbols gpx)
    {
        for (int i = 0; i < keys.Count; i++)
        {
            if (keys[i] is not IParameterSymbol { ContainingSymbol: IMethodSymbol { MethodKind: MethodKind.AnonymousFunction } lambda } parameter ||
                gpx.ContextEntityType(parameter.Type) is null || lambda.DeclaringSyntaxReferences.FirstOrDefault()?.GetSyntax() is not { } syntax)
                continue;
            // The parameter's lambda encloses the callback (the context was captured from it), so it is in the same tree.
            if (model is null || syntax.SyntaxTree != model.SyntaxTree) continue;
            if (model.GetOperation(syntax) is not IAnonymousFunctionOperation function || Binding(function) is not { } binding ||
                binding.Parameter.ContainingSymbol is not IMethodSymbol method ||
                !LeasesReceiver(method, ExecutionContexts.OfFunction(function, CallbackTimingTable.Default).Timing, gpx))
                continue;
            if (EntityOperand(binding.Call, method, gpx) is { } operand && Statements.EntitySymbol(operand, gpx) is { } key &&
                !keys.Contains(key, SymbolEqualityComparer.Default))
                keys.Add(key);
        }
    }

    /// <summary>The invocation and parameter a lambda is passed to, through conversions, casts, <c>?:</c> and <c>??</c>.</summary>
    static (IOperation Call, IParameterSymbol Parameter)? Binding(IAnonymousFunctionOperation function)
    {
        IOperation current = function;
        while (current.Parent is IDelegateCreationOperation or IConversionOperation or IConditionalOperation or ICoalesceOperation or IParenthesizedOperation)
            current = current.Parent;
        return current.Parent is IArgumentOperation { Parameter: { } parameter, Parent: { } call } ? (call, parameter) : null;
    }

    /// <summary>The operand that names the entity a call leases: the receiver of an entity or window-handle Update, the entity argument of
    /// <c>Window.ListenerFor</c>/<c>HandlerFor</c>/<c>VisualTestContext.Update</c>, or the context a <c>Context&lt;T&gt;</c> method was called on.</summary>
    static IOperation? EntityOperand(IOperation call, IMethodSymbol method, GpxSymbols gpx)
    {
        if (call is not IInvocationOperation invocation) return null;
        var type = method.ContainingType;
        if (GpxSymbols.Is(type, gpx.Entity) || GpxSymbols.Is(type, gpx.WeakEntity) || GpxSymbols.Is(type, gpx.WindowHandle) || gpx.IsContext(type))
            return invocation.Instance;
        foreach (var argument in invocation.Arguments)
            if (GpxSymbols.Is(argument.Parameter?.Type, gpx.Entity)) return argument.Value;
        return null;
    }

    /// <summary>The leases a local function's body runs under: those held at every call site, or none when it is also used as a delegate.</summary>
    static ImmutableArray<Lease> LocalFunction(ILocalFunctionOperation local, GpxSymbols gpx, int depth, CancellationToken cancellation)
    {
        if (depth >= MaxDepth) return ImmutableArray<Lease>.Empty;
        var root = Root(local);
        ImmutableArray<Lease>? common = null;
        foreach (var operation in root.Descendants())
        {
            cancellation.ThrowIfCancellationRequested();
            if (operation is IMethodReferenceOperation reference && SymbolEqualityComparer.Default.Equals(reference.Method.OriginalDefinition, local.Symbol))
                return ImmutableArray<Lease>.Empty;
            if (operation is not IInvocationOperation call || !SymbolEqualityComparer.Default.Equals(call.TargetMethod.OriginalDefinition, local.Symbol)) continue;
            var site = Collect(call, gpx, depth + 1, cancellation);
            common = common is null ? site : common.Value.Where(l => site.Any(s => s.Keys.Any(k => l.Keys.Contains(k, SymbolEqualityComparer.Default)))).ToImmutableArray();
            if (common.Value.IsEmpty) return common.Value;
        }
        // Leases of call sites carry the call site's state and context, which are not in scope in the local function's body.
        return (common ?? ImmutableArray<Lease>.Empty).Select(l => new Lease(l.Keys, l.Holder, local.Body ?? (IOperation)local, null, false, null)).ToImmutableArray();
    }

    /// <summary>The lease a method body holds when the method implements or overrides a Gpx member that receives a <c>Context&lt;T&gt;</c>
    /// (<c>IRender&lt;T&gt;.Render</c>, <c>IEntityInputHandler&lt;T&gt;</c>): Gpx calls those only inside the entity's Update.</summary>
    static Lease? MethodLease(IOperation operation, IOperation root, GpxSymbols gpx, CancellationToken cancellation)
    {
        if (root is not IMethodBodyBaseOperation || operation.SemanticModel?.GetDeclaredSymbol(root.Syntax, cancellation) is not IMethodSymbol method) return null;
        var context = method.Parameters.FirstOrDefault(p => gpx.ContextEntityType(p.Type) is not null);
        if (context is null || !ImplementsGpxMember(method, gpx)) return null;
        var entityType = gpx.ContextEntityType(context.Type);
        bool isThis = !method.IsStatic && SymbolEqualityComparer.Default.Equals(method.ContainingType, entityType);
        return new Lease(ImmutableArray.Create<ISymbol>(context), $"'{method.Name}'", root, null, isThis, Usable(context));
    }

    /// <summary>True when the lease is on the view the code is written in: Render (or another Gpx member) of the view type itself,
    /// or a callback whose keys include that method's context (a listener registered on it). A field that holds the view's own
    /// handle (<see cref="Statements.IsOwnHandle"/>) names the leased entity there.</summary>
    public static bool LeasesOwnView(Lease lease, GpxSymbols gpx) =>
        lease.StateIsThis || lease.Keys.Any(key =>
            key is IParameterSymbol { ContainingSymbol: IMethodSymbol { IsStatic: false, MethodKind: MethodKind.Ordinary or MethodKind.ExplicitInterfaceImplementation } method } parameter &&
            SymbolEqualityComparer.Default.Equals(gpx.ContextEntityType(parameter.Type), method.ContainingType) && ImplementsGpxMember(method, gpx));

    static bool ImplementsGpxMember(IMethodSymbol method, GpxSymbols gpx)
    {
        for (var overridden = method.OverriddenMethod; overridden is not null; overridden = overridden.OverriddenMethod)
            if (gpx.IsGpx(overridden)) return true;
        foreach (var explicitMember in method.ExplicitInterfaceImplementations)
            if (gpx.IsGpx(explicitMember)) return true;
        foreach (var @interface in method.ContainingType.AllInterfaces)
        {
            if (!gpx.IsGpx(@interface)) continue;
            foreach (var member in @interface.GetMembers(method.Name))
                if (SymbolEqualityComparer.Default.Equals(method.ContainingType.FindImplementationForInterfaceMember(member), method)) return true;
        }
        return false;
    }

    /// <summary>The outermost operation of the executable body that contains <paramref name="operation"/>.</summary>
    static IOperation Root(IOperation operation)
    {
        while (operation.Parent is { } parent) operation = parent;
        return operation;
    }

    static IParameterSymbol? Usable(IParameterSymbol? parameter) => parameter is { Name: not ("_" or "") } && !parameter.IsDiscard ? parameter : null;
}
