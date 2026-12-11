using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CodeActions;
using Microsoft.CodeAnalysis.CodeFixes;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Gpx.Analyzers.CodeFixes;

/// <summary>Fixes GPX2002 by deleting the Notify statement. A notify during the draw of a displayed entity only invalidates the view
/// for the next frame (it requests no frame and runs no observers), so deleting it keeps what that window shows. One exception: an
/// entity drawn for the first time, or also shown in another window, takes the normal notify path, which redraws the other window
/// on its next frame; after the deletion it waits for that window's next redraw. Offered when the call is a statement in a block
/// with no comment before it (deleting would drop the comment). Fix All deletes every reported notify.</summary>
[ExportCodeFixProvider(LanguageNames.CSharp, Name = nameof(DeleteNotifyCodeFix))]
[ExtensionOrder(Before = nameof(RequestAnimationFrameCodeFix))]
public sealed class DeleteNotifyCodeFix : CodeFixProvider
{
    /// <inheritdoc/>
    public override ImmutableArray<string> FixableDiagnosticIds { get; } = ImmutableArray.Create(GpxRules.NotifyInRender.Id);

    /// <inheritdoc/>
    public override FixAllProvider GetFixAllProvider() => WellKnownFixAllProviders.BatchFixer;

    /// <inheritdoc/>
    public override async Task RegisterCodeFixesAsync(CodeFixContext context)
    {
        var root = await context.Document.GetSyntaxRootAsync(context.CancellationToken).ConfigureAwait(false);
        if (root is null) return;
        foreach (var diagnostic in context.Diagnostics)
        {
            if (root.FindNode(diagnostic.Location.SourceSpan, getInnermostNodeForTie: true) is not { } node ||
                node.FirstAncestorOrSelf<InvocationExpressionSyntax>() is not { Parent: ExpressionStatementSyntax { Parent: BlockSyntax } statement } ||
                !statement.GetLeadingTrivia().All(t => t.IsKind(SyntaxKind.WhitespaceTrivia) || t.IsKind(SyntaxKind.EndOfLineTrivia)))
                continue;
            context.RegisterCodeFix(CodeAction.Create("Delete the notify",
                _ => Task.FromResult(context.Document.WithSyntaxRoot(root.RemoveNode(statement, SyntaxRemoveOptions.KeepNoTrivia)!)), "GPX2002.Delete"), diagnostic);
        }
    }
}
