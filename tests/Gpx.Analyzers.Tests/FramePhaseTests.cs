using Gpx.Testing;

namespace Gpx.Analyzers.Tests;

/// <summary>GPX6001 (paint call outside Paint), GPX6003 (DeferDraw outside Prepaint), GPX6004 (UseState outside rendering) and GPX6005
/// (window input registration outside a frame). Each Window method throws in those contexts at runtime; the rules report the call
/// where the analyzer knows the context (Render, element overrides, Canvas callbacks, listeners, Spawn) and stay silent elsewhere.</summary>
public static class FramePhaseTests
{
    /// <summary>Usings plus <paramref name="members"/> inside <c>sealed class View : IRender&lt;View&gt;</c>, and a custom element.</summary>
    static string Source(string members, string usings = "using Gpx;") => $$"""
        {{usings}}

        sealed class State { public int Count; }

        sealed class View : IRender<View>
        {
            readonly Entity<State> _state = null!;
            readonly AnyElement _child = null!;
            readonly FocusHandle _focus = null!;
            readonly ShapedLine _line = null!;

            {{members}}
        }
        """;

    public static void Register(TestRegistry t)
    {
        t.Group("GPX6001", t =>
        {
            t.Test("every paint method is reported in Render, a Prepaint lambda, a listener and a Spawn body", () => Verify.Diagnostics(Source("""
                public IIntoElement Render(Window w, Context<View> cx)
                {
                    w.{|GPX6001:PaintQuad|}(default);
                    w.{|GPX6001:PaintPath|}(null!, default);
                    w.{|GPX6001:PaintSurface|}(default, default, null!);
                    w.{|GPX6001:PaintImage|}(default, default, null!, 1);
                    w.{|GPX6001:PaintSvg|}(default, "k", null!, default);
                    w.{|GPX6001:PaintShadows|}(default, default, null!);
                    w.{|GPX6001:PaintInsetShadows|}(default, default, null!);
                    w.{|GPX6001:PaintUnderline|}(default, 1, default, default);
                    w.{|GPX6001:PaintStrikethrough|}(default, 1, default, default);
                    w.{|GPX6001:PaintGlyph|}(default, default, default, 12, default);
                    w.{|GPX6001:PaintEmoji|}(default, default, default, 12);
                    w.WithContentMask(default, () => w.{|GPX6001:PaintQuad|}(default));
                    _line.{|GPX6001:Paint|}(default, 16, w, cx);
                    return Ui.Div()
                        .Child(Ui.Canvas((b, win, app) => { win.{|GPX6001:PaintQuad|}(default); return 0; }, (b, s, win, app) => win.PaintQuad(default)))
                        .OnMouseDown(MouseButton.Left, (e, win, app) => win.{|GPX6001:PaintQuad|}(default))
                        .Child(Ui.UniformList("rows", 1, (range, win, app) => { win.{|GPX6001:PaintQuad|}(default); return new[] { Ui.Div() }; }));
                }

                void Later(Window w, Context<View> cx) => cx.Spawn(async (weak, app) => { await Task.Yield(); w.{|GPX6001:PaintQuad|}(default); });
                """)));

            t.Test("paint calls in Paint overrides, the Canvas paint callback and inline WithContentMask callbacks there are not reported", () => Verify.Diagnostics("""
                using Gpx;

                sealed class Dot : Element<int, int>
                {
                    public override (LayoutId LayoutId, int State) RequestLayout(GlobalElementId? id, Window window, App cx) => (window.RequestLayout(new Style(), [], cx), 0);
                    public override int Prepaint(GlobalElementId? id, Bounds bounds, ref int layout, Window window, App cx) => 0;
                    public override void Paint(GlobalElementId? id, Bounds bounds, ref int layout, ref int prepaint, Window window, App cx)
                    {
                        window.PaintQuad(Ui.Fill(bounds, default));
                        window.WithContentMask(bounds, () => window.PaintGlyph(default, default, default, 12, default));
                        Helper(window);
                    }
                    static void Helper(Window window) => window.PaintUnderline(default, 1, default, default);
                }

                static class Probe
                {
                    public static IIntoElement Make() => Ui.Canvas((b, w, app) => b, (b, s, w, app) => { w.PaintQuad(Ui.Fill(s, default)); w.PaintPath(null!, default); });
                }
                """));

            t.Test("element overrides: Paint calls in RequestLayout and Prepaint are reported", () => Verify.Diagnostics("""
                using Gpx;

                sealed class Dot : Element<int, int>
                {
                    public override (LayoutId LayoutId, int State) RequestLayout(GlobalElementId? id, Window window, App cx)
                    {
                        window.{|GPX6001:PaintQuad|}(default);
                        return (window.RequestLayout(new Style(), [], cx), 0);
                    }
                    public override int Prepaint(GlobalElementId? id, Bounds bounds, ref int layout, Window window, App cx) { window.{|GPX6001:PaintShadows|}(bounds, default, []); return 0; }
                    public override void Paint(GlobalElementId? id, Bounds bounds, ref int layout, ref int prepaint, Window window, App cx) { }
                }
                """));
        });

        t.Group("GPX6003", t =>
        {
            t.Test("DeferDraw is reported in Render, RequestLayout, Paint and listeners, and not in Prepaint or item builders", () => Verify.Diagnostics("""
                using Gpx;

                sealed class Floating(AnyElement child) : Element<int, int>
                {
                    public override (LayoutId LayoutId, int State) RequestLayout(GlobalElementId? id, Window window, App cx)
                    {
                        window.{|GPX6003:DeferDraw|}(child, default, 1);
                        return (child.RequestLayout(window, cx), 0);
                    }
                    public override int Prepaint(GlobalElementId? id, Bounds bounds, ref int layout, Window window, App cx) { window.DeferDraw(child, bounds.Origin, 1); return 0; }
                    public override void Paint(GlobalElementId? id, Bounds bounds, ref int layout, ref int prepaint, Window window, App cx) => window.{|GPX6003:DeferDraw|}(child, default, 1);
                }

                sealed class View(AnyElement child) : IRender<View>
                {
                    public IIntoElement Render(Window w, Context<View> cx)
                    {
                        w.{|GPX6003:DeferDraw|}(child, default, 1);
                        return Ui.Div()
                            .Child(Ui.Canvas((b, win, app) => { win.DeferDraw(child, b.Origin, 1); return 0; }, (b, s, win, app) => win.{|GPX6003:DeferDraw|}(child, default, 1)))
                            .Child(Ui.UniformList("rows", 1, (range, win, app) => { win.DeferDraw(child, default, 1); return new[] { Ui.Div() }; }))
                            .Id("root").OnClick((e, win, app) => win.{|GPX6003:DeferDraw|}(child, default, 1));
                    }
                }
                """));
        });

        t.Group("GPX6004", t =>
        {
            t.Test("UseState is reported in listeners, Paint, Spawn and OnNextFrame, and not in Render, Prepaint or item builders", () => Verify.Diagnostics(Source("""
                public IIntoElement Render(Window w, Context<View> cx)
                {
                    var count = w.UseState(cx, () => new State());
                    var keyed = w.UseKeyedState(new ElementId("k"), cx, () => new State());
                    w.OnNextFrame((win, app) => win.{|GPX6004:UseState|}(app, () => new State()));
                    return Ui.Div().Id("root")
                        .OnClick((e, win, app) => win.{|GPX6004:UseKeyedState|}("k", app, () => new State()))
                        .OnKeyDown(cx.Listener<KeyDownEvent>((self, e, win, c) => win.{|GPX6004:UseState|}(c, () => new State())))
                        .Child(Ui.Canvas((b, win, app) => win.UseState(app, () => new State()), (b, s, win, app) => win.{|GPX6004:UseState|}(app, () => new State())))
                        .Child(Ui.UniformList("rows", 1, (range, win, app) => { win.UseState(app, () => new State()); return new[] { Ui.Div() }; }));
                }

                void Later(Window w, Context<View> cx) => cx.Spawn(async (weak, app) => { await Task.Yield(); w.{|GPX6004:UseState|}(app, () => new State()); });
                """)));

            t.Test("inline callbacks inherit the context: Entity.Update in a listener is reported, in Render it is not", () => Verify.Diagnostics(Source("""
                public IIntoElement Render(Window w, Context<View> cx)
                {
                    _state.Update(cx, (s, c) => w.UseState(c, () => new State()));
                    return Ui.Div().Id("root")
                        .OnClick((e, win, app) => _state.Update(app, (s, c) => win.{|GPX6004:UseState|}(c, () => new State())))
                        .When(true, d => d.Child(Ui.Div().Child(w.UseState(cx, () => "x").Read(cx))));
                }
                """)));
        });

        t.Group("GPX6005", t =>
        {
            t.Test("every window registration is reported in listeners, observers, OnNextFrame and Spawn bodies", () => Verify.Diagnostics(Source("""
                public IIntoElement Render(Window w, Context<View> cx)
                {
                    w.OnNextFrame((win, app) => win.{|GPX6005:OnKeyEvent|}<KeyDownEvent>((e, phase, x, a) => { }));
                    if (w.IsClosed) cx.Observe(_state, (self, s, c) => w.{|GPX6005:SetKeyContext|}(new KeyContext()));
                    return Ui.Div().Id("root").OnClick((e, win, app) =>
                    {
                        win.{|GPX6005:OnMouseEvent|}<MouseDownEvent>((ev, phase, x, a) => { });
                        win.{|GPX6005:OnModifiersChanged|}((ev, x, a) => { });
                        win.{|GPX6005:OnAction|}<Back>((action, phase, x, a) => { });
                        win.{|GPX6005:OnActionListener|}(typeof(Back), (action, phase, x, a) => { });
                        win.{|GPX6005:SetFocusHandle|}(_focus, app);
                        win.{|GPX6005:HandleInput|}(_focus, null!, app);
                        var hitbox = win.{|GPX6005:InsertHitbox|}(default);
                        win.{|GPX6005:SetCursorStyle|}(CursorStyle.PointingHand, hitbox);
                        win.{|GPX6005:SetWindowCursorStyle|}(CursorStyle.Arrow);
                    });
                }

                void Later(Window w, Context<View> cx) => cx.Spawn(async (weak, app) => { await Task.Yield(); w.{|GPX6005:InsertHitbox|}(default); });
                """, "using Gpx;\n\nsealed record Back : IAction;")));

            t.Test("registrations during Render, Prepaint and Paint are not reported", () => Verify.Diagnostics(Source("""
                public IIntoElement Render(Window w, Context<View> cx)
                {
                    w.SetKeyContext(new KeyContext());
                    return Ui.Canvas((b, win, app) => win.InsertHitbox(b), (b, hitbox, win, app) =>
                    {
                        win.SetCursorStyle(CursorStyle.PointingHand, hitbox);
                        win.OnMouseEvent<MouseDownEvent>((ev, phase, x, a) => { });
                    });
                }
                """)));
        });

        t.Group("frame-phase", t =>
        {
            t.Test("unknown contexts stay silent: helpers, local functions used in two contexts, method groups, constructors, stored lambdas and LINQ", () => Verify.Diagnostics(Source("""
                public View(Window w, App app) { w.PaintQuad(default); }

                static void Helper(Window w) => w.PaintQuad(default);
                static void Clicked(ClickEvent e, Window w, App app) => w.PaintQuad(default);

                public IIntoElement Render(Window w, Context<View> cx)
                {
                    Helper(w);
                    void Both() => w.UseState(cx, () => new State());
                    Both();
                    Action stored = () => w.PaintQuad(default);
                    var all = new[] { 1 }.Select(i => { w.DeferDraw(_child, default, i); return i; }).ToList();
                    return Ui.Div().Id("root").OnClick(Clicked).OnAuxClick((e, win, app) => Both());
                }
                """)));

            t.Test("local functions take the context of their calls", () => Verify.Diagnostics(Source("""
                public IIntoElement Render(Window w, Context<View> cx)
                {
                    void Local() => w.{|GPX6001:PaintQuad|}(default);
                    Local();
                    return Ui.Div().Id("root").OnAuxClick((e, win, app) => { void Inner() => win.{|GPX6004:UseState|}(app, () => new State()); Inner(); });
                }
                """)));

            t.Test("adversarial: each misuse survives syntax rewrites, and the same call in its right phase stays clean", () => Prop.ForAll(Case, c =>
            {
                var diagnostics = Compiler.Diagnostics(Compiler.Compile(c.Source));
                var other = diagnostics.Where(d => d.Id != c.Rule).ToList();
                Assert.True(other.Count == 0, "unexpected diagnostics:\n  " + string.Join("\n  ", other.Select(Compiler.Describe)) + "\n" + c.Source);
                Assert.Equal(c.Expected ? 1 : 0, diagnostics.Count(d => d.Id == c.Rule), c.Source);
            }, cases: 120));
        });
    }

