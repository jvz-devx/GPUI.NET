using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CodeActions;
using Microsoft.CodeAnalysis.CodeFixes;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Gpx.Analyzers.CodeFixes;

/// <summary>Fixes GPX5001 for a dropped Subscription made on the root App by registering it through the entity's context instead:
/// <c>app.ObserveGlobal&lt;G&gt;(...)</c> becomes <c>cx.ObserveGlobal&lt;G&gt;(...)</c>. A registration made through a <c>Context&lt;T&gt;</c> is
/// owned by the entity and ends when it is released. <c>x.SystemWindowTabs.Observe(...)</c>, which has no owner on any receiver,
/// becomes <c>cx.ObserveSystemWindowTabs(...)</c>. The context is the member's own <c>Context&lt;T&gt;</c> parameter; the analyzer
/// offers it only when the call is directly in the member body, so no lambda parameter can shadow the name. No fix for the
/// permanent action registrations, or for a call written as a static method call.</summary>
[ExportCodeFixProvider(LanguageNames.CSharp, Name = nameof(RegisterOnContextCodeFix))]
public sealed class RegisterOnContextCodeFix : CodeFixProvider
{
    /// <inheritdoc/>
    public override ImmutableArray<string> FixableDiagnosticIds { get; } = ImmutableArray.Create(GpxRules.OwnerlessRegistration.Id);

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
            if (!diagnostic.Properties.TryGetValue(OwnerlessRegistrationAnalyzer.ContextProperty, out var cx) || cx is null) continue;
            if (root.FindNode(diagnostic.Location.SourceSpan, getInnermostNodeForTie: true)?.FirstAncestorOrSelf<InvocationExpressionSyntax>() is not
                { Expression: MemberAccessExpressionSyntax access }) continue;
            // ThemeExtensions.ObserveTheme(app, ...): the expression before the dot is a type, not the receiver.
            if (model.GetSymbolInfo(access.Expression, context.CancellationToken).Symbol is ITypeSymbol) continue;
            var receiver = Identifiers.Name(cx).WithTriviaFrom(access.Expression);
            SyntaxNode target = access.Expression, replacement = receiver;
            if (diagnostic.Properties.TryGetValue(OwnerlessRegistrationAnalyzer.MethodProperty, out var method) && method is not null)
            {
                // cx.SystemWindowTabs.Observe(f) -> cx.ObserveSystemWindowTabs(f): replace the whole member access.
                target = access;
                replacement = access.WithExpression(receiver).WithName(SyntaxFactory.IdentifierName(method).WithTriviaFrom(access.Name));
            }
            context.RegisterCodeFix(CodeAction.Create($"Register it through {Identifiers.Escape(cx)}, so it ends when the entity is released",
                _ => Task.FromResult(context.Document.WithSyntaxRoot(root.ReplaceNode(target, replacement))), "GPX5001.RegisterOnContext"), diagnostic);
        }
    }
}

/// <summary>Identifier helpers shared by the code fixes.</summary>
internal static class Identifiers
{
    /// <summary>The name as C# source: <c>@event</c> for a parameter named <c>event</c>.</summary>
    public static string Escape(string name) =>
        SyntaxFacts.GetKeywordKind(name) != SyntaxKind.None ? "@" + name : name;

    /// <summary>An identifier name for <paramref name="name"/>, as a verbatim identifier (<c>@event</c>) when it is a keyword.
    /// <c>SyntaxFactory.IdentifierName("@event")</c> would make a token whose value is the text with the <c>@</c>.</summary>
    public static IdentifierNameSyntax Name(string name) =>
        SyntaxFacts.GetKeywordKind(name) != SyntaxKind.None
            ? SyntaxFactory.IdentifierName(SyntaxFactory.VerbatimIdentifier(default, name, name, default))
            : SyntaxFactory.IdentifierName(name);
}
