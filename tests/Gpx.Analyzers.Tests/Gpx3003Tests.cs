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

        // R13 review 5, major 1: an Error fired on ordinary C# that reads a task's result after awaiting it.
        t.Test("a task awaited on every path before the wait has finished: await, WhenAll, ConfigureAwait, WaitAsync, both branches, do-while and a WhenAny winner check stay clean", () => Verify.Diagnostics(Store + """
            static class Probe
            {
                static bool Flag() => true;

                public static Task Run(App app) => app.Spawn(async a =>
                {
                    var t = a.Spawn(async b => { await Task.Yield(); return 1; });
                    await t;
                    Console.WriteLine(t.Result);

                    var t1 = a.Spawn(async b => { await Task.Yield(); return 1; });
                    var t2 = a.Spawn(async b => { await Task.Yield(); return 2; });
                    await Task.WhenAll(t1, t2);
                    Console.WriteLine(t1.Result + t2.Result);

                    var listed = a.Spawn(async b => { await Task.Yield(); return 3; });
                    await Task.WhenAll(new[] { listed, t1 });
                    int value = listed.Result;

                    var tick = a.BackgroundExecutor.Timer(TimeSpan.FromSeconds(1));
                    await tick.ConfigureAwait(true);
                    tick.GetAwaiter().GetResult();

                    var bounded = a.Spawn(async b => { await Task.Yield(); return 4; });
                    await bounded.WaitAsync(TimeSpan.FromSeconds(5));
                    value = bounded.Result;

                    var branched = a.Spawn(async b => { await Task.Yield(); return 5; });
                    if (Flag()) await branched; else await Task.WhenAll(branched);
                    value = branched.Result;

                    var once = a.Spawn(async b => { await Task.Yield(); return 6; });
                    do { await once; } while (Flag());
                    value = once.Result;

                    var left = a.Spawn(async b => { await Task.Yield(); return 7; });
                    var right = a.Spawn(async b => { await Task.Yield(); return 8; });
                    var winner = await Task.WhenAny(left, right);
                    if (winner == left) value = left.Result;
                    if (right == await Task.WhenAny(right)) value = right.Result;
                });

                public static Div Build() => Ui.Div().Id("x").OnClick((e, w, app) => app.Spawn(async a =>
                {
                    var t = a.BackgroundExecutor.Timer(TimeSpan.FromSeconds(1));
                    await t;
                    t.GetAwaiter().GetResult();
                }));
            }
            """));

        t.Test("a path that skips the await still reports: one branch, a loop that may not run, WhenAny with no check, another task awaited, an exception path out of try, a reassigned local", () => Verify.Diagnostics(Store + """
            static class Probe
            {
                static bool Flag() => true;
                static void Log() { }

                public static Task Run(App app) => app.Spawn(async a =>
                {
                    var t = a.Spawn(async b => { await Task.Yield(); return 1; });
                    if (Flag()) await t;
                    int value = t.{|GPX3003:Result|};

                    var looped = a.Spawn(async b => { await Task.Yield(); return 2; });
                    for (int i = 0; i < 3; i++) await looped;
                    value = looped.{|GPX3003:Result|};

                    var raced = a.Spawn(async b => { await Task.Yield(); return 3; });
                    var other = a.Spawn(async b => { await Task.Yield(); return 4; });
                    var winner = await Task.WhenAny(raced, other);
                    value = raced.{|GPX3003:Result|};
                    if (winner == other) value = raced.{|GPX3003:Result|};

                    var unrelated = a.Spawn(async b => { await Task.Yield(); return 5; });
                    await other;
                    value = unrelated.{|GPX3003:Result|};

                    // Log() can throw before the await, and the handler then reaches the wait with the task still running. The rule
                    // follows exception paths, so it also reports when the try holds only the await.
                    var guarded = a.Spawn(async b => { await Task.Yield(); return 6; });
                    try { Log(); await guarded; } catch (InvalidOperationException) { }
                    value = guarded.{|GPX3003:Result|};
                    var alone = a.Spawn(async b => { await Task.Yield(); return 7; });
                    try { await alone; } catch (InvalidOperationException) { }
                    value = alone.{|GPX3003:Result|};

                    var reused = a.Spawn(async b => { await Task.Yield(); return 8; });
                    await reused;
                    reused = a.Spawn(async b => { await Task.Yield(); return 9; });
                    value = reused.{|GPX3003:Result|};
                });
            }
            """));

        // R13 review 5, minor 8: a Spawn task wrapped in Task.WhenAll or WaitAsync hid the wait.
        t.Test("a Spawn or Timer task inside Task.WhenAll or WaitAsync is reported, directly and through locals", () => Verify.Diagnostics(Store + """
            static class Probe
            {
                public static void Check(App app, Task other)
                {
                    Ui.Div().Id("a").OnClick((e, w, a) => Task.WhenAll(a.Spawn(async b => await Task.Yield())).{|GPX3003:Wait|}());
                    Ui.Div().Id("b").OnClick((e, w, a) => a.Spawn(async b => await Task.Yield()).WaitAsync(TimeSpan.FromSeconds(1)).{|GPX3003:Wait|}());
                    Ui.Div().Id("c").OnClick((e, w, a) => Task.WhenAll([other, a.BackgroundExecutor.Timer(TimeSpan.Zero)]).{|GPX3003:Wait|}());
                    Ui.Div().Id("d").OnClick((e, w, a) =>
                    {
                        var spawned = a.Spawn(async b => { await Task.Yield(); return 1; });
                        var all = Task.WhenAll(new[] { spawned });
                        _ = all.{|GPX3003:Result|};
                    });
                    Task.WhenAll(other, app.Spawn(async b => await Task.Yield())).GetAwaiter().{|GPX3003:GetResult|}();
                }
            }
            """));

        t.Test("not reported: WhenAny, composites of other tasks and a composite awaited first", () => Verify.Diagnostics(Store + """
            static class Probe
            {
                public static void Check(App app, Task other)
                {
                    Ui.Div().Id("a").OnClick((e, w, a) => Task.WhenAny(a.Spawn(async b => await Task.Yield()), other).Wait());
                    Ui.Div().Id("b").OnClick((e, w, a) => Task.WhenAll(other, Task.Delay(1)).Wait());
                    Ui.Div().Id("c").OnClick((e, w, a) => other.WaitAsync(TimeSpan.FromSeconds(1)).Wait());
                    app.Spawn(async a =>
                    {
                        var all = Task.WhenAll(a.Spawn(async b => await Task.Yield()));
                        await all;
                        all.Wait();
                    });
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
