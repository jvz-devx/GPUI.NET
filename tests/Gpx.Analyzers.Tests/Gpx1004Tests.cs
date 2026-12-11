using Gpx.Testing;
using Microsoft.CodeAnalysis.Diagnostics;

namespace Gpx.Analyzers.Tests;

/// <summary>GPX1004: a Context&lt;T&gt; kept in a field, a property or a captured primary-constructor parameter.</summary>
public static class Gpx1004Tests
{
    public static void Register(TestRegistry t) => t.Group("GPX1004", t =>
    {
        t.Test("reported: field and property assignments, ??=, a conversion to App, initializers and a captured primary-constructor parameter", () => Verify.Diagnostics("""
            using System;
            using Gpx;

            sealed class Holder { public App? App; }

            sealed class Panel : IRender<Panel>
            {
                Context<Panel>? _cx;
                App? _app;
                static object? s_any;
                Context<Panel>? Current { get; set; }
                readonly Holder _holder = new();

                public Panel(Context<Panel> cx)
                {
                    {|GPX1004:_cx = cx|};
                    {|GPX1004:_app = cx|};
                    {|GPX1004:s_any = cx|};
                    {|GPX1004:Current ??= cx|};
                    {|GPX1004:_holder.App = cx|};
                }

                public IIntoElement Render(Window window, Context<Panel> cx) => Ui.Div();
            }

            sealed class Initialized(Context<Initialized> cx) : IRender<Initialized>
            {
                readonly App _app = {|GPX1004:cx|};
                public IIntoElement Render(Window window, Context<Initialized> c) => Ui.Div();
            }

            sealed class Captured(Context<Captured> {|GPX1004:cx|}) : IRender<Captured>
            {
                int _n;
                public void Bump() { _n++; cx.Notify(); }
                public Action Later => () => cx.Notify();
                public IIntoElement Render(Window window, Context<Captured> c) => Ui.Div();
            }
            """));

        t.Test("reported: a cast, this-qualified and static targets, and a stored lambda that captures the context", () => Verify.Diagnostics("""
            using System;
            using Gpx;

            static class Shared { public static App? Last; }

            sealed class Panel : IRender<Panel>
            {
                App? _app;
                Context<Panel>? Cx { get; set; }
                Action? _later;
                Action<Context<Panel>>? _withOwn;

                public Panel(Context<Panel> cx)
                {
                    {|GPX1004:_app = (App)cx|};
                    {|GPX1004:this.Cx = cx|};
                    {|GPX1004:Shared.Last = cx|};
                    {|GPX1004:_later = () => cx.Notify()|};
                    _withOwn = c => c.Notify();
                }

                public IIntoElement Render(Window window, Context<Panel> cx) => Ui.Div();
            }
            """));

        // R13 review 5, minor 5: a static event handler, a local function method group and a lambda parked in a local all kept the
        // context and went unreported.
        t.Test("reported: a handler added to a static or own event, a local function method group and a lambda kept in a local", () => Verify.Diagnostics("""
            using System;
            using Gpx;

            static class Bus { public static event Action? Changed; }

            sealed class Panel : IRender<Panel>
            {
                event Action? Moved;
                Action? _tick;
                Action? _later;
                Action? _viaLocal;

                public Panel(Context<Panel> cx)
                {
                    {|GPX1004:Bus.Changed += () => cx.Notify()|};
                    {|GPX1004:Moved += () => cx.Notify()|};
                    void Tick() => cx.Notify();
                    {|GPX1004:_tick = Tick|};
                    Action later = () => cx.Notify();
                    {|GPX1004:_later = later|};
                    Action tick = Tick;
                    {|GPX1004:_viaLocal = tick|};
                    Moved?.Invoke();
                }

                public IIntoElement Render(Window window, Context<Panel> cx) => Ui.Div();
            }
            """));

        t.Test("not reported: an event removal, a handler using only its own context, a local function that captures none and an event of another object", () => Verify.Diagnostics("""
            using System;
            using Gpx;

            static class Bus
            {
                public static event Action? Changed;
                public static event Action<Context<Panel>>? WithContext;
            }

            sealed class Other { public event Action? Closed; public void Close() => Closed?.Invoke(); }

            sealed class Panel : IRender<Panel>
            {
                Action? _tick;
                readonly Other _other = new();

                public Panel(Context<Panel> cx)
                {
                    Action handler = () => cx.Notify();
                    Bus.Changed -= handler;
                    Bus.WithContext += c => c.Notify();
                    void Tick() => Console.WriteLine();
                    _tick = Tick;
                    // A handler on another object belongs to that object, as for an initializer; this is a documented gap.
                    _other.Closed += () => cx.Notify();
                    Action rewritten = () => cx.Notify();
                    rewritten = () => { };
                    _tick = rewritten;
                }

                public IIntoElement Render(Window window, Context<Panel> cx) => Ui.Div();
            }
            """));

        t.Test("not reported (known gap): a context in a tuple, a collection or a positional record", () => Verify.Diagnostics("""
            using System.Collections.Generic;
            using Gpx;

            sealed record Saved(Context<Saved> Cx);

            sealed class Panel : IRender<Panel>
            {
                (Context<Panel>, int) _pair;
                readonly List<App> _all = new();

                public Panel(Context<Panel> cx)
                {
                    _pair = (cx, 1);
                    _all.Add(cx);
                }

                public IIntoElement Render(Window window, Context<Panel> cx) => Ui.Div();
            }
            """));

        // R13 review 5 audit of major 2: the captured parameter was claimed in a compilation-wide set at its first reference, so a span
        // analysis of one method (an IDE light-bulb request) used the claim up and a later analysis of the whole file lost the report.
        t.Test("a captured primary-constructor context is reported the same after a partial analysis of one method", () =>
        {
            const string source = """
                using Gpx;
                sealed class Badge(Context<Badge> cx) : IRender<Badge>
                {
                    public void Bump() => cx.Notify();
                    public void Ping() => cx.Notify();
                    public IIntoElement Render(Window window, Context<Badge> c) => Ui.Div();
                }
                """;
            var compilation = Compiler.Compile(source);
            var tree = compilation.SyntaxTrees.First(tr => tr.FilePath == "Probe0.cs");
            var analyzed = compilation.WithAnalyzers(Compiler.Analyzers);
            var model = analyzed.Compilation.GetSemanticModel(tree);
            int bump = source.IndexOf("public void Bump", StringComparison.Ordinal);
            _ = analyzed.GetAnalyzerSemanticDiagnosticsAsync(model, new Microsoft.CodeAnalysis.Text.TextSpan(bump, 34), CancellationToken.None).GetAwaiter().GetResult();
            var whole = analyzed.GetAnalyzerSemanticDiagnosticsAsync(model, null, CancellationToken.None).GetAwaiter().GetResult();
            Assert.Equal("GPX1004 'cx'", string.Join("; ", whole.Where(d => d.Id == "GPX1004").Select(d => $"{d.Id} '{tree.GetText().ToString(d.Location.SourceSpan)}'")));
        });

        t.Test("not reported: locals, App parameters, WeakEntity and Entity, initializer-only primary-constructor use, plain App storage and a handler set on another object", () => Verify.Diagnostics("""
            using Gpx;

            sealed class Model { }

            sealed class Panel : IRender<Panel>
            {
                readonly WeakEntity<Panel> _self;
                readonly Entity<Model> _model;
                readonly App _root;

                public Panel(Context<Panel> cx, App root)
                {
                    var local = cx;
                    App app = cx;
                    _self = cx.WeakEntity;
                    _model = cx.New(() => new Model());
                    _root = root;
                    local.Notify();
                    _ = app;
                }

                public IIntoElement Render(Window window, Context<Panel> cx) => Ui.Div();
            }

            sealed class InitializerOnly(Context<InitializerOnly> cx) : IRender<InitializerOnly>
            {
                readonly WeakEntity<InitializerOnly> _self = cx.WeakEntity;
                public IIntoElement Render(Window window, Context<InitializerOnly> c) => Ui.Div();
            }

            sealed class Runner
            {
                App? _app;
                public void Attach(App app) => _app = app;
            }

            sealed class Dialog { public System.Action? OnClose { get; set; } }

            sealed class Opener : IRender<Opener>
            {
                Dialog? _dialog;
                public IIntoElement Render(Window window, Context<Opener> cx)
                {
                    // A handler on another object belongs to that object; GPX1004 checks only the context itself there.
                    _dialog = new Dialog { OnClose = () => cx.Notify() };
                    return Ui.Div();
                }
            }
            """));
    });
}
