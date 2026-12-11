using Gpx.Headless;
using Gpx.Testing;
using Microsoft.CodeAnalysis;

namespace Gpx.Analyzers.Tests;

/// <summary>GPX5003: a throwing window call after <c>Window.Close()</c> on the same window. Error on every path, Warning on some.</summary>
public static class Gpx5003Tests
{
    sealed class Root : IRender<Root>
    {
        public IIntoElement Render(Window window, Context<Root> cx) => Ui.Div();
    }

    const string Prelude = """
        using Gpx;

        sealed class Root : IRender<Root> { public IIntoElement Render(Window window, Context<Root> cx) => Ui.Div(); }

        """;

    public static void Register(TestRegistry t) => t.Group("GPX5003", t =>
    {
        t.Test("evidence: after Close, Focus, ReplaceRoot and handle Update and Read throw", () =>
        {
            using var test = TestAppContext.New();
            var handle = test.OpenWindow(() => new Root());
            var window = handle.Window;
            var focus = test.Update(app => app.FocusHandle());
            test.Update(_ => window.Close());
            Assert.False(handle.IsOpen, "handle.IsOpen after Close");
            test.Update(app =>
            {
                Assert.Throws<ObjectDisposedException>(() => window.Focus(focus));
                Assert.Throws<InvalidOperationException>(() => window.ReplaceRoot<Root>(app, (_, _) => new Root()));
                Assert.Throws<InvalidOperationException>(() => ((AnyWindowHandle)handle).Update(app, (_, _) => { }));
                Assert.Throws<InvalidOperationException>(() => handle.Update(app, (_, _, _) => { }));
                Assert.Throws<EntityReleasedException>(() => handle.Read(app));
            });
        });

        t.Test("Focus, ReplaceRoot, handle Update and Read after Close are reported, in methods, lambdas and local functions", () => Verify.Diagnostics(Prelude + """
            sealed class Probe
            {
                Window? _window;

                public static void Straight(Window w, FocusHandle focus) { w.Close(); {|GPX5003:w.Focus(focus)|}; }

                public void Field(App app) { _window!.Close(); {|GPX5003:_window.ReplaceRoot<Root>(app, (w, c) => new Root())|}; }

                public static void Handles(WindowHandle<Root> h, AnyWindowHandle any, App app)
                {
                    h.Window.Close();
                    any.Window.Close();
                    {|GPX5003:h.Update(app, (v, w, c) => { })|};
                    {|GPX5003:any.Update(app, (w, a) => { })|};
                }

                public static Root Read(WindowHandle<Root> h, App app) { h.Window.Close(); return {|GPX5003:h.Read(app)|}; }

                public static void Lambda(App app, Window w, FocusHandle focus)
                {
                    app.Defer(a => { w.Close(); {|GPX5003:w.Focus(focus)|}; });
                    void Local() { w.Close(); try { {|GPX5003:w.Focus(focus)|}; } finally { } }
                    Local();
                }

                public static void Loop(Window w, FocusHandle focus, int n)
                {
                    for (int i = 0; i < n; i++)
                    {
                        {|GPX5003:w.Focus(focus)|};
                        if (i == 3) w.Close();
                    }
                }

                public static void Branch(Window w, FocusHandle focus, bool flag)
                {
                    if (flag) w.Close();
                    {|GPX5003:w.Focus(focus)|};
                }
            }
            """));

        t.Test("a use on every path after the Close is an error, on some paths a warning", () =>
        {
            string source = Prelude + """
                static class Probe
                {
                    public static void Every(Window w, FocusHandle focus, bool flag)
                    {
                        w.Close();
                        if (flag) w.Focus(focus); else w.Focus(focus);
                    }
                    public static void AfterConditionalClose(Window w, FocusHandle focus, bool flag)
                    {
                        if (flag) w.Close();
                        w.Focus(focus); // after conditional close
                    }
                    public static void Some(Window w, FocusHandle focus, bool flag)
                    {
                        w.Close();
                        if (flag) w.Focus(focus); // some
                    }
                    public static void Thrown(Window w, FocusHandle focus, bool flag)
                    {
                        w.Close();
                        if (flag) throw new InvalidOperationException();
                        w.Focus(focus); // thrown
                    }
                }
                """;
            var lines = source.Split('\n');
            int Line(string needle) => Array.FindIndex(lines, l => l.Contains(needle, StringComparison.Ordinal));
            var found = Compiler.Diagnostics(Compiler.Compile(source)).Select(d => $"{d.Id} {d.Location.GetLineSpan().StartLinePosition.Line} {d.Severity}").ToArray();
            Assert.SequenceEqual([$"GPX5003 {Line("else w.Focus")} Error", $"GPX5003 {Line("else w.Focus")} Error",
                $"GPX5003 {Line("// after conditional close")} Error", $"GPX5003 {Line("// some")} Warning", $"GPX5003 {Line("// thrown")} Warning"], found);
        });

        t.Test("returns, reassignments, IsOpen and IsClosed checks, other windows and calls before Close are not reported", () => Verify.Diagnostics(Prelude + """
            static class Probe
            {
                public static void Return(Window w, FocusHandle focus, bool flag)
                {
                    if (flag) { w.Close(); return; }
                    w.Focus(focus);
                }

                public static void Reassigned(Window w, Window other, FocusHandle focus)
                {
                    w.Close();
                    w = other;
                    w.Focus(focus);
                }

                public static void Checked(WindowHandle<Root> h, Window w, FocusHandle focus, App app)
                {
                    h.Window.Close();
                    if (h.IsOpen) h.Update(app, (v, win, c) => { });
                    w.Close();
                    if (!w.IsClosed) w.Focus(focus);
                }

                public static void Others(Window w, Window other, WindowHandle<Root> h, FocusHandle focus, App app)
                {
                    w.Focus(focus);
                    w.Close();
                    other.Focus(focus);
                    w.Refresh();
                    h.Update(app, (v, win, c) => { });
                }

                public static void Later(Window w, FocusHandle focus, App app)
                {
                    w.Close();
                    app.Defer(a => w.Focus(focus));
                    var copy = w;
                    copy.Focus(focus);
                }

                public static void ConditionalClose(Window? w, FocusHandle focus)
                {
                    w?.Close();
                    w!.Focus(focus);
                }
            }
            """));

        t.Test("adversarial renames: the report survives renamed windows, handles and lambdas", () => Rename.ForAll(Prelude + """
            static class Probe
            {
                public static void Check(Window $w$, WindowHandle<Root> $h$, FocusHandle $f$, App $app$)
                {
                    $app$.Defer($a$ => { $w$.Close(); {|GPX5003:$w$.Focus($f$)|}; });
                    $h$.Window.Close();
                    {|GPX5003:$h$.Update($app$, ($v$, $win$, $c$) => { })|};
                }
            }
            """));

        t.Test("no fix is offered", () => Verify.NoCodeFix(Prelude + """
            static class Probe
            {
                public static void Check(Window w, FocusHandle focus) { w.Close(); {|GPX5003:w.Focus(focus)|}; }
            }
            """));

        // Break-it: five misuse variants. Marked ones are caught; the others are documented gaps (docs/ANALYZERS.md#gpx5003).
        t.Test("break-it: uses after Close in a method and a lambda are caught; aliases, callees and deferred uses are gaps", () => Verify.Diagnostics(Prelude + """
            sealed class Probe
            {
                public void Direct(Window w, FocusHandle h) { w.Close(); {|GPX5003:w.Focus(h)|}; }
                public void Lambda(App app, WindowHandle<Root> handle) => app.Defer(a => { handle.Window.Close(); {|GPX5003:handle.Update(a, (r, w, c) => { })|}; });
                public void Alias(Window w, FocusHandle h) { var other = w; w.Close(); other.Focus(h); }
                public void Callee(Window w, FocusHandle h) { Shut(w); w.Focus(h); }
                public void Deferred(App app, Window w, FocusHandle h) { app.Defer(_ => w.Focus(h)); w.Close(); }
                static void Shut(Window w) => w.Close();
            }
            """));
    });
}
