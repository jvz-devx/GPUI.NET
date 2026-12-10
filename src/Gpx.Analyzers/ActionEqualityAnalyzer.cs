using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;

namespace Gpx.Analyzers;

/// <summary>GPX8002: a non-record class implementing <c>IAction</c> that compares by reference. <c>Keymap.BindingsForAction</c> compares
/// actions with <c>Equals(object)</c> through the <c>IAction</c> interface, so only an override of <c>Equals(object)</c> (here or in a
/// base class) gives value equality; implementing <c>IEquatable&lt;T&gt;</c> alone does not. Structs and records already compare by
/// value, and abstract classes are never the runtime type of an action.</summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class ActionEqualityAnalyzer : DiagnosticAnalyzer
{
    /// <inheritdoc/>
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics { get; } = ImmutableArray.Create(GpxRules.ActionReferenceEquality);

    /// <inheritdoc/>
    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterCompilationStartAction(start =>
        {
            if (GpxSymbols.TryCreate(start.Compilation) is not { IAction: { } action }) return;
            start.RegisterSymbolAction(symbol =>
            {
                var type = (INamedTypeSymbol)symbol.Symbol;
                if (type.TypeKind != TypeKind.Class || type.IsRecord || type.IsAbstract || type.IsStatic) return;
                if (!type.AllInterfaces.Contains(action, SymbolEqualityComparer.Default) || OverridesEquals(type)) return;
                symbol.ReportDiagnostic(Diagnostic.Create(GpxRules.ActionReferenceEquality, type.Locations[0],
                    type.ToDisplayString(SymbolDisplayFormat.CSharpShortErrorMessageFormat)));
            }, SymbolKind.NamedType);
        });
    }

    /// <summary>True when the type or a base class other than <c>object</c> overrides <c>Equals(object)</c>.</summary>
    static bool OverridesEquals(INamedTypeSymbol type)
    {
        for (var t = type; t is not null && t.SpecialType != SpecialType.System_Object; t = t.BaseType)
            foreach (var member in t.GetMembers(nameof(Equals)))
                if (member is IMethodSymbol { IsOverride: true, Parameters.Length: 1 } method && method.Parameters[0].Type.SpecialType == SpecialType.System_Object)
                    return true;
        return false;
    }
}
