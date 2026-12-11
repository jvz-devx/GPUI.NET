using System.Collections.Generic;
using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Operations;

namespace Gpx.Analyzers;

/// <summary>GPX6009: two <c>Kit.Button("label")</c> (or <c>new Button("label")</c>) with the same constant label and no <c>.Id</c>,
/// both unconditional statements of one Render and both returned as part of the element tree, directly or through a local. Kit keys a button without an id by
/// <c>"button:" + label</c> and <c>KitState.Claim</c> throws when one view claims an id twice in a frame. Reported at the second and
/// later buttons.</summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class DuplicateButtonLabelAnalyzer : DiagnosticAnalyzer
{
    /// <summary>Diagnostic property: the suffix the fix gives the id (2 for the second button, 3 for the third, ...).</summary>
    public const string IndexProperty = "Index";

    /// <summary>Diagnostic property: set when the claim is a use of a local holding the button, which the fix leaves alone.</summary>
    public const string LocalProperty = "Local";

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
                // Every claim of a "button:" + label id, in source order: a rendered button, or each rendered use of a local holding one.
                var claims = new List<(string Label, IOperation Claim)>();
                foreach (var descendant in operation.Operation.Descendants())
                    if (buttons.Label(descendant) is { } label)
                        foreach (var claim in buttons.Claims(descendant, operation.Operation))
                            claims.Add((label, claim));
                claims.Sort((a, b) => a.Claim.Syntax.SpanStart.CompareTo(b.Claim.Syntax.SpanStart));
                var seen = new Dictionary<string, (IOperation First, int Count)>(System.StringComparer.Ordinal);
                foreach (var (label, claim) in claims)
                {
                    if (!seen.TryGetValue(label, out var entry)) { seen[label] = (claim, 1); continue; }
                    int index = entry.Count + 1;
                    seen[label] = (entry.First, index);
                    int line = entry.First.Syntax.GetLocation().GetLineSpan().StartLinePosition.Line + 1;
                    var properties = ImmutableDictionary<string, string?>.Empty.Add(IndexProperty, index.ToString(System.Globalization.CultureInfo.InvariantCulture));
                    // A use of a local is not fixable here: an id set on it would apply to every use of that button.
                    if (claim is ILocalReferenceOperation) properties = properties.Add(LocalProperty, "true");
                    operation.ReportDiagnostic(Diagnostic.Create(GpxRules.DuplicateButtonLabel, Location(claim),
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

        /// <summary>The operations that claim the button's id when Render runs: the button itself when it is rendered, or each
        /// rendered use of the local it is kept in (<c>var save = Kit.Button("Save");</c> then <c>.Child(save)</c>). Empty when the
        /// button gets an <c>.Id</c> or its local is reassigned or passed by ref.</summary>
        public List<IOperation> Claims(IOperation created, IOperation body)
        {
            var claims = new List<IOperation>();
            if (!FrameContexts.IsUnconditionalInRender(created)) return claims;
            if (OwnChain(created) is not { } current) return claims;
            var value = current;
            while (value.Parent is IConversionOperation { IsImplicit: true } conversion) value = conversion;
            if (value.Parent is IVariableInitializerOperation { Parent: IVariableDeclaratorOperation { Symbol: { RefKind: RefKind.None } local } })
            {
                var uses = new List<IOperation>();
                foreach (var descendant in body.Descendants())
                    if (descendant is ILocalReferenceOperation reference && SymbolEqualityComparer.Default.Equals(reference.Local, local))
                    {
                        // An id set through any use applies to every use, and a helper the button is passed to could set one; a
                        // reassigned local may hold another button. Any of these leaves the local alone.
                        if (OwnChain(reference) is not { } end || IsWritten(reference) || !ReachesTree(end)) return claims;
                        if (FrameContexts.IsUnconditionalInRender(reference)) uses.Add(reference);
                    }
                claims.AddRange(uses);
            }
            else if (ReachesTree(current)) claims.Add(created);
            return claims;
        }

        /// <summary>The last call of the button's own chain (<c>Kit.Button("Save").Small().OnClick(...)</c>), or null when the chain
        /// sets an id.</summary>
        IOperation? OwnChain(IOperation start)
        {
            var current = start;
            while (current.Parent is IInvocationOperation call && ReferenceEquals(call.Instance, current) &&
                   SymbolEqualityComparer.Default.Equals(call.TargetMethod.ContainingType, button))
            {
                if (call.TargetMethod.Name == "Id") return null;
                current = call;
            }
            return current;
        }

        static bool IsWritten(ILocalReferenceOperation reference) =>
            reference.Parent is IAssignmentOperation assignment && ReferenceEquals(assignment.Target, reference) ||
            reference.Parent is IArgumentOperation { Parameter.RefKind: not RefKind.None and not RefKind.In };

        /// <summary>True when the value reaches the returned element tree only through core element calls (<c>.Child</c>,
        /// <c>Ui.Div(...)</c>), arrays and <c>Kit.Root</c>. A button passed to a helper or to another Kit control (overlays render under
        /// their own id scope) is not counted.</summary>
        bool ReachesTree(IOperation current)
        {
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
