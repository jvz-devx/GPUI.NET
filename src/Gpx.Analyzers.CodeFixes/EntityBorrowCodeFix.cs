using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CodeActions;
using Microsoft.CodeAnalysis.CodeFixes;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Formatting;
using Microsoft.CodeAnalysis.Operations;

namespace Gpx.Analyzers.CodeFixes;

/// <summary>Fixes GPX1001 by using what the lease already handed out. Two shapes, nothing else:
/// <list type="bullet">
/// <item><c>e.Read(c)</c> of the leased entity becomes the callback's state parameter, or <c>this</c> in Render of the view itself.</item>
/// <item>A nested <c>e.Update(c, (s2, c2) =&gt; body)</c> or <c>weak.TryUpdate(...)</c> used as a statement (or as an expression
/// body) is inlined: <c>body</c> with <c>s2</c> and <c>c2</c> renamed to the outer state and context. Offered only when the body has
/// no <c>return</c>, is not async, and every renamed reference binds to the outer parameter at its position (nothing shadows it).</item>
/// </list>
/// Both shapes turn code that throws on every run into the code the lease intended. <c>Read&lt;R&gt;</c> projections, window-handle
/// updates and updates whose result is used get no fix.</summary>
[ExportCodeFixProvider(LanguageNames.CSharp, Name = nameof(EntityBorrowCodeFix))]
public sealed class EntityBorrowCodeFix : CodeFixProvider
{
    const string EquivalenceKey = "GPX1001.UseLease";

    /// <inheritdoc/>
    public override ImmutableArray<string> FixableDiagnosticIds { get; } = ImmutableArray.Create(GpxRules.EntityBorrowed.Id);

    /// <inheritdoc/>
    public override FixAllProvider GetFixAllProvider() => WellKnownFixAllProviders.BatchFixer;

    /// <inheritdoc/>
    public override async Task RegisterCodeFixesAsync(CodeFixContext context)
    {
        var document = context.Document;
        var root = await document.GetSyntaxRootAsync(context.CancellationToken).ConfigureAwait(false);
        var model = await document.GetSemanticModelAsync(context.CancellationToken).ConfigureAwait(false);
        if (root is null || model is null || GpxSymbols.TryCreate(model.Compilation) is not { } symbols) return;
        foreach (var diagnostic in context.Diagnostics)
        {
            if (root.FindNode(diagnostic.Location.SourceSpan, getInnermostNodeForTie: true).FirstAncestorOrSelf<InvocationExpressionSyntax>() is not { } invocation ||
                model.GetOperation(invocation, context.CancellationToken) is not IInvocationOperation call ||
                EntityBorrowAnalyzer.Find(call, symbols, context.CancellationToken) is not { } borrow)
                continue;
            var fix = call.TargetMethod.Name == "Read" ? UseState(invocation, call, borrow, model, symbols) : Inline(invocation, call, borrow, model, symbols);
            if (fix is null) continue;
            var (title, oldNode, newNodes) = fix.Value;
            context.RegisterCodeFix(CodeAction.Create(title, _ => Task.FromResult(document.WithSyntaxRoot(Replace(root, oldNode, newNodes))), EquivalenceKey), diagnostic);
        }
    }

    static SyntaxNode Replace(SyntaxNode root, SyntaxNode oldNode, ImmutableArray<SyntaxNode> newNodes) =>
        newNodes.Length == 1 ? root.ReplaceNode(oldNode, newNodes[0]) : root.ReplaceNode(oldNode, newNodes);

    /// <summary><c>e.Read(c)</c> (one argument, entity or window handle) to the lease's state parameter or <c>this</c>.</summary>
    static (string, SyntaxNode, ImmutableArray<SyntaxNode>)? UseState(InvocationExpressionSyntax invocation, IInvocationOperation call, EntityBorrowAnalyzer.Borrow borrow,
        SemanticModel model, GpxSymbols symbols)
    {
        if (call.Arguments.Length != 1 || GpxSymbols.Is(call.TargetMethod.ContainingType, symbols.WeakEntity)) return null;
        if (StateExpression(borrow.Lease, invocation, model) is not { } state) return null;
        return ($"Use '{state}' (the leased state)", invocation, ImmutableArray.Create<SyntaxNode>(state.WithTriviaFrom(invocation)));
    }

