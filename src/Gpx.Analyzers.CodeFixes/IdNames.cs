namespace Gpx.Analyzers.CodeFixes;

/// <summary>Element-id names the GPX6006 and GPX6009 fixes write (kebab case comes from <see cref="IdText"/>).</summary>
internal static class IdNames
{
    public static void AddId(this FixSite site, ExpressionSyntax element, string name)
    {
        var replacement = SyntaxFactory.InvocationExpression(
                SyntaxFactory.MemberAccessExpression(SyntaxKind.SimpleMemberAccessExpression, element.WithoutTrailingTrivia(), SyntaxFactory.IdentifierName("Id")),
                SyntaxFactory.ArgumentList(SyntaxFactory.SingletonSeparatedList(SyntaxFactory.Argument(
                    SyntaxFactory.LiteralExpression(SyntaxKind.StringLiteralExpression, SyntaxFactory.Literal(name))))))
            .WithTrailingTrivia(element.GetTrailingTrivia());
        site.Replace($"Add .Id(\"{name}\")", element, replacement);
    }

    /// <summary><paramref name="name"/>, or <paramref name="name"/> with the first free "-2", "-3", ... suffix, so it differs from
    /// every string literal passed to an <c>.Id(...)</c> call in the type around <paramref name="node"/>.
    /// <paramref name="startAt"/> forces a suffix starting there (2 gives "save-2" even when "save" is free).</summary>
    public static string Unique(string name, SyntaxNode node, int startAt = 0)
    {
        var used = new HashSet<string>(StringComparer.Ordinal);
        if (node.FirstAncestorOrSelf<TypeDeclarationSyntax>() is { } type)
            foreach (var invocation in type.DescendantNodes().OfType<InvocationExpressionSyntax>())
                if (invocation.Expression is MemberAccessExpressionSyntax { Name.Identifier.ValueText: "Id" } &&
                    invocation.ArgumentList.Arguments.Count == 1 &&
                    invocation.ArgumentList.Arguments[0].Expression is LiteralExpressionSyntax { Token.Value: string existing })
                    used.Add(existing);
        int i = startAt;
        string unique = i == 0 ? name : $"{name}-{i}";
        if (i == 0) i = 1;
        while (used.Contains(unique)) unique = $"{name}-{++i}";
        return unique;
    }
}
