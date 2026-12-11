using Gpx.Testing;

namespace Gpx.Analyzers.Tests;

/// <summary>GPX6006: an element chain that keeps state between frames (.OnClick, .Active, .Focusable, .OverflowScroll, ...) and has no
/// .Id(...). The runtime throws in Interactivity.WithState during the first layout; the rule reports only chains whose value can no
/// longer get an id.</summary>
public static class Gpx6006Tests
{
    /// <summary>A view whose Render body is <paramref name="body"/>, with <paramref name="usings"/> on top.</summary>
    static string View(string body, string usings = "using Gpx;\nusing Gpx.Styling;") => $$"""
        {{usings}}

        sealed class View : IRender<View>
        {
            readonly FocusHandle _focus = null!;
            readonly ScrollHandle _scroll = new();
            readonly ListState _list = new(0, ListAlignment.Top, 100);

            public IIntoElement Render(Window w, Context<View> cx)
            {
                {{body}}
            }
        }
        """;

    public static void Register(TestRegistry t) => t.Group("GPX6006", t =>
    {
        t.Test("OnClick on a child Div without an id is reported at OnClick; the fix inserts .Id named after the label", () => Verify.CodeFix(
            View("""return Ui.Div().Child(Ui.Div().Child("Save draft").{|GPX6006:OnClick|}((e, win, app) => { }));"""),
            View("""return Ui.Div().Child(Ui.Div().Id("save-draft").Child("Save draft").OnClick((e, win, app) => { }));""")));

        t.Test("each stateful method the runtime lists is reported when the chain is returned from Render", () => Verify.Diagnostics(View("""
            bool f = w.IsClosed;
            if (f) return Ui.Div().{|GPX6006:Active|}(s => s);
            if (f) return Ui.Div().{|GPX6006:OnAuxClick|}((e, win, app) => { });
            if (f) return Ui.Div().{|GPX6006:OnHover|}((hovered, win, app) => { });
            if (f) return Ui.Div().{|GPX6006:Tooltip|}("tip");
            if (f) return Ui.Div().{|GPX6006:HoverableTooltip|}((win, app) => null!);
            if (f) return Ui.Div().{|GPX6006:Focusable|}();
            if (f) return Ui.Div().{|GPX6006:TabIndex|}(0);
            if (f) return Ui.Div().{|GPX6006:OverflowScroll|}();
            if (f) return Ui.Div().{|GPX6006:OverflowXScroll|}();
            if (f) return Ui.Div().{|GPX6006:OverflowYScroll|}();
            if (f) return Ui.Svg().{|GPX6006:OnClick|}((e, win, app) => { });
            return Ui.Div();
            """)));

        t.Test("one report per chain, at the first stateful call, listing every need like the runtime", () =>
        {
            var compilation = Compiler.Compile(View("""return Ui.Div().Px4().OnClick((e, win, app) => { }).Focusable().OverflowScroll();"""));
            var diagnostics = Compiler.Diagnostics(compilation);
            Assert.Equal(1, diagnostics.Length, string.Join("\n", diagnostics.Select(Compiler.Describe)));
            Assert.Equal("GPX6006", diagnostics[0].Id);
            Assert.True(diagnostics[0].GetMessage().StartsWith(".OnClick, .Focusable/.TabIndex, .OverflowScroll keeps state", StringComparison.Ordinal), diagnostics[0].GetMessage());
        });

        t.Test("constructors, Img and List roots, ?: and ?? branches, params arrays and IntoElement are sinks", () => Verify.Diagnostics(View("""
            ImageSource source = ImageSource.Path("a.png");
            return Ui.Div()
                .Child(new Div().{|GPX6006:OnClick|}((e, win, app) => { }))
                .Child(Ui.Img(source).{|GPX6006:Tooltip|}("image"))
                .Child(new Img(source).{|GPX6006:Active|}(s => s))
                .Child(Ui.List(_list, (i, win, app) => Ui.Div()).{|GPX6006:Focusable|}())
                .Child(w.IsClosed ? Ui.Div() : Ui.Div().{|GPX6006:OnClick|}((e, win, app) => { }))
                .Children(Ui.Div(), Ui.Div().{|GPX6006:OverflowScroll|}())
                .Child(Ui.Div().{|GPX6006:OnClick|}((e, win, app) => { }).IntoElement())
                .Child(w.IsClosed ? null! : Ui.Div() ?? Ui.Div().{|GPX6006:Focusable|}());
            """)));

        t.Test("static, alias and extension-as-static-call syntax are reported", () => Verify.Diagnostics(View("""
            return Div()
                .Child(Div().{|GPX6006:OnClick|}((e, win, app) => { }))
                .Child(U.Div().{|GPX6006:Focusable|}())
                .Child(InteractiveElementExtensions.{|GPX6006:OnClick|}(Div(), (e, win, app) => { }));
            """, "using Gpx;\nusing static Gpx.Ui;\nusing U = Gpx.Ui;")));

        t.Test("ids, own handles and later calls that undo the state are not reported", () => Verify.Diagnostics(View("""
            return Ui.Div()
                .Child(Ui.Div().Id("a").OnClick((e, win, app) => { }))
                .Child(Ui.Div().OnClick((e, win, app) => { }).Id("b"))
                .Child(Ui.Div().Focusable().TrackFocus(_focus))
                .Child(Ui.Div().TrackFocus(_focus).TabIndex(1))
                .Child(Ui.Div().OverflowScroll().TrackScroll(_scroll))
                .Child(Ui.Div().OverflowScroll().OverflowHidden())
                .Child(Ui.Div().OverflowYScroll().OverflowYClip())
                .Child(Ui.Div().Active(s => s).Disabled(true))
                .Child(Ui.Div().Hover(s => s).GroupActive("g", s => s).OnMouseDown(MouseButton.Left, (e, win, app) => { }))
                .Child(Ui.UniformList("rows", 3, (range, win, app) => new[] { Ui.Div() }).OnClick((e, win, app) => { }));
            """)));

        t.Test("a chain kept in a local that is only returned or added as a child is reported; the fix names it", () => Verify.CodeFix(
            View("""
                var row = Ui.Div().Child("Row").{|GPX6006:OnClick|}((e, win, app) => { });
                IIntoElement typed = Ui.Div().{|GPX6006:Focusable|}();
                var list = Ui.Div().{|GPX6006:OverflowScroll|}();
                return Ui.Div().Child(row).Child(typed).Child(_focus is null ? list : Ui.Div());
                """),
            View("""
                var row = Ui.Div().Id("row").Child("Row").OnClick((e, win, app) => { });
                IIntoElement typed = Ui.Div().Id("render-13").Focusable();
                var list = Ui.Div().Id("render-14").OverflowScroll();
                return Ui.Div().Child(row).Child(typed).Child(_focus is null ? list : Ui.Div());
                """)));

        t.Test("a local that may still get an id is not reported: later .Id, further calls, helpers, reassignment, unused", () => Verify.Diagnostics(View("""
                var later = Ui.Div().OnClick((e, win, app) => { });
                var chained = Ui.Div().OnClick((e, win, app) => { });
                var passed = Ui.Div().OnClick((e, win, app) => { });
                var reassigned = Ui.Div().OnClick((e, win, app) => { });
                reassigned = Ui.Div();
                var unused = Ui.Div().OnClick((e, win, app) => { });
                return Ui.Div().Child(later.Id("later")).Child(chained.Child("x")).Child(Keep(passed)).Child(reassigned);
            }

            static IIntoElement Keep(Div d) => d.Id("kept");
            static void Unused()
            {
            """)));

        t.Test("chains that may still get an id are not reported: locals, helpers, user wrappers, When, unknown extensions", () => Verify.Diagnostics("""
            using Gpx;

            static class Mine { public static T Named<T>(this T e, string n) where T : IInteractiveElement => e.Id(n); }

            sealed class View : IRender<View>
            {
                static Div Button() => Ui.Div().OnClick((e, w, app) => { });
                static IIntoElement Wrap(Div d) => d.Id("wrapped");

                public IIntoElement Render(Window w, Context<View> cx)
                {
                    var stored = Ui.Div().OnClick((e, win, app) => { });
                    stored = stored.Id("stored");
                    Ui.Div().OnClick((e, win, app) => { });
                    return Ui.Div()
                        .Child(stored)
                        .Child(Button().Id("button"))
                        .Child(Wrap(Ui.Div().Focusable()))
                        .Child(Ui.Div().OnClick((e, win, app) => { }).When(true, d => d.Id("when")))
                        .Child(Ui.Div().OnClick((e, win, app) => { }).Named("named"));
                }
            }
            """));

        t.Test("the fix falls back to the member name and line, and keeps the name distinct from ids in the type", () => Verify.CodeFix("""
            using Gpx;

            sealed class View : IRender<View>
            {
                public IIntoElement Render(Window w, Context<View> cx)
                {
                    var used = Ui.Div().Id("render-8");
                    return used.Child(Ui.Div().{|GPX6006:Focusable|}());
                }
            }
            """, """
            using Gpx;

            sealed class View : IRender<View>
            {
                public IIntoElement Render(Window w, Context<View> cx)
                {
                    var used = Ui.Div().Id("render-8");
                    return used.Child(Ui.Div().Id("render-8-2").Focusable());
                }
            }
            """));

        t.Test("no fix inside a loop or lambda, where every element would get the same id", () => Verify.NoCodeFix(View("""
            var root = Ui.Div();
            foreach (var label in new[] { "a", "b" }) root = root.Child(Ui.Div().Child(label).{|GPX6006:OnClick|}((e, win, app) => { }));
            return root.Child(Ui.UniformList("rows", 2, (range, win, app) => new IIntoElement[] { Ui.Div().{|GPX6006:Focusable|}() }));
            """)));

        t.Test("adversarial: the diagnostic survives syntax rewrites and every exemption silences it", () => Prop.ForAll(Case, c =>
        {
            var diagnostics = Compiler.Diagnostics(Compiler.Compile(c.Source));
            int reported = diagnostics.Count(d => d.Id == "GPX6006");
            var other = diagnostics.Where(d => d.Id != "GPX6006").ToList();
            Assert.True(other.Count == 0, "unexpected diagnostics:\n  " + string.Join("\n  ", other.Select(Compiler.Describe)) + "\n" + c.Source);
            Assert.Equal(c.Expected ? 1 : 0, reported, c.Source);
        }, cases: 120));
    });

