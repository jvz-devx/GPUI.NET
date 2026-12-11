using Gpx.Testing;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using static Microsoft.CodeAnalysis.CSharp.SyntaxFactory;

namespace Gpx.Analyzers.Tests;

/// <summary>What a transformation sees: the current file, its semantic model, a seeded random source, and the annotated sites
/// (the calls whose diagnostics the adversarial test tracks).</summary>
public sealed class TransformContext
{
    readonly Func<CompilationUnitSyntax, TransformContext> _reanalyze;

    internal TransformContext(CompilationUnitSyntax root, SemanticModel model, Gen random, Func<CompilationUnitSyntax, TransformContext> reanalyze)
    {
        Root = root;
        Model = model;
        Random = random;
        _reanalyze = reanalyze;
    }

    public CompilationUnitSyntax Root { get; }
    public SemanticModel Model { get; }
    public Gen Random { get; }

    /// <summary>The tracked call sites (invocations and object creations).</summary>
    public IEnumerable<SyntaxNode> Sites => Root.GetAnnotatedNodes(Adversarial.Site);

    /// <summary>The same file re-analysed after an intermediate rewrite.</summary>
    public TransformContext Reanalyze(CompilationUnitSyntax root) => _reanalyze(root);

    /// <summary>An identifier that does not occur in the file.</summary>
    public string Fresh(string prefix)
    {
        string text = Root.ToFullString();
        for (int i = Random.Int(1, 9); ; i++)
            if (!text.Contains(prefix + i, StringComparison.Ordinal)) return prefix + i;
    }

    /// <summary>One of <paramref name="candidates"/>, usually one that is, contains or sits inside a site. Null when empty.</summary>
    public T? Pick<T>(IEnumerable<T> candidates) where T : SyntaxNode
    {
        var all = candidates.ToList();
        if (all.Count == 0) return null;
        var sites = Sites.ToList();
        var near = all.Where(c => sites.Any(s => s.Span.Contains(c.Span) || c.Span.Contains(s.Span))).ToList();
        var pool = near.Count > 0 && Random.Chance(0.85) ? near : all;
        return pool[Random.Int(0, pool.Count - 1)];
    }
}

/// <summary>A semantics-preserving source rewrite. <see cref="Apply"/> returns the rewritten file, or null when it does not apply.
/// Rewrites reuse the original nodes, so site annotations survive.</summary>
public sealed record Transformation(string Name, Func<TransformContext, CompilationUnitSyntax?> Apply)
{
    public override string ToString() => Name;
}

/// <summary>The adversarial transformation library (docs/ANALYZERS.md, "Writing a rule"). Each transformation keeps the program's
/// meaning. A rule test lists the transformations its diagnostic must survive and pins the shapes it misses as blind spots.</summary>
public static class Transformations
{
    /// <summary>Renames locals and parameters (lambda, local function and method) to fresh names, references included.</summary>
    public static readonly Transformation Rename = new("rename locals and parameters", RenameLocals);

    /// <summary>Hoists a call's receiver into a <c>var</c> local: <c>a.B().M(x);</c> becomes <c>var r = a.B(); r.M(x);</c>.</summary>
    public static readonly Transformation Alias = new("alias the receiver", AliasReceiver);

    /// <summary>Replaces a lambda argument with a method group naming an equivalent local function.</summary>
    public static readonly Transformation MethodGroup = new("method group instead of lambda", LambdaToMethodGroup);

    /// <summary>Moves a statement into a local function that is called in its place.</summary>
    public static readonly Transformation LocalFunction = new("statement in a local function", s => WrapStatement(s, lambda: false));

    /// <summary>Moves a statement into a lambda that is invoked in its place.</summary>
    public static readonly Transformation NestedLambda = new("statement in a nested lambda", s => WrapStatement(s, lambda: true));

    /// <summary>Toggles <c>var</c> and explicit local types.</summary>
    public static readonly Transformation VarExplicit = new("var vs explicit type", ToggleVar);

    /// <summary>Calls through <c>receiver!.M()</c> or, for a call whose value is discarded, <c>receiver?.M()</c>.</summary>
    public static readonly Transformation ConditionalAccess = new("conditional or null-forgiving access", NullAccess);

    /// <summary>Names types through new <c>using X = global::...;</c> aliases.</summary>
    public static readonly Transformation UsingAlias = new("using alias", AliasTypes);

