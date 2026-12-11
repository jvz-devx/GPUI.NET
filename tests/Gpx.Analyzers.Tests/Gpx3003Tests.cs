using Gpx.Testing;

namespace Gpx.Analyzers.Tests;

/// <summary>GPX3003: blocking on a Spawn or BackgroundExecutor.Timer task from the main thread. No code fix: the right change moves code
/// into the Spawn body, which a fix cannot do safely.</summary>
public static class Gpx3003Tests
{
    const string Store = """
        using Gpx;

        sealed class Store { public int Count; }

        """;

    public static void Register(TestRegistry t) => t.Group("GPX3003", t =>
    {
        t.Test("Wait, Result and GetAwaiter().GetResult() directly on Spawn are reported everywhere but off-thread code", () => Verify.NoCodeFix(Store + """
            static class Probe
            {
                static Task<int> Load(App app) => Task.FromResult(1);

                public static void Check(Context<Store> cx, App app)
                {
                    cx.Spawn(async (w, a) => await Load(a)).{|GPX3003:Wait|}();
                    int count = app.Spawn(async a => await Load(a)).{|GPX3003:Result|};
                    app.Spawn(async a => await Load(a)).GetAwaiter().{|GPX3003:GetResult|}();
                    app.Spawn(async a => await Load(a)).ConfigureAwait(false).GetAwaiter().{|GPX3003:GetResult|}();
                    (app.Spawn(async a => await Load(a))).{|GPX3003:Wait|}(CancellationToken.None);
                    Ui.Div().Id("probe").OnClick((e, w, a) => a.Spawn(async b => await Load(b)).{|GPX3003:Wait|}());
                }
            }
            """));

        t.Test("Timer and Spawn tasks kept in a local are reported inside main-thread callbacks and Render", () => Verify.Diagnostics(Store + """
            sealed class View : IRender<View>
            {
                public IIntoElement Render(Window window, Context<View> cx)
                {
                    var tick = cx.BackgroundExecutor.Timer(TimeSpan.FromSeconds(1));
                    tick.{|GPX3003:Wait|}();
                    return Ui.Div().Id("probe").OnClick((e, w, app) =>
                    {
                        var spawned = app.Spawn(async a => { await Task.Yield(); return 1; });
                        int value = spawned.{|GPX3003:Result|};
                        app.BackgroundExecutor.Timer(TimeSpan.Zero).GetAwaiter().{|GPX3003:GetResult|}();
                    });
                }
            }
            """));

        t.Test("off-thread waits, test bodies that pump before reading, Timer outside callbacks and completion checks stay clean", () => Verify.Diagnostics(Store + """
            static class Probe
            {
                static void Pump(App app) { }

                public static void Check(App app, Entity<Store> store)
                {
                    _ = Task.Run(() => app.BackgroundExecutor.Timer(TimeSpan.FromMilliseconds(5)).Wait());
                    var spawned = app.Spawn(async a => { await Task.Yield(); return 1; });
                    Pump(app);
                    int value = spawned.Result;
                    var timer = app.BackgroundExecutor.Timer(TimeSpan.Zero);
                    timer.Wait();
                    Ui.Div().Id("probe").OnClick((e, w, a) =>
                    {
                        var later = a.Spawn(async b => { await Task.Yield(); return 2; });
                        if (later.IsCompleted) value = later.Result;
                        var other = Task.FromResult(3);
                        value = other.Result;
                        var reassigned = a.Spawn(async b => { await Task.Yield(); return 2; });
                        reassigned = Task.FromResult(4);
                        value = reassigned.Result;
                        value = spawned.Result;
                    });
                }
            }
            """));

        t.Test("timed waits, WaitAll/WaitAny and a local read right after Spawn in a plain method are reported", () => Verify.Diagnostics(Store + """
            static class Probe
            {
                public static void Check(App app)
                {
                    var first = app.Spawn(async a => { await Task.Yield(); return 1; });
                    int value = 0;
                    value = first.{|GPX3003:Result|};
                    bool done = app.Spawn(async a => await Task.Yield()).{|GPX3003:Wait|}(TimeSpan.FromMilliseconds(200));
                    done = app.Spawn(async a => await Task.Yield()).{|GPX3003:Wait|}(200, CancellationToken.None);
                    var second = app.Spawn(async a => await Task.Yield());
                    Task.{|GPX3003:WaitAll|}(second, Task.CompletedTask);
                    Ui.Div().Id("probe").OnClick((e, w, a) =>
                    {
                        var tick = a.BackgroundExecutor.Timer(TimeSpan.FromSeconds(1));
                        a.RefreshWindows();
                        Task.{|GPX3003:WaitAny|}([tick], 100);
                    });
                }
            }
            """));

        // The shape of R12-GUARDS' headless reproduction (hazards/GPX3003 in Gpx.Core.Tests): a captured local assigned from Spawn
        // and waited on in the next statement.
        t.Test("a captured local assigned from Spawn right before the wait is reported; an assignment from another task or a call between is not", () => Verify.Diagnostics(Store + """
            static class Probe
            {
                static void Pump() { }

                public static void Check(App root, Entity<Store> store)
                {
                    Task? task = null;
                    bool completed = true;
                    store.Update(root, (s, cx) =>
                    {
                        task = cx.Spawn(async (weak, a) => await Task.Yield());
                        completed = task.{|GPX3003:Wait|}(TimeSpan.FromMilliseconds(200));
                        task = Task.CompletedTask;
                        completed = task.Wait(0);
                    });
                    task = root.Spawn(async a => await Task.Yield());
                    Pump();
                    task.Wait();
                }
            }
            """));

        t.Test("adversarial rewrites keep every report", () => ThreadVariants.Check(Store + """
            static class Probe
            {
                public static void Check(App app, Entity<Store> store) =>
                    store.Update(app, (s, cx) =>
                    {
                        var task = cx.Spawn(async (weak, a) => await Task.Yield());
                        task.{|GPX3003:Wait|}();
                        cx.Spawn(async (weak, a) => await Task.Yield()).GetAwaiter().{|GPX3003:GetResult|}();
                    });
            }
            """, ["store", "app", "task", "cx"]));
    });
}
