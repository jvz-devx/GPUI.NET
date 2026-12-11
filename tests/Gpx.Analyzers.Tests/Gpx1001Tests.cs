using Gpx.Testing;

namespace Gpx.Analyzers.Tests;

/// <summary>GPX1001: an entity read or updated inside a callback that already leases it. Each lease context in the "runs and throws"
/// group is executed on a headless app to show the flagged code throws EntityAlreadyBorrowedException every time.</summary>
public static class Gpx1001Tests
{
    const string Counter = """
        sealed class Counter { public int Count; }
        """;

    public static void Register(TestRegistry t) => t.Group("GPX1001", t =>
    {
        t.Group("runs and throws", t =>
        {
            t.Test("Read of the view inside its own Render", () => BorrowEvidence.Throws("""
                using Gpx;
                using Gpx.Headless;

                sealed class Panel : IRender<Panel>
                {
                    public int Count;
                    public IIntoElement Render(Window window, Context<Panel> cx) => Ui.Div().Child(Ui.Text({|GPX1001:cx.Entity.Read|}(cx).Count.ToString()));
                }

                public static class Probe
                {
                    public static void Run()
                    {
                        using var app = TestAppContext.New();
                        app.OpenWindow(() => new Panel());
                        app.Draw();
                    }
                }
                """, "EntityAlreadyBorrowedException"));

            t.Test("nested Update of the same handle", () => BorrowEvidence.Throws("""
                using Gpx;
                using Gpx.Headless;

                sealed class Counter { public int Count; }

                public static class Probe
                {
                    public static void Run()
                    {
                        using var app = TestAppContext.New();
                        var counter = app.New(() => new Counter());
                        app.Update(cx => counter.Update(cx, (s, c) => { {|GPX1001:counter.Update|}(c, (s2, c2) => s2.Count++); }));
                    }
                }
                """, "EntityAlreadyBorrowedException"));

            t.Test("Read of the observer's own entity inside Observe", () => BorrowEvidence.Throws("""
                using Gpx;
                using Gpx.Headless;

                sealed class Counter { public int Count; }
                sealed class Store { public int Total; }

                public static class Probe
                {
                    public static void Run()
                    {
                        using var app = TestAppContext.New();
                        var store = app.New(() => new Store());
                        var counter = app.New<Counter>(cx => { cx.Observe(store, (self, _, c) => self.Count = {|GPX1001:c.Entity.Read|}(c).Count + 1).Detach(); return new Counter(); });
                        app.Update(cx => store.Update(cx, (s, c) => c.Notify()));
                    }
                }
                """, "EntityAlreadyBorrowedException"));

            t.Test("a listener updating the entity it was registered on", () => BorrowEvidence.Throws("""
                using Gpx;
                using Gpx.Headless;

                sealed class Counter { public int Count; }

                public static class Probe
                {
                    public static void Run()
                    {
                        using var app = TestAppContext.New();
                        var window = app.AddEmptyWindow().Window;
                        Action<int, Window, App>? listener = null;
                        var counter = app.New(() => new Counter());
                        app.Update(cx => counter.Update(cx, (s, c) => listener = c.Listener<int>((self, e, w, lc) => {|GPX1001:c.Entity.Update|}(lc, (s2, _) => s2.Count = e))));
                        app.Update(cx => listener!(1, window, cx));
                    }
                }
                """, "EntityAlreadyBorrowedException"));

            t.Test("an outer lease still holds inside a nested Update of another entity", () => BorrowEvidence.Throws("""
                using Gpx;
                using Gpx.Headless;

                sealed class Counter { public int Count; }

                public static class Probe
                {
                    public static void Run()
                    {
                        using var app = TestAppContext.New();
                        var a = app.New(() => new Counter());
                        var b = app.New(() => new Counter());
                        app.Update(cx => a.Update(cx, (s, c) => b.Update(c, (s2, c2) => s2.Count = {|GPX1001:a.Read|}(c2).Count)));
                    }
                }
                """, "EntityAlreadyBorrowedException"));

            t.Test("the New builder reads the entity it is building", () => BorrowEvidence.Throws("""
                using Gpx;
                using Gpx.Headless;

                sealed class Counter { public int Count; }

                public static class Probe
                {
                    public static void Run()
                    {
                        using var app = TestAppContext.New();
                        app.New<Counter>(c => new Counter { Count = {|GPX1001:c.Entity.Read|}(c).Count });
                    }
                }
                """, "EntityAlreadyBorrowedException"));

            t.Test("TryUpdate through the context's weak handle inside Update", () => BorrowEvidence.Throws("""
                using Gpx;
                using Gpx.Headless;

                sealed class Counter { public int Count; }

                public static class Probe
                {
                    public static void Run()
                    {
                        using var app = TestAppContext.New();
                        var counter = app.New(() => new Counter());
                        app.Update(cx => counter.Update(cx, (s, c) => {|GPX1001:c.WeakEntity.TryUpdate|}(c, (s2, _) => s2.Count++)));
                    }
                }
                """, "EntityAlreadyBorrowedException"));

            t.Test("a window handle read inside its own Update", () => BorrowEvidence.Throws("""
                using Gpx;
                using Gpx.Headless;

                sealed class Panel : IRender<Panel>
                {
                    public int Count;
                    public IIntoElement Render(Window window, Context<Panel> cx) => Ui.Div();
                }

                public static class Probe
                {
                    public static void Run()
                    {
                        using var app = TestAppContext.New();
                        var handle = app.OpenWindow(() => new Panel());
                        app.Update(cx => handle.Update(cx, (view, w, c) => view.Count = {|GPX1001:handle.Read|}(c).Count));
                    }
                }
                """, "EntityAlreadyBorrowedException"));

            t.Test("a local function called directly from Render", () => BorrowEvidence.Throws("""
                using Gpx;
                using Gpx.Headless;

                sealed class Panel : IRender<Panel>
                {
                    public int Count;
                    public IIntoElement Render(Window window, Context<Panel> cx)
                    {
                        var self = cx.Entity;
                        int Current() => {|GPX1001:self.Read|}(cx).Count;
                        return Ui.Div().Child(Ui.Text(Current().ToString()));
                    }
                }

                public static class Probe
                {
                    public static void Run()
                    {
                        using var app = TestAppContext.New();
                        app.OpenWindow(() => new Panel());
                        app.Draw();
                    }
                }
                """, "EntityAlreadyBorrowedException"));

            t.Test("Read of the view inside a When callback in its Render", () => BorrowEvidence.Throws("""
                using Gpx;
                using Gpx.Headless;

                sealed class Panel : IRender<Panel>
                {
                    public int Count;
                    public IIntoElement Render(Window window, Context<Panel> cx) =>
                        Ui.Div().When(true, d => d.Child(Ui.Text({|GPX1001:cx.Entity.Read|}(cx).Count.ToString())));
                }

                public static class Probe
                {
                    public static void Run()
                    {
                        using var app = TestAppContext.New();
                        app.OpenWindow(() => new Panel());
                        app.Draw();
                    }
                }
                """, "EntityAlreadyBorrowedException"));

            t.Test("an OpenWindow builder inside an Update of the entity it reads", () => BorrowEvidence.Throws("""
                using Gpx;
                using Gpx.Headless;

                sealed class Counter { public int Count; }
                sealed class View : IRender<View> { public IIntoElement Render(Window window, Context<View> cx) => Ui.Div(); }

                public static class Probe
                {
                    public static void Run()
                    {
                        using var app = TestAppContext.New();
                        var counter = app.New(() => new Counter());
                        app.Update(cx => counter.Update(cx, (s, c) => c.OpenWindow(new WindowOptions(), (w, a) =>
                        {
                            _ = {|GPX1001:counter.Read|}(a);
                            return a.New(() => new View());
                        })));
                    }
                }
                """, "EntityAlreadyBorrowedException"));

            // R13 review 5, minor 6: a view that keeps cx.Entity in a readonly field and reads it in Render went unreported.
            t.Test("Read of the view's own handle kept in a field inside its Render", () => BorrowEvidence.Throws("""
                using Gpx;
                using Gpx.Headless;

                sealed class Panel : IRender<Panel>
                {
                    readonly Entity<Panel> _self;
                    public int Count;
                    public Panel(Context<Panel> cx) => _self = cx.Entity;
                    public IIntoElement Render(Window window, Context<Panel> cx) => Ui.Text({|GPX1001:_self.Read|}(cx).Count.ToString());
                }

                public static class Probe
                {
                    public static void Run()
                    {
                        using var app = TestAppContext.New();
                        app.OpenWindow((w, a) => a.New<Panel>(c => new Panel(c)));
                        app.Draw();
                    }
                }
                """, "EntityAlreadyBorrowedException"));

            t.Test("an is-var alias of the leased handle inside Update", () => BorrowEvidence.Throws("""
                using Gpx;
                using Gpx.Headless;

                sealed class Counter { public int Count; }

                public static class Probe
                {
                    public static void Run()
                    {
                        using var app = TestAppContext.New();
                        var counter = app.New(() => new Counter());
                        app.Update(cx => counter.Update(cx, (s, c) => { if (counter is var e) {|GPX1001:e.Update|}(c, (s2, _) => s2.Count++); }));
                    }
                }
                """, "EntityAlreadyBorrowedException"));
        });

        t.Group("reported", t =>
        {
            t.Test("an alias of cx.Entity, a field handle and a this-property all count as the leased entity", () => Verify.Diagnostics("""
                using Gpx;

                sealed class Panel : IRender<Panel>
                {
                    Entity<Counter> _counter = null!;
                    Entity<Counter> Shared { get; set; } = null!;
                    public int Count;

                    public IIntoElement Render(Window window, Context<Panel> cx)
                    {
                        var self = cx.Entity;
                        var weak = self.Downgrade();
                        _ = {|GPX1001:self.Read|}(cx);
                        {|GPX1001:weak.Read|}(cx, (p, _) => p.Count);
                        _counter.Update(cx, (s, c) => { s.Count = {|GPX1001:_counter.Read|}(c).Count; });
                        Shared.Update(cx, (s, c) => {|GPX1001:Shared.Update|}(c, (s2, c2) => s2.Count++));
                        return Ui.Div();
                    }
                }
                """ + "\n" + Counter));

            t.Test("pattern and deconstruction aliases and the view's own handle in a field, also in a listener", () => Verify.Diagnostics("""
                using Gpx;

                sealed class Panel : IRender<Panel>
                {
                    readonly Entity<Panel> _self;
                    readonly WeakEntity<Panel> _weak;
                    public int Count;

                    public Panel(Context<Panel> cx)
                    {
                        _self = cx.Entity;
                        this._weak = cx.Entity.Downgrade();
                    }

                    public IIntoElement Render(Window window, Context<Panel> cx)
                    {
                        _ = {|GPX1001:_self.Read|}(cx);
                        {|GPX1001:_weak.Read|}(cx, (p, _) => p.Count);
                        return Ui.Div().Id("p").OnClick(cx.Listener<ClickEvent>((self, e, w, c) => {|GPX1001:_self.Update|}(c, (s, _) => s.Count++)));
                    }
                }

                sealed class Primary(Context<Primary> cx) : IRender<Primary>
                {
                    readonly WeakEntity<Primary> _self = cx.WeakEntity;
                    public int Count;
                    public IIntoElement Render(Window window, Context<Primary> c) => Ui.Text({|GPX1001:_self.Read|}(c, (p, _) => p.Count).ToString());
                }

                static class Probe
                {
                    public static void Run(Entity<Counter> counter, App app)
                    {
                        counter.Update(app, (s, c) => { if (counter is var e) _ = {|GPX1001:e.Read|}(c); });
                        counter.Update(app, (s, c) => { if (c.Entity is Entity<Counter> e) _ = {|GPX1001:e.Read|}(c); });
                        counter.Update(app, (s, c) => { var (e, n) = (counter, 1); _ = {|GPX1001:e.Read|}(c).Count + n; });
                        counter.Update(app, (s, c) => { (var e, int n) = (c.Entity, 2); _ = {|GPX1001:e.Read|}(c).Count + n; });
                    }
                }
                """ + "\n" + Counter));

            t.Test("casts, conditional access, explicit types and the Update<R> overload", () => Verify.Diagnostics("""
                using Gpx;
                using CounterHandle = Gpx.Entity<Counter>;

                static class Probe
                {
                    public static void Run(CounterHandle counter, App app)
                    {
                        counter.Update(app, (Action<Counter, Context<Counter>>)((s, c) => { Counter state = {|GPX1001:counter.Read|}(c); }));
                        counter.Update(app, (Counter s, Context<Counter> c) => c.Entity?{|GPX1001:.Read|}(c));
                        int n = counter.Update(app, (s, c) => {|GPX1001:c.Entity.Update|}(c, (s2, c2) => s2.Count));
                        counter.Update(app, delegate (Counter s, Context<Counter> c) { {|GPX1001:c.Entity.Read|}(c); });
                        counter.Update(app, (s, c) => { var inner = () => 1; {|GPX1001:counter.Read|}(c); });
                    }
                }
                """ + "\n" + Counter));

            t.Test("subscriptions, ObserveSelf, DeferIn and window observers lease the context they are registered on", () => Verify.Diagnostics("""
                using Gpx;

                sealed class Clicked { }
                sealed class Emitter : IEventEmitter<Clicked> { }

                static class Probe
                {
                    public static void Run(Entity<Counter> counter, Entity<Emitter> emitter, Window window, App app)
                    {
                        counter.Update(app, (s, cx) =>
                        {
                            cx.Subscribe<Emitter, Clicked>(emitter, (self, _, e, c) => {|GPX1001:cx.Entity.Read|}(c)).Detach();
                            cx.ObserveSelf((self, c) => {|GPX1001:counter.Read|}(c)).Detach();
                            cx.DeferIn(window, (self, w, c) => {|GPX1001:c.Entity.Update|}(c, (s2, _) => s2.Count++));
                            cx.ObserveWindowBounds(window, (self, w, c) => {|GPX1001:cx.WeakEntity.Update|}(c, (s2, _) => { })).Detach();
                        });
                    }
                }
                """ + "\n" + Counter));

            t.Test("Window.ListenerFor leases its entity argument", () => Verify.Diagnostics("""
                using Gpx;

                static class Probe
                {
                    public static Div Run(Entity<Counter> counter, Window window) =>
                        Ui.Div().OnClick(window.ListenerFor<Counter, ClickEvent>(counter, (s, e, w, c) => {|GPX1001:counter.Update|}(c, (s2, _) => s2.Count++)));
                }
                """ + "\n" + Counter));

            t.Test("an inline unleased callback keeps the outer lease: Read projections, UpdateGlobal and element state", () => Verify.Diagnostics("""
                using Gpx;

                sealed class Settings { public int Size; }
                static class Startup { public static void Run(App app) => app.SetGlobal(new Settings()); }

                static class Probe
                {
                    public static void Run(Entity<Counter> counter, Entity<Counter> other, App app)
                    {
                        counter.Update(app, (s, c) =>
                        {
                            _ = other.Read(c, (o, a) => {|GPX1001:counter.Read|}(a).Count);
                            c.UpdateGlobal<Settings>((g, a) => {|GPX1001:counter.Update|}(a, (s2, _) => s2.Count = g.Size));
                        });
                    }
                }
                """ + "\n" + Counter));

            t.Test("the headless hosts: TestAppContext.Read and VisualTestContext.Update of a leased entity", () => BorrowEvidence.Diagnostics("""
                using Gpx;
                using Gpx.Headless;

                static class Probe
                {
                    public static void Run(TestAppContext host, VisualTestContext window, Entity<Counter> counter)
                    {
                        host.Update(app => counter.Update(app, (s, c) => { _ = {|GPX1001:host.Read|}(counter); }));
                        window.Update(counter, (s, c) => {|GPX1001:window.Update|}(counter, (s2, c2) => s2.Count));
                    }
                }
                """ + "\n" + Counter));
        });

        t.Group("not reported", t =>
        {
            t.Test("CanvasView and TextInput: an alias of cx.Entity used in deferred click handlers and a local function they call", () => Verify.Diagnostics("""
                using Gpx;

                sealed class CanvasView : IRender<CanvasView>
                {
                    public int Hover;
                    public IIntoElement Render(Window window, Context<CanvasView> cx)
                    {
                        var self = cx.Entity;
                        void Do(App app, Action<CanvasView> f) => self.Update(app, (v, c) => { f(v); c.Notify(); });
                        return Ui.Div().Id("canvas")
                            .OnClick((e, w, app) => Do(app, v => v.Hover = 1))
                            .OnMouseMove((e, w, app) => self.Update(app, (v, c) => v.Hover = 2))
                            .OnMouseDown(MouseButton.Left, (e, w, app) => cx.Entity.Update(app, (v, c) => v.Hover = 3));
                    }
                }
                """));

            t.Test("Spawn, Defer, OnRelease and ObserveRelease bodies do not run under the lease", () => Verify.Diagnostics("""
                using Gpx;

                static class Probe
                {
                    public static void Run(Entity<Counter> counter, Entity<Counter> other, App app)
                    {
                        counter.Update(app, (s, cx) =>
                        {
                            cx.Spawn(async (weak, a) => { await Task.Yield(); weak.Update(a, (s2, _) => s2.Count++); counter.Read(a); });
                            cx.Defer(a => counter.Update(a, (s2, _) => s2.Count++));
                            cx.OnRelease((state, a) => _ = state.Count);
                            cx.ObserveRelease(other, (self, gone, a) => _ = cx.Entity.IsReleased).Detach();
                            cx.Notify();
                            counter.Notify(cx);
                            _ = counter.Downgrade().Upgrade()?.Id;
                        });
                    }
                }
                """ + "\n" + Counter));

            t.Test("other entities of the same type, reassigned handles and reads outside any lease", () => Verify.Diagnostics("""
                using Gpx;

                static class Probe
                {
                    public static void Run(Entity<Counter> counter, Entity<Counter> other, App app)
                    {
                        counter.Update(app, (s, c) => other.Update(c, (o, oc) => o.Count = s.Count));
                        var handle = counter;
                        handle.Update(app, (s, c) => { handle = other; _ = handle.Read(c); });
                        _ = counter.Read(app).Count;
                        counter.Update(app, (s, c) => s.Count++);
                        other.Update(app, (s, c) => _ = counter.Read(c));
                    }
                }
                """ + "\n" + Counter));

            t.Test("not the view's own handle: a field set from elsewhere, a mutable field, another view type; and aliases written again", () => Verify.Diagnostics("""
                using Gpx;

                sealed class Panel : IRender<Panel>
                {
                    readonly Entity<Panel> _parent;
                    readonly Entity<Panel> _mixed;
                    Entity<Panel> _mutable;
                    public int Count;

                    public Panel(Context<Panel> cx, Entity<Panel> parent)
                    {
                        _parent = parent;
                        _mixed = cx.Entity;
                        _mutable = cx.Entity;
                    }

                    public Panel(Entity<Panel> other)
                    {
                        _parent = other;
                        _mixed = other;
                        _mutable = other;
                    }

                    public IIntoElement Render(Window window, Context<Panel> cx)
                    {
                        _ = _parent.Read(cx);
                        _ = _mixed.Read(cx);
                        _ = _mutable.Read(cx);
                        return Ui.Div();
                    }
                }

                sealed class Child : IRender<Child>
                {
                    readonly Entity<Panel> _panel;
                    public Child(Context<Panel> cx) => _panel = cx.Entity;
                    public IIntoElement Render(Window window, Context<Child> cx) => Ui.Text(_panel.Read(cx).Count.ToString());
                }

                static class Probe
                {
                    static (Entity<Counter>, int) Pair(Entity<Counter> e) => (e, 1);

                    public static void Run(Entity<Counter> counter, Entity<Counter> other, App app)
                    {
                        counter.Update(app, (s, c) => { if (counter is var e) { e = other; _ = e.Read(c); } });
                        counter.Update(app, (s, c) => { var (e, n) = Pair(counter); _ = e.Read(c).Count + n; });
                        counter.Update(app, (s, c) => { var (e, n) = (other, 1); _ = e.Read(c).Count + n; });
                        counter.Update(app, (s, c) => { var (e, n) = (counter, 1); e = other; _ = e.Read(c).Count + n; });
                    }
                }
                """ + "\n" + Counter));

            t.Test("blind spots stay silent: helpers taking a context, LINQ lambdas and delegates stored first", () => Verify.Diagnostics("""
                using Gpx;

                static class Probe
                {
                    static void Bump(Context<Counter> cx) => cx.Entity.Update(cx, (s, c) => s.Count++);

                    public static void Run(Entity<Counter> counter, App app, int[] items)
                    {
                        counter.Update(app, (s, c) =>
                        {
                            Bump(c);
                            _ = items.Select(i => counter.Read(c).Count + i).ToList();
                            Action<Counter, Context<Counter>> stored = (s2, c2) => s2.Count++;
                        });
                    }
                }
                """ + "\n" + Counter));

            t.Test("an IRenderOnce Render and a non-Gpx method with a Context parameter hold no lease", () => Verify.Diagnostics("""
                using Gpx;

                sealed class Badge(Entity<Counter> counter) : IRenderOnce
                {
                    public IIntoElement Render(Window window, App cx) => Ui.Text(counter.Read(cx).Count.ToString());
                }

                interface IMine<T> where T : class { void Handle(Context<T> cx); }

                sealed class Mine : IMine<Counter>
                {
                    public void Handle(Context<Counter> cx) => _ = cx.Entity.Read(cx);
                }
                """ + "\n" + Counter));
        });

        t.Group("code fix", t =>
        {
            t.Test("Read in Render becomes this", () => Verify.CodeFix("""
                using Gpx;

                sealed class Panel : IRender<Panel>
                {
                    public int Count;
                    public IIntoElement Render(Window window, Context<Panel> cx) => Ui.Text({|GPX1001:cx.Entity.Read|}(cx).Count.ToString());
                }
                """, """
                using Gpx;

                sealed class Panel : IRender<Panel>
                {
                    public int Count;
                    public IIntoElement Render(Window window, Context<Panel> cx) => Ui.Text(this.Count.ToString());
                }
                """));

            t.Test("Read of the leased entity becomes the state parameter, also for an outer lease", () => Verify.CodeFix("""
                using Gpx;

                static class Probe
                {
                    public static void Run(Entity<Counter> a, Entity<Counter> b, App app)
                    {
                        a.Update(app, (s, c) => b.Update(c, (s2, c2) => s2.Count = {|GPX1001:a.Read|}(c2).Count));
                        a.Update(app, (s, c) => { int n = {|GPX1001:c.Entity.Read|}(c).Count; });
                    }
                }
                """ + "\n" + Counter, """
                using Gpx;

                static class Probe
                {
                    public static void Run(Entity<Counter> a, Entity<Counter> b, App app)
                    {
                        a.Update(app, (s, c) => b.Update(c, (s2, c2) => s2.Count = s.Count));
                        a.Update(app, (s, c) => { int n = s.Count; });
                    }
                }
                """ + "\n" + Counter));

            t.Test("a nested Update statement is inlined with the outer state and context", () => Verify.CodeFix("""
                using Gpx;

                static class Probe
                {
                    public static void Run(Entity<Counter> counter, App app)
                    {
                        counter.Update(app, (s, c) =>
                        {
                            s.Count = 1;
                            {|GPX1001:counter.Update|}(c, (s2, c2) =>
                            {
                                s2.Count++;
                                c2.Notify();
                            });
                        });
                        counter.Update(app, (s, c) => { {|GPX1001:c.WeakEntity.TryUpdate|}(c, (inner, _) => inner.Count--); });
                        counter.Update(app, (s, c) => {|GPX1001:counter.Update|}(c, (s2, c2) => s2.Count++));
                    }
                }
                """ + "\n" + Counter, """
                using Gpx;

                static class Probe
                {
                    public static void Run(Entity<Counter> counter, App app)
                    {
                        counter.Update(app, (s, c) =>
                        {
                            s.Count = 1;
                            s.Count++;
                            c.Notify();
                        });
                        counter.Update(app, (s, c) => { s.Count--; });
                        counter.Update(app, (s, c) => s.Count++);
                    }
                }
                """ + "\n" + Counter));

            t.Test("no fix: a discarded state, a Read projection, a returning block and a used result", () => Verify.NoCodeFix("""
                using Gpx;

                static class Probe
                {
                    public static void Run(Entity<Counter> counter, App app)
                    {
                        counter.Update(app, (_, c) => _ = {|GPX1001:counter.Read|}(c));
                        counter.Update(app, (s, c) => _ = {|GPX1001:counter.Read|}(c, (x, a) => x.Count));
                        int n = counter.Update(app, (s, c) => {|GPX1001:counter.Update|}(c, (s2, c2) => { return s2.Count; }));
                        bool ok = counter.Update(app, (s, c) => {|GPX1001:c.WeakEntity.TryUpdate|}(c, (s2, _) => s2.Count++));
                    }
                }
                """ + "\n" + Counter));

            // R13 review 5, finding 4: inlining kept the inner block, but a nested block may not reuse a name of the code around it, so the
            // fixed code failed with CS0136.
            t.Test("no fix when an inlined body would redeclare a name of the code around it", () => Verify.NoCodeFix("""
                using Gpx;

                static class Probe
                {
                    static bool Parse(string text, out int value) { value = text.Length; return true; }

                    public static void Run(Entity<Counter> counter, App app)
                    {
                        counter.Update(app, (s, c) =>
                        {
                            int x = 1;
                            {|GPX1001:counter.Update|}(c, (s2, c2) => { int x = 2; s2.Count += x; });
                            s.Count += x;
                        });
                        counter.Update(app, (s, c) =>
                        {
                            {|GPX1001:counter.Update|}(c, (s2, c2) => { if (s2.Count > 0) { int later = 2; s2.Count += later; } });
                            int later = 3;
                            s.Count += later;
                        });
                        counter.Update(app, (s, c) => {|GPX1001:counter.Update|}(c, (s2, c2) => Parse("app", out var app) && app > s2.Count));
                    }
                }
                """ + "\n" + Counter));

            t.Test("an inlined body that declares names nothing else uses keeps its block and compiles", () => Verify.CodeFix("""
                using Gpx;

                static class Probe
                {
                    public static void Run(Entity<Counter> counter, App app)
                    {
                        counter.Update(app, (s, c) =>
                        {
                            int x = 1;
                            {|GPX1001:counter.Update|}(c, (s2, c2) => { int y = 2; s2.Count += y; });
                            s.Count += x;
                        });
                    }
                }
                """ + "\n" + Counter, """
                using Gpx;

                static class Probe
                {
                    public static void Run(Entity<Counter> counter, App app)
                    {
                        counter.Update(app, (s, c) =>
                        {
                            int x = 1;
                            { int y = 2; s.Count += y; }
                            s.Count += x;
                        });
                    }
                }
                """ + "\n" + Counter));

            t.Test("no fix when the outer state name is shadowed at the use", () => Verify.NoCodeFix("""
                using Gpx;

                static class Probe
                {
                    public static void Run(Entity<Counter> counter, Entity<Counter> other, App app)
                    {
                        counter.Update(app, (s, c) => other.Update(c, (o, oc) => {|GPX1001:other.Read|}(oc, (s, a) => {|GPX1001:counter.Read|}(a).Count)));
                    }
                }
                """ + "\n" + Counter));
        });
    });
}