    /// <summary>Toggles extension-method call syntax: <c>x.M(a)</c> and <c>Ext.M(x, a)</c>.</summary>
    public static readonly Transformation ExtensionCall = new("extension vs static call syntax", ToggleExtensionCall);

    /// <summary>Splits a class into two partial declarations.</summary>
    public static readonly Transformation Partial = new("partial class", SplitPartial);

    /// <summary>Makes a method or local function generic with an unused type parameter.</summary>
    public static readonly Transformation Generic = new("generic wrapper", AddTypeParameter);

    /// <summary>Toggles expression and block bodies of methods, local functions and lambdas.</summary>
    public static readonly Transformation Bodies = new("expression vs block body", ToggleBody);

    /// <summary>Every transformation above.</summary>
    public static readonly IReadOnlyList<Transformation> All =
        [Rename, Alias, MethodGroup, LocalFunction, NestedLambda, VarExplicit, ConditionalAccess, UsingAlias, ExtensionCall, Partial, Generic, Bodies];

    /// <summary>Fully qualified, with nullable reference type annotations, for declarations a transformation writes.</summary>
    static readonly SymbolDisplayFormat Display =
        SymbolDisplayFormat.FullyQualifiedFormat.AddMiscellaneousOptions(SymbolDisplayMiscellaneousOptions.IncludeNullableReferenceTypeModifier);

    // ---- rename -------------------------------------------------------------------------------------------------------------------

    static CompilationUnitSyntax? RenameLocals(TransformContext cx)
    {
        var model = cx.Model;
        var declared = new List<(SyntaxToken Token, ISymbol Symbol)>();
        foreach (var node in cx.Root.DescendantNodes())
        {
            (SyntaxToken token, ISymbol? symbol) = node switch
            {
                ParameterSyntax p when p.Parent?.Parent is not TypeDeclarationSyntax => (p.Identifier, model.GetDeclaredSymbol(p)),
                VariableDeclaratorSyntax v when v.Parent?.Parent is LocalDeclarationStatementSyntax => (v.Identifier, model.GetDeclaredSymbol(v)),
                SingleVariableDesignationSyntax d => (d.Identifier, model.GetDeclaredSymbol(d)),
                _ => (default, null),
            };
            if (symbol is IParameterSymbol or ILocalSymbol && symbol.Name is not ("_" or "")) declared.Add((token, symbol));
        }
        var chosen = declared.Where(_ => cx.Random.Chance(0.7)).ToList();
        if (chosen.Count == 0 && declared.Count > 0) chosen.Add(declared[cx.Random.Int(0, declared.Count - 1)]);
        if (chosen.Count == 0) return null;
        var names = new Dictionary<ISymbol, string>(SymbolEqualityComparer.Default);
        foreach (var (_, symbol) in chosen) if (!names.ContainsKey(symbol)) names[symbol] = cx.Fresh("v" + symbol.Name.TrimStart('@') + "_");
        var tokens = new Dictionary<SyntaxToken, string>();
        foreach (var (token, symbol) in declared) if (names.TryGetValue(symbol, out var name)) tokens[token] = name;
        foreach (var id in cx.Root.DescendantNodes().OfType<IdentifierNameSyntax>())
        {
            var info = model.GetSymbolInfo(id);
            var symbol = info.Symbol ?? (info.CandidateSymbols.Length == 1 ? info.CandidateSymbols[0] : null);
            if (symbol is not null && names.TryGetValue(symbol, out var name)) tokens[id.Identifier] = name;
        }
        return cx.Root.ReplaceTokens(tokens.Keys, (o, _) => Identifier(o.LeadingTrivia, tokens[o], o.TrailingTrivia));
    }

    // ---- statements ---------------------------------------------------------------------------------------------------------------

