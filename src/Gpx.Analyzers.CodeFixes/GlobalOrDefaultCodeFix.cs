using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CodeActions;
using Microsoft.CodeAnalysis.CodeFixes;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Gpx.Analyzers.CodeFixes;

/// <summary>Fixes GPX8004 by creating the global on first read: <c>app.Global&lt;Prefs&gt;()</c> becomes
/// <c>app.GlobalOrDefault&lt;Prefs&gt;(() =&gt; new Prefs())</c>. Offered only for <c>Global&lt;G&gt;()</c> with an explicit type argument,
/// when <c>G</c> is a non-abstract class with a parameterless constructor the calling code can use (the analyzer checks that).
/// <c>UpdateGlobal</c> has no fix: where the global should be set is the author's choice.</summary>
[ExportCodeFixProvider(LanguageNames.CSharp, Name = nameof(GlobalOrDefaultCodeFix))]
public sealed class GlobalOrDefaultCodeFix : CodeFixProvider
{
    const string EquivalenceKey = "GPX8004.GlobalOrDefault";

    /// <inheritdoc/>
    public override ImmutableArray<string> FixableDiagnosticIds { get; } = ImmutableArray.Create(GpxRules.GlobalNeverSet.Id);

    /// <inheritdoc/>
    public override FixAllProvider GetFixAllProvider() => WellKnownFixAllProviders.BatchFixer;

    /// <inheritdoc/>
    public override async Task RegisterCodeFixesAsync(CodeFixContext context)
    {
        var root = await context.Document.GetSyntaxRootAsync(context.CancellationToken).ConfigureAwait(false);
        if (root is null) return;
        foreach (var diagnostic in context.Diagnostics)
        {
            if (!diagnostic.Properties.ContainsKey(GlobalNeverSetAnalyzer.CanCreateProperty)) continue;
            if (root.FindNode(diagnostic.Location.SourceSpan, getInnermostNodeForTie: true) is not GenericNameSyntax { TypeArgumentList.Arguments.Count: 1 } name ||
                Invocation(name) is not { ArgumentList.Arguments.Count: 0 } invocation)
                continue;
            var type = name.TypeArgumentList.Arguments[0].WithoutTrivia().ToString();
            context.RegisterCodeFix(CodeAction.Create($"Use GlobalOrDefault(() => new {type}())", _ =>
            {
                var fixedCall = invocation.ReplaceNode(name, name.WithIdentifier(SyntaxFactory.Identifier("GlobalOrDefault").WithTriviaFrom(name.Identifier)))
                    .WithArgumentList(SyntaxFactory.ParseArgumentList($"(() => new {type}())").WithTriviaFrom(invocation.ArgumentList));
                return Task.FromResult(context.Document.WithSyntaxRoot(root.ReplaceNode(invocation, fixedCall)));
            }, EquivalenceKey), diagnostic);
        }
    }

    /// <summary>The call whose method name is <paramref name="name"/>: <c>app.Global&lt;G&gt;()</c>, <c>app?.Global&lt;G&gt;()</c> or
    /// <c>Global&lt;G&gt;()</c>.</summary>
    static InvocationExpressionSyntax? Invocation(GenericNameSyntax name) => name.Parent switch
    {
        InvocationExpressionSyntax call when call.Expression == name => call,
        MemberAccessExpressionSyntax access when access.Name == name => access.Parent as InvocationExpressionSyntax,
        MemberBindingExpressionSyntax binding when binding.Name == name => binding.Parent as InvocationExpressionSyntax,
        _ => null,
    };
}
