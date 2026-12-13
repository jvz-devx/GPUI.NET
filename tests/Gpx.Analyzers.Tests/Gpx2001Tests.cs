using System.Collections.Immutable;
using Gpx.Headless;
using Gpx.Testing;

namespace Gpx.Analyzers.Tests;

/// <summary>GPX2001: a listener, update or <c>Context&lt;T&gt;</c> method of a view changes state its Render reads and does not
/// notify. The evidence tests click a real headless window: without a notify the window does not render again.</summary>
public static class Gpx2001Tests
{
    sealed class Counter : IRender<Counter>
    {
        public int Count;
        public int Renders;
        public bool Notify;

        public IIntoElement Render(Window window, Context<Counter> cx)
        {
            Renders++;
            return Ui.Div().Id("counter").SizeFull().OnClick(cx.Listener<ClickEvent>((self, _, _, c) =>
            {
                self.Count++;
                if (self.Notify) c.Notify();
            }));
        }
    }

    public static void Register(TestRegistry t) => t.Group("GPX2001", t =>
    {
        t.Test("evidence: a click listener that changes rendered state without a notify does not render again; with one it does", () =>
        {
            using var test = TestAppContext.New();
            var handle = test.OpenWindow(() => new Counter());
            test.RunUntilParked();
            int before = handle.Read(test.App).Renders;
            test.SimulateClick(new Point(10, 10));
            test.RunUntilParked();
            var view = handle.Read(test.App);
            Assert.Equal(1, view.Count, "the listener ran");
            Assert.Equal(before, view.Renders, "renders after a click without notify");
            test.Update(app => handle.Update(app, (v, _, _) => v.Notify = true));
            test.SimulateClick(new Point(10, 10));
            test.RunUntilParked();
            view = handle.Read(test.App);
            Assert.Equal(2, view.Count, "the listener ran again");
            Assert.True(view.Renders > before, $"renders after a click with notify: {view.Renders}, before {before}");
        });

        t.Test("State.Value writes need no notify and do not cover plain writes", () => Verify.Diagnostics("""
            using Gpx;
            sealed class View : IRender<View>
            {
                readonly State<int> count = new(0);
                int plain;
                public IIntoElement Render(Window window, Context<View> cx) =>
                    Ui.Div().Id("view").Child($"{count.Value} {plain}")
                        .OnClick(cx.Listener<ClickEvent>((self, _, _, _) => self.count.Value++));
                public void Set(Context<View> cx) => count.Value = 3;
                public void Both(Context<View> cx) { {|GPX2001:plain++|}; count.Value++; }
            }
            """));

        t.Test("writes in listeners, Update callbacks, observers and Context<T> methods are reported", () => Verify.Diagnostics("""
            using System.Collections.Generic;
            using Gpx;

            sealed class Other { }
            sealed class View : IRender<View>
            {
                public int Count;
                public string? Title { get; set; }
                readonly List<string> _items = new();
                readonly int[] _cells = new int[4];
                string? _cache;
                public Entity<View>? Peer;
                public Entity<Other>? Source;

                public IIntoElement Render(Window window, Context<View> cx)
                {
                    var label = Title + Label;
                    foreach (var item in _items) label += item;
                    return Ui.Div().Id("view").Child(label + _cells[0] + _cache)
                        .OnClick(cx.Listener<ClickEvent>((self, e, w, c) => {|GPX2001:self.Count++|}))
                        .OnMouseDown(MouseButton.Left, cx.Listener<MouseDownEvent>((self, e, w, c) => { {|GPX2001:Title = "down"|}; }));
                }

                string Label => Count.ToString();

                public void Add(string item, Context<View> cx) { {|GPX2001:_items.Add(item)|}; _items.Clear(); }
                public void Set(int i, Context<View> cx) => {|GPX2001:_cells[i] = 1|};
                public void Reset(Context<View> cx) { {|GPX2001:_cache ??= "x"|}; }
                public void Bump(App app) => Peer!.Update(app, (v, c) => { {|GPX2001:v.Count += 2|}; });
                public void Watch(Context<View> cx) => cx.Observe(Source!, (self, other, c) => {|GPX2001:self.Title = "seen"|});
                void Quiet(Context<View> cx) { {|GPX2001:Count = 9|}; }
                public void Go(Context<View> cx) => Quiet(cx);
            }
            """));

        t.Test("notifies, refreshes, handing on the context, Render, constructors, initializers, self-observers and private methods whose callers notify are not reported", () => Verify.Diagnostics(Source.Gpx + """
            sealed class Other { }
            sealed class View : IRender<View>
            {
                public int Count;
                public int Hidden;
                public int OnlyInListener;
                public Entity<Other>? Other;

                public View(Context<View> cx)
                {
                    Count = 1;
                    cx.ObserveSelf((self, c) => self.Count++);
                    cx.Observe(cx.Entity, (self, me, c) => self.Count++);
                }

                public IIntoElement Render(Window window, Context<View> cx)
                {
                    Count = Count + 0;
                    return Ui.Div().Id("view").Child(Count.ToString())
                        .OnClick(cx.Listener<ClickEvent>((self, e, w, c) => { {|GPX2001:self.Count++|}; if (self.Count > 3) c.Notify(); }))
                        .OnMouseDown(MouseButton.Left, cx.Listener<MouseDownEvent>((self, e, w, c) => { self.Count++; w.Refresh(); }))
                        .OnMouseUp(MouseButton.Left, cx.Listener<MouseUpEvent>((self, e, w, c) => { self.Count++; Changed(c); }))
                        .OnMouseMove(cx.Listener<MouseMoveEvent>((self, e, w, c) => { self.Hidden++; self.OnlyInListener = self.OnlyInListener + 1; }));
                }

                static void Changed(Context<View> c) => c.Notify();
                public void A(Context<View> cx) { Count++; cx.Entity.Notify(cx); }
                public void B(Context<View> cx) { Count++; ((App)cx).Notify(cx.EntityId); }
                public void C(Context<View> cx, Window w) { Count++; w.RequestAnimationFrame(); }
                public void D(Context<View> cx) { Count++; cx.RefreshWindows(); }
                public void E(Context<View> cx) { {|GPX2001:Count++|}; Other!.Update(cx, (o, c) => { }); }
                public void F(App app) { Count++; }
                public void G(Context<View> cx) { void Later() => Count++; Later(); }
                public void H(Context<View> cx) { Count++; cx.Notify(); }
                void Start(Context<View> cx) { Count = 5; }
                public void Go(Context<View> cx) { Start(cx); cx.Notify(); }
                public void Go2(Context<View> cx) => cx.Observe(Other!, (self, o, c) => { self.Start(c); c.Notify(); });
                public static Entity<View> Make(App app) => app.New<View>(c => new View(c) { Count = 3 });
            }
            """));

        t.Test("raw element listeners and deferred callbacks that write through this are reported without a fix, also in generic partial views", () => Verify.NoCodeFix(Source.Gpx + """
            sealed partial class Box<T> : IRender<Box<T>>
            {
                public int Count;
                public bool Open;
                public IIntoElement Render(Window window, Context<Box<T>> cx) =>
                    Ui.Div().Id("view").Child($"{Count} {Open}")
                        .OnClick((e, w, app) => {|GPX2001:Count++|})
                        .OnMouseDown(MouseButton.Left, (e, w, app) => { {|GPX2001:Open = true|}; })
                        .OnMouseUp(MouseButton.Left, (e, w, app) => { Open = false; w.Refresh(); })
                        .OnMouseMove((e, w, app) => { Count = 0; Toggle(w); });
            }

            sealed partial class Box<T>
            {
                static void Toggle(Window w) => w.Refresh();
                public void Later(Context<Box<T>> cx, App app) { app.Defer(a => {|GPX2001:Count = 5|}); cx.Notify(); }
            }
            """));

        t.Test("a listener write in a generic view is reported", () => Verify.Diagnostics(Source.Gpx + """
            sealed class Box<T> : IRender<Box<T>>
            {
                public bool Open;
                public IIntoElement Render(Window window, Context<Box<T>> cx) =>
                    Ui.Div().Id("view").Child(Open.ToString()).OnClick(cx.Listener<ClickEvent>((self, e, w, c) => {|GPX2001:self.Open = !self.Open|}));
            }
            """));

        t.Test("the fix keeps a lone '_' context parameter, which is a real parameter, and notifies through it", () => Verify.CodeFixEdits(Source.View("View", """
            public int Count;
            public IIntoElement Render(Window window, Context<View> cx) => Ui.Div().Id("view").Child(Count.ToString());
            public void Wire(Context<View> cx, Div div) => div.OnClick(cx.Listener<ClickEvent>((self, e, w, _) => {|GPX2001:self.Count++|}));
            """),
            ("self.Count++", "{ self.Count++; _.Notify(); }")));

        t.Test("a notify of another entity does not count, and one diagnostic is reported per body", () => Verify.Diagnostics(Source.Gpx + """
            sealed class Other { }
            sealed class View : IRender<View>
            {
                public int Count, Total;
                public Entity<Other>? Other;
                public IIntoElement Render(Window window, Context<View> cx) => Ui.Div().Id("view").Child($"{Count} {Total}");
                public void Bump(Context<View> cx)
                {
                    {|GPX2001:Count++|};
                    Total++;
                    Other!.Notify(cx);
                }
            }
            """));

        t.Test("adversarial renames: the report survives renamed parameters, types and locals", () => Rename.ForAll(Source.Gpx + """
            sealed class $V$ : IRender<$V$>
            {
                public int $count$;
                public IIntoElement Render(Window $w$, Context<$V$> $cx$) =>
                    Ui.Div().Id("view").Child($count$.ToString()).OnClick($cx$.Listener<ClickEvent>(($self$, $e$, $w2$, $c$) => {|GPX2001:$self$.$count$++|}));
                public void $Bump$(Context<$V$> $c2$) { {|GPX2001:this.$count$ = 2|}; }
            }
            """));

        t.Test("the fix appends a notify on the context, turning an expression body into a block", () => Verify.CodeFixEdits(Source.View("View", """
            public int Count;
            public IIntoElement Render(Window window, Context<View> cx) =>
                Ui.Div().Id("view").Child(Count.ToString()).OnClick(cx.Listener<ClickEvent>((self, e, w, c) => {|GPX2001:self.Count++|}));

            public void Bump(Context<View> cx) => {|GPX2001:Count++|};

            public void Reset(Context<View> self)
            {
                {|GPX2001:Count = 0|};
            }

            public void Twice(Context<View> cx) { {|GPX2001:Count += 2|}; }
            """),
            ("self.Count++", "{ self.Count++; c.Notify(); }"),
            ("=> Count++;", "{ Count++; cx.Notify(); }"),
            ("Count = 0;", "Count = 0;\n        self.Notify();"),
            ("Count += 2;", "Count += 2; cx.Notify();")));

        t.Test("the fix escapes a keyword context name", () => Verify.CodeFixEdits(Source.View("View", """
            public int Count;
            public IIntoElement Render(Window window, Context<View> cx) => Ui.Div().Id("view").Child(Count.ToString());
            public void Twice(Context<View> @event) { {|GPX2001:Count += 2|}; }
            """),
            ("Count += 2;", "Count += 2; @event.Notify();")));

        t.Test("the fix names a discarded context parameter", () => Verify.CodeFixEdits(Source.View("View", """
            public int Count;
            public IIntoElement Render(Window window, Context<View> cx) =>
                Ui.Div().Id("view").Child(Count.ToString()).OnClick(cx.Listener<ClickEvent>((self, _, _, _) => {|GPX2001:self.Count++|}));
            """),
            ("(self, _, _, _) => self.Count++", "(self, _, _, cx2) => { self.Count++; cx2.Notify(); }")));

        t.Test("no fix when the body returns a value, returns early or throws", () => Verify.NoCodeFix(Source.View("View", """
            public int Count;
            public IIntoElement Render(Window window, Context<View> cx) => Ui.Div().Id("view").Child(Count.ToString());
            public int Next(Entity<View> view, App app) => view.Update(app, (v, c) => {|GPX2001:v.Count++|});
            public void Early(Context<View> cx, bool stop) { {|GPX2001:Count++|}; if (stop) return; Count--; }
            public void Fail(Context<View> cx) { {|GPX2001:Count++|}; throw new System.InvalidOperationException(); }
            """)));

        t.Test("Fix All fixes a listener inside a fixed method and its method", () =>
        {
            var (source, _) = Markup.Parse(Source.View("View", """
                public int Count;
                public IIntoElement Render(Window window, Context<View> cx) => Ui.Div().Id("view").Child(Count.ToString());
                public void Wire(Context<View> cx, Div div)
                {
                    Count = 0;
                    div.OnClick(cx.Listener<ClickEvent>((self, e, w, c) => self.Count++));
                }
                """));
            var document = Verify.Document(source);
            var diagnostics = Verify.DocumentDiagnostics(document).Where(d => d.Id == "GPX2001").ToImmutableArray();
            Assert.Equal(2, diagnostics.Length, string.Join("\n", diagnostics.Select(Compiler.Describe)));
            var provider = Compiler.CodeFixes.OfType<global::Gpx.Analyzers.CodeFixes.AppendNotifyCodeFix>().Single();
            var action = Verify.Actions(document, diagnostics[0]).Single();
            var changed = DocumentFixAll.Apply(document, provider, diagnostics, action.EquivalenceKey, ["GPX2001"]);
            string text = changed.GetTextAsync().GetAwaiter().GetResult().ToString();
            Assert.True(text.Contains("{ self.Count++; c.Notify(); }", StringComparison.Ordinal), text);
            Assert.True(text.Contains("cx.Notify();\n", StringComparison.Ordinal) || text.Contains("cx.Notify();\r\n", StringComparison.Ordinal), text);
            var after = Verify.DocumentDiagnostics(changed);
            Assert.Equal(0, after.Length, string.Join("\n", after.Select(Compiler.Describe)) + "\n" + text);
        });

        t.Test("paths: early exits, split notifications, finally and helper chains", () => Verify.Diagnostics(Source.Gpx + """
            sealed class View : IRender<View>, IEventEmitter<int>
            {
                int Count;
                public IIntoElement Render(Window window, Context<View> cx) => Ui.Div().Child(Label());
                string Label() => Format();
                string Format() => Count.ToString();
                void Changed(Context<View> c) => Send(c);
                static void Send(Context<View> c) => c.Notify();
                void Maybe(bool ok, Context<View> c) { if (ok) Changed(c); }
                public void Bad(bool ok, Context<View> c) { {|GPX2001:Count++|}; if (!ok) return; Changed(c); }
                public void AlsoBad(bool ok, Context<View> c) { {|GPX2001:Count++|}; Maybe(ok, c); }
                public void Event(Context<View> c) { {|GPX2001:Count++|}; c.Emit(Count); }
                public void Good(bool ok, Window w, Context<View> c)
                {
                    if (!ok) return;
                    Count++;
                    if (Count > 0) { c.Emit(Count); Changed(c); } else w.Refresh();
                }
                public void Always(Context<View> c) { try { Count++; } finally { c.Notify(); } }
                public void Local(Context<View> c) { void Refresh() => c.Notify(); Count++; Refresh(); }
                public void Peer(Context<View> c, Context<View> peer) { {|GPX2001:Count++|}; peer.Notify(); }
                public void Split(bool ok, Context<View> c)
                {
                    if (ok) { Count++; c.Notify(); }
                    else {|GPX2001:Count--|};
                }
            }
            """));

        t.Test("paths: Listener and Spawn TryUpdate callbacks use their own context", () => Verify.Diagnostics("""
            using Gpx;
            using System.Threading.Tasks;
            sealed class View : IRender<View>
            {
                int Count;
                public IIntoElement Render(Window w, Context<View> cx) =>
                    Ui.Div().Id("n").Child(Count.ToString()).OnClick(cx.Listener<ClickEvent>((v, e, win, c) =>
                    {
                        {|GPX2001:v.Count++|};
                        if (v.Count > 3) c.Notify();
                    }));
                public void Later(Context<View> cx) => cx.Spawn(async (weak, app) =>
                {
                    await Task.Yield();
                    weak.TryUpdate(app, (v, inner) => { {|GPX2001:v.Count++|}; if (v.Count > 3) inner.Notify(); });
                    weak.TryUpdate(app, (v, inner) => { if (v.Count > 3) { v.Count++; inner.Notify(); } });
                });
            }
            """));

        t.Test("paths: tracked model reads cover methods and Update, with fixes", () => Verify.CodeFixEdits(Source.Gpx + """
            sealed class Store
            {
                public int Value { get; set; }
                public int Other, Hidden;
                public Store(Context<Store> c) { Value = 0; }
                public void Bump(Context<Store> state) => {|GPX2001:Value++|};
                public void Ignore(Context<Store> c) => Hidden++;
            }
            sealed class View : IRender<View>
            {
                readonly Entity<Store> store = null!;
                public IIntoElement Render(Window w, Context<View> cx) => Ui.Div().Child(Label(cx));
                string Label(App app)
                {
                    store.Update(app, (s, _) => s.Other++);
                    var model = store.Read(app);
                    return model.Value.ToString() + store.Read(app, (s, a) => s.Other);
                }
                public void Change(App app) => store.Update(app, (s, inner) => { {|GPX2001:s.Other = 2|}; });
            }
            """, ("=> Value++;", "{ Value++; state.Notify(); }"), ("s.Other = 2;", "s.Other = 2; inner.Notify();")));

        // Break-it: five misuse variants. Marked ones are caught; the others are documented gaps (docs/ANALYZERS.md#gpx2001).
        t.Test("break-it: Spawn then TryUpdate and Subscribe handlers are caught; aliases, other types and object methods are gaps", () => Verify.Diagnostics("""
            using System.Threading.Tasks;
            using Gpx;

            sealed record Ping;
            sealed class Source : IEventEmitter<Ping> { }
            sealed class Model { public int Value; public void Set(int v) => Value = v; }
            sealed class View : IRender<View>
            {
                public int Count;
                public readonly Model Model = new();
                public IIntoElement Render(Window window, Context<View> cx) => Ui.Div().Id("view").Child($"{Count} {Model.Value}");

                public void Later(Context<View> cx) => cx.Spawn(async (weak, app) =>
                {
                    await Task.Yield();
                    weak.TryUpdate(app, (v, c) => {|GPX2001:v.Count++|});
                });
                public void Wire(Context<View> cx, Entity<Source> source) => cx.Subscribe<Source, Ping>(source, (self, s, e, c) => {|GPX2001:self.Count = 0|});
                public void Alias(Context<View> cx) { var me = this; me.Count++; }
                public void Through(Context<View> cx) { Model.Set(1); }
            }

            static class Elsewhere
            {
                public static void Bump(Entity<View> view, App app) => view.Update(app, (v, c) => v.Count++);
            }
            """));
    });
}
