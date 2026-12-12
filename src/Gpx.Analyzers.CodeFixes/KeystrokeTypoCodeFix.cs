namespace Gpx.Analyzers.CodeFixes;

/// <summary>Fixes GPX0101 when the only problem is one misspelled modifier and exactly one modifier name is within edit distance 2
/// (<c>"cmd-shfit-z"</c> becomes <c>"cmd-shift-z"</c>). The analyzer computes the corrected text with the runtime parser and checks that
/// it parses; the fix replaces the string literal. Other GPX0101 diagnostics have no fix: the right keystroke is the author's choice.</summary>
[ExportCodeFixProvider(LanguageNames.CSharp, Name = nameof(KeystrokeTypoCodeFix))]
public sealed class KeystrokeTypoCodeFix : CodeFixProvider
{
    const string EquivalenceKey = "GPX0101.FixModifier";

    /// <inheritdoc/>
    public override ImmutableArray<string> FixableDiagnosticIds { get; } = ImmutableArray.Create(GpxRules.InvalidKeystroke.Id);

    /// <inheritdoc/>
    public override FixAllProvider GetFixAllProvider() => WellKnownFixAllProviders.BatchFixer;

    /// <inheritdoc/>
    public override Task RegisterCodeFixesAsync(CodeFixContext context) =>
        context.ForEachAsync(EquivalenceKey, static site =>
        {
            if (!site.Diagnostic.Properties.TryGetValue(KeystrokeAnalyzer.FixedTextProperty, out string? fixedText) || fixedText is null) return;
            if (site.Node is not LiteralExpressionSyntax literal ||
                !literal.IsKind(SyntaxKind.StringLiteralExpression))
                return;
            var replacement = SyntaxFactory.LiteralExpression(SyntaxKind.StringLiteralExpression, SyntaxFactory.Literal(fixedText)).WithTriviaFrom(literal);
            site.Replace($"Change to \"{fixedText}\"", literal, replacement);
        });
}
