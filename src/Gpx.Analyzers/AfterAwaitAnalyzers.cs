using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Operations;

namespace Gpx.Analyzers;

/// <summary>GPX4002: <c>WeakEntity&lt;T&gt;.Update</c> or <c>Read</c> reached after an await in a Spawn body, with no
/// <c>Upgrade()</c> check of the same handle in between. Both throw <c>EntityReleasedException</c> once the entity is gone.</summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class WeakAfterAwaitAnalyzer : DiagnosticAnalyzer
{
    /// <summary>Diagnostic property set (to "true") when the call is the void <c>Update(App, Action)</c> as a statement, which the code
    /// fix turns into <c>TryUpdate</c>.</summary>
    public const string TryUpdateProperty = "TryUpdate";

    /// <inheritdoc/>
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics { get; } = ImmutableArray.Create(GpxRules.WeakAfterAwait);

    /// <inheritdoc/>
    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterCompilationStartAction(start =>
        {
            if (ThreadSymbols.TryCreate(start.Compilation) is not { } symbols) return;
            start.RegisterOperationAction(operation =>
            {
                if (SpawnFlow.Of(operation, symbols) is not { } flow) return;
                foreach (var candidate in flow.Uses)
                {
                    if (candidate is not IInvocationOperation { Instance: { } instance, TargetMethod: { Name: "Update" or "Read" } method } call ||
                        !symbols.IsWeakEntity(method.ContainingType) || symbols.Gpx.IsObsoleteError(method) || !flow.AfterAwait(call))
                        continue;
                    if (flow.ScopeKeepsAlive(instance, call)) continue;
                    if (flow.Guarded(instance, call, IsUpgrade)) continue;
                    var properties = method.Name == "Update" && call.Parent is IExpressionStatementOperation && ConvertsToAction(call, method)
                        ? ImmutableDictionary<string, string?>.Empty.Add(TryUpdateProperty, "true") : ImmutableDictionary<string, string?>.Empty;
                    operation.ReportDiagnostic(Diagnostic.Create(GpxRules.WeakAfterAwait, OffThreadAnalyzer.Location(call), properties,
                        method.ToDisplayString(ThreadSymbols.MemberFormat)));
                }

                // TryUpdate takes only an Action. The void Update takes one too; Update<R> (which an expression lambda such as
                // `(s, c) => s.Count++` binds to) qualifies when its lambda body is an expression that is also a statement.
                static bool ConvertsToAction(IInvocationOperation call, IMethodSymbol method) =>
                    method.ReturnsVoid || call.Arguments.Length == 2 && call.Arguments[1].Value.Syntax is
                        Microsoft.CodeAnalysis.CSharp.Syntax.LambdaExpressionSyntax { ExpressionBody: { } body } && body is
                        Microsoft.CodeAnalysis.CSharp.Syntax.AssignmentExpressionSyntax or Microsoft.CodeAnalysis.CSharp.Syntax.InvocationExpressionSyntax or
                        Microsoft.CodeAnalysis.CSharp.Syntax.BaseObjectCreationExpressionSyntax or Microsoft.CodeAnalysis.CSharp.Syntax.AwaitExpressionSyntax or
                        Microsoft.CodeAnalysis.CSharp.Syntax.PostfixUnaryExpressionSyntax { RawKind: (int)Microsoft.CodeAnalysis.CSharp.SyntaxKind.PostIncrementExpression or (int)Microsoft.CodeAnalysis.CSharp.SyntaxKind.PostDecrementExpression } or
                        Microsoft.CodeAnalysis.CSharp.Syntax.PrefixUnaryExpressionSyntax { RawKind: (int)Microsoft.CodeAnalysis.CSharp.SyntaxKind.PreIncrementExpression or (int)Microsoft.CodeAnalysis.CSharp.SyntaxKind.PreDecrementExpression };

                bool IsUpgrade(IOperation o) => o is IInvocationOperation { TargetMethod: { Name: "Upgrade" } m } && symbols.IsWeakEntity(m.ContainingType);
            }, OperationKind.AnonymousFunction);
        });
    }
}

