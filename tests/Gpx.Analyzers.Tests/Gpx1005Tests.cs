using Gpx.Testing;

namespace Gpx.Analyzers.Tests;

/// <summary>GPX1005: nested WithElementState on the same window, id and state type.</summary>
public static class Gpx1005Tests
{
    public static void Register(TestRegistry t) => t.Group("GPX1005", t =>
    {
        t.Test("runs and throws: the callback's window borrows the same id and state again", () => BorrowEvidence.Throws("""
            using Gpx;
            using Gpx.Headless;

            sealed class Foo { public int N; }

            public static class Probe
            {
                public static void Run()
                {
                    using var app = TestAppContext.New();
                    var window = app.AddEmptyWindow().Window;
                    var id = new GlobalElementId(new ElementId("x"));
                    app.Update(a => window.WithElementState<Foo, int>(id, (s, w) =>
                        ({|GPX1005:w.WithElementState<Foo, int>|}(id, (s2, w2) => (1, s2 ?? new Foo())), s ?? new Foo())));
                }
            }
            """, "InvalidOperationException", "is already borrowed"));

        t.Test("reported: the same window symbol, the optional overload, and through WithElementId and Update", () => Verify.Diagnostics("""
            using Gpx;

            sealed class Foo { public int N; }
            sealed class Model { }

            static class Probe
            {
                public static void Run(Window window, GlobalElementId id, Entity<Model> model, App app)
                {
                    window.WithElementState<Foo, int>(id, (s, w) => ({|GPX1005:window.WithOptionalElementState<Foo, int>|}(id, (s2, _) => (1, s2)), s ?? new Foo()));
                    window.WithOptionalElementState<int, int>(id, (n, w) =>
                        (w.WithElementId(null, _ => {|GPX1005:w.WithElementState<int, int>|}(id, (m, _) => (1, m))), n));
                    window.WithElementState<Foo, int>(id, (s, w) =>
                        (model.Update(app, (_, _) => {|GPX1005:w.WithElementState<Foo, int>|}(id, (s2, _) => (1, s2 ?? new Foo()))), s ?? new Foo()));
                }
            }
            """));

        t.Test("not reported: other ids, state types, windows, deferred callbacks, int versus int? keys and a possibly null optional id", () => Verify.Diagnostics("""
            using Gpx;

            sealed class Foo { public int N; }
            sealed class Bar { }

            static class Probe
            {
                public static void Run(Window window, Window other, GlobalElementId id, GlobalElementId id2, GlobalElementId? maybe)
                {
                    window.WithElementState<Foo, int>(id, (s, w) => (w.WithElementState<Foo, int>(id2, (s2, _) => (1, s2 ?? new Foo())), s ?? new Foo()));
                    window.WithElementState<Foo, int>(id, (s, w) => (w.WithElementState<Bar, int>(id, (b, _) => (1, b ?? new Bar())), s ?? new Foo()));
                    window.WithElementState<Foo, int>(id, (s, w) => (other.WithElementState<Foo, int>(id, (s2, _) => (1, s2 ?? new Foo())), s ?? new Foo()));
                    window.WithElementState<int, int>(id, (n, w) => (w.WithElementState<int?, int>(id, (m, _) => (1, m)), n));
                    window.WithElementState<Foo, int>(maybe, (s, w) => (w.WithOptionalElementState<Foo, int>(maybe, (s2, _) => (1, s2)), s ?? new Foo()));
                    window.WithElementState<Foo, Div>(id, (s, w) => (Ui.Div().OnClick((e, w2, a) => w2.WithElementState<Foo, int>(id, (s2, _) => (1, s2 ?? new Foo()))), s ?? new Foo()));
                    window.WithElementState<Foo, int>(id, (s, w) => (1, s ?? new Foo()));
                    window.WithElementState<Foo, int>(id, (s, w) => (1, s ?? new Foo()));
                }
            }
            """));
    });
}
