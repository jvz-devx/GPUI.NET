using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CodeActions;
using Microsoft.CodeAnalysis.CodeFixes;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Gpx.Analyzers.CodeFixes;

/// <summary>Fixes GPX2001 by appending <c>cx.Notify();</c> as the last statement of the listener, callback or method, on its
/// <c>Context&lt;T&gt;</c> parameter. An expression body becomes a block. A discarded context parameter (<c>_</c>) is renamed to a
/// free name first. Offered only when the analyzer marked the body fixable: it returns void and has no explicit return, throw,
/// break or goto, so the appended statement runs on every path; and the expression body is a statement expression.
/// FixAll applies the fixes one by one, innermost body first, so a listener inside a fixed method is fixed too.</summary>
[ExportCodeFixProvider(LanguageNames.CSharp, Name = nameof(AppendNotifyCodeFix))]
public sealed class AppendNotifyCodeFix : CodeFixProvider
{
    /// <inheritdoc/>
    public override ImmutableArray<string> FixableDiagnosticIds { get; } = ImmutableArray.Create(GpxRules.RenderedStateWithoutNotify.Id);

    /// <inheritdoc/>
    public override FixAllProvider GetFixAllProvider() => FixAllProvider.Create(async (context, document, diagnostics) =>
    {
        var root = await document.GetSyntaxRootAsync(context.CancellationToken).ConfigureAwait(false);
        if (root is null) return document;
        return document.WithSyntaxRoot(Apply(root, diagnostics));
    });

    /// <inheritdoc/>
    public override async Task RegisterCodeFixesAsync(CodeFixContext context)
    {
        var root = await context.Document.GetSyntaxRootAsync(context.CancellationToken).ConfigureAwait(false);
        if (root is null) return;
        foreach (var diagnostic in context.Diagnostics)
        {
            if (Target(root, diagnostic) is not { } target) continue;
            string name = target.Name;
            context.RegisterCodeFix(CodeAction.Create($"Call {name}.Notify() after the change",
                _ => Task.FromResult(context.Document.WithSyntaxRoot(Apply(root, ImmutableArray.Create(diagnostic)))), "GPX2001.AppendNotify"), diagnostic);
        }
    }

    readonly struct Fix
    {
        public Fix(SyntaxNode function, string name, bool rename)
        {
            Function = function;
            Name = name;
            Rename = rename;
        }

        public SyntaxNode Function { get; }
        public string Name { get; }
        public bool Rename { get; }
    }

    /// <summary>The function to fix and the context name to notify, or null when the diagnostic is not fixable.</summary>
    static Fix? Target(SyntaxNode root, Diagnostic diagnostic)
    {
        if (!diagnostic.Properties.TryGetValue(RenderedStateWithoutNotifyAnalyzer.ContextProperty, out var context) || context is null ||
            diagnostic.AdditionalLocations.Count == 0)
            return null;
        var function = root.FindNode(diagnostic.AdditionalLocations[0].SourceSpan, getInnermostNodeForTie: true)
            .AncestorsAndSelf().FirstOrDefault(n => n is AnonymousFunctionExpressionSyntax or BaseMethodDeclarationSyntax);
        if (function is null) return null;
        bool rename = diagnostic.Properties.TryGetValue(RenderedStateWithoutNotifyAnalyzer.RenameProperty, out var flag) && flag == "true";
        var body = Body(function);
        if (body is ExpressionSyntax expression && !IsStatementExpression(expression)) return null;
        if (body is null || rename && ContextParameter(function, context) is null) return null;
        return new Fix(function, rename ? FreeName(function) : Identifiers.Escape(context), rename);
    }

    /// <summary>True for the expressions C# accepts as a statement (assignment, ++/--, call, object creation, await).</summary>
    static bool IsStatementExpression(ExpressionSyntax expression) => expression switch
    {
        AssignmentExpressionSyntax or InvocationExpressionSyntax or ObjectCreationExpressionSyntax or AwaitExpressionSyntax => true,
        PostfixUnaryExpressionSyntax postfix => postfix.IsKind(SyntaxKind.PostIncrementExpression) || postfix.IsKind(SyntaxKind.PostDecrementExpression),
        PrefixUnaryExpressionSyntax prefix => prefix.IsKind(SyntaxKind.PreIncrementExpression) || prefix.IsKind(SyntaxKind.PreDecrementExpression),
        ConditionalAccessExpressionSyntax access => access.WhenNotNull is InvocationExpressionSyntax or AssignmentExpressionSyntax,
        _ => false,
    };

    static SyntaxNode? Body(SyntaxNode function) => function switch
    {
        AnonymousFunctionExpressionSyntax lambda => (SyntaxNode?)lambda.Block ?? lambda.ExpressionBody,
        BaseMethodDeclarationSyntax method => (SyntaxNode?)method.Body ?? method.ExpressionBody?.Expression,
        _ => null,
    };

