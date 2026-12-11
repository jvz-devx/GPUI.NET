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

    sealed class Owner { }
    sealed class Marker { }
    sealed class Spawned { }

    /// <summary>Registers kind <paramref name="kind"/> on <paramref name="app"/> (a context or the root App).</summary>
    static Subscription Observe(App app, int kind, Action hit) => kind switch
    {
        0 => app.ObserveGlobal<Marker>(_ => hit()),
        1 => app.ObserveTheme((_, _) => hit()),
        2 => app.ObserveNew<Spawned>((_, _, _) => hit()),
        3 => app.ObserveAppearance(_ => hit()),
        4 => app.ObserveKeyboardLayout(_ => hit()),
        5 => app.OnThermalStateChange(_ => hit()),
        _ => app.OnPowerModeChange(_ => hit()),
    };

    static void Fire(TestAppContext test, int kind, bool flip)
    {
        switch (kind)
        {
            case 0: test.Update(app => app.SetGlobal(new Marker())); break;
            case 1: test.Update(app => app.SetTheme(flip ? Theme.Dark : Theme.Light)); break;
            case 2: test.Update(app => app.New(() => new Spawned())); break;
            case 3: test.Platform.SimulateAppearanceChange(flip ? WindowAppearance.Dark : WindowAppearance.Light); break;
            case 4: test.Platform.SimulateKeyboardLayoutChange(new KeyboardLayout(flip ? "a" : "b", "layout")); break;
            case 5: test.Platform.SimulateThermalStateChange(flip ? ThermalState.Serious : ThermalState.Fair); break;
            default: test.Platform.SimulatePowerModeChange(flip ? PowerMode.LowPower : PowerMode.HighPower); break;
        }
        test.RunUntilParked();
    }

    public static void Register(TestRegistry t) => t.Group("GPX5001", t =>
    {
        t.Test("evidence: subscriptions made on an entity's context end when it is released, detached or not; on the root App they keep running", () =>
        {
            for (int kind = 0; kind <= 6; kind++)
                foreach (var how in new[] { "context", "detached", "root" })
                {
                    using var test = TestAppContext.New();
                    test.Update(app => app.SetTheme(Theme.Light));
                    int calls = 0;
                    Subscription? sub = null;
                    var owner = test.New<Owner>(cx =>
                    {
                        sub = Observe(how == "root" ? test.App : cx, kind, () => calls++);
                        if (how == "detached") sub.Detach();
                        return new Owner();
                    });
                    test.RunUntilParked();
                    Fire(test, kind, flip: true);
                    Assert.Equal(1, calls, $"kind {kind} {how}: runs while the entity lives");
                    test.Update(app => owner.Release(app));
                    test.RunUntilParked();
                    Fire(test, kind, flip: false);
                    Assert.Equal(how == "root" ? 2 : 1, calls, $"kind {kind} {how}: calls after the entity was released");
                }
        });

        t.Test("dropped subscriptions on the root App and permanent action listeners that use the entity are reported", () => Verify.Diagnostics(Prelude + """
            sealed class Panel : IRender<Panel>
            {
                int _count;
                public Panel(Context<Panel> cx, App app)
                {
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
                }

                void Refresh() { }
                void Changed(App app) { }
                public IIntoElement Render(Window window, Context<Panel> cx) => Ui.Div();
            }

            sealed class Model
            {
                public void Wire(Context<Model> cx, App app) => {|GPX5001:app.ObserveGlobal<Settings>(a => cx.Notify())|};
            }
            """));

        t.Test("subscriptions on a Context<T>, detached or cast to App, kept subscriptions, callbacks that do not touch the entity and app-level code are not reported", () => Verify.Diagnostics(Prelude + """
            sealed class Panel : IRender<Panel>
            {
                int _count;
                Subscription? _theme;
                readonly List<Subscription> _subs = new();
                public Panel(Context<Panel> cx, App app)
                {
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
                }

                void Refresh() { }
                void Changed(App app) { }
                static void Log(App app) { }
                public IIntoElement Render(Window window, Context<Panel> cx) => Ui.Div();
            }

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
            """));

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

        t.Test("the fix registers the subscription through the member's own context", () => Verify.CodeFix(Prelude + """
            sealed class Panel : IRender<Panel>
            {
                int _count;
                public Panel(Context<Panel> cx, App app)
                {
                    {|GPX5001:app.ObserveGlobal<Settings>(a => _count++)|};
                    _ = {|GPX5001:app.ObserveTheme((theme, a) => _count++)|}; // theme
                    {|GPX5001:app.ObserveAppearance(a => _count++)|}.Detach();
                }

                public void Wire(App app, Context<Panel> @event) => {|GPX5001:app.ObserveGlobal<Settings>(a => _count++)|};

                public IIntoElement Render(Window window, Context<Panel> cx) => Ui.Div();
            }
            """, Prelude.Replace("\r\n", "\n") + """
            sealed class Panel : IRender<Panel>
            {
                int _count;
                public Panel(Context<Panel> cx, App app)
                {
                    cx.ObserveGlobal<Settings>(a => _count++);
                    _ = cx.ObserveTheme((theme, a) => _count++); // theme
                    cx.ObserveAppearance(a => _count++).Detach();
                }

                public void Wire(App app, Context<Panel> @event) => @event.ObserveGlobal<Settings>(a => _count++);

                public IIntoElement Render(Window window, Context<Panel> cx) => Ui.Div();
            }
            """));

        t.Test("no fix inside a lambda whose own context parameter shadows the member's, for actions, static calls or without a context", () => Verify.NoCodeFix(Prelude + """
            sealed class Other { }
            sealed class Panel : IRender<Panel>
            {
                int _n;
                public Panel(Context<Panel> cx, App app, Entity<Other> other)
                {
                    other.Update(app, (o, cx) => { {|GPX5001:app.ObserveGlobal<Settings>(a => _n++)|}; });
                    {|GPX5001:cx.OnAction<Save>((a, app2) => _n++)|};
                    {|GPX5001:ThemeExtensions.ObserveTheme(app, (t, a) => _n++)|};
                }
                public void Wire(App app) { {|GPX5001:app.ObserveGlobal<Settings>(a => _n++)|}; }
                public IIntoElement Render(Window window, Context<Panel> cx) => Ui.Div();
            }
            """));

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

        t.Test("tab-model observers: SystemWindowTabs.Observe on any receiver and ObserveSystemWindowTabs on the root App are reported from an entity", () => Verify.Diagnostics(Prelude + """
            sealed class Panel : IRender<Panel>
            {
                int _n;
                public Panel(Context<Panel> cx, App app)
                {
                    {|GPX5001:cx.SystemWindowTabs.Observe(a => _n++)|};
                    {|GPX5001:app.SystemWindowTabs.Observe(a => cx.Notify())|}.Detach();
                    var tabs = cx.SystemWindowTabs;
                    _ = {|GPX5001:tabs.Observe(Changed)|};
                    {|GPX5001:app.ObserveSystemWindowTabs(a => _n++)|};
                }

                void Changed(App app) { }
                public IIntoElement Render(Window window, Context<Panel> cx) => Ui.Div();
            }

            sealed class Other { }
            sealed class Model
            {
                int _n;
                public void Wire(Entity<Other> other, App app) => other.Update(app, (o, cx) => { {|GPX5001:cx.SystemWindowTabs.Observe(a => _n++)|}; });
            }
            """));

        t.Test("tab-model observers: ObserveSystemWindowTabs on a Context<T>, kept subscriptions, callbacks that do not touch the entity and app-level code are not reported", () => Verify.Diagnostics(Prelude + """
            sealed class Panel : IRender<Panel>
            {
                int _n;
                Subscription? _tabs;
                public Panel(Context<Panel> cx, App app)
                {
                    cx.ObserveSystemWindowTabs(a => _n++);
                    cx.ObserveSystemWindowTabs(a => cx.Notify()).Detach();
                    ((App)cx).ObserveSystemWindowTabs(a => _n++);
                    _tabs = cx.SystemWindowTabs.Observe(a => _n++);
                    var kept = app.SystemWindowTabs.Observe(a => _n++);
                    cx.OnRelease((_, _) => kept.Dispose());
                    cx.SystemWindowTabs.Observe(a => a.RefreshWindows());
                }

                public IIntoElement Render(Window window, Context<Panel> cx) => Ui.Div();
            }

            static class Startup
            {
                public static void Run(App app)
                {
                    app.SystemWindowTabs.Observe(a => a.RefreshWindows());
                    app.ObserveSystemWindowTabs(a => a.RefreshWindows());
                }
            }
            """));

        t.Test("tab-model observers: the fix registers through cx.ObserveSystemWindowTabs", () => Verify.CodeFix(Prelude + """
            sealed class Panel : IRender<Panel>
            {
                int _count;
                public Panel(Context<Panel> cx, App app)
                {
                    {|GPX5001:cx.SystemWindowTabs.Observe(a => _count++)|};
                    _ = {|GPX5001:app.SystemWindowTabs.Observe(a => _count++)|}; // tabs
                    {|GPX5001:app.SystemWindowTabs.Observe(a => _count++)|}.Detach();
                    {|GPX5001:app.ObserveSystemWindowTabs(a => _count++)|};
                }

                public void Wire(App app, Context<Panel> @event) => {|GPX5001:app.SystemWindowTabs.Observe(a => _count++)|};

                public IIntoElement Render(Window window, Context<Panel> cx) => Ui.Div();
            }
            """, Prelude.Replace("\r\n", "\n") + """
            sealed class Panel : IRender<Panel>
            {
                int _count;
                public Panel(Context<Panel> cx, App app)
                {
                    cx.ObserveSystemWindowTabs(a => _count++);
                    _ = cx.ObserveSystemWindowTabs(a => _count++); // tabs
                    cx.ObserveSystemWindowTabs(a => _count++).Detach();
                    cx.ObserveSystemWindowTabs(a => _count++);
                }

                public void Wire(App app, Context<Panel> @event) => @event.ObserveSystemWindowTabs(a => _count++);

                public IIntoElement Render(Window window, Context<Panel> cx) => Ui.Div();
            }
            """));

        t.Test("tab-model observers: no fix inside a lambda or without the member's own context", () => Verify.NoCodeFix(Prelude + """
            sealed class Other { }
            sealed class Panel : IRender<Panel>
            {
                int _n;
                public Panel(Context<Panel> cx, App app, Entity<Other> other)
                {
                    other.Update(app, (o, cx) => { {|GPX5001:cx.SystemWindowTabs.Observe(a => _n++)|}; });
                }
                public void Wire(App app) { {|GPX5001:app.SystemWindowTabs.Observe(a => _n++)|}; }
                public IIntoElement Render(Window window, Context<Panel> cx) => Ui.Div();
            }
            """));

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
        t.Test("break-it: actions, method groups and constructors are caught; static helpers and kept but never disposed subscriptions are gaps", () => Verify.Diagnostics(Prelude + """
            sealed class Panel : IRender<Panel>
            {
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
            }
            """));
    });
}
