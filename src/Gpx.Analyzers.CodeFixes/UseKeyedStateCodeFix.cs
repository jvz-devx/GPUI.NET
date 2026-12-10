using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CodeActions;
using Microsoft.CodeAnalysis.CodeFixes;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Operations;
using Microsoft.CodeAnalysis.Simplification;

namespace Gpx.Analyzers.CodeFixes;

/// <summary>Fixes GPX7001 for <c>UseState</c> directly inside a <c>for</c> loop over one <c>int</c> counter <c>i</c>, with no other loop
/// or lambda around it: <c>w.UseState(cx, init)</c> becomes <c>w.UseKeyedState(new ElementId("RowState:12", i), cx, init)</c>, keyed by the state
/// type, the call's line and the counter. No fix for <c>foreach</c>, <c>while</c> or item builders, where the right key is domain data
/// (an item id) the fix cannot know, and none when the call passes its own file or line.</summary>
[ExportCodeFixProvider(LanguageNames.CSharp, Name = nameof(UseKeyedStateCodeFix))]
public sealed class UseKeyedStateCodeFix : CodeFixProvider
{
    /// <inheritdoc/>
    public override ImmutableArray<string> FixableDiagnosticIds { get; } = ImmutableArray.Create(GpxRules.UseStateInLoop.Id);

    /// <inheritdoc/>
    public override FixAllProvider GetFixAllProvider() => WellKnownFixAllProviders.BatchFixer;

    /// <inheritdoc/>
    public override async Task RegisterCodeFixesAsync(CodeFixContext context)
    {
        var document = context.Document;
        var root = await document.GetSyntaxRootAsync(context.CancellationToken).ConfigureAwait(false);
        var model = await document.GetSemanticModelAsync(context.CancellationToken).ConfigureAwait(false);
        if (root is null || model is null || RenderPhaseSymbols.TryCreate(model.Compilation) is not { } symbols) return;
        foreach (var diagnostic in context.Diagnostics)
        {
            var invocation = root.FindNode(diagnostic.Location.SourceSpan, getInnermostNodeForTie: true).FirstAncestorOrSelf<InvocationExpressionSyntax>();
            if (invocation is null || model.GetOperation(invocation, context.CancellationToken) is not IInvocationOperation call) continue;
            if (call.TargetMethod.Name != "UseState" || UseStateInLoopAnalyzer.Find(call, symbols) is not IForLoopOperation loop) continue;
            if (Counter(loop) is not { } counter || HasOuterLoop(loop) || call.Arguments.Count(a => a.ArgumentKind == ArgumentKind.Explicit) != 2) continue;
            if (invocation.Expression is not MemberAccessExpressionSyntax { Name: var name } access) continue;
            string key = $"{call.TargetMethod.TypeArguments[0].Name}:{invocation.GetLocation().GetLineSpan().StartLinePosition.Line + 1}";
            var keyArgument = SyntaxFactory.Argument(SyntaxFactory.ObjectCreationExpression(
                    SyntaxFactory.ParseTypeName("global::Gpx.ElementId").WithAdditionalAnnotations(Simplifier.Annotation))
                .WithArgumentList(SyntaxFactory.ArgumentList(SyntaxFactory.SeparatedList(new[]
                {
                    SyntaxFactory.Argument(SyntaxFactory.LiteralExpression(SyntaxKind.StringLiteralExpression, SyntaxFactory.Literal(key))),
                    SyntaxFactory.Argument(SyntaxFactory.IdentifierName(counter.Name)),
                }))));
            SimpleNameSyntax keyed = name is GenericNameSyntax generic
                ? generic.WithIdentifier(SyntaxFactory.Identifier("UseKeyedState"))
                : SyntaxFactory.IdentifierName("UseKeyedState");
            var replacement = invocation
                .WithExpression(access.WithName(keyed.WithTriviaFrom(name)))
                .WithArgumentList(invocation.ArgumentList.WithArguments(invocation.ArgumentList.Arguments.Insert(0, keyArgument)));
            context.RegisterCodeFix(CodeAction.Create("Use UseKeyedState keyed by the loop counter",
                _ => Task.FromResult(document.WithSyntaxRoot(root.ReplaceNode(invocation, replacement))), "GPX7001.UseKeyedState"), diagnostic);
        }
    }

    /// <summary>The loop's single int counter declared in its initializer.</summary>
    static ILocalSymbol? Counter(IForLoopOperation loop) =>
        loop.Locals.Length == 1 && loop.Locals[0].Type.SpecialType == SpecialType.System_Int32 ? loop.Locals[0] : null;

    static bool HasOuterLoop(IOperation loop)
    {
        for (var parent = loop.Parent; parent is not null; parent = parent.Parent)
            // A lambda around the loop (an item builder, a When callback) may run more than once under the same element: no fix.
            if (parent is ILoopOperation or IAnonymousFunctionOperation or ILocalFunctionOperation) return true;
            else if (parent is IMethodBodyBaseOperation) return false;
        return false;
    }
}
