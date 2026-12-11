using System.Collections.Concurrent;
using System.Collections.Immutable;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Operations;

namespace Gpx.Analyzers;

/// <summary>GPX3001: a main-thread Gpx member used directly in code that runs off the main thread: the body of a lambda, anonymous
/// method or method group passed to <c>BackgroundExecutor.Run</c>, <c>Task.Run</c>, <c>TaskFactory.StartNew</c>, the ThreadPool,
/// <c>new Thread</c>, <c>Parallel</c> or <c>new System.Threading.Timer</c>. Nested lambdas and local functions are not followed (they
/// may be posted back to the main thread); a method group is followed into its method when that method is declared in the same file,
/// reported in that method's own analysis (an editor analysing one member keeps only its diagnostics), naming the first such method
/// group in the file.
/// </summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class OffThreadAnalyzer : DiagnosticAnalyzer
{
    /// <inheritdoc/>
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics { get; } = ImmutableArray.Create(GpxRules.OffThread);

    /// <inheritdoc/>
    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterCompilationStartAction(start =>
        {
            if (ThreadSymbols.TryCreate(start.Compilation) is not { } symbols) return;
            // Per file, the names passed as arguments or array elements: where a method group can meet an off-thread starter. A pure
            // function of the file's syntax, built once per file on first use; the result never depends on analysis order.
            var arguments = new ConcurrentDictionary<SyntaxTree, Lazy<ILookup<string, SyntaxNode>>>();
            ILookup<string, SyntaxNode> Arguments(SyntaxTree tree) =>
                arguments.GetOrAdd(tree, t => new Lazy<ILookup<string, SyntaxNode>>(() => ArgumentNames(t))).Value;

            // Lambdas and anonymous methods, and local functions (which share the member that passes them), at the delegate creation.
            start.RegisterOperationAction(operation =>
            {
                var creation = (IDelegateCreationOperation)operation.Operation;
                if (symbols.OffThreadStarter(creation) is not { } starter) return;
                var body = creation.Target switch
                {
                    IAnonymousFunctionOperation function => function.Body,
                    IMethodReferenceOperation { Method: { MethodKind: MethodKind.LocalFunction } local } when creation.SemanticModel is { } model &&
                        FirstStart(local, model, Arguments(model.SyntaxTree), symbols, operation.CancellationToken) is { } first &&
                        first.Creation == creation.Syntax => LocalFunctionBody(local, model, operation.CancellationToken),
                    _ => null,
                };
                if (body is not null) Report(operation.ReportDiagnostic, body, starter, symbols);
            }, OperationKind.DelegateCreation);

            // A method used as an off-thread method group: reported in its own body, as part of that method's analysis (an editor that
            // analyses one member drops diagnostics an action reports in another), once, naming the first such method group in its file.
            start.RegisterOperationBlockAction(block =>
            {
                if (block.OwningSymbol is not IMethodSymbol { MethodKind: MethodKind.Ordinary } method) return;
                foreach (var body in block.OperationBlocks)
                {
                    if (body is not IBlockOperation || body.SemanticModel is not { } model) continue;
                    var names = Arguments(model.SyntaxTree);
                    if (!names.Contains(method.Name) || FirstStart(method, model, names, symbols, block.CancellationToken) is not { } first) return;
                    Report(block.ReportDiagnostic, body, first.Starter, symbols);
                }
            });
        });
    }

    static void Report(Action<Diagnostic> report, IOperation body, string starter, ThreadSymbols symbols)
    {
        foreach (var candidate in ThreadSymbols.Direct(body))
            if (symbols.MainThreadMember(candidate, body) is { } member && !symbols.ReceiverReported(candidate, body))
                report(Diagnostic.Create(GpxRules.OffThread, Location(candidate), member.ToDisplayString(ThreadSymbols.MemberFormat), starter, symbols.OffThreadOutcome(member)));
    }

    /// <summary>Every simple name in <paramref name="tree"/> that is (or ends) an argument or an array or collection element, by name.</summary>
    static ILookup<string, SyntaxNode> ArgumentNames(SyntaxTree tree) =>
        tree.GetRoot().DescendantNodes().OfType<SimpleNameSyntax>()
            .Select(name => name.Parent is MemberAccessExpressionSyntax access && access.Name == name ? (SyntaxNode)access : name)
            .Where(expression => expression.Parent is ArgumentSyntax or InitializerExpressionSyntax or ExpressionElementSyntax)
            .ToLookup(expression => expression is MemberAccessExpressionSyntax access ? access.Name.Identifier.ValueText : ((SimpleNameSyntax)expression).Identifier.ValueText);

    /// <summary>The first method group for <paramref name="method"/> in the file, in source order, that an off-thread starter receives:
    /// its syntax and the starter's name. Null when there is none.</summary>
    static (SyntaxNode Creation, string Starter)? FirstStart(IMethodSymbol method, SemanticModel model, ILookup<string, SyntaxNode> names, ThreadSymbols symbols,
        CancellationToken cancellation)
    {
        foreach (var expression in names[method.Name].OrderBy(e => e.SpanStart))
            for (var operation = model.GetOperation(expression, cancellation); operation is not null and not IArgumentOperation; operation = operation.Parent)
                if (operation is IDelegateCreationOperation { Target: IMethodReferenceOperation { Method: { } target } } creation &&
                    SymbolEqualityComparer.Default.Equals(target.OriginalDefinition, method.OriginalDefinition) && symbols.OffThreadStarter(creation) is { } starter)
                    return (creation.Syntax, starter);
        return null;
    }

    static IOperation? LocalFunctionBody(IMethodSymbol local, SemanticModel model, CancellationToken cancellation)
    {
        foreach (var reference in local.DeclaringSyntaxReferences)
            if (reference.SyntaxTree == model.SyntaxTree && model.GetOperation(reference.GetSyntax(cancellation), cancellation) is { } body)
                return body;
        return null;
    }

    /// <summary>The member name of an invocation or member access (<c>Read</c> in <c>store.Read(app)</c>, <c>Global</c> in
    /// <c>app.Global&lt;G&gt;()</c>, <c>Delay</c> in <c>Delay(1)</c> under <c>using static</c>), else the whole operation.</summary>
    internal static Location Location(IOperation operation)
    {
        var syntax = operation.Syntax is InvocationExpressionSyntax invocation ? invocation.Expression : operation.Syntax;
        return syntax switch
        {
            MemberAccessExpressionSyntax access => access.Name.Identifier.GetLocation(),
            MemberBindingExpressionSyntax binding => binding.Name.Identifier.GetLocation(),
            SimpleNameSyntax name => name.Identifier.GetLocation(),
            _ => operation.Syntax.GetLocation(),
        };
    }
}
