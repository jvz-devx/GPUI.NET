using Gpx.Headless;
using Gpx.Testing;
using Microsoft.CodeAnalysis;

namespace Gpx.Analyzers.Tests;

/// <summary>GPX0001 on a lambda that is not async but drops a task: <c>OnClick((e, w, app) =&gt; SaveAsync())</c> binds to the
/// Action overload, so the task and its fault are lost (R12-GUARDS, Gpx.Core.Tests "hazards/GPX0001"). The ValueTask form hits the
/// guard overload instead and gets CS0619 only.</summary>
public static class Gpx0001DiscardTests
{
    internal static readonly string OnClick = """
    using Gpx;

    static class Probe
    {
        static Task SaveAsync() => Task.CompletedTask;

        public static Div Check() => Ui.Div().OnClick((_, _, _) => {|GPX0001:SaveAsync()|});
    }
    """;

    internal static readonly string Listener = """
    using Gpx;

    static class Probe
    {
        static Task SaveAsync() => Task.CompletedTask;

        public static Action<ClickEvent, Window, App> Check(Context<object> context) => context.Listener<ClickEvent>((_, _, _, _) => {|GPX0001:SaveAsync()|});
    }
    """;

    internal static readonly string Clean = """
    using Gpx;

    static class Probe
    {
        static Task SaveAsync() => Task.CompletedTask;

        public static void Check(Entity<object> entity, App app, Context<object> context)
        {
            Ui.Div().OnClick((_, _, a) => a.Spawn(async _ => await SaveAsync()));
            context.Listener<ClickEvent>((_, _, owner, _) => owner.Prompt(PromptLevel.Warning, "Save?", null, PromptButton.Ok("Save")));
            Ui.Div().OnClick((_, _, _) => _ = SaveAsync());
            Task saved = entity.Update(app, (state, cx) => SaveAsync());
            Ui.Div().OnClick((_, _, _) => SaveAsync().Wait());
        }
    }
    """;

    public static void Register(TestRegistry t) => t.Group("GPX0001/discarded task", t =>
    {
        t.Test("a Task-returning expression lambda bound to OnClick is reported on the call; the fix awaits the task in app.Spawn", () => Verify.CodeFix(OnClick, """
            using Gpx;

            static class Probe
            {
                static Task SaveAsync() => Task.CompletedTask;

                public static Div Check() => Ui.Div().OnClick((_, _, app) => { var pending = SaveAsync(); app.Spawn(async _ => await pending); });
            }
            """));

        t.Test("the same lambda bound to a Context listener is fixed with cx.Spawn", () => Verify.CodeFix(Listener, """
            using Gpx;

            static class Probe
            {
                static Task SaveAsync() => Task.CompletedTask;

                public static Action<ClickEvent, Window, App> Check(Context<object> context) => context.Listener<ClickEvent>((_, _, _, cx) => { var pending = SaveAsync(); cx.Spawn(async (_, _) => await pending); });
            }
            """));

        // R13 review 5, minor 13: ConfiguredTaskAwaitable is not task-like, so `=> SaveAsync().ConfigureAwait(false)` dropped the task
        // unseen.
        t.Test("a task dropped through ConfigureAwait is reported; the fix awaits it in app.Spawn", () => Verify.CodeFix("""
            using Gpx;

            static class Probe
            {
                static Task SaveAsync() => Task.CompletedTask;

                public static Div Check() => Ui.Div().OnClick((_, _, _) => {|GPX0001:SaveAsync().ConfigureAwait(false)|});
            }
            """, """
            using Gpx;

            static class Probe
            {
                static Task SaveAsync() => Task.CompletedTask;

                public static Div Check() => Ui.Div().OnClick((_, _, app) => { var pending = SaveAsync().ConfigureAwait(false); app.Spawn(async _ => await pending); });
            }
            """));

        t.Test("ConfigureAwait on a ValueTask is reported too; on Gpx's own Spawn task it is not", () => Verify.Diagnostics("""
            using Gpx;

            static class Probe
            {
                static ValueTask<int> CountAsync() => new(1);

                public static Div Counted() => Ui.Div().OnClick((_, _, _) => {|GPX0001:CountAsync().ConfigureAwait(false)|});
                public static Div Spawned() => Ui.Div().OnClick((_, _, a) => a.Spawn(async _ => await Task.Yield()).ConfigureAwait(false));
            }
            """));

        t.Test("the R12 hazard repro: the OnClick lambda is reported, the delegate stored in a local is a blind spot", () => Verify.Diagnostics("""
            using Gpx;

            static class Probe
            {
                static Task FailAsync() => Task.FromException(new InvalidOperationException("lost"));

                public static Div Build()
                {
                    Action<ClickEvent, Window, App> bound = (_, _, _) => FailAsync();
                    bound(null!, null!, null!);
                    return Ui.Div().Id("save").OnClick((_, _, _) => {|GPX0001:FailAsync()|});
                }
            }
            """));

        t.Test("not reported: Gpx's own tasks (Spawn, Prompt), an explicit discard, a task Update<R> returns, and a blocking Wait", () => Verify.Diagnostics(Clean));

        t.Test("a ValueTask-returning expression lambda binds to the guard: CS0619 only, never GPX0001", () => Verify.Diagnostics("""
            using Gpx;

            static class Probe
            {
                static ValueTask SaveAsync() => ValueTask.CompletedTask;

                public static Div Check() => {|CS0619:Ui.Div().OnClick((_, _, _) => SaveAsync())|};
            }
            """));

        t.Test("a Task-returning method group cannot bind to OnClick at all (CS0407), so there is nothing for GPX0001 to report", () =>
        {
            var diagnostics = Compiler.Diagnostics(Compiler.Compile("""
                using Gpx;

                static class Probe
                {
                    static Task Save(ClickEvent e, Window w, App app) => Task.CompletedTask;

                    public static Div Check() => Ui.Div().OnClick(Save);
                }
                """));
            Assert.Equal("CS0407", string.Join(", ", diagnostics.Select(d => d.Id)), string.Join("\n", diagnostics.Select(Compiler.Describe)));
        });

        t.Test("runtime: before the fix the task's fault is lost; after it, Spawn reports the fault", () =>
        {
            const string source = """
                using Gpx;

                static class Probe
                {
                    static Task Fail(Action<string> log)
                    {
                        log("called");
                        return Task.FromException(new InvalidOperationException("lost"));
                    }

                    public static void Act(App app, Action<string> log) => app.Defer(a => Fail(log));
                }
                """;
            var document = Verify.FixAll(Verify.Document(source), out int applied);
            Assert.True(applied > 0, "no code fix was offered");
            var before = Drive(Compiler.Compile(source));
            var after = Drive(document.Project.GetCompilationAsync().GetAwaiter().GetResult()!);
            Assert.Equal("callback returned, called, parked", string.Join(", ", before), "before the fix");
            Assert.Equal("callback returned, called, RunUntilParked threw InvalidOperationException: lost, parked", string.Join(", ", after), "after the fix");
        });
    });

    static List<string> Drive(Compilation compilation)
    {
        using var cx = TestAppContext.New();
        var log = new List<string>();
        cx.Update(app =>
        {
            Runtime.Invoke(compilation, "Act", app, (Action<string>)log.Add);
            log.Add("callback returned");
        });
        try { cx.RunUntilParked(); }
        catch (Exception error) { log.Add($"RunUntilParked threw {error.GetType().Name}: {error.Message}"); }
        log.Add("parked");
        return log;
    }
}
