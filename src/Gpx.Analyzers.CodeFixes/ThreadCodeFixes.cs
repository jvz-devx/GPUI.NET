using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CodeActions;
using Microsoft.CodeAnalysis.CodeFixes;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Operations;

namespace Gpx.Analyzers.CodeFixes;

/// <summary>Fixes GPX3002 inside a Spawn body by removing <c>.ConfigureAwait(false)</c> from every await that reaches the diagnostic
/// (its additional locations), so the continuation resumes on the main thread. Not offered outside Spawn: there, the await's context is
/// not known to be the main thread. FixAll removes each such call once.</summary>
[ExportCodeFixProvider(LanguageNames.CSharp, Name = nameof(RemoveConfigureAwaitCodeFix))]
public sealed class RemoveConfigureAwaitCodeFix : CodeFixProvider
{
    const string EquivalenceKey = "GPX3002.RemoveConfigureAwait";

    /// <inheritdoc/>
    public override ImmutableArray<string> FixableDiagnosticIds { get; } = ImmutableArray.Create(GpxRules.ConfigureAwaitFalse.Id);

    /// <inheritdoc/>
    public override FixAllProvider GetFixAllProvider() => FixAll.Instance;

    /// <inheritdoc/>
    public override async Task RegisterCodeFixesAsync(CodeFixContext context)
    {
        var root = await context.Document.GetSyntaxRootAsync(context.CancellationToken).ConfigureAwait(false);
        if (root is null) return;
        foreach (var diagnostic in context.Diagnostics)
        {
            var calls = Calls(root, [diagnostic]);
            if (calls.Count == 0) continue;
            context.RegisterCodeFix(CodeAction.Create("Remove ConfigureAwait(false)",
                _ => Task.FromResult(context.Document.WithSyntaxRoot(Remove(root, calls))), EquivalenceKey), diagnostic);
        }
    }

    /// <summary>The <c>x.ConfigureAwait(false)</c> calls behind fixable diagnostics (Spawn bodies only).</summary>
    static List<InvocationExpressionSyntax> Calls(SyntaxNode root, IEnumerable<Diagnostic> diagnostics) =>
        diagnostics.Where(d => d.Properties.ContainsKey(ConfigureAwaitAnalyzer.SpawnProperty))
            .SelectMany(d => d.AdditionalLocations)
            .Select(l => root.FindNode(l.SourceSpan, getInnermostNodeForTie: true))
            .OfType<InvocationExpressionSyntax>()
            .Where(c => c.Expression is MemberAccessExpressionSyntax)
            .Distinct().ToList();

    static SyntaxNode Remove(SyntaxNode root, IEnumerable<InvocationExpressionSyntax> calls) =>
        root.ReplaceNodes(calls, (original, _) => ((MemberAccessExpressionSyntax)original.Expression).Expression.WithTriviaFrom(original));

    sealed class FixAll : DocumentBasedFixAllProvider
    {
        public static readonly FixAll Instance = new();

        protected override async Task<Document?> FixAllAsync(FixAllContext context, Document document, ImmutableArray<Diagnostic> diagnostics)
        {
            var root = await document.GetSyntaxRootAsync(context.CancellationToken).ConfigureAwait(false);
            if (root is null) return document;
            var calls = Calls(root, diagnostics);
            return calls.Count == 0 ? document : document.WithSyntaxRoot(Remove(root, calls));
        }
    }
}
