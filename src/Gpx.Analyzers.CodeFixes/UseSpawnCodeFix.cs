using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CodeActions;
using Microsoft.CodeAnalysis.CodeFixes;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Operations;

namespace Gpx.Analyzers.CodeFixes;

/// <summary>Fixes GPX0001, and CS0619 where an async lambda hits one of Gpx's <c>[Obsolete(error: true)]</c> async guards, by
/// making the callback synchronous and moving its body into <c>Spawn</c>:
/// <c>async (e, w, app) =&gt; body</c> becomes <c>(e, w, app) =&gt; app.Spawn(async _ =&gt; body)</c>, and a callback with a
/// <c>Context&lt;T&gt; cx</c> becomes <c>cx.Spawn(async (weak, app) =&gt; body)</c>. The receiver is the callback's last App or
/// Context parameter (a discard is renamed), else an App or Context local or parameter in scope. No fix is offered for method groups,
/// anonymous methods, callbacks with no App in reach, or callbacks whose delegate returns something other than void or Task.</summary>
[ExportCodeFixProvider(LanguageNames.CSharp, Name = nameof(UseSpawnCodeFix))]
public sealed class UseSpawnCodeFix : CodeFixProvider
{
    const string EquivalenceKey = "GPX0001.UseSpawn";

    /// <inheritdoc/>
    public override ImmutableArray<string> FixableDiagnosticIds { get; } = ImmutableArray.Create(GpxRules.AsyncCallback.Id, "CS0619");

    /// <inheritdoc/>
    public override FixAllProvider GetFixAllProvider() => WellKnownFixAllProviders.BatchFixer;

    /// <inheritdoc/>
    public override async Task RegisterCodeFixesAsync(CodeFixContext context)
    {
        var document = context.Document;
        var root = await document.GetSyntaxRootAsync(context.CancellationToken).ConfigureAwait(false);
        var model = await document.GetSemanticModelAsync(context.CancellationToken).ConfigureAwait(false);
        if (root is null || model is null || GpxSymbols.TryCreate(model.Compilation) is not { } gpx) return;
        foreach (var diagnostic in context.Diagnostics)
            foreach (var lambda in Candidates(root, diagnostic))
                if (Rewrite(lambda, model, gpx, context.CancellationToken) is { } rewrite)
                    context.RegisterCodeFix(CodeAction.Create(rewrite.Title,
                        _ => Task.FromResult(document.WithSyntaxRoot(root.ReplaceNode(lambda, rewrite.Replacement))), EquivalenceKey), diagnostic);
    }

    /// <summary>GPX0001 points at the lambda's async keyword. CS0619 covers the whole call to the obsolete member (or its name): the
    /// candidates are the async lambda arguments of that call.</summary>
    static IEnumerable<LambdaExpressionSyntax> Candidates(SyntaxNode root, Diagnostic diagnostic)
    {
        var span = diagnostic.Location.SourceSpan;
        if (diagnostic.Id == GpxRules.AsyncCallback.Id)
        {
            if (root.FindToken(span.Start).Parent is LambdaExpressionSyntax lambda) yield return lambda;
            yield break;
        }
        for (var node = root.FindNode(span, getInnermostNodeForTie: true); node is not null; node = node.Parent)
        {
            ArgumentListSyntax? arguments = node switch
            {
                InvocationExpressionSyntax call when !call.ArgumentList.Span.Contains(span) => call.ArgumentList,
                BaseObjectCreationExpressionSyntax { ArgumentList: { } list } when !list.Span.Contains(span) => list,
                _ => null,
            };
            if (arguments is null) continue;
            foreach (var argument in arguments.Arguments)
                if (argument.Expression is LambdaExpressionSyntax lambda && lambda.AsyncKeyword.IsKind(SyntaxKind.AsyncKeyword))
                    yield return lambda;
            yield break;
        }
    }

    sealed class Result(string title, LambdaExpressionSyntax replacement)
    {
        public string Title { get; } = title;
        public LambdaExpressionSyntax Replacement { get; } = replacement;
    }

