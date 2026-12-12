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
        KeymapText.Register(context, keystrokes: false);
    }
}
