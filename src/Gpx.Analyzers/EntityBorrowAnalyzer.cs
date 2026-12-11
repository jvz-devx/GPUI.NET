using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Operations;

namespace Gpx.Analyzers;

/// <summary>GPX1001: <c>Read</c>, <c>Update</c> or <c>TryUpdate</c> of an entity inside a callback that already leases it. The leases
/// come from <see cref="Leases"/>; the entity identity from <see cref="Statements.EntitySymbol"/>.</summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class EntityBorrowAnalyzer : DiagnosticAnalyzer
{
    /// <summary>Diagnostic property: the name to replace a <c>Read</c> with (the state parameter, or <c>this</c>).</summary>
    public const string StateProperty = "State";

    /// <inheritdoc/>
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics { get; } = ImmutableArray.Create(GpxRules.EntityBorrowed);

    /// <inheritdoc/>
    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterCompilationStartAction(start =>
        {
            if (GpxSymbols.TryCreate(start.Compilation) is not { } symbols) return;
            start.RegisterOperationAction(operation =>
            {
                var call = (IInvocationOperation)operation.Operation;
                if (Find(call, symbols, operation.CancellationToken) is not { } borrow) return;
                var properties = ImmutableDictionary<string, string?>.Empty;
                if (borrow.Lease.StateIsThis) properties = properties.Add(StateProperty, "this");
                else if (borrow.Lease.State is { } state) properties = properties.Add(StateProperty, state.Name);
                operation.ReportDiagnostic(Diagnostic.Create(GpxRules.EntityBorrowed, Location(call), properties,
                    borrow.Entity.Syntax.ToString(), borrow.Verb, borrow.Lease.Holder));
            }, OperationKind.Invocation);
        });
    }

    /// <summary>The span GPX1001 reports: the called member with its receiver (<c>cx.Entity.Read</c>), not the arguments.</summary>
    public static Location Location(IInvocationOperation call) =>
        call.Syntax is InvocationExpressionSyntax invocation ? invocation.Expression.GetLocation() : call.Syntax.GetLocation();

    /// <summary>A read or update of <see cref="Entity"/> inside <see cref="Lease"/>, which already leases it.</summary>
    internal sealed class Borrow(IOperation entity, string verb, Lease lease)
    {
        public IOperation Entity { get; } = entity;
        public string Verb { get; } = verb;
        public Lease Lease { get; } = lease;
    }

    /// <summary>The borrow conflict at <paramref name="call"/>, or null. Cheap type checks run first; the lease walk only for entity
    /// reads and updates.</summary>
    internal static Borrow? Find(IInvocationOperation call, GpxSymbols symbols, CancellationToken cancellation)
    {
        if (Target(call, symbols) is not { } target || Statements.EntitySymbol(target.Entity, symbols) is not { } key) return null;
        if (symbols.IsObsoleteError(call.TargetMethod)) return null;
        bool? ownHandle = null;
        foreach (var lease in Leases.At(call, symbols, cancellation))
            if (lease.Keys.Contains(key, SymbolEqualityComparer.Default) ||
                key is IFieldSymbol field && Leases.LeasesOwnView(lease, symbols) && (ownHandle ??= Statements.IsOwnHandle(field, call.SemanticModel, symbols, cancellation)))
                // A handle reassigned inside the lease may name another entity by now.
                return key is IParameterSymbol { Type: var type } && symbols.ContextEntityType(type) is not null || !Statements.IsWrittenIn(key, lease.Region)
                    ? new Borrow(target.Entity, target.Verb, lease) : null;
        return null;
    }

    /// <summary>The entity operand of a call that takes the entity's lease or reads it: Entity/WeakEntity/WindowHandle Read, Update
    /// and TryUpdate, and the headless hosts' Read and Update(entity, ...).</summary>
    internal static (IOperation Entity, string Verb)? Target(IInvocationOperation call, GpxSymbols symbols)
    {
        var method = call.TargetMethod;
        var type = method.ContainingType.OriginalDefinition;
        string verb = method.Name switch { "Read" => "read", "Update" or "TryUpdate" => "updated", _ => "" };
        if (verb.Length == 0) return null;
        if (Same(type, symbols.Entity) || Same(type, symbols.WindowHandle) || Same(type, symbols.WeakEntity))
            return method.Name == "TryUpdate" && !Same(type, symbols.WeakEntity) || call.Instance is null ? null : (call.Instance, verb);
        if (Same(type, symbols.TestAppContext) && method.Name == "Read" || Same(type, symbols.VisualTestContext) && (method.Name == "Read" || method.TypeParameters.Length == 2))
            return call.Arguments.FirstOrDefault(a => GpxSymbols.Is(a.Parameter?.Type, symbols.Entity))?.Value is { } entity ? (entity, verb) : null;
        return null;
    }

    static bool Same(ITypeSymbol a, ITypeSymbol? b) => b is not null && SymbolEqualityComparer.Default.Equals(a, b);
}
