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

        t.Test("notifies, refreshes, handing on the context, Render, constructors, initializers, self-observers and private methods whose callers notify are not reported", () => Verify.Diagnostics("""
            using Gpx;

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
                        .OnClick(cx.Listener<ClickEvent>((self, e, w, c) => { self.Count++; if (self.Count > 3) c.Notify(); }))
                        .OnMouseDown(MouseButton.Left, cx.Listener<MouseDownEvent>((self, e, w, c) => { self.Count++; w.Refresh(); }))
                        .OnMouseUp(MouseButton.Left, cx.Listener<MouseUpEvent>((self, e, w, c) => { self.Count++; Changed(c); }))
                        .OnMouseMove(cx.Listener<MouseMoveEvent>((self, e, w, c) => { self.Hidden++; self.OnlyInListener = self.OnlyInListener + 1; }));
                }

                static void Changed(Context<View> c) => c.Notify();
                public void A(Context<View> cx) { Count++; cx.Entity.Notify(cx); }
                public void B(Context<View> cx) { Count++; ((App)cx).Notify(cx.EntityId); }
                public void C(Context<View> cx, Window w) { Count++; w.RequestAnimationFrame(); }
                public void D(Context<View> cx) { Count++; cx.RefreshWindows(); }
                public void E(Context<View> cx) { Count++; Other!.Update(cx, (o, c) => { }); }
                public void F(App app) { Count++; }
                public void G(Context<View> cx) { void Later() => Count++; Later(); }
                public void H(Context<View> cx) { Count++; cx.Notify(); }
                void Start(Context<View> cx) { Count = 5; }
                public void Go(Context<View> cx) { Start(cx); cx.Notify(); }
                public void Go2(Context<View> cx) => cx.Observe(Other!, (self, o, c) => { self.Start(c); c.Notify(); });
                public static Entity<View> Make(App app) => app.New<View>(c => new View(c) { Count = 3 });
            }
            """));

        t.Test("raw element listeners and deferred callbacks that write through this are reported without a fix, also in generic partial views", () => Verify.NoCodeFix("""
            using Gpx;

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

        t.Test("a listener write in a generic view is reported", () => Verify.Diagnostics("""
            using Gpx;

            sealed class Box<T> : IRender<Box<T>>
            {
                public bool Open;
                public IIntoElement Render(Window window, Context<Box<T>> cx) =>
                    Ui.Div().Id("view").Child(Open.ToString()).OnClick(cx.Listener<ClickEvent>((self, e, w, c) => {|GPX2001:self.Open = !self.Open|}));
            }
            """));

        t.Test("the fix keeps a lone '_' context parameter, which is a real parameter, and notifies through it", () => Verify.CodeFix("""
            using Gpx;

            sealed class View : IRender<View>
            {
                public int Count;
                public IIntoElement Render(Window window, Context<View> cx) => Ui.Div().Id("view").Child(Count.ToString());
                public void Wire(Context<View> cx, Div div) => div.OnClick(cx.Listener<ClickEvent>((self, e, w, _) => {|GPX2001:self.Count++|}));
            }
            """, """
            using Gpx;

            sealed class View : IRender<View>
            {
                public int Count;
                public IIntoElement Render(Window window, Context<View> cx) => Ui.Div().Id("view").Child(Count.ToString());
                public void Wire(Context<View> cx, Div div) => div.OnClick(cx.Listener<ClickEvent>((self, e, w, _) => { self.Count++; _.Notify(); }));
            }
            """));

        t.Test("a notify of another entity does not count, and one diagnostic is reported per body", () => Verify.Diagnostics("""
            using Gpx;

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

        t.Test("adversarial renames: the report survives renamed parameters, types and locals", () => Rename.ForAll("""
            using Gpx;

            sealed class $V$ : IRender<$V$>
            {
                public int $count$;
                public IIntoElement Render(Window $w$, Context<$V$> $cx$) =>
                    Ui.Div().Id("view").Child($count$.ToString()).OnClick($cx$.Listener<ClickEvent>(($self$, $e$, $w2$, $c$) => {|GPX2001:$self$.$count$++|}));
                public void $Bump$(Context<$V$> $c2$) { {|GPX2001:this.$count$ = 2|}; }
            }
            """));

        t.Test("the fix appends a notify on the context, turning an expression body into a block", () => Verify.CodeFix("""
            using Gpx;

            sealed class View : IRender<View>
            {
                public int Count;
                public IIntoElement Render(Window window, Context<View> cx) =>
                    Ui.Div().Id("view").Child(Count.ToString()).OnClick(cx.Listener<ClickEvent>((self, e, w, c) => {|GPX2001:self.Count++|}));

                public void Bump(Context<View> cx) => {|GPX2001:Count++|};

                public void Reset(Context<View> self)
                {
                    {|GPX2001:Count = 0|};
                }

                public void Twice(Context<View> cx) { {|GPX2001:Count += 2|}; }
            }
            """, """
            using Gpx;

            sealed class View : IRender<View>
            {
                public int Count;
                public IIntoElement Render(Window window, Context<View> cx) =>
                    Ui.Div().Id("view").Child(Count.ToString()).OnClick(cx.Listener<ClickEvent>((self, e, w, c) => { self.Count++; c.Notify(); }));

                public void Bump(Context<View> cx) { Count++; cx.Notify(); }

                public void Reset(Context<View> self)
                {
                    Count = 0;
                    self.Notify();
                }

                public void Twice(Context<View> cx) { Count += 2; cx.Notify(); }
            }
            """));

        t.Test("the fix escapes a keyword context name", () => Verify.CodeFix("""
            using Gpx;

            sealed class View : IRender<View>
            {
                public int Count;
                public IIntoElement Render(Window window, Context<View> cx) => Ui.Div().Id("view").Child(Count.ToString());
                public void Twice(Context<View> @event) { {|GPX2001:Count += 2|}; }
            }
            """, """
            using Gpx;

            sealed class View : IRender<View>
            {
                public int Count;
                public IIntoElement Render(Window window, Context<View> cx) => Ui.Div().Id("view").Child(Count.ToString());
                public void Twice(Context<View> @event) { Count += 2; @event.Notify(); }
            }
            """));

        t.Test("the fix names a discarded context parameter", () => Verify.CodeFix("""
            using Gpx;

            sealed class View : IRender<View>
            {
                public int Count;
                public IIntoElement Render(Window window, Context<View> cx) =>
                    Ui.Div().Id("view").Child(Count.ToString()).OnClick(cx.Listener<ClickEvent>((self, _, _, _) => {|GPX2001:self.Count++|}));
            }
            """, """
            using Gpx;

            sealed class View : IRender<View>
            {
                public int Count;
                public IIntoElement Render(Window window, Context<View> cx) =>
                    Ui.Div().Id("view").Child(Count.ToString()).OnClick(cx.Listener<ClickEvent>((self, _, _, cx2) => { self.Count++; cx2.Notify(); }));
            }
            """));

        t.Test("no fix when the body returns a value, returns early or throws", () => Verify.NoCodeFix("""
            using Gpx;

            sealed class View : IRender<View>
            {
                public int Count;
                public IIntoElement Render(Window window, Context<View> cx) => Ui.Div().Id("view").Child(Count.ToString());
                public int Next(Entity<View> view, App app) => view.Update(app, (v, c) => {|GPX2001:v.Count++|});
                public void Early(Context<View> cx, bool stop) { {|GPX2001:Count++|}; if (stop) return; Count--; }
                public void Fail(Context<View> cx) { {|GPX2001:Count++|}; throw new System.InvalidOperationException(); }
            }
            """));

        t.Test("Fix All fixes a listener inside a fixed method and its method", () =>
        {
            var (source, _) = Markup.Parse("""
                using Gpx;

                sealed class View : IRender<View>
                {
                    public int Count;
                    public IIntoElement Render(Window window, Context<View> cx) => Ui.Div().Id("view").Child(Count.ToString());
                    public void Wire(Context<View> cx, Div div)
                    {
                        Count = 0;
                        div.OnClick(cx.Listener<ClickEvent>((self, e, w, c) => self.Count++));
                    }
                }
                """);
            var document = Verify.Document(source);
            var compilation = document.Project.GetCompilationAsync().GetAwaiter().GetResult()!;
            var diagnostics = Compiler.Diagnostics(compilation).Where(d => d.Id == "GPX2001").ToImmutableArray();
            Assert.Equal(2, diagnostics.Length, string.Join("\n", diagnostics.Select(Compiler.Describe)));
            var provider = Compiler.CodeFixes.OfType<global::Gpx.Analyzers.CodeFixes.AppendNotifyCodeFix>().Single();
            var action = Verify.Actions(document, diagnostics[0]).Single();
            var context = new Microsoft.CodeAnalysis.CodeFixes.FixAllContext(document, provider, Microsoft.CodeAnalysis.CodeFixes.FixAllScope.Document,
                action.EquivalenceKey, ["GPX2001"], new FixedDiagnostics(diagnostics), CancellationToken.None);
            var fix = provider.GetFixAllProvider()!.GetFixAsync(context).GetAwaiter().GetResult()!;
            var changed = fix.GetOperationsAsync(CancellationToken.None).GetAwaiter().GetResult()
                .OfType<Microsoft.CodeAnalysis.CodeActions.ApplyChangesOperation>().Single().ChangedSolution.GetDocument(document.Id)!;
            string text = changed.GetTextAsync().GetAwaiter().GetResult().ToString();
            Assert.True(text.Contains("{ self.Count++; c.Notify(); }", StringComparison.Ordinal), text);
            Assert.True(text.Contains("cx.Notify();\n", StringComparison.Ordinal) || text.Contains("cx.Notify();\r\n", StringComparison.Ordinal), text);
            var after = Compiler.Diagnostics(changed.Project.GetCompilationAsync().GetAwaiter().GetResult()!);
            Assert.Equal(0, after.Length, string.Join("\n", after.Select(Compiler.Describe)) + "\n" + text);
        });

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

    sealed class FixedDiagnostics(System.Collections.Immutable.ImmutableArray<Microsoft.CodeAnalysis.Diagnostic> diagnostics)
        : Microsoft.CodeAnalysis.CodeFixes.FixAllContext.DiagnosticProvider
    {
        public override Task<IEnumerable<Microsoft.CodeAnalysis.Diagnostic>> GetDocumentDiagnosticsAsync(Microsoft.CodeAnalysis.Document document, CancellationToken cancellationToken) =>
            Task.FromResult<IEnumerable<Microsoft.CodeAnalysis.Diagnostic>>(diagnostics);
        public override Task<IEnumerable<Microsoft.CodeAnalysis.Diagnostic>> GetProjectDiagnosticsAsync(Microsoft.CodeAnalysis.Project project, CancellationToken cancellationToken) =>
            Task.FromResult<IEnumerable<Microsoft.CodeAnalysis.Diagnostic>>([]);
        public override Task<IEnumerable<Microsoft.CodeAnalysis.Diagnostic>> GetAllDiagnosticsAsync(Microsoft.CodeAnalysis.Project project, CancellationToken cancellationToken) =>
            Task.FromResult<IEnumerable<Microsoft.CodeAnalysis.Diagnostic>>(diagnostics);
    }
}
