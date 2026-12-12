using System.Collections.Generic;

namespace Gpx.Analyzers;

/// <summary>GPX6001, GPX6003, GPX6004 and GPX6005: a Window method that only works in one part of the frame, called where
/// the shared execution-context classifier knows it runs somewhere else. Each runtime method throws there (<c>RequirePaintPhase</c>,
/// <c>DeferDrawTracked</c>, <c>UseKeyedState</c>, <c>RequireFrame</c>). Silent wherever the context is Unknown.</summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class FramePhaseAnalyzer : DiagnosticAnalyzer
{
    // Rule, the Window (or text line) methods it covers, and the contexts where they fail.
    static readonly (DiagnosticDescriptor Rule, string[] Methods, CallbackTiming[] Bad)[] s_table =
    [
        (GpxRules.PaintOutsidePaint,
            ["PaintQuad", "PaintPath", "PaintSurface", "PaintImage", "PaintSvg", "PaintShadows", "PaintInsetShadows", "PaintUnderline",
             "PaintStrikethrough", "PaintGlyph", "PaintEmoji"],
            [CallbackTiming.FrameLayout, CallbackTiming.FramePrepaint, CallbackTiming.FrameLayoutOrPrepaint, CallbackTiming.Deferred, CallbackTiming.SpawnBody]),
        (GpxRules.DeferDrawOutsidePrepaint, ["DeferDraw"],
            [CallbackTiming.FrameLayout, CallbackTiming.FramePaint, CallbackTiming.Deferred, CallbackTiming.SpawnBody]),
        (GpxRules.UseStateOutsideRender, ["UseState", "UseKeyedState"],
            [CallbackTiming.FramePaint, CallbackTiming.Deferred, CallbackTiming.SpawnBody]),
        (GpxRules.RegistrationOutsideFrame,
            ["OnMouseEvent", "OnKeyEvent", "OnModifiersChanged", "OnAction", "OnActionListener", "SetKeyContext", "SetFocusHandle",
             "HandleInput", "InsertHitbox", "SetCursorStyle", "SetWindowCursorStyle"],
            [CallbackTiming.Deferred, CallbackTiming.SpawnBody]),
    ];

    /// <inheritdoc/>
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics { get; } =
        ImmutableArray.Create(GpxRules.PaintOutsidePaint, GpxRules.DeferDrawOutsidePrepaint, GpxRules.UseStateOutsideRender, GpxRules.RegistrationOutsideFrame);

    /// <inheritdoc/>
    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.OnCompilation(RenderPhaseSymbols.TryCreate, static (start, symbols) =>
        {
            // Public methods of Window, plus ShapedLine.Paint and WrappedLine.Paint (they paint glyphs through the same guard).
            var rules = new Dictionary<IMethodSymbol, int>(SymbolEqualityComparer.Default);
            for (int i = 0; i < s_table.Length; i++)
                foreach (string name in s_table[i].Methods)
                    foreach (var member in symbols.Window.GetMembers(name))
                        if (member is IMethodSymbol { DeclaredAccessibility: Accessibility.Public } method) rules[method] = i;
            foreach (var line in new[] { symbols.ShapedLine, symbols.WrappedLine })
                if (line is not null)
                    foreach (var member in line.GetMembers("Paint"))
                        if (member is IMethodSymbol { DeclaredAccessibility: Accessibility.Public } method) rules[method] = 0;
            if (rules.Count == 0) return;
            start.RegisterOperationAction(operation =>
            {
                var call = (IInvocationOperation)operation.Operation;
                if (!rules.TryGetValue(call.TargetMethod.OriginalDefinition, out int index)) return;
                var (rule, _, bad) = s_table[index];
                var where = ExecutionContexts.Effective(call, CallbackTimingTable.Default).Timing;
                // The lease matters to borrow checks, not to the frame phase.
                if (where == CallbackTiming.DeferredLeased) where = CallbackTiming.Deferred;
                if (System.Array.IndexOf(bad, where) < 0) return;
                operation.ReportDiagnostic(Diagnostic.Create(rule, CallName.Location(call),
                    call.TargetMethod.ContainingType.Name + "." + call.TargetMethod.Name, Describe(where)));
            }, OperationKind.Invocation);
        });
    }

    /// <summary>"during layout (Render)" and so on, for diagnostic messages.</summary>
    static string Describe(CallbackTiming context) => context switch
    {
        CallbackTiming.FrameLayout => "during layout (Render or RequestLayout)",
        CallbackTiming.FramePrepaint => "during prepaint (Prepaint or the first Ui.Canvas callback)",
        CallbackTiming.FrameLayoutOrPrepaint => "while elements are built (a list item builder or ContainerQuery)",
        CallbackTiming.FramePaint => "during paint (Paint or the second Ui.Canvas callback)",
        CallbackTiming.Deferred => "in an event listener, observer or deferred callback, outside any frame",
        CallbackTiming.SpawnBody => "in a Spawn body, outside any frame",
        _ => "in an unknown context",
    };
}
