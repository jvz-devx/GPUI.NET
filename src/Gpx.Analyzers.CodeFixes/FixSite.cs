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

    public void Replace(string title, SyntaxNode target, SyntaxNode replacement) =>
        Rewrite(title, tree => tree.ReplaceNode(target, replacement));

    public void Rewrite(string title, Func<SyntaxNode, SyntaxNode> edit)
    {
        var document = context.Document;
        var tree = Root;
        context.RegisterCodeFix(CodeAction.Create(title, _ => Task.FromResult(document.WithSyntaxRoot(edit(tree))), key), Diagnostic);
    }
}

/// <summary>Syntax fixes need only the root. Semantic fixes bind the document once for all diagnostics.</summary>
public abstract class GpxCodeFix : CodeFixProvider
{
    readonly string _key;
    readonly Action<FixSite>? _syntax;
    readonly Action<FixSite, SemanticModel>? _semantic;

    GpxCodeFix(ImmutableArray<string> ids, string key) => (FixableDiagnosticIds, _key) = (ids, key);

    private protected GpxCodeFix(ImmutableArray<string> ids, string key, Action<FixSite> register)
        : this(ids, key) => _syntax = register;

    private protected GpxCodeFix(ImmutableArray<string> ids, string key, Action<FixSite, SemanticModel> register)
        : this(ids, key) => _semantic = register;

    public sealed override ImmutableArray<string> FixableDiagnosticIds { get; }
    public override FixAllProvider? GetFixAllProvider() => WellKnownFixAllProviders.BatchFixer;

    public sealed override async Task RegisterCodeFixesAsync(CodeFixContext context)
    {
        var root = await context.Document.GetSyntaxRootAsync(context.CancellationToken).ConfigureAwait(false);
        if (root is null) return;
        var model = _semantic is null ? null : await context.Document.GetSemanticModelAsync(context.CancellationToken).ConfigureAwait(false);
        foreach (var diagnostic in context.Diagnostics)
        {
            var site = new FixSite(context, root, diagnostic, _key);
            if (_syntax is not null) _syntax(site);
            else if (model is not null) _semantic!(site, model);
        }
    }
}
