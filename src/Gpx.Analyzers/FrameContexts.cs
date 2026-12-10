using System.Collections.Generic;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Operations;

namespace Gpx.Analyzers;

/// <summary>When code runs relative to a window frame. Read from <c>Window.DrawFull</c>: next-frame callbacks, then Layout (every
/// Render), then Prepaint and Paint; outside a frame nothing is being built.</summary>
internal enum FrameContext
{
    /// <summary>Not known: a helper method, a constructor, a local function, or a lambda passed somewhere the table doesn't list.</summary>
    Unknown,
    /// <summary><c>IRender&lt;T&gt;.Render</c>, <c>IRenderOnce.Render</c>, an <c>Element&lt;,&gt;.RequestLayout</c> override.</summary>
    Layout,
    /// <summary>An <c>Element&lt;,&gt;.Prepaint</c> override, the first <c>Ui.Canvas</c> callback.</summary>
    Prepaint,
    /// <summary>List and uniform-list item builders and <c>ContainerQuery</c>: Layout or Prepaint.</summary>
    LayoutOrPrepaint,
    /// <summary>An <c>Element&lt;,&gt;.Paint</c> override, the second <c>Ui.Canvas</c> callback.</summary>
    Paint,
    /// <summary>Element listeners, observers, subscriptions, <c>Defer</c>, <c>OnNextFrame</c>, Kit change callbacks: on the main thread,
    /// outside any frame.</summary>
    Deferred,
    /// <summary>An <c>App.Spawn</c> or <c>Context&lt;T&gt;.Spawn</c> body: a later dispatcher turn, outside any frame.</summary>
    Spawn,
}

/// <summary>The lane-local execution-context classifier of the render-phase rules (catalog "ExecutionContext classifier"). It walks
/// out from an operation to the innermost lambda or method whose timing it knows, and answers <see cref="FrameContext.Unknown"/>
/// otherwise, so rules fire only where the context is known to be wrong. Lambdas passed to synchronous Gpx helpers
/// (<c>Entity.Update</c>/<c>Read</c>, <c>Window.WithElementId</c>, <c>.When</c>, ...) take the context of the code around them.
/// Local functions and method groups are Unknown.</summary>
internal sealed class FrameContexts(RenderPhaseSymbols symbols)
{
    static readonly HashSet<string> s_deferredNames = ["Defer", "DeferIn", "Listener", "ListenerFor", "HandlerFor"];
    static readonly HashSet<string> s_entityInline = ["Update", "Read", "TryUpdate", "TryRead"];
    static readonly HashSet<string> s_windowInline = ["WithElementId", "WithElementState", "WithOptionalElementState", "WithRemSize", "WithTextStyle", "WithContentMask"];
    static readonly HashSet<string> s_elementInline = ["When", "WhenSome", "WhenNone"];
    static readonly HashSet<string> s_builders = ["List", "UniformList", "ContainerQuery"];

    /// <summary>The context <paramref name="operation"/> runs in. <paramref name="owner"/> is the member whose body contains it
    /// (<c>OperationAnalysisContext.ContainingSymbol</c>).</summary>
    public FrameContext Of(IOperation operation, ISymbol owner)
    {
        for (var current = operation.Parent; current is not null; current = current.Parent)
        {
            if (current is ILocalFunctionOperation) return FrameContext.Unknown;
            if (current is IAnonymousFunctionOperation function)
            {
                var (context, inline) = OfCallback(function);
                if (!inline) return context;
            }
        }
        return owner is IMethodSymbol method ? OfMethod(method) : FrameContext.Unknown;
    }