    /// <summary>The statement that directly contains <paramref name="node"/> in a block, with no lambda, local function or conditional
    /// evaluation in between. An expression-bodied method or local function is first given a block body (the file is re-analysed,
    /// and the returned node is <paramref name="node"/>'s counterpart in it).</summary>
    static (TransformContext Context, StatementSyntax Statement, SyntaxNode Node)? StatementOf(TransformContext cx, SyntaxNode node)
    {
        foreach (var ancestor in node.Ancestors())
        {
            switch (ancestor)
            {
                case StatementSyntax { Parent: BlockSyntax } statement:
                    return (cx, statement, node);
                case ArrowExpressionClauseSyntax { Parent: MethodDeclarationSyntax or LocalFunctionStatementSyntax } arrow:
                {
                    if (cx.Model.GetDeclaredSymbol(arrow.Parent!) is not IMethodSymbol method) return null;
                    var marker = new SyntaxAnnotation();
                    var marked = cx.Root.ReplaceNode(node, node.WithAdditionalAnnotations(marker));
                    var member = marked.GetAnnotatedNodes(marker).Single().Ancestors().OfType<ArrowExpressionClauseSyntax>().First().Parent!;
                    var next = cx.Reanalyze(marked.ReplaceNode(member, ToBlockBody(member, method)));
                    var moved = next.Root.GetAnnotatedNodes(marker).Single();
                    return (next, moved.Ancestors().OfType<StatementSyntax>().First(s => s.Parent is BlockSyntax), moved);
                }
                case AnonymousFunctionExpressionSyntax or ConditionalExpressionSyntax or ConditionalAccessExpressionSyntax or StatementSyntax or MemberDeclarationSyntax:
                    return null;
                case BinaryExpressionSyntax binary when binary.Kind() is SyntaxKind.LogicalAndExpression or SyntaxKind.LogicalOrExpression or SyntaxKind.CoalesceExpression:
                    return null;
            }
        }
        return null;
    }

    static bool ReturnsValue(IMethodSymbol method) => !method.ReturnsVoid && !(method.IsAsync && method.ReturnType is INamedTypeSymbol { IsGenericType: false });

    /// <summary><c>{ e; }</c>, <c>{ return e; }</c> or <c>{ throw x; }</c> for an expression body.</summary>
    static BlockSyntax BlockFor(ExpressionSyntax expression, bool returnsValue)
    {
        StatementSyntax statement = expression switch
        {
            ThrowExpressionSyntax t => ThrowStatement(Token(SyntaxKind.ThrowKeyword).WithTrailingTrivia(Space), t.Expression.WithoutTrivia(), Token(SyntaxKind.SemicolonToken)),
            _ when returnsValue => ReturnStatement(Token(SyntaxKind.ReturnKeyword).WithTrailingTrivia(Space), expression.WithoutTrivia(), Token(SyntaxKind.SemicolonToken)),
            _ => ExpressionStatement(expression.WithoutTrivia()),
        };
        return Block(statement.WithLeadingTrivia(Space).WithTrailingTrivia(Space)).WithLeadingTrivia(Space);
    }

    static SyntaxNode ToBlockBody(SyntaxNode member, IMethodSymbol symbol) => member switch
    {
        MethodDeclarationSyntax m => m.WithExpressionBody(null).WithSemicolonToken(default).WithBody(BlockFor(m.ExpressionBody!.Expression, ReturnsValue(symbol))),
        LocalFunctionStatementSyntax l => l.WithExpressionBody(null).WithSemicolonToken(default).WithBody(BlockFor(l.ExpressionBody!.Expression, ReturnsValue(symbol))),
        _ => member,
    };

    static CompilationUnitSyntax? AliasReceiver(TransformContext cx)
    {
        var call = cx.Pick(cx.Root.DescendantNodes().OfType<InvocationExpressionSyntax>().Where(i =>
            i.Expression is MemberAccessExpressionSyntax { RawKind: (int)SyntaxKind.SimpleMemberAccessExpression } m &&
            m.Expression is not (ThisExpressionSyntax or BaseExpressionSyntax) &&
            !m.Expression.IsKind(SyntaxKind.SuppressNullableWarningExpression) &&
            cx.Model.GetSymbolInfo(m.Expression).Symbol is not (ITypeSymbol or INamespaceSymbol) &&
            cx.Model.GetTypeInfo(m.Expression).Type is { IsReferenceType: true, IsAnonymousType: false } type && type.TypeKind != TypeKind.Error));
        if (call is null || StatementOf(cx, call) is not var (next, statement, moved)) return null;
        var receiver = ((MemberAccessExpressionSyntax)((InvocationExpressionSyntax)moved).Expression).Expression;
        string alias = next.Fresh("alias");
        var declaration = ParseStatement($"var {alias} = {receiver.WithoutTrivia().ToFullString()};\n").WithLeadingTrivia(statement.GetLeadingTrivia());
        var rewritten = statement.ReplaceNode(receiver, IdentifierName(alias).WithTriviaFrom(receiver));
        var block = (BlockSyntax)statement.Parent!;
        return next.Root.ReplaceNode(block, block.WithStatements(block.Statements.ReplaceRange(statement, [declaration, rewritten])));
    }

