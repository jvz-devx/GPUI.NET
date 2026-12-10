using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Operations;

namespace Gpx.Analyzers;

/// <summary>An entity lease held where an operation runs: the symbols that denote the leased entity (the receiver of the outer
/// <c>Update</c>, the leased <c>Context&lt;T&gt;</c> parameter, an aliased handle), plus the state and context the lease handed out.</summary>
internal sealed class Lease(ImmutableArray<ISymbol> keys, string holder, IOperation region, IParameterSymbol? state, bool stateIsThis, IParameterSymbol? context)
{
    /// <summary>Symbols that denote the leased entity: Context parameters stand for their own entity, handles for theirs.</summary>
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
/// leased. The walk outward keeps collecting through the Gpx callbacks that run synchronously (<see cref="IsInline"/>) and stops at
/// any other lambda: a deferred callback (listener, observer, Spawn), a non-Gpx delegate or a user method that might run anywhere.
/// A local function counts only when it is never converted to a delegate, and then only the leases held at every one of its call
/// sites.</para></summary>
internal static class Leases
{
    const int MaxDepth = 4;

    /// <summary>The leases held where <paramref name="operation"/> runs, innermost first.</summary>
    public static ImmutableArray<Lease> At(IOperation operation, BorrowSymbols symbols, CancellationToken cancellation) =>
        Collect(operation, symbols, 0, cancellation);

    static ImmutableArray<Lease> Collect(IOperation operation, BorrowSymbols symbols, int depth, CancellationToken cancellation)
    {
        var leases = ImmutableArray.CreateBuilder<Lease>();
        IOperation current = operation;
        while (current.Parent is { } parent)
        {
            current = parent;
            if (current is IAnonymousFunctionOperation function)
            {
                bool inline = Callback(function, symbols, leases);
                if (!inline) return leases.ToImmutable();
            }
            else if (current is ILocalFunctionOperation local)
            {
                leases.AddRange(LocalFunction(local, symbols, depth, cancellation));
                return leases.ToImmutable();
            }
        }
        if (MethodLease(operation, current, symbols, cancellation) is { } lease) leases.Add(lease);
        return leases.ToImmutable();
    }

    /// <summary>Adds the lease a Gpx callback holds (if any) and returns whether it runs inline, so the outer leases still hold.</summary>
    static bool Callback(IAnonymousFunctionOperation function, BorrowSymbols symbols, ImmutableArray<Lease>.Builder leases)
    {
        if (Binding(function) is not { } binding) return false;
        var (call, parameter) = binding;
        if (parameter.ContainingSymbol is not IMethodSymbol method || !symbols.InFamily(method)) return false;
        var keys = ImmutableArray.CreateBuilder<ISymbol>();
        IParameterSymbol? context = null, state = null;
        foreach (var p in function.Symbol.Parameters)
            if (symbols.ContextEntityType(p.Type) is { } entityType)
            {
                context = p;
                state = function.Symbol.Parameters.FirstOrDefault(s => SymbolEqualityComparer.Default.Equals(s.Type, entityType));
            }
        bool inline = IsInline(method, symbols, out bool leasesReceiver);
        if (context is not null) keys.Add(context);
        if (context is not null || leasesReceiver)
        {
            // The entity the call leases on top of the callback's own context: the receiver of Update, the entity argument of
            // ListenerFor, or the context a listener or observer was registered on.
            if (EntityOperand(call, method, symbols) is { } operand && Keys.Of(operand, symbols) is { } key && !keys.Contains(key, SymbolEqualityComparer.Default))
                keys.Add(key);
        }
        Expand(keys, function.SemanticModel, symbols);
        if (keys.Count > 0)
            leases.Add(new Lease(keys.ToImmutable(), $"the '{method.Name}' callback", function.Body, Usable(state), false, Usable(context)));
        return inline;
    }

