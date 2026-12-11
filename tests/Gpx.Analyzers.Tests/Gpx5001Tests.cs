using System.Collections.Immutable;
using Gpx.Testing;

namespace Gpx.Analyzers.Tests;

/// <summary>GPX5001: an owner-less app-wide registration made from an entity whose callback uses the entity.</summary>
public static class Gpx5001Tests
{
    const string Prelude = """
        using Gpx;
        using Gpx.Styling;

        sealed record Save : IAction;
        sealed class Settings { }

        """;

    public static void Register(TestRegistry t) => t.Group("GPX5001", t =>
    {
        t.Test("dropped subscriptions and permanent action listeners that use the entity are reported", () => Verify.Diagnostics(Prelude + """
            sealed class Panel : IRender<Panel>
            {
                int _count;
                public Panel(Context<Panel> cx, App app)
                {
                    {|GPX5001:cx.ObserveGlobal<Settings>(a => _count++)|};
                    _ = {|GPX5001:cx.ObserveTheme((theme, a) => Refresh())|};
                    {|GPX5001:cx.ObserveAppearance(a => cx.Notify())|}.Detach();
                    {|GPX5001:cx.ObserveKeyboardLayout(Changed)|};
                    {|GPX5001:cx.OnThermalStateChange(a => this.Refresh())|};
                    {|GPX5001:cx.OnPowerModeChange(a => { if (a.IsMainThread) Refresh(); })|};
                    {|GPX5001:cx.ObserveNew<Settings>((s, w, c) => _count++)|};
                    {|GPX5001:cx.OnAction<Save>((a, app2) => Refresh())|};
                    {|GPX5001:cx.AddGlobalActionListener(typeof(Save), (a, phase, app2) => Refresh())|};
                    {|GPX5001:app.ObserveGlobal<Settings>(a => _count++)|};
                }

                void Refresh() { }
                void Changed(App app) { }
                public IIntoElement Render(Window window, Context<Panel> cx) => Ui.Div();
            }

            sealed class Model
            {
                public void Wire(Context<Model> cx, App app) => {|GPX5001:app.ObserveGlobal<Settings>(a => cx.Notify())|};
            }
            """));

        t.Test("kept subscriptions, callbacks that do not touch the entity and app-level code are not reported", () => Verify.Diagnostics(Prelude + """
            sealed class Panel : IRender<Panel>
            {
                Subscription? _theme;
                readonly List<Subscription> _subs = new();
                public Panel(Context<Panel> cx, App app)
                {
                    _theme = cx.ObserveTheme((theme, a) => Refresh());
                    _subs.Add(cx.ObserveGlobal<Settings>(a => Refresh()));
                    var kept = cx.ObserveAppearance(a => Refresh());
                    cx.OnRelease((_, _) => kept.Dispose());
                    cx.ObserveGlobal<Settings>(a => a.RefreshWindows());
                    cx.ObserveGlobal<Settings>(a => Log(a));
                    cx.ObserveNew<Settings>((s, w, c) => c.Notify());
                    cx.Observe(cx.Entity, (self, e, c) => Refresh());
                }

                void Refresh() { }
                static void Log(App app) { }
                public IIntoElement Render(Window window, Context<Panel> cx) => Ui.Div();
            }

            static class Startup
            {
                public static void Run(App app)
                {
                    app.OnAction<Save>((a, cx) => cx.RefreshWindows());
                    app.ObserveGlobal<Settings>(a => a.RefreshWindows());
                    app.ObserveTheme((t, a) => a.RefreshWindows());
                }
            }

            sealed class Plain
            {
                int _n;
                public void Wire(App app) => app.ObserveGlobal<Settings>(a => _n++);
            }
            """));

        t.Test("adversarial renames: the report survives renamed contexts, types and callbacks", () => Rename.ForAll(Prelude + """
            sealed class $V$ : IRender<$V$>
            {
                int $n$;
                public $V$(Context<$V$> $cx$)
                {
                    {|GPX5001:$cx$.ObserveGlobal<Settings>($a$ => $n$++)|};
                    {|GPX5001:$cx$.OnAction<Save>(($s$, $app$) => $cx$.Notify())|};
                }
                public IIntoElement Render(Window $w$, Context<$V$> $c$) => Ui.Div();
            }
            """));

        t.Test("the fix keeps the subscription and disposes it on release, under a name free in the member", () => Verify.CodeFix(Prelude + """
            sealed class Panel : IRender<Panel>
            {
                int _count;
                public Panel(Context<Panel> cx)
                {
                    {|GPX5001:cx.ObserveGlobal<Settings>(a => _count++)|};
                    _ = {|GPX5001:cx.ObserveTheme((theme, a) => _count++)|}; // theme
                }

                public void Wire(App app, Context<Panel> self)
                {
                    int subscription = 0;
                    {|GPX5001:app.ObserveGlobal<Settings>(a => _count += subscription)|};
                }

                public IIntoElement Render(Window window, Context<Panel> cx) => Ui.Div();
            }
            """, Prelude.Replace("\r\n", "\n") + """
            sealed class Panel : IRender<Panel>
            {
                int _count;
                public Panel(Context<Panel> cx)
                {
                    var subscription = cx.ObserveGlobal<Settings>(a => _count++);
                    cx.OnRelease((_, _) => subscription.Dispose());
                    var subscription2 = cx.ObserveTheme((theme, a) => _count++);
                    cx.OnRelease((_, _) => subscription2.Dispose()); // theme
                }

                public void Wire(App app, Context<Panel> self)
                {
                    int subscription = 0;
                    var subscription2 = app.ObserveGlobal<Settings>(a => _count += subscription);
                    self.OnRelease((_, _) => subscription2.Dispose());
                }

                public IIntoElement Render(Window window, Context<Panel> cx) => Ui.Div();
            }
            """));

        t.Test("Fix All in one document gives every subscription its own name", () =>
        {
            var (source, _) = Markup.Parse(Prelude + """
                sealed class Panel
                {
                    int _n;
                    public Panel(Context<Panel> cx)
                    {
                        cx.ObserveGlobal<Settings>(a => _n++);
                        cx.ObserveGlobal<Settings>(a => _n--);
                        cx.ObserveKeyboardLayout(a => _n = 0);
                    }
                }
                """);
            var document = Verify.Document(source);
            var compilation = document.Project.GetCompilationAsync().GetAwaiter().GetResult()!;
            var diagnostics = Compiler.Diagnostics(compilation).Where(d => d.Id == "GPX5001").ToImmutableArray();
            Assert.Equal(3, diagnostics.Length);
            var provider = Compiler.CodeFixes.OfType<global::Gpx.Analyzers.CodeFixes.DisposeOnReleaseCodeFix>().Single();
            var action = Verify.Actions(document, diagnostics[0]).Single();
            var fixAll = provider.GetFixAllProvider()!;
            var context = new Microsoft.CodeAnalysis.CodeFixes.FixAllContext(document, provider, Microsoft.CodeAnalysis.CodeFixes.FixAllScope.Document,
                action.EquivalenceKey, ["GPX5001"], new FixedDiagnostics(diagnostics), CancellationToken.None);
            var fix = fixAll.GetFixAsync(context).GetAwaiter().GetResult()!;
            var changed = fix.GetOperationsAsync(CancellationToken.None).GetAwaiter().GetResult()
                .OfType<Microsoft.CodeAnalysis.CodeActions.ApplyChangesOperation>().Single().ChangedSolution.GetDocument(document.Id)!;
            string text = changed.GetTextAsync().GetAwaiter().GetResult().ToString();
            foreach (string name in new[] { "subscription", "subscription2", "subscription3" })
                Assert.True(text.Contains($"var {name} = ", StringComparison.Ordinal) && text.Contains($"{name}.Dispose()", StringComparison.Ordinal), text);
            var after = Compiler.Diagnostics(changed.Project.GetCompilationAsync().GetAwaiter().GetResult()!);
            Assert.Equal(0, after.Length, string.Join("\n", after.Select(Compiler.Describe)) + "\n" + text);
        });

        t.Test("no fix for action listeners, detached subscriptions or a missing context", () => Verify.NoCodeFix(Prelude + """
            sealed class Panel : IRender<Panel>
            {
                int _n;
                public Panel(Context<Panel> cx)
                {
                    {|GPX5001:cx.OnAction<Save>((a, app) => _n++)|};
                    {|GPX5001:cx.ObserveGlobal<Settings>(a => _n++)|}.Detach();
                }
                public void Wire(App app) { {|GPX5001:app.ObserveGlobal<Settings>(a => _n++)|}; }
                public IIntoElement Render(Window window, Context<Panel> cx) => Ui.Div();
            }
            """));

        // Break-it: five misuse variants. Marked ones are caught; the others are documented gaps (docs/ANALYZERS.md#gpx5001).
        t.Test("break-it: static helpers, method groups and constructors are caught; kept but never disposed subscriptions are gaps", () => Verify.Diagnostics(Prelude + """
            sealed class Panel : IRender<Panel>
            {
                int _n;
                Subscription? _kept;
                public Panel(Context<Panel> cx)
                {
                    {|GPX5001:cx.OnAction<Save>((a, app) => _n++)|};
                    {|GPX5001:cx.ObserveGlobal<Settings>(OnSettings)|};
                    Wire(cx);
                    var local = cx.ObserveGlobal<Settings>(a => _n++);
                    _kept = cx.ObserveGlobal<Settings>(a => _n++);
                }
                static void Wire(Context<Panel> cx) { {|GPX5001:cx.ObserveGlobal<Settings>(a => cx.Notify())|}; }
                void OnSettings(App app) => _n++;
                public IIntoElement Render(Window window, Context<Panel> cx) => Ui.Div();
            }
            """));
    });

    sealed class FixedDiagnostics(System.Collections.Immutable.ImmutableArray<Microsoft.CodeAnalysis.Diagnostic> diagnostics)
        : Microsoft.CodeAnalysis.CodeFixes.FixAllContext.DiagnosticProvider
    {
        public override Task<IEnumerable<Microsoft.CodeAnalysis.Diagnostic>> GetDocumentDiagnosticsAsync(Microsoft.CodeAnalysis.Document document, CancellationToken cancellationToken) =>
            Task.FromResult<IEnumerable<Microsoft.CodeAnalysis.Diagnostic>>(diagnostics);
        public override Task<IEnumerable<Microsoft.CodeAnalysis.Diagnostic>> GetProjectDiagnosticsAsync(Microsoft.CodeAnalysis.Project project, CancellationToken cancellationToken) =>
            Task.FromResult<IEnumerable<Microsoft.CodeAnalysis.Diagnostic>>([]);
        public override Task<IEnumerable<Microsoft.CodeAnalysis.Diagnostic>> GetAllDiagnosticsAsync(Microsoft.CodeAnalysis.Project project, CancellationToken cancellationToken) =>
            Task.FromResult<IEnumerable<Microsoft.CodeAnalysis.Diagnostic>>(diagnostics);
    }
}
