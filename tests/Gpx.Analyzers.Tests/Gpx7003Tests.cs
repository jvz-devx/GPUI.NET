using Gpx.Testing;

namespace Gpx.Analyzers.Tests;

/// <summary>GPX7003: a view rendered through ToAnyView().Cached(...) reads a global in Render that it never observes.</summary>
public static class Gpx7003Tests
{
    const string Shared = """
        using Gpx;

        sealed class Settings { public bool Compact; }
        sealed class Theme { public int Size; }
        sealed class Store { public int Count; }
        static class Startup { public static void Run(App app) { app.SetGlobal(new Settings()); app.SetGlobal(new Theme()); app.SetGlobal(new Store()); } }

        sealed class Shell : IRender<Shell>
        {
            readonly Entity<Sidebar> _side = null!;
            public IIntoElement Render(Window w, Context<Shell> cx) => Ui.Div().Child(_side.ToAnyView().Cached(new StyleRefinement()));
        }
        """;

    public static void Register(TestRegistry t)
    {
        t.Group("GPX7003", t =>
        {
            t.Test("Global, TryGlobal, GlobalOrDefault and HasGlobal read while a cached view renders are reported", () => Verify.Diagnostics(Shared + """

                sealed class Sidebar : IRender<Sidebar>
                {
                    readonly Entity<Store> _store = null!;
                    public IIntoElement Render(Window w, Context<Sidebar> cx)
                    {
                        bool compact = cx.{|GPX7003:Global|}<Settings>().Compact;
                        var theme = cx.{|GPX7003:TryGlobal|}<Theme>();
                        int n = _store.Read(cx, (s, app) => app.{|GPX7003:GlobalOrDefault|}(() => new Theme()).Size);
                        return Ui.Div().Child(cx.{|GPX7003:HasGlobal|}<Store>() ? "a" : "b");
                    }
                }
                """));

            t.Test("observed globals, uncached views, listener reads and an observer in a base class are not reported", () => Verify.Diagnostics(Shared + """

                abstract class Observing
                {
                    protected Subscription Watch(Context<Sidebar> cx) => cx.ObserveGlobal<Theme>(app => cx.Notify());
                }

                sealed class Sidebar : Observing, IRender<Sidebar>
                {
                    readonly Subscription _settings, _theme;
                    public Sidebar(Context<Sidebar> cx) { _settings = cx.ObserveGlobal<Settings>(app => cx.Notify()); _theme = Watch(cx); }

                    public IIntoElement Render(Window w, Context<Sidebar> cx) =>
                        Ui.Div().Id("side").Child(cx.Global<Settings>().Compact ? "S" : "Sidebar").Child(cx.Global<Theme>().Size.ToString())
                            .OnClick((e, win, app) => _ = app.Global<Store>().Count);
                }

                sealed class Plain : IRender<Plain>
                {
                    public IIntoElement Render(Window w, Context<Plain> cx) => Ui.Div().Child(cx.Global<Settings>().Compact ? "S" : "P");
                }
                """));

            t.Test("observing a different global does not count", () => Verify.Diagnostics(Shared + """

                sealed class Sidebar : IRender<Sidebar>
                {
                    readonly Subscription _theme;
                    public Sidebar(Context<Sidebar> cx) { _theme = cx.ObserveGlobal<Theme>(app => cx.Notify()); }
                    public IIntoElement Render(Window w, Context<Sidebar> cx) => Ui.Div().Child(cx.{|GPX7003:Global|}<Settings>().Compact ? "S" : "L");
                }
                """));

            t.Test("an observer in another type that reaches the view's entity silences it; one that only notifies its own view does not", () => Verify.Diagnostics("""
                using Gpx;

                sealed class Settings { public bool Compact; }
                static class Startup { public static void Run(App app) => app.SetGlobal(new Settings()); }

                sealed class Shell : IRender<Shell>
                {
                    readonly Entity<Sidebar> _side = null!;
                    readonly Entity<Footer> _footer = null!;
                    readonly Subscription _a, _b;
                    public Shell(Context<Shell> cx)
                    {
                        _a = cx.ObserveGlobal<Settings>(app => _side.Update(app, (s, c) => c.Notify()));
                        _b = cx.ObserveGlobal<Settings>(app => cx.Notify());
                    }
                    public IIntoElement Render(Window w, Context<Shell> cx) =>
                        Ui.Div().Child(_side.ToAnyView().Cached(new StyleRefinement())).Child(_footer.ToAnyView().Cached(new StyleRefinement()));
                }

                sealed class Sidebar : IRender<Sidebar>
                {
                    public IIntoElement Render(Window w, Context<Sidebar> cx) => Ui.Div().Child(cx.Global<Settings>().Compact ? "S" : "L");
                }

                sealed class Footer : IRender<Footer>
                {
                    public IIntoElement Render(Window w, Context<Footer> cx) => Ui.Div().Child(cx.{|GPX7003:Global|}<Settings>().Compact ? "S" : "L");
                }
                """));

            t.Test("adversarial: the report survives spellings and placements, and an observer in the view or reaching its entity silences it", () => Prop.ForAll(Case, c =>
            {
                var diagnostics = Compiler.Diagnostics(Compiler.Compile(c.Source));
                var other = diagnostics.Where(d => d.Id != "GPX7003").ToList();
                Assert.True(other.Count == 0, "unexpected diagnostics:\n  " + string.Join("\n  ", other.Select(Compiler.Describe)) + "\n" + c.Source);
                Assert.Equal(c.Expected ? 1 : 0, diagnostics.Count(d => d.Id == "GPX7003"), c.Source);
            }, cases: 100));
        });
    }

