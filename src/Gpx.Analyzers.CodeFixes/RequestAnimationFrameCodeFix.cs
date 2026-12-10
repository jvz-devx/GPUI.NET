using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CodeActions;
using Microsoft.CodeAnalysis.CodeFixes;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Gpx.Analyzers.CodeFixes;

/// <summary>Fixes GPX2002 by replacing the Notify statement in Render with <c>window.RequestAnimationFrame()</c> on Render's Window
/// parameter. The view still renders on the next frame (RequestAnimationFrame marks the rendering view dirty), but observers of the
/// view are no longer notified every frame. No fix when the Window parameter is a discard or the call is not a statement of its own.
/// When the view does not animate, delete the call by hand instead and notify where the state changes.</summary>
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
                node.FirstAncestorOrSelf<InvocationExpressionSyntax>() is not { Parent: ExpressionStatementSyntax statement } ||
                model.GetEnclosingSymbol(statement.SpanStart, context.CancellationToken) is not IMethodSymbol render ||
                NotifySymbols.TryCreate(model.Compilation) is not { } gpx ||
                render.Parameters.FirstOrDefault(p => gpx.IsWindow(p.Type)) is not { Name: not "_" } window)
                continue;
            var replacement = SyntaxFactory.ParseStatement($"{window.Name}.RequestAnimationFrame();")
                .WithLeadingTrivia(statement.GetLeadingTrivia()).WithTrailingTrivia(statement.GetTrailingTrivia());
            context.RegisterCodeFix(CodeAction.Create($"Call {window.Name}.RequestAnimationFrame() instead",
                _ => Task.FromResult(context.Document.WithSyntaxRoot(root.ReplaceNode(statement, replacement))), "GPX2002.RequestAnimationFrame"), diagnostic);
        }
    }
}
