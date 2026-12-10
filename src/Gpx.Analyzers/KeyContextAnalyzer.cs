using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Operations;

namespace Gpx.Analyzers;

/// <summary>GPX0102: a constant key context (<c>.KeyContext("...")</c>, <c>KeyContext.Parse</c>, <c>new KeyContext(...)</c>, the string
/// conversion) or context predicate (<c>KeyBinding</c>'s context, <c>KeyBindingContextPredicate.Parse</c>) that the runtime parser
/// rejects. The text is checked with <see cref="KeymapSyntax"/>, the source file Gpx parses it with.</summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class KeyContextAnalyzer : DiagnosticAnalyzer
{
    /// <inheritdoc/>
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics { get; } = ImmutableArray.Create(GpxRules.InvalidKeyContext);

    /// <inheritdoc/>
    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterCompilationStartAction(start =>
        {
            if (GpxSymbols.TryCreate(start.Compilation) is null || KeymapText.Create(start.Compilation) is not { } apis) return;
            start.RegisterOperationAction(operation =>
            {
                var (method, arguments) = KeymapText.Call(operation.Operation);
                foreach (var (argument, kind) in apis.Arguments(method, arguments))
                    if (kind is KeymapTextKind.BindingContext or KeymapTextKind.Predicate or KeymapTextKind.KeyContext)
                        Report(operation, argument.Value, kind);
            }, OperationKind.Invocation, OperationKind.ObjectCreation);
            if (apis.KeyContextConversion is { } conversion)
                start.RegisterOperationAction(operation =>
                {
                    var op = (IConversionOperation)operation.Operation;
                    if (SymbolEqualityComparer.Default.Equals(op.OperatorMethod, conversion)) Report(operation, op.Operand, KeymapTextKind.KeyContext);
                }, OperationKind.Conversion);
        });
    }

    static void Report(OperationAnalysisContext context, IOperation value, KeymapTextKind kind)
    {
        var constants = new List<(string, IOperation)>();
        KeymapText.Constants(value, constants);
        foreach (var (text, operation) in constants)
            if (KeymapText.Check(text, kind, secondaryIsPlatform: false, out _) is { } reason)
                context.ReportDiagnostic(Diagnostic.Create(GpxRules.InvalidKeyContext, operation.Syntax.GetLocation(),
                    kind == KeymapTextKind.KeyContext ? "Key context" : "Context predicate", KeymapText.Show(text), reason));
    }
}
