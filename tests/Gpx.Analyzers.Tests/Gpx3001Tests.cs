using Gpx.Headless;
using Gpx.Testing;

namespace Gpx.Analyzers.Tests;

/// <summary>GPX3001: main-thread Gpx members used directly in code passed to an off-thread API. The runtime half checks the evidence
/// behind the Error severity: on a seeded headless app, each reported member throws from BackgroundExecutor.Run, and each member on the
/// thread-safe list does not.</summary>
public static class Gpx3001Tests
{
    const string Store = """
        using Gpx;

        sealed class Store { public int[] Rows = []; public int Count; }
        static class Startup { public static void Run(App app) => app.SetGlobal(new Store()); }

        """;

    public static void Register(TestRegistry t) => t.Group("GPX3001", t =>
    {
        t.Test("entity, window and App members in every off-thread starter are reported at the member name", () => Verify.NoCodeFix(Store + """
            static class Probe
            {
                public static void Check(Entity<Store> store, App app, Window window)
                {
                    _ = Task.Run(() => store.{|GPX3001:Update|}(app, (s, c) => s.Count++));
                    _ = app.BackgroundExecutor.Run(() => store.{|GPX3001:Read|}(app).Rows.ToArray());
                    ThreadPool.QueueUserWorkItem(_ => window.{|GPX3001:Refresh|}());
                    ThreadPool.UnsafeQueueUserWorkItem(_ => app.{|GPX3001:RefreshWindows|}(), null);
                    new Thread(() => app.{|GPX3001:Quit|}()).Start();
                    Parallel.Invoke(() => app.{|GPX3001:RefreshWindows|}(), () => { });
                    Parallel.For(0, 3, i => store.{|GPX3001:Notify|}(app));
                    _ = new System.Threading.Timer(_ => app.{|GPX3001:Defer|}(a => { }), null, 0, 0);
                    _ = Task.Factory.StartNew(() => store.{|GPX3001:Notify|}(app));
                    _ = Task.Run(async () => { await Task.Yield(); store.{|GPX3001:Notify|}(app); });
                    _ = Task.Run(delegate { window.{|GPX3001:Refresh|}(); });
                }
            }
            """));

        t.Test("the message says the unguarded getters race and the checked members throw", () =>
        {
            var diagnostics = Compiler.Diagnostics(Compiler.Compile(Store + """
                static class Probe
                {
                    public static void Check(Entity<Store> store, App app, Window window) => Task.Run(() =>
                    {
                        _ = app.ActiveWindow;
                        _ = window.Bounds;
                        store.Notify(app);
                    });
                }
                """)).Where(d => d.Id == "GPX3001").Select(d => d.GetMessage()).ToList();
            Assert.Equal(3, diagnostics.Count, string.Join("\n", diagnostics));
            foreach (var member in new[] { "App.ActiveWindow", "Window.Bounds" })
                Assert.True(diagnostics.Any(m => m.StartsWith($"'{member}'", StringComparison.Ordinal) && m.Contains("races with the main thread: the read has no lock", StringComparison.Ordinal) && !m.Contains("throws", StringComparison.Ordinal)),
                    member + ": " + string.Join("\n", diagnostics));
            Assert.True(diagnostics.Any(m => m.StartsWith("'Entity<Store>.Notify'", StringComparison.Ordinal) && m.Contains("throws InvalidOperationException", StringComparison.Ordinal)), string.Join("\n", diagnostics));
        });

        t.Test("the catalog's Spawn example: a read inside BackgroundExecutor.Run is reported", () => Verify.Diagnostics(Store + """
            static class Probe
            {
                public static void Load(Entity<Store> store, Context<Store> cx) => cx.Spawn(async (weak, app) =>
                {
                    var rows = await app.BackgroundExecutor.Run(() => store.{|GPX3001:Read|}(app).Rows.ToArray());
                    weak.TryUpdate(app, (s, c) => { s.Rows = rows; c.Notify(); });
                });
            }
            """));

        t.Test("Context, handles, globals, Kit-style helpers taking App and a chain reported once", () => Verify.Diagnostics(Store + """
            static class Probe
            {
                public static void Check(Context<Store> cx, AnyWindowHandle handle, WeakEntity<Store> weak, FocusHandle focus, App app)
                {
                    _ = Task.Run(() => cx.{|GPX3001:Notify|}());
                    _ = Task.Run(() => handle.{|GPX3001:Update|}(app, (w, a) => { }));
                    _ = Task.Run(() => weak.{|GPX3001:TryUpdate|}(app, (s, c) => { }));
                    _ = Task.Run(() => app.{|GPX3001:Global|}<Store>());
                    _ = Task.Run(() => app.{|GPX3001:ActiveWindow|}?.Refresh());
                    _ = Task.Run(() => focus.{|GPX3001:Focus|}(handle.Window));
                    _ = Task.Run(() => SurfaceSource.{|GPX3001:Create|}(app));
                    _ = Task.Run(() => cx.{|GPX3001:Spawn|}(async (w, a) => await Task.Yield()));
                    _ = Task.Run(() => weak.Upgrade()?.{|GPX3001:Notify|}(app));
                }
            }
            """));

        t.Test("the thread-safe members, value types, element builders and a standalone Subscription stay clean", () => Verify.Diagnostics(Store + """
            static class Probe
            {
                public static void Check(Entity<Store> store, App app, AnyWindowHandle handle, Context<Store> cx, SurfaceSource source)
                {
                    _ = Task.Run(() =>
                    {
                        bool main = app.IsMainThread;
                        var now = app.Now;
                        var executor = app.BackgroundExecutor;
                        var id = store.Id;
                        bool released = store.IsReleased;
                        var type = store.EntityType;
                        var weak = store.Downgrade();
                        var strong = weak.Upgrade();
                        var weakId = weak.Id;
                        bool open = handle.IsOpen;
                        var windowId = handle.Id;
                        bool closed = handle.Window.IsClosed;
                        var entityId = cx.EntityId;
                        var size = new Size(1, 2);
                        var color = Rgba.FromRgb(0xff0000);
                        var div = Ui.Div().Child("built off-thread");
                        using var subscription = new Subscription(() => { });
                        subscription.Dispose();
                        string text = store.ToString();
                        int hash = store.GetHashCode();
                        bool same = store.Equals(store);
                        if (source.TryBeginFrame() is { } frame) { _ = frame.Pixels.Length; frame.Submit(); }
                        bool done = source.IsDisposed || source.Status == SurfaceStatus.Disposed;
                    });
                    _ = Task.Factory.StartNew(() => store.Notify(app), CancellationToken.None, TaskCreationOptions.None, TaskScheduler.FromCurrentSynchronizationContext());
                    store.Notify(app);
                }
            }
            """));

        t.Test("nested lambdas (posted back to the main thread) and local functions are not followed", () => Verify.Diagnostics(Store + """
            static class Probe
            {
                public static void Check(Entity<Store> store, App app)
                {
                    var ui = SynchronizationContext.Current!;
                    _ = Task.Run(() => ui.Post(_ => store.Notify(app), null));
                    _ = Task.Run(() =>
                    {
                        Apply();
                        void Apply() => store.Notify(app);
                    });
                }
            }
            """));

        t.Test("a method group passed to new Thread is followed into its method in the same file, and reported once", () => Verify.Diagnostics(Store + """
            sealed class Producer(App app, Entity<Store> store)
            {
                public void Start()
                {
                    new Thread(Work).Start();
                    new Thread(Work).Start();
                    _ = Task.Run(Local);
                    void Local() => store.{|GPX3001:Notify|}(app);
                }

                void Work()
                {
                    int count = store.{|GPX3001:Read|}(app).Count;
                }
            }
            """));

        // R13 review 5, major 2: the method was claimed before its body was looked up, so a method group from another file analysed
        // first used the claim up and the same-file report vanished; with two starters the message named whichever came first.
        t.Test("a method group used from two files is reported once, in its own file, the same way whatever the analysis order", () =>
        {
            const string user = "using Gpx;\nstatic class A { public static void Go() { new Thread(B.Work).Start(); _ = Task.Run(B.Work); } }\n";
            const string owner = "using Gpx;\nstatic partial class B\n{\n    public static App? App;\n    public static void Work() => App!.RefreshWindows();\n" +
                                 "    public static void Start() { new Thread(Work).Start(); _ = Task.Run(Work); }\n}\n";
            var expected = new List<string>();
            var wrong = new List<string>();
            foreach (var files in new[] { new[] { user, owner }, new[] { owner, user } })
            {
                var compilation = Compiler.Compile(files);
                var trees = compilation.SyntaxTrees.Where(tr => tr.FilePath.StartsWith("Probe", StringComparison.Ordinal)).ToArray();
                var runs = new List<(string Label, IReadOnlyList<Microsoft.CodeAnalysis.Diagnostic> Found)>();
                foreach (bool concurrent in new[] { false, true })
                {
                    // One file at a time on one session, the user's file first: before the fix this run lost the report every time.
                    runs.Add(($"per file, A's file first, concurrent={concurrent}", Compiler.DiagnosticsPerTree(compilation, trees.OrderBy(tr => tr.GetText().ToString().Contains("partial class B")), concurrent)));
                    runs.Add(($"per file, B's file first, concurrent={concurrent}", Compiler.DiagnosticsPerTree(compilation, trees.OrderBy(tr => !tr.GetText().ToString().Contains("partial class B")), concurrent)));
                    for (int i = 0; i < 10; i++) runs.Add(($"whole compilation #{i}, concurrent={concurrent}", Compiler.Diagnostics(compilation, concurrent, includeSuppressed: false)));
                }
                foreach (var (label, run) in runs)
                {
                    var described = run.Select(d => $"{d.Id} {d.Location.SourceTree?.GetText().ToString().Contains("partial class B")} " +
                        $"{d.Location.GetLineSpan().Span} {d.GetMessage()}").ToList();
                    bool right = described.Count == 1 && described[0].StartsWith(
                        "GPX3001 True (4,38)-(4,52) 'App.RefreshWindows' may only run on the main thread, but this code runs off it (new Thread)", StringComparison.Ordinal);
                    if (!right) wrong.Add($"{label} (files {string.Join(",", trees.Select(tr => tr.FilePath))}): {described.Count} diagnostics\n    " + string.Join("\n    ", described));
                    expected.AddRange(described);
                }
            }
            Assert.True(wrong.Count == 0, "expected exactly one GPX3001 for Work in B's file, naming 'new Thread', in every run:\n  " + string.Join("\n  ", wrong));
            Assert.Equal(1, expected.Distinct().Count(), "every run, order and file order gives the same diagnostic");
        });

        // R13 review 5, minor 9: a delegate kept in a local before Task.Run, and a System.Timers.Timer Elapsed handler, were not seen.
        t.Test("a lambda kept in a local and then started, and a System.Timers.Timer Elapsed handler, are reported", () => Verify.Diagnostics(Store + """
            sealed class Ticker
            {
                readonly System.Timers.Timer _timer = new(100);
                public void Start(Entity<Store> store, App app) => _timer.Elapsed += (_, _) => store.{|GPX3001:Notify|}(app);
            }

            static class Probe
            {
                public static void Check(Entity<Store> store, App app)
                {
                    Action work = () => store.{|GPX3001:Update|}(app, (s, c) => s.Count++);
                    _ = Task.Run(work);
                    var timer = new System.Timers.Timer(100);
                    timer.Elapsed += (_, _) => store.{|GPX3001:Notify|}(app);
                    new System.Timers.Timer(5).Elapsed += delegate { app.{|GPX3001:RefreshWindows|}(); };
                }
            }
            """));

        t.Test("not reported: a local written again or only invoked, an Elapsed handler with a SynchronizingObject, and a timer from elsewhere", () => Verify.Diagnostics(Store + """
            sealed class Synced
            {
                readonly System.Timers.Timer _timer = new(100);
                public Synced(System.ComponentModel.ISynchronizeInvoke sync) => _timer.SynchronizingObject = sync;
                public void Start(Entity<Store> store, App app) => _timer.Elapsed += (_, _) => store.Notify(app);
            }

            static class Probe
            {
                public static void Check(Entity<Store> store, App app, System.Timers.Timer given, System.ComponentModel.ISynchronizeInvoke sync)
                {
                    Action rewritten = () => store.Notify(app);
                    rewritten = () => { };
                    _ = Task.Run(rewritten);
                    Action local = () => store.Notify(app);
                    local();
                    var timer = new System.Timers.Timer(100) { SynchronizingObject = sync };
                    timer.Elapsed += (_, _) => store.Notify(app);
                    given.Elapsed += (_, _) => store.Notify(app);
                }
            }
            """));

        t.Test("blind spots stay silent: helpers, method groups from another file, ContinueWith", () => Verify.Diagnostics(Store + """
            static partial class Probe
            {
                static void Touch(Entity<Store> store, App app) => store.Notify(app);

                public static void Check(Entity<Store> store, App app)
                {
                    _ = Task.Run(() => Touch(store, app));
                    _ = Task.Run(Elsewhere);
                    _ = Task.Delay(1).ContinueWith(_ => store.Notify(app));
                }
            }
            """, """
            static partial class Probe
            {
                static Gpx.App? s_app;
                static Gpx.Entity<Store>? s_store;
                static void Elsewhere() => s_store!.Notify(s_app!);
            }
            """));

        t.Test("regress/ContinueWith on TaskScheduler.Default starts off the main thread; ExecuteSynchronously, another or the current scheduler does not", () => Verify.Diagnostics(Store + """
            static class Probe
            {
                public static void Check(Entity<Store> store, App app)
                {
                    _ = Task.Delay(10).ContinueWith(_ => store.{|GPX3001:Notify|}(app), TaskScheduler.Default);
                    _ = Task.FromResult(1).ContinueWith(t => store.{|GPX3001:Update|}(app, (s, c) => s.Count = t.Result),
                        CancellationToken.None, TaskContinuationOptions.None, TaskScheduler.Default);
                    _ = Task.Delay(10).ContinueWith(_ => store.Notify(app), CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously,
                        TaskScheduler.Default);
                    _ = Task.Delay(10).ContinueWith(_ => store.Notify(app), TaskScheduler.FromCurrentSynchronizationContext());
                    _ = Task.Delay(10).ContinueWith(_ => store.Notify(app), TaskScheduler.Current);
                    _ = Task.Delay(10).ContinueWith(_ => store.Notify(app));
                }
            }
            """));

        t.Test("generic wrappers, partial classes, pattern matching and extension calls are reported", () => Verify.Diagnostics(Store + """
            static class Extensions
            {
                public static void Bump(this Entity<Store> store, App app) => store.Update(app, (s, c) => s.Count++);
            }

            static partial class Probe
            {
                static void Generic<TState>(Entity<TState> entity, App app) where TState : class =>
                    _ = Task.Run(() => entity.{|GPX3001:Notify|}(app));

                public static void Check(object boxed, App app)
                {
                    _ = Task.Run(() =>
                    {
                        if (boxed is Entity<Store> { IsReleased: false } store) store.{|GPX3001:Notify|}(app);
                        var typed = (Entity<Store>)boxed;
                        typed.Bump(app);
                    });
                }
            }

            static partial class Probe
            {
                public static void Other(Context<Store> cx) => _ = Task.Run(() => cx.{|GPX3001:Notify|}());
            }
            """));

        t.Test("adversarial rewrites keep every report and keep the clean code clean", () => ThreadVariants.Check(Store + """
            static class Probe
            {
                public static void Check(Entity<Store> store, App app, Window window)
                {
                    _ = Task.Run(() => store.{|GPX3001:Update|}(app, (s, c) => s.Count++));
                    _ = Task.Run(() => window.{|GPX3001:Refresh|}());
                    _ = Task.Run(() => { var id = store.Id; bool gone = store.IsReleased; bool main = app.IsMainThread; });
                    _ = app.BackgroundExecutor.Run(() => store?.{|GPX3001:Read|}(app).Count ?? 0);
                    store.Notify(app);
                }
            }
            """, ["store", "app", "window"]));

        t.Test("no Gpx reference: the rule stays off", () =>
        {
            var compilation = Microsoft.CodeAnalysis.CSharp.CSharpCompilation.Create("NoGpx",
                [Microsoft.CodeAnalysis.CSharp.CSharpSyntaxTree.ParseText("static class P { static void M() => System.Threading.Tasks.Task.Run(() => M()); }", Compiler.ParseOptions)],
                Compiler.Framework, Compiler.Options);
            Assert.Equal(0, Compiler.Diagnostics(compilation).Length);
        });

        t.Group("runtime", t =>
        {
            t.Test("each reported member throws from BackgroundExecutor.Run on a seeded headless app", () =>
            {
                var wrong = new List<string>();
                foreach (var (name, work) in Reported())
                {
                    using var cx = TestAppContext.New(seed: 7);
                    var fixture = new Fixture(cx);
                    var task = cx.App.BackgroundExecutor.Run(() => work(fixture));
                    cx.RunUntilParked();
                    var error = task.Exception?.InnerException;
                    if (error is not InvalidOperationException || !error.Message.Contains("not the main (UI) thread", StringComparison.Ordinal))
                        wrong.Add($"{name}: {task.Status} {error?.GetType().Name}: {error?.Message}");
                }
                Assert.True(wrong.Count == 0, "no thread-check throw:\n  " + string.Join("\n  ", wrong));
            });

            t.Test("unguarded getters are reported as races: off the main thread they return without a thread check", () =>
            {
                // App.ActiveWindow and Window.Bounds read state the main thread writes, with no lock and no check. GPX3001 reports them
                // for the race; if one gains a thread check, move it to the list above.
                foreach (var (name, read) in new (string, Func<Fixture, object?>)[] { ("App.ActiveWindow", f => f.App.ActiveWindow), ("Window.Bounds", f => f.Handle.Window.Bounds) })
                {
                    using var cx = TestAppContext.New(seed: 7);
                    var fixture = new Fixture(cx);
                    var task = cx.App.BackgroundExecutor.Run(() => read(fixture));
                    cx.RunUntilParked();
                    Assert.True(task.IsCompletedSuccessfully, $"{name}: {task.Status} {task.Exception?.InnerException?.Message}");
                }
            });

            t.Test("each member on the thread-safe list runs from BackgroundExecutor.Run on a seeded headless app", () =>
            {
                using var cx = TestAppContext.New(seed: 7);
                var fixture = new Fixture(cx);
                var task = cx.App.BackgroundExecutor.Run(() =>
                {
                    var app = fixture.App;
                    _ = (app.IsMainThread, app.Now, app.BackgroundExecutor, fixture.Store.Id, fixture.Store.IsReleased, fixture.Store.EntityType);
                    var weak = fixture.Store.Downgrade();
                    _ = (weak.Id, weak.Upgrade(), fixture.Handle.Id, fixture.Handle.IsOpen, fixture.Handle.Window.IsClosed, fixture.Handle.Window.Id);
                    using var standalone = new Subscription(() => { });
                    return app.IsMainThread;
                });
                cx.RunUntilParked();
                Assert.True(task.IsCompletedSuccessfully, $"{task.Status}: {task.Exception?.InnerException}");
                Assert.False(task.Result, "BackgroundExecutor.Run ran on the main thread");
            });
        });
    });

