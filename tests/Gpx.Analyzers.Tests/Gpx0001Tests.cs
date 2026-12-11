using Gpx.Testing;

namespace Gpx.Analyzers.Tests;

/// <summary>GPX0001: an async lambda or method group bound to a synchronous Gpx callback parameter. Calls that bind to an
/// <c>[Obsolete(error: true)]</c> guard overload stay CS0619 only (no duplicate diagnostic); the code fix repairs both.</summary>
public static class Gpx0001Tests
{
    /// <summary>The NegativeCompile probes whose CS0619 is not an async callback the fix can make synchronous.
    /// <c>OnClickValueTaskExpression</c> is a lambda that is not async and returns a ValueTask: it binds to the guard, and the fix
    /// takes only async lambdas from a CS0619 call, so this guard path stays pinned at compile time with no fix (R12-REVIEW3 finding 7).</summary>
    internal static readonly string[] NotFixable = ["ContextSpawnArguments", "ContextSpawnResultArguments", "OnClickValueTaskExpression", "TypedWindowUpdateArguments"];

    internal static readonly string MethodGroup = """
    using Gpx;

    static class Probe
    {
        static async void Clicked(ClickEvent e, Window w, App app) => await Task.Yield();
        public static void Check() => Ui.Div().OnClick({|GPX0001:Clicked|});
    }
    """;

    internal static readonly string Cast = """
    using Gpx;

    static class Probe
    {
        public static void Check() => Ui.Div().OnClick((Action<ClickEvent, Window, App>)({|GPX0001:async|} (_, _, _) => await Task.Yield()));
    }
    """;

    internal static readonly string UpdateTask = """
    using Gpx;

    static class Probe
    {
        public static void Run(Entity<object> entity, App app) => _ = entity.Update<Task>(app, {|GPX0001:async|} (state, cx) => await Task.Yield());
    }
    """;

    internal static readonly string WireExplicit = """
    using Gpx;
    using Gpx.Components;

    static class Probe
    {
        public static void Check(App app, GridSelection<int> selection, Func<IGridRows<int>> rows) =>
            GridActions.Wire<int>(Ui.Div(), selection, rows, 0, () => 1, (key, col) => "", {|GPX0001:async|} () => await Task.Yield());
    }
    """;

    internal static readonly string WireInferred = """
    using Gpx;
    using Gpx.Components;

    static class Probe
    {
        public static void Check(App app, GridSelection<int> selection, Func<IGridRows<int>> rows) =>
            {|CS0619:GridActions.Wire(Ui.Div(), selection, rows, 0, () => 1, (key, col) => "", async () => await Task.Yield())|};
    }
    """;

    internal static readonly string Subscription = """
    using Gpx;

    static class Probe
    {
        public static Subscription Make() => new Subscription({|GPX0001:async|} () => await Task.Yield());
    }
    """;

    internal static readonly string ReadTask = """
    using Gpx;

    static class Probe
    {
        public static Task<int> Check(Entity<object> entity, App app) => entity.Read(app, {|GPX0001:async|} (state, cx) => { await Task.Yield(); return 1; });
    }
    """;

    internal static readonly string Conditional = """
    using Gpx;

    static class Probe
    {
        public static Div Check(bool flag) => Ui.Div().OnClick(flag ? (_, _, _) => { } : {|GPX0001:async|} (_, _, _) => await Task.Yield());
    }
    """;

    internal static readonly string Synchronous = """
    using Gpx;

    sealed class Counter { public int Count; }

    static class Probe
    {
        public static void Check(Entity<Counter> counter, App app, Window window)
        {
            Ui.Div().OnClick((_, _, cx) => counter.Update(cx, (state, inner) => { state.Count++; inner.Notify(); }));
            Ui.Div().OnClick((_, _, cx) => cx.Spawn(async a => await Task.Yield()));
            counter.Update(app, (state, cx) => cx.Spawn(async (weak, a) => await Task.Yield()));
            _ = app.Spawn(async a => await Task.Yield());
            _ = app.BackgroundExecutor.Run(async () => await Task.Yield());
            int count = counter.Read(app, (state, _) => state.Count);
            window.OnNextFrame((w, cx) => { });
        }
    }
    """;

    internal static readonly string BlindSpots = """
    using Gpx;

    static class Probe
    {
        static Div ClickTarget(Action<ClickEvent, Window, App> f) => Ui.Div().OnClick(f);

        public static void Check(Window window)
        {
            ClickTarget(async (_, _, _) => await Task.Yield());
            Action<ClickEvent, Window, App> stored = async (_, _, _) => await Task.Yield();
            Ui.Div().OnClick(stored);
            window.AccessibilityTreeChanged += async (w, tree) => await Task.Yield();
        }
    }
    """;

    /// <summary>Every shape above, without markup, for the adversarial tests: rejected shapes (with whether the fix applies) and clean ones.</summary>
    internal static readonly (string Name, string Source, bool Fixable)[] Rejected =
        [("MethodGroup", Plain(MethodGroup), false), ("Cast", Plain(Cast), true), ("UpdateTask", Plain(UpdateTask), true),
         ("WireExplicit", Plain(WireExplicit), true), ("WireInferred", Plain(WireInferred), true), ("Subscription", Plain(Subscription), false),
         ("ReadTask", Plain(ReadTask), false), ("Conditional", Plain(Conditional), true),
         ("DiscardedOnClick", Plain(Gpx0001DiscardTests.OnClick), true), ("DiscardedListener", Plain(Gpx0001DiscardTests.Listener), true)];

    internal static readonly (string Name, string Source)[] Clean =
        [("Synchronous", Synchronous), ("BlindSpots", BlindSpots), ("DiscardedClean", Gpx0001DiscardTests.Clean)];

    static string Plain(string markup) => Markup.Parse(markup).Source;

