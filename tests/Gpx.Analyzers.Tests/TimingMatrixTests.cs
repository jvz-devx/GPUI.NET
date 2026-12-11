using Gpx.Testing;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Gpx.Analyzers.Tests;

/// <summary>Every frame-timing-sensitive call in every frame callback, with the full diagnostic each one gets. Each column is a view
/// rendered through <c>ToAnyView().Cached(...)</c> whose Render runs the row statements in one place: the Render body, a ContainerQuery,
/// List or UniformList builder (through <c>Ui</c> and through the element constructor), a Canvas prepaint or paint callback, or a click
/// listener. The expected table pins ID, column, source text and message, so a change to the callback-timing table or to how a rule
/// reads it shows as a diff of this table.</summary>
public static class TimingMatrixTests
{
    static readonly (string Name, string Template)[] Columns =
    [
        ("InRender", "{0}\n        return Ui.Div();"),
        ("UiContainerQuery", "return Ui.ContainerQuery((size, win, app) => {{ {0} return Ui.Div(); }});"),
        ("ContainerQueryCtor", "return new ContainerQuery((size, win, app) => {{ {0} return Ui.Div(); }});"),
        ("UiList", "return Ui.List(_list, (i, win, app) => {{ {0} return Ui.Div(); }});"),
        ("ListElementCtor", "return new ListElement(_list, (i, win, app) => {{ {0} return Ui.Div(); }});"),
        ("UiUniformList", "return Ui.UniformList(\"rows\", 1, (range, win, app) => {{ {0} return new[] {{ Ui.Div() }}; }});"),
        ("UniformListCtor", "return new UniformList(\"rows\", 1, (range, win, app) => {{ {0} return new IIntoElement[] {{ Ui.Div() }}; }});"),
        ("CanvasPrepaint", "return Ui.Canvas((b, win, app) => {{ {0} return 0; }}, (b, s, x, y) => {{ }});"),
        ("CanvasPaint", "return Ui.Canvas((b, x, y) => 0, (b, s, win, app) => {{ {0} }});"),
        ("Click", "return Ui.Div().Id(\"c\").OnClick((e, win, app) => {{ {0} }});"),
    ];

    const string Rows = "win.PaintQuad(default); win.DeferDraw(_child, default, 1); win.UseState(app, () => new State()); " +
        "win.SetKeyContext(new KeyContext()); _ = cx.Global<Settings>().Compact;";

    static string Source()
    {
        var views = Columns.Select(c => $$"""

            sealed class {{c.Name}} : IRender<{{c.Name}}>
            {
                readonly ListState _list = new(1);
                readonly AnyElement _child = null!;
                public IIntoElement Render(Window w, Context<{{c.Name}}> cx)
                {
                    {{(c.Name == "InRender" ? "Window win = w; App app = cx;\n        " : "")}}{{string.Format(c.Template, Rows)}}
                }
            }
            """);
        string fields = string.Join("", Columns.Select(c => $"\n    readonly Entity<{c.Name}> _{c.Name} = null!;"));
        string shell = string.Join("", Columns.Select(c => $"\n            .Child(_{c.Name}.ToAnyView().Cached(new StyleRefinement()))"));
        return $$"""
            using Gpx;

            sealed class State { public int Count; }
            sealed class Settings { public bool Compact; }
            static class Startup { public static void Run(App app) => app.SetGlobal(new Settings()); }

            sealed class Shell : IRender<Shell>
            {{{fields}}
                public IIntoElement Render(Window w, Context<Shell> cx) => Ui.Div(){{shell}};
            }
            """ + string.Concat(views);
    }