    sealed record PhaseCase(string Source, string Rule, bool Expected)
    {
        public override string ToString() => Rule + (Expected ? " expected" : " clean") + "\n" + Source;
    }

    /// <summary>One call (paint, DeferDraw, UseState or a registration) placed in a random context, written in a random style: receiver
    /// spelled as a parameter, a local alias or a null-conditional; expression or block lambdas; explicit or implicit lambda parameter
    /// types; renamed parameters; an Entity.Update wrapper that runs inline.</summary>
    static PhaseCase Case(Gen g)
    {
        string win = g.Pick("win", "window", "@w2", "wnd");
        string app = g.Pick("app", "a", "cx2");
        var (rule, call, bad) = g.Pick(
            ("GPX6001", "{0}.PaintQuad(default)", new[] { "render", "prepaint", "click", "spawn", "nextframe", "builder" }),
            ("GPX6001", "{0}.PaintUnderline(default, 1, default, default)", new[] { "render", "prepaint", "click", "spawn", "nextframe", "builder" }),
            ("GPX6003", "{0}.DeferDraw(_child, default, 1)", new[] { "render", "paint", "click", "spawn", "nextframe" }),
            ("GPX6004", "{0}.UseState({1}, () => new State())", new[] { "paint", "click", "spawn", "nextframe" }),
            ("GPX6005", "{0}.SetKeyContext(new KeyContext())", new[] { "click", "spawn", "nextframe" }),
            ("GPX6005", "{0}.InsertHitbox(default)", new[] { "click", "spawn", "nextframe" }));
        string where = g.Pick("render", "prepaint", "paint", "click", "spawn", "nextframe", "builder");
        string receiver = g.Pick(win, "(" + win + ")", win + "!");
        bool alias = g.Chance(0.25);
        string statement = string.Format(call, alias ? "alias" : receiver, app);
        // In a Spawn body after the await, a captured _state.Update is GPX4003 (it throws once the entity is released), so the inline
        // wrapper there is the Spawn's own weak.TryUpdate, which runs its callback inline in the same way.
        if (g.Chance(0.25))
            statement = where == "spawn" ? $"weak.TryUpdate({app}, (s, c) => {{ {statement}; }})" : $"_state.Update({app}, (s, c) => {{ {statement}; }})";
        string body = alias ? $"{{ var alias = {receiver}; {statement}; }}" : g.Bool() ? statement : $"{{ {statement}; }}";
        string Lambda(string parameters, string typed) => g.Bool() ? $"({parameters}) => {body}" : $"({typed}) => {body}";
        string render = where switch
        {
            "render" => $"Window {win} = w; App {app} = cx; {(body.StartsWith('{') ? body : body + ";")}\n        return Ui.Div();",
            "prepaint" => $"return Ui.Canvas({Lambda($"b, {win}, {app}", $"Bounds b, Window {win}, App {app}")}, (b, s, x, y) => {{ }});",
            "paint" => $"return Ui.Canvas((b, x, y) => 0, {Lambda($"b, s, {win}, {app}", $"Bounds b, int s, Window {win}, App {app}")});",
            "click" => $"return Ui.Div().Id(\"r\").OnClick({Lambda($"e, {win}, {app}", $"ClickEvent e, Window {win}, App {app}")});",
            "spawn" => $"Window {win} = w; if (!w.IsClosed) cx.Spawn(async (weak, {app}) => {{ await Task.Yield(); {(body.StartsWith('{') ? body : body + ";")} }});\n        return Ui.Div();",
            "nextframe" => $"w.OnNextFrame({Lambda($"{win}, {app}", $"Window {win}, App {app}")});\n        return Ui.Div();",
            _ => $"return Ui.UniformList(\"rows\", 1, (range, {win}, {app}) => {{ {(body.StartsWith('{') ? body : body + ";")} return new[] {{ Ui.Div() }}; }});",
        };
        // Prepaint lambdas must return the prepaint state: give expression-bodied ones a value.
        if (where == "prepaint") render = render.Replace($") => {body}, (b, s, x, y)", $") => {{ {(body.StartsWith('{') ? body : body + ";")} return 0; }}, (b, s, x, y)");
        string source = Source($$"""
            public IIntoElement Render(Window w, Context<View> cx)
            {
                {{render}}
            }
            """);
        return new PhaseCase(source, rule, Array.IndexOf(bad, where) >= 0);
    }
}
