using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Operations;

namespace Gpx.Analyzers;

/// <summary>GPX1005: <c>Window.WithElementState</c> or <c>WithOptionalElementState</c> called inside the callback of another one for
/// the same window, id and state type. The window borrows the state under the key <c>(id, typeof(S))</c> for the whole callback
/// and throws on the second borrow (Window.cs, "is already borrowed"). The id must be the same local, parameter or field; the
/// window the same symbol or the outer callback's Window parameter. The walk outward passes only through Gpx callbacks that run
/// inline.</summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class ElementStateBorrowAnalyzer : DiagnosticAnalyzer
{
    /// <inheritdoc/>
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics { get; } = ImmutableArray.Create(GpxRules.ElementStateBorrowed);

    /// <inheritdoc/>
    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterCompilationStartAction(start =>
        {
            if (GpxSymbols.TryCreate(start.Compilation) is not { Window: { } window } symbols) return;
            start.RegisterOperationAction(operation =>
            {
                var call = (IInvocationOperation)operation.Operation;
                if (!IsStateCall(call.TargetMethod, window) || Key(call, symbols) is not { } inner) return;
                // The inline callbacks around the call, innermost first; the chain ends at the first one that does not run inline.
                foreach (var timing in ExecutionContexts.Chain(call, CallbackTimingTable.Default))
                {
                    if (timing.Function is not IAnonymousFunctionOperation function || timing.Timing is not (CallbackTiming.InlineLeased or CallbackTiming.InlineUnleased))
                        return;
                    var outerCall = function.Parent;
                    while (outerCall is not null and not IInvocationOperation) outerCall = outerCall.Parent;
                    if (outerCall is IInvocationOperation outer && IsStateCall(outer.TargetMethod, window) && Key(outer, symbols) is { } held && Borrows(outer) && Borrows(call) &&
                        SymbolEqualityComparer.Default.Equals(held.Id, inner.Id) &&
                        SymbolEqualityComparer.Default.Equals(StateType(outer), StateType(call)) &&
                        (SymbolEqualityComparer.Default.Equals(held.Window, inner.Window) ||
                         function.Symbol.Parameters.Any(p => SymbolEqualityComparer.Default.Equals(p, inner.Window) && SymbolEqualityComparer.Default.Equals(p.Type, window))))
                    {
                        var location = call.Syntax is InvocationExpressionSyntax invocation ? invocation.Expression.GetLocation() : call.Syntax.GetLocation();
                        operation.ReportDiagnostic(Diagnostic.Create(GpxRules.ElementStateBorrowed, location,
                            StateType(call).ToDisplayString(SymbolDisplayFormat.CSharpShortErrorMessageFormat), call.Arguments[0].Value.Syntax.ToString()));
                        return;
                    }
                }
            }, OperationKind.Invocation);
        });
    }

    static bool IsStateCall(IMethodSymbol method, INamedTypeSymbol window) =>
        method.Name is "WithElementState" or "WithOptionalElementState" && SymbolEqualityComparer.Default.Equals(method.ContainingType, window) && method.IsGenericMethod;

    /// <summary>The window and id symbols of a state call, or null when either is not a plain local, parameter, field or property.</summary>
    static (ISymbol Window, ISymbol Id)? Key(IInvocationOperation call, GpxSymbols symbols) =>
        call.Arguments.Length > 0 && Statements.EntitySymbol(call.Instance, symbols) is { } window && Statements.EntitySymbol(call.Arguments[0].Value, symbols) is { } id ? (window, id) : null;

    /// <summary>The type the window keys the borrow on: <c>S</c>. <c>WithOptionalElementState&lt;S, R&gt;</c> borrows under
    /// <c>S?</c>, which for an unconstrained S is S itself, also for value types.</summary>
    static ITypeSymbol StateType(IInvocationOperation call) => call.TargetMethod.TypeArguments[0];

    /// <summary>WithElementState always borrows; WithOptionalElementState only with a non-null id, so it counts only when the nullable
    /// flow state of the id is known to be not-null.</summary>
    static bool Borrows(IInvocationOperation call) =>
        call.TargetMethod.Name == "WithElementState" ||
        call.SemanticModel?.GetTypeInfo(call.Arguments[0].Value.Syntax).Nullability.FlowState == NullableFlowState.NotNull;
}
