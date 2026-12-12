namespace Gpx.Analyzers.CodeFixes;

/// <summary>Fixes GPX5002 by passing the member's own <c>Context&lt;T&gt;</c> to <c>SurfaceSource.Create</c>, so the overload that disposes
/// the source when that entity is released binds: <c>SurfaceSource.Create(app)</c> or <c>SurfaceSource.Create((App)cx)</c> becomes
/// <c>SurfaceSource.Create(cx)</c>. The analyzer names the parameter only when the call is directly in the member body, so no lambda
/// parameter can shadow it; no fix otherwise.</summary>
[ExportCodeFixProvider(LanguageNames.CSharp, Name = nameof(SurfaceSourceContextCodeFix))]
public sealed class SurfaceSourceContextCodeFix : CodeFixProvider
{
    /// <inheritdoc/>
    public override ImmutableArray<string> FixableDiagnosticIds { get; } = ImmutableArray.Create(GpxRules.UndisposedSurfaceSource.Id);

    /// <inheritdoc/>
    public override FixAllProvider GetFixAllProvider() => WellKnownFixAllProviders.BatchFixer;

    /// <inheritdoc/>
    public override Task RegisterCodeFixesAsync(CodeFixContext context) =>
        context.ForEachAsync("GPX5002.UseContext", static site =>
        {
            if (!site.Diagnostic.Properties.TryGetValue(UndisposedSurfaceSourceAnalyzer.ContextProperty, out var expression) || expression is null ||
                site.Invocation is not { } call ||
                call.ArgumentList.Arguments.FirstOrDefault(a => a.NameColon is null || a.NameColon.Name.Identifier.ValueText == "cx") is not { } first)
                return;
            var replacement = first.WithExpression(Identifiers.Name(expression).WithTriviaFrom(first.Expression));
            site.Replace($"Create the source with {Identifiers.Escape(expression)}, which disposes it on release", first, replacement);
        });
}
