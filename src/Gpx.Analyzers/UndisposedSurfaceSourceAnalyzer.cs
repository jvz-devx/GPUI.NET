using System.Collections.Concurrent;
using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Operations;

namespace Gpx.Analyzers;

/// <summary>GPX5002: <c>SurfaceSource.Create(App)</c> whose result is never disposed. Only the <c>Create&lt;T&gt;(Context&lt;T&gt;)</c>
/// overload ties the source to an entity; the App overload leaves disposal to the caller. Reported when the result is discarded,
/// or stored in a local, field or auto-property that is never disposed and never handed on: every reference to it is an assignment
/// target or the receiver of a member other than <c>Dispose</c>. A source passed to a method, returned, stored elsewhere, used in
/// <c>using</c> or captured into a <c>?.</c> call counts as handed on and stays silent. Fields and properties are checked across the
/// whole type (all partial parts); locals across the member body.</summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class UndisposedSurfaceSourceAnalyzer : DiagnosticAnalyzer
{
    /// <summary>Diagnostic property: the <c>Context&lt;T&gt;</c> expression the code fix passes instead of the App argument.</summary>
    public const string ContextProperty = "Context";

    /// <inheritdoc/>
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics { get; } = ImmutableArray.Create(GpxRules.UndisposedSurfaceSource);

    /// <inheritdoc/>
    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterCompilationStartAction(start =>
        {
            if (NotifySymbols.TryCreate(start.Compilation) is not { SurfaceSource: not null } gpx) return;
            start.RegisterSymbolStartAction(symbol =>
            {
                var creates = new ConcurrentBag<IInvocationOperation>();
                var handled = new ConcurrentDictionary<ISymbol, bool>(SymbolEqualityComparer.Default);
                // Operations of nested types belong to the nested type's own pass.
                bool Own(ISymbol? member) => SymbolEqualityComparer.Default.Equals(member as INamedTypeSymbol ?? member?.ContainingType, symbol.Symbol);
                symbol.RegisterOperationAction(operation =>
                {
                    if (Own(operation.ContainingSymbol) && IsCreateApp((IInvocationOperation)operation.Operation, gpx)) creates.Add((IInvocationOperation)operation.Operation);
                }, OperationKind.Invocation);
                symbol.RegisterOperationAction(operation =>
                {
                    var member = operation.Operation switch
                    {
                        IFieldReferenceOperation field => (ISymbol)field.Field,
                        IPropertyReferenceOperation property => property.Property,
                        _ => null,
                    };
                    if (member is not null && IsSource(operation.Operation.Type, gpx) && NotifyFlow.Key(operation.Operation) is not null && HandsOn(operation.Operation))
                        handled[member.OriginalDefinition] = true;
                }, OperationKind.FieldReference, OperationKind.PropertyReference);
                symbol.RegisterSymbolEndAction(end =>
                {
                    foreach (var create in creates)
                        if (Leak(create, handled) is { } what)
                            end.ReportDiagnostic(Diagnostic.Create(GpxRules.UndisposedSurfaceSource, create.Syntax.GetLocation(),
                                ContextFor(create, gpx) is { } fix ? ImmutableDictionary<string, string?>.Empty.Add(ContextProperty, fix) : null, what));
                });
            }, SymbolKind.NamedType);
        });
    }

    static bool IsSource(ITypeSymbol? type, NotifySymbols gpx) => SymbolEqualityComparer.Default.Equals(type, gpx.SurfaceSource);

    /// <summary>True for <c>SurfaceSource.Create(App, int)</c>, the overload that is not tied to an entity.</summary>
    static bool IsCreateApp(IInvocationOperation invocation, NotifySymbols gpx) =>
        NotifySymbols.Is(invocation.TargetMethod, gpx.SurfaceSource, "Create") && !invocation.TargetMethod.IsGenericMethod &&
        invocation.TargetMethod.Parameters.Length > 0 && SymbolEqualityComparer.Default.Equals(invocation.TargetMethod.Parameters[0].Type, gpx.App);

    /// <summary>How the created source leaks ("is discarded", "is stored in 'x' and never disposed"), or null when it is disposed,
    /// handed on or out of reach.</summary>
    static string? Leak(IInvocationOperation create, ConcurrentDictionary<ISymbol, bool> handled)
    {
        IOperation value = create;
        while (value.Parent is IConversionOperation or IParenthesizedOperation) value = value.Parent;
        switch (value.Parent)
        {
            case IExpressionStatementOperation:
                return "is discarded";
            case ISimpleAssignmentOperation { Target: IDiscardOperation } discard when ReferenceEquals(discard.Value, value):
                return "is discarded";
            case ISimpleAssignmentOperation assignment when ReferenceEquals(assignment.Value, value) && assignment.Parent is IExpressionStatementOperation:
                return NotifyFlow.Key(assignment.Target) switch
                {
                    ILocalSymbol local => LocalLeak(create, local),
                    ISymbol member when member is IFieldSymbol or IPropertySymbol && !handled.ContainsKey(member.OriginalDefinition) => $"is stored in '{member.Name}', which is never disposed",
                    _ => null,
                };
            case IVariableInitializerOperation { Parent: IVariableDeclaratorOperation declarator } when !InUsing(declarator):
                return LocalLeak(create, declarator.Symbol);
            case IFieldInitializerOperation initializer when initializer.InitializedFields.Length == 1 && !handled.ContainsKey(initializer.InitializedFields[0].OriginalDefinition):
                return $"is stored in '{initializer.InitializedFields[0].Name}', which is never disposed";
            case IPropertyInitializerOperation initializer when initializer.InitializedProperties.Length == 1 && !handled.ContainsKey(initializer.InitializedProperties[0].OriginalDefinition):
                return $"is stored in '{initializer.InitializedProperties[0].Name}', which is never disposed";
            default:
                return null;
        }
    }

    static bool InUsing(IOperation operation)
    {
        for (var parent = operation.Parent; parent is not null; parent = parent.Parent)
            if (parent is IUsingDeclarationOperation or IUsingOperation) return true;
            else if (parent is not (IVariableDeclarationOperation or IVariableDeclarationGroupOperation)) return false;
        return false;
    }

    static string? LocalLeak(IOperation create, ILocalSymbol local)
    {
        var root = create;
        while (root.Parent is not null) root = root.Parent;
        foreach (var operation in root.Descendants())
            if (operation is ILocalReferenceOperation reference && SymbolEqualityComparer.Default.Equals(reference.Local, local) && HandsOn(reference))
                return null;
        return $"is stored in local '{local.Name}', which is never disposed";
    }

    /// <summary>True when this reference disposes the source or hands it on: anything except being assigned to, or being the receiver
    /// of a member other than Dispose.</summary>
    static bool HandsOn(IOperation reference)
    {
        IOperation value = reference;
        while (value.Parent is IParenthesizedOperation) value = value.Parent;
        return value.Parent switch
        {
            IAssignmentOperation assignment when ReferenceEquals(assignment.Target, value) => false,
            IInvocationOperation invocation when ReferenceEquals(invocation.Instance, value) => invocation.TargetMethod.Name == "Dispose",
            IMemberReferenceOperation member when ReferenceEquals(member.Instance, value) => false,
            _ => true,
        };
    }

    /// <summary>The <c>Context&lt;T&gt;</c> the code fix can pass instead: the operand of a cast like <c>(App)cx</c>, or the
    /// enclosing member's <c>Context&lt;T&gt;</c> parameter for its own type T.</summary>
    static string? ContextFor(IInvocationOperation create, NotifySymbols gpx)
    {
        var argument = create.Arguments.FirstOrDefault(a => a.Parameter?.Ordinal == 0)?.Value;
        if (argument is IConversionOperation { Operand: { } operand } && gpx.IsContext(operand.Type) && NotifyFlow.Key(operand) is IParameterSymbol or ILocalSymbol)
            return operand.Syntax.ToString();
        var member = create.SemanticModel?.GetEnclosingSymbol(create.Syntax.SpanStart);
        while (member is IMethodSymbol { MethodKind: MethodKind.AnonymousFunction or MethodKind.LocalFunction }) member = member.ContainingSymbol;
        if (member is IMethodSymbol method && !method.IsStatic)
            foreach (var parameter in method.Parameters)
                if (gpx.IsContext(parameter.Type) && SymbolEqualityComparer.Default.Equals(((INamedTypeSymbol)parameter.Type).TypeArguments[0], method.ContainingType) &&
                    parameter.Name != "_")
                    return parameter.Name;
        return null;
    }
}