    /// <summary>Adds what a Context parameter key stands for when that parameter belongs to an entity or window-handle Update callback:
    /// inside <c>counter.Update(app, (s, cx) =&gt; cx.ObserveSelf(...))</c> the observer leases cx's entity, which is <c>counter</c>.</summary>
    static void Expand(ImmutableArray<ISymbol>.Builder keys, SemanticModel? model, BorrowSymbols symbols)
    {
        for (int i = 0; i < keys.Count; i++)
        {
            if (keys[i] is not IParameterSymbol { ContainingSymbol: IMethodSymbol { MethodKind: MethodKind.AnonymousFunction } lambda } parameter ||
                symbols.ContextEntityType(parameter.Type) is null || lambda.DeclaringSyntaxReferences.FirstOrDefault()?.GetSyntax() is not { } syntax)
                continue;
            // The parameter's lambda encloses the callback (the context was captured from it), so it is in the same tree.
            if (model is null || syntax.SyntaxTree != model.SyntaxTree) continue;
            if (model.GetOperation(syntax) is not IAnonymousFunctionOperation function || Binding(function) is not { } binding ||
                binding.Parameter.ContainingSymbol is not IMethodSymbol method || !symbols.InFamily(method) || !IsInline(method, symbols, out bool leasesReceiver) || !leasesReceiver)
                continue;
            if (EntityOperand(binding.Call, method, symbols) is { } operand && Keys.Of(operand, symbols) is { } key && !keys.Contains(key, SymbolEqualityComparer.Default))
                keys.Add(key);
        }
    }

    /// <summary>The invocation and parameter a lambda is passed to, through conversions, casts, <c>?:</c> and <c>??</c>.</summary>
    internal static (IOperation Call, IParameterSymbol Parameter)? Binding(IAnonymousFunctionOperation function)
    {
        IOperation current = function;
        while (current.Parent is IDelegateCreationOperation or IConversionOperation or IConditionalOperation or ICoalesceOperation) current = current.Parent;
        return current.Parent is IArgumentOperation { Parameter: { } parameter, Parent: { } call } ? (call, parameter) : null;
    }

    /// <summary>True for the Gpx callbacks that run synchronously inside the call. <paramref name="leasesReceiver"/>: the call itself
    /// leases its receiver or entity argument (Update, TryUpdate) even when the callback has no Context parameter.</summary>
    internal static bool IsInline(IMethodSymbol method, BorrowSymbols symbols, out bool leasesReceiver)
    {
        leasesReceiver = false;
        var type = method.ContainingType.OriginalDefinition;
        string name = method.Name;
        if (Same(type, symbols.Entity) || Same(type, symbols.WeakEntity) || Same(type, symbols.WindowHandle))
        {
            leasesReceiver = name is "Update" or "TryUpdate";
            return name is "Update" or "TryUpdate" or "Read";
        }
        if (Same(type, symbols.App)) return name is "New" or "UpdateGlobal";
        if (Same(type, symbols.AnyWindowHandle)) return name is "Update";
        if (Same(type, symbols.Window)) return name is "UseState" or "UseKeyedState" or "ReplaceRoot" or "WithElementState" or "WithOptionalElementState" or "WithElementId";
        if (Same(type, symbols.TestAppContext)) return name is "Update" or "Read" or "New" or "AddWindowView";
        if (Same(type, symbols.VisualTestContext))
        {
            leasesReceiver = name is "Update" && method.TypeParameters.Length == 2;
            return name is "Update";
        }
        if (Same(type, symbols.UiSession)) return name is "OpenHeadless";
        return false;
    }

    /// <summary>The operand that names the entity a call leases: the receiver of an entity or window-handle Update, the entity argument of
    /// <c>Window.ListenerFor</c>/<c>HandlerFor</c>/<c>VisualTestContext.Update</c>, or the context a <c>Context&lt;T&gt;</c> method was called on.</summary>
    static IOperation? EntityOperand(IOperation call, IMethodSymbol method, BorrowSymbols symbols)
    {
        if (call is not IInvocationOperation invocation) return null;
        var type = method.ContainingType.OriginalDefinition;
        if (Same(type, symbols.Entity) || Same(type, symbols.WeakEntity) || Same(type, symbols.WindowHandle) || Same(type, symbols.Context))
            return invocation.Instance;
        foreach (var argument in invocation.Arguments)
            if (BorrowSymbols.Is(argument.Parameter?.Type, symbols.Entity)) return argument.Value;
        return null;
    }

