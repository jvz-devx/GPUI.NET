using System.Collections.Generic;
using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Operations;

namespace Gpx.Analyzers;

/// <summary>A fluent element chain that needs an id (GPX6006): its root factory call, the calls on it in source order, the call
/// to report and the stateful methods the runtime would list.</summary>
internal sealed class MissingIdChain(IOperation root, ImmutableArray<IInvocationOperation> calls, IInvocationOperation report, string needs)
{
    /// <summary><c>Ui.Div()</c>, <c>new Img(src)</c>, ...: where the code fix inserts <c>.Id(...)</c>.</summary>
    public IOperation Root { get; } = root;

    /// <summary>Every call on the element, root first.</summary>
    public ImmutableArray<IInvocationOperation> Calls { get; } = calls;

    /// <summary>The first call that makes the element need an id; the diagnostic points at its name.</summary>
    public IInvocationOperation Report { get; } = report;

    /// <summary>The runtime's list, e.g. <c>.OnClick, .Focusable/.TabIndex</c>.</summary>
    public string Needs { get; } = needs;
}

/// <summary>Finds fluent chains such as <c>Ui.Div().OnClick(...)</c> that use a method keeping state between frames and never call
/// <c>.Id(...)</c>. The runtime throws for them in the first layout (<c>Interactivity.WithState</c>). Only chains whose root is a Gpx
/// factory or constructor for an element without an id, whose every call is a Gpx core method, and whose value goes straight into a
/// Gpx element type that can no longer take an id (the <c>IIntoElement</c> of <c>.Child(...)</c> or of a Render return), or into a
/// local used only that way, count.
/// Anything else may still get an id later and stays silent.</summary>
internal sealed class ElementChains(RenderPhaseSymbols symbols)
{
    enum Effect { None, Id, Active, ClearActive, Click, AuxClick, Drag, Hover, Tooltip, SurfacePointer, Focusable, TrackFocus, TrackScroll, ScrollXY, ScrollX, ScrollY, NoScrollXY, NoScrollX, NoScrollY }

    // Gpx core extension methods, by name, with what they do to Interactivity (src/Gpx/Interactivity/InteractiveElementExtensions.cs,
    // SurfaceInput.cs, Style/StyledExtensions.cs, Styling/StateStyles.cs). Apply can set any style, so it ends a scroll as far as this rule knows.
    static readonly Dictionary<string, Effect> s_effects = new()
    {
        ["Id"] = Effect.Id,
        ["Active"] = Effect.Active,
        ["Disabled"] = Effect.ClearActive,
        ["OnClick"] = Effect.Click,
        ["OnAuxClick"] = Effect.AuxClick,
        ["OnDrag"] = Effect.Drag,
        ["OnHover"] = Effect.Hover,
        ["Tooltip"] = Effect.Tooltip,
        ["HoverableTooltip"] = Effect.Tooltip,
        ["OnSurfacePointer"] = Effect.SurfacePointer,
        ["Focusable"] = Effect.Focusable,
        ["TabIndex"] = Effect.Focusable,
        ["TrackFocus"] = Effect.TrackFocus,
        ["TrackScroll"] = Effect.TrackScroll,
        ["OverflowScroll"] = Effect.ScrollXY,
        ["OverflowXScroll"] = Effect.ScrollX,
        ["OverflowYScroll"] = Effect.ScrollY,
        ["OverflowHidden"] = Effect.NoScrollXY,
        ["OverflowVisible"] = Effect.NoScrollXY,
        ["OverflowClip"] = Effect.NoScrollXY,
        ["TruncateText"] = Effect.NoScrollXY,
        ["LineClamp"] = Effect.NoScrollXY,
        ["Apply"] = Effect.NoScrollXY,
        ["OverflowXHidden"] = Effect.NoScrollX,
        ["OverflowXVisible"] = Effect.NoScrollX,
        ["OverflowXClip"] = Effect.NoScrollX,
        ["OverflowYHidden"] = Effect.NoScrollY,
        ["OverflowYVisible"] = Effect.NoScrollY,
        ["OverflowYClip"] = Effect.NoScrollY,
    };

    static readonly HashSet<string> s_rootFactories = ["Div", "Img", "Svg", "Surface", "List"];

