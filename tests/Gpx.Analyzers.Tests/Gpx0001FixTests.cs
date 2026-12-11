using Gpx.Headless;
using Gpx.Testing;
using Microsoft.CodeAnalysis;

namespace Gpx.Analyzers.Tests;

/// <summary>The GPX0001 code fix keeps the part of the callback that ran inside it (the statements before the first await and the
/// awaited expression) and moves only the rest into Spawn. It is offered only when the moved code cannot touch what is valid during the
/// callback alone. The runtime tests run each probe before and after the fix on a headless app and compare the order of effects,
/// including the three differences the fix keeps on purpose (docs/ANALYZERS.md, "The code fix").</summary>
public static class Gpx0001FixTests
{
    public static void Register(TestRegistry t) => t.Group("GPX0001/fix", t =>
    {
        t.Test("the statements before the first await and the awaited call stay in the Update callback; the rest moves into cx.Spawn", () => Verify.CodeFix("""
            using Gpx;

            sealed class Counter { public int Count; public Task SaveAsync() => Task.CompletedTask; }

            static class Probe
            {
                static void Log(string text) { }

                public static void Run(Entity<Counter> counter, App app) =>
                    counter.Update(app, (Action<Counter, Context<Counter>>)({|GPX0001:async|} (state, cx) =>
                    {
                        state.Count++;
                        cx.Notify();
                        await state.SaveAsync();
                        Log("saved");
                    }));
            }
            """, """
            using Gpx;

            sealed class Counter { public int Count; public Task SaveAsync() => Task.CompletedTask; }

            static class Probe
            {
                static void Log(string text) { }

                public static void Run(Entity<Counter> counter, App app) =>
                    counter.Update(app, (Action<Counter, Context<Counter>>)((state, cx) =>
                    {
                        state.Count++;
                        cx.Notify();
                        var pending = state.SaveAsync();
                        cx.Spawn(async (_, _) =>
                        {
                            await pending;
                            Log("saved");
                        });
                    }));
            }
            """));

        t.Test("an awaited result assigned to a local moves with the code that uses it", () => Verify.CodeFix("""
            using Gpx;

            static class Probe
            {
                static void Log(string text) { }
                static Task<string> LoadAsync() => Task.FromResult("");

                public static void Check() => Ui.Div().OnClick((Action<ClickEvent, Window, App>)({|GPX0001:async|} (e, w, app) => { Log("clicked"); var text = await LoadAsync(); Log(text); }));
            }
            """, """
            using Gpx;

            static class Probe
            {
                static void Log(string text) { }
                static Task<string> LoadAsync() => Task.FromResult("");

                public static void Check() => Ui.Div().OnClick((Action<ClickEvent, Window, App>)((e, w, app) => { Log("clicked"); var pending = LoadAsync(); app.Spawn(async _ => { var text = await pending; Log(text); }); }));
            }
            """));

        foreach (var (name, body) in NotFixable)
            t.Test($"no fix: {name}", () => Verify.NoCodeFix($$"""
                using Gpx;
                using System.Runtime.CompilerServices;

                sealed class Counter { public int Count; }
                struct Later { public TaskAwaiter GetAwaiter() => Task.CompletedTask.GetAwaiter(); }

                static class Probe
                {
                    static void Log(string text) { }

                    public static void Run(Entity<Counter> counter, App app) =>
                        counter.Update(app, (Action<Counter, Context<Counter>>)({|GPX0001:async|} (state, cx) => { {{body}} }));
                }
                """));

        t.Test("no fix: an early return before the await, when the callback has to return the Spawn task", () => Verify.NoCodeFix("""
            using Gpx;

            static class Probe
            {
                public static void Run(Entity<object> entity, App app) =>
                    _ = entity.Update<Task>(app, {|GPX0001:async|} (state, cx) => { if (state is string) return; await Task.Yield(); });
            }
            """));

        t.Test("no fix: the code after the await uses the click's Window", () => Verify.NoCodeFix("""
            using Gpx;

            static class Probe
            {
                static void Log(string text) { }

                public static void Check() => Ui.Div().OnClick((Action<ClickEvent, Window, App>)({|GPX0001:async|} (e, w, app) => { await Task.Yield(); Log(w.ToString()!); }));
            }
            """));

        t.Group("runtime", t =>
        {
            t.Test("await Task.Yield in Update: same order before and after; the prefix runs leased, the rest after the callback", () =>
            {
                var (before, after) = BeforeAndAfter(UpdateProbe("log(\"prefix\");", "await Task.Yield();", "log(\"tail\");"));
                string[] expected = ["prefix (leased)", "callback returned", "tail", "parked"];
                Assert.Equal(string.Join(", ", expected), string.Join(", ", before), "before the fix");
                Assert.Equal(string.Join(", ", expected), string.Join(", ", after), "after the fix");
            });

            t.Test("await Task.Yield in App.Defer: same order before and after", () =>
            {
                var (before, after) = BeforeAndAfter("""
                    using Gpx;

                    static class Probe
                    {
                        public static void Act(Entity<object> entity, App app, Action<string> log) =>
                            app.Defer((Action<App>)(async a =>
                            {
                                log("prefix");
                                await Task.Yield();
                                log("tail");
                            }));
                    }
                    """);
                string[] expected = ["callback returned", "prefix", "tail", "parked"];
                Assert.Equal(string.Join(", ", expected), string.Join(", ", before), "before the fix");
                Assert.Equal(string.Join(", ", expected), string.Join(", ", after), "after the fix");
            });

            t.Test("difference 1: an already completed task ran the rest inside the callback; after the fix it runs after it", () =>
            {
                var (before, after) = BeforeAndAfter(UpdateProbe("log(\"prefix\");", "await Task.CompletedTask;", "log(\"tail\");"));
                Assert.Equal("prefix (leased), tail (leased), callback returned, parked", string.Join(", ", before), "before the fix");
                Assert.Equal("prefix (leased), callback returned, tail, parked", string.Join(", ", after), "after the fix");
            });

            t.Test("difference 2: releasing the entity before the rest runs cancels it after the fix; before, it ran on the released entity", () =>
            {
                var (before, after) = BeforeAndAfter(UpdateProbe("log(\"prefix\");", "await Task.Yield();", "log(\"tail\");"), release: true);
                Assert.Equal("prefix (leased), callback returned, tail (released), parked", string.Join(", ", before), "before the fix");
                Assert.Equal("prefix (leased), callback returned, parked", string.Join(", ", after), "after the fix");
            });

            t.Test("difference 3: an exception before the await reached the dispatcher (async void); after the fix it is thrown by Update", () =>
            {
                var (before, after) = BeforeAndAfter(UpdateProbe("log(\"prefix\"); Fail();", "await Task.Yield();", "log(\"tail\");"));
                Assert.Equal("prefix (leased), callback returned, RunUntilParked threw InvalidOperationException: boom, parked", string.Join(", ", before), "before the fix");
                Assert.Equal("prefix (leased), Update threw InvalidOperationException: boom, parked", string.Join(", ", after), "after the fix");
            });
        });
    });