    /// <summary>The leases a local function's body runs under: those held at every call site, or none when it is also used as a delegate.</summary>
    static ImmutableArray<Lease> LocalFunction(ILocalFunctionOperation local, BorrowSymbols symbols, int depth, CancellationToken cancellation)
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
            var site = Collect(call, symbols, depth + 1, cancellation);
            common = common is null ? site : common.Value.Where(l => site.Any(s => s.Keys.Any(k => l.Keys.Contains(k, SymbolEqualityComparer.Default)))).ToImmutableArray();
            if (common.Value.IsEmpty) return common.Value;
        }
        // Leases of call sites carry the call site's state and context, which are not in scope in the local function's body.
        return (common ?? ImmutableArray<Lease>.Empty).Select(l => new Lease(l.Keys, l.Holder, local.Body ?? (IOperation)local, null, false, null)).ToImmutableArray();
    }

    /// <summary>The lease a method body holds when the method implements or overrides a Gpx member that receives a <c>Context&lt;T&gt;</c>
    /// (<c>IRender&lt;T&gt;.Render</c>, <c>IEntityInputHandler&lt;T&gt;</c>): Gpx calls those only inside the entity's Update.</summary>
    static Lease? MethodLease(IOperation operation, IOperation root, BorrowSymbols symbols, CancellationToken cancellation)
    {
        if (root is not IMethodBodyBaseOperation || operation.SemanticModel?.GetDeclaredSymbol(root.Syntax, cancellation) is not IMethodSymbol method) return null;
        var context = method.Parameters.FirstOrDefault(p => symbols.ContextEntityType(p.Type) is not null);
        if (context is null || !ImplementsGpxMember(method, symbols)) return null;
        var entityType = symbols.ContextEntityType(context.Type);
        bool isThis = !method.IsStatic && SymbolEqualityComparer.Default.Equals(method.ContainingType, entityType);
        return new Lease(ImmutableArray.Create<ISymbol>(context), $"'{method.Name}'", root, null, isThis, Usable(context));
    }

    static bool ImplementsGpxMember(IMethodSymbol method, BorrowSymbols symbols)
    {
        for (var overridden = method.OverriddenMethod; overridden is not null; overridden = overridden.OverriddenMethod)
            if (symbols.InFamily(overridden)) return true;
        foreach (var explicitMember in method.ExplicitInterfaceImplementations)
            if (symbols.InFamily(explicitMember)) return true;
        foreach (var @interface in method.ContainingType.AllInterfaces)
        {
            if (!symbols.InFamily(@interface)) continue;
            foreach (var member in @interface.GetMembers(method.Name))
                if (SymbolEqualityComparer.Default.Equals(method.ContainingType.FindImplementationForInterfaceMember(member), method)) return true;
        }
        return false;
    }

    /// <summary>The outermost operation of the executable body that contains <paramref name="operation"/>.</summary>
    public static IOperation Root(IOperation operation)
    {
        while (operation.Parent is { } parent) operation = parent;
        return operation;
    }

    static IParameterSymbol? Usable(IParameterSymbol? parameter) => parameter is { Name: not ("_" or "") } && !parameter.IsDiscard ? parameter : null;

    static bool Same(ITypeSymbol? a, ITypeSymbol? b) => b is not null && SymbolEqualityComparer.Default.Equals(a, b);
}

/// <summary>The same-entity helper: maps an expression that denotes an entity to the symbol that stands for it.</summary>
internal static class Keys
{
    const int MaxAliasDepth = 4;

