global using System.Collections.Immutable;
global using Microsoft.CodeAnalysis;
global using Microsoft.CodeAnalysis.CodeActions;
global using Microsoft.CodeAnalysis.CodeFixes;
global using Microsoft.CodeAnalysis.CSharp;
global using Microsoft.CodeAnalysis.CSharp.Syntax;
global using Microsoft.CodeAnalysis.Operations;

namespace Gpx.Analyzers.CodeFixes;

/// <summary>One diagnostic in a document. Keep the edit lazy: registration can offer several alternatives.</summary>
internal readonly struct FixSite(CodeFixContext context, SyntaxNode root, Diagnostic diagnostic, string key)
{
    public SyntaxNode Root { get; } = root;
    public Diagnostic Diagnostic { get; } = diagnostic;
    public SyntaxNode Node => Root.FindNode(Diagnostic.Location.SourceSpan, getInnermostNodeForTie: true);
    public InvocationExpressionSyntax? Invocation => Node.FirstAncestorOrSelf<InvocationExpressionSyntax>();
    public CancellationToken Cancellation => context.CancellationToken;

    public void Replace(string title, SyntaxNode target, SyntaxNode replacement)
    {
        var document = context.Document;
        var tree = Root;
        context.RegisterCodeFix(CodeAction.Create(title,
            _ => Task.FromResult(document.WithSyntaxRoot(tree.ReplaceNode(target, replacement))), key), Diagnostic);
    }

    public void Rewrite(string title, Func<SyntaxNode, SyntaxNode> edit)
    {
        var document = context.Document;
        var tree = Root;
        context.RegisterCodeFix(CodeAction.Create(title, _ => Task.FromResult(document.WithSyntaxRoot(edit(tree))), key), Diagnostic);
    }
}

internal static class FixRegistration
{
    public static async Task ForEachAsync(this CodeFixContext context, string key, Action<FixSite> register)
    {
        var root = await context.Document.GetSyntaxRootAsync(context.CancellationToken).ConfigureAwait(false);
        if (root is null) return;
        foreach (var diagnostic in context.Diagnostics)
            register(new FixSite(context, root, diagnostic, key));
    }

    public static async Task ForEachAsync(this CodeFixContext context, string key, Action<FixSite, SemanticModel> register)
    {
        var root = await context.Document.GetSyntaxRootAsync(context.CancellationToken).ConfigureAwait(false);
        var model = await context.Document.GetSemanticModelAsync(context.CancellationToken).ConfigureAwait(false);
        if (root is null || model is null) return;
        foreach (var diagnostic in context.Diagnostics)
            register(new FixSite(context, root, diagnostic, key), model);
    }
}
