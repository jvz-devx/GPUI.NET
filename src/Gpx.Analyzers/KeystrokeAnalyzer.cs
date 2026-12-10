using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Operations;

namespace Gpx.Analyzers;

/// <summary>GPX0101: constant keystroke text passed to <c>Keystroke.Parse</c> or a <c>KeyBinding</c> constructor that the runtime parser
/// rejects. The text is checked with <see cref="KeymapSyntax"/>, the source file Gpx parses keystrokes with. When the only problem is a
/// misspelled modifier close to exactly one modifier name, the diagnostic carries the corrected text for the code fix.</summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class KeystrokeAnalyzer : DiagnosticAnalyzer
{
    /// <summary>Diagnostic property: the corrected string, when a modifier typo has one fix.</summary>
    public const string FixedTextProperty = "FixedText";

    /// <inheritdoc/>
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics { get; } = ImmutableArray.Create(GpxRules.InvalidKeystroke);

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
                List<(string, IOperation)>? constants = null;
                foreach (var (argument, kind) in apis.Arguments(method, arguments))
                {
                    if (kind is not (KeymapTextKind.Keystroke or KeymapTextKind.Sequence)) continue;
                    (constants ??= []).Clear();
                    KeymapText.Constants(argument.Value, constants);
                    bool secondaryIsPlatform = KeymapText.SecondaryIsPlatform(arguments);
                    foreach (var (text, value) in constants)
                    {
                        if (KeymapText.Check(text, kind, secondaryIsPlatform, out string? fixedText) is not { } reason) continue;
                        var properties = fixedText is not null && KeymapText.IsStringLiteral(value)
                            ? ImmutableDictionary<string, string?>.Empty.Add(FixedTextProperty, fixedText)
                            : ImmutableDictionary<string, string?>.Empty;
                        operation.ReportDiagnostic(Diagnostic.Create(GpxRules.InvalidKeystroke, value.Syntax.GetLocation(), properties,
                            KeymapText.Show(text), reason));
                    }
                }
            }, OperationKind.Invocation, OperationKind.ObjectCreation);
        });
    }
}