    /// <summary>The chain <paramref name="call"/> belongs to when it needs an id and <paramref name="call"/> is the call to report, else
    /// null. Cheap for every other invocation: one assembly compare and one dictionary lookup.</summary>
    public MissingIdChain? Find(IInvocationOperation call)
    {
        if (!IsTrigger(call)) return null;
        // Down to the root factory call.
        var below = new List<IInvocationOperation>();
        IOperation? root = null;
        for (IOperation? current = Receiver(call); current is not null; current = Receiver((IInvocationOperation)current))
        {
            if (IsRoot(current)) { root = current; break; }
            if (current is not IInvocationOperation inner) return null;
            below.Add(inner);
        }
        if (root is null) return null;
        below.Reverse();
        var calls = ImmutableArray.CreateBuilder<IInvocationOperation>();
        calls.AddRange(below);
        calls.Add(call);
        // Up to the last call on the element. A Gpx call that turns it into something else (.IntoElement()) ends the chain and is a sink.
        var elementType = root.Type;
        IOperation top = call;
        bool converted = false;
        while (Outer(top) is { } outer)
        {
            if (!SymbolEqualityComparer.Default.Equals(outer.Type, elementType))
            {
                converted = symbols.IsCore(outer.TargetMethod) && outer.Type is { } result && !IsInteractive(result);
                if (!converted) return null;
                break;
            }
            calls.Add(outer);
            top = outer;
        }
        foreach (var c in calls)
            if (!symbols.IsCore(c.TargetMethod) || !SymbolEqualityComparer.Default.Equals(c.Type, elementType) || TakesElementCallback(c)) return null;
        if (!converted && !IsSink(top) && !IsTemporaryLocal(top)) return null;
        return Evaluate(root, calls.ToImmutable(), call);
    }

    bool IsTrigger(IInvocationOperation call) =>
        s_effects.TryGetValue(call.TargetMethod.Name, out var effect) &&
        effect is Effect.Active or Effect.Click or Effect.AuxClick or Effect.Drag or Effect.Hover or Effect.Tooltip or Effect.SurfacePointer or Effect.Focusable
            or Effect.ScrollXY or Effect.ScrollX or Effect.ScrollY &&
        call.TargetMethod.IsExtensionMethod && symbols.IsCore(call.TargetMethod);

    bool IsRoot(IOperation operation) => operation switch
    {
        IInvocationOperation { TargetMethod: { IsStatic: true } m } => SymbolEqualityComparer.Default.Equals(m.ContainingType, symbols.Ui) && s_rootFactories.Contains(m.Name) && IsIdless(m.ReturnType),
        IObjectCreationOperation creation => IsIdless(creation.Type),
        _ => false,
    };

    bool IsIdless(ITypeSymbol? type)
    {
        foreach (var t in symbols.IdlessElements)
            if (SymbolEqualityComparer.Default.Equals(t, type)) return true;
        return false;
    }

    /// <summary>The element a fluent call is made on: the instance, or the <c>this</c> argument of an extension method.</summary>
    static IOperation? Receiver(IInvocationOperation call)
    {
        IOperation? receiver = call.Instance;
        if (receiver is null && call.TargetMethod.IsExtensionMethod)
            foreach (var argument in call.Arguments)
                if (argument.Parameter?.Ordinal == 0) { receiver = argument.Value; break; }
        while (receiver is IConversionOperation { IsImplicit: true } conversion) receiver = conversion.Operand;
        return receiver;
    }

    /// <summary>The call made on the value of <paramref name="operation"/>, if it is the receiver of one.</summary>
    static IInvocationOperation? Outer(IOperation operation)
    {
        var parent = operation.Parent;
        if (parent is IInvocationOperation instanceCall && instanceCall.Instance == operation) return instanceCall;
        if (parent is IArgumentOperation { Parameter.Ordinal: 0, Parent: IInvocationOperation extensionCall } && extensionCall.TargetMethod.IsExtensionMethod) return extensionCall;
        return null;
    }

    /// <summary>True when a call takes a callback over the element (<c>.When(c, d =&gt; d.Id("x"))</c>), which may change anything.</summary>
    bool TakesElementCallback(IInvocationOperation call)
    {
        foreach (var parameter in call.TargetMethod.Parameters)
            if (parameter.Type is INamedTypeSymbol { DelegateInvokeMethod: { } invoke })
                foreach (var p in invoke.Parameters)
                    if (IsInteractive(p.Type)) return true;
        return false;
    }

    bool IsInteractive(ITypeSymbol type)
    {
        if (SymbolEqualityComparer.Default.Equals(type, symbols.InteractiveElement)) return true;
        foreach (var i in type.AllInterfaces)
            if (SymbolEqualityComparer.Default.Equals(i, symbols.InteractiveElement)) return true;
        return false;
    }

