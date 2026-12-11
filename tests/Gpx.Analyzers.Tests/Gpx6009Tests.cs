using Gpx.Testing;

namespace Gpx.Analyzers.Tests;

/// <summary>GPX6009: two Kit buttons with the same constant label and no id in one Render. KitState.Claim throws on the second.</summary>
public static class Gpx6009Tests
{
    static string View(string render) => $$"""
        using Gpx;
        using Gpx.ComponentKit;

        sealed class Editor : IRender<Editor>
        {
            bool _open;
            static void Save(ClickEvent e, Window w, App app) { }

            {{render}}
        }
        """;

    public static void Register(TestRegistry t)
    {
        t.Group("GPX6009", t =>
        {
            t.Test("a repeated label is reported at the second button; the fix appends .Id named after the label", () => Verify.CodeFix(View("""
                public IIntoElement Render(Window w, Context<Editor> cx) => Ui.Div()
                    .Child(Kit.Button("Save").OnClick(Save))
                    .Child(Kit.{|GPX6009:Button|}("Save").Primary().OnClick(Save));
                """), View("""
                public IIntoElement Render(Window w, Context<Editor> cx) => Ui.Div()
                    .Child(Kit.Button("Save").OnClick(Save))
                    .Child(Kit.Button("Save").Id("save-2").Primary().OnClick(Save));
                """)));

            t.Test("third and later buttons, new Button, Children arrays and Kit.Root are reported; the fix keeps ids distinct", () => Verify.CodeFix(View("""
                public IIntoElement Render(Window w, Context<Editor> cx)
                {
                    return Kit.Root(Ui.Div()
                        .Child(new Button("Save draft"))
                        .Children(Kit.{|GPX6009:Button|}("Save draft").Small(), {|GPX6009:new Button("Save draft")|})
                        .Child(Ui.Div().Id("save-draft-2")));
                }
                """), View("""
                public IIntoElement Render(Window w, Context<Editor> cx)
                {
                    return Kit.Root(Ui.Div()
                        .Child(new Button("Save draft"))
                        .Children(Kit.Button("Save draft").Id("save-draft-3").Small(), new Button("Save draft").Id("save-draft-4"))
                        .Child(Ui.Div().Id("save-draft-2")));
                }
                """)));

            t.Test("ids, different labels, conditions, lambdas, overlays, locals, helpers and variable labels are not reported", () => Verify.Diagnostics(View("""
                public IIntoElement Render(Window w, Context<Editor> cx)
                {
                    string label = "Save";
                    var kept = Kit.Button("Save");
                    return Ui.Div()
                        .Child(Kit.Button("Save"))
                        .Child(Kit.Button("Save").Id("save-publish"))
                        .Child(Kit.Button("Save").Small().Id("save-small"))
                        .Child(Kit.Button("save"))
                        .Child(_open ? Kit.Button("Save") : Ui.Div())
                        .When(_open, d => d.Child(Kit.Button("Save")))
                        .Child(Kit.Dialog("confirm", _open).Footer(Kit.Button("Save")))
                        .Child(Helper())
                        .Child(Kit.Button(label));
                }

                static IIntoElement Helper() => Kit.Button("Save");

                IIntoElement Other(Window w) => Ui.Div().Child(Kit.Button("Save")).Child(Kit.Button("Save"));
                """)));

            t.Test("a listener body and a loop are not the Render's own statements", () => Verify.Diagnostics(View("""
                public IIntoElement Render(Window w, Context<Editor> cx)
                {
                    var root = Ui.Div().Id("root").Child(Kit.Button("Save"));
                    foreach (var i in new[] { 1, 2 }) root = root.Child(Kit.Button("Save"));
                    return root.OnClick((e, win, app) => _ = Ui.Div().Child(Kit.Button("Save")));
                }
                """)));

            t.Test("a button kept in a local is counted at each rendered use, and has no fix there", () => Verify.NoCodeFix(View("""
                public IIntoElement Render(Window w, Context<Editor> cx)
                {
                    var save = Kit.Button("Save").OnClick(Save);
                    return Ui.Div().Child(save).Child({|GPX6009:save|});
                }
                """)));

            t.Test("a local and an inline button with the same label: the inline one is reported and fixed", () => Verify.CodeFix(View("""
                public IIntoElement Render(Window w, Context<Editor> cx)
                {
                    var save = Kit.Button("Save");
                    return Ui.Div().Child(save).Child(Kit.{|GPX6009:Button|}("Save"));
                }
                """), View("""
                public IIntoElement Render(Window w, Context<Editor> cx)
                {
                    var save = Kit.Button("Save");
                    return Ui.Div().Child(save).Child(Kit.Button("Save").Id("save-2"));
                }
                """)));

            t.Test("a local that gets an id, goes to a helper or is reassigned is not counted", () => Verify.Diagnostics(View("""
                public IIntoElement Render(Window w, Context<Editor> cx)
                {
                    var named = Kit.Button("Save");
                    named.Id("named");
                    var passed = Kit.Button("Save");
                    var reassigned = Kit.Button("Save");
                    if (_open) reassigned = Kit.Button("Other");
                    return Ui.Div().Child(named).Child(Keep(passed)).Child(reassigned).Child(Kit.Button("Save"));
                }

                static IIntoElement Keep(Button b) => b.Id("kept");
                """)));

            t.Test("adversarial: the report survives spellings and wrappers, and every exemption silences it", () => Prop.ForAll(Case, c =>
            {
                var diagnostics = Compiler.Diagnostics(Compiler.Compile(c.Source));
                var other = diagnostics.Where(d => d.Id != "GPX6009").ToList();
                Assert.True(other.Count == 0, "unexpected diagnostics:\n  " + string.Join("\n  ", other.Select(Compiler.Describe)) + "\n" + c.Source);
                Assert.Equal(c.Expected ? 1 : 0, diagnostics.Count(d => d.Id == "GPX6009"), c.Source);
            }, cases: 120));
        });
    }

