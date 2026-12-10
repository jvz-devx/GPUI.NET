using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CodeActions;
using Microsoft.CodeAnalysis.CodeFixes;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Gpx.Analyzers.CodeFixes;

/// <summary>Fixes GPX8002 by turning the action class into a record: <c>public sealed class Save : IAction { }</c> becomes
/// <c>public sealed record Save : IAction;</c>, which compares by value. Offered only when the change keeps the class's meaning: a
/// sealed class in one declaration, deriving from <c>object</c>, with no primary constructor and no instance state (fields,
/// auto-properties, field-like events) that would start taking part in equality, and no member a record declares itself (operators,
/// <c>Clone</c>, <c>EqualityContract</c>, <c>PrintMembers</c>, <c>Deconstruct</c>, <c>Equals</c>, <c>GetHashCode</c>). Anything else
/// has no fix.</summary>
[ExportCodeFixProvider(LanguageNames.CSharp, Name = nameof(UseRecordActionCodeFix))]
public sealed class UseRecordActionCodeFix : CodeFixProvider
{
    const string EquivalenceKey = "GPX8002.UseRecord";

    /// <inheritdoc/>
    public override ImmutableArray<string> FixableDiagnosticIds { get; } = ImmutableArray.Create(GpxRules.ActionReferenceEquality.Id);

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
            if (root.FindToken(diagnostic.Location.SourceSpan.Start).Parent is not ClassDeclarationSyntax declaration) continue;
            if (model.GetDeclaredSymbol(declaration, context.CancellationToken) is not { } type || !CanBeRecord(declaration, type)) continue;
            context.RegisterCodeFix(CodeAction.Create($"Make '{type.Name}' a record",
                _ => Task.FromResult(context.Document.WithSyntaxRoot(root.ReplaceNode(declaration, ToRecord(declaration)))), EquivalenceKey), diagnostic);
        }
    }

    static readonly ImmutableHashSet<string> RecordMembers = ImmutableHashSet.Create("Clone", "EqualityContract", "PrintMembers", "Deconstruct", "<Clone>$", "Equals", "GetHashCode");

    static bool CanBeRecord(ClassDeclarationSyntax declaration, INamedTypeSymbol type)
    {
        if (!type.IsSealed || type.DeclaringSyntaxReferences.Length != 1 || type.BaseType?.SpecialType != SpecialType.System_Object) return false;
        // A primary constructor's parameters would become public properties that take part in equality.
        if (declaration.ParameterList is not null) return false;
        foreach (var member in type.GetMembers())
        {
            if (RecordMembers.Contains(member.Name) || member is IMethodSymbol { MethodKind: MethodKind.UserDefinedOperator or MethodKind.Conversion }) return false;
            if (member is IFieldSymbol { IsStatic: false, IsConst: false }) return false;
        }
        foreach (var member in declaration.Members)
            switch (member)
            {
                case EventFieldDeclarationSyntax e when !e.Modifiers.Any(SyntaxKind.StaticKeyword):
                    return false;
                case PropertyDeclarationSyntax p when !p.Modifiers.Any(SyntaxKind.StaticKeyword) && p.ExpressionBody is null &&
                                                      p.AccessorList is { } accessors && accessors.Accessors.All(a => a.Body is null && a.ExpressionBody is null):
                    return false; // an auto-property has a backing field
            }
        return true;
    }

    static RecordDeclarationSyntax ToRecord(ClassDeclarationSyntax declaration)
    {
        var keyword = SyntaxFactory.Token(declaration.Keyword.LeadingTrivia, SyntaxKind.RecordKeyword, declaration.Keyword.TrailingTrivia);
        var record = SyntaxFactory.RecordDeclaration(SyntaxKind.RecordDeclaration, declaration.AttributeLists, declaration.Modifiers, keyword,
            default, declaration.Identifier, declaration.TypeParameterList, null, declaration.BaseList, declaration.ConstraintClauses,
            declaration.OpenBraceToken, declaration.Members, declaration.CloseBraceToken, declaration.SemicolonToken);
        if (declaration.Members.Count > 0 || declaration.OpenBraceToken.IsMissing) return record;
        // An empty body becomes "record Save : IAction;", keeping the trivia that followed the closing brace.
        var trailing = declaration.CloseBraceToken.TrailingTrivia;
        record = record.WithOpenBraceToken(default).WithCloseBraceToken(default);
        record = record.ReplaceToken(record.GetLastToken(), record.GetLastToken().WithTrailingTrivia());
        return record.WithSemicolonToken(SyntaxFactory.Token(SyntaxKind.SemicolonToken).WithTrailingTrivia(trailing));
    }
}