    public static void Register(TestRegistry t) => t.Group("GPX0001", t =>
    {
        t.Test("an async void method group bound to OnClick is reported on the method group and has no fix", () => Verify.NoCodeFix(MethodGroup));

        t.Test("a cast to Action escapes the guard overload; the fix renames the App discard and spawns", () => Verify.CodeFix(Cast, """
            using Gpx;

            static class Probe
            {
                public static void Check() => Ui.Div().OnClick((Action<ClickEvent, Window, App>)((_, _, app) => { var pending = Task.Yield(); app.Spawn(async _ => await pending); }));
            }
            """));

        t.Test("Update<Task> escapes the guard; the fix spawns from the Context parameter", () => Verify.CodeFix(UpdateTask, """
            using Gpx;

            static class Probe
            {
                public static void Run(Entity<object> entity, App app) => _ = entity.Update<Task>(app, (state, cx) => { var pending = Task.Yield(); return cx.Spawn(async (_, _) => await pending); });
            }
            """));

        t.Test("Wire<TKey> with an explicit type argument escapes the partial guard; the fix spawns from the App in scope", () => Verify.CodeFix(WireExplicit, """
            using Gpx;
            using Gpx.Components;

            static class Probe
            {
                public static void Check(App app, GridSelection<int> selection, Func<IGridRows<int>> rows) =>
                    GridActions.Wire<int>(Ui.Div(), selection, rows, 0, () => 1, (key, col) => "", () => { var pending = Task.Yield(); app.Spawn(async _ => await pending); });
            }
            """));

        t.Test("the inferred Wire call hits the guard: CS0619 only, and the fix uses a block body so it cannot rebind to the guard", () => Verify.CodeFix(WireInferred, """
            using Gpx;
            using Gpx.Components;

            static class Probe
            {
                public static void Check(App app, GridSelection<int> selection, Func<IGridRows<int>> rows) =>
                    GridActions.Wire(Ui.Div(), selection, rows, 0, () => 1, (key, col) => "", () => { var pending = Task.Yield(); app.Spawn(async _ => await pending); });
            }
            """));

        t.Test("an unguarded Action parameter (Subscription) is reported; no App in reach means no fix", () => Verify.NoCodeFix(Subscription));

        t.Test("a generic result (Read<R>) inferred as Task<int> is reported; a Task<int> callback has no fix", () => Verify.NoCodeFix(ReadTask));

        t.Test("an async branch of a conditional argument is reported and fixed", () => Verify.CodeFix(Conditional, """
            using Gpx;

            static class Probe
            {
                public static Div Check(bool flag) => Ui.Div().OnClick(flag ? (_, _, _) => { } : (_, _, app) => { var pending = Task.Yield(); app.Spawn(async _ => await pending); });
            }
            """));

        t.Test("synchronous callbacks, Spawn bodies and the async BackgroundExecutor.Run overload are not reported", () => Verify.Diagnostics(Synchronous));

        t.Test("blind spots stay silent: user wrappers, delegates stored first, and events", () => Verify.Diagnostics(BlindSpots));

        t.Test("no Gpx reference: the analyzer stays off", () =>
        {
            var compilation = Microsoft.CodeAnalysis.CSharp.CSharpCompilation.Create("NoGpx",
                [Microsoft.CodeAnalysis.CSharp.CSharpSyntaxTree.ParseText("static class P { static void M(System.Action a) => M(async () => await System.Threading.Tasks.Task.Yield()); }", Compiler.ParseOptions)],
                Compiler.Framework, Compiler.Options);
            Assert.Equal(0, Compiler.Diagnostics(compilation).Length, string.Join("\n", Compiler.Diagnostics(compilation).Select(Compiler.Describe)));
        });

        t.Group("NegativeCompile", t =>
        {
            foreach (string name in NegativeCompileCases())
            {
                t.Test($"{name}: CS0619 only, never GPX0001", () =>
                {
                    var diagnostics = Compiler.Diagnostics(Compiler.Compile(NegativeCompileSource(name)));
                    Assert.True(diagnostics.Length > 0 && diagnostics.All(d => d.Id == "CS0619"),
                        "expected only CS0619:\n  " + string.Join("\n  ", diagnostics.Select(Compiler.Describe)));
                });
                bool fixable = !NotFixable.Contains(name);
                t.Test(fixable ? $"{name}: the fix removes every CS0619 and the result compiles clean" : $"{name}: no fix is offered", () =>
                {
                    var document = Verify.FixAll(Verify.Document(NegativeCompileSource(name)), out int applied);
                    var after = Compiler.Diagnostics(document.Project.GetCompilationAsync().GetAwaiter().GetResult()!);
                    string text = document.GetTextAsync().GetAwaiter().GetResult().ToString();
                    if (fixable)
                        Assert.True(applied > 0 && after.Length == 0, $"applied {applied}; left:\n  {string.Join("\n  ", after.Select(Compiler.Describe))}\n{text}");
                    else
                        Assert.Equal(0, applied, text);
                });
            }
        });
    });

    /// <summary>The case names of tests/Gpx.Core.Tests/NegativeCompile/*.cs.txt (copied next to the binary).</summary>
    internal static IEnumerable<string> NegativeCompileCases()
    {
        string folder = Path.GetDirectoryName(TestFiles.Find("tests/Gpx.Core.Tests/NegativeCompile/OnClick.cs.txt"))!;
        return Directory.GetFiles(folder, "*.cs.txt").Select(f => Path.GetFileName(f)[..^".cs.txt".Length]).Order(StringComparer.Ordinal);
    }

    internal static string NegativeCompileSource(string name) => File.ReadAllText(TestFiles.Find($"tests/Gpx.Core.Tests/NegativeCompile/{name}.cs.txt"));
}