/// <summary>GPX4003: a throwing member of a captured <c>Entity&lt;T&gt;</c> (<c>Read</c>, <c>Update</c>), window handle (<c>Read</c>,
/// <c>Update</c>) or <c>Window</c> (<c>Focus</c>, <c>ReplaceRoot</c>, and <c>FocusHandle.Focus(window)</c>) reached after an await in
/// a Spawn body with no <c>IsReleased</c>/<c>IsOpen</c>/<c>IsClosed</c> check of the same value in between; also any call on
/// <c>weak.Upgrade()!</c> after an await.</summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class StrongAfterAwaitAnalyzer : DiagnosticAnalyzer
{
    /// <summary>Diagnostic property naming the guard the code fix wraps the statement in ("!w.IsClosed" style: "IsClosed" or "IsOpen").</summary>
    public const string GuardProperty = "Guard";

    /// <inheritdoc/>
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics { get; } = ImmutableArray.Create(GpxRules.StrongAfterAwait);

    /// <inheritdoc/>
    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterCompilationStartAction(start =>
        {
            if (ThreadSymbols.TryCreate(start.Compilation) is not { } symbols) return;
            start.RegisterOperationAction(operation =>
            {
                if (SpawnFlow.Of(operation, symbols) is not { } flow) return;
                foreach (var candidate in flow.Uses)
                {
                    if (candidate is not IInvocationOperation call || !flow.AfterAwait(call)) continue;
                    var method = call.TargetMethod;
                    if (symbols.Gpx.IsObsoleteError(method)) continue;
                    if (call.Instance is { } upgraded && SpawnFlow.IsNullForgiven(upgraded) && ThreadSymbols.Unwrap(upgraded) is IInvocationOperation
                        { TargetMethod: { Name: "Upgrade" } upgrade } upgradeCall && symbols.IsWeakEntity(upgrade.ContainingType))
                    {
                        if (upgradeCall.Instance is { } weakHandle && flow.ScopeKeepsAlive(weakHandle, call)) continue;
                        Report(operation, call, null, upgraded.Syntax.ToString() + "!", "entity", "the Upgrade() result for null", null);
                        continue;
                    }
                    var (target, kind, guard) = Target(call, symbols);
                    if (target is null || SpawnFlow.SymbolOf(target) is not { } symbol) continue;
                    // A body local counts when it holds a weak.Upgrade() result taken before an await (the entity can go meanwhile),
                    // unless it was upgraded from the entity-scoped Spawn's own handle, whose scope ends the body on release.
                    // So does a body local that is never written again and holds a captured value (`var e = counter;`).
                    if (!flow.IsCaptured(symbol) && !AliasesCapture(target, flow) &&
                        (symbol is not ILocalSymbol local || flow.UpgradedFrom(local, symbols) is not { } source ||
                        !flow.HeldAcrossAwait(local, call) || flow.ScopeKeepsAlive(source, call)))
                        continue;
                    if (flow.Guarded(target, call, o => o is IPropertyReferenceOperation { Property: { Name: var name } property } && name == guard && symbols.Gpx.IsGpx(property))) continue;
                    // The entity that owns this cx.Spawn: releasing it cancels the scope, so the body never resumes without it.
                    if (kind == "entity" && flow.OwnerKeepsAlive(target, call)) continue;
                    string text = target.Syntax.ToString();
                    Report(operation, call, target, text, kind!, $"'{text}.{guard}'", guard);
                }
            }, OperationKind.AnonymousFunction);
        });
    }

    /// <summary>True when <paramref name="target"/> is a body local declared from a captured local, parameter, field or property and
    /// never written again, followed through further such locals.</summary>
    static bool AliasesCapture(IOperation target, SpawnFlow flow)
    {
        var current = ThreadSymbols.Unwrap(target);
        for (int depth = 0; depth < 4 && current is ILocalReferenceOperation local && Statements.AliasOf(local) is { } source; depth++)
        {
            current = ThreadSymbols.Unwrap(source);
            if (SpawnFlow.SymbolOf(current) is { } symbol && flow.IsCaptured(symbol)) return true;
        }
        return false;
    }

    /// <summary>The captured value a throwing call depends on, what it is, and the property that says it is still usable.</summary>
    static (IOperation? Target, string? Kind, string? Guard) Target(IInvocationOperation call, ThreadSymbols symbols)
    {
        var method = call.TargetMethod;
        var type = method.ContainingType;
        if (call.Instance is { } instance)
        {
            if (symbols.IsEntity(type) && method.Name is "Read" or "Update") return (instance, "entity", "IsReleased");
            if (symbols.IsWindowHandle(type) && method.Name is "Read" or "Update") return (instance, "window", "IsOpen");
            if (symbols.IsWindow(type) && method.Name is "Focus" or "ReplaceRoot") return (instance, "window", "IsClosed");
        }
        if (SymbolEqualityComparer.Default.Equals(type, symbols.FocusHandle) && method.Name == "Focus")
            foreach (var argument in call.Arguments)
                if (symbols.IsWindow(argument.Value.Type)) return (argument.Value, "window", "IsClosed");
        return (null, null, null);
    }

    static void Report(OperationAnalysisContext context, IInvocationOperation call, IOperation? target, string receiver, string kind, string check, string? guard)
    {
        // Window and window-handle uses get a guard fix: `if (!w.IsClosed) ...` or `if (h.IsOpen) ...`, with the checked value as the
        // additional location. Entities do not (capture a WeakEntity and use TryUpdate instead).
        bool fixable = target is not null && guard is "IsClosed" or "IsOpen" && call.Parent is IExpressionStatementOperation;
        var properties = fixable ? ImmutableDictionary<string, string?>.Empty.Add(GuardProperty, guard) : ImmutableDictionary<string, string?>.Empty;
        context.ReportDiagnostic(Diagnostic.Create(GpxRules.StrongAfterAwait, OffThreadAnalyzer.Location(call),
            fixable ? new[] { target!.Syntax.GetLocation() } : null, properties,
            call.TargetMethod.ToDisplayString(ThreadSymbols.MemberFormat), receiver, kind, check));
    }
}
