using Gpx.Testing;

namespace Gpx.Analyzers.Tests;

/// <summary>The R10-THREAD break-it table: five misuse variants per rule (GPX3001-GPX3003, GPX4001-GPX4004), each with the rules it
/// must fire. An empty set is a known gap, listed in the rule's docs/ANALYZERS.md section. A change that closes a gap updates its row;
/// a change that opens one fails here.</summary>
public static class ThreadBreakItTests
{
    const string Head = """
        using Gpx;

        sealed class Model { public int Count; }

        """;

    static readonly (string Name, string Expected, string Body)[] Cases =
    [
        ("3001-1 delegate stored in a local first", "GPX3001", "static class P { static void M(Entity<Model> store, App app) { Func<int> f = () => store.Read(app).Count; Task.Run(f); } }"),
        ("3001-2 state argument cast back to App", "GPX3001", "static class P { static void M(App app) { ThreadPool.QueueUserWorkItem(static s => ((App)s!).RefreshWindows(), app); } }"),
        ("3001-3 method group into new Thread", "GPX3001", "static class P { static Window W = null!; static void Worker() => W.Refresh(); static void M() => new Thread(Worker).Start(); }"),
        ("3001-4 StartNew LongRunning", "GPX3001", "static class P { static void M(Entity<Model> store, App app) => Task.Factory.StartNew(() => store.Notify(app), TaskCreationOptions.LongRunning); }"),
        ("3001-5 helper in another class (gap)", "", "static class H { public static void Go(App app) => app.RefreshWindows(); } static class P { static void M(App app) => app.BackgroundExecutor.Run(() => H.Go(app)); }"),

        ("3002-1 plain", "GPX3002", "static class P { static void M(Context<Model> cx) => cx.Spawn(async (weak, app) => { await Task.Yield(); await Task.CompletedTask.ConfigureAwait(false); app.RefreshWindows(); }); }"),
        ("3002-2 one branch", "GPX3002", "static class P { static void M(App root, bool b) => root.Spawn(async app => { if (b) await Task.CompletedTask.ConfigureAwait(false); else await Task.Yield(); app.RefreshWindows(); }); }"),
        ("3002-3 named argument", "GPX3002", "static class P { static void M(App root) => root.Spawn(async app => { await Task.CompletedTask.ConfigureAwait(continueOnCapturedContext: false); app.RefreshWindows(); }); }"),
        ("3002-4 awaitable stored in a local", "GPX3002", "static class P { static void M(App root) => root.Spawn(async app => { var t = Task.CompletedTask.ConfigureAwait(false); await t; app.RefreshWindows(); }); }"),
        ("3002-5 ForceYielding only", "GPX3002", "static class P { static void M(App root) => root.Spawn(async app => { await Task.CompletedTask.ConfigureAwait(ConfigureAwaitOptions.ForceYielding); app.RefreshWindows(); }); }"),

        ("3003-1 Wait in Render (the Spawn in Render is also GPX6007)", "GPX3003,GPX6007", "sealed class V : IRender<V> { public IIntoElement Render(Window w, Context<V> cx) { cx.Spawn(async (weak, app) => { await Task.Yield(); }).Wait(); return Ui.Div(); } }"),
        ("3003-2 WaitAll array in OnClick", "GPX3003", "static class P { static Div M(App root) => Ui.Div().Id(\"x\").OnClick((e, w, app) => Task.WaitAll(new[] { app.Spawn(async a => await Task.Yield()) })); }"),
        ("3003-3 adjacent local GetResult", "GPX3003", "static class P { static void M(App app) { var t = app.Spawn(async a => { await Task.Yield(); return 1; }); t.GetAwaiter().GetResult(); } }"),
        ("3003-4 task in a field, Result elsewhere (gap)", "", "sealed class P { Task<int>? _t; void Start(App app) => _t = app.Spawn(async a => { await Task.Yield(); return 1; }); int Get() => _t!.Result; }"),
        ("3003-5 Timer Wait outside callbacks (gap by design)", "", "static class P { static void M(App app) => app.BackgroundExecutor.Timer(TimeSpan.FromSeconds(1)).Wait(); }"),

        ("4001-1 captured context", "GPX4001", "static class P { static void M(Context<Model> cx) => cx.Spawn(async (weak, app) => { await Task.Yield(); cx.Notify(); }); }"),
        ("4001-2 this write in own Spawn (the Spawn in Render is also GPX6007)", "GPX4001,GPX6007", "sealed class V : IRender<V> { int n; public IIntoElement Render(Window w, Context<V> cx) { cx.Spawn(async (weak, app) => { await Task.Yield(); n++; }); return Ui.Div(); } }"),
        ("4001-3 leased state write", "GPX4001", "static class P { static void M(App root, Entity<Model> e) => e.Update(root, (model, cx) => cx.Spawn(async (weak, app) => { await Task.Yield(); model.Count = 1; })); }"),
        ("4001-4 leased state read only (gap by design)", "", "static class P { static void M(App root, Entity<Model> e) => e.Update(root, (model, cx) => cx.Spawn(async (weak, app) => { await Task.Yield(); var n = model.Count; })); }"),
        ("4001-5 leased state mutated by a helper (gap)", "", "static class P { static void Bump(Model m) => m.Count++; static void M(App root, Entity<Model> e) => e.Update(root, (model, cx) => cx.Spawn(async (weak, app) => { await Task.Yield(); Bump(model); })); }"),

        ("4002-1 App.Spawn captured weak", "GPX4002", "static class P { static void M(App root, WeakEntity<Model> w) => root.Spawn(async app => { await Task.Yield(); w.Update(app, (s, c) => s.Count++); }); }"),
        ("4002-2 other weak in Context.Spawn", "GPX4002", "static class P { static void M(Context<Model> cx, WeakEntity<Model> other) => cx.Spawn(async (weak, app) => { await Task.Yield(); other.Update(app, (s, c) => s.Count++); }); }"),
        ("4002-3 own weak in finally", "GPX4002", "static class P { static void M(Context<Model> cx) => cx.Spawn(async (weak, app) => { try { await Task.Yield(); } finally { weak.Update(app, (s, c) => s.Count++); } }); }"),
        ("4002-4 local alias of a captured weak", "GPX4002", "static class P { static void M(App root, WeakEntity<Model> w) => root.Spawn(async app => { var w2 = w; await Task.Yield(); w2.Update(app, (s, c) => s.Count++); }); }"),
        ("4002-5 inside a nested lambda after the await", "GPX4002", "static class P { static void M(App root, WeakEntity<Model> w, List<int> items) => root.Spawn(async app => { await Task.Yield(); items.ForEach(i => w.Update(app, (s, c) => s.Count += i)); }); }"),

        ("4003-1 captured entity", "GPX4003", "static class P { static void M(App root, Entity<Model> e) => root.Spawn(async app => { await Task.Yield(); e.Update(app, (s, c) => s.Count++); }); }"),
        ("4003-2 window Focus", "GPX4003", "static class P { static void M(App root, Window w) => root.Spawn(async app => { await Task.Yield(); w.Focus(null); }); }"),
        ("4003-3 guard only before the await", "GPX4003", "static class P { static void M(App root, WindowHandle<V> h) => root.Spawn(async app => { if (!h.IsOpen) return; await Task.Yield(); h.Update(app, (v, w, c) => { }); }); } sealed class V : IRender<V> { public IIntoElement Render(Window w, Context<V> cx) => Ui.Div(); }"),
        ("4003-4 field entity", "GPX4003", "sealed class P(Entity<Model> e) { void M(App root) => root.Spawn(async app => { await Task.Yield(); e.Update(app, (s, c) => s.Count++); }); }"),
        ("4003-5 upgraded into a body local before the await", "GPX4003", "static class P { static void M(App root, WeakEntity<Model> w) => root.Spawn(async app => { var e = w.Upgrade(); if (e is null) return; await Task.Yield(); e.Update(app, (s, c) => s.Count++); }); }"),

        ("4004-1 Delay", "GPX4004", "static class P { static void M(Context<Model> cx) => cx.Spawn(async (weak, app) => { await Task.Delay(100); }); }"),
        ("4004-2 Delay with token", "GPX4004", "static class P { static void M(Context<Model> cx, CancellationToken t) => cx.Spawn(async (weak, app) => { await Task.Delay(TimeSpan.FromSeconds(1), t); }); }"),
        ("4004-3 Run", "GPX4004", "static class P { static int Compute() => 1; static void M(Context<Model> cx) => cx.Spawn(async (weak, app) => { var n = await Task.Run(Compute); }); }"),
        ("4004-4 Delay in a loop (gap by design)", "", "static class P { static void M(Context<Model> cx) => cx.Spawn(async (weak, app) => { while (true) await Task.Delay(100); }); }"),
        ("4004-5 Delay inside WhenAll (gap)", "", "static class P { static void M(Context<Model> cx) => cx.Spawn(async (weak, app) => { await Task.WhenAll(Task.Delay(1), Task.CompletedTask); }); }"),
    ];

    public static void Register(TestRegistry t) => t.Test("R10-THREAD break-it: each misuse variant fires its rules, and each known gap stays a listed gap", () =>
    {
        var wrong = new List<string>();
        foreach (var (name, expected, body) in Cases)
        {
            var diagnostics = Compiler.Diagnostics(Compiler.Compile(Head + body));
            var errors = diagnostics.Where(d => !Compiler.IsRule(d.Id)).Select(Compiler.Describe).ToList();
            var fired = string.Join(",", diagnostics.Where(d => Compiler.IsRule(d.Id)).Select(d => d.Id).Distinct().OrderBy(x => x, StringComparer.Ordinal));
            if (errors.Count > 0 || fired != expected) wrong.Add($"{name}: expected [{expected}], fired [{fired}] {string.Join(" | ", errors)}");
        }
        Assert.True(wrong.Count == 0, "\n  " + string.Join("\n  ", wrong));
    });
}
