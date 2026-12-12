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
        KeymapText.Register(context, keystrokes: true);
    }
}
