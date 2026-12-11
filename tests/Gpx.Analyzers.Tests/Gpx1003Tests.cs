using Gpx.Testing;

namespace Gpx.Analyzers.Tests;

/// <summary>GPX1003: an entity created unconditionally in Render with a result nothing keeps.</summary>
public static class Gpx1003Tests
{
    public static void Register(TestRegistry t) => t.Group("GPX1003", t =>
    {
        t.Test("runs and leaks: every render adds a live entity", () => BorrowEvidence.Throws("""
            using System;
            using Gpx;
            using Gpx.Headless;

            sealed class Badge : IRender<Badge> { public IIntoElement Render(Window window, Context<Badge> cx) => Ui.Div(); }

            sealed class Panel : IRender<Panel>
            {
                public IIntoElement Render(Window window, Context<Panel> cx) => Ui.Div().Child({|GPX1003:cx.New|}(() => new Badge()));
            }

            public sealed class Leaked(string message) : Exception(message);

            public static class Probe
            {
                public static void Run()
                {
                    using var app = TestAppContext.New();
                    var handle = app.OpenWindow(() => new Panel());
                    app.Draw();
                    int before = app.Update(a => a.EntityCount);
                    for (int i = 0; i < 3; i++)
                    {
                        app.Update(a => handle.RootView.Notify(a));
                        app.Draw();
                    }
                    int after = app.Update(a => a.EntityCount);
                    if (after > before) throw new Leaked($"{before} live entities before three renders, {after} after");
                }
            }
            """, "Leaked"));

        t.Test("runs flat: the fixed shape keeps one entity per render position, in IRenderOnce too", () => BorrowEvidence.Runs("""
            using System;
            using Gpx;
            using Gpx.Headless;

            sealed class Model { public int N; }
            sealed class Badge : IRender<Badge> { public IIntoElement Render(Window window, Context<Badge> cx) => Ui.Div(); }

            sealed class Once : IRenderOnce
            {
                public IIntoElement Render(Window window, App cx) => Ui.Div().Child(window.UseState(cx, () => new Badge()));
            }

            sealed class Panel : IRender<Panel>
            {
                public IIntoElement Render(Window window, Context<Panel> cx)
                {
                    var model = window.UseState<Model>(cx, (_, c) => new Model { N = 1 });
                    return Ui.Div().Child(Ui.Text(model.Read(cx).N.ToString())).Child(window.UseState(cx, () => new Badge())).Child(new Once());
                }
            }

            public static class Probe
            {
                public static void Run()
                {
                    using var app = TestAppContext.New();
                    var handle = app.OpenWindow(() => new Panel());
                    app.Draw();
                    int before = app.Update(a => a.EntityCount);
                    for (int i = 0; i < 3; i++)
                    {
                        app.Update(a => handle.RootView.Notify(a));
                        app.Draw();
                    }
                    int after = app.Update(a => a.EntityCount);
                    if (after != before) throw new InvalidOperationException($"{before} live entities before three renders, {after} after");
                }
            }
            """));

        t.Test("no code fix: two creations of the same type on one line, which UseState would merge into one entity", () => Verify.NoCodeFix("""
            using Gpx;

            sealed class Badge : IRender<Badge> { public IIntoElement Render(Window window, Context<Badge> cx) => Ui.Div(); }

            sealed class Panel : IRender<Panel>
            {
                public IIntoElement Render(Window window, Context<Panel> cx) =>
                    Ui.Div().Child({|GPX1003:cx.New|}(() => new Badge())).Child({|GPX1003:cx.New|}(() => new Badge()));
            }
            """));

        t.Test("reported: an argument, a discard, a statement, a return and a local used only as a receiver or argument, in IRenderOnce too", () => Verify.Diagnostics("""
            using Gpx;

            sealed class Model { public int N; }
            sealed class Badge : IRender<Badge> { public IIntoElement Render(Window window, Context<Badge> cx) => Ui.Div(); }

            sealed class Panel : IRender<Panel>
            {
                public IIntoElement Render(Window window, Context<Panel> cx)
                {
                    _ = {|GPX1003:cx.New|}(() => new Model());
                    {|GPX1003:cx.New<Model>|}(c => new Model());
                    var model = {|GPX1003:cx.New|}(() => new Model());
                    model.Update(cx, (m, _) => m.N++);
                    var alias = model;
                    return Ui.Div().Child(Ui.Text(alias.Read(cx).N.ToString())).Child({|GPX1003:cx.New|}(() => new Badge()));
                }
            }

            sealed class Once : IRenderOnce
            {
                public IIntoElement Render(Window window, App cx) => {|GPX1003:cx.New|}(() => new Badge());
            }
            """));

        t.Test("reported: a cast receiver, an explicit type argument, a local passed on and an array passed on", () => Verify.Diagnostics("""
            using Gpx;

            sealed class Badge : IRender<Badge> { public IIntoElement Render(Window window, Context<Badge> cx) => Ui.Div(); }

            sealed class Panel : IRender<Panel>
            {
                public IIntoElement Render(Window window, Context<Panel> cx)
                {
                    var badge = {|GPX1003:((App)cx).New|}(() => new Badge());
                    var typed = {|GPX1003:cx.New<Badge>|}(_ => new Badge());
                    var list = new IIntoElement[] { {|GPX1003:cx.New|}(() => new Badge()) };
                    return Ui.Div().Child(badge).Child(typed).Children(list);
                }
            }
            """));

        t.Test("reported: params children, a collection expression and an explicit IRender<T>.Render", () => Verify.Diagnostics("""
            using Gpx;

            sealed class Badge : IRender<Badge> { public IIntoElement Render(Window window, Context<Badge> cx) => Ui.Div(); }

            sealed class Panel : IRender<Panel>
            {
                public IIntoElement Render(Window window, Context<Panel> cx)
                {
                    IIntoElement[] kept = [{|GPX1003:cx.New|}(() => new Badge())];
                    return Ui.Div()
                        .Children({|GPX1003:cx.New|}(() => new Badge()), {|GPX1003:cx.New|}(() => new Badge()))
                        .Children([{|GPX1003:cx.New|}(() => new Badge())])
                        .Children(kept);
                }
            }

            sealed class Explicit : IRender<Explicit>
            {
                IIntoElement IRender<Explicit>.Render(Window window, Context<Explicit> cx)
                    => Ui.Div().Child({|GPX1003:cx.New|}(() => new Badge()));
            }
            """));

        t.Test("not reported: fields, ??=, conditions, loops, callbacks, helpers and constructors", () => Verify.Diagnostics("""
            using Gpx;

            sealed class Model { public int N; }
            sealed class Badge : IRender<Badge> { public IIntoElement Render(Window window, Context<Badge> cx) => Ui.Div(); }

            sealed class Panel : IRender<Panel>
            {
                Entity<Model>? _model;
                Entity<Badge>? _badge;
                Entity<Model> Kept { get; set; } = null!;
                readonly Entity<Model> _ctor;

                public Panel(Context<Panel> cx) => _ctor = cx.New(() => new Model());

                public IIntoElement Render(Window window, Context<Panel> cx)
                {
                    _model ??= cx.New(() => new Model());
                    _badge = cx.New(() => new Badge());
                    var local = cx.New(() => new Model());
                    Kept = local;
                    if (_model is null) _ = cx.New(() => new Model());
                    for (int i = 0; i < 1; i++) _ = cx.New(() => new Model());
                    var state = window.UseState(cx, () => new Model());
                    var div = Ui.Div().OnClick((_, _, app) => app.New(() => new Model()));
                    _ctor.Update(cx, (_, c) => c.New(() => new Model()));
                    Helper(cx);
                    return div.Child(_badge);
                }

                static void Helper(App cx) => cx.New(() => new Model());
            }
            """));

        t.Test("code fix: cx.New to window.UseState, with the type spelled out for a context builder", () => Verify.CodeFix("""
            using Gpx;

            sealed class Model { public int N; }
            sealed class Badge : IRender<Badge> { public IIntoElement Render(Window window, Context<Badge> cx) => Ui.Div(); }

            sealed class Panel : IRender<Panel>
            {
                public IIntoElement Render(Window w, Context<Panel> cx)
                {
                    var model = {|GPX1003:cx.New<Model>|}(c => new Model { N = 1 });
                    return Ui.Div().Child(Ui.Text(model.Read(cx).N.ToString())).Child({|GPX1003:cx.New|}(() => new Badge()));
                }
            }
            """, """
            using Gpx;

            sealed class Model { public int N; }
            sealed class Badge : IRender<Badge> { public IIntoElement Render(Window window, Context<Badge> cx) => Ui.Div(); }

            sealed class Panel : IRender<Panel>
            {
                public IIntoElement Render(Window w, Context<Panel> cx)
                {
                    var model = w.UseState<Model>(cx, (_, c) => new Model { N = 1 });
                    return Ui.Div().Child(Ui.Text(model.Read(cx).N.ToString())).Child(w.UseState(cx, () => new Badge()));
                }
            }
            """));

        t.Test("no code fix: a discarded Window parameter, a method group builder and a typed lambda parameter", () => Verify.NoCodeFix("""
            using System;
            using Gpx;

            sealed class Model { public int N; }

            sealed class Panel : IRender<Panel>
            {
                static Model Make(Context<Model> c) => new();

                public IIntoElement Render(Window _, Context<Panel> cx)
                {
                    {|GPX1003:cx.New<Model>|}(Make);
                    return Ui.Div();
                }
            }

            sealed class Typed : IRender<Typed>
            {
                public IIntoElement Render(Window w, Context<Typed> cx)
                {
                    {|GPX1003:cx.New|}((Context<Model> c) => new Model());
                    return Ui.Div();
                }
            }
            """));
    });
}