    /// <summary>The leased state as an expression valid at <paramref name="position"/>: the state parameter if that name binds to it
    /// there, or <c>this</c> in Render outside static functions.</summary>
    static ExpressionSyntax? StateExpression(Lease lease, SyntaxNode position, SemanticModel model)
    {
        if (lease.StateIsThis)
            return position.Ancestors().Any(a => a is AnonymousFunctionExpressionSyntax f && f.Modifiers.Any(SyntaxKind.StaticKeyword) ||
                                                 a is LocalFunctionStatementSyntax l && l.Modifiers.Any(SyntaxKind.StaticKeyword))
                ? null : SyntaxFactory.ThisExpression();
        return lease.State is { } state && Binds(state, position, model) ? SyntaxFactory.IdentifierName(state.Name) : null;
    }

    static bool Binds(IParameterSymbol parameter, SyntaxNode position, SemanticModel model) =>
        SymbolEqualityComparer.Default.Equals(model.LookupSymbols(position.SpanStart, name: parameter.Name).FirstOrDefault(), parameter);

    /// <summary>A nested <c>Update</c>/<c>TryUpdate</c> statement (or expression body) inlined into the outer lease.</summary>
    static (string, SyntaxNode, ImmutableArray<SyntaxNode>)? Inline(InvocationExpressionSyntax invocation, IInvocationOperation call, EntityBorrowAnalyzer.Borrow borrow,
        SemanticModel model, GpxSymbols symbols)
    {
        var type = call.TargetMethod.ContainingType;
        if (!GpxSymbols.Is(type, symbols.Entity) && !GpxSymbols.Is(type, symbols.WeakEntity)) return null;
        if (call.Arguments.Length != 2 || Unwrap(call.Arguments[1].Value) is not IDelegateCreationOperation { Target: IAnonymousFunctionOperation function } ||
            function.Syntax is not LambdaExpressionSyntax lambda || lambda.AsyncKeyword.IsKind(SyntaxKind.AsyncKeyword) || function.Symbol.Parameters.Length != 2)
            return null;
        bool statement = invocation.Parent is ExpressionStatementSyntax;
        bool expressionBody = invocation.Parent is LambdaExpressionSyntax outer && outer.ExpressionBody == invocation || invocation.Parent is ArrowExpressionClauseSyntax;
        // As an expression body the inlined expression takes the call's place, which keeps the value of Update<R> but not TryUpdate's bool.
        if (!statement && !expressionBody || expressionBody && call.TargetMethod.Name == "TryUpdate") return null;
        if (lambda.Block is { } block && (expressionBody || block.DescendantNodes(n => n is not AnonymousFunctionExpressionSyntax and not LocalFunctionStatementSyntax).OfType<ReturnStatementSyntax>().Any()))
            return null;

        // A lambda's locals may reuse names of the code around it; once inlined they may not (CS0136, CS0128). Offer nothing on a clash.
        if (Clashes(lambda.Body, lambda, invocation)) return null;

        // Rename the inner state and context parameters to the outer ones at every reference.
        var renames = new Dictionary<SyntaxNode, SyntaxNode>();
        var innerState = function.Symbol.Parameters[0];
        var innerContext = function.Symbol.Parameters[1];
        foreach (var name in lambda.Body.DescendantNodesAndSelf().OfType<IdentifierNameSyntax>())
        {
            var symbol = model.GetSymbolInfo(name).Symbol;
            ExpressionSyntax? replacement;
            if (SymbolEqualityComparer.Default.Equals(symbol, innerState)) replacement = StateExpression(borrow.Lease, name, model);
            else if (SymbolEqualityComparer.Default.Equals(symbol, innerContext))
                replacement = borrow.Lease.Context is { } context && Binds(context, name, model) ? SyntaxFactory.IdentifierName(context.Name) : null;
            else continue;
            if (replacement is null) return null;
            renames[name] = replacement.WithTriviaFrom(name);
        }
        var body = lambda.Body.ReplaceNodes(renames.Keys, (original, _) => renames[original]);
        const string title = "Use the outer lease instead of updating again";
        if (body is ExpressionSyntax expression)
        {
            if (expressionBody) return (title, invocation, ImmutableArray.Create<SyntaxNode>(expression.WithTriviaFrom(invocation)));
            var replaced = SyntaxFactory.ExpressionStatement(expression.WithoutTrivia()).WithTriviaFrom(invocation.Parent!);
            return (title, invocation.Parent!, ImmutableArray.Create<SyntaxNode>(replaced));
        }
        var inner = (BlockSyntax)body;
        var statementNode = invocation.Parent!;
        // Splice the statements into the enclosing block when they declare nothing that could collide there; else keep the block.
        bool declares = inner.Statements.Any(s => s is LocalDeclarationStatementSyntax or LocalFunctionStatementSyntax ||
                                                  s.DescendantNodes(n => n is not AnonymousFunctionExpressionSyntax and not BlockSyntax).OfType<SingleVariableDesignationSyntax>().Any());
        if (!declares && statementNode.Parent is BlockSyntax or SwitchSectionSyntax && inner.Statements.Count > 0)
            return (title, statementNode, inner.Statements.Select(s => (SyntaxNode)s.WithAdditionalAnnotations(Formatter.Annotation)).ToImmutableArray());
        return (title, statementNode, ImmutableArray.Create<SyntaxNode>(inner.WithTriviaFrom(statementNode).WithAdditionalAnnotations(Formatter.Annotation)));
    }