    static CompilationUnitSyntax? WrapStatement(TransformContext cx, bool lambda)
    {
        var target = cx.Pick(cx.Root.DescendantNodes().Where(n => n is InvocationExpressionSyntax or BaseObjectCreationExpressionSyntax));
        if (target is null || StatementOf(cx, target) is not var (next, statement, _)) return null;
        if (statement is not (ExpressionStatementSyntax or ReturnStatementSyntax { Expression: not null })) return null;
        var function = statement.Ancestors().First(a => a is BaseMethodDeclarationSyntax or LocalFunctionStatementSyntax or AnonymousFunctionExpressionSyntax or AccessorDeclarationSyntax);
        var method = (function is AnonymousFunctionExpressionSyntax ? next.Model.GetSymbolInfo(function).Symbol : next.Model.GetDeclaredSymbol(function)) as IMethodSymbol;
        if (method is null || method.ReturnsByRef) return null;
        // Awaits of the enclosing function and variables declared in the statement would change meaning inside another function.
        if (statement.DescendantNodes().OfType<AwaitExpressionSyntax>().Any(a => a.Ancestors().First(x => x is BaseMethodDeclarationSyntax or LocalFunctionStatementSyntax or AnonymousFunctionExpressionSyntax or AccessorDeclarationSyntax) == function) ||
            statement.DescendantNodes().Any(n => n is SingleVariableDesignationSyntax or YieldStatementSyntax))
            return null;
        bool returns = statement is ReturnStatementSyntax;
        if (returns && (method.IsAsync || !Nameable(method.ReturnType))) return null;
        string type = returns ? method.ReturnType.ToDisplayString(Display) : "void";
        string name = next.Fresh(lambda ? "nested" : "wrapped");
        var body = Block(statement.WithoutTrivia().WithLeadingTrivia(Space).WithTrailingTrivia(Space)).WithLeadingTrivia(Space);
        StatementSyntax declaration = lambda
            ? ParseStatement($"{(returns ? $"global::System.Func<{type}>" : "global::System.Action")} {name} = () => default;\n")
            : ParseStatement($"{type} {name}() => default;\n");
        declaration = declaration is LocalFunctionStatementSyntax local
            ? local.WithExpressionBody(null).WithSemicolonToken(default).WithBody(body).WithTrailingTrivia(LineFeed)
            : declaration.ReplaceNode(declaration.DescendantNodes().OfType<ParenthesizedLambdaExpressionSyntax>().Single(),
                declaration.DescendantNodes().OfType<ParenthesizedLambdaExpressionSyntax>().Single().WithExpressionBody(null).WithBlock(body));
        var call = ParseStatement(returns ? $"return {name}();\n" : $"{name}();\n");
        var block = (BlockSyntax)statement.Parent!;
        return next.Root.ReplaceNode(block, block.WithStatements(block.Statements.ReplaceRange(statement, [declaration.WithLeadingTrivia(statement.GetLeadingTrivia()), call])));
    }

    // ---- lambdas ------------------------------------------------------------------------------------------------------------------

    static bool Nameable(ITypeSymbol type) =>
        !type.IsAnonymousType && type.TypeKind != TypeKind.Error && type is not (IFunctionPointerTypeSymbol or IDynamicTypeSymbol);

    static CompilationUnitSyntax? LambdaToMethodGroup(TransformContext cx)
    {
        var lambda = cx.Pick(cx.Root.DescendantNodes().OfType<LambdaExpressionSyntax>().Where(l =>
            l.Parent is ArgumentSyntax && cx.Model.GetSymbolInfo(l).Symbol is IMethodSymbol { ReturnsByRef: false } m &&
            m.Parameters.All(p => Nameable(p.Type)) && (m.ReturnsVoid || Nameable(m.ReturnType))));
        if (lambda is null || StatementOf(cx, lambda) is not var (next, statement, moved)) return null;
        lambda = (LambdaExpressionSyntax)moved;
        if (next.Model.GetSymbolInfo(lambda).Symbol is not IMethodSymbol symbol) return null;
        int discards = symbol.Parameters.Count(p => p.Name == "_");
        var parameters = symbol.Parameters.Select(p =>
        {
            string refKind = p.RefKind switch { RefKind.Ref => "ref ", RefKind.Out => "out ", RefKind.In => "in ", RefKind.RefReadOnlyParameter => "ref readonly ", _ => "" };
            return $"{refKind}{p.Type.ToDisplayString(Display)} {(p.Name == "_" && discards > 1 ? "_d" + p.Ordinal : p.Name)}";
        });
        string name = next.Fresh("Local");
        string modifiers = (lambda.Modifiers.Any(SyntaxKind.StaticKeyword) ? "static " : "") + (symbol.IsAsync ? "async " : "");
        string returnType = symbol.ReturnsVoid ? "void" : symbol.ReturnType.ToDisplayString(Display);
        var local = (LocalFunctionStatementSyntax)ParseStatement($"{modifiers}{returnType} {name}({string.Join(", ", parameters)}) => default;\n");
        local = lambda.Body is BlockSyntax block
            ? local.WithExpressionBody(null).WithSemicolonToken(default).WithBody(block.WithoutTrivia().WithLeadingTrivia(Space)).WithTrailingTrivia(LineFeed)
            : local.WithExpressionBody(local.ExpressionBody!.WithExpression(((ExpressionSyntax)lambda.Body).WithoutTrivia()));
        var rewritten = statement.ReplaceNode(lambda, IdentifierName(name).WithTriviaFrom(lambda));
        var parent = (BlockSyntax)statement.Parent!;
        return next.Root.ReplaceNode(parent, parent.WithStatements(parent.Statements.ReplaceRange(statement, [local.WithLeadingTrivia(statement.GetLeadingTrivia()), rewritten])));
    }

