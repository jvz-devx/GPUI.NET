using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Operations;

namespace Gpx.Analyzers;

/// <summary>GPX7004: a <c>Window.UseState</c> call on the same line as an earlier <c>UseState</c> for the same state type in the same
/// function. UseState keys its entity by <c>[CallerFilePath]</c> and <c>[CallerLineNumber]</c> (C# has no caller column; GPUI's
/// <c>#[track_caller]</c> key has one), so both calls return one entity. The line is the one the compiler passes as the caller line:
/// the line of the method name. Calls that pass the file or line themselves, and calls in different lambdas, are left alone.</summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class UseStateSameLineAnalyzer : DiagnosticAnalyzer
{
    /// <inheritdoc/>
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics { get; } = ImmutableArray.Create(GpxRules.UseStateSharedLine);

    /// <inheritdoc/>
    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterCompilationStartAction(start =>
        {
            if (GpxSymbols.TryCreate(start.Compilation) is not { Window: { } window }) return;
            start.RegisterOperationAction(operation =>
            {
                var call = (IInvocationOperation)operation.Operation;
                if (!IsLineKeyed(call, window)) return;
                var location = CallName.Location(call);
                int line = location.GetLineSpan().StartLinePosition.Line;
                var state = call.TargetMethod.TypeArguments[0];
                IOperation function = call;
                while (function.Parent is { } parent && function is not (IAnonymousFunctionOperation or ILocalFunctionOperation)) function = parent;
                foreach (var other in ThreadSymbols.Direct(function).OfType<IInvocationOperation>())
                {
                    if (ReferenceEquals(other, call) || other.Syntax.SpanStart >= call.Syntax.SpanStart || !IsLineKeyed(other, window) ||
                        !SymbolEqualityComparer.Default.Equals(other.TargetMethod.TypeArguments[0], state) ||
                        CallName.Location(other).GetLineSpan().StartLinePosition.Line != line)
                        continue;
                    operation.ReportDiagnostic(Diagnostic.Create(GpxRules.UseStateSharedLine, location,
                        state.ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat), line + 1));
                    return;
                }
            }, OperationKind.Invocation);
        });
    }

    /// <summary>A <c>Window.UseState</c> call whose caller file and line are the compiler's defaults.</summary>
    static bool IsLineKeyed(IInvocationOperation call, INamedTypeSymbol window) =>
        call.TargetMethod is { Name: "UseState", TypeArguments.Length: 1 } method && SymbolEqualityComparer.Default.Equals(method.ContainingType, window) &&
        call.Arguments.All(a => a.Parameter is not { Name: "file" or "line" } || a.ArgumentKind == ArgumentKind.DefaultValue);
}
