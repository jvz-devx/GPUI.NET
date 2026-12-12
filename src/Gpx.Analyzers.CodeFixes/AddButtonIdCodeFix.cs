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
    public override Task RegisterCodeFixesAsync(CodeFixContext context) =>
        context.ForEachAsync("GPX6009.AddId", static site =>
        {
            if (site.Diagnostic.Properties.ContainsKey(DuplicateButtonLabelAnalyzer.LocalProperty)) return;
            var node = site.Node;
            // The diagnostic covers `new Button(...)` itself, or the `Button` name of `Kit.Button(...)`.
            ExpressionSyntax? created = node as ObjectCreationExpressionSyntax ?? (ExpressionSyntax?)node.FirstAncestorOrSelf<InvocationExpressionSyntax>();
            if (created is not (InvocationExpressionSyntax { ArgumentList.Arguments.Count: 1 } or ObjectCreationExpressionSyntax { ArgumentList.Arguments.Count: 1 })) return;
            var argument = created is InvocationExpressionSyntax invocation ? invocation.ArgumentList.Arguments[0] : ((ObjectCreationExpressionSyntax)created).ArgumentList!.Arguments[0];
            if (argument.Expression is not LiteralExpressionSyntax { Token.Value: string label }) return;
            if (!site.Diagnostic.Properties.TryGetValue(DuplicateButtonLabelAnalyzer.IndexProperty, out var indexText) || !int.TryParse(indexText, out int index)) return;
            string kebab = IdText.Kebab(label);
            string name = IdNames.Unique(kebab.Length > 0 ? kebab : "button", created, startAt: index);
            site.AddId(created, name);
        });
}
