using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CodeActions;
using Microsoft.CodeAnalysis.CodeFixes;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Operations;

namespace Gpx.Analyzers.CodeFixes;

/// <summary>Fixes GPX1003 by moving the entity into <c>Window.UseState</c>, which keeps one entity per render position and releases
/// it when that position is no longer rendered:
/// <list type="bullet">
/// <item><c>cx.New(() =&gt; v)</c> becomes <c>window.UseState(cx, () =&gt; v)</c>;</item>
/// <item><c>cx.New&lt;T&gt;(c =&gt; v)</c> becomes <c>window.UseState&lt;T&gt;(cx, (_, c) =&gt; v)</c>.</item>
/// </list>
/// Offered only when Render's <c>Window</c> parameter has a name, the receiver is explicit, and a context builder is a lambda
/// without explicit parameter types. The entity's lifetime changes from "until the owner is released" to "while rendered", which is
/// what a per-render entity means, but each site is a decision, so there is no Fix All.</summary>
[ExportCodeFixProvider(LanguageNames.CSharp, Name = nameof(EntityPerRenderCodeFix))]
public sealed class EntityPerRenderCodeFix : CodeFixProvider
{
    /// <inheritdoc/>
    public override ImmutableArray<string> FixableDiagnosticIds { get; } = ImmutableArray.Create(GpxRules.EntityPerRender.Id);

    /// <inheritdoc/>
    public override FixAllProvider? GetFixAllProvider() => null;

    /// <inheritdoc/>
    public override async Task RegisterCodeFixesAsync(CodeFixContext context)
    {
        var document = context.Document;
        var root = await document.GetSyntaxRootAsync(context.CancellationToken).ConfigureAwait(false);
        var model = await document.GetSemanticModelAsync(context.CancellationToken).ConfigureAwait(false);
        if (root is null || model is null || GpxSymbols.TryCreate(model.Compilation) is not { } gpx) return;
        foreach (var diagnostic in context.Diagnostics)
        {
            if (!diagnostic.Properties.TryGetValue(EntityPerRenderAnalyzer.WindowProperty, out var window) || window is null) continue;
            if (root.FindNode(diagnostic.Location.SourceSpan, getInnermostNodeForTie: true).FirstAncestorOrSelf<InvocationExpressionSyntax>() is not { } invocation ||
                invocation.Expression is not MemberAccessExpressionSyntax { Expression: var receiver } ||
                model.GetOperation(invocation, context.CancellationToken) is not IInvocationOperation call || call.Arguments.Length != 1)
                continue;
            if (Rewrite(invocation, receiver, call, window, gpx, model) is not { } replacement) continue;
            context.RegisterCodeFix(CodeAction.Create($"Use {window}.UseState", _ =>
                Task.FromResult(document.WithSyntaxRoot(root.ReplaceNode(invocation, replacement.WithTriviaFrom(invocation)))), "GPX1003.UseState"), diagnostic);
        }
    }

    static ExpressionSyntax? Rewrite(InvocationExpressionSyntax invocation, ExpressionSyntax receiver, IInvocationOperation call, string window, GpxSymbols gpx, SemanticModel model)
    {
        var builder = invocation.ArgumentList.Arguments[0].Expression;
        bool takesContext = call.TargetMethod.Parameters[0].Type is INamedTypeSymbol { TypeArguments.Length: 2 } func && gpx.IsContext(func.TypeArguments[0]);
        string typeArguments = invocation.Expression is MemberAccessExpressionSyntax { Name: GenericNameSyntax generic } ? generic.TypeArgumentList.ToString() : "";
        string builderText = builder.ToString();
        if (takesContext)
        {
            // Func<Window, Context<T>, T>: T cannot be inferred from the lambda, so it is spelled out.
            ParameterSyntax? parameter = builder switch
            {
                SimpleLambdaExpressionSyntax simple => simple.Parameter,
                ParenthesizedLambdaExpressionSyntax { ParameterList.Parameters.Count: 1 } parenthesized => parenthesized.ParameterList.Parameters[0],
                _ => null,
            };
            if (parameter is null || parameter.Type is not null || builder is not LambdaExpressionSyntax { AsyncKeyword.RawKind: 0 } lambda) return null;
            string modifiers = lambda.Modifiers.Count == 0 ? "" : lambda.Modifiers.ToString() + " ";
            builderText = $"{modifiers}(_, {parameter.Identifier.Text}) => {lambda.Body}";
            typeArguments = $"<{call.TargetMethod.TypeArguments[0].ToMinimalDisplayString(model, invocation.SpanStart)}>";
        }
        return SyntaxFactory.ParseExpression($"{window}.UseState{typeArguments}({receiver.WithoutTrivia()}, {builderText})");
    }
}
