using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CodeActions;
using Microsoft.CodeAnalysis.CodeFixes;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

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
    public override async Task RegisterCodeFixesAsync(CodeFixContext context)
    {
        var root = await context.Document.GetSyntaxRootAsync(context.CancellationToken).ConfigureAwait(false);
        if (root is null) return;
        foreach (var diagnostic in context.Diagnostics)
        {
            if (!diagnostic.Properties.TryGetValue(KeystrokeAnalyzer.FixedTextProperty, out string? fixedText) || fixedText is null) continue;
            if (root.FindNode(diagnostic.Location.SourceSpan, getInnermostNodeForTie: true) is not LiteralExpressionSyntax literal ||
                !literal.IsKind(SyntaxKind.StringLiteralExpression))
                continue;
            var replacement = SyntaxFactory.LiteralExpression(SyntaxKind.StringLiteralExpression, SyntaxFactory.Literal(fixedText)).WithTriviaFrom(literal);
            context.RegisterCodeFix(CodeAction.Create($"Change to \"{fixedText}\"",
                _ => Task.FromResult(context.Document.WithSyntaxRoot(root.ReplaceNode(literal, replacement))), EquivalenceKey), diagnostic);
        }
    }
}
