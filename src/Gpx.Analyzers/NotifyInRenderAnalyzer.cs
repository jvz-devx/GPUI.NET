using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Operations;

namespace Gpx.Analyzers;

/// <summary>GPX2002: an <c>IRender&lt;T&gt;.Render</c> that unconditionally notifies the view it renders (<c>cx.Notify()</c>,
/// <c>cx.Entity.Notify(cx)</c>, <c>cx.Notify(cx.EntityId)</c>). A notify during the draw only invalidates the view for the next frame:
/// it requests no frame and runs no observers, so the change shows only when something else redraws. Calls inside lambdas and local
/// functions run later and are not reported.</summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class NotifyInRenderAnalyzer : DiagnosticAnalyzer
{
    /// <inheritdoc/>
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics { get; } = ImmutableArray.Create(GpxRules.NotifyInRender);

    /// <inheritdoc/>
    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterCompilationStartAction(start =>
        {
            if (NotifySymbols.TryCreate(start.Compilation) is not { } gpx) return;
            start.RegisterOperationAction(operation =>
            {
                var invocation = (IInvocationOperation)operation.Operation;
                if (!gpx.IsNotify(invocation, out var notified, out _) || NotifyFlow.Key(notified) is not IParameterSymbol parameter) return;
                if (operation.ContainingSymbol is not IMethodSymbol render || !SymbolEqualityComparer.Default.Equals(parameter.ContainingSymbol, render)) return;
                if (NotifyFlow.EnclosingFunction(invocation) is not null || gpx.RenderInterfaceMethod(render) is null || !gpx.IsContext(parameter.Type)) return;
                if (Body(invocation) is not { } body || !NotifyFlow.IsUnconditional(invocation, body)) return;
                operation.ReportDiagnostic(Diagnostic.Create(GpxRules.NotifyInRender, invocation.Syntax.GetLocation(), render.ContainingType.Name));
            }, OperationKind.Invocation);
        });
    }

    /// <summary>The block body of the member that contains <paramref name="operation"/>.</summary>
    static IOperation? Body(IOperation operation)
    {
        var root = operation;
        while (root.Parent is not null) root = root.Parent;
        return root is IMethodBodyOperation method ? method.BlockBody ?? method.ExpressionBody : root;
    }
}