    static Result? Rewrite(LambdaExpressionSyntax lambda, SemanticModel model, GpxSymbols gpx, CancellationToken cancellation)
    {
        if (model.GetOperation(lambda, cancellation) is not IAnonymousFunctionOperation { Parent: IDelegateCreationOperation creation } function ||
            AsyncCallbacks.Find(creation, gpx) is not { } binding)
            return null;
        var parameters = function.Symbol.Parameters;
        // After the fix the lambda must bind to a synchronous overload: for a guard call, a sibling with a synchronous delegate of the
        // same arity and parameter name; otherwise the bound delegate itself, if it returns void or a plain Task (the Spawn task).
        var task = model.Compilation.GetTypeByMetadataName("System.Threading.Tasks.Task");
        if (binding.Guarded ? !HasSynchronousSibling(binding, parameters.Length, gpx)
            : binding.Parameter.Type is not INamedTypeSymbol { DelegateInvokeMethod: { } invoke } ||
              !(invoke.ReturnsVoid || SymbolEqualityComparer.Default.Equals(invoke.ReturnType, task)))
            return null;

        var bodyNames = new HashSet<string>(lambda.Body.DescendantTokens().Where(t => t.IsKind(SyntaxKind.IdentifierToken)).Select(t => t.ValueText));
        var taken = new HashSet<string>(parameters.Select(p => p.Name));
        bool Free(string name) => !bodyNames.Contains(name) && !taken.Contains(name) && model.LookupSymbols(lambda.SpanStart, name: name).IsEmpty;
        string Fresh(string name)
        {
            for (int i = 1; !Free(name); i++) name = name.TrimEnd("0123456789".ToCharArray()) + i;
            return name;
        }

        // The receiver: the callback's last App/Context parameter, else the nearest App/Context local or parameter already declared.
        var renames = new Dictionary<IParameterSymbol, string>(SymbolEqualityComparer.Default);
        int receiverIndex = -1;
        for (int i = parameters.Length - 1; i >= 0 && receiverIndex < 0; i--)
            if (gpx.IsApp(parameters[i].Type)) receiverIndex = i;
        string receiver;
        ITypeSymbol receiverType;
        bool captured = receiverIndex < 0;
        if (!captured)
        {
            var parameter = parameters[receiverIndex];
            receiverType = parameter.Type;
            receiver = parameter.Name;
            if (receiver == "_")
            {
                receiver = Fresh(gpx.IsContext(receiverType) ? "cx" : "app");
                renames[parameter] = receiver;
                // Two or more '_' are discards; renaming one can leave a single '_', which is a real parameter. Keep '_' in the body a
                // discard by renaming that one too.
                var rest = parameters.Where(p => p.Name == "_" && !SymbolEqualityComparer.Default.Equals(p, parameter)).ToArray();
                if (rest.Length == 1 && bodyNames.Contains("_")) renames[rest[0]] = Fresh("unused");
            }
        }
        else
        {
            var outer = model.LookupSymbols(lambda.SpanStart)
                .Where(s => s is ILocalSymbol or IParameterSymbol && gpx.IsApp(TypeOf(s)) &&
                            s.DeclaringSyntaxReferences.All(r => r.Span.End <= lambda.SpanStart))
                .OrderBy(s => gpx.IsContext(TypeOf(s)) ? 1 : 0).ThenByDescending(s => s.DeclaringSyntaxReferences.FirstOrDefault()?.Span.Start ?? 0)
                .FirstOrDefault();
            if (outer is null) return null;
            receiver = outer.Name;
            receiverType = TypeOf(outer)!;
        }
        taken.UnionWith(renames.Values);
        taken.Add(receiver);

        bool context = gpx.IsContext(receiverType);
        string spawnParameters = context
            ? Free("weak") && Free("app") ? "(weak, app)" : "(_, _)"
            : Free("app") ? "app" : !bodyNames.Contains("_") ? "_" : Fresh("spawnApp");

        // Rename parameter declarations and the body's references to them, then move the body into Spawn.
        var tokens = new Dictionary<SyntaxToken, string>();
        var declared = lambda switch
        {
            ParenthesizedLambdaExpressionSyntax p => p.ParameterList.Parameters.Select(x => x.Identifier).ToArray(),
            SimpleLambdaExpressionSyntax s => new[] { s.Parameter.Identifier },
            _ => Array.Empty<SyntaxToken>(),
        };
        foreach (var rename in renames)
        {
            tokens[declared[rename.Key.Ordinal]] = rename.Value;
            foreach (var reference in lambda.Body.DescendantNodes().OfType<IdentifierNameSyntax>())
                if (SymbolEqualityComparer.Default.Equals(model.GetSymbolInfo(reference, cancellation).Symbol, rename.Key))
                    tokens[reference.Identifier] = rename.Value;
        }
        var renamed = tokens.Count == 0 ? lambda
            : lambda.ReplaceTokens(tokens.Keys, (original, _) => SyntaxFactory.Identifier(original.LeadingTrivia, tokens[original], original.TrailingTrivia));

        var inner = (LambdaExpressionSyntax)SyntaxFactory.ParseExpression($"async {spawnParameters} => 0");
        inner = renamed.Body is BlockSyntax block
            ? inner.WithExpressionBody(null).WithBlock(block.WithoutLeadingTrivia().WithoutTrailingTrivia())
            : inner.WithExpressionBody(((ExpressionSyntax)renamed.Body).WithoutLeadingTrivia().WithoutTrailingTrivia());
        var spawn = (InvocationExpressionSyntax)SyntaxFactory.ParseExpression($"{receiver}.Spawn(0)");
        spawn = spawn.WithArgumentList(spawn.ArgumentList.WithArguments(SyntaxFactory.SingletonSeparatedList(SyntaxFactory.Argument(inner))))
            .WithLeadingTrivia(renamed.Body.GetLeadingTrivia()).WithTrailingTrivia(renamed.Body.GetTrailingTrivia());

        var modifiers = SyntaxFactory.TokenList(renamed.Modifiers.Where(m =>
            !m.IsKind(SyntaxKind.AsyncKeyword) && !(captured && m.IsKind(SyntaxKind.StaticKeyword))));
        // A guard whose delegate returns a type parameter (Wire<TKey, TTask>(..., Func<TTask> changed) where TTask : Task) also accepts
        // the expression lambda returning Spawn's Task, so the call would bind to the guard again. A block body returns nothing.
        bool statementBody = binding.Guarded && binding.Parameter.OriginalDefinition.Type is INamedTypeSymbol { DelegateInvokeMethod.ReturnType: ITypeParameterSymbol };
        var replacement = (statementBody
                ? renamed.WithModifiers(modifiers).WithExpressionBody(null).WithBlock(((BlockSyntax)SyntaxFactory.ParseStatement("{ " + spawn.WithoutTrivia().ToFullString() + "; }"))
                    .WithLeadingTrivia(renamed.Body.GetLeadingTrivia()).WithTrailingTrivia(renamed.Body.GetTrailingTrivia()))
                : renamed.WithModifiers(modifiers).WithBlock(null).WithExpressionBody(spawn))
            .WithLeadingTrivia(lambda.GetLeadingTrivia()).WithTrailingTrivia(lambda.GetTrailingTrivia());
        return new Result($"Start the async work with {receiver}.Spawn", replacement);
    }

    static ITypeSymbol? TypeOf(ISymbol symbol) => symbol switch
    {
        ILocalSymbol local => local.Type,
        IParameterSymbol parameter => parameter.Type,
        _ => null,
    };

    static bool HasSynchronousSibling(AsyncCallbackBinding binding, int arity, GpxSymbols gpx)
    {
        var method = binding.Method.ReducedFrom ?? binding.Method.OriginalDefinition;
        var type = method.ContainingType;
        // Extension members (classic or C# 14 extension blocks) can have their synchronous overload in another block of the same class.
        var scope = type.ContainingType is { } outer ? outer.GetTypeMembers().Add(outer) : ImmutableArray.Create(type);
        return scope.SelectMany(t => t.GetMembers(method.Name)).OfType<IMethodSymbol>().Any(candidate =>
            !gpx.IsObsoleteError(candidate) && candidate.Parameters.Any(p => p.Name == binding.Parameter.Name &&
                p.Type is INamedTypeSymbol { DelegateInvokeMethod: { } invoke } && invoke.Parameters.Length == arity &&
                AsyncCallbacks.IsSynchronous(p.Type, gpx)));
    }
}
