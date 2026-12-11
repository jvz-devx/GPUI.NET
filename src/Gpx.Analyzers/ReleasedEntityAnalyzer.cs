using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Operations;

namespace Gpx.Analyzers;

/// <summary>GPX1006: <c>Read</c> or <c>Update</c> of an entity after <c>AnyEntity.Release</c> released it in the same method.
/// <para><c>Release</c> marks the entity released at once (AppCore.ReleaseEntity), and every later Read or Update of it throws
/// EntityReleasedException. The rule pairs each Release of a local or parameter with the reads and updates of the same entity
/// (<see cref="Statements.EntitySymbol"/>) in the same operation block, and asks <see cref="UseAfter"/> whether the use runs after
/// the release with no reassignment of the handle in between. A use inside an inline callback (an <c>Update</c> lambda) counts at the
/// call that runs it. Reached on every path: Error. Reached on some paths only: Warning, unless an <c>IsReleased</c> check of the
/// same handle sits between them.</para></summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class ReleasedEntityAnalyzer : DiagnosticAnalyzer
{
    /// <inheritdoc/>
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics { get; } = ImmutableArray.Create(GpxRules.EntityUsedAfterRelease);

    /// <inheritdoc/>
    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterCompilationStartAction(start =>
        {
            if (GpxSymbols.TryCreate(start.Compilation) is not { AnyEntity: { } anyEntity } gpx) return;
            start.RegisterOperationBlockStartAction(block =>
            {
                var releases = new List<(IInvocationOperation Call, ISymbol Handle)>();
                var uses = new List<(IInvocationOperation Call, IOperation Entity, string Verb)>();
                var gate = new object();
                block.RegisterOperationAction(operation =>
                {
                    var call = (IInvocationOperation)operation.Operation;
                    if (call.TargetMethod.Name == "Release" && SymbolEqualityComparer.Default.Equals(call.TargetMethod.ContainingType, anyEntity))
                    {
                        if (Statements.EntitySymbol(call.Instance, gpx) is { } handle and (ILocalSymbol or IParameterSymbol))
                            lock (gate) releases.Add((call, handle));
                    }
                    else if (call.TargetMethod.Name != "TryUpdate" && EntityBorrowAnalyzer.Target(call, gpx) is { } target && !gpx.IsObsoleteError(call.TargetMethod))
                    {
                        lock (gate) uses.Add((call, target.Entity, target.Verb));
                    }
                }, OperationKind.Invocation);
                block.RegisterOperationBlockEndAction(end =>
                {
                    if (releases.Count == 0 || uses.Count == 0) return;
                    foreach (var use in uses)
                        Analyze(end, use.Call, use.Entity, use.Verb, releases, gpx);
                });
            });
        });
    }

    static void Analyze(OperationBlockAnalysisContext context, IInvocationOperation call, IOperation entity, string verb,
        List<(IInvocationOperation Call, ISymbol Handle)> releases, GpxSymbols gpx)
    {
        if (Statements.EntitySymbol(entity, gpx) is not { } handle) return;
        (IInvocationOperation Release, bool Always)? found = null;
        foreach (var release in releases)
        {
            if (!SymbolEqualityComparer.Default.Equals(release.Handle, handle) || ReferenceEquals(release.Call, call) ||
                ThroughUpgrade(entity, gpx, release.Call, context.CancellationToken))
                continue;
            if (Hoist(call, release.Call) is not { } then) continue;
            if (UseAfter.IsReachedAfter(release.Call, then, handle, onEveryPath: true, context.CancellationToken))
            {
                found = (release.Call, true);
                break;
            }
            if (found is null && UseAfter.IsReachedAfter(release.Call, then, handle, onEveryPath: false, context.CancellationToken) &&
                !Guarded(release.Call, then, handle, gpx, context.CancellationToken))
                found = (release.Call, false);
        }
        if (found is not { } hit) return;
        var severity = hit.Always ? DiagnosticSeverity.Error : DiagnosticSeverity.Warning;
        context.ReportDiagnostic(Diagnostic.Create(GpxRules.EntityUsedAfterRelease, EntityBorrowAnalyzer.Location(call), severity,
            new[] { hit.Release.Syntax.GetLocation() }, null,
            entity.Syntax.ToString(), verb, handle.Name, hit.Always ? "on every path" : "on some paths"));
    }

    /// <summary>The operation in the release's function that runs <paramref name="use"/>: the use itself, or the call that runs the inline
    /// callback (Update, Read, WithElementState...) around it. Null when a callback in between may run later (a listener, Spawn).</summary>
    static IOperation? Hoist(IOperation use, IOperation release)
    {
        var target = Function(release);
        for (int i = 0; i < 16; i++)
        {
            var function = Function(use);
            if (ReferenceEquals(function, target)) return use;
            if (function is not IAnonymousFunctionOperation lambda) return null;
            var context = ExecutionContexts.OfFunction(lambda, CallbackTimingTable.Default);
            if (context.Timing is not (CallbackTiming.InlineLeased or CallbackTiming.InlineUnleased)) return null;
            IOperation? runner = lambda.Parent;
            while (runner is not null and not IInvocationOperation and not IObjectCreationOperation) runner = runner.Parent;
            if (runner is null) return null;
            use = runner;
        }
        return null;
    }

    static IOperation? Function(IOperation operation)
    {
        for (var current = operation.Parent; current is not null; current = current.Parent)
            if (current is IAnonymousFunctionOperation or ILocalFunctionOperation) return current;
        return null;
    }

    /// <summary>True when an <c>IsReleased</c> check of the same handle runs after the release and before the use: the author tests the
    /// handle, so a path that reaches the use is one the check let through.</summary>
    static bool Guarded(IOperation release, IOperation use, ISymbol handle, GpxSymbols gpx, CancellationToken cancellation)
    {
        var root = release;
        while (root.Parent is { } parent) root = parent;
        foreach (var operation in root.Descendants())
        {
            if (operation is not IPropertyReferenceOperation { Property.Name: "IsReleased" } check ||
                !SymbolEqualityComparer.Default.Equals(Statements.EntitySymbol(check.Instance, gpx), handle))
                continue;
            if (Hoist(check, release) is { } hoisted &&
                UseAfter.IsReachedAfter(release, hoisted, handle, onEveryPath: false, cancellation) &&
                UseAfter.IsReachedAfter(hoisted, use, handle, onEveryPath: false, cancellation))
                return true;
        }
        return false;
    }

    /// <summary>True for a use through a <c>weak.Upgrade()</c> that can run after <paramref name="release"/>: after a release it gives
    /// null rather than throwing. A local upgraded before the release (<c>var strong = weak.Upgrade()!; strong.Release(app);</c>)
    /// holds the released entity, so a use of it throws and is not excused.</summary>
    static bool ThroughUpgrade(IOperation? operation, GpxSymbols gpx, IOperation release, CancellationToken cancellation)
    {
        for (int i = 0; i < 8 && operation is not null; i++)
        {
            while (operation is IConversionOperation conversion) operation = conversion.Operand;
            switch (operation)
            {
                case IInvocationOperation { TargetMethod.Name: "Upgrade" } call when GpxSymbols.Is(call.TargetMethod.ContainingType, gpx.WeakEntity):
                    return true;
                case IConditionalAccessInstanceOperation instance:
                    IOperation? access = instance.Parent;
                    while (access is not null and not IConditionalAccessOperation) access = access.Parent;
                    operation = (access as IConditionalAccessOperation)?.Operation;
                    break;
                case IInvocationOperation { TargetMethod.Name: "Downgrade" } downgrade:
                    operation = downgrade.Instance;
                    break;
                case ILocalReferenceOperation local:
                    // var strong = weak.Upgrade(); strong?.Read(cx): excused only when the declaration can run after the release.
                    IOperation root = local;
                    while (root.Parent is { } parent) root = parent;
                    var declarator = root.Descendants().OfType<IVariableDeclaratorOperation>()
                        .FirstOrDefault(d => SymbolEqualityComparer.Default.Equals(d.Symbol, local.Local));
                    if (declarator is null || !UseAfter.IsReachedAfter(release, declarator, null, onEveryPath: false, cancellation)) return false;
                    operation = declarator.Initializer?.Value;
                    break;
                default:
                    return false;
            }
        }
        return false;
    }
}
