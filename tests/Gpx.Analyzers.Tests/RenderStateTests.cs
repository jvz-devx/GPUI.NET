using Gpx.Testing;

namespace Gpx.Analyzers.Tests;

/// <summary>GPX6007 (lasting registration on every render), GPX7001 (UseState with the same key on every iteration) and GPX7002 (a
/// stateful handle created on every render). All three are Warnings: nothing throws, but state or memory goes wrong each frame.</summary>
public static class RenderStateTests
{
    static string View(string members, string usings = "using Gpx;") => $$"""
        {{usings}}

        sealed class Store { public int Count; }
        sealed class Row { public int Value; }
        sealed record Go : IAction;

        sealed class View : IRender<View>
        {
            readonly Entity<Store> _store = null!;
            readonly FocusHandle _focus = null!;
            ListState? _list;
            ScrollHandle _scroll = new();
            readonly int[] _ids = [1, 2];

            {{members}}
        }
        """;

    public static void Register(TestRegistry t)
    {
        t.Group("GPX6007", t =>
        {
            t.Test("observers, subscriptions, listeners, key bindings, focus listeners and Spawn made unconditionally in Render are reported", () => Verify.Diagnostics(View("""
                public IIntoElement Render(Window w, Context<View> cx)
                {
                    cx.{|GPX6007:Observe|}(_store, (self, s, c) => c.Notify());
                    var sub = cx.{|GPX6007:ObserveGlobal|}<Store>(app => { });
                    cx.{|GPX6007:OnRelease|}((self, app) => { });
                    cx.{|GPX6007:OnAction|}<Go>((a, app) => { });
                    cx.{|GPX6007:BindKeys|}();
                    w.{|GPX6007:OnFocusIn|}(_focus, cx, (win, app) => { });
                    w.{|GPX6007:ObserveBounds|}((win, app) => { });
                    cx.{|GPX6007:Spawn|}(async (weak, app) => await Task.Yield());
                    cx.{|GPX6007:ObserveTheme|}((theme, app) => { });
                    return Ui.Div();
                }
                """, "using Gpx;\nusing Gpx.Styling;")));

            t.Test("one-shot, frame-scoped, conditional and constructor registrations are not reported", () => Verify.Diagnostics(View("""
                Subscription? _sub;

                public View(Context<View> cx) { _sub = cx.Observe(_store, (self, s, c) => c.Notify()); }

                public IIntoElement Render(Window w, Context<View> cx)
                {
                    w.OnNextFrame((win, app) => { });
                    cx.OnNextFrame(w, (self, win, c) => { });
                    cx.Defer(app => { });
                    w.OnKeyEvent<KeyDownEvent>((e, phase, win, app) => { });
                    _sub ??= cx.Observe(_store, (self, s, c) => c.Notify());
                    if (_sub is null) cx.Spawn(async (weak, app) => await Task.Yield());
                    Register(cx);
                    return Ui.Div().Id("go").OnClick((e, win, app) => app.OnAction<Go>((a, x) => { }));
                }

                static void Register(App app) => app.OnAction<Go>((a, x) => { });
                """)));
        });

        t.Group("GPX7001", t =>
        {
            t.Test("UseState in foreach, while and a Ui.List builder is reported; a for loop gets the UseKeyedState fix", () => Verify.CodeFix(View("""
                public IIntoElement Render(Window w, Context<View> cx)
                {
                    var root = Ui.Div();
                    for (int i = 0; i < 3; i++) root = root.Child(w.{|GPX7001:UseState|}(cx, () => new Row()).Read(cx).Value.ToString());
                    return root;
                }
                """), View("""
                public IIntoElement Render(Window w, Context<View> cx)
                {
                    var root = Ui.Div();
                    for (int i = 0; i < 3; i++) root = root.Child(w.UseKeyedState(new ElementId("Row:18", i), cx, () => new Row()).Read(cx).Value.ToString());
                    return root;
                }
                """)));

            t.Test("foreach, while, list builders and constant UseKeyedState keys are reported without a fix", () => Verify.NoCodeFix(View("""
                public IIntoElement Render(Window w, Context<View> cx)
                {
                    foreach (int id in _ids) w.{|GPX7001:UseState|}(cx, () => new Row());
                    int n = 0;
                    while (n++ < 2) w.{|GPX7001:UseState|}<Row>(cx, (win, c) => new Row());
                    foreach (int id in _ids) w.{|GPX7001:UseKeyedState|}(new ElementId("row"), cx, () => new Row());
                    _list ??= new ListState(2);
                    return Ui.List(_list, (ix, win, app) => Ui.Div().Child(win.{|GPX7001:UseState|}(app, () => new Row()).Read(app).Value.ToString()));
                }
                """)));

            // R13 review 5, minor 10: UseState in a LINQ Select ran once per row with one key, and nothing reported it.
            t.Test("UseState in LINQ, List.ForEach and Array.ForEach callbacks is reported; a key built from the item is not", () => Verify.Diagnostics(View("""
                public IIntoElement Render(Window w, Context<View> cx)
                {
                    var rows = new List<int> { 1, 2 };
                    rows.ForEach(r => w.{|GPX7001:UseState|}(cx, () => new Row()));
                    Array.ForEach(_ids, r => w.{|GPX7001:UseState|}(cx, () => new Row()));
                    var nested = _ids.SelectMany(r => new[] { w.{|GPX7001:UseState|}(cx, () => new Row()) }).ToList();
                    var keyed = _ids.Select(r => w.UseKeyedState(new ElementId("row", r), cx, () => new Row())).ToList();
                    var constant = _ids.Select(r => w.{|GPX7001:UseKeyedState|}(new ElementId("row"), cx, () => new Row())).ToList();
                    return Ui.Div().Children(_ids.Select(r => { _ = w.{|GPX7001:UseState|}(cx, () => new Row()); return (IIntoElement)Ui.Div(); }));
                }
                """, "using System.Linq;\nusing Gpx;")));

            t.Test("keys built from the item, single calls and helper loops are not reported", () => Verify.Diagnostics(View("""
                public IIntoElement Render(Window w, Context<View> cx)
                {
                    var once = w.UseState(cx, () => new Row());
                    foreach (int id in _ids) w.UseKeyedState(new ElementId("row", id), cx, () => new Row());
                    for (int i = 0; i < 2; i++) { var key = new ElementId("row", i); w.UseKeyedState(key, cx, () => new Row()); }
                    _list ??= new ListState(2);
                    return Ui.List(_list, (ix, win, app) => Ui.Div().Child(win.UseKeyedState(new ElementId("item", ix), app, () => new Row()).Read(app).Value.ToString()));
                }
                """)));
        });

        // R13 review 5, item 4: UseState keys by file and line (C# has no caller column), so two same-type calls on one line share one
        // entity. GPUI keys by column too; the runtime cannot, so GPX7004 reports the shape.
        t.Group("GPX7004", t =>
        {
            t.Test("runs: two same-type UseState calls on one line return one entity, also when a chain puts .UseState on that line", () => BorrowEvidence.Throws("""
                using System;
                using Gpx;
                using Gpx.Headless;

                sealed class Badge : IRender<Badge> { public IIntoElement Render(Window window, Context<Badge> cx) => Ui.Div(); }
                sealed class SharedEntity : Exception { }

                sealed class Panel : IRender<Panel>
                {
                    public static EntityId A, B, C, D;
                    public IIntoElement Render(Window window, Context<Panel> cx)
                    {
                        var a = window.UseState(cx, () => new Badge()); var b = window.{|GPX7004:UseState|}(cx, () => new Badge());
                        var c = window
                            .UseState(cx, () => new Badge()); var d = window.{|GPX7004:UseState|}(cx, () => new Badge());
                        (A, B, C, D) = (a.Id, b.Id, c.Id, d.Id);
                        return Ui.Div();
                    }
                }

                public static class Probe
                {
                    public static void Run()
                    {
                        using var app = TestAppContext.New();
                        app.OpenWindow(() => new Panel());
                        app.Draw();
                        if (Panel.A == Panel.B && Panel.C == Panel.D && Panel.A != Panel.C) throw new SharedEntity();
                    }
                }
                """, "SharedEntity"));

            t.Test("not reported: other types or lines, a call in a list builder, UseKeyedState and an explicit line", () => Verify.Diagnostics(View("""
                public IIntoElement Render(Window w, Context<View> cx)
                {
                    var row = w.UseState(cx, () => new Row()); var store = w.UseState(cx, () => new Store());
                    var other = w.UseState(cx, () => new Row());
                    var k1 = w.UseKeyedState("a", cx, () => new Row()); var k2 = w.UseKeyedState("b", cx, () => new Row());
                    var explicitLine = w.UseState(cx, () => new Row(), line: 1); var after = w.UseState(cx, () => new Row(), line: 2);
                    _list ??= new ListState(2);
                    return Ui.Div().Child(w.UseState(cx, () => new Store()).Read(cx).Count.ToString()).Child(Ui.List(_list, (ix, win, app) => Ui.Div().Child(win.{|GPX7001:UseState|}(app, () => new Store()).Read(app).Count.ToString())));
                }
                """)));
        });

        t.Group("GPX7002", t =>
        {
            t.Test("handles created unconditionally in Render are reported", () => Verify.Diagnostics(View("""
                public IIntoElement Render(Window w, Context<View> cx) =>
                    Ui.Div()
                        .Child(Ui.List({|GPX7002:new ListState(3)|}, (ix, win, app) => Ui.Div()))
                        .Child(Ui.Div().Id("s").OverflowYScroll().TrackScroll({|GPX7002:new ScrollHandle()|}))
                        .Child(Ui.UniformList("u", 2, (r, win, app) => new[] { Ui.Div() }).TrackScroll({|GPX7002:new UniformListScrollHandle()|}))
                        .Child(Ui.Div().TrackFocus(cx.{|GPX7002:FocusHandle|}()).Focusable());
                """)));

            t.Test("fields, ??=, conditionals, constructors and UseState initializers are not reported", () => Verify.Diagnostics(View("""
                readonly FocusHandle _made;
                public View(App cx) { _made = cx.FocusHandle(); }

                public IIntoElement Render(Window w, Context<View> cx)
                {
                    _list ??= new ListState(3);
                    _scroll = new ScrollHandle();
                    var kept = w.UseState(cx, () => new ScrollHandle());
                    var maybe = w.IsClosed ? new ScrollHandle() : _scroll;
                    return Ui.List(_list, (ix, win, app) => Ui.Div().TrackFocus(app.FocusHandle()));
                }
                """)));
        });

        t.Group("render-state", t =>
        {
            t.Test("adversarial: GPX6007 and GPX7002 survive rewrites, and memoized or conditional forms stay clean", () => Prop.ForAll(Case, c =>
            {
                var diagnostics = Compiler.Diagnostics(Compiler.Compile(c.Source));
                var other = diagnostics.Where(d => d.Id != c.Rule).ToList();
                Assert.True(other.Count == 0, "unexpected diagnostics:\n  " + string.Join("\n  ", other.Select(Compiler.Describe)) + "\n" + c.Source);
                Assert.Equal(c.Expected ? 1 : 0, diagnostics.Count(d => d.Id == c.Rule), c.Source);
            }, cases: 120));
        });
    }

