using System.Collections.Immutable;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CodeActions;
using Microsoft.CodeAnalysis.CodeFixes;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Operations;

namespace Gpx.Analyzers.CodeFixes;

/// <summary>Fixes GPX0001, and CS0619 where an async lambda hits one of Gpx's <c>[Obsolete(error: true)]</c> async guards, by
/// making the callback synchronous and running the code after its first await in <c>Spawn</c>:
/// <c>async (e, w, app) =&gt; { S; await E; T }</c> becomes
/// <c>(e, w, app) =&gt; { S; var pending = E; app.Spawn(async _ =&gt; { await pending; T }); }</c>. The statements before the
/// await and the awaited expression still run inside the callback (and its lease), as they did before; only the code that already ran
/// after the callback returned moves. The receiver is the callback's last App or Context parameter (a discard is renamed), else an
/// App or Context local or parameter in scope. No fix is offered when the first await is not a plain statement of the body, when the
/// moved code uses the callback's Context, Window or leased state, or for method groups, anonymous methods, callbacks with no App in
/// reach, or callbacks whose delegate returns something other than void or Task.</summary>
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

    /// <summary>GPX0001 points at the lambda's async keyword, or at the expression body whose task it drops. CS0619 covers the whole call to the obsolete member (or its name): the
    /// candidates are the async lambda arguments of that call.</summary>
    static IEnumerable<LambdaExpressionSyntax> Candidates(SyntaxNode root, Diagnostic diagnostic)
    {
        var span = diagnostic.Location.SourceSpan;
        if (diagnostic.Id == GpxRules.AsyncCallback.Id)
        {
            // The async keyword of the lambda, or the call in its body whose task it drops.
            if (root.FindNode(span, getInnermostNodeForTie: true).AncestorsAndSelf().OfType<LambdaExpressionSyntax>().FirstOrDefault() is { } lambda &&
                (lambda.AsyncKeyword.Span == span || lambda.ExpressionBody?.Span == span))
                yield return lambda;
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

    /// <summary>The body split at its first await: the statements before it, the await, the statement holding it (null for an
    /// expression body) and the statements after it.</summary>
    sealed class Split(IReadOnlyList<StatementSyntax> prefix, ExpressionSyntax operand, StatementSyntax? statement, IReadOnlyList<StatementSyntax> tail)
    {
        public IReadOnlyList<StatementSyntax> Prefix { get; } = prefix;
        /// <summary>The awaited expression, or the whole expression body whose task a non-async lambda drops.</summary>
        public ExpressionSyntax Operand { get; } = operand;
        public StatementSyntax? Statement { get; } = statement;
        public IReadOnlyList<StatementSyntax> Tail { get; } = tail;
    }

    /// <summary>Where the body can be split: an expression body that is an <c>await</c>, or a block whose first statement with an await
    /// is <c>await E;</c>, <c>x = await E;</c> or <c>var x = await E;</c>, with no await inside E and no label or goto in the body.
    /// Any other first await (inside a condition, loop, try, larger expression, <c>await using</c> or <c>await foreach</c>) gives null.</summary>
    static Split? FindSplit(LambdaExpressionSyntax lambda)
    {
        // A non-async lambda that drops a task (GPX0001 on `() => SaveAsync()`): the whole body is the operand.
        if (!lambda.AsyncKeyword.IsKind(SyntaxKind.AsyncKeyword))
            return lambda.Body is ExpressionSyntax dropped && !HasAwait(dropped)
                ? new Split(Array.Empty<StatementSyntax>(), dropped, null, Array.Empty<StatementSyntax>()) : null;
        if (lambda.Body is AwaitExpressionSyntax body)
            return HasAwait(body.Expression) ? null : new Split(Array.Empty<StatementSyntax>(), body.Expression, null, Array.Empty<StatementSyntax>());
        if (lambda.Body is not BlockSyntax block || Own(block).Any(n => n is LabeledStatementSyntax or GotoStatementSyntax)) return null;
        var statements = block.Statements;
        for (int i = 0; i < statements.Count; i++)
        {
            var statement = statements[i];
            if (statement is LocalFunctionStatementSyntax || !HasAwait(statement)) continue;
            var first = statement switch
            {
                ExpressionStatementSyntax { Expression: AwaitExpressionSyntax a } => a,
                ExpressionStatementSyntax { Expression: AssignmentExpressionSyntax { Left: IdentifierNameSyntax, Right: AwaitExpressionSyntax a } assignment }
                    when assignment.IsKind(SyntaxKind.SimpleAssignmentExpression) => a,
                LocalDeclarationStatementSyntax { Declaration.Variables: { Count: 1 } variables } declaration
                    when variables[0].Initializer?.Value is AwaitExpressionSyntax a && declaration.UsingKeyword.IsKind(SyntaxKind.None) &&
                         declaration.AwaitKeyword.IsKind(SyntaxKind.None) && !declaration.IsConst => a,
                _ => null,
            };
            if (first is null || HasAwait(first.Expression)) return null;
            return new Split(statements.Take(i).ToArray(), first.Expression, statement, statements.Skip(i + 1).ToArray());
        }
        return null;
    }

    /// <summary>The node and its descendants, not entering nested lambdas, anonymous methods or local functions.</summary>
    static IEnumerable<SyntaxNode> Own(SyntaxNode node) =>
        node.DescendantNodesAndSelf(n => n == node || n is not (AnonymousFunctionExpressionSyntax or LocalFunctionStatementSyntax));

    static bool HasAwait(SyntaxNode node) => Own(node).Any(n => n switch
    {
        AwaitExpressionSyntax => true,
        CommonForEachStatementSyntax f => f.AwaitKeyword.IsKind(SyntaxKind.AwaitKeyword),
        UsingStatementSyntax u => u.AwaitKeyword.IsKind(SyntaxKind.AwaitKeyword),
        LocalDeclarationStatementSyntax l => l.AwaitKeyword.IsKind(SyntaxKind.AwaitKeyword),
        _ => false,
    });

    /// <summary>Awaitables that are safe to create in the callback and await once later: the work they stand for has already started
    /// (Task, ValueTask and their ConfigureAwait wrappers), or nothing happens before the await (Task.Yield). The rewrite awaits the
    /// value exactly once, so a ValueTask is never awaited twice.</summary>
    static readonly string[] Hoistable =
    [
        "System.Threading.Tasks.Task", "System.Threading.Tasks.Task`1", "System.Threading.Tasks.ValueTask", "System.Threading.Tasks.ValueTask`1",
        "System.Runtime.CompilerServices.YieldAwaitable", "System.Runtime.CompilerServices.ConfiguredTaskAwaitable",
        "System.Runtime.CompilerServices.ConfiguredTaskAwaitable`1", "System.Runtime.CompilerServices.ConfiguredValueTaskAwaitable",
        "System.Runtime.CompilerServices.ConfiguredValueTaskAwaitable`1",
    ];

    /// <summary>Keeps the synchronous part of the body in the callback and moves the rest into Spawn:
    /// <c>async (s, cx) =&gt; { S; var x = await E; T }</c> becomes
    /// <c>(s, cx) =&gt; { S; var pending = E; cx.Spawn(async (_, _) =&gt; { var x = await pending; T }); }</c>.
    /// S and E still run inside the callback and its lease. Only code that already ran after the callback returned moves.
    /// Null (no fix) unless the body splits cleanly (<see cref="FindSplit"/>), E is a <see cref="Hoistable"/> awaitable, and the moved
    /// code does not use what is valid only during the callback: its Context, its Window, the leased state, or a local computed from them.</summary>
    static Result? Rewrite(LambdaExpressionSyntax lambda, SemanticModel model, GpxSymbols gpx, CancellationToken cancellation)
    {
        if (model.GetOperation(lambda, cancellation) is not IAnonymousFunctionOperation { Parent: IDelegateCreationOperation creation } function ||
            AsyncCallbacks.Find(creation, gpx) is not { } binding)
            return null;
        var parameters = function.Symbol.Parameters;
        // After the fix the lambda must bind to a synchronous overload: for a guard call, a sibling with a synchronous delegate of the
        // same arity and parameter name; otherwise the bound delegate itself, if it returns void or a plain Task (the Spawn task).
        var task = model.Compilation.GetTypeByMetadataName("System.Threading.Tasks.Task");
        if (binding.Parameter.Type is not INamedTypeSymbol { DelegateInvokeMethod: { } invoke }) return null;
        if (binding.Guarded ? !HasSynchronousSibling(binding, parameters.Length, gpx)
            : !(invoke.ReturnsVoid || SymbolEqualityComparer.Default.Equals(invoke.ReturnType, task)))
            return null;
        // The callback returns the Spawn task when its delegate returns Task, or, for a guard call whose value is used (such as
        // `_ = entity.Update(cx, async ...)`), when a synchronous sibling returns a generic result (Update<R>) the task can bind to.
        // A guard whose own delegate returns a type parameter (Wire<TKey, TTask>) would accept that task too, so it gets no return.
        bool returnsTask = binding.Guarded
            ? ValueUsed(creation) &&
              binding.Parameter.OriginalDefinition.Type is INamedTypeSymbol { DelegateInvokeMethod.ReturnType: not ITypeParameterSymbol } &&
              HasSynchronousSibling(binding, parameters.Length, gpx, genericResult: true)
            : !invoke.ReturnsVoid;

        if (FindSplit(lambda) is not { } split) return null;
        var operand = model.GetTypeInfo(split.Operand, cancellation).Type?.OriginalDefinition;
        if (operand is null || !Hoistable.Any(name => SymbolEqualityComparer.Default.Equals(operand, model.Compilation.GetTypeByMetadataName(name))))
            return null;
        // An early 'return;' cannot stay in a callback that now has to return the Spawn task.
        if (returnsTask && split.Prefix.Any(s => Own(s).OfType<ReturnStatementSyntax>().Any())) return null;

        // What the moved code must not touch: the callback's Context and Window, the entity state the call leases, and locals the
        // prefix computes from them.
        var stateTypes = parameters.Where(p => gpx.IsContext(p.Type)).Select(p => ((INamedTypeSymbol)p.Type).TypeArguments[0]).ToList();
        if (ReceiverOf(creation) is INamedTypeSymbol { TypeArguments.Length: 1 } callReceiver &&
            (GpxSymbols.Is(callReceiver, gpx.Entity) || GpxSymbols.Is(callReceiver, gpx.WeakEntity) || gpx.IsContext(callReceiver)))
            stateTypes.Add(callReceiver.TypeArguments[0]);
        var forbidden = new HashSet<ISymbol>(parameters.Where(p => gpx.IsContext(p.Type) || GpxSymbols.Is(p.Type, gpx.Window) ||
            stateTypes.Any(t => SymbolEqualityComparer.Default.Equals(t, p.Type))), SymbolEqualityComparer.Default);
        foreach (var statement in split.Prefix)
            if (Uses(statement, forbidden, model, cancellation))
                foreach (var node in Own(statement).Where(n => n is VariableDeclaratorSyntax or SingleVariableDesignationSyntax))
                    if (model.GetDeclaredSymbol(node, cancellation) is { } local) forbidden.Add(local);
        if (split.Statement is ExpressionStatementSyntax { Expression: AssignmentExpressionSyntax { Left: IdentifierNameSyntax target } } &&
            model.GetSymbolInfo(target, cancellation).Symbol is { } assigned && forbidden.Contains(assigned))
            return null;
        if (split.Tail.Any(s => Uses(s, forbidden, model, cancellation))) return null;

        // The Spawn lambda captures what the moved code uses from outside it: no ref, out or ref-struct variables.
        var movedSpans = split.Tail.Select(s => s.FullSpan).ToList();
        if (split.Statement is { } awaitStatement) movedSpans.Add(awaitStatement.FullSpan);
        foreach (var statement in split.Tail)
            foreach (var id in statement.DescendantNodesAndSelf().OfType<IdentifierNameSyntax>())
            {
                var symbol = model.GetSymbolInfo(id, cancellation).Symbol;
                bool byRef = symbol switch
                {
                    ILocalSymbol l => l.IsRef || l.Type.IsRefLikeType,
                    IParameterSymbol p => p.RefKind != RefKind.None || p.Type.IsRefLikeType,
                    _ => false,
                };
                if (byRef && symbol!.DeclaringSyntaxReferences.All(r => !movedSpans.Any(span => span.Contains(r.Span)))) return null;
            }
        // A local function declared after the await but called before it would move out of reach.
        var movedFunctions = new HashSet<ISymbol>(SymbolEqualityComparer.Default);
        foreach (var f in split.Tail.OfType<LocalFunctionStatementSyntax>())
            if (model.GetDeclaredSymbol(f, cancellation) is { } declaredFunction) movedFunctions.Add(declaredFunction);
        if (movedFunctions.Count > 0 && split.Prefix.Any(s => Uses(s, movedFunctions, model, cancellation))) return null;

        var bodyNames = new HashSet<string>(lambda.Body.DescendantTokens().Where(t => t.IsKind(SyntaxKind.IdentifierToken)).Select(t => t.ValueText));
        var movedNames = new HashSet<string>(split.Tail.Concat(split.Statement is { } s2 ? new[] { s2 } : Array.Empty<StatementSyntax>())
            .SelectMany(s => s.DescendantTokens()).Where(t => t.IsKind(SyntaxKind.IdentifierToken)).Select(t => t.ValueText));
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
        string pending = Fresh("pending");
        // Spawn's own parameters are unused by the moved code. A lone '_' would be a real parameter hiding a '_' that code uses.
        string spawnParameters = gpx.IsContext(receiverType) ? "(_, _)" : !movedNames.Contains("_") ? "_" : Fresh("spawnApp");

        // Rename parameter declarations and the body's references to them.
        var tokens = new Dictionary<SyntaxToken, string>();
        var declared = lambda switch
        {
            ParenthesizedLambdaExpressionSyntax p => p.ParameterList.Parameters.Select(x => x.Identifier).ToArray(),
            SimpleLambdaExpressionSyntax simple => new[] { simple.Parameter.Identifier },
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
        var parts = FindSplit(renamed)!;

        var modifiers = SyntaxFactory.TokenList(renamed.Modifiers.Where(m =>
            !m.IsKind(SyntaxKind.AsyncKeyword) && !(captured && m.IsKind(SyntaxKind.StaticKeyword))));
        var head = renamed.WithModifiers(modifiers).WithoutLeadingTrivia().WithoutTrailingTrivia();
        string header = head.ToFullString().Substring(0, head.Body.FullSpan.Start - head.FullSpan.Start);
        string spawnCall = (returnsTask ? "return " : "") + receiver + ".Spawn(async " + spawnParameters + " => ";
        string operandText = parts.Operand.WithoutTrivia().ToFullString();
        var awaitNode = parts.Statement?.ReplaceNode(parts.Operand, SyntaxFactory.IdentifierName(pending).WithTriviaFrom(parts.Operand));
        bool bareAwait = parts.Statement is null or ExpressionStatementSyntax { Expression: AwaitExpressionSyntax };
        var moved = (awaitNode is null ? Array.Empty<StatementSyntax>() : new[] { awaitNode }).Concat(parts.Tail).ToArray();

        string body;
        if (renamed.Body is not BlockSyntax block || !block.ToString().Contains('\n'))
        {
            string prefix = string.Concat(parts.Prefix.Select(x => x.WithoutTrivia().ToFullString() + " "));
            string inner = parts.Tail.Count == 0 && bareAwait ? "await " + pending
                : "{ " + string.Join(" ", moved.Select(x => x.WithoutTrivia().ToFullString())) + " }";
            body = "{ " + prefix + "var " + pending + " = " + operandText + "; " + spawnCall + inner + "); }";
        }
        else
        {
            var statement = parts.Statement!;
            string indent = statement.GetLeadingTrivia().LastOrDefault(t => t.IsKind(SyntaxKind.WhitespaceTrivia)).ToFullString();
            string newline = statement.GetTrailingTrivia().LastOrDefault(t => t.IsKind(SyntaxKind.EndOfLineTrivia)).ToFullString() is { Length: > 0 } eol ? eol : "\n";
            var text = new StringBuilder(block.OpenBraceToken.ToFullString());
            foreach (var p in parts.Prefix) text.Append(p.ToFullString());
            text.Append(indent).Append("var ").Append(pending).Append(" = ").Append(operandText).Append(';').Append(newline);
            if (parts.Tail.Count == 0 && bareAwait)
                text.Append(indent).Append(spawnCall).Append("await ").Append(pending).Append(");").Append(newline);
            else
            {
                text.Append(indent).Append(spawnCall.TrimEnd()).Append(newline).Append(indent).Append('{').Append(newline);
                foreach (var m in moved) text.Append(Indented(m, "    "));
                text.Append(indent).Append("});").Append(newline);
            }
            text.Append(block.CloseBraceToken.ToFullString());
            body = text.ToString();
        }
        if (SyntaxFactory.ParseExpression(header + body, options: lambda.SyntaxTree.Options) is not LambdaExpressionSyntax replacement ||
            replacement.ContainsDiagnostics)
            return null;
        replacement = replacement.WithLeadingTrivia(lambda.GetLeadingTrivia()).WithTrailingTrivia(lambda.GetTrailingTrivia());
        return new Result($"Run the code after the first await in {receiver}.Spawn", replacement);
    }

    /// <summary>The type of the call's receiver: the instance, or the first argument of an extension method call.</summary>
    static ITypeSymbol? ReceiverOf(IDelegateCreationOperation creation)
    {
        IOperation? current = creation;
        while (current is not null and not IInvocationOperation) current = current.Parent;
        if (current is not IInvocationOperation invocation) return null;
        return invocation.Instance?.Type ??
               (invocation.TargetMethod.IsExtensionMethod && invocation.Arguments.Length > 0 ? invocation.Arguments[0].Value.Type : null);
    }

    static bool Uses(SyntaxNode node, HashSet<ISymbol> symbols, SemanticModel model, CancellationToken cancellation) =>
        node.DescendantNodesAndSelf().OfType<IdentifierNameSyntax>()
            .Any(id => model.GetSymbolInfo(id, cancellation).Symbol is { } symbol && symbols.Contains(symbol));

    /// <summary>The node's text with <paramref name="extra"/> added to the indentation of every line it starts. Only whitespace trivia
    /// changes, never a token, so string literals keep their content.</summary>
    static string Indented(SyntaxNode node, string extra)
    {
        var first = node.GetFirstToken();
        return node.ReplaceTokens(node.DescendantTokens(), (original, _) =>
        {
            var previous = original.GetPreviousToken();
            bool lineStart = original == first || previous.TrailingTrivia.Count > 0 && previous.TrailingTrivia.Last().IsKind(SyntaxKind.EndOfLineTrivia);
            var trivia = new List<SyntaxTrivia>();
            foreach (var t in original.LeadingTrivia)
            {
                if (lineStart && t.IsKind(SyntaxKind.WhitespaceTrivia)) trivia.Add(SyntaxFactory.Whitespace(t.ToFullString() + extra));
                else
                {
                    if (lineStart && !t.IsKind(SyntaxKind.EndOfLineTrivia)) trivia.Add(SyntaxFactory.Whitespace(extra));
                    trivia.Add(t);
                }
                lineStart = t.IsKind(SyntaxKind.EndOfLineTrivia);
            }
            if (lineStart) trivia.Add(SyntaxFactory.Whitespace(extra));
            return original.WithLeadingTrivia(trivia);
        }).ToFullString();
    }

    static ITypeSymbol? TypeOf(ISymbol symbol) => symbol switch
    {
        ILocalSymbol local => local.Type,
        IParameterSymbol parameter => parameter.Type,
        _ => null,
    };

    /// <summary>True unless the call is an expression statement (including the body of a void arrow method or lambda).</summary>
    static bool ValueUsed(IDelegateCreationOperation creation)
    {
        IOperation? current = creation;
        while (current is not null and not IInvocationOperation) current = current.Parent;
        return current is { Parent: not IExpressionStatementOperation };
    }

    static bool HasSynchronousSibling(AsyncCallbackBinding binding, int arity, GpxSymbols gpx, bool genericResult = false)
    {
        var method = binding.Method.ReducedFrom ?? binding.Method.OriginalDefinition;
        var type = method.ContainingType;
        // Extension members (classic or C# 14 extension blocks) can have their synchronous overload in another block of the same class.
        var scope = type.ContainingType is { } outer ? outer.GetTypeMembers().Add(outer) : ImmutableArray.Create(type);
        return scope.SelectMany(t => t.GetMembers(method.Name)).OfType<IMethodSymbol>().Any(candidate =>
            !gpx.IsObsoleteError(candidate) && candidate.Parameters.Any(p => p.Name == binding.Parameter.Name &&
                p.Type is INamedTypeSymbol { DelegateInvokeMethod: { } invoke } && invoke.Parameters.Length == arity &&
                AsyncCallbacks.IsSynchronous(p.Type, gpx) && (!genericResult || invoke.ReturnType is ITypeParameterSymbol)));
    }
}
