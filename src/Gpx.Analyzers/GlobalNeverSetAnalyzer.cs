using System.Collections.Concurrent;
using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Operations;

namespace Gpx.Analyzers;

/// <summary>GPX8004: <c>App.Global&lt;G&gt;()</c> or <c>UpdateGlobal&lt;G&gt;</c> for a global type that nothing sets. Both throw when no
/// global of type <c>G</c> is set, and globals are keyed by the exact type argument. The rule considers only types this assembly
/// declares that no other assembly can name: internal or narrower, or nested in a private type when the assembly gives
/// InternalsVisibleTo access. If no <c>SetGlobal&lt;G&gt;</c> or <c>GlobalOrDefault&lt;G&gt;</c> names <c>G</c>, every read is reported
/// at compilation end. A setter whose type argument is a type parameter could set any global, so it turns the rule off.</summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class GlobalNeverSetAnalyzer : DiagnosticAnalyzer
{
    /// <summary>Diagnostic property set when <c>Global&lt;G&gt;()</c> can become <c>GlobalOrDefault&lt;G&gt;(() =&gt; new G())</c>.</summary>
    public const string CanCreateProperty = "CanCreate";

    /// <inheritdoc/>
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics { get; } = ImmutableArray.Create(GpxRules.GlobalNeverSet);

    sealed class Read(INamedTypeSymbol type, string method, Location location, bool canCreate)
    {
        public INamedTypeSymbol Type { get; } = type;
        public string Method { get; } = method;
        public Location Location { get; } = location;
        public bool CanCreate { get; } = canCreate;
    }

    /// <inheritdoc/>
    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterCompilationStartAction(start =>
        {
            if (GpxSymbols.TryCreate(start.Compilation) is not { } gpx) return;
            var compilation = start.Compilation;
            bool friends = compilation.Assembly.GetAttributes().Any(a =>
                a.AttributeClass?.ToDisplayString() == "System.Runtime.CompilerServices.InternalsVisibleToAttribute");
            var reads = new ConcurrentBag<Read>();
            var set = new ConcurrentDictionary<ITypeSymbol, bool>(SymbolEqualityComparer.Default);
            int anySetter = 0;
            var libraries = new ConcurrentDictionary<IAssemblySymbol, bool>(SymbolEqualityComparer.Default);

            start.RegisterOperationAction(operation =>
            {
                var call = (IInvocationOperation)operation.Operation;
                var method = call.TargetMethod;
                if (MaySet(method.ContainingAssembly)) { MarkAll(method.TypeArguments); MarkSet(method.ContainingType); return; }
                if (!SymbolEqualityComparer.Default.Equals(method.ContainingType?.OriginalDefinition, gpx.App) || method.TypeArguments.Length == 0) return;
                var global = method.TypeArguments[0];
                switch (method.Name)
                {
                    case "SetGlobal" or "GlobalOrDefault":
                        if (!ContainsTypeParameter(global))
                            set[global] = true;
                        else
                            Interlocked.Exchange(ref anySetter, 1);
                        break;
                    case "Global" or "UpdateGlobal":
                        if (gpx.IsObsoleteError(method) || global is not INamedTypeSymbol type || ContainsTypeParameter(type) ||
                            !SymbolEqualityComparer.Default.Equals(type.ContainingAssembly, compilation.Assembly) || !Hidden(type, friends))
                            return;
                        var name = NameSyntax(call.Syntax);
                        bool canCreate = method.Name == "Global" && call.Arguments.Length == 0 && name is GenericNameSyntax &&
                            CanCreate(type, compilation, operation.ContainingSymbol.ContainingType);
                        reads.Add(new Read(type, method.Name, (name ?? call.Syntax).GetLocation(), canCreate));
                        break;
                }
            }, OperationKind.Invocation);

            // A library that references Gpx can set a global of a type it is handed, so a hidden type passed as a type argument to
            // such a library's method or generic type counts as set (Lib.Provide(app, new Prefs()) may call SetGlobal<T>).
            start.RegisterOperationAction(operation =>
            {
                if (((IObjectCreationOperation)operation.Operation).Type is INamedTypeSymbol created && MaySet(created.ContainingAssembly)) MarkSet(created);
            }, OperationKind.ObjectCreation);

            bool MaySet(IAssemblySymbol? assembly) => assembly is not null && !SymbolEqualityComparer.Default.Equals(assembly, compilation.Assembly) &&
                !gpx.IsGpx(assembly.GlobalNamespace) && libraries.GetOrAdd(assembly, a => a.Modules.Any(m =>
                    m.ReferencedAssemblySymbols.Contains(gpx.App.ContainingAssembly, SymbolEqualityComparer.Default)));

            void MarkSet(ITypeSymbol? type)
            {
                if (type is not INamedTypeSymbol named) return;
                set[named] = true;
                MarkAll(named.TypeArguments);
                MarkSet(named.ContainingType);
            }

            void MarkAll(ImmutableArray<ITypeSymbol> types)
            {
                foreach (var type in types)
                    if (type is IArrayTypeSymbol array) MarkSet(array.ElementType);
                    else MarkSet(type);
            }

            start.RegisterCompilationEndAction(end =>
            {
                if (Volatile.Read(ref anySetter) != 0) return;
                foreach (var read in reads)
                {
                    if (set.ContainsKey(read.Type)) continue;
                    var properties = read.CanCreate ? ImmutableDictionary<string, string?>.Empty.Add(CanCreateProperty, "true") : ImmutableDictionary<string, string?>.Empty;
                    end.ReportDiagnostic(Diagnostic.Create(GpxRules.GlobalNeverSet, read.Location, properties,
                        read.Type.ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat), read.Method));
                }
            });
        });
    }

    /// <summary>True when no other assembly can name the type: some level of it is private, or (without InternalsVisibleTo) internal.</summary>
    static bool Hidden(INamedTypeSymbol type, bool friends)
    {
        for (ISymbol? t = type; t is INamedTypeSymbol named; t = named.ContainingType)
            switch (named.DeclaredAccessibility)
            {
                case Accessibility.Private:
                    return true;
                case Accessibility.Internal or Accessibility.ProtectedAndInternal when !friends:
                    return true;
            }
        return false;
    }

    static bool ContainsTypeParameter(ITypeSymbol type) => type switch
    {
        ITypeParameterSymbol => true,
        INamedTypeSymbol named => named.TypeArguments.Any(ContainsTypeParameter) || named.ContainingType is { } outer && ContainsTypeParameter(outer),
        IArrayTypeSymbol array => ContainsTypeParameter(array.ElementType),
        _ => false,
    };

    /// <summary>A non-abstract class with a parameterless constructor the calling type can use.</summary>
    static bool CanCreate(INamedTypeSymbol type, Compilation compilation, INamedTypeSymbol? within) =>
        within is not null && type.TypeKind == TypeKind.Class && !type.IsAbstract && !type.IsStatic &&
        type.InstanceConstructors.Any(c => c.Parameters.Length == 0 && compilation.IsSymbolAccessibleWithin(c, within));

    /// <summary>The method name of the call: <c>Global&lt;G&gt;</c> in <c>app.Global&lt;G&gt;()</c>.</summary>
    static SimpleNameSyntax? NameSyntax(SyntaxNode call) => call is InvocationExpressionSyntax { Expression: var expression } ? expression switch
    {
        MemberAccessExpressionSyntax member => member.Name,
        MemberBindingExpressionSyntax binding => binding.Name,
        SimpleNameSyntax simple => simple,
        _ => null,
    } : null;
}
