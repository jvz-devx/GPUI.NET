using Gpx.Headless;
using Gpx.Testing;

namespace Gpx.Analyzers.Tests;

/// <summary>GPX4002: <c>WeakEntity&lt;T&gt;.Update</c>/<c>Read</c> after an await in a Spawn body, except on the entity-scoped Spawn's own
/// weak handle outside catch and finally (the runtime group pins why). The fix turns the void Update statement into TryUpdate.</summary>
public static class Gpx4002Tests
{
    const string Model = """
        using Gpx;

        sealed class Model { public int Count; }

        """;

    public static void Register(TestRegistry t) => t.Group("GPX4002", t =>
    {
        t.Test("void Update after an await becomes TryUpdate; the call before the await stays", () => Verify.CodeFix(Model + """
            static class Probe
            {
                public static void Check(App root, WeakEntity<Model> weak) => root.Spawn(async app =>
                {
                    weak.Update(app, (s, c) => s.Count++);
                    await Task.Yield();
                    weak.{|GPX4002:Update|}(app, (s, c) => s.Count++);
                });
            }
            """, Model + """
            static class Probe
            {
                public static void Check(App root, WeakEntity<Model> weak) => root.Spawn(async app =>
                {
                    weak.Update(app, (s, c) => s.Count++);
                    await Task.Yield();
                    weak.TryUpdate(app, (s, c) => s.Count++);
                });
            }
            """));

        t.Test("a Spawn nested in lambdas inside using and try regions is analyzed without a crash", () => Verify.Diagnostics(Model + """
            static class Probe
            {
                public static void Check(App root, Entity<Model> e, WeakEntity<Model> other) => Run(() =>
                {
                    using var stream = new System.IO.MemoryStream();
                    Task? task = null;
                    try
                    {
                        e.Update(root, (m, cx) =>
                        {
                            task = cx.Spawn(async (weak, app) =>
                            {
                                var n = await app.BackgroundExecutor.Run(() => 1);
                                other.{|GPX4002:Update|}(app, (s, c) => { s.Count = n; c.Notify(); });
                                weak.Update(app, (s, c) => { s.Count = n; c.Notify(); });
                            });
                        });
                    }
                    finally { stream.Flush(); }
                });

                static void Run(Action body) => body();
            }
            """));

        t.Test("Read, Update<R> and an Update whose result is used are reported without a fix", () => Verify.NoCodeFix(Model + """
            static class Probe
            {
                public static void Check(App root, WeakEntity<Model> weak) => root.Spawn(async app =>
                {
                    await Task.Yield();
                    int count = weak.{|GPX4002:Read|}(app, (s, a) => s.Count);
                    bool changed = weak.{|GPX4002:Update|}(app, (s, c) => { s.Count++; return true; });
                });
            }
            """));

        t.Test("FixAll fixes every statement in a loop, including a captured weak handle in App.Spawn", () => ThreadFixAll.Document<Gpx.Analyzers.CodeFixes.UseTryUpdateCodeFix>(Model + """
            static class Probe
            {
                public static void Check(App app, WeakEntity<Model> weak) => app.Spawn(async a =>
                {
                    while (true)
                    {
                        weak.{|GPX4002:Update|}(a, (s, c) => s.Count++);
                        await a.BackgroundExecutor.Timer(TimeSpan.FromSeconds(1));
                        weak.{|GPX4002:Update|}(a, (s, c) => s.Count--);
                    }
                });
            }
            """, Model + """
            static class Probe
            {
                public static void Check(App app, WeakEntity<Model> weak) => app.Spawn(async a =>
                {
                    while (true)
                    {
                        weak.TryUpdate(a, (s, c) => s.Count++);
                        await a.BackgroundExecutor.Timer(TimeSpan.FromSeconds(1));
                        weak.TryUpdate(a, (s, c) => s.Count--);
                    }
                });
            }
            """));

        t.Test("an Upgrade() check after the await, TryUpdate, no await and nested lambdas stay clean", () => Verify.Diagnostics(Model + """
            static class Probe
            {
                public static void Check(Context<Model> cx) => cx.Spawn(async (weak, app) =>
                {
                    await Task.Yield();
                    if (weak.Upgrade() is not null) weak.Update(app, (s, c) => s.Count++);
                    weak.TryUpdate(app, (s, c) => s.Count++);
                    Action later = () => weak.Update(app, (s, c) => s.Count++);
                });

                public static void NoAwait(Context<Model> cx) => cx.Spawn(async (weak, app) => weak.Update(app, (s, c) => s.Count++));
            }
            """));

        t.Test("the entity-scoped Spawn's own weak handle is clean after an await, outside catch and finally", () => Verify.Diagnostics(Model + """
            static class Probe
            {
                public static void Check(Context<Model> cx) => cx.Spawn(async (weak, app) =>
                {
                    await app.BackgroundExecutor.Timer(TimeSpan.FromSeconds(1));
                    weak.Update(app, (s, c) => s.Count++);
                    int count = weak.Read(app, (s, a) => s.Count);
                    weak?.Update(app, (s, c) => s.Count++);
                    weak.Upgrade()!.Update(app, (s, c) => s.Count++);
                });
            }
            """));

        t.Test("the own weak handle is reported in catch and finally, when reassigned, and a captured handle in Context.Spawn is reported", () => Verify.Diagnostics(Model + """
            static class Probe
            {
                public static void InHandlers(Context<Model> cx) => cx.Spawn(async (weak, app) =>
                {
                    try { await app.BackgroundExecutor.Timer(TimeSpan.FromSeconds(1)); }
                    catch (OperationCanceledException) { weak.{|GPX4002:Update|}(app, (s, c) => s.Count++); }
                    finally { weak.{|GPX4002:Update|}(app, (s, c) => s.Count--); }
                });

                public static void Reassigned(Context<Model> cx, WeakEntity<Model> other) => cx.Spawn(async (weak, app) =>
                {
                    weak = other;
                    await Task.Yield();
                    weak.{|GPX4002:Update|}(app, (s, c) => s.Count++);
                });

                public static void Captured(Context<Model> cx, WeakEntity<Model> other) => cx.Spawn(async (weak, app) =>
                {
                    await Task.Yield();
                    other.{|GPX4002:Update|}(app, (s, c) => s.Count++);
                });
            }
            """));

        t.Test("regress/the own weak handle is reported in a body with an await foreach over ConfigureAwait(false)", () => Verify.Diagnostics(Model + """
            static class Feed
            {
                public static async IAsyncEnumerable<int> Items() { await Task.Yield(); yield return 1; }
            }

            static class Probe
            {
                public static void Configured(Context<Model> cx) => cx.Spawn(async (weak, app) =>
                {
                    await Task.Yield();
                    weak.{|GPX4002:Update|}(app, (s, c) => s.Count++);
                    await foreach (var i in Feed.Items().ConfigureAwait(false)) { }
                });

                public static void Plain(Context<Model> cx) => cx.Spawn(async (weak, app) =>
                {
                    await Task.Yield();
                    weak.Update(app, (s, c) => s.Count++);
                    await foreach (var i in Feed.Items().ConfigureAwait(true)) { }
                });
            }
            """));

        t.Test("lambdas made after the await are followed: inline (ForEach), deferred (Defer) and stored ones", () => Verify.Diagnostics(Model + """
            static class Probe
            {
                public static void Check(App root, WeakEntity<Model> w, List<int> items) => root.Spawn(async app =>
                {
                    await Task.Yield();
                    items.ForEach(i => w.{|GPX4002:Update|}(app, (s, c) => s.Count += i));
                    app.Defer(a => w.{|GPX4002:Update|}(a, (s, c) => s.Count++));
                    Func<int> read = () => w.{|GPX4002:Read|}(app, (s, a) => s.Count);
                    items.ForEach(i => { if (w.Upgrade() is not null) w.Update(app, (s, c) => s.Count += i); });
                });
            }
            """));

        t.Test("lambdas made before the await, off-thread work, nested Spawn bodies and the own handle in nested lambdas stay clean", () => Verify.Diagnostics(Model + """
            static class Probe
            {
                public static void Check(App root, WeakEntity<Model> w, List<int> items) => root.Spawn(async app =>
                {
                    items.ForEach(i => w.Update(app, (s, c) => s.Count += i));
                    await Task.Yield();
                    _ = Task.Run(() => w.{|GPX3001:Update|}(app, (s, c) => s.Count++));
                    app.Spawn(async a => w.Update(a, (s, c) => s.Count++));
                });

                public static void Own(Context<Model> cx, List<int> items) => cx.Spawn(async (weak, app) =>
                {
                    await Task.Yield();
                    items.ForEach(i => weak.Update(app, (s, c) => s.Count += i));
                });
            }
            """));

        // R13 review 5, minor 11: a local function called after the await runs after it, but its body was not followed.
        t.Test("a local function called after the await is followed; a check inside it or at every call site guards it", () => Verify.Diagnostics(Model + """
            static class Probe
            {
                public static void Check(App root, WeakEntity<Model> w) => root.Spawn(async a =>
                {
                    Before();
                    await a.BackgroundExecutor.Timer(TimeSpan.FromSeconds(1));
                    Bump();
                    Action later = Read;
                    if (w.Upgrade() is null) return;
                    GuardedAtCall();

                    void Bump() => w.{|GPX4002:Update|}(a, (s, c) => s.Count++);
                    void Read() => _ = w.{|GPX4002:Read|}(a, (s, app) => s.Count);
                    void Before() => w.Update(a, (s, c) => s.Count++);
                    void GuardedAtCall() => w.Update(a, (s, c) => s.Count++);
                });

                public static void Inside(App root, WeakEntity<Model> w) => root.Spawn(async a =>
                {
                    await Task.Yield();
                    Bump();
                    void Bump() { if (w.Upgrade() is not null) w.Update(a, (s, c) => s.Count++); }
                });
            }
            """));

        t.Test("blind spot: a named async method called from Spawn is not analysed", () => Verify.Diagnostics(Model + """
            static class Probe
            {
                static async Task Work(WeakEntity<Model> weak, App app)
                {
                    await Task.Yield();
                    weak.Update(app, (s, c) => s.Count++);
                }

                public static void Check(Context<Model> cx) => cx.Spawn((weak, app) => Work(weak, app));
            }
            """));

        t.Test("adversarial rewrites keep every report", () => ThreadVariants.Check(Model + """
            static class Probe
            {
                public static void Check(App root, WeakEntity<Model> weak) => root.Spawn(async app =>
                {
                    await Task.Delay(1);
                    weak.{|GPX4002:Update|}(app, (s, c) => s.Count++);
                    weak?.{|GPX4002:Read|}(app, (s, a) => s.Count);
                });
            }
            """.Replace("await Task.Delay(1);", "await Task.{|GPX4004:Delay|}(1);"), ["weak", "app", "root"]));

        // Evidence for exempting the entity-scoped Spawn's own weak handle: releasing the entity cancels its Spawn scope in the same
        // synchronous call, and a cancelled scope drops every later continuation, so the code after the await never runs.
        t.Group("runtime", t =>
        {
            t.Test("an entity-scoped Spawn body never resumes after its entity is released, during a timer or a plain task", () =>
            {
                foreach (var timer in new[] { true, false })
                {
                    using var cx = TestAppContext.New(seed: 7);
                    var e = cx.New(() => new Counter());
                    var gate = new TaskCompletionSource<int>();
                    bool resumed = false;
                    Task? task = null;
                    cx.Update(app => e.Update(app, (c, ecx) => task = ecx.Spawn(async (weak, acx) =>
                    {
                        if (timer) await acx.BackgroundExecutor.Timer(TimeSpan.FromSeconds(1));
                        else await gate.Task;
                        resumed = true;
                        weak.Update(acx, (cc, _) => cc.Count++);
                    })));
                    cx.RunUntilParked();
                    cx.Update(app => e.Release(app));
                    gate.SetResult(1);
                    cx.AdvanceClock(TimeSpan.FromSeconds(2));
                    cx.RunUntilParked();
                    Assert.True(!resumed && task!.IsCanceled, $"timer={timer}: resumed={resumed}, status={task!.Status}");
                }
            });

            t.Test("an App.Spawn body resumes after the release and a weak Update there throws", () =>
            {
                using var cx = TestAppContext.New(seed: 7);
                cx.FailOnSpawnFault = false;
                var e = cx.New(() => new Counter());
                var weak = e.Downgrade();
                var gate = new TaskCompletionSource<int>();
                var task = cx.App.Spawn(async app => { await gate.Task; weak.Update(app, (c, _) => c.Count++); });
                cx.RunUntilParked();
                cx.Update(app => e.Release(app));
                gate.SetResult(1);
                cx.RunUntilParked();
                Assert.True(task.Exception?.InnerException is EntityReleasedException, task.Status + " " + task.Exception);
            });

            t.Test("a finally block of an entity-scoped Spawn body runs after the release, where a weak Update throws", () =>
            {
                using var cx = TestAppContext.New(seed: 7);
                cx.FailOnSpawnFault = false;
                var e = cx.New(() => new Counter());
                Exception? thrown = null;
                cx.Update(app => e.Update(app, (c, ecx) => ecx.Spawn(async (weak, acx) =>
                {
                    try { await acx.BackgroundExecutor.Timer(TimeSpan.FromSeconds(1)); }
                    finally
                    {
                        try { weak.Update(acx, (cc, _) => cc.Count++); }
                        catch (Exception error) { thrown = error; }
                    }
                })));
                cx.RunUntilParked();
                cx.Update(app => e.Release(app));
                cx.RunUntilParked();
                Assert.True(thrown is EntityReleasedException, "finally ran with " + (thrown?.GetType().Name ?? "no exception"));
            });
        });
    });

    sealed class Counter { public int Count; }
}
