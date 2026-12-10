using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Operations;

namespace Gpx.Analyzers;

/// <summary>GPX6006: an element chain such as <c>Ui.Div().OnClick(...)</c> that keeps state between frames and has no <c>.Id(...)</c>
/// (<see cref="ElementChains"/>). Reported at the first stateful call.</summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class MissingElementIdAnalyzer : DiagnosticAnalyzer
{
    /// <inheritdoc/>
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics { get; } = ImmutableArray.Create(GpxRules.MissingElementId);

    /// <inheritdoc/>
    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterCompilationStartAction(start =>
        {
            if (RenderPhaseSymbols.TryCreate(start.Compilation) is not { } symbols) return;
            var chains = new ElementChains(symbols);
            start.RegisterOperationAction(operation =>
            {
                if (chains.Find((IInvocationOperation)operation.Operation) is { } chain)
                    operation.ReportDiagnostic(Diagnostic.Create(GpxRules.MissingElementId, CallName.Location(chain.Report), chain.Needs));
            }, OperationKind.Invocation);
        });
    }
}

/// <summary>Where a call-site diagnostic points: the called method's name without type arguments (<c>OnClick</c> in <c>x.OnClick(...)</c>, <c>x?.OnClick(...)</c>
/// or <c>OnClick(...)</c>), or the whole call when the syntax has no name.</summary>
internal static class CallName
{
    public static Location Location(IInvocationOperation call) => call.Syntax is InvocationExpressionSyntax invocation
        ? invocation.Expression switch
        {
            MemberAccessExpressionSyntax member => member.Name.Identifier.GetLocation(),
            MemberBindingExpressionSyntax binding => binding.Name.Identifier.GetLocation(),
            SimpleNameSyntax name => name.Identifier.GetLocation(),
            _ => invocation.GetLocation(),
        }
        : call.Syntax.GetLocation();
}
