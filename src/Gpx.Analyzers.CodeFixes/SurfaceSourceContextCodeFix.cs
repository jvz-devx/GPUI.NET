using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CodeActions;
using Microsoft.CodeAnalysis.CodeFixes;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Gpx.Analyzers.CodeFixes;

/// <summary>Fixes GPX5002 by passing a <c>Context&lt;T&gt;</c> to <c>SurfaceSource.Create</c>, so the overload that disposes the source on
/// entity release binds: <c>SurfaceSource.Create((App)cx)</c> becomes <c>SurfaceSource.Create(cx)</c>, and in an entity member with a
/// <c>Context&lt;T&gt;</c> parameter for its own type, <c>SurfaceSource.Create(app)</c> becomes <c>SurfaceSource.Create(cx)</c>. The analyzer
/// names the context in the diagnostic's properties; no fix when it found none.</summary>
[ExportCodeFixProvider(LanguageNames.CSharp, Name = nameof(SurfaceSourceContextCodeFix))]
public sealed class SurfaceSourceContextCodeFix : CodeFixProvider
{
    /// <inheritdoc/>
    public override ImmutableArray<string> FixableDiagnosticIds { get; } = ImmutableArray.Create(GpxRules.UndisposedSurfaceSource.Id);

    /// <inheritdoc/>
    public override FixAllProvider GetFixAllProvider() => WellKnownFixAllProviders.BatchFixer;

    /// <inheritdoc/>
    public override async Task RegisterCodeFixesAsync(CodeFixContext context)
    {
        var root = await context.Document.GetSyntaxRootAsync(context.CancellationToken).ConfigureAwait(false);
        if (root is null) return;
        foreach (var diagnostic in context.Diagnostics)
        {
            if (!diagnostic.Properties.TryGetValue(UndisposedSurfaceSourceAnalyzer.ContextProperty, out var expression) || expression is null ||
                root.FindNode(diagnostic.Location.SourceSpan, getInnermostNodeForTie: true)?.FirstAncestorOrSelf<InvocationExpressionSyntax>() is not { } call ||
                call.ArgumentList.Arguments.FirstOrDefault(a => a.NameColon is null || a.NameColon.Name.Identifier.ValueText == "cx") is not { } first)
                continue;
            var replacement = first.WithExpression(SyntaxFactory.ParseExpression(expression).WithTriviaFrom(first.Expression));
            context.RegisterCodeFix(CodeAction.Create($"Create the source with {expression}, which disposes it on release",
                _ => Task.FromResult(context.Document.WithSyntaxRoot(root.ReplaceNode(first, replacement))), "GPX5002.UseContext"), diagnostic);
        }
    }
}
