using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CodeActions;
using Microsoft.CodeAnalysis.CodeFixes;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Operations;

namespace Gpx.Analyzers.CodeFixes;

/// <summary>Fixes GPX3002 inside a Spawn body by removing <c>.ConfigureAwait(false)</c> from every await that reaches the diagnostic
/// (its additional locations), so the continuation resumes on the main thread. Not offered outside Spawn: there, the await's context is
/// not known to be the main thread. FixAll removes each such call once.</summary>
[ExportCodeFixProvider(LanguageNames.CSharp, Name = nameof(RemoveConfigureAwaitCodeFix))]
public sealed class RemoveConfigureAwaitCodeFix : CodeFixProvider
{
    const string EquivalenceKey = "GPX3002.RemoveConfigureAwait";

    /// <inheritdoc/>
    public override ImmutableArray<string> FixableDiagnosticIds { get; } = ImmutableArray.Create(GpxRules.ConfigureAwaitFalse.Id);

    /// <inheritdoc/>
    public override FixAllProvider GetFixAllProvider() => FixAll.Instance;

    /// <inheritdoc/>
    public override async Task RegisterCodeFixesAsync(CodeFixContext context)
    {
        var root = await context.Document.GetSyntaxRootAsync(context.CancellationToken).ConfigureAwait(false);
        if (root is null) return;
        foreach (var diagnostic in context.Diagnostics)
        {
            var calls = Calls(root, [diagnostic]);
            if (calls.Count == 0) continue;
            context.RegisterCodeFix(CodeAction.Create("Remove ConfigureAwait(false)",
                _ => Task.FromResult(context.Document.WithSyntaxRoot(Remove(root, calls))), EquivalenceKey), diagnostic);
        }
    }

    /// <summary>The <c>x.ConfigureAwait(false)</c> calls behind fixable diagnostics (Spawn bodies only).</summary>
    static List<InvocationExpressionSyntax> Calls(SyntaxNode root, IEnumerable<Diagnostic> diagnostics) =>
        diagnostics.Where(d => d.Properties.ContainsKey(ConfigureAwaitAnalyzer.SpawnProperty))
            .SelectMany(d => d.AdditionalLocations)
            .Select(l => root.FindNode(l.SourceSpan, getInnermostNodeForTie: true))
            .OfType<InvocationExpressionSyntax>()
            .Where(c => c.Expression is MemberAccessExpressionSyntax)
            .Distinct().ToList();

    static SyntaxNode Remove(SyntaxNode root, IEnumerable<InvocationExpressionSyntax> calls) =>
        root.ReplaceNodes(calls, (original, _) => ((MemberAccessExpressionSyntax)original.Expression).Expression.WithTriviaFrom(original));

    sealed class FixAll : DocumentBasedFixAllProvider
    {
        public static readonly FixAll Instance = new();

        protected override async Task<Document?> FixAllAsync(FixAllContext context, Document document, ImmutableArray<Diagnostic> diagnostics)
        {
            var root = await document.GetSyntaxRootAsync(context.CancellationToken).ConfigureAwait(false);
            if (root is null) return document;
            var calls = Calls(root, diagnostics);
            return calls.Count == 0 ? document : document.WithSyntaxRoot(Remove(root, calls));
        }
    }
}

/// <summary>Fixes GPX4002 for the void <c>weak.Update(app, f)</c> statement: <c>weak.TryUpdate(app, f)</c> does nothing when the entity
/// is gone instead of throwing. <c>Update&lt;R&gt;</c> and <c>Read</c> have no Try form, so they get no fix.</summary>
[ExportCodeFixProvider(LanguageNames.CSharp, Name = nameof(UseTryUpdateCodeFix))]
public sealed class UseTryUpdateCodeFix : CodeFixProvider
{
    const string EquivalenceKey = "GPX4002.UseTryUpdate";

    /// <inheritdoc/>
    public override ImmutableArray<string> FixableDiagnosticIds { get; } = ImmutableArray.Create(GpxRules.WeakAfterAwait.Id);

    /// <inheritdoc/>
    public override FixAllProvider GetFixAllProvider() => WellKnownFixAllProviders.BatchFixer;

    /// <inheritdoc/>
    public override async Task RegisterCodeFixesAsync(CodeFixContext context)
    {
        var root = await context.Document.GetSyntaxRootAsync(context.CancellationToken).ConfigureAwait(false);
        if (root is null) return;
        foreach (var diagnostic in context.Diagnostics)
        {
            if (!diagnostic.Properties.ContainsKey(WeakAfterAwaitAnalyzer.TryUpdateProperty) ||
                root.FindNode(diagnostic.Location.SourceSpan, getInnermostNodeForTie: true) is not SimpleNameSyntax name)
                continue;
            context.RegisterCodeFix(CodeAction.Create("Use TryUpdate",
                _ => Task.FromResult(context.Document.WithSyntaxRoot(root.ReplaceNode(name, SyntaxFactory.IdentifierName("TryUpdate").WithTriviaFrom(name)))),
                EquivalenceKey), diagnostic);
        }
    }
}

/// <summary>Fixes GPX4003 for a window or window handle used as a statement: wraps it in <c>if (!w.IsClosed) ...</c> or
/// <c>if (h.IsOpen) ...</c>. Only for a statement directly in a block, so no <c>else</c> can attach to the new <c>if</c>. Captured
/// entities get no fix: an <c>IsReleased</c> check does not cover the other ways Update throws; capture a WeakEntity and use
/// TryUpdate instead.</summary>
[ExportCodeFixProvider(LanguageNames.CSharp, Name = nameof(GuardOpenCodeFix))]
public sealed class GuardOpenCodeFix : CodeFixProvider
{
    const string EquivalenceKey = "GPX4003.GuardOpen";

    /// <inheritdoc/>
    public override ImmutableArray<string> FixableDiagnosticIds { get; } = ImmutableArray.Create(GpxRules.StrongAfterAwait.Id);

    /// <inheritdoc/>
    public override FixAllProvider GetFixAllProvider() => WellKnownFixAllProviders.BatchFixer;

    /// <inheritdoc/>
    public override async Task RegisterCodeFixesAsync(CodeFixContext context)
    {
        var root = await context.Document.GetSyntaxRootAsync(context.CancellationToken).ConfigureAwait(false);
        if (root is null) return;
        foreach (var diagnostic in context.Diagnostics)
        {
            if (!diagnostic.Properties.TryGetValue(StrongAfterAwaitAnalyzer.GuardProperty, out var guard) || diagnostic.AdditionalLocations.Count != 1 ||
                root.FindNode(diagnostic.Location.SourceSpan).FirstAncestorOrSelf<ExpressionStatementSyntax>() is not { Parent: BlockSyntax } statement)
                continue;
            string target = root.FindNode(diagnostic.AdditionalLocations[0].SourceSpan, getInnermostNodeForTie: true).ToString();
            string condition = guard == "IsOpen" ? $"{target}.IsOpen" : $"!{target}.IsClosed";
            var guarded = SyntaxFactory.ParseStatement($"if ({condition}) {statement.WithoutLeadingTrivia().ToFullString()}")
                .WithLeadingTrivia(statement.GetLeadingTrivia());
            context.RegisterCodeFix(CodeAction.Create($"Check {condition} first",
                _ => Task.FromResult(context.Document.WithSyntaxRoot(root.ReplaceNode(statement, guarded))), EquivalenceKey), diagnostic);
        }
    }
}
