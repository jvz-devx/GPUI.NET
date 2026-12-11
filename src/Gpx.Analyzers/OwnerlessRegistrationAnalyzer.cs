using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Operations;

namespace Gpx.Analyzers;

/// <summary>GPX5001: an app-wide registration with no owner, made from an entity, whose callback reaches into the entity, so the
/// callback keeps running against the entity after it is released.
/// <list type="bullet">
/// <item><c>ObserveGlobal</c>, <c>ObserveTheme</c>, <c>ObserveNew</c>, <c>ObserveAppearance</c>, <c>ObserveKeyboardLayout</c>,
/// <c>OnThermalStateChange</c>, <c>OnPowerModeChange</c> and <c>ObserveSystemWindowTabs</c> on the root <c>App</c>. Called on a
/// <c>Context&lt;T&gt;</c> they are owned by the entity and end when it is released (the runtime passes <c>OwnerSlot</c>, since 581a689),
/// so that receiver is silent.</item>
/// <item><c>SystemWindowTabController.Observe</c> (<c>cx.SystemWindowTabs.Observe</c>), on any receiver: the controller does not know
/// which entity reached it. Its owned form is <c>cx.ObserveSystemWindowTabs</c>.</item>
/// <item><c>App.OnAction</c> and <c>AddGlobalActionListener</c>, on any receiver: they are permanent.</item>
/// </list>
/// <para>Reported when (a) the receiver is a <c>Context&lt;T&gt;</c> (action listeners only), or the receiver is the tab controller
/// read from a <c>Context&lt;T&gt;</c> (<c>cx.SystemWindowTabs</c>), or the call sits in an instance member of a
/// type T that implements <c>IRender&lt;T&gt;</c> or takes a <c>Context&lt;T&gt;</c> parameter; (b) the callback uses <c>this</c> (fields,
/// methods, an instance method group) or a captured <c>Context&lt;T&gt;</c>; and (c) for a Subscription, the result is dropped:
/// discarded, a statement of its own, or <c>.Detach()</c>ed. A Subscription stored in a variable, field or collection stays silent
/// (the owner may dispose it).</para></summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class OwnerlessRegistrationAnalyzer : DiagnosticAnalyzer
{
    /// <summary>Diagnostic property: the name of the member's own <c>Context&lt;T&gt;</c> parameter, which the code fix makes the
    /// receiver. Set only when the call is directly in the member body, where that name cannot be shadowed by a lambda parameter.</summary>
    public const string ContextProperty = "Context";

    /// <summary>Diagnostic property: the context method the code fix calls instead, when the call is not a context method itself
    /// (<c>SystemWindowTabs.Observe</c> becomes <c>cx.ObserveSystemWindowTabs</c>). Absent when the fix only swaps the receiver.</summary>
    public const string MethodProperty = "Method";

    static readonly ImmutableHashSet<string> SubscriptionNames = ImmutableHashSet.Create(
        "ObserveGlobal", "ObserveNew", "ObserveAppearance", "ObserveKeyboardLayout", "OnThermalStateChange", "OnPowerModeChange",
        "ObserveSystemWindowTabs");

    /// <inheritdoc/>
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics { get; } = ImmutableArray.Create(GpxRules.OwnerlessRegistration);

    /// <inheritdoc/>
    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterCompilationStartAction(start =>
        {
            if (NotifySymbols.TryCreate(start.Compilation) is not { } gpx) return;
            start.RegisterOperationAction(operation => Analyze(operation, gpx), OperationKind.Invocation);
        });
    }

    static void Analyze(OperationAnalysisContext context, NotifySymbols gpx)
    {
        var invocation = (IInvocationOperation)context.Operation;
        var method = invocation.TargetMethod;
        bool subscription, tabs = false;
        if (SubscriptionNames.Contains(method.Name) && NotifySymbols.Is(method, gpx.App, method.Name)) subscription = true;
        else if (method.Name == "ObserveTheme" && NotifySymbols.Is(method, gpx.ThemeExtensions, method.Name)) subscription = true;
        else if (method.Name is "OnAction" or "AddGlobalActionListener" && NotifySymbols.Is(method, gpx.App, method.Name)) subscription = false;
        else if (NotifySymbols.Is(method, gpx.SystemWindowTabController, "Observe")) subscription = tabs = true;
        else return;
        if (gpx.Gpx.IsObsoleteError(method)) return;

        var receiver = NotifyFlow.Unwrap(NotifyFlow.Receiver(invocation));
        // Through a Context<T> (also behind a cast to App: OwnerSlot is virtual) the entity owns the subscription. The tab controller
        // has no owner on any receiver; read from a Context<T> it marks the call as made from that entity.
        if (subscription && !tabs && gpx.IsContext(receiver?.Type)) return;
        bool fromContext = tabs
            ? receiver is IPropertyReferenceOperation { Property.Name: "SystemWindowTabs" } read && gpx.IsContext(NotifyFlow.Unwrap(read.Instance)?.Type)
            : gpx.IsContext(receiver?.Type);
        var member = Member(context.ContainingSymbol);
        if (!fromContext && !IsEntityMember(member, gpx)) return;
        var callback = invocation.Arguments.LastOrDefault()?.Value is { } last ? NotifyFlow.Unwrap(last) : null;
        if (callback is not IDelegateCreationOperation creation || !ReachesEntity(creation.Target, gpx)) return;
        if (subscription && !Dropped(invocation)) return;

        string? fix = subscription && NotifyFlow.EnclosingFunction(invocation) is null && member is IMethodSymbol owner &&
            OwnContext(owner, gpx) is { IsDiscard: false } own && own.Name != "_" ? own.Name : null;
        string what = tabs
            ? "the tab controller's observers have no owner and its Subscription is dropped: nothing ends it, so the callback keeps running after the entity is released"
            : subscription
            ? "it is registered on an App rather than the entity's Context<T> and its Subscription is dropped: on the root App nothing ends it, so the callback keeps running after the entity is released"
            : "action listeners are permanent: nothing removes them, so the callback keeps running after the entity is released";
        string name = tabs ? "ObserveSystemWindowTabs" : method.Name;
        string how = subscription ? $"register it through the entity's context (cx.{name}(...)), which ends it when the entity is released"
            : "use the element-level .OnAction(cx.Listener<A>(...)), which lives as long as the element is rendered";
        var properties = fix is null ? null : ImmutableDictionary<string, string?>.Empty.Add(ContextProperty, fix);
        if (properties is not null && tabs) properties = properties.Add(MethodProperty, name);
        context.ReportDiagnostic(Diagnostic.Create(GpxRules.OwnerlessRegistration, invocation.Syntax.GetLocation(), properties,
            tabs ? "SystemWindowTabs.Observe" : method.Name, what, how));
    }

    /// <summary>The member (method, constructor, accessor) that contains the code, outside lambdas and local functions.</summary>
    static ISymbol? Member(ISymbol? symbol)
    {
        while (symbol is IMethodSymbol { MethodKind: MethodKind.AnonymousFunction or MethodKind.LocalFunction }) symbol = symbol.ContainingSymbol;
        return symbol;
    }

    /// <summary>An instance member of a type T that implements <c>IRender&lt;T&gt;</c> or takes a <c>Context&lt;T&gt;</c> parameter.</summary>
    static bool IsEntityMember(ISymbol? member, NotifySymbols gpx)
    {
        if (member is not IMethodSymbol { IsStatic: false } method || method.ContainingType is not { } type) return false;
        if (OwnContext(method, gpx) is not null) return true;
        foreach (var candidate in type.AllInterfaces)
            if (NotifySymbols.IsType(candidate, gpx.Render) && SymbolEqualityComparer.Default.Equals(candidate.TypeArguments[0], type)) return true;
        return false;
    }

    static IParameterSymbol? OwnContext(IMethodSymbol method, NotifySymbols gpx)
    {
        foreach (var parameter in method.Parameters)
            if (gpx.IsContext(parameter.Type) && SymbolEqualityComparer.Default.Equals(((INamedTypeSymbol)parameter.Type).TypeArguments[0], method.ContainingType))
                return parameter;
        return null;
    }

    /// <summary>True when the callback uses <c>this</c> (an instance method group counts) or a <c>Context&lt;T&gt;</c> declared outside it.</summary>
    static bool ReachesEntity(IOperation target, NotifySymbols gpx)
    {
        if (target is IMethodReferenceOperation reference) return reference.Instance is IInstanceReferenceOperation;
        if (target is not IAnonymousFunctionOperation lambda) return false;
        foreach (var operation in lambda.Body.Descendants())
        {
            if (operation is IInstanceReferenceOperation) return true;
            var symbol = operation switch
            {
                IParameterReferenceOperation parameter => (ISymbol)parameter.Parameter,
                ILocalReferenceOperation local => local.Local,
                _ => null,
            };
            if (symbol is not null && gpx.IsContext(operation.Type) && !Declares(lambda, symbol)) return true;
        }
        return false;
    }

    /// <summary>True when the symbol is a parameter or local of the lambda or of a function nested in it.</summary>
    static bool Declares(IAnonymousFunctionOperation lambda, ISymbol symbol)
    {
        for (var container = symbol.ContainingSymbol; container is not null; container = container.ContainingSymbol)
        {
            if (SymbolEqualityComparer.Default.Equals(container, lambda.Symbol)) return true;
            if (container is not IMethodSymbol { MethodKind: MethodKind.AnonymousFunction or MethodKind.LocalFunction }) return false;
        }
        return false;
    }

    /// <summary>True when the returned Subscription is a statement of its own, discarded with <c>_ =</c>, or detached.</summary>
    static bool Dropped(IInvocationOperation invocation) => invocation.Parent switch
    {
        IExpressionStatementOperation => true,
        ISimpleAssignmentOperation { Target: IDiscardOperation } => true,
        IInvocationOperation { TargetMethod.Name: "Detach" } detach when ReferenceEquals(detach.Instance, invocation) => true,
        _ => false,
    };
}
