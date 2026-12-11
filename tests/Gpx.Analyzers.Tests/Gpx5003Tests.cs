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

    sealed class Holder { public Window Window = null!; }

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
                }

                public static void ConditionalClose(Window? w, FocusHandle focus)
                {
                    w?.Close();
                    w!.Focus(focus);
                }
            }
            """));

        t.Test("evidence: outside an update, Close runs the release callbacks of the window's entities before it returns, so a field can name another window right after", () =>
        {
            using var test = TestAppContext.New();
            var holder = new Holder();
            var focus = test.Update(app => app.FocusHandle());
            Window Open(Window next) => test.OpenWindow<Root>((w, app) => app.New<Root>(cx =>
            {
                cx.OnRelease((_, _) => holder.Window = next);
                return new Root();
            })).Window;
            // Inside an update the callbacks wait for the update to end.
            var second = test.OpenWindow(() => new Root()).Window;
            var first = Open(second);
            holder.Window = first;
            test.Update(_ =>
            {
                holder.Window.Close();
                Assert.True(ReferenceEquals(first, holder.Window), "inside an update, the field still names the closed window");
            });
            Assert.True(ReferenceEquals(second, holder.Window), "the release callback ran when the update ended");
            // Outside an update (Close is the outermost call on the UI thread) they run inside Close.
            var third = Open(second);
            holder.Window = third;
            holder.Window.Close();
            Assert.True(third.IsClosed, "the window is closed");
            Assert.True(ReferenceEquals(second, holder.Window), "a release callback run by Close reassigned the field");
            test.Update(_ => holder.Window.Focus(focus)); // the field's window is open: no throw
        });

        t.Test("out, ref and deconstruction writes, fields and auto-properties reassigned by a call and computed properties are not reported", () => Verify.Diagnostics(Prelude + """
            sealed class Probe
            {
                Window? _window;
                readonly System.Collections.Generic.List<Window> _open = new();
                Window Current => _open[^1];
                Window Auto { get; set; } = null!;

                static void Reopen(App app, out Window w) => w = null!;
                static void Swap(ref Window w) { }
                void Open(App app) { _window = null; Auto = null!; }

                public static void OutArgument(App app, Window w, FocusHandle h) { w.Close(); Reopen(app, out w); w.Focus(h); }
                public static void RefArgument(Window w, FocusHandle h) { w.Close(); Swap(ref w); w.Focus(h); }
                public static void Deconstruct(Window w, Window other, FocusHandle h) { w.Close(); (w, _) = (other, 1); w.Focus(h); }
                public static void Handle(App app, WindowHandle<Root> handle, WindowHandle<Root> other)
                {
                    handle.Window.Close();
                    (handle, _) = (other, 0);
                    handle.Update(app, (v, w, c) => { });
                }
                public void FieldReopened(App app, FocusHandle h) { _window!.Close(); Open(app); _window.Focus(h); }
                public void AutoReopened(App app, FocusHandle h) { Auto.Close(); Open(app); Auto.Focus(h); }
                public void Computed(FocusHandle h) { Current.Close(); Current.Focus(h); }
                public void Created(FocusHandle h) { _window!.Close(); _ = new Probe(); _window.Focus(h); }
                public static void PatternLoop(System.Func<Window?> next, FocusHandle h) { while (next() is { } w) { w.Focus(h); w.Close(); } }
                public static void PatternForever(System.Func<Window?> next, FocusHandle h)
                {
                    while (true) { if (next() is { } w) { w.Focus(h); w.Close(); } }
                }
                public static void TypePattern(System.Func<object?> next, FocusHandle h) { while (next() is Window w) { w.Focus(h); w.Close(); } }
                public static void Foreach(Window[] windows, FocusHandle h) { foreach (var w in windows) { w.Focus(h); w.Close(); } }
                public static void Awaited(Window first, Window second, FocusHandle h)
                {
                    Window w = first;
                    _ = Run(async () => { w.Close(); await System.Threading.Tasks.Task.Delay(1); w.Focus(h); });
                    w = second;
                }
                public static void Reentered(Window first, System.Func<Window> next, FocusHandle h)
                {
                    Window w = first;
                    System.Func<System.Threading.Tasks.Task> step = async () => { w.Close(); await System.Threading.Tasks.Task.Delay(1); w.Focus(h); w = next(); };
                    _ = step();
                    _ = step();
                }
                static System.Threading.Tasks.Task Run(System.Func<System.Threading.Tasks.Task> f) => f();
            }
            """));

        t.Test("only a local or parameter nothing else can write is an error: fields, auto-properties, ref parameters, captured and aliased locals are warnings", () =>
        {
            string source = Prelude + """
                sealed class Probe
                {
                    Window? _window;
                    Window Auto { get; set; } = null!;

                    public void Field(FocusHandle h) { _window!.Close(); _window.Focus(h); } // field
                    public void Property(FocusHandle h) { Auto.Close(); Auto.Focus(h); } // auto
                    public static void ByRef(ref Window w, FocusHandle h) { w.Close(); w.Focus(h); } // by ref
                    public static void Captured(App app, Window w, Window other, FocusHandle h) { app.Defer(_ => w = other); w.Close(); w.Focus(h); } // captured
                    public static void Aliased(Window w, Window other, FocusHandle h) { ref Window r = ref w; w.Close(); w.Focus(h); r = other; } // aliased
                    public static void Local(Window w, FocusHandle h) { w.Close(); w.Focus(h); } // local
                    public static void OwnLambda(App app, FocusHandle h) => app.Defer(a => { Window w = null!; w = Pick(); w.Close(); w.Focus(h); }); // own lambda
                    public static void ReadOnlyCapture(App app, Window w, FocusHandle h) => app.Defer(a => { w.Close(); w.Focus(h); }); // read-only capture
                    public static void WrittenCapture(App app, Window w, Window other, FocusHandle h)
                    {
                        app.Defer(a => { w.Close(); w.Focus(h); }); // written capture
                        w = other;
                    }
                    static Window Pick() => null!;
                }
                """;
            var lines = source.Split('\n');
            int Line(string needle) => Array.FindIndex(lines, l => l.Contains(needle, StringComparison.Ordinal));
            var found = Compiler.Diagnostics(Compiler.Compile(source)).Select(d => $"{d.Id} {d.Location.GetLineSpan().StartLinePosition.Line} {d.Severity}").ToArray();
            Assert.SequenceEqual([$"GPX5003 {Line("// field")} Warning", $"GPX5003 {Line("// auto")} Warning", $"GPX5003 {Line("// by ref")} Warning",
                $"GPX5003 {Line("// captured")} Warning", $"GPX5003 {Line("// aliased")} Warning", $"GPX5003 {Line("// local")} Error",
                $"GPX5003 {Line("// own lambda")} Error", $"GPX5003 {Line("// read-only capture")} Error", $"GPX5003 {Line("// written capture")} Warning"], found);
        });

        // R14 review, analyzer probe "window used after Close via alias": a copy in a local names the same window.
        t.Test("regress/a copy of the window or handle in a local is the same window; a reassigned copy, a field or the next loop iteration is not followed", () => Verify.Diagnostics(Prelude + """
            sealed class Probe
            {
                Window? _field;

                public static void Copy(Window window, FocusHandle h) { var w2 = window; window.Close(); {|GPX5003:w2.Focus(h)|}; }
                public static void Original(Window window, FocusHandle h) { var w2 = window; w2.Close(); {|GPX5003:window.Focus(h)|}; }
                public static void Chain(Window window, FocusHandle h) { var a = window; var b = a; window.Close(); {|GPX5003:b.Focus(h)|}; }
                public static void Handle(App app, WindowHandle<Root> handle) { var h2 = handle; handle.Window.Close(); {|GPX5003:h2.Update(app, (r, w, c) => { })|}; }
                public static void Reassigned(Window window, Window other, FocusHandle h) { var w2 = window; w2 = other; window.Close(); w2.Focus(h); }
                public static void SourceReassigned(Window window, Window other, FocusHandle h) { var w2 = window; window = other; window.Close(); w2.Focus(h); }
                public void FromField(FocusHandle h) { var w2 = _field!; _field.Close(); w2.Focus(h); }
                public static void EachLoop(IEnumerable<Window> windows, FocusHandle h) { foreach (var w in windows) { w.Focus(h); var keep = w; keep.Close(); } }
                public static void WhileLoop(Func<bool> more, Func<Window> next, FocusHandle h) { while (more()) { var w = next(); w.Focus(h); var keep = w; keep.Close(); } }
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
        // R14 review: the copy (Alias) was a gap until copies of a local or parameter were followed.
        t.Test("break-it: uses after Close in a method, a lambda and through a copy are caught; callees and deferred uses are gaps", () => Verify.Diagnostics(Prelude + """
            sealed class Probe
            {
                public void Direct(Window w, FocusHandle h) { w.Close(); {|GPX5003:w.Focus(h)|}; }
                public void Lambda(App app, WindowHandle<Root> handle) => app.Defer(a => { handle.Window.Close(); {|GPX5003:handle.Update(a, (r, w, c) => { })|}; });
                public void Alias(Window w, FocusHandle h) { var other = w; w.Close(); {|GPX5003:other.Focus(h)|}; }
                public void Callee(Window w, FocusHandle h) { Shut(w); w.Focus(h); }
                public void Deferred(App app, Window w, FocusHandle h) { app.Defer(_ => w.Focus(h)); w.Close(); }
                static void Shut(Window w) => w.Close();
            }
            """));
    });
}