    sealed class Counter : IRender<Counter>
    {
        public int Count;
        public IIntoElement Render(Window window, Context<Counter> cx) => Ui.Div().Child(Count.ToString());
    }

    sealed class Fixture
    {
        public App App { get; }
        public Entity<Counter> Store { get; }
        public WindowHandle<Counter> Handle { get; }

        public Fixture(TestAppContext cx)
        {
            App = cx.App;
            Handle = cx.OpenWindow(() => new Counter());
            Store = cx.New(() => new Counter());
        }
    }

    /// <summary>One member per main-thread type the rule reports, plus App-taking calls on other types.</summary>
    static IEnumerable<(string, Action<Fixture>)> Reported() =>
    [
        ("Entity.Read", f => f.Store.Read(f.App)),
        ("Entity.Update", f => f.Store.Update(f.App, (s, c) => s.Count++)),
        ("Entity.Notify", f => f.Store.Notify(f.App)),
        ("WeakEntity.Update", f => f.Store.Downgrade().Update(f.App, (s, c) => s.Count++)),
        ("WeakEntity.TryUpdate", f => f.Store.Downgrade().TryUpdate(f.App, (s, c) => s.Count++)),
        ("App.New", f => f.App.New(() => new Counter())),
        ("App.Spawn", f => f.App.Spawn(async a => await Task.Yield())),
        ("App.Defer", f => f.App.Defer(a => { })),
        ("App.RefreshWindows", f => f.App.RefreshWindows()),
        ("WindowHandle.Update", f => f.Handle.Update(f.App, (v, w, c) => { })),
        ("Window.Refresh", f => f.Handle.Window.Refresh()),
        ("App.FocusHandle", f => f.App.FocusHandle()),
    ];
}
