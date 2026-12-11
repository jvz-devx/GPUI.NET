using Gpx.Testing;

namespace Gpx.Analyzers.Tests;

/// <summary>GPX4004: <c>Task.Delay</c>/<c>Task.Run</c> awaited in a Spawn body. The fix uses the body's App parameter:
/// <c>app.BackgroundExecutor.Timer</c>/<c>Run</c>. Repeating ticks (a loop, or a body that restarts its own Spawn) are left alone.</summary>
public static class Gpx4004Tests
{
    const string Model = """
        using Gpx;

        sealed class Model { public int Count; }

        """;

    public static void Register(TestRegistry t) => t.Group("GPX4004", t =>
    {
        t.Test("Delay(int) gets TimeSpan.FromMilliseconds, Delay(TimeSpan) and Run(f) keep their argument", () => Verify.CodeFix(Model + """
            static class Probe
            {
                public static void Check(Context<Model> cx, TimeSpan wait) => cx.Spawn(async (weak, app) =>
                {
                    await Task.{|GPX4004:Delay|}(500);
                    await Task.{|GPX4004:Delay|}(wait).ConfigureAwait(true);
                    int sum = await Task.{|GPX4004:Run|}(() => 1 + 2);
                    weak.TryUpdate(app, (s, c) => s.Count = sum);
                });
            }
            """, Model + """
            static class Probe
            {
                public static void Check(Context<Model> cx, TimeSpan wait) => cx.Spawn(async (weak, app) =>
                {
                    await app.BackgroundExecutor.Timer(TimeSpan.FromMilliseconds(500));
                    await app.BackgroundExecutor.Timer(wait).ConfigureAwait(true);
                    int sum = await app.BackgroundExecutor.Run(() => 1 + 2);
                    weak.TryUpdate(app, (s, c) => s.Count = sum);
                });
            }
            """));

        t.Test("FixAll renames a discard App parameter once", () => ThreadFixAll.Document<Gpx.Analyzers.CodeFixes.UseBackgroundExecutorCodeFix>(Model + """
            static class Probe
            {
                public static void Check(Context<Model> cx) => cx.Spawn(async (weak, _) =>
                {
                    await Task.{|GPX4004:Delay|}(1);
                    await Task.{|GPX4004:Run|}(() => { });
                });
            }
            """, Model + """
            static class Probe
            {
                public static void Check(Context<Model> cx) => cx.Spawn(async (weak, app) =>
                {
                    await app.BackgroundExecutor.Timer(TimeSpan.FromMilliseconds(1));
                    await app.BackgroundExecutor.Run(() => { });
                });
            }
            """));

        t.Test("CancellationToken overloads are reported without a fix", () => Verify.NoCodeFix(Model + """
            static class Probe
            {
                public static void Check(App app, CancellationToken token) => app.Spawn(async a =>
                {
                    await Task.{|GPX4004:Delay|}(10, token);
                    await Task.{|GPX4004:Run|}(() => { }, token);
                });
            }
            """));

        t.Test("loops, self-rescheduling bodies, unawaited and stored tasks and other lambdas stay clean", () => Verify.Diagnostics(Model + """
            sealed class Blink
            {
                public void Schedule(Context<Model> cx, TimeSpan interval) => cx.Spawn(async (weak, app) =>
                {
                    await Task.Delay(interval);
                    weak.TryUpdate(app, (s, c) => Schedule(c, interval));
                });

                public void Loop(App app) => app.Spawn(async a =>
                {
                    while (true) await Task.Delay(16);
                });

                public void Other(App app)
                {
                    app.Spawn(async a =>
                    {
                        var pending = Task.Delay(5);
                        await pending;
                        await Task.WhenAny(Task.Delay(1), a.BackgroundExecutor.Timer(TimeSpan.Zero));
                    });
                    Func<Task> later = async () => await Task.Delay(1);
                }
            }
            """));

        t.Test("adversarial rewrites keep every report", () => ThreadVariants.Check(Model + """
            static class Probe
            {
                public static void Check(App app) => app.Spawn(async a =>
                {
                    await Task.{|GPX4004:Delay|}(TimeSpan.FromSeconds(1));
                    _ = await Task.{|GPX4004:Run|}(() => 1);
                    await a.BackgroundExecutor.Timer(TimeSpan.FromSeconds(1));
                });
            }
            """, ["app", "a"]));
    });
}