    sealed record AdversarialCase(string Source, bool Expected)
    {
        public override string ToString() => Source;
    }

    /// <summary>A random chain: root spelling, neutral calls around one stateful call, an optional exemption, and a sink.</summary>
    static AdversarialCase Case(Gen g)
    {
        var (stateful, exemptions) = g.Pick(
            ("OnClick((e, win, app) => { })", new[] { ".Id(\"x\")" }),
            ("OnAuxClick((e, win, app) => { })", new[] { ".Id(\"x\")" }),
            ("Active(s => s)", new[] { ".Id(\"x\")", ".Disabled(true)" }),
            ("Tooltip(\"tip\")", new[] { ".Id(\"x\")" }),
            ("Focusable()", new[] { ".Id(\"x\")", ".TrackFocus(_focus)" }),
            ("TabIndex(2)", new[] { ".Id(\"x\")", ".TrackFocus(_focus)" }),
            ("OverflowScroll()", new[] { ".Id(\"x\")", ".TrackScroll(_scroll)", ".OverflowHidden()" }),
            ("OverflowYScroll()", new[] { ".Id(\"x\")", ".TrackScroll(_scroll)", ".OverflowYVisible()" }));
        string usings = "using Gpx;\nusing Gpx.Styling;";
        string root = g.Pick("Ui.Div()", "new Div()", "Div()", "U.Div()", "global::Gpx.Ui.Div()");
        if (root == "Div()") usings += "\nusing static Gpx.Ui;";
        if (root == "U.Div()") usings += "\nusing U = Gpx.Ui;";
        string Neutral() => g.Pick("", ".Px4()", ".Child(\"label\")", ".Hover(s => s)", ".CursorPointer()", ".Flex()", ".OnMouseDown(MouseButton.Left, (e, win, app) => { })");
        bool exempt = g.Chance(0.4);
        string exemption = exempt ? g.Pick(exemptions) : "";
        bool exemptionFirst = exempt && exemption is ".Id(\"x\")" or ".TrackFocus(_focus)" or ".TrackScroll(_scroll)" && g.Bool();
        string chain = root + Neutral() + (exemptionFirst ? exemption : "") + "." + stateful + Neutral() + (exempt && !exemptionFirst ? exemption : "") + Neutral();
        // Stored first: a local only used as a child is still reported; one that gets an id later is silent.
        bool stored = g.Chance(0.2);
        bool idLater = stored && g.Bool();
        string local = g.Pick("child", "el", "@var", "x1");
        string body = stored
            ? idLater
                ? $"var {local} = {chain};\n{local} = {local}.Id(\"later\");\nreturn Ui.Div().Child({local});"
                : $"var {local} = {chain};\nreturn Ui.Div().Child({local});"
            : g.Pick(
                $"return {chain};",
                $"return Ui.Div().Child({chain});",
                $"IIntoElement {local} = {chain};\nreturn {local};",
                $"return w.IsClosed ? Ui.Div() : {chain};",
                $"return Ui.Div().Children(Ui.Div(), {chain});");
        return new AdversarialCase(View(body, usings), !exempt && !idLater);
    }
}
