using System.Collections.Concurrent;
using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Operations;

namespace Gpx.Analyzers;

/// <summary>GPX3001: a main-thread Gpx member used directly in code that runs off the main thread: the body of a lambda, anonymous
/// method or method group passed to <c>BackgroundExecutor.Run</c>, <c>Task.Run</c>, <c>TaskFactory.StartNew</c>, the ThreadPool,
/// <c>new Thread</c>, <c>Parallel</c> or <c>new System.Threading.Timer</c>. Nested lambdas and local functions are not followed (they
/// may be posted back to the main thread); a method group is followed into its method when that method is declared in the same file.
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
            // A method used as several off-thread method groups is analysed (and reported) once.
            var methods = new ConcurrentDictionary<ISymbol, bool>(SymbolEqualityComparer.Default);
            start.RegisterOperationAction(operation =>
            {
                var creation = (IDelegateCreationOperation)operation.Operation;
                if (symbols.OffThreadStarter(creation) is not { } starter) return;
                var body = creation.Target switch
                {
                    IAnonymousFunctionOperation function => function.Body,
                    IMethodReferenceOperation { Method: { } method } when methods.TryAdd(method.OriginalDefinition, true) => MethodBody(method, creation, operation.CancellationToken),
                    _ => null,
                };
                if (body is null) return;
                foreach (var candidate in ThreadSymbols.Direct(body))
                    if (symbols.MainThreadMember(candidate, body) is { } member && !symbols.ReceiverReported(candidate, body))
                        operation.ReportDiagnostic(Diagnostic.Create(GpxRules.OffThread, Location(candidate),
                            member.ToDisplayString(ThreadSymbols.MemberFormat), starter, symbols.OffThreadOutcome(member)));
            }, OperationKind.DelegateCreation);
        });
    }

    /// <summary>The body of <paramref name="method"/> when it is declared in the same syntax tree as the method group (the operation's
    /// semantic model covers only that tree), else null.</summary>
    static IOperation? MethodBody(IMethodSymbol method, IOperation creation, CancellationToken cancellation)
    {
        foreach (var reference in method.DeclaringSyntaxReferences)
            if (reference.SyntaxTree == creation.Syntax.SyntaxTree && creation.SemanticModel?.GetOperation(reference.GetSyntax(cancellation), cancellation) is { } body)
                return body;
        return null;
    }

    /// <summary>The member name of an invocation or member access (<c>Read</c> in <c>store.Read(app)</c>, <c>Global</c> in
    /// <c>app.Global&lt;G&gt;()</c>, <c>Delay</c> in <c>Delay(1)</c> under <c>using static</c>), else the whole operation.</summary>
    internal static Location Location(IOperation operation)
    {
        var syntax = operation.Syntax is Microsoft.CodeAnalysis.CSharp.Syntax.InvocationExpressionSyntax invocation ? invocation.Expression : operation.Syntax;
        return syntax switch
        {
            Microsoft.CodeAnalysis.CSharp.Syntax.MemberAccessExpressionSyntax access => access.Name.Identifier.GetLocation(),
            Microsoft.CodeAnalysis.CSharp.Syntax.MemberBindingExpressionSyntax binding => binding.Name.Identifier.GetLocation(),
            Microsoft.CodeAnalysis.CSharp.Syntax.SimpleNameSyntax name => name.Identifier.GetLocation(),
            _ => operation.Syntax.GetLocation(),
        };
    }
}
