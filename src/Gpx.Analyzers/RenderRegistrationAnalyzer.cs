using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Operations;

namespace Gpx.Analyzers;

/// <summary>GPX6007: a lasting registration (observer, subscription, release or quit callback, global action listener, key bindings,
/// focus listener, Spawn) made by an unconditional statement of <c>Render</c>. Render runs every frame, so registrations pile up.</summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class RenderRegistrationAnalyzer : DiagnosticAnalyzer
{
    /// <inheritdoc/>
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics { get; } = ImmutableArray.Create(GpxRules.RegistrationInRender);

    /// <inheritdoc/>
    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterCompilationStartAction(start =>
        {
            if (RenderPhaseSymbols.TryCreate(start.Compilation) is not { } symbols) return;
            var contexts = new FrameContexts(symbols);
            start.RegisterOperationAction(operation =>
            {
                var call = (IInvocationOperation)operation.Operation;
                if (!IsRegistration(call.TargetMethod, symbols)) return;
                if (operation.ContainingSymbol is not IMethodSymbol owner || !contexts.IsRender(owner) || !Unconditional.InBody(call)) return;
                operation.ReportDiagnostic(Diagnostic.Create(GpxRules.RegistrationInRender, CallName.Location(call),
                    call.TargetMethod.ContainingType.Name + "." + call.TargetMethod.Name));
            }, OperationKind.Invocation);
        });
    }

    /// <summary>App and Context (instance or extension methods): Observe*, Subscribe*, On* (not OnNextFrame), Spawn*, BindKeys, AddGlobalActionListener. Window:
    /// Observe*, OnFocusIn, OnFocusOut. Frame-scoped Window registrations (OnMouseEvent, OnKeyEvent, ...) and one-shot callbacks
    /// (Defer, OnNextFrame) are fine in Render.</summary>
    static bool IsRegistration(IMethodSymbol method, RenderPhaseSymbols symbols)
    {
        if (method.DeclaredAccessibility != Accessibility.Public || symbols.Gpx.IsObsoleteError(method)) return false;
        string name = method.Name;
        // An extension on App (Kit's ObserveTheme) counts like an App method.
        var type = method.IsExtensionMethod && method.Parameters.Length > 0 ? method.Parameters[0].Type : method.IsStatic ? null : method.ContainingType;
        if (symbols.Gpx.IsApp(type) && symbols.Gpx.IsGpx(method))
            return Word(name, "Observe") || Word(name, "Subscribe") || Word(name, "Spawn") || Word(name, "On") && name != "OnNextFrame" ||
                   name is "BindKeys" or "AddGlobalActionListener";
        if (SymbolEqualityComparer.Default.Equals(type, symbols.Window))
            return Word(name, "Observe") || name is "OnFocusIn" or "OnFocusOut";
        return false;
    }

    static bool Word(string name, string word) =>
        name == word || name.Length > word.Length && name.StartsWith(word, System.StringComparison.Ordinal) && char.IsUpper(name[word.Length]);
}