    sealed record StateCase(string Source, string Rule, bool Expected)
    {
        public override string ToString() => Rule + (Expected ? " expected" : " clean") + "\n" + Source;
    }

    static StateCase Case(Gen g)
    {
        string cx = g.Pick("cx", "c", "@context");
        var (rule, call) = g.Pick(
            ("GPX6007", $"{cx}.Observe(_store, (self, s, inner) => inner.Notify())"),
            ("GPX6007", $"{cx}.Subscribe<Emitter, int>(_emitter, (self, s, e, inner) => {{ }})"),
            ("GPX6007", $"{cx}.ObserveRelease(_store, (self, s, app) => {{ }})"),
            ("GPX6007", $"{cx}.Spawn(async (weak, app) => await Task.Yield())"),
            ("GPX7002", $"{cx}.FocusHandle()"),
            ("GPX7002", "new ScrollHandle()"),
            ("GPX7002", "new ListState(4)"));
        string receiverAlias = g.Chance(0.2) ? $"Context<View> alias = {cx}; " : "";
        if (receiverAlias.Length > 0) call = call.Replace(cx + ".", "alias.");
        // Shapes that keep the call unconditional, and shapes that make it conditional or deferred.
        var (shape, expected) = g.Pick(
            ("{0};", true),
            ("var x = {0};", true),
            ("_ = {0};", true),
            ("{{ {0}; }}", true),
            ("object boxed = {0};", true),
            ("if (w.IsClosed) {{ _ = {0}; }}", false),
            ("var y = w.IsClosed ? null : (object){0};", false),
            ("_held ??= {0};", false),
            ("Action later = () => {{ _ = {0}; }};", false),
            ("foreach (var id in _ids) {{ _ = {0}; }}", false),
            ("void Local() {{ _ = {0}; }}", false));
        string statement = string.Format(shape, call);
        string body = g.Bool()
            ? $"{receiverAlias}{statement}\n        return Ui.Div();"
            : $"{receiverAlias}{statement}\n        IIntoElement result = Ui.Div();\n        return result;";
        string source = View($$"""
            readonly Entity<Emitter> _emitter = null!;
            object? _held;

            public IIntoElement Render(Window w, Context<View> {{cx}})
            {
                {{body}}
            }
            """, "using Gpx;\n\nsealed class Emitter : IEventEmitter<int> { }");
        return new StateCase(source, rule, expected);
    }
}
