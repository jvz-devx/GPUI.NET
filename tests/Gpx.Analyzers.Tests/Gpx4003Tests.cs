using Gpx.Testing;

namespace Gpx.Analyzers.Tests;

/// <summary>GPX4003: a captured Entity&lt;T&gt;, window handle or Window used after an await in a Spawn body without a liveness check, and
/// calls on <c>weak.Upgrade()!</c>. The fix wraps window and handle statements in an IsClosed/IsOpen check.</summary>
public static class Gpx4003Tests
{
    const string Model = """
        using Gpx;

        sealed class Model { public int Count; }
        sealed class View : IRender<View> { public IIntoElement Render(Window window, Context<View> cx) => Ui.Div(); }

        """;

    public static void Register(TestRegistry t) => t.Group("GPX4003", t =>
    {
        t.Test("a captured window, handle and FocusHandle.Focus(window) get a guard fix", () => Verify.CodeFix(Model + """
            static class Probe
            {
                public static void Check(App app, Window window, WindowHandle<View> handle, FocusHandle focus) => app.Spawn(async a =>
                {
                    await Task.Yield();
                    window.{|GPX4003:Focus|}(focus);
                    handle.{|GPX4003:Update|}(a, (v, w, c) => c.Notify());
                    focus.{|GPX4003:Focus|}(window, a);
                });
            }
            """, Model + """
            static class Probe
            {
                public static void Check(App app, Window window, WindowHandle<View> handle, FocusHandle focus) => app.Spawn(async a =>
                {
                    await Task.Yield();
                    if (!window.IsClosed) window.Focus(focus);
                    if (handle.IsOpen) handle.Update(a, (v, w, c) => c.Notify());
                    if (!window.IsClosed) focus.Focus(window, a);
                });
            }
            """));

        t.Test("FixAll guards every window statement at once", () => ThreadFixAll.Document<Gpx.Analyzers.CodeFixes.GuardOpenCodeFix>(Model + """
            static class Probe
            {
                public static void Check(App app, Window window, AnyWindowHandle handle, FocusHandle focus) => app.Spawn(async a =>
                {
                    await Task.Yield();
                    window.{|GPX4003:Focus|}(focus);
                    handle.{|GPX4003:Update|}(a, (w, c) => w.Refresh());
                });
            }
            """, Model + """
            static class Probe
            {
                public static void Check(App app, Window window, AnyWindowHandle handle, FocusHandle focus) => app.Spawn(async a =>
                {
                    await Task.Yield();
                    if (!window.IsClosed) window.Focus(focus);
                    if (handle.IsOpen) handle.Update(a, (w, c) => w.Refresh());
                });
            }
            """));

        t.Test("captured entities (parameters, locals, fields) and Upgrade()! are reported without a fix", () => Verify.NoCodeFix(Model + """
            sealed class Owner(Entity<Model> field)
            {
                public void Check(App app, Entity<Model> store, WeakEntity<Model> weak)
                {
                    var local = store;
                    app.Spawn(async a =>
                    {
                        await Task.Yield();
                        store.{|GPX4003:Update|}(a, (s, c) => s.Count++);
                        int count = local.{|GPX4003:Read|}(a).Count;
                        field.{|GPX4003:Update|}(a, (s, c) => s.Count++);
                        weak.Upgrade()!.{|GPX4003:Update|}(a, (s, c) => s.Count++);
                        bool open = store.{|GPX4003:Update|}(a, (s, c) => s.Count > 0);
                    });
                }
            }
            """));

        t.Test("checks after the await, locals created in the body and members that don't throw stay clean", () => Verify.Diagnostics(Model + """
            static class Probe
            {
                public static void Check(App app, Entity<Model> store, Window window, AnyWindowHandle handle, WeakEntity<Model> weak) => app.Spawn(async a =>
                {
                    store.Update(a, (s, c) => s.Count++);
                    await Task.Yield();
                    if (!store.IsReleased) store.Update(a, (s, c) => s.Count++);
                    if (window.IsClosed) return;
                    window.Refresh();
                    window.Focus(a.FocusHandle());
                    if (handle.IsOpen) handle.Update(a, (w, c) => { });
                    var fresh = a.New(() => new Model());
                    fresh.Update(a, (s, c) => s.Count++);
                    if (weak.Upgrade() is { } live) live.Update(a, (s, c) => s.Count++);
                    store.Notify(a);
                });
            }
            """));

        // R13 review 5, minor 11: a body local copied from a captured entity hid the captured handle.
        t.Test("a body local copied from a captured entity is reported after the await; a check of it or of the source guards it", () => Verify.Diagnostics(Model + """
            static class Probe
            {
                public static void Check(App app, Entity<Model> counter, Entity<Model> other) => app.Spawn(async a =>
                {
                    var e = counter;
                    var again = e;
                    var replaced = counter;
                    replaced = a.New(() => new Model());
                    await a.BackgroundExecutor.Timer(TimeSpan.FromSeconds(1));
                    e.{|GPX4003:Update|}(a, (s, c) => s.Count++);
                    again.{|GPX4003:Update|}(a, (s, c) => s.Count++);
                    replaced.Update(a, (s, c) => s.Count++);
                    if (!e.IsReleased) e.Update(a, (s, c) => s.Count++);
                    if (counter.IsReleased) return;
                    e.Update(a, (s, c) => s.Count++);
                });
            }
            """));

        t.Test("a check before the await does not guard a use after it", () => Verify.Diagnostics(Model + """
            static class Probe
            {
                public static void Check(App app, AnyWindowHandle handle) => app.Spawn(async a =>
                {
                    if (!handle.IsOpen) return;
                    await Task.Yield();
                    handle.{|GPX4003:Update|}(a, (w, c) => { });
                });
            }
            """));

        t.Test("a weak.Upgrade() local taken before an await and used after it is reported, also inside a lambda made after the await", () => Verify.Diagnostics(Model + """
            static class Probe
            {
                public static void Before(App root, WeakEntity<Model> w, List<int> items) => root.Spawn(async app =>
                {
                    var e = w.Upgrade();
                    if (e is null) return;
                    await Task.Yield();
                    e.{|GPX4003:Update|}(app, (s, c) => s.Count++);
                    items.ForEach(i => e.{|GPX4003:Update|}(app, (s, c) => s.Count += i));
                });

                public static void Pattern(App root, WeakEntity<Model> w) => root.Spawn(async app =>
                {
                    if (w.Upgrade() is { } e)
                    {
                        await Task.Yield();
                        int n = e.{|GPX4003:Read|}(app).Count;
                    }
                });

                public static void Stored(App root, Entity<Model> store) => root.Spawn(async app =>
                {
                    await Task.Yield();
                    Action later = () => store.{|GPX4003:Update|}(app, (s, c) => s.Count++);
                });
            }
            """));

        t.Test("an Upgrade() local taken after the await, re-taken each loop turn, checked, or from the entity-scoped Spawn's own handle stays clean", () => Verify.Diagnostics(Model + """
            static class Probe
            {
                public static void After(App root, WeakEntity<Model> w) => root.Spawn(async app =>
                {
                    await Task.Yield();
                    if (w.Upgrade() is { } e) e.Update(app, (s, c) => s.Count++);
                    var f = w.Upgrade();
                    if (f is null) return;
                    f.Update(app, (s, c) => s.Count++);
                });

                public static void Loop(App root, WeakEntity<Model> w) => root.Spawn(async app =>
                {
                    while (true)
                    {
                        var e = w.Upgrade();
                        if (e is null) break;
                        e.Update(app, (s, c) => s.Count++);
                        await app.BackgroundExecutor.Timer(TimeSpan.FromSeconds(1));
                    }
                });

                public static void Checked(App root, WeakEntity<Model> w) => root.Spawn(async app =>
                {
                    var e = w.Upgrade();
                    if (e is null) return;
                    await Task.Yield();
                    if (e.IsReleased) return;
                    e.Update(app, (s, c) => s.Count++);
                });

                public static void Own(Context<Model> cx) => cx.Spawn(async (weak, app) =>
                {
                    var e = weak.Upgrade()!;
                    await Task.Yield();
                    e.Update(app, (s, c) => s.Count++);
                });

                public static void Created(App root, Entity<Model> store) => root.Spawn(async app =>
                {
                    Action early = () => store.Update(app, (s, c) => s.Count++);
                    await Task.Yield();
                    _ = Task.Run(() => store.{|GPX3001:Update|}(app, (s, c) => s.Count++));
                });
            }
            """));

        // Releasing `counter` cancels the scope of a Spawn on counter's own context, so a read after the await cannot see it released;
        // only a catch or finally block (which runs as the cancelled await unwinds), or a different entity, can.
        t.Test("a captured handle to the entity that owns the cx.Spawn stays clean outside catch and finally; another entity is reported", () => Verify.Diagnostics(Model + """
            static class Probe
            {
                public static void Owner(Entity<Model> counter, Entity<Model> other, App app) => counter.Update(app, (s, cx) =>
                {
                    cx.Spawn(async (weak, a) =>
                    {
                        try
                        {
                            await Task.Yield();
                            counter.Read(a);
                            other.{|GPX4003:Read|}(a);
                        }
                        finally { counter.{|GPX4003:Read|}(a); }
                    });
                });
            }
            """));

        t.Test("adversarial rewrites keep every report", () => ThreadVariants.Check(Model + """
            static class Probe
            {
                public static void Check(App app, Entity<Model> store, Window window, FocusHandle focus) => app.Spawn(async a =>
                {
                    await Task.Yield();
                    store.{|GPX4003:Update|}(a, (s, c) => s.Count++);
                    window.{|GPX4003:Focus|}(focus);
                    if (!window.IsClosed) window.Focus(focus);
                });
            }
            """, ["store", "window", "focus", "a"]));
    });
}