    /// <summary>True when a name the lambda <paramref name="body"/> declares (outside its own nested functions) is also a parameter, local, local
    /// function or range variable anywhere else in the member around <paramref name="statement"/>, outside <paramref name="lambda"/>.
    /// Wider than the scopes C# checks (a sibling lambda's local counts too), so a fix that is offered always compiles.</summary>
    static bool Clashes(CSharpSyntaxNode body, SyntaxNode lambda, SyntaxNode statement)
    {
        var inner = new HashSet<string>(Declared(body, root: body), StringComparer.Ordinal);
        if (inner.Count == 0) return false;
        var member = statement.Ancestors().FirstOrDefault(a => a is MemberDeclarationSyntax or CompilationUnitSyntax) ?? statement.SyntaxTree.GetRoot();
        return member.DescendantNodes(n => n != lambda).Where(n => !lambda.Span.Contains(n.Span)).SelectMany(n => Names(n)).Any(inner.Contains);
    }

    /// <summary>The names declared in <paramref name="node"/>'s subtree, not counting the insides of nested lambdas and local functions
    /// (only the local function's own name).</summary>
    static IEnumerable<string> Declared(SyntaxNode node, SyntaxNode root) =>
        node.DescendantNodes(n => n == root || n is not (AnonymousFunctionExpressionSyntax or LocalFunctionStatementSyntax)).SelectMany(Names);

    static IEnumerable<string> Names(SyntaxNode node)
    {
        switch (node)
        {
            case VariableDeclaratorSyntax declarator: yield return declarator.Identifier.ValueText; break;
            case SingleVariableDesignationSyntax designation: yield return designation.Identifier.ValueText; break;
            case LocalFunctionStatementSyntax function: yield return function.Identifier.ValueText; break;
            case ForEachStatementSyntax loop: yield return loop.Identifier.ValueText; break;
            case CatchDeclarationSyntax { Identifier.ValueText: { Length: > 0 } caught }: yield return caught; break;
            case ParameterSyntax parameter: yield return parameter.Identifier.ValueText; break;
            case FromClauseSyntax from: yield return from.Identifier.ValueText; break;
            case LetClauseSyntax let: yield return let.Identifier.ValueText; break;
            case JoinClauseSyntax join: yield return join.Identifier.ValueText; break;
            case JoinIntoClauseSyntax into: yield return into.Identifier.ValueText; break;
            case QueryContinuationSyntax continuation: yield return continuation.Identifier.ValueText; break;
        }
    }

    static IOperation? Unwrap(IOperation? operation)
    {
        while (operation is IConversionOperation conversion) operation = conversion.Operand;
        return operation;
    }
}