    /// <summary>The context of a lambda's body, from the public Gpx parameter it is passed to; <c>inline</c> when it runs synchronously
    /// inside the call and so shares the caller's context.</summary>
    (FrameContext Context, bool Inline) OfCallback(IAnonymousFunctionOperation function)
    {
        IOperation? current = function.Parent;
        while (current is IDelegateCreationOperation or IConversionOperation) current = current.Parent;
        if (current is not IArgumentOperation { Parameter: { } parameter } || parameter.ContainingSymbol is not IMethodSymbol method) return (FrameContext.Unknown, false);
        if (!symbols.Gpx.IsGpx(method) || !IsPublic(method)) return (FrameContext.Unknown, false);
        var type = method.ContainingType;
        string name = method.MethodKind == MethodKind.Constructor ? type.Name : method.Name;
        if (RenderPhaseSymbols.Is(type, symbols.Entity) || RenderPhaseSymbols.Is(type, symbols.WeakEntity))
            return (FrameContext.Unknown, s_entityInline.Contains(name));
        bool window = RenderPhaseSymbols.Is(type, symbols.Window);
        if (window && s_windowInline.Contains(name)) return (FrameContext.Unknown, true);
        if (symbols.IsCore(method) && s_elementInline.Contains(name) && method.IsExtensionMethod) return (FrameContext.Unknown, true);
        bool ui = RenderPhaseSymbols.Is(type, symbols.Ui);
        if (ui && name == "Canvas" || method.MethodKind == MethodKind.Constructor && RenderPhaseSymbols.Is(type, symbols.Canvas))
            return (parameter.Ordinal == 0 ? FrameContext.Prepaint : FrameContext.Paint, false);
        if (ui && s_builders.Contains(name) || method.MethodKind == MethodKind.Constructor &&
            (RenderPhaseSymbols.Is(type, symbols.ListElement) || RenderPhaseSymbols.Is(type, symbols.UniformList) || RenderPhaseSymbols.Is(type, symbols.ContainerQuery)))
            return (FrameContext.LayoutOrPrepaint, false);
        if (name == "Spawn" && symbols.Gpx.IsApp(type)) return (FrameContext.Spawn, false);
        if (StartsWithWord(name, "On") || StartsWithWord(name, "Capture") || StartsWithWord(name, "Observe") || StartsWithWord(name, "Subscribe") || s_deferredNames.Contains(name))
            return (FrameContext.Deferred, false);
        return (FrameContext.Unknown, false);
    }

    /// <summary>True for a method that implements <c>IRender&lt;T&gt;.Render</c> or <c>IRenderOnce.Render</c>: it runs once per frame.</summary>
    public bool IsRender(IMethodSymbol method)
    {
        if (method.Name == "Render" || !method.ExplicitInterfaceImplementations.IsEmpty)
            foreach (var face in method.ContainingType.AllInterfaces)
                if (RenderPhaseSymbols.Is(face, symbols.IRender) || RenderPhaseSymbols.Is(face, symbols.IRenderOnce))
                    foreach (var member in face.GetMembers("Render"))
                        if (SymbolEqualityComparer.Default.Equals(method.ContainingType.FindImplementationForInterfaceMember(member), method))
                            return true;
        return false;
    }

    FrameContext OfMethod(IMethodSymbol method)
    {
        if (IsRender(method)) return FrameContext.Layout;
        if (method.IsOverride)
            for (var overridden = method.OverriddenMethod; overridden is not null; overridden = overridden.OverriddenMethod)
                if (RenderPhaseSymbols.Is(overridden.ContainingType, symbols.Element))
                    return overridden.Name switch
                    {
                        "RequestLayout" => FrameContext.Layout,
                        "Prepaint" => FrameContext.Prepaint,
                        "Paint" => FrameContext.Paint,
                        _ => FrameContext.Unknown,
                    };
        return FrameContext.Unknown;
    }

    /// <summary>"OnClick" starts with the word "On"; "Once" does not.</summary>
    static bool StartsWithWord(string name, string word) =>
        name.Length > word.Length && name.StartsWith(word, System.StringComparison.Ordinal) && char.IsUpper(name[word.Length]) || name == word;

    static bool IsPublic(IMethodSymbol method)
    {
        if (method.DeclaredAccessibility != Accessibility.Public) return false;
        for (var type = method.ContainingType; type is not null; type = type.ContainingType)
            if (type.DeclaredAccessibility != Accessibility.Public) return false;
        return true;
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
