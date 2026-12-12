namespace Gpx.Analyzers;

/// <summary>GPX0001: an async lambda, an async method group, or a lambda that drops the task its body returns, passed to a synchronous
/// Gpx callback parameter. Calls that bind to an
/// <c>[Obsolete(error: true)]</c> guard overload are skipped, because the compiler already reports CS0619 there; the code fix
/// handles both diagnostics.</summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class AsyncCallbackAnalyzer : DiagnosticAnalyzer
{
    /// <inheritdoc/>
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics { get; } = ImmutableArray.Create(GpxRules.AsyncCallback);

    /// <inheritdoc/>
    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.OnOperation(GpxSymbols.TryCreate, static (operation, gpx) =>
        {
            if (AsyncCallbacks.Find((IDelegateCreationOperation)operation.Operation, gpx) is not { Guarded: false } binding) return;
            operation.ReportDiagnostic(Diagnostic.Create(GpxRules.AsyncCallback, binding.Location, binding.Description, binding.Parameter.Name,
                binding.Method.ToDisplayString(SymbolDisplayFormat.CSharpShortErrorMessageFormat)));
        }, OperationKind.DelegateCreation);
    }
}
