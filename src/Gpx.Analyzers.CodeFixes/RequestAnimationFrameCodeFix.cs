using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CodeActions;
using Microsoft.CodeAnalysis.CodeFixes;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Gpx.Analyzers.CodeFixes;

/// <summary>Fixes GPX2002 two ways. First, delete the Notify statement: a notify during the draw only invalidates the view for the
/// next frame (it requests no frame and runs no observers), so deleting it keeps what the window shows. Offered when the call is a
/// statement in a block with no comment before it (deleting would drop the comment). Second, for an animation, replace it with
/// <c>window.RequestAnimationFrame()</c> on Render's Window parameter, which draws the view again on every frame; offered when the
/// Window parameter has a name. Fix All applies the chosen one everywhere.</summary>
[ExportCodeFixProvider(LanguageNames.CSharp, Name = nameof(RequestAnimationFrameCodeFix))]
public sealed class RequestAnimationFrameCodeFix : CodeFixProvider
{
    /// <inheritdoc/>
    public override ImmutableArray<string> FixableDiagnosticIds { get; } = ImmutableArray.Create(GpxRules.NotifyInRender.Id);

    /// <inheritdoc/>
    public override FixAllProvider GetFixAllProvider() => WellKnownFixAllProviders.BatchFixer;

    /// <inheritdoc/>
    public override async Task RegisterCodeFixesAsync(CodeFixContext context)
    {
        var root = await context.Document.GetSyntaxRootAsync(context.CancellationToken).ConfigureAwait(false);
        var model = await context.Document.GetSemanticModelAsync(context.CancellationToken).ConfigureAwait(false);
        if (root is null || model is null) return;
        foreach (var diagnostic in context.Diagnostics)
        {
            if (root.FindNode(diagnostic.Location.SourceSpan, getInnermostNodeForTie: true) is not { } node ||
                node.FirstAncestorOrSelf<InvocationExpressionSyntax>() is not { Parent: ExpressionStatementSyntax statement })
                continue;
            if (statement.Parent is BlockSyntax && statement.GetLeadingTrivia().All(t => t.IsKind(SyntaxKind.WhitespaceTrivia) || t.IsKind(SyntaxKind.EndOfLineTrivia)))
                context.RegisterCodeFix(CodeAction.Create("Delete the notify",
                    _ => Task.FromResult(context.Document.WithSyntaxRoot(root.RemoveNode(statement, SyntaxRemoveOptions.KeepNoTrivia)!)), "GPX2002.Delete"), diagnostic);
            if (model.GetEnclosingSymbol(statement.SpanStart, context.CancellationToken) is not IMethodSymbol render ||
                NotifySymbols.TryCreate(model.Compilation) is not { } gpx ||
                render.Parameters.FirstOrDefault(p => gpx.IsWindow(p.Type)) is not { Name: not "_" } window)
                continue;
            var replacement = SyntaxFactory.ParseStatement($"{window.Name}.RequestAnimationFrame();")
                .WithLeadingTrivia(statement.GetLeadingTrivia()).WithTrailingTrivia(statement.GetTrailingTrivia());
            context.RegisterCodeFix(CodeAction.Create($"Call {window.Name}.RequestAnimationFrame() instead (animation)",
                _ => Task.FromResult(context.Document.WithSyntaxRoot(root.ReplaceNode(statement, replacement))), "GPX2002.RequestAnimationFrame"), diagnostic);
        }
    }
}