    /// <summary>The last parameter named <paramref name="name"/> (the context parameter comes last in Gpx callbacks).</summary>
    static ParameterSyntax? ContextParameter(SyntaxNode function, string name)
    {
        var parameters = function switch
        {
            ParenthesizedLambdaExpressionSyntax lambda => lambda.ParameterList.Parameters,
            AnonymousMethodExpressionSyntax method => method.ParameterList?.Parameters ?? default,
            SimpleLambdaExpressionSyntax simple => SyntaxFactory.SingletonSeparatedList(simple.Parameter),
            BaseMethodDeclarationSyntax method => method.ParameterList.Parameters,
            _ => default,
        };
        return parameters.LastOrDefault(p => p.Identifier.ValueText == name);
    }

    /// <summary>"cx", or "cx2", ... when the member already uses that name.</summary>
    static string FreeName(SyntaxNode function)
    {
        var scope = function.Ancestors().FirstOrDefault(a => a is MemberDeclarationSyntax) ?? function;
        var taken = new HashSet<string>(scope.DescendantTokens().Where(t => t.IsKind(SyntaxKind.IdentifierToken)).Select(t => t.ValueText));
        string name = "cx";
        for (int i = 2; taken.Contains(name); i++) name = "cx" + i.ToString(System.Globalization.CultureInfo.InvariantCulture);
        return name;
    }

    static SyntaxNode Apply(SyntaxNode root, ImmutableArray<Diagnostic> diagnostics)
    {
        var fixes = new List<(SyntaxAnnotation Annotation, Fix Fix, string Context)>();
        foreach (var diagnostic in diagnostics)
            if (Target(root, diagnostic) is { } fix && !fixes.Any(f => f.Fix.Function == fix.Function))
                fixes.Add((new SyntaxAnnotation(), fix, diagnostic.Properties[RenderedStateWithoutNotifyAnalyzer.ContextProperty]!));
        root = root.ReplaceNodes(fixes.Select(f => f.Fix.Function), (original, current) =>
            current.WithAdditionalAnnotations(fixes.First(f => f.Fix.Function == original).Annotation));
        // Innermost first: an outer function is found again by its annotation after its inner one was rewritten.
        foreach (var (annotation, fix, context) in fixes.OrderByDescending(f => f.Fix.Function.SpanStart))
        {
            var function = root.GetAnnotatedNodes(annotation).FirstOrDefault();
            if (function is null) continue;
            var rewritten = function;
            if (fix.Rename && ContextParameter(rewritten, context) is { } parameter)
                rewritten = rewritten.ReplaceNode(parameter, parameter.WithIdentifier(SyntaxFactory.Identifier(fix.Name).WithTriviaFrom(parameter.Identifier)));
            rewritten = Append(rewritten, fix.Name);
            root = root.ReplaceNode(function, rewritten);
        }
        return root;
    }

    static SyntaxNode Append(SyntaxNode function, string name)
    {
        var notify = SyntaxFactory.ParseStatement($"{name}.Notify();");
        switch (Body(function))
        {
            case BlockSyntax block:
            {
                var last = block.Statements.Last();
                var statement = notify.WithLeadingTrivia(last.GetLeadingTrivia().Where(t => t.IsKind(SyntaxKind.WhitespaceTrivia)))
                    .WithTrailingTrivia(last.GetTrailingTrivia());
                var trailing = last.GetTrailingTrivia().Any(t => t.IsKind(SyntaxKind.EndOfLineTrivia)) ? last.GetTrailingTrivia() : SyntaxFactory.TriviaList(SyntaxFactory.Space);
                var updated = block.WithStatements(block.Statements.Replace(last, last.WithTrailingTrivia(trailing)).Add(statement));
                return function.ReplaceNode(block, updated);
            }
            case ExpressionSyntax expression:
            {
                var block = SyntaxFactory.Block(
                        SyntaxFactory.ParseStatement(expression.WithoutTrivia().ToFullString() + ";").WithTrailingTrivia(SyntaxFactory.Space),
                        notify.WithTrailingTrivia(SyntaxFactory.Space))
                    // Explicit trivia: default tokens carry elastic trivia, which the code action's formatter turns into line breaks.
                    .WithOpenBraceToken(SyntaxFactory.Token(SyntaxFactory.TriviaList(), SyntaxKind.OpenBraceToken, SyntaxFactory.TriviaList(SyntaxFactory.Space)))
                    .WithCloseBraceToken(SyntaxFactory.Token(SyntaxFactory.TriviaList(), SyntaxKind.CloseBraceToken, SyntaxFactory.TriviaList()))
                    .WithLeadingTrivia(expression.GetLeadingTrivia()).WithTrailingTrivia(expression.GetTrailingTrivia());
                switch (function)
                {
                    case ParenthesizedLambdaExpressionSyntax lambda:
                        return lambda.WithExpressionBody(null).WithBlock(block);
                    case SimpleLambdaExpressionSyntax lambda:
                        return lambda.WithExpressionBody(null).WithBlock(block);
                    case MethodDeclarationSyntax method:
                        var arrow = method.ExpressionBody!;
                        var semicolon = method.SemicolonToken;
                        return method.WithExpressionBody(null).WithSemicolonToken(default)
                            .WithBody(block.WithLeadingTrivia(arrow.GetLeadingTrivia()).WithTrailingTrivia(semicolon.TrailingTrivia));
                    default:
                        return function;
                }
            }
            default:
                return function;
        }
    }
}
