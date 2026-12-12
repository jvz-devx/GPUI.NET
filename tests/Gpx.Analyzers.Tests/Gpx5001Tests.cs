using Gpx.Headless;
using Gpx.Styling;
using Gpx.Testing;

namespace Gpx.Analyzers.Tests;

/// <summary>GPX5001: an owner-less app-wide registration made from an entity whose callback uses the entity. Since 581a689 the
/// subscription APIs are owned by the entity when called on its <c>Context&lt;T&gt;</c>; only the root <c>App</c> receiver and the
/// permanent action listeners stay owner-less. The evidence test pins both halves at runtime.</summary>
public static class Gpx5001Tests
{
    const string Prelude = """
        using Gpx;
        using Gpx.Styling;

        sealed record Save : IAction;
        sealed class Settings { }

        """;

    static string Panel(string fields, string constructor, string? members = null, string? types = null) =>
        Prelude + Source.Renderer("Panel", fields + "\n" + Source.Block("public Panel(Context<Panel> cx, App app)", constructor)
            + "\n\n" + (members is null ? "" : members + "\n") + "public IIntoElement Render(Window window, Context<Panel> cx) => Ui.Div();")
        + (types is null ? "" : "\n\n" + types);

    static string Shadowed(string constructor, string wire) =>
        Prelude + "sealed class Other { }\n" + Source.Renderer("Panel", "int _n;\n"
            + Source.Block("public Panel(Context<Panel> cx, App app, Entity<Other> other)", constructor)
            + "\npublic void Wire(App app) { " + wire + " }\npublic IIntoElement Render(Window window, Context<Panel> cx) => Ui.Div();");

    sealed class Owner { }
    sealed class Marker { }
    sealed class Spawned { }

    // Each subscription is paired with the event that fires it before and after the owner is released.
    static readonly (Func<App, Action, Subscription> Observe, Action<TestAppContext, bool> Fire)[] Observers =
    [
        ((app, hit) => app.ObserveGlobal<Marker>(_ => hit()), (test, _) => test.Update(a => a.SetGlobal(new Marker()))),
        ((app, hit) => app.ObserveTheme((_, _) => hit()), (test, flip) => test.Update(a => a.SetTheme(flip ? Theme.Dark : Theme.Light))),
        ((app, hit) => app.ObserveNew<Spawned>((_, _, _) => hit()), (test, _) => test.Update(a => a.New(() => new Spawned()))),
        ((app, hit) => app.ObserveAppearance(_ => hit()),
            (test, flip) => test.Platform.SimulateAppearanceChange(flip ? WindowAppearance.Dark : WindowAppearance.Light)),
        ((app, hit) => app.ObserveKeyboardLayout(_ => hit()),
            (test, flip) => test.Platform.SimulateKeyboardLayoutChange(new KeyboardLayout(flip ? "a" : "b", "layout"))),
        ((app, hit) => app.OnThermalStateChange(_ => hit()),
            (test, flip) => test.Platform.SimulateThermalStateChange(flip ? ThermalState.Serious : ThermalState.Fair)),
        ((app, hit) => app.OnPowerModeChange(_ => hit()),
            (test, flip) => test.Platform.SimulatePowerModeChange(flip ? PowerMode.LowPower : PowerMode.HighPower)),
    ];

