using Gpx.Testing;
using Microsoft.CodeAnalysis;

namespace Gpx.Analyzers.Tests;

/// <summary>GPX1006: Read or Update of an entity after an explicit Release in the same method.</summary>
public static class Gpx1006Tests
{
    public static void Register(TestRegistry t) => t.Group("GPX1006", t =>
    {
        t.Test("runs and throws: Update right after Release", () => BorrowEvidence.Throws("""
            using Gpx;
            using Gpx.Headless;

            sealed class Counter { public int Count; }

            public static class Probe
            {
                public static void Run()
                {
                    using var app = TestAppContext.New();
                    var counter = app.New(() => new Counter());
                    app.Update(cx =>
                    {
                        counter.Release(cx);
                        {|GPX1006:counter.Update|}(cx, (s, _) => s.Count++);
                    });
                }
            }
            """, "EntityReleasedException"));

        // R14 review, analyzer probe "release through an Upgrade()'d local, then read": the local holds the strong handle the
        // release released; only an Upgrade() that runs after the release gives null.
        t.Test("regress/runs and throws: a local upgraded before the release, read after it", () => BorrowEvidence.Throws("""
            using Gpx;
            using Gpx.Headless;

            sealed class Counter { public int Count; }

            public static class Probe
            {
                public static void Run()
                {
                    using var app = TestAppContext.New();
                    var counter = app.New(() => new Counter());
                    var weak = counter.Downgrade();
                    app.Update(cx =>
                    {
                        var strong = weak.Upgrade()!;
                        strong.Release(cx);
                        _ = {|GPX1006:strong.Read|}(cx).Count;
                    });
                }
            }
            """, "EntityReleasedException"));

        t.Test("runs and throws: a weak handle read inside another entity's Update after Release", () => BorrowEvidence.Throws("""
            using Gpx;
            using Gpx.Headless;

            sealed class Counter { public int Count; }

            public static class Probe
            {
                public static void Run()
                {
                    using var app = TestAppContext.New();
                    var counter = app.New(() => new Counter());
                    var other = app.New(() => new Counter());
                    app.Update(cx =>
                    {
                        var weak = counter.Downgrade();
                        counter.Release(cx);
                        other.Update(cx, (s, c) => s.Count = {|GPX1006:weak.Read|}(c, (x, _) => x.Count));
                    });
                }
            }
            """, "EntityReleasedException"));

        t.Test("severity: Error when every path reaches the use, Warning when only some do", () =>
        {
            var compilation = BorrowEvidence.Diagnostics("""
                using Gpx;

                sealed class Counter { public int Count; }

                static class Probe
                {
                    static void Always(Entity<Counter> e, App cx)
                    {
                        e.Release(cx);
                        _ = {|GPX1006:e.Read|}(cx);
                    }

                    static void WheneverReleased(Entity<Counter> e, App cx, bool done)
                    {
                        if (done) e.Release(cx);
                        _ = {|GPX1006:e.Read|}(cx);
                    }

                    static void Sometimes(Entity<Counter> e, App cx, bool show)
                    {
                        e.Release(cx);
                        if (show) _ = {|GPX1006:e.Read|}(cx);
                    }

                    static void Loop(Entity<Counter> e, App cx, int n)
                    {
                        for (int i = 0; i < n; i++)
                        {
                            {|GPX1006:e.Update|}(cx, (s, _) => s.Count++);
                            e.Release(cx);
                        }
                    }
                }
                """);
            var severities = Compiler.Diagnostics(compilation).Where(d => d.Id == "GPX1006").Select(d => d.Severity).ToArray();
            Assert.Equal("Error,Error,Warning,Warning", string.Join(",", severities));
        });

        t.Test("reported: aliases, headless Read and a nested inline callback", () => BorrowEvidence.Diagnostics("""
            using Gpx;
            using Gpx.Headless;

            sealed class Counter { public int Count; }

            static class Probe
            {
                static void Alias(Entity<Counter> e, App cx)
                {
                    var same = e;
                    same.Release(cx);
                    {|GPX1006:e.Update|}(cx, (s, _) => s.Count++);
                }

                static void Headless(TestAppContext app, Entity<Counter> e)
                {
                    app.Update(cx =>
                    {
                        e.Release(cx);
                        _ = {|GPX1006:app.Read|}(e);
                    });
                }

                static void Nested(Entity<Counter> e, Entity<Counter> other, Window window, App cx)
                {
                    e.Release(cx);
                    _ = window.WithElementId(null, _ => other.Update(cx, (s, c) => {|GPX1006:e.Update|}(c, (t, _) => t.Count++ + s.Count)));
                }
            }
            """));

        t.Test("reported: a cast receiver, ?., a switch arm, Downgrade and an alias taken after the release", () => BorrowEvidence.Diagnostics("""
            using Gpx;

            sealed class Counter { public int Count; }

            static class Probe
            {
                static void Cast(Entity<Counter> e, App cx)
                {
                    ((AnyEntity)e).Release(cx);
                    _ = {|GPX1006:e.Read|}(cx);
                }

                static void Conditional(Entity<Counter>? e, App cx)
                {
                    e?.Release(cx);
                    _ = {|GPX1006:e!.Read|}(cx);
                }

                static void Switch(Entity<Counter> e, App cx, int mode)
                {
                    switch (mode)
                    {
                        case 1: e.Release(cx); break;
                        default: break;
                    }
                    {|GPX1006:e.Downgrade().Update|}(cx, (s, _) => s.Count++);
                }

                static void LateAlias(Entity<Counter> e, App cx)
                {
                    e.Release(cx);
                    var later = e;
                    _ = {|GPX1006:later.Read|}(cx);
                }
            }
            """));

        t.Test("not reported (known gap): a release inside a helper or local function", () => BorrowEvidence.Diagnostics("""
            using Gpx;

            sealed class Counter { public int Count; }

            static class Probe
            {
                static void Drop(Entity<Counter> e, App cx) => e.Release(cx);

                static void Run(Entity<Counter> e, App cx)
                {
                    Drop(e, cx);
                    _ = e.Read(cx);
                    void Local() => e.Release(cx);
                    Local();
                    _ = e.Read(cx);
                }
            }
            """));

        t.Test("not reported: use before release, reassignment, IsReleased checks, Upgrade, TryUpdate, deferred callbacks, fields, other entities and a release per loop item", () => BorrowEvidence.Diagnostics("""
            using Gpx;

            sealed class Counter { public int Count; }

            sealed class Holder
            {
                Entity<Counter>? _field;

                void Field(App cx)
                {
                    _field!.Release(cx);
                    _ = _field.Read(cx);
                }

                static void Before(Entity<Counter> e, App cx)
                {
                    e.Update(cx, (s, _) => s.Count++);
                    e.Release(cx);
                }

                static void Reassigned(Entity<Counter> e, App cx)
                {
                    e.Release(cx);
                    e = cx.New(() => new Counter());
                    _ = e.Read(cx);
                }

                static void Checked(Entity<Counter> e, App cx, bool done)
                {
                    if (done) e.Release(cx);
                    if (!e.IsReleased) _ = e.Read(cx);
                    if (e.IsReleased) return;
                    e.Update(cx, (s, _) => s.Count++);
                }

                static void Weak(Entity<Counter> e, App cx)
                {
                    var weak = e.Downgrade();
                    e.Release(cx);
                    weak.TryUpdate(cx, (s, _) => s.Count++);
                    weak.Upgrade()?.Update(cx, (s, _) => s.Count++);
                    var strong = weak.Upgrade();
                    _ = strong?.Read(cx);
                }

                static void Deferred(Entity<Counter> e, App cx)
                {
                    e.Release(cx);
                    cx.Defer(app => _ = e.Read(app));
                }

                static void InLambda(Entity<Counter> e, App cx)
                {
                    cx.Defer(app => e.Release(app));
                    _ = e.Read(cx);
                }

                static void Other(Entity<Counter> e, Entity<Counter> f, App cx)
                {
                    e.Release(cx);
                    _ = f.Read(cx);
                }

                static void EachOnce(System.Collections.Generic.List<Entity<Counter>> list, App cx)
                {
                    foreach (var e in list)
                    {
                        _ = e.Read(cx);
                        e.Release(cx);
                    }
                    for (int i = 0; i < list.Count; i++)
                    {
                        var e = list[i];
                        e.Update(cx, (s, _) => s.Count++);
                        e.Release(cx);
                    }
                }
            }
            """));
    });
}
