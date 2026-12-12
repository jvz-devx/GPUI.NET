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
    public override Task RegisterCodeFixesAsync(CodeFixContext context) =>
        context.ForEachAsync("GPX5001.RegisterOnContext", static (site, model) =>
        {
            if (!site.Diagnostic.Properties.TryGetValue(OwnerlessRegistrationAnalyzer.ContextProperty, out var cx) || cx is null) return;
            if (site.Invocation is not
                { Expression: MemberAccessExpressionSyntax access }) return;
            // ThemeExtensions.ObserveTheme(app, ...): the expression before the dot is a type, not the receiver.
            if (model.GetSymbolInfo(access.Expression, site.Cancellation).Symbol is ITypeSymbol) return;
            var receiver = Identifiers.Name(cx).WithTriviaFrom(access.Expression);
            SyntaxNode target = access.Expression, replacement = receiver;
            if (site.Diagnostic.Properties.TryGetValue(OwnerlessRegistrationAnalyzer.MethodProperty, out var method) && method is not null)
            {
                // cx.SystemWindowTabs.Observe(f) -> cx.ObserveSystemWindowTabs(f): replace the whole member access.
                target = access;
                replacement = access.WithExpression(receiver).WithName(SyntaxFactory.IdentifierName(method).WithTriviaFrom(access.Name));
            }
            site.Replace($"Register it through {Identifiers.Escape(cx)}, so it ends when the entity is released", target, replacement);
        });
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
