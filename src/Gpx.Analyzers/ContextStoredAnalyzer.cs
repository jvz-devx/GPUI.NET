using System.Collections.Concurrent;
using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Operations;

namespace Gpx.Analyzers;

/// <summary>GPX1004: a <c>Context&lt;T&gt;</c> kept past the callback that received it. Three shapes:
/// <list type="bullet">
/// <item>an assignment (<c>=</c> or <c>??=</c>) to a field or property whose value is a <c>Context&lt;T&gt;</c>, also when it is
/// converted to <c>App</c>, or, for a field or property of this object or a static one, a lambda that captures an outer
/// <c>Context&lt;T&gt;</c>;</item>
/// <item>a field or property initializer with such a value;</item>
/// <item>a <c>Context&lt;T&gt;</c> parameter of a primary constructor used outside the constructor's own initializers (in a method,
/// an accessor or a lambda), which the compiler turns into a hidden field.</item>
/// </list>
/// A stored context outlives the lease it was handed under: later code can update the entity with no lease, or after it was
/// released, where Notify silently does nothing. Storing the context's <c>App</c> as such (a parameter typed <c>App</c>) and storing
/// <c>cx.WeakEntity</c> stay silent.</summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class ContextStoredAnalyzer : DiagnosticAnalyzer
{
    /// <inheritdoc/>
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics { get; } = ImmutableArray.Create(GpxRules.ContextStored);

    /// <inheritdoc/>
    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterCompilationStartAction(start =>
        {
            if (GpxSymbols.TryCreate(start.Compilation) is not { Context: not null } gpx) return;
            start.RegisterOperationAction(operation =>
            {
                var assignment = (IAssignmentOperation)operation.Operation;
                if (assignment.Target is IFieldReferenceOperation or IPropertyReferenceOperation && StoredContext(assignment.Value, gpx, OwnMember(assignment.Target)) is { } type)
                    operation.ReportDiagnostic(Diagnostic.Create(GpxRules.ContextStored, assignment.Syntax.GetLocation(), Name(assignment.Target), Display(type)));
            }, OperationKind.SimpleAssignment, OperationKind.CoalesceAssignment);
            start.RegisterOperationAction(operation =>
            {
                var initializer = (ISymbolInitializerOperation)operation.Operation;
                if (StoredContext(initializer.Value, gpx, lambdas: false) is not { } type) return;
                ISymbol? member = initializer switch
                {
                    IFieldInitializerOperation field => field.InitializedFields.FirstOrDefault(),
                    IPropertyInitializerOperation property => property.InitializedProperties.FirstOrDefault(),
                    _ => null,
                };
                if (member is not null)
                    operation.ReportDiagnostic(Diagnostic.Create(GpxRules.ContextStored, initializer.Value.Syntax.GetLocation(), member.Name, Display(type)));
            }, OperationKind.FieldInitializer, OperationKind.PropertyInitializer);
            // A captured primary-constructor context is reported once, at the parameter, when its type's pass ends. The set of captured
            // parameters lives for one type's pass only, so neither the order of the operations nor a partial analysis can change it.
            start.RegisterSymbolStartAction(type =>
            {
                if (type.Symbol is not INamedTypeSymbol named || !named.InstanceConstructors.Any(c => IsPrimaryConstructor(c) && c.Parameters.Any(p => gpx.ContextEntityType(p.Type) is not null)))
                    return;
                var captured = new ConcurrentDictionary<IParameterSymbol, byte>(SymbolEqualityComparer.Default);
                type.RegisterOperationAction(operation =>
                {
                    var reference = (IParameterReferenceOperation)operation.Operation;
                    var parameter = reference.Parameter;
                    if (gpx.ContextEntityType(parameter.Type) is not null && IsPrimaryConstructor(parameter.ContainingSymbol) &&
                        SymbolEqualityComparer.Default.Equals(parameter.ContainingSymbol.ContainingType, named) && Captured(reference, parameter.ContainingSymbol))
                        captured.TryAdd(parameter, 0);
                }, OperationKind.ParameterReference);
                type.RegisterSymbolEndAction(end =>
                {
                    foreach (var parameter in captured.Keys.OrderBy(p => p.Ordinal))
                        if (parameter.Locations.FirstOrDefault() is { } location)
                            end.ReportDiagnostic(Diagnostic.Create(GpxRules.ContextStored, location, parameter.Name, Display(parameter.Type)));
                });
            }, SymbolKind.NamedType);
        });
    }

    /// <summary>The <c>Context&lt;T&gt;</c> type of a stored value (through conversions to <c>App</c> or <c>object</c>), or null.
    /// A context the code creates itself is not one handed to a callback.</summary>
    static ITypeSymbol? StoredContext(IOperation value, GpxSymbols gpx, bool lambdas)
    {
        while (value is IConversionOperation conversion) value = conversion.Operand;
        if (value is IDelegateCreationOperation { Target: IAnonymousFunctionOperation function })
            return lambdas ? CapturedContext(function, gpx) : null;
        return value is not IObjectCreationOperation && gpx.ContextEntityType(value.Type) is not null ? value.Type : null;
    }

    /// <summary>The type of a <c>Context&lt;T&gt;</c> parameter of an enclosing method or lambda that a stored lambda captures.</summary>
    static ITypeSymbol? CapturedContext(IAnonymousFunctionOperation function, GpxSymbols gpx)
    {
        foreach (var reference in function.Body.Descendants().OfType<IParameterReferenceOperation>())
        {
            var parameter = reference.Parameter;
            if (gpx.ContextEntityType(parameter.Type) is null) continue;
            // A parameter of the stored lambda itself, or of a lambda nested in it, is the context Gpx passes on each call.
            bool own = false;
            for (IOperation? current = reference; current is not null && !own; current = current.Parent)
            {
                if (current is IAnonymousFunctionOperation inner && SymbolEqualityComparer.Default.Equals(inner.Symbol, parameter.ContainingSymbol)) own = true;
                if (ReferenceEquals(current, function)) break;
            }
            if (!own) return parameter.Type;
        }
        return null;
    }

    /// <summary>True for a field or property of this object or a static one. A lambda stored there lives as long as the object;
    /// one stored on another object (an element's handler in an object initializer) is that object's callback, so only the plain
    /// context is checked there.</summary>
    static bool OwnMember(IOperation target) => target switch
    {
        IMemberReferenceOperation { Instance: null } => true,
        IMemberReferenceOperation { Instance: IInstanceReferenceOperation { ReferenceKind: InstanceReferenceKind.ContainingTypeInstance } } => true,
        _ => false,
    };

    static bool IsPrimaryConstructor(ISymbol symbol) =>
        symbol is IMethodSymbol { MethodKind: MethodKind.Constructor } constructor &&
        constructor.DeclaringSyntaxReferences.FirstOrDefault()?.GetSyntax() is Microsoft.CodeAnalysis.CSharp.Syntax.TypeDeclarationSyntax;

    /// <summary>True when the reference sits in a method, accessor, lambda or local function rather than in the primary constructor's
    /// own initializers (field and property initializers, the base call): the compiler then keeps the parameter in a field.</summary>
    static bool Captured(IParameterReferenceOperation reference, ISymbol constructor)
    {
        var model = reference.SemanticModel;
        var symbol = model?.GetEnclosingSymbol(reference.Syntax.SpanStart);
        if (symbol is null) return false;
        if (symbol is IMethodSymbol { MethodKind: MethodKind.AnonymousFunction or MethodKind.LocalFunction }) return true;
        return symbol is IMethodSymbol method && !SymbolEqualityComparer.Default.Equals(method, constructor);
    }

    static string Name(IOperation target) => target switch
    {
        IFieldReferenceOperation field => field.Field.Name,
        IPropertyReferenceOperation property => property.Property.Name,
        _ => target.Syntax.ToString(),
    };

    static string Display(ITypeSymbol type) => type.ToDisplayString(SymbolDisplayFormat.CSharpShortErrorMessageFormat);
}
