using Gpx.Headless;
using Gpx.Testing;

namespace Gpx.Analyzers.Tests;

/// <summary>GPX8001: an action listener for an interface or abstract action type, which never runs because dispatch matches the
/// action's exact runtime type. The first test reproduces that at run time (the reason the rule is an Error).</summary>
public static class Gpx8001Tests
{
    interface IEdit : IAction;
    sealed record Cut : IEdit;
    abstract record EditBase : IAction;
    sealed record Paste : EditBase;

    sealed class View(Func<Window, Context<View>, IIntoElement> render) : IRender<View>
    {
        public IIntoElement Render(Window window, Context<View> cx) => render(window, cx);
    }

    const string Actions = "interface IEdit : IAction;\nsealed record Cut : IEdit;\nabstract record EditBase : IAction;\nsealed record Paste : EditBase;";

    static readonly (string Name, CallSiteShapes.Probe Probe)[] Bad =
    [
        ("an element listener for an interface", new("", Actions, """Ui.Div().OnAction<{|GPX8001:IEdit|}>((_, _, _) => { })""")),
        ("a capture listener for an abstract record", new("", Actions, """Ui.Div().CaptureAction<{|GPX8001:EditBase|}>((_, _, _) => { })""")),
        ("an app listener for IAction itself", new("", "", """Run(() => app.OnAction<{|GPX8001:IAction|}>((_, _) => { }))""")),
        ("the generic element extension with both type arguments", new("", Actions, """Ui.Div().OnAction<Div, {|GPX8001:IEdit|}>((_, _, _) => { })""")),
        ("an inferred type argument from an explicitly typed lambda", new("", Actions, """Ui.Div().{|GPX8001:OnAction|}((IEdit a, Window w, App c) => { })""")),
        ("typeof an interface passed to AddGlobalActionListener", new("", Actions, """Run(() => app.AddGlobalActionListener({|GPX8001:typeof(IEdit)|}, (_, _, _) => { }))""")),
        ("a using alias for the interface", new("using Edit = IEdit;", Actions, """Ui.Div().OnAction<{|GPX8001:Edit|}>((_, _, _) => { })""")),
    ];

    public static void Register(TestRegistry t) => t.Group("GPX8001", t =>
    {
        t.Test("run time: listeners for an interface or abstract action type never run; the concrete listener does", () =>
        {
            var log = new List<string>();
            using var cx = TestAppContext.New(new Size(100, 100));
            cx.OpenWindow(() => new View((w, c) => Ui.Div().Size(Length.Px(100))
                .OnAction<IEdit>((_, _, _) => log.Add("element IEdit"))
                .OnAction<EditBase>((_, _, _) => log.Add("element EditBase"))
                .OnAction<Cut>((_, _, _) => log.Add("element Cut"))));
            cx.SimulateWindowActivation(true);
            cx.Update(app =>
            {
                app.OnAction<IEdit>((_, _) => log.Add("app IEdit"));
                app.AddGlobalActionListener(typeof(EditBase), (_, phase, _) => { if (phase == DispatchPhase.Bubble) log.Add("global EditBase"); });
                app.OnAction<Paste>((_, _) => log.Add("app Paste"));
            });
            Assert.True(cx.DispatchAction(new Cut()), "Cut has a concrete element listener");
            Assert.True(cx.DispatchAction(new Paste()), "Paste has a concrete app listener");
            Assert.SequenceEqual(new[] { "element Cut", "app Paste" }, log);
        });

        t.Test("concrete action listeners, type parameters and other generic IAction APIs are not reported", () => Verify.Diagnostics("""
            using Gpx;

            interface IEdit : IAction;
            sealed record Cut : IEdit;

            static class Probe
            {
                static Div Listen<A>(Div div) where A : IAction => div.OnAction<A>((_, _, _) => { });

                public static void Check(App app, Window window)
                {
                    _ = Ui.Div().OnAction<Cut>((_, _, _) => { }).CaptureAction<Cut>((_, _, _) => { });
                    _ = Listen<Cut>(Ui.Div());
                    app.OnAction<Cut>((_, _) => { });
                    app.AddGlobalActionListener(typeof(Cut), (_, _, _) => { });
                    app.ActionRegistry.Register<IEdit>("edit::Cut", () => new Cut());
                    _ = app.ActionRegistry.NameOf(typeof(IEdit));
                    Type type = typeof(IEdit);
                    app.AddGlobalActionListener(type, (_, _, _) => { });
                }
            }
            """));

        t.Test("the async guard overload gets CS0619 only, never GPX8001 as well", () => Verify.Diagnostics("""
            using Gpx;

            interface IEdit : IAction;

            static class Probe
            {
                public static Div Check() => {|CS0619:Ui.Div().OnAction<IEdit>(async (_, _, _) => await Task.Yield())|};
            }
            """));

        t.Test("no code fix is offered", () => Verify.NoCodeFix("""
            using Gpx;

            interface IEdit : IAction;

            static class Probe
            {
                public static Div Check() => Ui.Div().OnAction<{|GPX8001:IEdit|}>((_, _, _) => { });
            }
            """));

        foreach (var (name, probe) in Bad)
            t.Test($"adversarial: {name} is reported in every shape", () =>
            {
                foreach (var (shape, source) in CallSiteShapes.All(probe with { Declarations = probe.Declarations + "\nstatic class Helpers { public static object Run(Action a) { a(); return a; } }", Usings = probe.Usings + "\nusing static Helpers;" }))
                    try { Verify.Diagnostics(source); }
                    catch (AssertionException e) { throw new AssertionException($"shape '{shape}': {e.Message}"); }
            });
    });
}