    sealed record GlobalCase(string Source, bool Expected)
    {
        public override string ToString() => (Expected ? "expected" : "clean") + "\n" + Source;
    }

    static GlobalCase Case(Gen g)
    {
        string cx = g.Pick("cx", "c", "@ctx");
        string read = g.Pick($"{cx}.Global<Settings>().Compact", $"{cx}.TryGlobal<Settings>() is null", $"{cx}.HasGlobal<Settings>()",
            $"((App){cx}).Global<Settings>().Compact", $"{cx}.GlobalOrDefault(() => new Settings()).Compact");
        // Where the read happens: during render (reported) or in a listener (not).
        var (statement, during) = g.Pick(
            ("bool flag = {0};", true),
            ("bool flag = _store.Read({1}, (s, app) => {0});", true),
            ("bool flag = false; if (!w.IsClosed) flag = {0};", true),
            ("bool flag = false; Action later = () => flag = {0};", false),
            ("bool flag = false; w.OnNextFrame((win, app) => flag = {0});", false));
        // The cache site: cached (reported) or plain (not).
        var (cacheSite, cached) = g.Pick(
            ("_side.ToAnyView().Cached(new StyleRefinement())", true),
            ("(_side.ToAnyView()).Cached(new StyleRefinement())", true),
            ("_side.ToAnyView()", false),
            ("_side", false));
        // An observer in the shell: one that reaches the sidebar's entity counts, one that only notifies the shell does not.
        var (shellObserver, shellObserves) = g.Pick(
            ("", false),
            ("readonly Subscription _watch; public Shell(Context<Shell> cx) { _watch = cx.ObserveGlobal<Settings>(app => _side.Update(app, (s, c) => c.Notify())); }", true),
            ("readonly Subscription _watch; public Shell(Context<Shell> cx) { _watch = cx.ObserveGlobal<Settings>(app => cx.Notify()); }", false));
        var (observer, observed) = g.Pick(
            ("", false),
            ("", false),
            ("readonly Subscription _sub; public Sidebar(Context<Sidebar> cx) { _sub = cx.ObserveGlobal<Settings>(app => cx.Notify()); }", true),
            ("readonly Subscription _sub; public Sidebar(Context<Sidebar> cx) { _sub = cx.ObserveGlobal<Theme>(app => cx.Notify()); }", false));
        string source = $$"""
            using Gpx;

            sealed class Settings { public bool Compact; }
            sealed class Theme { public int Size; }
            sealed class Store { public int Count; }
            static class Startup { public static void Run(App app) { app.SetGlobal(new Settings()); app.SetGlobal(new Theme()); app.SetGlobal(new Store()); } }

            sealed class Shell : IRender<Shell>
            {
                readonly Entity<Sidebar> _side = null!;
                {{shellObserver}}
                public IIntoElement Render(Window w, Context<Shell> cx) => Ui.Div().Child({{cacheSite}});
            }

            sealed class Sidebar : IRender<Sidebar>
            {
                readonly Entity<Store> _store = null!;
                {{observer}}
                public IIntoElement Render(Window w, Context<Sidebar> {{cx}})
                {
                    {{string.Format(statement, read, cx)}}
                    return Ui.Div().Child(flag ? "a" : "b");
                }
            }
            """;
        return new GlobalCase(source, during && cached && !observed && !shellObserves);
    }
}