    /// <summary>Bodies of an Update callback whose GPX0001 gets no fix, by reason.</summary>
    static readonly (string Name, string Body)[] NotFixable =
    [
        ("the code after the await reads the leased state", "await Task.Yield(); state.Count++;"),
        ("the code after the await notifies through the callback's Context", "await Task.Yield(); cx.Notify();"),
        ("the code after the await uses a local computed from the state", "var s = state; await Task.Yield(); s.Count++;"),
        ("the first await is inside an if", "if (state.Count > 0) await Task.Yield(); Log(\"x\");"),
        ("the first await is inside a larger expression", "Log((await Task.FromResult(1)).ToString());"),
        ("the awaited value is not a Task, ValueTask or Task.Yield", "await new Later(); Log(\"x\");"),
        ("the first await is an await using", "await using var d = new MemoryStream(); Log(\"x\");"),
    ];

    /// <summary>A probe whose Act runs an async Update callback (cast to the synchronous overload, so it compiles before the fix).</summary>
    static string UpdateProbe(string prefix, string first, string tail) => $$"""
        using Gpx;

        static class Probe
        {
            static void Fail() => throw new InvalidOperationException("boom");

            public static void Act(Entity<object> entity, App app, Action<string> log) =>
                entity.Update(app, (Action<object, Context<object>>)(async (state, cx) =>
                {
                    {{prefix}}
                    {{first}}
                    {{tail}}
                }));
        }
        """;

    /// <summary>Runs the probe as written and after the code fix (which must apply), each on a fresh headless app.</summary>
    static (List<string> Before, List<string> After) BeforeAndAfter(string source, bool release = false)
    {
        var document = Verify.FixAll(Verify.Document(source), out int applied);
        Assert.True(applied > 0, "no code fix was offered");
        var fixedCompilation = document.Project.GetCompilationAsync().GetAwaiter().GetResult()!;
        return (Drive(Compiler.Compile(source), release), Drive(fixedCompilation, release));
    }

    /// <summary>Calls Probe.Act inside an app update, optionally releases the entity, then runs the app until it is parked. Each log line
    /// records whether the entity was leased or released at that moment.</summary>
    static List<string> Drive(Compilation compilation, bool release)
    {
        using var cx = TestAppContext.New();
        var entity = cx.New(() => new object());
        var log = new List<string>();
        void Log(string text) => log.Add(text + Lease(cx, entity));
        try
        {
            cx.Update(app =>
            {
                Runtime.Invoke(compilation, "Act", entity, app, (Action<string>)Log);
                log.Add("callback returned");
            });
        }
        catch (Exception error) { log.Add($"Update threw {error.GetType().Name}: {error.Message}"); }
        if (release) cx.Update(app => entity.Release(app));
        try { cx.RunUntilParked(); }
        catch (Exception error) { log.Add($"RunUntilParked threw {error.GetType().Name}: {error.Message}"); }
        log.Add("parked");
        return log;
    }

    static string Lease(TestAppContext cx, Entity<object> entity)
    {
        try
        {
            entity.Update(cx.App, (_, _) => { });
            return "";
        }
        catch (EntityAlreadyBorrowedException) { return " (leased)"; }
        catch (EntityReleasedException) { return " (released)"; }
    }
}
