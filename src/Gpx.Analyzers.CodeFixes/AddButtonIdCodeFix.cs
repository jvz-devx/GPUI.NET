using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CodeActions;
using Microsoft.CodeAnalysis.CodeFixes;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Gpx.Analyzers.CodeFixes;

/// <summary>Fixes GPX6009 by appending <c>.Id("save-2")</c> to the repeated button (<c>Kit.Button("Save").Id("save-2")</c>): the
/// label in kebab case and the button's position, kept distinct from the other literal ids in the type. No Fix All: the id is a
/// user-facing name, and the author should pick which of the buttons keeps the default.</summary>
[ExportCodeFixProvider(LanguageNames.CSharp, Name = nameof(AddButtonIdCodeFix))]
public sealed class AddButtonIdCodeFix : CodeFixProvider
{
    /// <inheritdoc/>
    public override ImmutableArray<string> FixableDiagnosticIds { get; } = ImmutableArray.Create(GpxRules.DuplicateButtonLabel.Id);

    /// <inheritdoc/>
    public override FixAllProvider? GetFixAllProvider() => null;

    /// <inheritdoc/>
    public override async Task RegisterCodeFixesAsync(CodeFixContext context)
    {
        var document = context.Document;
        var root = await document.GetSyntaxRootAsync(context.CancellationToken).ConfigureAwait(false);
        if (root is null) return;
        foreach (var diagnostic in context.Diagnostics)
        {
            if (diagnostic.Properties.ContainsKey(DuplicateButtonLabelAnalyzer.LocalProperty)) continue;
            var node = root.FindNode(diagnostic.Location.SourceSpan, getInnermostNodeForTie: true);
            // The diagnostic covers `new Button(...)` itself, or the `Button` name of `Kit.Button(...)`.
            ExpressionSyntax? created = node as ObjectCreationExpressionSyntax ?? (ExpressionSyntax?)node.FirstAncestorOrSelf<InvocationExpressionSyntax>();
            if (created is not (InvocationExpressionSyntax { ArgumentList.Arguments.Count: 1 } or ObjectCreationExpressionSyntax { ArgumentList.Arguments.Count: 1 })) continue;
            var argument = created is InvocationExpressionSyntax invocation ? invocation.ArgumentList.Arguments[0] : ((ObjectCreationExpressionSyntax)created).ArgumentList!.Arguments[0];
            if (argument.Expression is not LiteralExpressionSyntax { Token.Value: string label }) continue;
            if (!diagnostic.Properties.TryGetValue(DuplicateButtonLabelAnalyzer.IndexProperty, out var indexText) || !int.TryParse(indexText, out int index)) continue;
            string kebab = IdText.Kebab(label);
            string name = IdNames.Unique(kebab.Length > 0 ? kebab : "button", created, startAt: index);
            var replacement = SyntaxFactory.InvocationExpression(
                    SyntaxFactory.MemberAccessExpression(SyntaxKind.SimpleMemberAccessExpression, created.WithoutTrailingTrivia(), SyntaxFactory.IdentifierName("Id")),
                    SyntaxFactory.ArgumentList(SyntaxFactory.SingletonSeparatedList(SyntaxFactory.Argument(
                        SyntaxFactory.LiteralExpression(SyntaxKind.StringLiteralExpression, SyntaxFactory.Literal(name))))))
                .WithTrailingTrivia(created.GetTrailingTrivia());
            context.RegisterCodeFix(CodeAction.Create($"Add .Id(\"{name}\")",
                _ => Task.FromResult(document.WithSyntaxRoot(root.ReplaceNode(created, replacement))), "GPX6009.AddId"), diagnostic);
        }
    }
}