    public static void Register(TestRegistry t) => t.Group("GPX5001", t =>
    {
        t.Test("evidence: subscriptions made on an entity's context end when it is released, detached or not; on the root App they keep running", () =>
        {
            for (int kind = 0; kind < Observers.Length; kind++)
                foreach (var how in new[] { "context", "detached", "root" })
                {
                    using var test = TestAppContext.New();
                    test.Update(app => app.SetTheme(Theme.Light));
                    int calls = 0;
                    Subscription? sub = null;
                    var owner = test.New<Owner>(cx =>
                    {
                        sub = Observers[kind].Observe(how == "root" ? test.App : cx, () => calls++);
                        if (how == "detached") sub.Detach();
                        return new Owner();
                    });
                    test.RunUntilParked();
                    Observers[kind].Fire(test, true);
                    test.RunUntilParked();
                    Assert.Equal(1, calls, $"kind {kind} {how}: runs while the entity lives");
                    test.Update(app => owner.Release(app));
                    test.RunUntilParked();
                    Observers[kind].Fire(test, false);
                    test.RunUntilParked();
                    Assert.Equal(how == "root" ? 2 : 1, calls, $"kind {kind} {how}: calls after the entity was released");
                }
        });

        t.Test("dropped subscriptions on the root App and permanent action listeners that use the entity are reported", () => Verify.Diagnostics(Panel("int _count;", """
            {|GPX5001:app.ObserveGlobal<Settings>(a => _count++)|};
            _ = {|GPX5001:app.ObserveTheme((theme, a) => Refresh())|};
            {|GPX5001:app.ObserveAppearance(a => cx.Notify())|}.Detach();
            {|GPX5001:app.ObserveKeyboardLayout(Changed)|};
            {|GPX5001:app.OnThermalStateChange(a => this.Refresh())|};
            {|GPX5001:app.OnPowerModeChange(a => { if (a.IsMainThread) Refresh(); })|};
            {|GPX5001:app.ObserveNew<Settings>((s, w, c) => _count++)|};
            {|GPX5001:cx.OnAction<Save>((a, app2) => Refresh())|};
            {|GPX5001:cx.AddGlobalActionListener(typeof(Save), (a, phase, app2) => Refresh())|};
            {|GPX5001:app.OnAction<Save>((a, app2) => Refresh())|};
            """, members: """
            void Refresh() { }
            void Changed(App app) { }
            """, types: """
            sealed class Model
            {
                public void Wire(Context<Model> cx, App app) => {|GPX5001:app.ObserveGlobal<Settings>(a => cx.Notify())|};
            }
            """)));

        t.Test("subscriptions on a Context<T>, detached or cast to App, kept subscriptions, callbacks that do not touch the entity and app-level code are not reported", () => Verify.Diagnostics(Panel("""
            int _count;
            Subscription? _theme;
            readonly List<Subscription> _subs = new();
            """, constructor: """
            cx.ObserveGlobal<Settings>(a => _count++);
            _ = cx.ObserveTheme((theme, a) => Refresh());
            cx.ObserveAppearance(a => cx.Notify()).Detach();
            cx.ObserveKeyboardLayout(Changed);
            cx.OnThermalStateChange(a => this.Refresh());
            cx.OnPowerModeChange(a => Refresh());
            cx.ObserveNew<Settings>((s, w, c) => _count++);
            ((App)cx).ObserveGlobal<Settings>(a => _count++);
            _theme = app.ObserveTheme((theme, a) => Refresh());
            _subs.Add(app.ObserveGlobal<Settings>(a => Refresh()));
            var kept = app.ObserveAppearance(a => Refresh());
            cx.OnRelease((_, _) => kept.Dispose());
            app.ObserveGlobal<Settings>(a => a.RefreshWindows());
            app.ObserveGlobal<Settings>(a => Log(a));
            cx.Observe(cx.Entity, (self, e, c) => Refresh());
            """, members: """
            void Refresh() { }
            void Changed(App app) { }
            static void Log(App app) { }
            """, types: """
            static class Startup
            {
                public static void Run(App app)
                {
                    app.OnAction<Save>((a, cx) => cx.RefreshWindows());
                    app.ObserveGlobal<Settings>(a => a.RefreshWindows());
                    app.ObserveTheme((t, a) => a.RefreshWindows());
                }
            }

            sealed class Plain
            {
                int _n;
                public void Wire(App app) => app.ObserveGlobal<Settings>(a => _n++);
            }
            """)));

        t.Test("adversarial renames: the report survives renamed contexts, types and callbacks", () => Rename.ForAll(Prelude + """
            sealed class $V$ : IRender<$V$>
            {
                int $n$;
                public $V$(Context<$V$> $cx$, App $app$)
                {
                    {|GPX5001:$app$.ObserveGlobal<Settings>($a$ => $n$++)|};
                    {|GPX5001:$cx$.OnAction<Save>(($s$, $a2$) => $cx$.Notify())|};
                    $cx$.ObserveGlobal<Settings>($a3$ => $n$++);
                }
                public IIntoElement Render(Window $w$, Context<$V$> $c$) => Ui.Div();
            }
            """));

        t.Test("the fix registers the subscription through the member's own context", () => Verify.CodeFixEdits(Panel("int _count;", """
            {|GPX5001:app.ObserveGlobal<Settings>(a => _count++)|};
            _ = {|GPX5001:app.ObserveTheme((theme, a) => _count++)|}; // theme
            {|GPX5001:app.ObserveAppearance(a => _count++)|}.Detach();
            """, "public void Wire(App app, Context<Panel> @event) => {|GPX5001:app.ObserveGlobal<Settings>(a => _count++)|};\n"),
            ("=> app.ObserveGlobal", "=> @event.ObserveGlobal"),
            ("app.Observe", "cx.Observe")));

        t.Test("no fix inside a lambda whose own context parameter shadows the member's, for actions, static calls or without a context", () => Verify.NoCodeFix(Shadowed("""
            other.Update(app, (o, cx) => { {|GPX5001:app.ObserveGlobal<Settings>(a => _n++)|}; });
            {|GPX5001:cx.OnAction<Save>((a, app2) => _n++)|};
            {|GPX5001:ThemeExtensions.ObserveTheme(app, (t, a) => _n++)|};
            """, "{|GPX5001:app.ObserveGlobal<Settings>(a => _n++)|};")));

        t.Test("evidence: a tab-model observer made through cx.ObserveSystemWindowTabs ends with the entity; SystemWindowTabs.Observe and the root App keep running", () =>
        {
            foreach (var how in new[] { "context", "detached", "root", "controller", "controller from context" })
            {
                using var test = TestAppContext.New();
                int calls = 0;
                var owner = test.New<Owner>(cx =>
                {
                    var sub = how switch
                    {
                        "context" or "detached" => cx.ObserveSystemWindowTabs(_ => calls++),
                        "root" => test.App.ObserveSystemWindowTabs(_ => calls++),
                        "controller" => test.App.SystemWindowTabs.Observe(_ => calls++),
                        _ => cx.SystemWindowTabs.Observe(_ => calls++),
                    };
                    if (how == "detached") sub.Detach();
                    return new Owner();
                });
                test.RunUntilParked();
                test.Update(app => app.SystemWindowTabs.SetVisible(true));
                test.RunUntilParked();
                Assert.Equal(1, calls, $"{how}: runs while the entity lives");
                test.Update(app => owner.Release(app));
                test.Update(app => app.SystemWindowTabs.SetVisible(false));
                test.RunUntilParked();
                Assert.Equal(how is "context" or "detached" ? 1 : 2, calls, $"{how}: calls after the entity was released");
            }
        });

        t.Test("tab-model observers: SystemWindowTabs.Observe on any receiver and ObserveSystemWindowTabs on the root App are reported from an entity", () => Verify.Diagnostics(Panel("int _n;", """
            {|GPX5001:cx.SystemWindowTabs.Observe(a => _n++)|};
            {|GPX5001:app.SystemWindowTabs.Observe(a => cx.Notify())|}.Detach();
            var tabs = cx.SystemWindowTabs;
            _ = {|GPX5001:tabs.Observe(Changed)|};
            {|GPX5001:app.ObserveSystemWindowTabs(a => _n++)|};
            """, members: """
            void Changed(App app) { }
            """, types: """
            sealed class Other { }
            sealed class Model
            {
                int _n;
                public void Wire(Entity<Other> other, App app) => other.Update(app, (o, cx) => { {|GPX5001:cx.SystemWindowTabs.Observe(a => _n++)|}; });
            }
            """)));

        t.Test("tab-model observers: ObserveSystemWindowTabs on a Context<T>, kept subscriptions, callbacks that do not touch the entity and app-level code are not reported", () => Verify.Diagnostics(Panel("""
            int _n;
            Subscription? _tabs;
            """, constructor: """
            cx.ObserveSystemWindowTabs(a => _n++);
            cx.ObserveSystemWindowTabs(a => cx.Notify()).Detach();
            ((App)cx).ObserveSystemWindowTabs(a => _n++);
            _tabs = cx.SystemWindowTabs.Observe(a => _n++);
            var kept = app.SystemWindowTabs.Observe(a => _n++);
            cx.OnRelease((_, _) => kept.Dispose());
            cx.SystemWindowTabs.Observe(a => a.RefreshWindows());
            """, types: """
            static class Startup
            {
                public static void Run(App app)
                {
                    app.SystemWindowTabs.Observe(a => a.RefreshWindows());
                    app.ObserveSystemWindowTabs(a => a.RefreshWindows());
                }
            }
            """)));

        t.Test("tab-model observers: the fix registers through cx.ObserveSystemWindowTabs", () => Verify.CodeFixEdits(Panel("int _count;", """
            {|GPX5001:cx.SystemWindowTabs.Observe(a => _count++)|};
            _ = {|GPX5001:app.SystemWindowTabs.Observe(a => _count++)|}; // tabs
            {|GPX5001:app.SystemWindowTabs.Observe(a => _count++)|}.Detach();
            {|GPX5001:app.ObserveSystemWindowTabs(a => _count++)|};
            """, "public void Wire(App app, Context<Panel> @event) => {|GPX5001:app.SystemWindowTabs.Observe(a => _count++)|};\n"),
            ("=> app.SystemWindowTabs.Observe", "=> @event.ObserveSystemWindowTabs"),
            ("cx.SystemWindowTabs.Observe", "cx.ObserveSystemWindowTabs"),
            ("app.SystemWindowTabs.Observe", "cx.ObserveSystemWindowTabs"),
            ("app.ObserveSystemWindowTabs", "cx.ObserveSystemWindowTabs")));

        t.Test("tab-model observers: no fix inside a lambda or without the member's own context", () => Verify.NoCodeFix(Shadowed("""
            other.Update(app, (o, cx) => { {|GPX5001:cx.SystemWindowTabs.Observe(a => _n++)|}; });
            """, "{|GPX5001:app.SystemWindowTabs.Observe(a => _n++)|};")));

        t.Test("adversarial renames: tab-model reports survive renamed contexts, types and callbacks", () => Rename.ForAll(Prelude + """
            sealed class $V$ : IRender<$V$>
            {
                int $n$;
                public $V$(Context<$V$> $cx$, App $app$)
                {
                    {|GPX5001:$cx$.SystemWindowTabs.Observe($a$ => $n$++)|};
                    {|GPX5001:$app$.ObserveSystemWindowTabs($a2$ => $cx$.Notify())|};
                    $cx$.ObserveSystemWindowTabs($a3$ => $n$++);
                }
                public IIntoElement Render(Window $w$, Context<$V$> $c$) => Ui.Div();
            }
            """));

        // Break-it: five misuse variants. Marked ones are caught; the others are documented gaps (docs/ANALYZERS.md#gpx5001).
        t.Test("break-it: actions, method groups and constructors are caught; static helpers and kept but never disposed subscriptions are gaps", () => Verify.Diagnostics(Prelude + Source.Renderer("Panel", """
            int _n;
            Subscription? _kept;
            public Panel(Context<Panel> cx, App app)
            {
                {|GPX5001:cx.OnAction<Save>((a, app2) => _n++)|};
                {|GPX5001:app.ObserveGlobal<Settings>(OnSettings)|};
                Wire(cx, app);
                var local = app.ObserveGlobal<Settings>(a => _n++);
                _kept = app.ObserveGlobal<Settings>(a => _n++);
            }
            static void Wire(Context<Panel> cx, App app) { app.ObserveGlobal<Settings>(a => cx.Notify()); }
            void OnSettings(App app) => _n++;
            public IIntoElement Render(Window window, Context<Panel> cx) => Ui.Div();
            """)));
    });
}