    /// <summary>One line per diagnostic: <c>column ID 'source text' message</c>, in source order.</summary>
    static string Table()
    {
        var tree = Microsoft.CodeAnalysis.CSharp.CSharpSyntaxTree.ParseText(Source(), Compiler.ParseOptions, path: "Matrix.cs");
        var lines = Compiler.Diagnostics(Compiler.Compile([tree])).Select(d =>
        {
            string column = d.Location.SourceTree?.GetRoot().FindNode(d.Location.SourceSpan).AncestorsAndSelf()
                .OfType<ClassDeclarationSyntax>().FirstOrDefault()?.Identifier.Text ?? "?";
            string text = d.Location.SourceTree?.GetText().ToString(d.Location.SourceSpan) ?? "";
            return $"{column} {d.Id} '{text}' {d.GetMessage()}";
        });
        return string.Join("\n", lines);
    }

    const string Expected = """
        InRender GPX6001 'PaintQuad' Window.PaintQuad is called during layout (Render or RequestLayout), and Gpx throws when it is called outside the paint phase. Fix: paint from an element's Paint override or the second Ui.Canvas callback, using state the earlier phase or the event stored.
        InRender GPX6003 'DeferDraw' Window.DeferDraw is called during layout (Render or RequestLayout), and Gpx throws when it is called outside prepaint. Fix: call it from an element's Prepaint override, or wrap the child in Ui.Deferred(child).
        InRender GPX7003 'Global' Global<Settings>() is read in Render of InRender, which is rendered through ToAnyView().Cached(...), and InRender never observes it, so the view keeps showing the old value after it changes. Fix: in the constructor, cx.ObserveGlobal<Settings>(_ => cx.Notify()) and keep the subscription.
        UiContainerQuery GPX6001 'PaintQuad' Window.PaintQuad is called while elements are built (a list item builder or ContainerQuery), and Gpx throws when it is called outside the paint phase. Fix: paint from an element's Paint override or the second Ui.Canvas callback, using state the earlier phase or the event stored.
        UiContainerQuery GPX7003 'Global' Global<Settings>() is read in Render of UiContainerQuery, which is rendered through ToAnyView().Cached(...), and UiContainerQuery never observes it, so the view keeps showing the old value after it changes. Fix: in the constructor, cx.ObserveGlobal<Settings>(_ => cx.Notify()) and keep the subscription.
        ContainerQueryCtor GPX6001 'PaintQuad' Window.PaintQuad is called while elements are built (a list item builder or ContainerQuery), and Gpx throws when it is called outside the paint phase. Fix: paint from an element's Paint override or the second Ui.Canvas callback, using state the earlier phase or the event stored.
        ContainerQueryCtor GPX7003 'Global' Global<Settings>() is read in Render of ContainerQueryCtor, which is rendered through ToAnyView().Cached(...), and ContainerQueryCtor never observes it, so the view keeps showing the old value after it changes. Fix: in the constructor, cx.ObserveGlobal<Settings>(_ => cx.Notify()) and keep the subscription.
        UiList GPX6001 'PaintQuad' Window.PaintQuad is called while elements are built (a list item builder or ContainerQuery), and Gpx throws when it is called outside the paint phase. Fix: paint from an element's Paint override or the second Ui.Canvas callback, using state the earlier phase or the event stored.
        UiList GPX7001 'UseState' UseState is called in a Ui.List item builder, and its key is the same on every iteration, so every item shares one entity. Fix: call UseKeyedState with a key built from the item, such as new ElementId("row", item.Id).
        UiList GPX7003 'Global' Global<Settings>() is read in Render of UiList, which is rendered through ToAnyView().Cached(...), and UiList never observes it, so the view keeps showing the old value after it changes. Fix: in the constructor, cx.ObserveGlobal<Settings>(_ => cx.Notify()) and keep the subscription.
        ListElementCtor GPX6001 'PaintQuad' Window.PaintQuad is called while elements are built (a list item builder or ContainerQuery), and Gpx throws when it is called outside the paint phase. Fix: paint from an element's Paint override or the second Ui.Canvas callback, using state the earlier phase or the event stored.
        ListElementCtor GPX7001 'UseState' UseState is called in a Ui.List item builder, and its key is the same on every iteration, so every item shares one entity. Fix: call UseKeyedState with a key built from the item, such as new ElementId("row", item.Id).
        ListElementCtor GPX7003 'Global' Global<Settings>() is read in Render of ListElementCtor, which is rendered through ToAnyView().Cached(...), and ListElementCtor never observes it, so the view keeps showing the old value after it changes. Fix: in the constructor, cx.ObserveGlobal<Settings>(_ => cx.Notify()) and keep the subscription.
        UiUniformList GPX6001 'PaintQuad' Window.PaintQuad is called while elements are built (a list item builder or ContainerQuery), and Gpx throws when it is called outside the paint phase. Fix: paint from an element's Paint override or the second Ui.Canvas callback, using state the earlier phase or the event stored.
        UiUniformList GPX7003 'Global' Global<Settings>() is read in Render of UiUniformList, which is rendered through ToAnyView().Cached(...), and UiUniformList never observes it, so the view keeps showing the old value after it changes. Fix: in the constructor, cx.ObserveGlobal<Settings>(_ => cx.Notify()) and keep the subscription.
        UniformListCtor GPX6001 'PaintQuad' Window.PaintQuad is called while elements are built (a list item builder or ContainerQuery), and Gpx throws when it is called outside the paint phase. Fix: paint from an element's Paint override or the second Ui.Canvas callback, using state the earlier phase or the event stored.
        UniformListCtor GPX7003 'Global' Global<Settings>() is read in Render of UniformListCtor, which is rendered through ToAnyView().Cached(...), and UniformListCtor never observes it, so the view keeps showing the old value after it changes. Fix: in the constructor, cx.ObserveGlobal<Settings>(_ => cx.Notify()) and keep the subscription.
        CanvasPrepaint GPX6001 'PaintQuad' Window.PaintQuad is called during prepaint (Prepaint or the first Ui.Canvas callback), and Gpx throws when it is called outside the paint phase. Fix: paint from an element's Paint override or the second Ui.Canvas callback, using state the earlier phase or the event stored.
        CanvasPaint GPX6003 'DeferDraw' Window.DeferDraw is called during paint (Paint or the second Ui.Canvas callback), and Gpx throws when it is called outside prepaint. Fix: call it from an element's Prepaint override, or wrap the child in Ui.Deferred(child).
        CanvasPaint GPX6004 'UseState' Window.UseState is called during paint (Paint or the second Ui.Canvas callback), and Gpx throws when render-scoped state is requested outside layout or prepaint. Fix: call it in Render and capture the returned Entity<T> in the callback.
        Click GPX6001 'PaintQuad' Window.PaintQuad is called in an event listener, observer or deferred callback, outside any frame, and Gpx throws when it is called outside the paint phase. Fix: paint from an element's Paint override or the second Ui.Canvas callback, using state the earlier phase or the event stored.
        Click GPX6003 'DeferDraw' Window.DeferDraw is called in an event listener, observer or deferred callback, outside any frame, and Gpx throws when it is called outside prepaint. Fix: call it from an element's Prepaint override, or wrap the child in Ui.Deferred(child).
        Click GPX6004 'UseState' Window.UseState is called in an event listener, observer or deferred callback, outside any frame, and Gpx throws when render-scoped state is requested outside layout or prepaint. Fix: call it in Render and capture the returned Entity<T> in the callback.
        Click GPX6005 'SetKeyContext' Window.SetKeyContext is called in an event listener, observer or deferred callback, outside any frame. It registers for the frame being built, so outside a frame the registration is dropped (newer Gpx versions throw). Fix: register it from an element's Prepaint or Paint or a Ui.Canvas callback, or use the element methods (.OnKeyDown, .OnMouseMove, .OnAction) in Render.
        """;

    public static void Register(TestRegistry t) => t.Test("timing matrix: frame-phase calls and a cached view's global read in every frame callback", () =>
    {
        string actual = Table();
        // A Windows checkout gives the raw literal CRLF line endings; the table is built with \n.
        Assert.True(actual == Expected.ReplaceLineEndings("\n"), "timing matrix changed. Actual table:\n" + actual);
    });
}
