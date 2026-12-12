namespace Gpx.Analyzers.CodeFixes;

/// <summary>Fixes GPX2002 for an animation: replaces the Notify statement with <c>window.RequestAnimationFrame()</c> on Render's
/// Window parameter, which draws this window's current view again on every frame. It changes more than the frame request: RAF marks
/// only this window's view, so another window showing the entity is not redrawn; it runs no observers of the entity; and it does
/// not bump the entity's notify revision. The title names that trade-off, and there is no Fix All: each site needs that judgement.
/// Offered when the Window parameter has a name.</summary>
[ExportCodeFixProvider(LanguageNames.CSharp, Name = nameof(RequestAnimationFrameCodeFix))]
public sealed class RequestAnimationFrameCodeFix() : GpxCodeFix([GpxRules.NotifyInRender.Id], "GPX2002.RequestAnimationFrame", Register)
{
    /// <summary>None: the replacement is a per-site decision (see the type summary).</summary>
    public override FixAllProvider? GetFixAllProvider() => null;

    static void Register(FixSite site, SemanticModel model)
    {
        if (site.Invocation is not { Parent: ExpressionStatementSyntax statement } ||
            model.GetEnclosingSymbol(statement.SpanStart, site.Cancellation) is not IMethodSymbol render ||
            GpxSymbols.TryCreate(model.Compilation) is not { } gpx ||
            render.Parameters.FirstOrDefault(p => gpx.IsWindow(p.Type)) is not { Name: not "_" } window)
            return;
        string name = Identifiers.Escape(window.Name);
        var replacement = SyntaxFactory.ParseStatement($"{name}.RequestAnimationFrame();")
            .WithLeadingTrivia(statement.GetLeadingTrivia()).WithTrailingTrivia(statement.GetTrailingTrivia());
        site.Replace($"Call {name}.RequestAnimationFrame() instead (animation: redraws only this window and runs no observers)", statement, replacement);
    }
}