    static CompilationUnitSyntax? ToggleBody(TransformContext cx)
    {
        var model = cx.Model;
        var candidates = new List<SyntaxNode>();
        foreach (var node in cx.Root.DescendantNodes())
        {
            switch (node)
            {
                case MethodDeclarationSyntax or LocalFunctionStatementSyntax:
                {
                    var (arrow, body) = node is MethodDeclarationSyntax m ? (m.ExpressionBody, m.Body) : (((LocalFunctionStatementSyntax)node).ExpressionBody, ((LocalFunctionStatementSyntax)node).Body);
                    if (model.GetDeclaredSymbol(node) is not IMethodSymbol { IsIterator: false }) break;
                    if (arrow is not null || body is { Statements: [ExpressionStatementSyntax or ReturnStatementSyntax { Expression: not null } or ThrowStatementSyntax { Expression: not null }] })
                        candidates.Add(node);
                    break;
                }
                case LambdaExpressionSyntax lambda when model.GetSymbolInfo(lambda).Symbol is IMethodSymbol:
                    if (lambda.ExpressionBody is { } expression && expression is not ThrowExpressionSyntax ||
                        lambda.Block?.Statements is [ReturnStatementSyntax { Expression: not null }] ||
                        lambda.Block?.Statements is [ExpressionStatementSyntax statement] && model.GetTypeInfo(statement.Expression).Type?.SpecialType == SpecialType.System_Void)
                        candidates.Add(node);
                    break;
            }
        }
        var target = cx.Pick(candidates);
        if (target is null) return null;
        SyntaxNode replacement;
        switch (target)
        {
            case MethodDeclarationSyntax { ExpressionBody: not null } or LocalFunctionStatementSyntax { ExpressionBody: not null }:
                replacement = ToBlockBody(target, (IMethodSymbol)model.GetDeclaredSymbol(target)!);
                break;
            case MethodDeclarationSyntax method:
                replacement = method.WithBody(null).WithExpressionBody(Arrow(ExpressionOf(method.Body!.Statements[0]))).WithSemicolonToken(Token(SyntaxKind.SemicolonToken));
                break;
            case LocalFunctionStatementSyntax local:
                replacement = local.WithBody(null).WithExpressionBody(Arrow(ExpressionOf(local.Body!.Statements[0]))).WithSemicolonToken(Token(SyntaxKind.SemicolonToken));
                break;
            case LambdaExpressionSyntax { ExpressionBody: { } body } lambda:
                replacement = lambda.WithExpressionBody(null).WithBlock(BlockFor(body, ReturnsValue((IMethodSymbol)model.GetSymbolInfo(lambda).Symbol!)));
                break;
            default:
                var blockLambda = (LambdaExpressionSyntax)target;
                replacement = blockLambda.WithBlock(null).WithExpressionBody(ExpressionOf(blockLambda.Block!.Statements[0]).WithLeadingTrivia(Space));
                break;
        }
        return cx.Root.ReplaceNode(target, replacement);
    }

    static ArrowExpressionClauseSyntax Arrow(ExpressionSyntax expression) =>
        ArrowExpressionClause(Token(SyntaxKind.EqualsGreaterThanToken).WithLeadingTrivia(Space).WithTrailingTrivia(Space), expression);

