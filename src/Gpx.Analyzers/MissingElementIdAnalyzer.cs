using Microsoft.CodeAnalysis.CSharp.Syntax;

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
        context.OnCompilation(RenderPhaseSymbols.TryCreate, static (start, symbols) =>
        {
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
    public static SimpleNameSyntax? Name(ExpressionSyntax? expression) => expression switch
    {
        MemberAccessExpressionSyntax member => member.Name,
        MemberBindingExpressionSyntax binding => binding.Name,
        SimpleNameSyntax simple => simple,
        _ => null,
    };

    public static Location Location(IInvocationOperation call) =>
        Name((call.Syntax as InvocationExpressionSyntax)?.Expression)?.Identifier.GetLocation() ?? call.Syntax.GetLocation();
}
