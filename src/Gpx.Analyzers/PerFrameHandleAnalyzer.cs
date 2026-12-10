using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Operations;

namespace Gpx.Analyzers;

/// <summary>GPX7002: <c>new ListState(...)</c>, <c>new ScrollHandle()</c>, <c>new UniformListScrollHandle()</c> or <c>App.FocusHandle()</c>
/// created by an unconditional statement of <c>Render</c> and not stored in a field or property. Each frame then gets a fresh handle,
/// and the scroll position, measured heights or focus of the last frame are lost.</summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class PerFrameHandleAnalyzer : DiagnosticAnalyzer
{
    /// <inheritdoc/>
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics { get; } = ImmutableArray.Create(GpxRules.HandleCreatedInRender);

    /// <inheritdoc/>
    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterCompilationStartAction(start =>
        {
            if (RenderPhaseSymbols.TryCreate(start.Compilation) is not { } symbols) return;
            var handles = ImmutableArray.CreateBuilder<ITypeSymbol>();
            foreach (string name in new[] { "Gpx.ListState", "Gpx.ScrollHandle", "Gpx.UniformListScrollHandle" })
                if (start.Compilation.GetTypeByMetadataName(name) is { } type) handles.Add(type);
            var handleTypes = handles.ToImmutable();
            var contexts = new FrameContexts(symbols);
            start.RegisterOperationAction(operation =>
            {
                var created = operation.Operation;
                string? what = created switch
                {
                    IObjectCreationOperation { Type: { } type } when handleTypes.Contains(type, SymbolEqualityComparer.Default) => "new " + type.Name,
                    IInvocationOperation { TargetMethod: { Name: "FocusHandle", IsStatic: false, Parameters.Length: 0 } method } when
                        SymbolEqualityComparer.Default.Equals(method.ContainingType.OriginalDefinition, symbols.Gpx.App) => "App.FocusHandle()",
                    _ => null,
                };
                if (what is null || StoredInMember(created)) return;
                if (operation.ContainingSymbol is not IMethodSymbol owner || !contexts.IsRender(owner) || !Unconditional.InBody(created)) return;
                operation.ReportDiagnostic(Diagnostic.Create(GpxRules.HandleCreatedInRender,
                    created is IInvocationOperation call ? CallName.Location(call) : created.Syntax.GetLocation(), what));
            }, OperationKind.ObjectCreation, OperationKind.Invocation);
        });
    }

    /// <summary>True when the value goes straight into a field or property (<c>_list = new ListState(n)</c>): the author keeps it.</summary>
    static bool StoredInMember(IOperation created)
    {
        var operation = created;
        while (operation.Parent is IConversionOperation conversion) operation = conversion;
        return operation.Parent is ISimpleAssignmentOperation { Target: IFieldReferenceOperation or IPropertyReferenceOperation } assignment && assignment.Value == operation;
    }
}
