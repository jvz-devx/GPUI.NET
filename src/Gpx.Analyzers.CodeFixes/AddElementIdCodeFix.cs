using System.Collections.Immutable;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CodeActions;
using Microsoft.CodeAnalysis.CodeFixes;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Operations;

namespace Gpx.Analyzers.CodeFixes;

/// <summary>Fixes GPX6006 by inserting <c>.Id("name")</c> right after the chain's root (<c>Ui.Div().Id("save").Child("Save").OnClick(...)</c>).
/// The name is the first string literal passed to <c>.Child(...)</c> in the chain, in kebab case, else the enclosing member's name and
/// the line; a suffix keeps it distinct from the other literal <c>.Id(...)</c> names in the type. No fix inside a loop, lambda or local
/// function: every element built there would get the same id, and siblings would then share their state. No FixAll either, because ids
/// are user-facing names the author should review one by one.</summary>
[ExportCodeFixProvider(LanguageNames.CSharp, Name = nameof(AddElementIdCodeFix))]
public sealed class AddElementIdCodeFix : CodeFixProvider
{
    /// <inheritdoc/>
    public override ImmutableArray<string> FixableDiagnosticIds { get; } = ImmutableArray.Create(GpxRules.MissingElementId.Id);

    /// <inheritdoc/>
    public override FixAllProvider? GetFixAllProvider() => null;

    /// <inheritdoc/>
    public override async Task RegisterCodeFixesAsync(CodeFixContext context)
    {
        var document = context.Document;
        var root = await document.GetSyntaxRootAsync(context.CancellationToken).ConfigureAwait(false);
        var model = await document.GetSemanticModelAsync(context.CancellationToken).ConfigureAwait(false);
        if (root is null || model is null || RenderPhaseSymbols.TryCreate(model.Compilation) is not { } symbols) return;
        foreach (var diagnostic in context.Diagnostics)
        {
            var invocation = root.FindNode(diagnostic.Location.SourceSpan, getInnermostNodeForTie: true).FirstAncestorOrSelf<InvocationExpressionSyntax>();
            if (invocation is null || model.GetOperation(invocation, context.CancellationToken) is not IInvocationOperation call) continue;
            if (new ElementChains(symbols).Find(call) is not { } chain || chain.Root.Syntax is not ExpressionSyntax rootSyntax) continue;
            if (InRepeatedScope(rootSyntax)) continue;
            string name = Name(chain, rootSyntax, model);
            var replacement = SyntaxFactory.InvocationExpression(
                    SyntaxFactory.MemberAccessExpression(SyntaxKind.SimpleMemberAccessExpression, rootSyntax.WithoutTrailingTrivia(), SyntaxFactory.IdentifierName("Id")),
                    SyntaxFactory.ArgumentList(SyntaxFactory.SingletonSeparatedList(SyntaxFactory.Argument(
                        SyntaxFactory.LiteralExpression(SyntaxKind.StringLiteralExpression, SyntaxFactory.Literal(name))))))
                .WithTrailingTrivia(rootSyntax.GetTrailingTrivia());
            context.RegisterCodeFix(CodeAction.Create($"Add .Id(\"{name}\")",
                _ => Task.FromResult(document.WithSyntaxRoot(root.ReplaceNode(rootSyntax, replacement))), "GPX6006.AddId"), diagnostic);
        }
    }

    /// <summary>True inside a loop, lambda, anonymous method or local function of the member: the element may be built more than once.</summary>
    static bool InRepeatedScope(SyntaxNode node)
    {
        for (var current = node.Parent; current is not null and not MemberDeclarationSyntax; current = current.Parent)
            if (current is ForStatementSyntax or CommonForEachStatementSyntax or WhileStatementSyntax or DoStatementSyntax
                or AnonymousFunctionExpressionSyntax or LocalFunctionStatementSyntax)
                return true;
        return false;
    }

    static string Name(MissingIdChain chain, ExpressionSyntax rootSyntax, SemanticModel model)
    {
        string? name = null;
        foreach (var call in chain.Calls)
            if (call.TargetMethod.Name == "Child")
                foreach (var argument in call.Arguments)
                    if (argument.Value.ConstantValue is { HasValue: true, Value: string text } && Kebab(text) is { Length: > 0 } kebab) { name = kebab; break; }
                    else if (argument.Value is IConversionOperation { Operand.ConstantValue: { HasValue: true, Value: string inner } } && Kebab(inner) is { Length: > 0 } k) { name = k; break; }
        if (name is null)
        {
            var member = rootSyntax.FirstAncestorOrSelf<MemberDeclarationSyntax>();
            string owner = member is null ? "element" : Kebab(model.GetDeclaredSymbol(member)?.Name ?? "element");
            name = $"{(owner.Length > 0 ? owner : "element")}-{rootSyntax.GetLocation().GetLineSpan().StartLinePosition.Line + 1}";
        }
        // Keep it distinct from the literal ids already in the type.
        var used = new HashSet<string>(StringComparer.Ordinal);
        if (rootSyntax.FirstAncestorOrSelf<TypeDeclarationSyntax>() is { } type)
            foreach (var invocation in type.DescendantNodes().OfType<InvocationExpressionSyntax>())
                if (invocation.Expression is MemberAccessExpressionSyntax { Name.Identifier.ValueText: "Id" } &&
                    invocation.ArgumentList.Arguments.Count == 1 &&
                    invocation.ArgumentList.Arguments[0].Expression is LiteralExpressionSyntax { Token.Value: string existing })
                    used.Add(existing);
        string unique = name;
        for (int i = 2; used.Contains(unique); i++) unique = $"{name}-{i}";
        return unique;
    }

    /// <summary>"Save draft!" becomes "save-draft"; at most 32 characters.</summary>
    static string Kebab(string text)
    {
        var builder = new StringBuilder();
        bool dash = false;
        for (int i = 0; i < text.Length && builder.Length < 32; i++)
        {
            char c = text[i];
            if (char.IsLetterOrDigit(c) && c < 128)
            {
                if (char.IsUpper(c) && i > 0 && char.IsLower(text[i - 1]) && builder.Length > 0) dash = true;
                if (dash && builder.Length > 0) builder.Append('-');
                builder.Append(char.ToLowerInvariant(c));
                dash = false;
            }
            else dash = true;
        }
        return builder.ToString();
    }
}
