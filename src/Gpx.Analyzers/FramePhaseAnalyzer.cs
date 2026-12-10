using System.Collections.Generic;
using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Operations;

namespace Gpx.Analyzers;

/// <summary>GPX6001, GPX6003, GPX6004 and GPX6005: a Window method that only works in one part of the frame, called where
/// <see cref="FrameContexts"/> knows it runs somewhere else. Each runtime method throws there (<c>RequirePaintPhase</c>,
/// <c>DeferDrawTracked</c>, <c>UseKeyedState</c>, <c>RequireFrame</c>). Silent wherever the context is Unknown.</summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class FramePhaseAnalyzer : DiagnosticAnalyzer
{
    // Rule, the Window (or text line) methods it covers, and the contexts where they fail.
    static readonly (DiagnosticDescriptor Rule, string[] Methods, FrameContext[] Bad)[] s_table =
    [
        (GpxRules.PaintOutsidePaint,
            ["PaintQuad", "PaintPath", "PaintSurface", "PaintImage", "PaintSvg", "PaintShadows", "PaintInsetShadows", "PaintUnderline",
             "PaintStrikethrough", "PaintGlyph", "PaintEmoji"],
            [FrameContext.Layout, FrameContext.Prepaint, FrameContext.LayoutOrPrepaint, FrameContext.Deferred, FrameContext.Spawn]),
        (GpxRules.DeferDrawOutsidePrepaint, ["DeferDraw"],
            [FrameContext.Layout, FrameContext.Paint, FrameContext.Deferred, FrameContext.Spawn]),
        (GpxRules.UseStateOutsideRender, ["UseState", "UseKeyedState"],
            [FrameContext.Paint, FrameContext.Deferred, FrameContext.Spawn]),
        (GpxRules.RegistrationOutsideFrame,
            ["OnMouseEvent", "OnKeyEvent", "OnModifiersChanged", "OnAction", "OnActionListener", "SetKeyContext", "SetFocusHandle",
             "HandleInput", "InsertHitbox", "SetCursorStyle", "SetWindowCursorStyle"],
            [FrameContext.Deferred, FrameContext.Spawn]),
    ];

    /// <inheritdoc/>
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics { get; } =
        ImmutableArray.Create(GpxRules.PaintOutsidePaint, GpxRules.DeferDrawOutsidePrepaint, GpxRules.UseStateOutsideRender, GpxRules.RegistrationOutsideFrame);

    /// <inheritdoc/>
    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterCompilationStartAction(start =>
        {
            if (RenderPhaseSymbols.TryCreate(start.Compilation) is not { } symbols) return;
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
            var contexts = new FrameContexts(symbols);
            start.RegisterOperationAction(operation =>
            {
                var call = (IInvocationOperation)operation.Operation;
                if (!rules.TryGetValue(call.TargetMethod.OriginalDefinition, out int index)) return;
                var (rule, _, bad) = s_table[index];
                var where = contexts.Of(call, operation.ContainingSymbol);
                if (System.Array.IndexOf(bad, where) < 0) return;
                operation.ReportDiagnostic(Diagnostic.Create(rule, CallName.Location(call),
                    call.TargetMethod.ContainingType.Name + "." + call.TargetMethod.Name, FrameContexts.Describe(where)));
            }, OperationKind.Invocation);
        });
    }
}