    static ExpressionSyntax ExpressionOf(StatementSyntax statement) => statement switch
    {
        ExpressionStatementSyntax e => e.Expression.WithoutTrivia(),
        ReturnStatementSyntax r => r.Expression!.WithoutTrivia(),
        ThrowStatementSyntax t => ThrowExpression(Token(SyntaxKind.ThrowKeyword).WithTrailingTrivia(Space), t.Expression!.WithoutTrivia()),
        _ => throw new InvalidOperationException(statement.Kind().ToString()),
    };

    // ---- locals -------------------------------------------------------------------------------------------------------------------

    static CompilationUnitSyntax? ToggleVar(TransformContext cx)
    {
        var model = cx.Model;
        var changes = new Dictionary<SyntaxNode, SyntaxNode>();
        foreach (var declaration in cx.Root.DescendantNodes().OfType<LocalDeclarationStatementSyntax>())
        {
            if (declaration.IsConst || declaration.Declaration.Variables is not [{ Initializer.Value: var value }] || declaration.Declaration.Type is RefTypeSyntax) continue;
            var type = declaration.Declaration.Type;
            if (type.IsVar)
            {
                if (model.GetTypeInfo(type).Type is { } inferred && Nameable(inferred))
                    changes[type] = ParseTypeName(inferred.ToDisplayString(Display)).WithTriviaFrom(type);
            }
            else if (value is not (AnonymousFunctionExpressionSyntax or ImplicitObjectCreationExpressionSyntax or CollectionExpressionSyntax) &&
                     model.GetTypeInfo(value).Type is { } natural && SymbolEqualityComparer.Default.Equals(natural, model.GetTypeInfo(type).Type))
                changes[type] = IdentifierName("var").WithTriviaFrom(type);
        }
        var chosen = changes.Keys.Where(_ => cx.Random.Chance(0.7)).ToList();
        if (chosen.Count == 0 && changes.Count > 0) chosen.Add(changes.Keys.First());
        return chosen.Count == 0 ? null : cx.Root.ReplaceNodes(chosen, (o, _) => changes[o]);
    }

    // ---- calls --------------------------------------------------------------------------------------------------------------------

    static CompilationUnitSyntax? NullAccess(TransformContext cx)
    {
        var call = cx.Pick(cx.Root.DescendantNodes().OfType<InvocationExpressionSyntax>().Where(i =>
            i.Expression is MemberAccessExpressionSyntax { RawKind: (int)SyntaxKind.SimpleMemberAccessExpression } m &&
            m.Expression is not (ThisExpressionSyntax or BaseExpressionSyntax) &&
            !m.Expression.IsKind(SyntaxKind.SuppressNullableWarningExpression) &&
            cx.Model.GetSymbolInfo(m.Expression).Symbol is not (ITypeSymbol or INamespaceSymbol) &&
            cx.Model.GetTypeInfo(m.Expression).Type is { IsReferenceType: true }));
        if (call is null) return null;
        var access = (MemberAccessExpressionSyntax)call.Expression;
        bool discarded = call.Parent is ExpressionStatementSyntax ||
                         call.Parent is ArrowExpressionClauseSyntax { Parent: MethodDeclarationSyntax or LocalFunctionStatementSyntax } arrow &&
                         cx.Model.GetDeclaredSymbol(arrow.Parent!) is IMethodSymbol { ReturnsVoid: true };
        if (discarded && cx.Random.Bool())
        {
            var bound = InvocationExpression(MemberBindingExpression(access.Name), call.ArgumentList).WithAdditionalAnnotations(call.GetAnnotations(Adversarial.Site.Kind!));
            return cx.Root.ReplaceNode(call, ConditionalAccessExpression(access.Expression.WithoutTrivia(), bound).WithTriviaFrom(call));
        }
        return cx.Root.ReplaceNode(access.Expression,
            PostfixUnaryExpression(SyntaxKind.SuppressNullableWarningExpression, access.Expression.WithoutTrailingTrivia()).WithTrailingTrivia(access.Expression.GetTrailingTrivia()));
    }

