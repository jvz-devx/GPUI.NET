using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Operations;

namespace Gpx.Analyzers;

/// <summary>GPX1003: <c>cx.New(...)</c> straight in the body of <c>IRender&lt;T&gt;.Render</c> or <c>IRenderOnce.Render</c>, on a
/// statement that runs every time Render runs (<see cref="Statements.IsUnconditional"/>), with a result that is thrown away: discarded,
/// passed straight to an argument, returned, or kept only in locals. Each frame then creates another entity owned by the view (or by
/// the app, for an <c>App</c> context), which lives until its owner is released. A result stored in a field, a property or through
/// <c>??=</c> is a cache and stays silent.</summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class EntityPerRenderAnalyzer : DiagnosticAnalyzer
{
    /// <summary>Diagnostic property: the name of Render's <c>Window</c> parameter, for the UseState code fix.</summary>
    public const string WindowProperty = "Window";

    /// <inheritdoc/>
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics { get; } = ImmutableArray.Create(GpxRules.EntityPerRender);

    /// <inheritdoc/>
    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterCompilationStartAction(start =>
        {
            if (GpxSymbols.TryCreate(start.Compilation) is not { } gpx || gpx.IRender is null && gpx.IRenderOnce is null) return;
            start.RegisterOperationAction(operation =>
            {
                var call = (IInvocationOperation)operation.Operation;
                if (call.TargetMethod.Name != "New" || !SymbolEqualityComparer.Default.Equals(call.TargetMethod.ContainingType, gpx.App)) return;
                if (!Statements.IsUnconditional(call) || !ThrownAway(call)) return;
                var where = ExecutionContexts.Classify(call, CallbackTimingTable.Default);
                if (where.Timing != CallbackTiming.FrameLayout || where.Function is not null || where.Method is not { } render || !IsRender(render) || !IsViewRender(render, gpx))
                    return;
                var properties = ImmutableDictionary<string, string?>.Empty;
                if (render.Parameters.FirstOrDefault(p => SymbolEqualityComparer.Default.Equals(p.Type, gpx.Window)) is { Name: not ("" or "_"), IsDiscard: false } window)
                    properties = properties.Add(WindowProperty, window.Name);
                operation.ReportDiagnostic(Diagnostic.Create(GpxRules.EntityPerRender, EntityBorrowAnalyzer.Location(call), properties,
                    call.TargetMethod.TypeArguments[0].ToDisplayString(SymbolDisplayFormat.CSharpShortErrorMessageFormat)));
            }, OperationKind.Invocation);
        });
    }

    /// <summary>A method named Render, or an explicit implementation of one (<c>IRender&lt;T&gt;.Render</c>).</summary>
    static bool IsRender(IMethodSymbol method) => method.Name == "Render" || method.ExplicitInterfaceImplementations.Any(m => m.Name == "Render");

    static bool IsViewRender(IMethodSymbol render, GpxSymbols gpx) =>
        !render.IsStatic && render.ContainingType.AllInterfaces.Any(i => GpxSymbols.Is(i, gpx.IRender) || GpxSymbols.Is(i, gpx.IRenderOnce));

    /// <summary>True when nothing outlives the frame keeps the new handle: the call is a statement, an argument, a returned value,
    /// assigned to a discard, or kept in locals that are never stored anywhere else.</summary>
    internal static bool ThrownAway(IOperation operation) => ThrownAway(operation, 0);

    static bool ThrownAway(IOperation operation, int depth)
    {
        while (operation.Parent is IConversionOperation or IParenthesizedOperation) operation = operation.Parent;
        switch (operation.Parent)
        {
            case IExpressionStatementOperation or IArgumentOperation or IReturnOperation:
                return true;
            // An element of a params list (Children(cx.New(...))), an array or a collection expression: what happens to the list decides.
            case IArrayInitializerOperation { Parent: IArrayCreationOperation array }:
                return depth < 4 && ThrownAway(array, depth + 1);
            case ICollectionExpressionOperation collection:
                return depth < 4 && ThrownAway(collection, depth + 1);
            case ISimpleAssignmentOperation assignment when ReferenceEquals(assignment.Value, operation):
                return assignment.Target switch
                {
                    IDiscardOperation => true,
                    ILocalReferenceOperation local => LocalOnly(local.Local, operation, depth),
                    _ => false,
                };
            case IVariableInitializerOperation { Parent: IVariableDeclaratorOperation declarator }:
                return LocalOnly(declarator.Symbol, operation, depth);
            default:
                return false;
        }
    }

    /// <summary>True when every read of <paramref name="local"/> is a receiver (<c>badge.Update(...)</c>) or is itself thrown away.</summary>
    static bool LocalOnly(ILocalSymbol local, IOperation anchor, int depth)
    {
        if (depth > 4) return false;
        var root = anchor;
        while (root.Parent is { } parent) root = parent;
        foreach (var reference in root.Descendants().OfType<ILocalReferenceOperation>())
        {
            if (!SymbolEqualityComparer.Default.Equals(reference.Local, local) || reference.IsDeclaration) continue;
            if (reference.Parent is ISimpleAssignmentOperation assignment && ReferenceEquals(assignment.Target, reference)) continue;
            IOperation use = reference;
            while (use.Parent is IConversionOperation or IParenthesizedOperation) use = use.Parent;
            if (use.Parent is IInvocationOperation { Instance: { } instance } && ReferenceEquals(instance, use)) continue;
            if (use.Parent is IPropertyReferenceOperation or IFieldReferenceOperation) continue;
            if (!ThrownAway(use, depth + 1)) return false;
        }
        return true;
    }
}
