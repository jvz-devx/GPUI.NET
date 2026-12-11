using Microsoft.CodeAnalysis;

namespace Gpx.Analyzers;

/// <summary>When code runs relative to a window frame, as the render-phase rules need it. Read from <c>Window.DrawFull</c>: next-frame
/// callbacks, then Layout (every Render), then Prepaint and Paint; outside a frame nothing is being built.</summary>
internal enum FrameContext
{
    /// <summary>Not known: a helper method, a constructor, or a callback the timing table doesn't pin down.</summary>
    Unknown,
    /// <summary><c>IRender&lt;T&gt;.Render</c>, <c>IRenderOnce.Render</c>, an <c>Element&lt;,&gt;.RequestLayout</c> override.</summary>
    Layout,
    /// <summary>An <c>Element&lt;,&gt;.Prepaint</c> override, the first <c>Ui.Canvas</c> callback.</summary>
    Prepaint,
    /// <summary>A callback of a <c>Ui</c> builder or of the <c>ListElement</c>, <c>UniformList</c> or <c>ContainerQuery</c>
    /// constructors: list items and container queries are built during Layout or Prepaint.</summary>
    LayoutOrPrepaint,
    /// <summary>An <c>Element&lt;,&gt;.Paint</c> override, the second <c>Ui.Canvas</c> callback.</summary>
    Paint,
    /// <summary>Listeners, observers, subscriptions, <c>Defer</c>, <c>OnNextFrame</c>: on the main thread, outside any frame.</summary>
    Deferred,
    /// <summary>An <c>App.Spawn</c> or <c>Context&lt;T&gt;.Spawn</c> body: a later dispatcher turn, outside any frame.</summary>
    Spawn,
}

/// <summary>The render-phase view of the shared classifier (<see cref="ExecutionContexts"/>, <see cref="CallbackTimingTable"/>). The
/// only refinement is <see cref="FrameContext.LayoutOrPrepaint"/>: the table files every <c>Ui</c> builder callback under layout,
/// but list items and container queries can be built in Prepaint (<c>ContainerQuery</c> renders its child in Prepaint), so
/// GPX6003 must stay silent there.</summary>
internal static class FrameContexts
{
    /// <summary>The frame context <paramref name="operation"/> runs in, after inline callbacks (<c>Update</c>, <c>When</c>, ...).</summary>
    public static FrameContext Of(IOperation operation, RenderPhaseSymbols symbols)
    {
        var context = ExecutionContexts.Effective(operation, CallbackTimingTable.Default);
        return context.Timing switch
        {
            CallbackTiming.FrameLayout when context.Parameter?.ContainingSymbol is IMethodSymbol builder && IsBuilder(builder, symbols) =>
                FrameContext.LayoutOrPrepaint,
            CallbackTiming.FrameLayout => FrameContext.Layout,
            CallbackTiming.FramePrepaint => FrameContext.Prepaint,
            CallbackTiming.FramePaint => FrameContext.Paint,
            CallbackTiming.Deferred or CallbackTiming.DeferredLeased => FrameContext.Deferred,
            CallbackTiming.SpawnBody => FrameContext.Spawn,
            _ => FrameContext.Unknown,
        };
    }

    /// <summary>True when <paramref name="operation"/> is directly in the body of a method that runs on every frame's layout (Render or
    /// an <c>Element.RequestLayout</c> override), not in a lambda or local function, and not under a branch or loop.</summary>
    public static bool IsUnconditionalInRender(IOperation operation)
    {
        var context = ExecutionContexts.Classify(operation, CallbackTimingTable.Default);
        return context is { Function: null, Timing: CallbackTiming.FrameLayout } && Statements.IsUnconditional(operation);
    }

    static bool IsBuilder(IMethodSymbol method, RenderPhaseSymbols symbols)
    {
        var type = method.ContainingType.OriginalDefinition;
        if (SymbolEqualityComparer.Default.Equals(type, symbols.Ui)) return true;
        return method.MethodKind == MethodKind.Constructor && type.Name is "ListElement" or "UniformList" or "ContainerQuery" && symbols.IsCore(type);
    }

    /// <summary>"during layout (Render)" and so on, for diagnostic messages.</summary>
    public static string Describe(FrameContext context) => context switch
    {
        FrameContext.Layout => "during layout (Render or RequestLayout)",
        FrameContext.Prepaint => "during prepaint (Prepaint or the first Ui.Canvas callback)",
        FrameContext.LayoutOrPrepaint => "while elements are built (a list item builder or ContainerQuery)",
        FrameContext.Paint => "during paint (Paint or the second Ui.Canvas callback)",
        FrameContext.Deferred => "in an event listener, observer or deferred callback, outside any frame",
        FrameContext.Spawn => "in a Spawn body, outside any frame",
        _ => "in an unknown context",
    };
}
