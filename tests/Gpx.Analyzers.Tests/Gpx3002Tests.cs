using Gpx.Testing;

namespace Gpx.Analyzers.Tests;

/// <summary>GPX3002: main-thread Gpx members reached after <c>await ... ConfigureAwait(false)</c>. The fix (Spawn bodies only) removes the
/// <c>ConfigureAwait(false)</c> calls that reach the diagnostic.</summary>
public static class Gpx3002Tests
{
    const string Store = """
        using Gpx;

        sealed class Store { public string Text = ""; }

        static class Io
        {
            public static Task Wait() => Task.CompletedTask;
            public static Task<string> Text() => Task.FromResult("");
        }

        """;

    public static void Register(TestRegistry t) => t.Group("GPX3002", t =>
    {
        t.Test("in a Spawn body, calls after the await are reported and the fix removes ConfigureAwait(false)", () => Verify.CodeFix(Store + """
            static class Probe
            {
                public static void Load(Context<Store> cx, HttpClient http) => cx.Spawn(async (weak, app) =>
                {
                    app.RefreshWindows();
                    var text = await http.GetStringAsync("https://example.invalid").ConfigureAwait(false);
                    weak.{|GPX3002:TryUpdate|}(app, (s, c) => { s.Text = text; c.Notify(); });
                    app.{|GPX3002:RefreshWindows|}();
                });
            }
            """, Store + """
            static class Probe
            {
                public static void Load(Context<Store> cx, HttpClient http) => cx.Spawn(async (weak, app) =>
                {
                    app.RefreshWindows();
                    var text = await http.GetStringAsync("https://example.invalid");
                    weak.TryUpdate(app, (s, c) => { s.Text = text; c.Notify(); });
                    app.RefreshWindows();
                });
            }
            """));

        t.Test("a configured awaitable in a var local awaited once is reported, and the fix drops ConfigureAwait(false) from its initializer", () => Verify.CodeFix(Store + """
            static class Probe
            {
                public static void Load(App root) => root.Spawn(async app =>
                {
                    var pending = Io.Wait().ConfigureAwait(false);
                    await pending;
                    app.{|GPX3002:RefreshWindows|}();
                });
            }
            """, Store + """
            static class Probe
            {
                public static void Load(App root) => root.Spawn(async app =>
                {
                    var pending = Io.Wait();
                    await pending;
                    app.RefreshWindows();
                });
            }
            """));

        t.Test("an explicitly typed configured awaitable is reported without a fix; one awaited twice or reassigned is not followed", () => Verify.NoCodeFix(Store + """
            static class Probe
            {
                public static void Typed(App root) => root.Spawn(async app =>
                {
                    System.Runtime.CompilerServices.ConfiguredTaskAwaitable pending = Io.Wait().ConfigureAwait(false);
                    await pending;
                    app.{|GPX3002:RefreshWindows|}();
                });

                public static void Twice(App root) => root.Spawn(async app =>
                {
                    var pending = Io.Wait().ConfigureAwait(false);
                    await pending;
                    await pending;
                    app.RefreshWindows();
                });

                public static void Reassigned(App root) => root.Spawn(async app =>
                {
                    var pending = Io.Wait().ConfigureAwait(false);
                    pending = Io.Wait().ConfigureAwait(true);
                    await pending;
                    app.RefreshWindows();
                });
            }
            """));

        t.Test("FixAll removes each ConfigureAwait(false) once, also with ConfigureAwaitOptions.None and a call that contains the await", () => Verify.CodeFix(Store + """
            static class Probe
            {
                public static Task Load(App app, Entity<Store> store) => app.Spawn(async a =>
                {
                    await Io.Wait().ConfigureAwait(false);
                    store.{|GPX3002:Notify|}(a);
                    await Io.Text().ConfigureAwait(ConfigureAwaitOptions.None);
                    a.{|GPX3002:Defer|}(b => { });
                    a.{|GPX3002:LoadKeymap|}(await Io.Text().ConfigureAwait(false));
                });
            }
            """, Store + """
            static class Probe
            {
                public static Task Load(App app, Entity<Store> store) => app.Spawn(async a =>
                {
                    await Io.Wait();
                    store.Notify(a);
                    await Io.Text();
                    a.Defer(b => { });
                    a.LoadKeymap(await Io.Text());
                });
            }
            """));

        t.Test("an async method or local function is reported but has no fix: its await need not start on the main thread", () => Verify.NoCodeFix(Store + """
            static class Probe
            {
                public static async Task Save(Entity<Store> store, App app, Stream stream)
                {
                    await stream.FlushAsync().ConfigureAwait(false);
                    store.{|GPX3002:Notify|}(app);
                    await Local();

                    async Task Local()
                    {
                        await Io.Wait().ConfigureAwait(false);
                        app.{|GPX3002:RefreshWindows|}();
                    }
                }
            }
            """));

        t.Test("loops, try/finally and catch make earlier or handler code reachable after the await", () => Verify.Diagnostics(Store + """
            static class Probe
            {
                public static void Run(App app) => app.Spawn(async a =>
                {
                    for (int i = 0; i < 3; i++)
                    {
                        a.{|GPX3002:RefreshWindows|}();
                        await Io.Wait().ConfigureAwait(false);
                    }
                    try { await Io.Wait().ConfigureAwait(false); }
                    catch (TaskCanceledException) { a.{|GPX3002:RefreshWindows|}(); }
                    finally { a.{|GPX3002:Quit|}(); }
                });
            }
            """));

        t.Test("code before the await, in other branches, in nested lambdas and with ConfigureAwait(true) stays clean", () => Verify.Diagnostics(Store + """
            static class Probe
            {
                public static void Run(App app, Entity<Store> store, bool flag) => app.Spawn(async a =>
                {
                    store.Notify(a);
                    if (flag)
                    {
                        await Io.Wait().ConfigureAwait(false);
                        return;
                    }
                    store.Notify(a);
                    await Io.Wait().ConfigureAwait(true);
                    await Io.Wait().ConfigureAwait(ConfigureAwaitOptions.ContinueOnCapturedContext);
                    store.Notify(a);
                    await Io.Wait().ConfigureAwait(false);
                    var later = () => store.Notify(a);
                    bool main = a.IsMainThread;
                    var executor = a.BackgroundExecutor;
                });
            }
            """));

        t.Test("regress/await foreach over ConfigureAwait(false) runs its body and what follows off the main thread; the fix removes it", () => Verify.CodeFix(Store + """
            static class Feed
            {
                public static async IAsyncEnumerable<int> Items() { await Task.Yield(); yield return 1; }
            }

            static class Probe
            {
                public static void Load(App root, CancellationToken token) => root.Spawn(async app =>
                {
                    await foreach (var i in Feed.Items()) app.RefreshWindows();
                    await foreach (var i in Feed.Items().ConfigureAwait(true)) app.RefreshWindows();
                    app.RefreshWindows();
                    await foreach (var i in Feed.Items().ConfigureAwait(false))
                        app.{|GPX3002:RefreshWindows|}();
                    await foreach (var i in Feed.Items().WithCancellation(token).ConfigureAwait(false)) { }
                    app.{|GPX3002:Quit|}();
                });
            }
            """, Store + """
            static class Feed
            {
                public static async IAsyncEnumerable<int> Items() { await Task.Yield(); yield return 1; }
            }

            static class Probe
            {
                public static void Load(App root, CancellationToken token) => root.Spawn(async app =>
                {
                    await foreach (var i in Feed.Items()) app.RefreshWindows();
                    await foreach (var i in Feed.Items().ConfigureAwait(true)) app.RefreshWindows();
                    app.RefreshWindows();
                    await foreach (var i in Feed.Items())
                        app.RefreshWindows();
                    await foreach (var i in Feed.Items().WithCancellation(token)) { }
                    app.Quit();
                });
            }
            """));

        t.Test("off-thread lambdas are left to GPX3001", () => Verify.Diagnostics(Store + """
            static class Probe
            {
                public static void Run(App app) => _ = app.BackgroundExecutor.Run(async () =>
                {
                    await Io.Wait().ConfigureAwait(false);
                    app.{|GPX3001:RefreshWindows|}();
                });
            }
            """));

        t.Test("adversarial rewrites keep every report", () => ThreadVariants.Check(Store + """
            static class Probe
            {
                public static void Run(App app, Entity<Store> store) => app.Spawn(async a =>
                {
                    store.Notify(a);
                    await Io.Wait().ConfigureAwait(false);
                    store.{|GPX3002:Notify|}(a);
                    store?.{|GPX3002:Update|}(a, (s, c) => s.Text = "");
                });
            }
            """, ["store", "app", "a"]));
    });
}
