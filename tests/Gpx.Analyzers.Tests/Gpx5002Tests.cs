using Gpx.Testing;

namespace Gpx.Analyzers.Tests;

/// <summary>GPX5002: <c>SurfaceSource.Create(App)</c> whose result is discarded or stored and never disposed or handed on.</summary>
public static class Gpx5002Tests
{
    public static void Register(TestRegistry t) => t.Group("GPX5002", t =>
    {
        t.Test("discarded results and locals, fields and properties that are never disposed are reported", () => Verify.Diagnostics("""
            using Gpx;

            sealed partial class Panel : IRender<Panel>
            {
                SurfaceSource? _source;
                SurfaceSource? Source { get; set; }
                SurfaceSource _initialized = {|GPX5002:SurfaceSource.Create(Probe.App)|};

                public Panel(App app)
                {
                    _source = {|GPX5002:SurfaceSource.Create(app)|};
                    Source = {|GPX5002:SurfaceSource.Create(app, 3)|};
                    {|GPX5002:SurfaceSource.Create(app)|};
                    _ = {|GPX5002:SurfaceSource.Create(app)|};
                    var local = ({|GPX5002:SurfaceSource.Create(app)|});
                    _ = local.Size;
                    _source.ToString();
                    _initialized.Equals(null);
                }

                public IIntoElement Render(Window window, Context<Panel> cx) => Ui.Div();
            }

            sealed partial class Panel { void Touch() => _source = null; }

            static class Probe { public static App App = null!; }
            """));

        t.Test("disposed, using, returned, passed on and Context<T> sources are not reported", () => Verify.Diagnostics("""
            using Gpx;

            sealed partial class Owner : IDisposable
            {
                SurfaceSource _a, _b, _c;
                public object? Producer;

                public Owner(App app)
                {
                    _a = SurfaceSource.Create(app);
                    _b = SurfaceSource.Create(app);
                    _c = SurfaceSource.Create(app);
                    Producer = new List<SurfaceSource> { _c };
                }
            }

            sealed partial class Owner
            {
                public void Dispose() { _a.Dispose(); _b?.Dispose(); }
            }

            sealed class Viewer : IRender<Viewer>
            {
                public Viewer(Context<Viewer> cx, App app)
                {
                    using var scoped = SurfaceSource.Create(app);
                    using (var block = SurfaceSource.Create(app)) { }
                    var released = SurfaceSource.Create(app);
                    cx.OnRelease((_, _) => released.Dispose());
                    var shown = SurfaceSource.Create(app);
                    _ = Ui.Surface(shown);
                    _ = Ui.Surface(SurfaceSource.Create(app));
                    SurfaceSource.Create(cx);
                }

                public IIntoElement Render(Window window, Context<Viewer> cx) => Ui.Div();

                static SurfaceSource Make(App app) => SurfaceSource.Create(app);
            }
            """));

        t.Test("adversarial renames: the report survives renamed sources, apps and types", () => Rename.ForAll("""
            using Gpx;

            sealed class $V$
            {
                SurfaceSource? $field$;
                public $V$(App $app$)
                {
                    $field$ = {|GPX5002:SurfaceSource.Create($app$)|};
                    var $local$ = {|GPX5002:SurfaceSource.Create($app$)|};
                    $local$.ToString();
                }
            }
            """));

        t.Test("the fix removes a cast to App so the Context<T> overload binds", () => Verify.CodeFix("""
            using Gpx;

            sealed class Panel
            {
                SurfaceSource? Source { get; set; }
                public Panel(Context<Panel> cx) => Source = {|GPX5002:SurfaceSource.Create((App)cx, 3)|};
            }
            """, """
            using Gpx;

            sealed class Panel
            {
                SurfaceSource? Source { get; set; }
                public Panel(Context<Panel> cx) => Source = SurfaceSource.Create(cx, 3);
            }
            """));

        t.Test("the fix passes the entity's Context<T> parameter instead of an App, escaping a keyword name", () => Verify.CodeFix("""
            using Gpx;

            sealed class Panel
            {
                SurfaceSource? _source;
                SurfaceSource? _other;
                public Panel(Context<Panel> cx, App app) { _source = {|GPX5002:SurfaceSource.Create(app)|}; }
                public void Make(App app, Context<Panel> @event) { _other = {|GPX5002:SurfaceSource.Create(app)|}; }
            }
            """, """
            using Gpx;

            sealed class Panel
            {
                SurfaceSource? _source;
                SurfaceSource? _other;
                public Panel(Context<Panel> cx, App app) { _source = SurfaceSource.Create(cx); }
                public void Make(App app, Context<Panel> @event) { _other = SurfaceSource.Create(@event); }
            }
            """));

        t.Test("no fix without a Context<T> for the containing type", () => Verify.NoCodeFix("""
            using Gpx;

            sealed class Other { }

            static class Probe
            {
                public static void Check(App app, Context<Other> other) { {|GPX5002:SurfaceSource.Create(app)|}; }
            }
            """));

        t.Test("sources disposed by a base or nested class, through another instance or behind a property with a body are not reported", () => Verify.Diagnostics("""
            using System;
            using Gpx;

            class Base : IDisposable
            {
                protected SurfaceSource? Source;
                public void Dispose() => Source?.Dispose();
            }

            sealed class Derived : Base
            {
                public Derived(App app) { Source = SurfaceSource.Create(app); }
            }

            sealed class Pair
            {
                SurfaceSource? _s;
                public Pair(App app) { _s = SurfaceSource.Create(app); }
                static void Free(Pair p) => p._s!.Dispose();
            }

            sealed class Wrapped : IDisposable
            {
                SurfaceSource? _backing;
                SurfaceSource? Source { get => _backing; set => _backing = value; }
                public Wrapped(App app) { Source = SurfaceSource.Create(app); }
                public void Dispose() => _backing?.Dispose();
            }

            public sealed class Shared
            {
                internal SurfaceSource? Source;
                public Shared(App app) { Source = SurfaceSource.Create(app); }
            }

            sealed class Outer
            {
                SurfaceSource? _s;
                public Outer(App app) { _s = SurfaceSource.Create(app); }
                sealed class Releaser { public static void Free(Outer o) => o._s!.Dispose(); }
            }
            """));

        t.Test("no fix inside a lambda whose own context parameter shadows the member's, or for a different context cast to App", () => Verify.NoCodeFix("""
            using Gpx;

            sealed class Other { }
            sealed class Panel
            {
                SurfaceSource? _source, _other;
                public Panel(Context<Panel> cx, App app, Entity<Other> other, Context<Other> foreign)
                {
                    other.Update(app, (o, cx) => { _source = {|GPX5002:SurfaceSource.Create(app)|}; });
                    _other = {|GPX5002:SurfaceSource.Create((App)foreign)|};
                }
            }
            """));

        // Break-it: five misuse variants. Marked ones are caught; the others are documented gaps (docs/ANALYZERS.md#gpx5002).
        t.Test("break-it: discards and never-disposed fields are caught; partial disposal and collections are gaps", () => Verify.Diagnostics("""
            using System.Collections.Generic;
            using Gpx;

            sealed class Panel
            {
                SurfaceSource? _field;
                readonly List<SurfaceSource> _all = new();
                public Panel(App app, bool keep)
                {
                    {|GPX5002:SurfaceSource.Create(app)|};
                    _field = {|GPX5002:SurfaceSource.Create(app)|};
                    var maybe = SurfaceSource.Create(app);
                    if (keep) maybe.Dispose();
                    _all.Add(SurfaceSource.Create(app));
                }
                public static SurfaceSource Make(App app) => SurfaceSource.Create(app);
            }
            """));
    });
}
