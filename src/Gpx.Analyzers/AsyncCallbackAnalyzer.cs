using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Operations;

namespace Gpx.Analyzers;

/// <summary>GPX0001: an async lambda or async method group passed to a synchronous Gpx callback parameter. Calls that bind to an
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
        context.RegisterCompilationStartAction(start =>
        {
            if (GpxSymbols.TryCreate(start.Compilation) is not { } gpx) return;
            start.RegisterOperationAction(operation =>
            {
                if (AsyncCallbacks.Find((IDelegateCreationOperation)operation.Operation, gpx) is not { Guarded: false } binding) return;
                string kind = binding.Function is null ? $"method group '{binding.Creation.Target.Syntax}'" : "lambda";
                operation.ReportDiagnostic(Diagnostic.Create(GpxRules.AsyncCallback, binding.Location, kind, binding.Parameter.Name,
                    binding.Method.ToDisplayString(SymbolDisplayFormat.CSharpShortErrorMessageFormat)));
            }, OperationKind.DelegateCreation);
        });
    }
}
