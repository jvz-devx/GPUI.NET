using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Operations;

namespace Gpx.Analyzers;

/// <summary>GPX8001: an action listener registered for an interface or abstract action type. Gpx looks listeners up by the dispatched
/// action's exact runtime type (<c>action.GetType()</c>), so such a listener never runs. A listener registration is a call to a Gpx
/// method that takes a delegate whose parameter is the action: a generic one (<c>OnAction&lt;A&gt;</c>, <c>CaptureAction&lt;A&gt;</c> on
/// elements, Window and App), checked on the type argument for <c>A</c>, or one taking the action type as a <c>System.Type</c>
/// (<c>OnActionListener</c>, <c>AddGlobalActionListener</c>), checked when the argument is <c>typeof(...)</c>.</summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class ActionListenerAnalyzer : DiagnosticAnalyzer
{
    /// <inheritdoc/>
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics { get; } = ImmutableArray.Create(GpxRules.AbstractActionListener);

    /// <inheritdoc/>
    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterCompilationStartAction(start =>
        {
            if (GpxSymbols.TryCreate(start.Compilation) is not { } gpx ||
                start.Compilation.GetTypeByMetadataName("Gpx.IAction") is not { } action ||
                start.Compilation.GetTypeByMetadataName("System.Type") is not { } systemType)
                return;
            start.RegisterOperationAction(operation =>
            {
                var call = (IInvocationOperation)operation.Operation;
                var method = call.TargetMethod;
                if (!gpx.IsGpx(method) || gpx.IsObsoleteError(method)) return;
                var definition = method.OriginalDefinition;
                for (int i = 0; i < definition.TypeParameters.Length; i++)
                {
                    var parameter = definition.TypeParameters[i];
                    if (!parameter.ConstraintTypes.Contains(action, SymbolEqualityComparer.Default) || !ListensFor(definition, parameter)) continue;
                    if (Kind(method.TypeArguments[i]) is { } kind)
                        operation.ReportDiagnostic(Diagnostic.Create(GpxRules.AbstractActionListener, TypeArgumentLocation(call, i),
                            method.TypeArguments[i].ToDisplayString(SymbolDisplayFormat.CSharpShortErrorMessageFormat), kind));
                }
                foreach (var argument in call.Arguments)
                    if (argument.Parameter is { } p && SymbolEqualityComparer.Default.Equals(p.Type, systemType) &&
                        argument.Value is ITypeOfOperation typeOf && ListensFor(definition, action) && Kind(typeOf.TypeOperand) is { } kind)
                        operation.ReportDiagnostic(Diagnostic.Create(GpxRules.AbstractActionListener, typeOf.Syntax.GetLocation(),
                            typeOf.TypeOperand.ToDisplayString(SymbolDisplayFormat.CSharpShortErrorMessageFormat), kind));
            }, OperationKind.Invocation);
        });
    }

    /// <summary>True when one of the method's delegate parameters receives a value of <paramref name="actionType"/>: the listener.</summary>
    static bool ListensFor(IMethodSymbol method, ITypeSymbol actionType)
    {
        foreach (var parameter in method.Parameters)
            if (parameter.Type is INamedTypeSymbol { DelegateInvokeMethod: { } invoke })
                foreach (var p in invoke.Parameters)
                    if (SymbolEqualityComparer.Default.Equals(p.Type, actionType)) return true;
        return false;
    }

    /// <summary>"an interface" or "an abstract class" for a type no action instance can have at run time; null otherwise (type
    /// parameters included: their argument is chosen elsewhere).</summary>
    static string? Kind(ITypeSymbol type) => type switch
    {
        { TypeKind: TypeKind.Interface } => "an interface",
        { TypeKind: TypeKind.Class, IsAbstract: true } => "an abstract class",
        _ => null,
    };

    /// <summary>The written type argument for type parameter <paramref name="index"/> (<c>OnAction&lt;IEdit&gt;</c>), or the method name
    /// when the type arguments were inferred.</summary>
    static Location TypeArgumentLocation(IInvocationOperation call, int index)
    {
        var expression = (call.Syntax as InvocationExpressionSyntax)?.Expression;
        var name = expression switch
        {
            MemberAccessExpressionSyntax access => access.Name,
            MemberBindingExpressionSyntax binding => binding.Name,
            SimpleNameSyntax simple => simple,
            _ => null,
        };
        // A C# 14 extension block's own type parameters come first in the written list (e.OnAction<Div, IEdit> binds A of a
        // member of extension<T>(T e)), so the method's type arguments are the last ones written.
        int extra = name is GenericNameSyntax g ? g.TypeArgumentList.Arguments.Count - call.TargetMethod.TypeArguments.Length : -1;
        if (name is GenericNameSyntax generic && extra >= 0)
            return generic.TypeArgumentList.Arguments[index + extra].GetLocation();
        return (name ?? call.Syntax).GetLocation();
    }
}
