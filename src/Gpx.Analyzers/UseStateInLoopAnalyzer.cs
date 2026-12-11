using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Operations;
using Microsoft.CodeAnalysis.Text;

namespace Gpx.Analyzers;

/// <summary>GPX7001: <c>Window.UseState</c> in a loop, a <c>Ui.List</c> item builder or a per-item callback (a LINQ method,
/// <c>List&lt;T&gt;.ForEach</c>, <c>Array.ForEach</c>) (its key is the file and line, so every iteration gets the same entity), or
/// <c>UseKeyedState</c> there with a key that uses nothing declared in the loop or callback.</summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class UseStateInLoopAnalyzer : DiagnosticAnalyzer
{
    /// <inheritdoc/>
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics { get; } = ImmutableArray.Create(GpxRules.UseStateInLoop);

    /// <inheritdoc/>
    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterCompilationStartAction(start =>
        {
            if (RenderPhaseSymbols.TryCreate(start.Compilation) is not { } symbols) return;
            start.RegisterOperationAction(operation =>
            {
                var call = (IInvocationOperation)operation.Operation;
                if (Find(call, symbols) is not { } repeat) return;
                operation.ReportDiagnostic(Diagnostic.Create(GpxRules.UseStateInLoop, CallName.Location(call), call.TargetMethod.Name,
                    repeat is ILoopOperation ? "in a loop" : IsItemBuilder((IAnonymousFunctionOperation)repeat, symbols) ? "in a Ui.List item builder" : "in a per-item callback"));
            }, OperationKind.Invocation);
        });
    }

    /// <summary>The loop or item-builder lambda that repeats <paramref name="call"/> with the same key, else null.</summary>
    internal static IOperation? Find(IInvocationOperation call, RenderPhaseSymbols symbols)
    {
        var method = call.TargetMethod;
        if (method.Name is not ("UseState" or "UseKeyedState") || !SymbolEqualityComparer.Default.Equals(method.ContainingType, symbols.Window)) return null;
        for (var parent = call.Parent; parent is not null; parent = parent.Parent)
        {
            switch (parent)
            {
                case ILoopOperation loop:
                    return KeyVaries(call, loop.Syntax.Span) ? null : loop;
                case IAnonymousFunctionOperation function:
                    return (IsItemBuilder(function, symbols) || IsPerItemCallback(function, symbols)) && !KeyVaries(call, function.Syntax.Span) ? function : null;
                case ILocalFunctionOperation or IMethodBodyBaseOperation:
                    return null;
            }
        }
        return null;
    }

    /// <summary>True for UseKeyedState whose key reads a local or parameter declared inside <paramref name="scope"/>.</summary>
    static bool KeyVaries(IInvocationOperation call, TextSpan scope)
    {
        if (call.TargetMethod.Name != "UseKeyedState") return false;
        foreach (var argument in call.Arguments)
            if (argument.Parameter?.Ordinal == 0)
                foreach (var node in argument.Value.DescendantsAndSelf())
                {
                    ISymbol? read = node switch { ILocalReferenceOperation l => l.Local, IParameterReferenceOperation p => p.Parameter, _ => null };
                    if (read is null) continue;
                    foreach (var reference in read.DeclaringSyntaxReferences)
                        if (scope.Contains(reference.Span)) return true;
                }
        return false;
    }

    /// <summary>A lambda passed to a <c>System.Linq.Enumerable</c> method (<c>Select</c>, <c>SelectMany</c>, ...), <c>List&lt;T&gt;.ForEach</c>
    /// or <c>Array.ForEach</c>: it runs once per item, during the Render that builds the sequence.</summary>
    static bool IsPerItemCallback(IAnonymousFunctionOperation function, RenderPhaseSymbols symbols)
    {
        IOperation? current = function.Parent;
        while (current is IDelegateCreationOperation or IConversionOperation) current = current.Parent;
        if (current is not IArgumentOperation { Parameter.ContainingSymbol: IMethodSymbol method }) return false;
        var type = method.ContainingType?.OriginalDefinition;
        return SymbolEqualityComparer.Default.Equals(type, symbols.Enumerable) ||
               method.Name == "ForEach" && (SymbolEqualityComparer.Default.Equals(type, symbols.ListOfT) || SymbolEqualityComparer.Default.Equals(type, symbols.Array));
    }

    /// <summary>The builder of <c>Ui.List</c> or <c>new ListElement</c>: Gpx calls it once per item, under the list's own element.</summary>
    static bool IsItemBuilder(IAnonymousFunctionOperation function, RenderPhaseSymbols symbols)
    {
        IOperation? current = function.Parent;
        while (current is IDelegateCreationOperation or IConversionOperation) current = current.Parent;
        if (current is not IArgumentOperation { Parameter.ContainingSymbol: IMethodSymbol method }) return false;
        return method.Name == "List" && SymbolEqualityComparer.Default.Equals(method.ContainingType, symbols.Ui) ||
               method.MethodKind == MethodKind.Constructor && SymbolEqualityComparer.Default.Equals(method.ContainingType, symbols.ListElement);
    }
}