    sealed record ButtonCase(string Source, bool Expected)
    {
        public override string ToString() => (Expected ? "expected" : "clean") + "\n" + Source;
    }

    static ButtonCase Case(Gen g)
    {
        string label = g.Pick("Save", "OK", "Save draft", "×");
        string First() => g.Pick($"Kit.Button(\"{label}\")", $"new Button(\"{label}\")", $"global::Gpx.ComponentKit.Kit.Button(\"{label}\")", $"Kit.Button(@\"{label}\")");
        string Tail() => g.Pick("", ".Small()", ".OnClick(Save)", ".Disabled().Primary()");
        string first = First() + Tail();
        string second = First() + Tail();
        // How the second button is placed: reported shapes, then exempt ones.
        var (shape, expected) = g.Pick(
            ("{0}", true),
            ("({0})", true),
            ("(IIntoElement){0}", true),
            ("Ui.Div().Child({0})", true),
            ("Kit.Root({0})", true),
            ("{0}.Id(\"other\")", false),
            ("_open ? {0} : Ui.Div()", false),
            ("Kit.Dialog(\"d\", _open).Child({0})", false),
            ("Wrap({0})", false),
            ("Kit.Button(\"{1}\" + \"!\")", false));
        string placed = string.Format(shape, second, label);
        string spelling = g.Pick(
            "public IIntoElement Render(Window w, Context<Editor> cx) => Ui.Div().Child({0}).Child({1});",
            "public IIntoElement Render(Window w, Context<Editor> cx) {{ return Ui.Div().Children({0}, {1}); }}",
            "IIntoElement IRender<Editor>.Render(Window w, Context<Editor> cx) => Ui.Div().Child(Ui.Div().Child({0})).Child({1});");
        string render = string.Format(spelling, first, placed) + "\nstatic IIntoElement Wrap(IIntoElement e) => e;";
        return new ButtonCase(View(render), expected);
    }
}