    /// <summary>True when the chain's value goes into a Gpx type that cannot take an id (<c>IIntoElement</c>, <c>AnyElement</c>), through
    /// conditional branches. A local, a helper's return value or a user method's argument might still get one.</summary>
    bool IsSink(IOperation top)
    {
        var operation = top;
        var parent = operation.Parent;
        while (parent is IConditionalOperation conditional && conditional.Condition != operation || parent is ICoalesceOperation)
        {
            operation = parent;
            parent = parent.Parent;
        }
        return parent is IConversionOperation { Type: { } target } && symbols.IsCore(target) && !IsInteractive(target);
    }

    /// <summary>True when the chain initializes a local (<c>var row = Ui.Div().OnClick(...);</c>) that is only ever used as a sink
    /// (<c>return row;</c>, <c>.Child(row)</c>): nothing can give it an id later. A local that is reassigned, passed by ref, or used
    /// any other way (<c>row.Id("x")</c>, <c>row = row.Child(...)</c>, a helper's argument) may still get one.</summary>
    bool IsTemporaryLocal(IOperation top)
    {
        var operation = top;
        while (operation.Parent is IConversionOperation { IsImplicit: true } conversion) operation = conversion;
        if (operation.Parent is not IVariableInitializerOperation { Parent: IVariableDeclaratorOperation { Symbol: { RefKind: RefKind.None } local } }) return false;
        var body = operation;
        while (body.Parent is not null) body = body.Parent;
        int uses = 0;
        foreach (var descendant in body.Descendants())
            if (descendant is ILocalReferenceOperation reference && SymbolEqualityComparer.Default.Equals(reference.Local, local))
            {
                if (!IsSink(reference)) return false;
                uses++;
            }
        return uses > 0;
    }

    MissingIdChain? Evaluate(IOperation root, ImmutableArray<IInvocationOperation> calls, IInvocationOperation candidate)
    {
        // For each need, the call that created it (first of its kind after the last call that undid it), or null.
        IInvocationOperation? active = null, click = null, aux = null, drag = null, hover = null, tooltip = null, surface = null, focusable = null, scrollX = null, scrollY = null;
        bool trackFocus = false, trackScroll = false;
        foreach (var call in calls)
        {
            if (!s_effects.TryGetValue(call.TargetMethod.Name, out var effect)) continue;
            switch (effect)
            {
                case Effect.Id: return null;
                case Effect.Active: active ??= call; break;
                case Effect.ClearActive: active = null; break;
                case Effect.Click: click ??= call; break;
                case Effect.AuxClick: aux ??= call; break;
                case Effect.Drag: drag ??= call; break;
                case Effect.Hover: hover ??= call; break;
                case Effect.Tooltip: tooltip ??= call; break;
                case Effect.SurfacePointer: surface ??= call; break;
                case Effect.Focusable: focusable ??= call; break;
                case Effect.TrackFocus: trackFocus = true; break;
                case Effect.TrackScroll: trackScroll = true; break;
                case Effect.ScrollXY: scrollX ??= call; scrollY ??= call; break;
                case Effect.ScrollX: scrollX ??= call; break;
                case Effect.ScrollY: scrollY ??= call; break;
                case Effect.NoScrollXY: scrollX = scrollY = null; break;
                case Effect.NoScrollX: scrollX = null; break;
                case Effect.NoScrollY: scrollY = null; break;
            }
        }
        if (trackFocus) focusable = null;
        if (trackScroll) scrollX = scrollY = null;
        var needs = new List<string>();
        void Need(IInvocationOperation? call, string name) { if (call is not null && !needs.Contains(name)) needs.Add(name); }
        Need(active, ".Active");
        Need(click, ".OnClick");
        Need(aux, ".OnAuxClick");
        Need(drag, ".OnDrag");
        Need(hover, ".OnHover");
        Need(tooltip, ".Tooltip");
        Need(surface, ".OnSurfacePointer");
        Need(focusable, ".Focusable/.TabIndex");
        Need(scrollX, ".OverflowScroll");
        Need(scrollY, ".OverflowScroll");
        // Report once per chain, at the first call (in chain order) that created a need.
        IInvocationOperation? first = null;
        foreach (var call in calls)
            if (call == active || call == click || call == aux || call == drag || call == hover || call == tooltip || call == surface || call == focusable || call == scrollX || call == scrollY)
            { first = call; break; }
        if (first is null || first != candidate) return null;
        return new MissingIdChain(root, calls, candidate, string.Join(", ", needs));
    }
}
