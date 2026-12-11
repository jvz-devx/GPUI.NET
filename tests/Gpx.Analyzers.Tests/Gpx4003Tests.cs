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

        t.Test("checks after the await, locals created in the body, members that don't throw and nested lambdas stay clean", () => Verify.Diagnostics(Model + """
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
                    Action later = () => store.Update(a, (s, c) => s.Count++);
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
