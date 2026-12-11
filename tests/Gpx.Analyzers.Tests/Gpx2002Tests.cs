using Gpx.Testing;

namespace Gpx.Analyzers.Tests;

/// <summary>GPX2002: Render notifies the view it renders, unconditionally. Notifications inside lambdas and local functions run later
/// (listeners, observers) and stay silent, as do conditional ones.</summary>
public static class Gpx2002Tests
{
    public static void Register(TestRegistry t) => t.Group("GPX2002", t =>
    {
        t.Test("cx.Notify(), cx.Entity.Notify(cx) and cx.Notify(cx.EntityId) in Render are reported", () => Verify.Diagnostics("""
            using Gpx;

            sealed class Ticker : IRender<Ticker>
            {
                public int Ticks;
                public IIntoElement Render(Window window, Context<Ticker> cx)
                {
                    Ticks++;
                    {|GPX2002:cx.Notify()|};
                    {|GPX2002:cx.Entity.Notify(cx)|};
                    {|GPX2002:((App)cx).Notify(cx.EntityId)|};
                    {|GPX2002:cx.Notify(cx.Entity.Id)|};
                    return Ui.Div();
                }
            }
            """));

        t.Test("explicit interface implementations, generic views, nested blocks, try bodies and partial classes are reported", () => Verify.Diagnostics("""
            using Gpx;

            sealed class Box<T> : IRender<Box<T>>
            {
                IIntoElement IRender<Box<T>>.Render(Window window, Context<Box<T>> cx)
                {
                    { {|GPX2002:cx.Notify()|}; }
                    try { {|GPX2002:(cx).Notify()|}; } finally { }
                    using (var scope = new System.IO.MemoryStream()) {|GPX2002:cx.Notify()|};
                    return Ui.Div();
                }
            }

            partial class Split { }
            partial class Split : IRender<Split>
            {
                public IIntoElement Render(Window w, Context<Split> c) { {|GPX2002:c.Notify()|}; return Ui.Div(); }
            }
            """));

        t.Test("listeners, local functions, conditional notifies, other entities and RequestAnimationFrame are not reported", () => Verify.Diagnostics("""
            using Gpx;

            sealed class Calm : IRender<Calm>
            {
                public int Count;
                public bool Dirty;
                public Entity<Calm>? Other;
                public IIntoElement Render(Window window, Context<Calm> cx)
                {
                    if (Dirty) cx.Notify();
                    Dirty = false;
                    void Later() => cx.Notify();
                    Other?.Notify(cx);
                    if (Other is { } other) other.Notify(cx);
                    _ = Dirty && Notify(cx);
                    foreach (var i in new[] { 1 }) cx.Notify();
                    try { } catch { cx.Notify(); }
                    window.RequestAnimationFrame();
                    return Ui.Div().Id("bump").OnClick(cx.Listener<ClickEvent>((self, e, w, c) => { self.Count++; c.Notify(); }));
                }
                static bool Notify(Context<Calm> c) { c.Notify(); return true; }
                public void Bump(Context<Calm> cx) { Count++; cx.Notify(); }
            }

            sealed class EarlyReturn : IRender<EarlyReturn>
            {
                public bool Idle;
                public IIntoElement Render(Window window, Context<EarlyReturn> cx)
                {
                    if (Idle) return Ui.Div();
                    cx.Notify();
                    return Ui.Div();
                }
            }
            """));

        t.Test("a method named Render that does not implement IRender<T>.Render is not reported", () => Verify.Diagnostics("""
            using Gpx;

            sealed class NotAView
            {
                public IIntoElement Render(Window window, Context<NotAView> cx) { cx.Notify(); return Ui.Div(); }
            }

            sealed class Other : IRender<Other>
            {
                public IIntoElement Render(Window window, Context<Other> cx) => Ui.Div();
                public IIntoElement Render(Window window, Context<Other> cx, int extra) { cx.Notify(); return Ui.Div(); }
            }
            """));

        t.Test("adversarial renames: the report survives renamed parameters, types and locals", () => Rename.ForAll("""
            using Gpx;

            sealed class $V$ : IRender<$V$>
            {
                public int $n$;
                public IIntoElement Render(Window $w$, Context<$V$> $cx$)
                {
                    var $local$ = $cx$;
                    {|GPX2002:$cx$.Notify()|};
                    $local$.Notify();
                    return Ui.Div().Id("bump").OnClick($cx$.Listener<ClickEvent>(($self$, $e$, $w2$, $c$) => $c$.Notify()));
                }
            }
            """));

        t.Test("the first fix deletes the notify", () => Verify.CodeFix("""
            using Gpx;

            sealed class Ticker : IRender<Ticker>
            {
                public int Ticks;
                public IIntoElement Render(Window _, Context<Ticker> cx)
                {
                    Ticks++;
                    {|GPX2002:cx.Notify()|};
                    return Ui.Div();
                }
            }
            """, """
            using Gpx;

            sealed class Ticker : IRender<Ticker>
            {
                public int Ticks;
                public IIntoElement Render(Window _, Context<Ticker> cx)
                {
                    Ticks++;
                    return Ui.Div();
                }
            }
            """));

        t.Test("the animation fix replaces the notify with window.RequestAnimationFrame()", () =>
        {
            var (source, _) = Markup.Parse("""
                using Gpx;

                sealed class Ticker : IRender<Ticker>
                {
                    public int Ticks;
                    public IIntoElement Render(Window window, Context<Ticker> cx)
                    {
                        Ticks++;
                        cx.Notify(); // keep animating
                        return Ui.Div();
                    }
                }
                """);
            var document = Verify.Document(source);
            var diagnostic = Compiler.Diagnostics(document.Project.GetCompilationAsync().GetAwaiter().GetResult()!).Single(d => d.Id == "GPX2002");
            var actions = Verify.Actions(document, diagnostic);
            Assert.Equal("Delete the notify|Call window.RequestAnimationFrame() instead (animation: redraws only this window and runs no observers)",
                string.Join("|", actions.Select(a => a.Title)));
            var changed = actions[1].GetOperationsAsync(CancellationToken.None).GetAwaiter().GetResult()
                .OfType<Microsoft.CodeAnalysis.CodeActions.ApplyChangesOperation>().Single().ChangedSolution.GetDocument(document.Id)!;
            string text = changed.GetTextAsync().GetAwaiter().GetResult().ToString();
            Assert.True(text.Contains("        window.RequestAnimationFrame(); // keep animating\n", StringComparison.Ordinal) ||
                text.Contains("        window.RequestAnimationFrame(); // keep animating\r\n", StringComparison.Ordinal), text);
            var after = Compiler.Diagnostics(changed.Project.GetCompilationAsync().GetAwaiter().GetResult()!);
            Assert.Equal(0, after.Length, string.Join("\n", after.Select(Compiler.Describe)));
        });

        t.Test("only the delete fix has Fix All; the animation fix escapes a keyword window name", () =>
        {
            var providers = Compiler.CodeFixes.Where(p => p.FixableDiagnosticIds.Contains("GPX2002")).ToArray();
            Assert.Equal("DeleteNotifyCodeFix:True|RequestAnimationFrameCodeFix:False",
                string.Join("|", providers.Select(p => $"{p.GetType().Name}:{p.GetFixAllProvider() is not null}")));
            var (source, _) = Markup.Parse("""
                using Gpx;

                sealed class Ticker : IRender<Ticker>
                {
                    public IIntoElement Render(Window @event, Context<Ticker> cx)
                    {
                        // keep animating
                        cx.Notify();
                        return Ui.Div();
                    }
                }
                """);
            var document = Verify.Document(source);
            var diagnostic = Compiler.Diagnostics(document.Project.GetCompilationAsync().GetAwaiter().GetResult()!).Single(d => d.Id == "GPX2002");
            var action = Verify.Actions(document, diagnostic).Single();
            var changed = action.GetOperationsAsync(CancellationToken.None).GetAwaiter().GetResult()
                .OfType<Microsoft.CodeAnalysis.CodeActions.ApplyChangesOperation>().Single().ChangedSolution.GetDocument(document.Id)!;
            Assert.True(changed.GetTextAsync().GetAwaiter().GetResult().ToString().Contains("@event.RequestAnimationFrame();", StringComparison.Ordinal), action.Title);
            var after = Compiler.Diagnostics(changed.Project.GetCompilationAsync().GetAwaiter().GetResult()!);
            Assert.Equal(0, after.Length, string.Join("\n", after.Select(Compiler.Describe)));
        });

        t.Test("no fix for a notify that is not a statement of a block, or has a comment before it, with a discarded Window", () => Verify.NoCodeFix("""
            using Gpx;

            sealed class Ticker : IRender<Ticker>
            {
                public IIntoElement Render(Window _, Context<Ticker> cx)
                {
                    using (var scope = new System.IO.MemoryStream()) {|GPX2002:cx.Notify()|};
                    // redraw
                    {|GPX2002:cx.Notify()|};
                    return Ui.Div();
                }
            }
            """));

        // Break-it: five misuse variants. Marked ones are caught; the others are documented gaps (docs/ANALYZERS.md#gpx2002).
        t.Test("break-it: notifies after try and inside using are caught; helpers, entity locals and Defer are gaps", () => Verify.Diagnostics("""
            using Gpx;

            sealed class View : IRender<View>
            {
                public IIntoElement Render(Window window, Context<View> cx)
                {
                    try { } finally { }
                    {|GPX2002:cx.Notify()|};
                    using (var scope = new System.IO.MemoryStream()) { {|GPX2002:cx.Notify()|}; }
                    Poke(cx);
                    var me = cx.Entity;
                    me.Notify(cx);
                    cx.Defer(app => cx.Entity.Notify(app));
                    return Ui.Div();
                }
                static void Poke(Context<View> c) => c.Notify();
            }
            """));
    });
}
