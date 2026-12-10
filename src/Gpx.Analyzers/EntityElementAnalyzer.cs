using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Operations;

namespace Gpx.Analyzers;

/// <summary>GPX1002: an <c>Entity&lt;T&gt;</c> used as an element when T does not implement <c>IRender&lt;T&gt;</c>. Every
/// <c>Entity&lt;T&gt;</c> is an <c>IIntoElement</c>, so this compiles, and the first layout throws (ViewElement.RequestLayout). Found
/// at conversions to <c>IIntoElement</c> (also inside covariant <c>IEnumerable</c>, arrays and delegates), at Gpx type arguments
/// constrained to <c>IIntoElement</c> (<c>WithAnimation</c>, <c>UniformList&lt;R&gt;</c>), and at <c>IntoElement()</c> and
/// <c>ToAnyView()</c>. Only concrete classes are reported: an interface, an abstract class or a type parameter can stand for a
/// type that renders, and <c>object</c> can hold anything.</summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class EntityElementAnalyzer : DiagnosticAnalyzer
{
    /// <inheritdoc/>
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics { get; } = ImmutableArray.Create(GpxRules.EntityNotView);

    /// <inheritdoc/>
    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterCompilationStartAction(start =>
        {
            if (BorrowSymbols.TryCreate(start.Compilation) is not { IRender: { } render, IIntoElement: { } element } symbols) return;
            start.RegisterOperationAction(operation =>
            {
                var conversion = (IConversionOperation)operation.Operation;
                if (conversion.Operand.Type is not { } source || conversion.Type is not { } target || !MentionsElement(target, element)) return;
                if (NonView(source, target, symbols, render, element) is { } model)
                    Report(operation.ReportDiagnostic, conversion.Operand.Syntax.GetLocation(), model);
            }, OperationKind.Conversion);
            start.RegisterOperationAction(operation =>
            {
                var call = (IInvocationOperation)operation.Operation;
                var method = call.TargetMethod;
                if (method.Name is "IntoElement" or "ToAnyView" && BorrowSymbols.Is(method.ContainingType, symbols.Entity))
                {
                    if (NonView(method.ContainingType.TypeArguments[0], render) is { } model)
                        Report(operation.ReportDiagnostic, Name(call), model);
                    return;
                }
                if (method.IsGenericMethod && symbols.InFamily(method))
                    CheckTypeArguments(method.TypeParameters, method.TypeArguments, call, operation.ReportDiagnostic, symbols, render, element);
            }, OperationKind.Invocation);
            start.RegisterOperationAction(operation =>
            {
                var creation = (IObjectCreationOperation)operation.Operation;
                if (creation.Type is INamedTypeSymbol { IsGenericType: true } type && symbols.InFamily(type))
                    CheckTypeArguments(type.TypeParameters, type.TypeArguments, creation, operation.ReportDiagnostic, symbols, render, element);
            }, OperationKind.ObjectCreation);
        });
    }

    static void Report(Action<Diagnostic> report, Location location, ITypeSymbol model) =>
        report(Diagnostic.Create(GpxRules.EntityNotView, location, model.ToDisplayString(SymbolDisplayFormat.CSharpShortErrorMessageFormat)));

    /// <summary>The called member with its receiver (<c>store.IntoElement</c>, <c>Ui.UniformList</c>), not the arguments.</summary>
    static Location Name(IOperation call) =>
        call.Syntax is InvocationExpressionSyntax invocation ? invocation.Expression.GetLocation() : call.Syntax.GetLocation();

    /// <summary>A Gpx type parameter constrained to <c>IIntoElement</c> bound to <c>Entity&lt;Model&gt;</c>: no conversion happens, so
    /// the type argument is the only trace.</summary>
    static void CheckTypeArguments(ImmutableArray<ITypeParameterSymbol> parameters, ImmutableArray<ITypeSymbol> arguments, IOperation at, Action<Diagnostic> report,
        BorrowSymbols symbols, INamedTypeSymbol render, INamedTypeSymbol element)
    {
        for (int i = 0; i < parameters.Length && i < arguments.Length; i++)
            if (parameters[i].ConstraintTypes.Any(c => SymbolEqualityComparer.Default.Equals(c, element)) &&
                BorrowSymbols.Is(arguments[i], symbols.Entity) && NonView(((INamedTypeSymbol)arguments[i]).TypeArguments[0], render) is { } model)
            {
                Report(report, Name(at), model);
                return;
            }
    }

    /// <summary>True when <paramref name="target"/> is <c>IIntoElement</c> or carries it as a type argument or array element.</summary>
    static bool MentionsElement(ITypeSymbol target, INamedTypeSymbol element) => target switch
    {
        INamedTypeSymbol named when SymbolEqualityComparer.Default.Equals(named, element) => true,
        INamedTypeSymbol { IsGenericType: true } named => named.TypeArguments.Any(a => MentionsElement(a, element)),
        IArrayTypeSymbol array => MentionsElement(array.ElementType, element),
        _ => false,
    };

    /// <summary>The model type T when converting <paramref name="source"/> to <paramref name="target"/> turns an
    /// <c>Entity&lt;T&gt;</c> of a non-view T into an element: directly, or through a covariant generic or array.</summary>
    static ITypeSymbol? NonView(ITypeSymbol source, ITypeSymbol target, BorrowSymbols symbols, INamedTypeSymbol render, INamedTypeSymbol element)
    {
        if (SymbolEqualityComparer.Default.Equals(target, element))
            return BorrowSymbols.Is(source, symbols.Entity) ? NonView(((INamedTypeSymbol)source).TypeArguments[0], render) : null;
        if (target is IArrayTypeSymbol targetArray)
            return source is IArrayTypeSymbol sourceArray ? NonView(sourceArray.ElementType, targetArray.ElementType, symbols, render, element) : null;
        if (target is not INamedTypeSymbol { IsGenericType: true } named) return null;
        // The same generic type (Func<Entity<M>> to Func<IIntoElement>) or one of the source's interfaces (List<Entity<M>> or
        // Entity<M>[] to IEnumerable<IIntoElement>), compared argument by argument.
        IEnumerable<INamedTypeSymbol> candidates = source is INamedTypeSymbol self ? source.AllInterfaces.Prepend(self) : source.AllInterfaces;
        foreach (var candidate in candidates)
        {
            if (!SymbolEqualityComparer.Default.Equals(candidate.OriginalDefinition, named.OriginalDefinition)) continue;
            for (int i = 0; i < named.TypeArguments.Length; i++)
                if (NonView(candidate.TypeArguments[i], named.TypeArguments[i], symbols, render, element) is { } model) return model;
            return null;
        }
        return null;
    }

    /// <summary><paramref name="model"/> when it is a concrete class that does not implement <c>IRender&lt;model&gt;</c>.</summary>
    static ITypeSymbol? NonView(ITypeSymbol model, INamedTypeSymbol render)
    {
        if (model is not INamedTypeSymbol { TypeKind: TypeKind.Class, IsAbstract: false, SpecialType: not SpecialType.System_Object } named) return null;
        foreach (var @interface in named.AllInterfaces)
            if (SymbolEqualityComparer.Default.Equals(@interface.OriginalDefinition, render) &&
                SymbolEqualityComparer.Default.Equals(@interface.TypeArguments[0], named))
                return null;
        return named;
    }
}
