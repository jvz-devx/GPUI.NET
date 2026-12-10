using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CodeActions;
using Microsoft.CodeAnalysis.CodeFixes;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Gpx.Analyzers.CodeFixes;

/// <summary>Fixes GPX5001 for a dropped Subscription by keeping it and disposing it when the entity is released:
/// <c>cx.ObserveGlobal&lt;G&gt;(...);</c> becomes <c>var subscription = cx.ObserveGlobal&lt;G&gt;(...);</c> followed by
/// <c>cx.OnRelease((_, _) =&gt; subscription.Dispose());</c>. The context comes from the analyzer (the receiver, or the member's own
/// <c>Context&lt;T&gt;</c> parameter). The local gets a name no other declaration in the member uses, so Fix All can apply several fixes
/// in one member. No fix for <c>.Detach()</c> chains, statements outside a block, or the permanent action registrations.</summary>
[ExportCodeFixProvider(LanguageNames.CSharp, Name = nameof(DisposeOnReleaseCodeFix))]
public sealed class DisposeOnReleaseCodeFix : CodeFixProvider
{
    const string EquivalenceKey = "GPX5001.DisposeOnRelease";
    static readonly SyntaxAnnotation Target = new("GPX5001.Target");

    /// <inheritdoc/>
    public override ImmutableArray<string> FixableDiagnosticIds { get; } = ImmutableArray.Create(GpxRules.OwnerlessRegistration.Id);

    /// <inheritdoc/>
    public override FixAllProvider GetFixAllProvider() => FixAllProvider.Create(async (context, document, diagnostics) =>
    {
        var root = await document.GetSyntaxRootAsync(context.CancellationToken).ConfigureAwait(false);
        return root is null ? document : document.WithSyntaxRoot(Apply(root, diagnostics));
    });

    /// <inheritdoc/>
    public override async Task RegisterCodeFixesAsync(CodeFixContext context)
    {
        var root = await context.Document.GetSyntaxRootAsync(context.CancellationToken).ConfigureAwait(false);
        if (root is null) return;
        foreach (var diagnostic in context.Diagnostics)
            if (Statement(root, diagnostic) is not null && diagnostic.Properties.TryGetValue(OwnerlessRegistrationAnalyzer.ContextProperty, out var cx) && cx is not null)
                context.RegisterCodeFix(CodeAction.Create($"Dispose the subscription in {cx}.OnRelease",
                    _ => Task.FromResult(context.Document.WithSyntaxRoot(Apply(root, ImmutableArray.Create(diagnostic)))), EquivalenceKey), diagnostic);
    }

    /// <summary>The statement holding the registration: <c>call;</c> or <c>_ = call;</c>, directly in a block.</summary>
    static ExpressionStatementSyntax? Statement(SyntaxNode root, Diagnostic diagnostic) =>
        root.FindNode(diagnostic.Location.SourceSpan, getInnermostNodeForTie: true)?.FirstAncestorOrSelf<InvocationExpressionSyntax>() is { } call &&
        call.Parent switch
        {
            ExpressionStatementSyntax s => s,
            AssignmentExpressionSyntax { Left: IdentifierNameSyntax { Identifier.ValueText: "_" }, Parent: ExpressionStatementSyntax s } => s,
            _ => null,
        } is { Parent: BlockSyntax } statement ? statement : null;

    /// <summary>Rewrites every fixable statement. Targets are annotated first and rewritten one at a time, each picking a name that is
    /// free in its member at that point.</summary>
    static SyntaxNode Apply(SyntaxNode root, ImmutableArray<Diagnostic> diagnostics)
    {
        var targets = new Dictionary<ExpressionStatementSyntax, string>();
        foreach (var diagnostic in diagnostics)
            if (Statement(root, diagnostic) is { } statement && diagnostic.Properties.TryGetValue(OwnerlessRegistrationAnalyzer.ContextProperty, out var cx) && cx is not null)
                targets[statement] = cx;
        var contexts = new Dictionary<SyntaxAnnotation, string>();
        root = root.ReplaceNodes(targets.Keys, (original, _) =>
        {
            var annotation = new SyntaxAnnotation(Target.Kind, contexts.Count.ToString(System.Globalization.CultureInfo.InvariantCulture));
            contexts[annotation] = targets[original];
            return original.WithAdditionalAnnotations(annotation);
        });
        foreach (var pair in contexts)
        {
            if (root.GetAnnotatedNodes(pair.Key).FirstOrDefault() is not ExpressionStatementSyntax statement) continue;
            var call = statement.Expression is AssignmentExpressionSyntax assignment ? assignment.Right : statement.Expression;
            string name = FreeName(statement);
            var newline = statement.GetTrailingTrivia().LastOrDefault(t => t.IsKind(SyntaxKind.EndOfLineTrivia));
            if (!newline.IsKind(SyntaxKind.EndOfLineTrivia)) newline = SyntaxFactory.EndOfLine("\n");
            var indent = statement.GetLeadingTrivia().LastOrDefault(t => t.IsKind(SyntaxKind.WhitespaceTrivia));
            var declaration = SyntaxFactory.ParseStatement($"var {name} = {call.WithoutTrivia().ToFullString()};")
                .WithLeadingTrivia(statement.GetLeadingTrivia()).WithTrailingTrivia(newline);
            var release = SyntaxFactory.ParseStatement($"{pair.Value}.OnRelease((_, _) => {name}.Dispose());")
                .WithLeadingTrivia(indent.IsKind(SyntaxKind.WhitespaceTrivia) ? SyntaxFactory.TriviaList(indent) : SyntaxFactory.TriviaList())
                .WithTrailingTrivia(statement.GetTrailingTrivia());
            root = root.ReplaceNode(statement, new SyntaxNode[] { declaration, release });
        }
        return root;
    }

    /// <summary>"subscription", or "subscription2", ... when the member already declares or uses that name.</summary>
    static string FreeName(SyntaxNode statement)
    {
        var scope = statement.Ancestors().FirstOrDefault(a => a is MemberDeclarationSyntax) ?? statement.SyntaxTree.GetRoot();
        var taken = new HashSet<string>(scope.DescendantTokens().Where(t => t.IsKind(SyntaxKind.IdentifierToken)).Select(t => t.ValueText));
        string name = "subscription";
        for (int i = 2; taken.Contains(name); i++) name = "subscription" + i.ToString(System.Globalization.CultureInfo.InvariantCulture);
        return name;
    }
}
