using System.Collections.Concurrent;
using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Operations;

namespace Gpx.Analyzers;

/// <summary>GPX8003: two action types with the same action name. A type's name is the default <c>IAction.Name</c>
/// (<c>"&lt;last namespace segment&gt;::&lt;type name&gt;"</c>, so <c>App.Ui.Editor.Copy</c> and <c>App.Ui.Terminal.Copy</c> are both
/// <c>"Ui::Copy"</c>), or a constant its <c>Name</c> implementation returns. Constant names passed to <c>ActionRegistry.Register&lt;A&gt;</c>
/// count as names of <c>A</c>. Public action types of Gpx, Gpx.Components and Gpx.Kit that keep the default name take part too, so a
/// user type named like one of them is reported. ActionRegistry throws when a second type registers a name, so a collision fails as
/// soon as both are registered in one app. Reported at compilation end, on each source type (or registration) of a name that two
/// different types share.</summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class ActionNameAnalyzer : DiagnosticAnalyzer
{
    /// <inheritdoc/>
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics { get; } = ImmutableArray.Create(GpxRules.DuplicateActionName);

    sealed class Use(string name, INamedTypeSymbol type, Location? location)
    {
        public string Name { get; } = name;
        public INamedTypeSymbol Type { get; } = type;
        public Location? Location { get; } = location;
    }

    /// <inheritdoc/>
    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterCompilationStartAction(start =>
        {
            var compilation = start.Compilation;
            if (GpxSymbols.TryCreate(compilation) is not { IAction: { } action } gpx ||
                action.GetMembers("Name").OfType<IPropertySymbol>().FirstOrDefault() is not { } defaultName)
                return;
            var registry = gpx.ActionRegistry;
            var types = new ConcurrentBag<INamedTypeSymbol>();
            var constantNames = new ConcurrentDictionary<IPropertySymbol, string>(SymbolEqualityComparer.Default);
            var registrations = new ConcurrentBag<Use>();

            start.RegisterSymbolAction(symbol =>
            {
                if (symbol.Symbol is INamedTypeSymbol type && IsConcreteAction(type, action)) types.Add(type);
            }, SymbolKind.NamedType);

            // A Name implementation that returns a constant: `public string Name => "editor::Copy";` or a getter with one return.
            start.RegisterOperationBlockAction(block =>
            {
                if (block.OwningSymbol is not IMethodSymbol { MethodKind: MethodKind.PropertyGet, AssociatedSymbol: IPropertySymbol property } ||
                    property.Name != defaultName.Name && !property.ExplicitInterfaceImplementations.Contains(defaultName, SymbolEqualityComparer.Default))
                    return;
                foreach (var operation in block.OperationBlocks)
                    if (operation is IBlockOperation { Operations: { Length: 1 } body } && body[0] is IReturnOperation { ReturnedValue.ConstantValue: { HasValue: true, Value: string name } })
                        constantNames[property] = name;
            });

            if (registry is not null)
                start.RegisterOperationAction(operation =>
                {
                    var call = (IInvocationOperation)operation.Operation;
                    if (!SymbolEqualityComparer.Default.Equals(call.TargetMethod.ContainingType, registry) || call.TargetMethod.Name != "Register" ||
                        call.TargetMethod.TypeArguments.Length != 1 || call.TargetMethod.TypeArguments[0] is not INamedTypeSymbol registered)
                        return;
                    // Register<IAction>(name, () => new Copy()): the registry keys the name on the action the factory builds.
                    if (!registered.IsSealed && FactoryType(call) is { } built) registered = built;
                    else if (!registered.IsSealed && (registered.TypeKind == TypeKind.Interface || registered.IsAbstract)) return;
                    foreach (var argument in call.Arguments)
                        if (argument.Parameter?.Type.SpecialType == SpecialType.System_String && argument.Value.ConstantValue.Value is string name)
                            registrations.Add(new Use(name, registered, argument.Value.Syntax.GetLocation()));
                }, OperationKind.Invocation);

            start.RegisterCompilationEndAction(end =>
            {
                // A registration under the type's own name adds nothing to report: the type's declaration is reported instead.
                var uses = registrations.Select(r => NameOf(r.Type, defaultName, constantNames) == r.Name ? new Use(r.Name, r.Type, null) : r).ToList();
                foreach (var type in types)
                    if (NameOf(type, defaultName, constantNames) is { } name) uses.Add(new Use(name, type, type.Locations.FirstOrDefault()));
                if (uses.Count == 0) return;
                foreach (var type in FamilyActions(compilation, gpx, action))
                    if (NameOf(type, defaultName, constantNames) is { } name) uses.Add(new Use(name, type, null));
                foreach (var group in uses.GroupBy(u => u.Name, StringComparer.Ordinal))
                {
                    var distinct = group.GroupBy(u => u.Type, SymbolEqualityComparer.Default).Select(g => g.First()).ToList();
                    if (distinct.Count < 2) continue;
                    foreach (var use in group)
                    {
                        if (use.Location is not { IsInSource: true } location) continue;
                        var other = distinct.First(u => !SymbolEqualityComparer.Default.Equals(u.Type, use.Type));
                        end.ReportDiagnostic(Diagnostic.Create(GpxRules.DuplicateActionName, location, use.Name, Display(use.Type), Display(other.Type),
                            Suggestion(use.Type)));
                    }
                }
            });
        });
    }

    /// <summary>The one concrete type every return of the factory lambda builds (<c>() =&gt; new Copy()</c>), or null.</summary>
    static INamedTypeSymbol? FactoryType(IInvocationOperation call)
    {
        INamedTypeSymbol? found = null;
        foreach (var argument in call.Arguments)
        {
            var value = argument.Value;
            while (value is IConversionOperation conversion) value = conversion.Operand;
            if (value is not IDelegateCreationOperation { Target: IAnonymousFunctionOperation lambda }) continue;
            var pending = new Stack<IOperation>();
            pending.Push(lambda.Body);
            while (pending.Count > 0)
            {
                var operation = pending.Pop();
                if (operation is IAnonymousFunctionOperation or ILocalFunctionOperation) continue;
                foreach (var child in operation.ChildOperations) pending.Push(child);
                if (operation is not IReturnOperation { ReturnedValue: { } returned }) continue;
                while (returned is IConversionOperation inner) returned = inner.Operand;
                if (returned.Type is not INamedTypeSymbol { TypeKind: TypeKind.Class or TypeKind.Struct, IsAbstract: false } type ||
                    found is not null && !SymbolEqualityComparer.Default.Equals(found, type))
                    return null;
                found = type;
            }
        }
        return found;
    }

    static bool IsConcreteAction(INamedTypeSymbol type, INamedTypeSymbol action) =>
        type.TypeKind is TypeKind.Class or TypeKind.Struct && !type.IsAbstract && !type.IsStatic &&
        type.AllInterfaces.Contains(action, SymbolEqualityComparer.Default);

    /// <summary>The action name of instances of <paramref name="type"/>: the default name when nothing implements Name, a constant
    /// implementation's value, or null when the name is computed (unknown here).</summary>
    static string? NameOf(INamedTypeSymbol type, IPropertySymbol defaultName, ConcurrentDictionary<IPropertySymbol, string> constants)
    {
        var implementation = type.FindImplementationForInterfaceMember(defaultName);
        if (implementation is null || SymbolEqualityComparer.Default.Equals(implementation, defaultName)) return DefaultName(type);
        return implementation is IPropertySymbol property && constants.TryGetValue(property.OriginalDefinition, out var name) ? name : null;
    }

    /// <summary>IAction.Name's default: <c>GetType().Namespace.Split('.')[^1] + "::" + GetType().Name</c>, or the type name alone in the
    /// global namespace. A nested type's namespace is its outermost type's; a generic type's Name ends in `n.</summary>
    static string DefaultName(INamedTypeSymbol type) =>
        type.ContainingNamespace is { IsGlobalNamespace: false } ns ? ns.Name + "::" + type.MetadataName : type.MetadataName;

    /// <summary>A unique name to suggest: the containing type or the full namespace, then the type name.</summary>
    static string Suggestion(INamedTypeSymbol type) =>
        (type.ContainingType?.Name ?? (type.ContainingNamespace is { IsGlobalNamespace: false } ns ? ns.ToDisplayString() : "app")) + "::" + type.Name;

    static string Display(ITypeSymbol type) => type.ToDisplayString(SymbolDisplayFormat.CSharpErrorMessageFormat);

    /// <summary>Public concrete action types of Gpx, Gpx.Components and Gpx.Kit (referenced assemblies only).</summary>
    static IEnumerable<INamedTypeSymbol> FamilyActions(Compilation compilation, GpxSymbols gpx, INamedTypeSymbol action)
    {
        var seen = new HashSet<IAssemblySymbol>(SymbolEqualityComparer.Default);
        foreach (var anchor in new[] { gpx.App, compilation.GetTypeByMetadataName("Gpx.Components.TextInput"), compilation.GetTypeByMetadataName("Gpx.ComponentKit.Kit") })
        {
            if (anchor?.ContainingAssembly is not { } assembly || SymbolEqualityComparer.Default.Equals(assembly, compilation.Assembly) || !seen.Add(assembly)) continue;
            var stack = new Stack<INamespaceOrTypeSymbol>();
            stack.Push(assembly.GlobalNamespace);
            while (stack.Count > 0)
                foreach (var member in stack.Pop().GetMembers())
                {
                    if (member is INamespaceSymbol ns) stack.Push(ns);
                    else if (member is INamedTypeSymbol { DeclaredAccessibility: Accessibility.Public } type)
                    {
                        stack.Push(type);
                        if (IsConcreteAction(type, action)) yield return type;
                    }
                }
        }
    }
}
