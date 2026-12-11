using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CodeActions;
using Microsoft.CodeAnalysis.CodeFixes;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Gpx.Analyzers.CodeFixes;

/// <summary>Fixes GPX2002 for an animation: replaces the Notify statement with <c>window.RequestAnimationFrame()</c> on Render's
/// Window parameter, which draws this window's current view again on every frame. It changes more than the frame request: RAF marks
/// only this window's view, so another window showing the entity is not redrawn, and it does not bump the entity's notify revision,
/// so cached views that read the entity and the entity's observers do not see a change. The title names that trade-off, and there
/// is no Fix All: each site needs that judgement. Offered when the Window parameter has a name.</summary>
[ExportCodeFixProvider(LanguageNames.CSharp, Name = nameof(RequestAnimationFrameCodeFix))]
public sealed class RequestAnimationFrameCodeFix : CodeFixProvider
{
    /// <inheritdoc/>
    public override ImmutableArray<string> FixableDiagnosticIds { get; } = ImmutableArray.Create(GpxRules.NotifyInRender.Id);

    /// <summary>None: the replacement is a per-site decision (see the type summary).</summary>
    public override FixAllProvider? GetFixAllProvider() => null;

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
            string name = Identifiers.Escape(window.Name);
            var replacement = SyntaxFactory.ParseStatement($"{name}.RequestAnimationFrame();")
                .WithLeadingTrivia(statement.GetLeadingTrivia()).WithTrailingTrivia(statement.GetTrailingTrivia());
            context.RegisterCodeFix(CodeAction.Create($"Call {name}.RequestAnimationFrame() instead (animation: redraws only this window and runs no observers)",
                _ => Task.FromResult(context.Document.WithSyntaxRoot(root.ReplaceNode(statement, replacement))), "GPX2002.RequestAnimationFrame"), diagnostic);
        }
    }
}
