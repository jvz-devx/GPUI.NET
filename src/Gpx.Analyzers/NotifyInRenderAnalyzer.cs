namespace Gpx.Analyzers;

/// <summary>GPX2002: an <c>IRender&lt;T&gt;.Render</c> that unconditionally notifies the view it renders (<c>cx.Notify()</c>,
/// <c>cx.Entity.Notify(cx)</c>, <c>cx.Notify(cx.EntityId)</c>). A notify during the draw only invalidates the view for the next frame:
/// it requests no frame and runs no observers, so the change shows only when something else redraws. Calls inside lambdas and local
/// functions run later and are not reported.</summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class NotifyInRenderAnalyzer() : GpxAnalyzer([GpxRules.NotifyInRender],
    OnOperation(GpxSymbols.TryCreate, AnalyzeOperation, OperationKind.Invocation))
{
    static void AnalyzeOperation(OperationAnalysisContext operation, GpxSymbols gpx)
    {
        var invocation = (IInvocationOperation)operation.Operation;
        if (!gpx.IsNotify(invocation, out var notified, out _) || NotifyFlow.Key(notified) is not IParameterSymbol parameter) return;
        if (operation.ContainingSymbol is not IMethodSymbol render || !SymbolEqualityComparer.Default.Equals(parameter.ContainingSymbol, render)) return;
        if (NotifyFlow.EnclosingFunction(invocation) is not null || gpx.RenderInterfaceMethod(render) is null || !gpx.IsContext(parameter.Type)) return;
        if (Statements.MemberBody(invocation) is not { } body || !NotifyFlow.IsUnconditional(invocation, body)) return;
        operation.ReportDiagnostic(Diagnostic.Create(GpxRules.NotifyInRender, invocation.Syntax.GetLocation(), render.ContainingType.Name));
    }
}
