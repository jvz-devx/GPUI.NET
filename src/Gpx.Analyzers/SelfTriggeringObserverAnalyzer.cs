using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Operations;

namespace Gpx.Analyzers;

/// <summary>GPX2003: an observer or subscriber that unconditionally re-triggers what it observes. Each delivery queues the next one,
/// and the effect loop (<c>AppCore.FlushEffects</c>) runs until its queue is empty, so it never empties on its own: it runs 10,000
/// chained steps, then the effect-depth guard throws InvalidOperationException, the callback is skipped for the rest of that flush,
/// and the error is rethrown when the flush ends. A callback that disposes the Subscription it was assigned to is a one-shot
/// observer and is not reported.
/// <list type="bullet">
/// <item><c>cx.ObserveSelf((s, c) =&gt; c.Notify())</c>: notifies the entity it observes.</item>
/// <item><c>cx.Observe(e, (self, e2, c) =&gt; e2.Notify(c))</c>, <c>ObserveIn</c>, <c>app.Observe(e, (e2, a) =&gt; e2.Notify(a))</c>: notifies the
/// observed entity, through the callback's entity parameter or the argument.</item>
/// <item><c>cx.SubscribeSelf&lt;E&gt;((s, e, c) =&gt; c.Emit(e))</c>, and <c>Subscribe</c>/<c>SubscribeIn</c> on the context's own entity: emits
/// an event the handler receives again.</item>
/// <item><c>ObserveGlobal&lt;G&gt;</c>: sets or updates G (<c>SetGlobal</c> and <c>UpdateGlobal</c> always notify G's observers).
/// <c>ObserveTheme</c> and <c>ObserveGlobal&lt;ActiveTheme&gt;</c>: <c>ToggleTheme</c>. <c>SetTheme</c> does nothing for the active theme, and
/// <c>RemoveGlobal</c> notifies only when something was removed, so both stop on the second delivery and are not reported.</item>
/// </list>
/// Only statements of the callback lambda itself count, and only unconditional ones (<see cref="NotifyFlow.IsUnconditional"/>).</summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class SelfTriggeringObserverAnalyzer : DiagnosticAnalyzer
{
    /// <inheritdoc/>
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics { get; } = ImmutableArray.Create(GpxRules.SelfTriggeringObserver);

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

    /// <summary>What a registration watches: contexts and entity handles that denote the observed entity, an event type it handles,
    /// or a global type.</summary>
    sealed class Source
    {
        public readonly HashSet<ISymbol> Contexts = new(SymbolEqualityComparer.Default);
        public readonly HashSet<ISymbol> Entities = new(SymbolEqualityComparer.Default);
        public ITypeSymbol? Event;
        public ITypeSymbol? Global;
    }

    static void Analyze(OperationAnalysisContext context, NotifySymbols gpx)
    {
        var registration = (IInvocationOperation)context.Operation;
        if (Describe(registration, gpx, out var lambda) is not { } source || lambda is null) return;
        var body = lambda.Body;
        if (DisposesItself(registration, body)) return;
        foreach (var operation in body.Descendants())
        {
            if (operation is not IInvocationOperation call || !NotifyFlow.InSameFunction(call, body)) continue;
            string? what = Retriggers(call, source, gpx);
            if (what is null || !NotifyFlow.IsUnconditional(call, body)) continue;
            context.ReportDiagnostic(Diagnostic.Create(GpxRules.SelfTriggeringObserver, call.Syntax.GetLocation(),
                ImmutableArray.Create(registration.Syntax.GetLocation()), what, registration.TargetMethod.Name));
        }
    }

    /// <summary>True when the registration's Subscription is assigned to a variable that the callback disposes, as a one-shot
    /// observer does: <c>once = cx.ObserveSelf((s, c) =&gt; { once!.Dispose(); c.Notify(); })</c>. Dispose cancels the entry, and
    /// the effect loop skips a cancelled entry, so the re-trigger is not delivered to this callback again.</summary>
    static bool DisposesItself(IInvocationOperation registration, IOperation body)
    {
        var parent = registration.Parent;
        while (parent is IConversionOperation) parent = parent.Parent;
        if (parent is not ISimpleAssignmentOperation assignment || NotifyFlow.Key(assignment.Target) is not { } stored) return false;
        foreach (var operation in body.Descendants())
            if (operation is IInvocationOperation { TargetMethod.Name: "Dispose", Arguments.Length: 0 } dispose &&
                SymbolEqualityComparer.Default.Equals(NotifyFlow.Key(Instance(dispose)), stored))
                return true;
        return false;
    }

    /// <summary>The call's receiver, looking through <c>x?.Dispose()</c> to <c>x</c>.</summary>
    static IOperation? Instance(IInvocationOperation call)
    {
        if (call.Instance is not IConditionalAccessInstanceOperation) return call.Instance;
        for (var current = call.Parent; current is not null; current = current.Parent)
            if (current is IConditionalAccessOperation access) return access.Operation;
        return null;
    }

    /// <summary>The registration's callback and what it watches, or null when <paramref name="registration"/> is not one this rule knows.</summary>
    static Source? Describe(IInvocationOperation registration, NotifySymbols gpx, out IAnonymousFunctionOperation? callback)
    {
        callback = null;
        IAnonymousFunctionOperation? lambda = null;
        var method = registration.TargetMethod;
        var source = new Source();
        var receiver = NotifyFlow.Key(NotifyFlow.Receiver(registration));
        void AddContext(ISymbol? symbol) { if (symbol is not null) source.Contexts.Add(symbol); }
        void AddEntity(ISymbol? symbol) { if (symbol is not null) source.Entities.Add(symbol); }
        // The observed entity argument names the receiver's own entity: cx.Observe(cx.Entity, ...).
        bool OwnEntity(IOperation? argument) => receiver is not null && NotifyFlow.Unwrap(argument) is IPropertyReferenceOperation { Property.Name: "Entity" } owner &&
            gpx.IsContext(owner.Property.ContainingType) && SymbolEqualityComparer.Default.Equals(NotifyFlow.Key(owner.Instance), receiver);
        IParameterSymbol? Parameter(int index) => lambda is not null && index < lambda.Symbol.Parameters.Length ? lambda.Symbol.Parameters[index] : null;

        switch (method.Name)
        {
            case "ObserveSelf" when NotifySymbols.Is(method, gpx.Context, method.Name):
                lambda = NotifyFlow.LambdaArgument(registration, 0);
                AddContext(receiver);
                AddContext(Parameter(1));
                break;
            case "Observe" or "ObserveIn" when NotifySymbols.Is(method, gpx.Context, method.Name):
                lambda = NotifyFlow.LambdaArgument(registration, method.Parameters.Length - 1);
                AddEntity(NotifyFlow.Key(NotifyFlow.Argument(registration, 0)));
                AddEntity(Parameter(1));
                if (OwnEntity(NotifyFlow.Argument(registration, 0)))
                {
                    AddContext(receiver);
                    AddContext(Parameter(method.Parameters.Length == 2 ? 2 : 3));
                }
                break;
            case "Observe" when NotifySymbols.Is(method, gpx.App, method.Name):
                lambda = NotifyFlow.LambdaArgument(registration, 1);
                AddEntity(NotifyFlow.Key(NotifyFlow.Argument(registration, 0)));
                AddEntity(Parameter(0));
                break;
            case "SubscribeSelf" when NotifySymbols.Is(method, gpx.Context, method.Name):
                lambda = NotifyFlow.LambdaArgument(registration, 0);
                source.Event = method.TypeArguments.FirstOrDefault();
                AddContext(receiver);
                AddContext(Parameter(2));
                break;
            case "Subscribe" or "SubscribeIn" when NotifySymbols.Is(method, gpx.Context, method.Name) && OwnEntity(NotifyFlow.Argument(registration, 0)):
                lambda = NotifyFlow.LambdaArgument(registration, method.Parameters.Length - 1);
                source.Event = method.TypeArguments.Length == 2 ? method.TypeArguments[1] : null;
                AddContext(receiver);
                AddContext(Parameter(method.Name == "Subscribe" ? 3 : 4));
                break;
            case "ObserveGlobal" when NotifySymbols.Is(method, gpx.App, method.Name):
                lambda = NotifyFlow.LambdaArgument(registration, 0);
                source.Global = method.TypeArguments.FirstOrDefault();
                break;
            case "ObserveTheme" when NotifySymbols.Is(method, gpx.ThemeExtensions, method.Name):
                lambda = NotifyFlow.LambdaArgument(registration, 1);
                source.Global = gpx.ActiveTheme;
                break;
            default:
                return null;
        }
        callback = lambda;
        return lambda is null ? null : source;
    }

    /// <summary>A short description of how <paramref name="call"/> re-triggers <paramref name="source"/>, or null when it does not.</summary>
    static string? Retriggers(IInvocationOperation call, Source source, NotifySymbols gpx)
    {
        var method = call.TargetMethod;
        if (gpx.IsNotify(call, out var context, out var entity))
        {
            if (context is not null && NotifyFlow.Key(context) is { } c && source.Contexts.Contains(c)) return "notifies the entity it observes";
            if (entity is not null && NotifyFlow.Key(entity) is { } e && source.Entities.Contains(e)) return "notifies the entity it observes";
            return null;
        }
        if (source.Event is { } handled && NotifySymbols.Is(method, gpx.ContextExtensions, "Emit") && method.TypeArguments.Length == 2 &&
            NotifyFlow.Key(NotifyFlow.Receiver(call)) is { } emitter && source.Contexts.Contains(emitter))
        {
            // The handler filters with 'ev is E': an emitted type that always converts to E reaches it.
            var conversion = gpx.Compilation.ClassifyCommonConversion(method.TypeArguments[1], handled);
            return conversion.IsIdentity || conversion.IsImplicit && conversion.IsReference ? "emits an event its own handler receives" : null;
        }
        if (source.Global is { } global && call.TargetMethod.IsGenericMethod &&
            (NotifySymbols.Is(method, gpx.App, "SetGlobal") || NotifySymbols.Is(method, gpx.App, "UpdateGlobal")) &&
            SymbolEqualityComparer.Default.Equals(method.TypeArguments[0], global))
            return $"calls {method.Name}<{global.Name}>, which notifies the observers of {global.Name} again";
        if (source.Global is { } theme && SymbolEqualityComparer.Default.Equals(theme, gpx.ActiveTheme) && NotifySymbols.Is(method, gpx.ThemeExtensions, "ToggleTheme"))
            return "toggles the theme, which notifies the theme observers again";
        return null;
    }
}
