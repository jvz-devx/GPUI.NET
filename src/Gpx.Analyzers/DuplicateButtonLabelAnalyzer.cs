using System.Collections.Generic;
using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Operations;

namespace Gpx.Analyzers;

/// <summary>GPX6009: two <c>Kit.Button("label")</c> (or <c>new Button("label")</c>) with the same constant label and no <c>.Id</c>,
/// both unconditional statements of one Render and both returned as part of the element tree. Kit keys a button without an id by
/// <c>"button:" + label</c> and <c>KitState.Claim</c> throws when one view claims an id twice in a frame. Reported at the second and
/// later buttons.</summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class DuplicateButtonLabelAnalyzer : DiagnosticAnalyzer
{
    /// <summary>Diagnostic property: the suffix the fix gives the id (2 for the second button, 3 for the third, ...).</summary>
    public const string IndexProperty = "Index";

    /// <inheritdoc/>
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics { get; } = ImmutableArray.Create(GpxRules.DuplicateButtonLabel);

    /// <inheritdoc/>
    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterCompilationStartAction(start =>
        {
            if (RenderPhaseSymbols.TryCreate(start.Compilation) is not { } symbols || symbols.Gpx.Kit is not { } kit) return;
            if (start.Compilation.GetTypeByMetadataName("Gpx.ComponentKit.Button") is not { } button) return;
            var kitRoot = start.Compilation.GetTypeByMetadataName("Gpx.ComponentKit.Base.KitRoot");
            var buttons = new Buttons(symbols, kit, button, kitRoot);
            start.RegisterOperationAction(operation =>
            {
                if (operation.ContainingSymbol is not IMethodSymbol method || CallbackTimingTable.Default.ForBody(method) != CallbackTiming.FrameLayout) return;
                var seen = new Dictionary<string, (IOperation First, int Count)>(System.StringComparer.Ordinal);
                foreach (var descendant in operation.Operation.Descendants())
                {
                    if (buttons.Label(descendant) is not { } label || !buttons.IsRenderedWithoutId(descendant)) continue;
                    if (!seen.TryGetValue(label, out var entry)) { seen[label] = (descendant, 1); continue; }
                    int index = entry.Count + 1;
                    seen[label] = (entry.First, index);
                    int line = entry.First.Syntax.GetLocation().GetLineSpan().StartLinePosition.Line + 1;
                    var properties = ImmutableDictionary<string, string?>.Empty.Add(IndexProperty, index.ToString(System.Globalization.CultureInfo.InvariantCulture));
                    operation.ReportDiagnostic(Diagnostic.Create(GpxRules.DuplicateButtonLabel, Location(descendant),
                        new[] { entry.First.Syntax.GetLocation() }, properties, label, line, Suggest(label, index)));
                }
            }, OperationKind.MethodBody);
        });
    }

    static Location Location(IOperation created) => created is IInvocationOperation call ? CallName.Location(call) : created.Syntax.GetLocation();

    /// <summary>The id the message suggests: the label in kebab case with the button's position ("save-2").</summary>
    internal static string Suggest(string label, int index)
    {
        string kebab = IdText.Kebab(label);
        return (kebab.Length > 0 ? kebab : "button") + "-" + index.ToString(System.Globalization.CultureInfo.InvariantCulture);
    }

    sealed class Buttons(RenderPhaseSymbols symbols, INamedTypeSymbol kit, INamedTypeSymbol button, INamedTypeSymbol? kitRoot)
    {
        /// <summary>The constant label of a <c>Kit.Button("...")</c> call or <c>new Button("...")</c>, else null.</summary>
        public string? Label(IOperation operation) => operation switch
        {
            IInvocationOperation { TargetMethod: { Name: "Button", IsStatic: true } method, Arguments.Length: 1 } call
                when SymbolEqualityComparer.Default.Equals(method.ContainingType, kit) => Constant(call.Arguments[0].Value),
            IObjectCreationOperation { Arguments.Length: 1 } creation when SymbolEqualityComparer.Default.Equals(creation.Type, button) =>
                Constant(creation.Arguments[0].Value),
            _ => null,
        };

        static string? Constant(IOperation value) => value.ConstantValue is { HasValue: true, Value: string text } ? text : null;

        /// <summary>True when the button is an unconditional statement of Render, its chain has no <c>.Id</c>, and it reaches the
        /// returned element tree only through core element calls (<c>.Child</c>, <c>Ui.Div(...)</c>), arrays and <c>Kit.Root</c>. A
        /// button kept in a local, passed to a helper or to another Kit control (overlays render under their own id scope) is not
        /// counted.</summary>
        public bool IsRenderedWithoutId(IOperation created)
        {
            if (!FrameContexts.IsUnconditionalInRender(created)) return false;
            // The button's own chain: Kit.Button("Save").Small().OnClick(...).
            var current = created;
            while (current.Parent is IInvocationOperation call && ReferenceEquals(call.Instance, current) &&
                   SymbolEqualityComparer.Default.Equals(call.TargetMethod.ContainingType, button))
            {
                if (call.TargetMethod.Name == "Id") return false;
                current = call;
            }
            for (var parent = current.Parent; parent is not null; current = parent, parent = parent.Parent)
            {
                switch (parent)
                {
                    case IReturnOperation:
                        return true;
                    case IConversionOperation or IArrayInitializerOperation or IArrayCreationOperation or ICollectionExpressionOperation or IParenthesizedOperation:
                        continue;
                    case IArgumentOperation { Parent: { } owner } when IsTreeCall(owner):
                        continue;
                    case IInvocationOperation call when ReferenceEquals(call.Instance, current) && symbols.IsCore(call.TargetMethod):
                        continue;
                    case IInvocationOperation or IObjectCreationOperation when IsTreeCall(parent):
                        continue;
                    default:
                        return false;
                }
            }
            return false;
        }

        // Element-building calls of the Gpx core (.Child, .Children, Ui.Div) and Kit.Root, which renders its content in the same view
        // with no id scope of its own.
        bool IsTreeCall(IOperation owner) => owner switch
        {
            IInvocationOperation { TargetMethod: var method } => symbols.IsCore(method) ||
                method.Name == "Root" && SymbolEqualityComparer.Default.Equals(method.ContainingType, kit),
            IObjectCreationOperation { Type: var type } => kitRoot is not null && SymbolEqualityComparer.Default.Equals(type, kitRoot),
            _ => false,
        };
    }
}
