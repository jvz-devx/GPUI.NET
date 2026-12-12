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
    public override Task RegisterCodeFixesAsync(CodeFixContext context) =>
        context.ForEachAsync("GPX6006.AddId", static (site, model) =>
        {
            if (RenderPhaseSymbols.TryCreate(model.Compilation) is not { } symbols) return;
            var invocation = site.Invocation;
            if (invocation is null || model.GetOperation(invocation, site.Cancellation) is not IInvocationOperation call) return;
            if (new ElementChains(symbols).Find(call) is not { } chain || chain.Root.Syntax is not ExpressionSyntax rootSyntax) return;
            if (InRepeatedScope(rootSyntax)) return;
            string name = Name(chain, rootSyntax, model);
            site.AddId(rootSyntax, name);
        });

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
                    if (argument.Value.ConstantValue is { HasValue: true, Value: string text } && IdText.Kebab(text) is { Length: > 0 } kebab) { name = kebab; break; }
                    else if (argument.Value is IConversionOperation { Operand.ConstantValue: { HasValue: true, Value: string inner } } && IdText.Kebab(inner) is { Length: > 0 } k) { name = k; break; }
        if (name is null)
        {
            var member = rootSyntax.FirstAncestorOrSelf<MemberDeclarationSyntax>();
            string owner = member is null ? "element" : IdText.Kebab(model.GetDeclaredSymbol(member)?.Name ?? "element");
            name = $"{(owner.Length > 0 ? owner : "element")}-{rootSyntax.GetLocation().GetLineSpan().StartLinePosition.Line + 1}";
        }
        // Keep it distinct from the literal ids already in the type.
        return IdNames.Unique(name, rootSyntax);
    }
}
