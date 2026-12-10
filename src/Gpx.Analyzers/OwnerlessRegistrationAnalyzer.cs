using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Operations;

namespace Gpx.Analyzers;

/// <summary>GPX5001: an app-wide registration with no owner, made from an entity, whose callback reaches into the entity. These
/// registrations are not cancelled when the entity is released, so the callback keeps running against a released view:
/// <c>ObserveGlobal</c>, <c>ObserveTheme</c>, <c>ObserveNew</c>, <c>App.ObserveAppearance</c>, <c>ObserveKeyboardLayout</c>,
/// <c>OnThermalStateChange</c>, <c>OnPowerModeChange</c> (they return a Subscription), and <c>App.OnAction</c> and
/// <c>AddGlobalActionListener</c> (permanent; nothing can remove them).
/// <para>Reported when (a) the receiver is a <c>Context&lt;T&gt;</c>, or the call sits in an instance member of a type T that implements
/// <c>IRender&lt;T&gt;</c> or takes a <c>Context&lt;T&gt;</c> parameter; (b) the callback uses <c>this</c> (fields, methods, an instance
/// method group) or a captured <c>Context&lt;T&gt;</c>; and (c) for a Subscription, the result is dropped: discarded, a statement of
/// its own, or <c>.Detach()</c>ed. A Subscription stored in a variable, field or collection stays silent (the owner may dispose it).</para></summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class OwnerlessRegistrationAnalyzer : DiagnosticAnalyzer
{
    /// <summary>Diagnostic property: the <c>Context&lt;T&gt;</c> the code fix registers the disposal on.</summary>
    public const string ContextProperty = "Context";

    static readonly ImmutableHashSet<string> SubscriptionNames = ImmutableHashSet.Create(
        "ObserveGlobal", "ObserveNew", "ObserveAppearance", "ObserveKeyboardLayout", "OnThermalStateChange", "OnPowerModeChange");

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
        bool subscription;
        if (SubscriptionNames.Contains(method.Name) && NotifySymbols.Is(method, gpx.App, method.Name)) subscription = true;
        else if (method.Name == "ObserveTheme" && NotifySymbols.Is(method, gpx.ThemeExtensions, method.Name)) subscription = true;
        else if (method.Name is "OnAction" or "AddGlobalActionListener" && NotifySymbols.Is(method, gpx.App, method.Name)) subscription = false;
        else return;
        if (gpx.Gpx.IsObsoleteError(method)) return;

        var receiver = NotifyFlow.Unwrap(NotifyFlow.Receiver(invocation));
        var member = Member(context.ContainingSymbol);
        if (!gpx.IsContext(receiver?.Type) && !IsEntityMember(member, gpx)) return;
        var callback = invocation.Arguments.LastOrDefault()?.Value is { } last ? NotifyFlow.Unwrap(last) : null;
        if (callback is not IDelegateCreationOperation creation || !ReachesEntity(creation.Target, gpx)) return;
        if (subscription && !Dropped(invocation)) return;

        string? fix = subscription && invocation.Parent is IExpressionStatementOperation or ISimpleAssignmentOperation { Target: IDiscardOperation, Parent: IExpressionStatementOperation }
            ? FixContext(receiver, member, gpx) : null;
        string what = subscription ? "its Subscription is dropped, so it is never disposed" : "it can never be removed";
        context.ReportDiagnostic(Diagnostic.Create(GpxRules.OwnerlessRegistration, invocation.Syntax.GetLocation(),
            fix is null ? null : ImmutableDictionary<string, string?>.Empty.Add(ContextProperty, fix), method.Name, what));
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

    /// <summary>The context the fix registers <c>OnRelease</c> on: the receiver when it is a <c>Context&lt;T&gt;</c> local or parameter,
    /// else the member's own <c>Context&lt;T&gt;</c> parameter.</summary>
    static string? FixContext(IOperation? receiver, ISymbol? member, NotifySymbols gpx)
    {
        if (gpx.IsContext(receiver?.Type) && NotifyFlow.Key(receiver) is { Name: not "_" } named && named is ILocalSymbol or IParameterSymbol) return named.Name;
        return member is IMethodSymbol method && OwnContext(method, gpx) is { Name: not "_" } own ? own.Name : null;
    }
}