    static CompilationUnitSyntax? ToggleExtensionCall(TransformContext cx)
    {
        var model = cx.Model;
        var call = cx.Pick(cx.Root.DescendantNodes().OfType<InvocationExpressionSyntax>().Where(i =>
            i.Expression is MemberAccessExpressionSyntax { RawKind: (int)SyntaxKind.SimpleMemberAccessExpression, Name: IdentifierNameSyntax } m &&
            model.GetSymbolInfo(i).Symbol is IMethodSymbol method &&
            (method.MethodKind == MethodKind.ReducedExtension && m.Expression is not (ThisExpressionSyntax or BaseExpressionSyntax) ||
             method.IsExtensionMethod && method.MethodKind == MethodKind.Ordinary && model.GetSymbolInfo(m.Expression).Symbol is ITypeSymbol &&
             i.ArgumentList.Arguments is [{ NameColon: null, RefKindKeyword.RawKind: (int)SyntaxKind.None }, ..])));
        if (call is null) return null;
        var access = (MemberAccessExpressionSyntax)call.Expression;
        var target = (IMethodSymbol)model.GetSymbolInfo(call).Symbol!;
        InvocationExpressionSyntax rewritten;
        if (target.MethodKind == MethodKind.ReducedExtension)
        {
            var type = ParseExpression(target.ReducedFrom!.ContainingType.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat));
            rewritten = InvocationExpression(MemberAccessExpression(SyntaxKind.SimpleMemberAccessExpression, type, access.Name),
                call.ArgumentList.WithArguments(call.ArgumentList.Arguments.Insert(0, Argument(access.Expression.WithoutTrivia()))));
        }
        else
        {
            // Static to instance form only when the instance form finds this very method and no instance member shadows it.
            var first = call.ArgumentList.Arguments[0].Expression;
            if (model.GetTypeInfo(first).Type is not { } receiverType) return null;
            var found = model.LookupSymbols(call.SpanStart, receiverType, target.Name, includeReducedExtensionMethods: true);
            if (found.Any(s => s is not IMethodSymbol { MethodKind: MethodKind.ReducedExtension }) ||
                !found.OfType<IMethodSymbol>().Any(s => SymbolEqualityComparer.Default.Equals(s.ReducedFrom, target.OriginalDefinition)))
                return null;
            var receiver = first.WithoutTrivia();
            if (receiver is not (IdentifierNameSyntax or MemberAccessExpressionSyntax or InvocationExpressionSyntax or ParenthesizedExpressionSyntax))
                receiver = ParenthesizedExpression(receiver);
            rewritten = InvocationExpression(MemberAccessExpression(SyntaxKind.SimpleMemberAccessExpression, receiver, access.Name),
                call.ArgumentList.WithArguments(call.ArgumentList.Arguments.RemoveAt(0)));
        }
        return cx.Root.ReplaceNode(call, rewritten.WithTriviaFrom(call).WithAdditionalAnnotations(call.GetAnnotations(Adversarial.Site.Kind!)));
    }

    // ---- types --------------------------------------------------------------------------------------------------------------------

    static CompilationUnitSyntax? AliasTypes(TransformContext cx)
    {
        var model = cx.Model;
        var candidates = new List<(TypeSyntax Node, string Type)>();
        foreach (var node in cx.Root.DescendantNodes().OfType<TypeSyntax>())
        {
            if (node is not (IdentifierNameSyntax or GenericNameSyntax or QualifiedNameSyntax) || node.IsVar) continue;
            if (node.Parent is QualifiedNameSyntax or AliasQualifiedNameSyntax or NameColonSyntax or InvocationExpressionSyntax) continue;
            if (node.Parent is MemberAccessExpressionSyntax access && access.Name == node) continue;
            if (node.Ancestors().Any(a => a is UsingDirectiveSyntax or AttributeSyntax or TypeParameterConstraintClauseSyntax || a is BaseNamespaceDeclarationSyntax ns && ns.Name.Span.Contains(node.Span))) continue;
            if (node.Ancestors().OfType<InvocationExpressionSyntax>().Any(i => i.Expression is IdentifierNameSyntax { Identifier.ValueText: "nameof" })) continue;
            if (model.GetSymbolInfo(node).Symbol is not INamedTypeSymbol type || type.IsAnonymousType || type.TypeKind == TypeKind.Error || !Closed(type)) continue;
            candidates.Add((node, type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat)));
        }
        var chosen = candidates.Where(_ => cx.Random.Chance(0.6)).ToList();
        if (chosen.Count == 0 && candidates.Count > 0) chosen.Add(candidates[cx.Random.Int(0, candidates.Count - 1)]);
        if (chosen.Count == 0) return null;
        var aliases = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (_, type) in chosen) if (!aliases.ContainsKey(type)) aliases[type] = cx.Fresh("Alias" + aliases.Count + "x");
        var nodes = chosen.ToDictionary(c => (SyntaxNode)c.Node, c => aliases[c.Type]);
        var root = cx.Root.ReplaceNodes(nodes.Keys, (o, _) => IdentifierName(nodes[o]).WithTriviaFrom(o));
        return root.WithUsings(root.Usings.AddRange(aliases.Select(a => ParseCompilationUnit($"using {a.Value} = {a.Key};\n").Usings[0])));
    }

    static bool Closed(ITypeSymbol type) => type switch
    {
        ITypeParameterSymbol => false,
        INamedTypeSymbol named => named.TypeArguments.All(Closed) && (named.ContainingType is null || Closed(named.ContainingType)),
        IArrayTypeSymbol array => Closed(array.ElementType),
        _ => true,
    };

    static CompilationUnitSyntax? SplitPartial(TransformContext cx)
    {
        var type = cx.Pick(cx.Root.DescendantNodes().OfType<ClassDeclarationSyntax>().Where(c =>
            c.Parent is CompilationUnitSyntax or BaseNamespaceDeclarationSyntax && c.Members.Count > 0 && !c.DescendantTrivia().Any(t => t.IsDirective)));
        if (type is null) return null;
        var sites = cx.Sites.ToList();
        var keep = type.Members.Where(m => sites.Any(s => m.Span.Contains(s.Span))).ToList();
        if (keep.Count == 0) keep.Add(type.Members[cx.Random.Int(0, type.Members.Count - 1)]);
        var modifiers = type.Modifiers.Any(SyntaxKind.PartialKeyword) ? type.Modifiers : type.Modifiers.Add(Token(SyntaxKind.PartialKeyword).WithTrailingTrivia(Space));
        var first = type.WithModifiers(modifiers).WithMembers(List(keep));
        var second = ClassDeclaration(type.Identifier.WithoutTrivia()).WithModifiers(TokenList(modifiers.Select(m => m.WithoutTrivia())))
            .WithTypeParameterList(type.TypeParameterList?.WithoutTrivia()).NormalizeWhitespace()
            .WithMembers(List(type.Members.Where(m => !keep.Contains(m)))).WithLeadingTrivia(LineFeed).WithTrailingTrivia(LineFeed);
        MemberDeclarationSyntax[] parts = [first, second];
        return type.Parent switch
        {
            CompilationUnitSyntax unit => unit.WithMembers(unit.Members.ReplaceRange(type, parts)),
            BaseNamespaceDeclarationSyntax space => cx.Root.ReplaceNode(space, space.WithMembers(space.Members.ReplaceRange(type, parts))),
            _ => null,
        };
    }

    static CompilationUnitSyntax? AddTypeParameter(TransformContext cx)
    {
        var model = cx.Model;
        var names = cx.Root.DescendantNodes().OfType<SimpleNameSyntax>().Select(n => model.GetSymbolInfo(n))
            .SelectMany(i => i.Symbol is { } s ? [s] : i.CandidateSymbols.ToArray()).Select(s => s.OriginalDefinition).ToHashSet(SymbolEqualityComparer.Default);
        var target = cx.Pick(cx.Root.DescendantNodes().Where(n => n is MethodDeclarationSyntax or LocalFunctionStatementSyntax).Where(n =>
            model.GetDeclaredSymbol(n) is IMethodSymbol m && !m.IsOverride && !m.IsAbstract && !m.IsExtern && !m.IsPartialDefinition &&
            m.PartialImplementationPart is null && m.PartialDefinitionPart is null && m.ExplicitInterfaceImplementations.Length == 0 &&
            m.Name != "Main" && !names.Contains(m) && !m.ContainingType.AllInterfaces.SelectMany(i => i.GetMembers(m.Name))
                .Any(x => SymbolEqualityComparer.Default.Equals(m.ContainingType.FindImplementationForInterfaceMember(x), m))));
        if (target is null) return null;
        var parameter = TypeParameter(cx.Fresh("TWrap"));
        return cx.Root.ReplaceNode(target, target switch
        {
            MethodDeclarationSyntax m => m.WithTypeParameterList(m.TypeParameterList?.AddParameters(parameter) ?? TypeParameterList(SingletonSeparatedList(parameter))),
            LocalFunctionStatementSyntax l => l.WithTypeParameterList(l.TypeParameterList?.AddParameters(parameter) ?? TypeParameterList(SingletonSeparatedList(parameter))),
            _ => target,
        });
    }
}
