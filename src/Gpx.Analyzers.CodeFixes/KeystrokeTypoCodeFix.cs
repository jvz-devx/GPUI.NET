namespace Gpx.Analyzers.CodeFixes;

/// <summary>Fixes GPX0101 when the only problem is one misspelled modifier and exactly one modifier name is within edit distance 2
/// (<c>"cmd-shfit-z"</c> becomes <c>"cmd-shift-z"</c>). The analyzer computes the corrected text with the runtime parser and checks that
/// it parses; the fix replaces the string literal. Other GPX0101 diagnostics have no fix: the right keystroke is the author's choice.</summary>
[ExportCodeFixProvider(LanguageNames.CSharp, Name = nameof(KeystrokeTypoCodeFix))]
public sealed class KeystrokeTypoCodeFix() : GpxCodeFix([GpxRules.InvalidKeystroke.Id], "GPX0101.FixModifier", Register)
{
    static void Register(FixSite site)
    {
        if (!site.Diagnostic.Properties.TryGetValue(KeystrokeAnalyzer.FixedTextProperty, out string? fixedText) || fixedText is null) return;
        if (site.Node is not LiteralExpressionSyntax literal ||
            !literal.IsKind(SyntaxKind.StringLiteralExpression))
            return;
        var replacement = SyntaxFactory.LiteralExpression(SyntaxKind.StringLiteralExpression, SyntaxFactory.Literal(fixedText)).WithTriviaFrom(literal);
        site.Replace($"Change to \"{fixedText}\"", literal, replacement);
    }
}