    /// <summary>The symbol that denotes the entity <paramref name="operation"/> evaluates to: a Context parameter for <c>c.Entity</c>,
    /// <c>c.WeakEntity</c> and <c>c.Entity.Downgrade()</c>; the handle for a parameter, field or <c>this</c>-property; for a local
    /// initialised once from such an expression and never assigned again, what it was initialised from. <c>h.RootView</c> stands for
    /// the window handle <c>h</c>. Null for anything else (calls, elements of collections, members of other objects).</summary>
    public static ISymbol? Of(IOperation? operation, BorrowSymbols symbols, int depth = 0)
    {
        operation = Unwrap(operation);
        switch (operation)
        {
            case IPropertyReferenceOperation { Property.Name: "Entity" or "WeakEntity" } property when BorrowSymbols.Is(property.Property.ContainingType, symbols.Context):
                return Of(property.Instance, symbols, depth);
            case IPropertyReferenceOperation { Property.Name: "RootView" } property when BorrowSymbols.Is(property.Property.ContainingType, symbols.WindowHandle):
                return Of(property.Instance, symbols, depth);
            case IInvocationOperation { TargetMethod.Name: "Downgrade" or "Upgrade", Arguments.Length: 0 } call
                when BorrowSymbols.Is(call.TargetMethod.ContainingType, symbols.Entity) || BorrowSymbols.Is(call.TargetMethod.ContainingType, symbols.WeakEntity):
                return Of(call.Instance, symbols, depth);
            case IConditionalAccessInstanceOperation instance:
                for (var parent = instance.Parent; parent is not null; parent = parent.Parent)
                    if (parent is IConditionalAccessOperation access) return Of(access.Operation, symbols, depth);
                return null;
            case IParameterReferenceOperation parameter:
                return parameter.Parameter;
            case ILocalReferenceOperation local:
                if (depth < MaxAliasDepth && AliasOf(local, symbols) is { } source && Of(source, symbols, depth + 1) is { } aliased) return aliased;
                return local.Local;
            case IFieldReferenceOperation field when field.Instance is null or IInstanceReferenceOperation:
                return field.Field;
            case IPropertyReferenceOperation property when property.Arguments.IsEmpty && property.Instance is null or IInstanceReferenceOperation:
                return property.Property;
            default:
                return null;
        }
    }

    /// <summary>Strips implicit and explicit conversions (and the null-forgiving operator, which has no operation).</summary>
    public static IOperation? Unwrap(IOperation? operation)
    {
        while (operation is IConversionOperation conversion) operation = conversion.Operand;
        return operation;
    }

    /// <summary>The initializer of a local that is declared with one and never written again, else null.</summary>
    static IOperation? AliasOf(ILocalReferenceOperation reference, BorrowSymbols symbols)
    {
        var local = reference.Local;
        if (local.IsRef || local.DeclaringSyntaxReferences.Length != 1) return null;
        var root = Leases.Root(reference);
        IOperation? initializer = null;
        foreach (var operation in root.Descendants())
        {
            if (operation is IVariableDeclaratorOperation declarator && SymbolEqualityComparer.Default.Equals(declarator.Symbol, local))
                initializer = declarator.Initializer?.Value;
            else if (operation is ILocalReferenceOperation other && SymbolEqualityComparer.Default.Equals(other.Local, local) && IsWrite(other))
                return null;
        }
        return initializer;
    }

    /// <summary>True when <paramref name="symbol"/> is assigned (or passed by ref or out) anywhere inside <paramref name="region"/>.</summary>
    public static bool IsWrittenIn(ISymbol symbol, IOperation region)
    {
        foreach (var operation in region.DescendantsAndSelf())
        {
            ISymbol? referenced = operation switch
            {
                ILocalReferenceOperation local => local.Local,
                IParameterReferenceOperation parameter => parameter.Parameter,
                IFieldReferenceOperation field => field.Field,
                IPropertyReferenceOperation property => property.Property,
                _ => null,
            };
            if (referenced is not null && SymbolEqualityComparer.Default.Equals(referenced, symbol) && IsWrite(operation)) return true;
        }
        return false;
    }

    static bool IsWrite(IOperation reference)
    {
        if (reference is ILocalReferenceOperation { IsDeclaration: true }) return true;
        IOperation current = reference;
        while (current.Parent is ITupleOperation or IConversionOperation) current = current.Parent;
        return current.Parent switch
        {
            IAssignmentOperation assignment => assignment.Target == current,
            IArgumentOperation argument => argument.Parameter?.RefKind is RefKind.Ref or RefKind.Out,
            IIncrementOrDecrementOperation => true,
            _ => false,
        };
    }
}
