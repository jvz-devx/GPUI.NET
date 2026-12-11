using Gpx.Headless;
using Gpx.Testing;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Operations;

namespace Gpx.Analyzers.Tests;

/// <summary>The shared rule helpers: the callback-timing table, the execution-context classifier, the use-after helper, and the
/// unconditional-statement and same-entity helpers. Probes use markup: <c>{|Deferred:x()|}</c> says the operation at that span runs
/// in that context; <c>{|A:...|}</c> and <c>{|B:...|}</c> mark the two operations of a use-after question.</summary>
public static class InfrastructureTests
{
    static CallbackTimingTable Table => CallbackTimingTable.Default;

    public static void Register(TestRegistry t) => t.Group("infrastructure", t =>
    {
        TimingTable(t);
        Classifier(t);
        UseAfterHelper(t);
        StatementHelpers(t);
    });

    // ---- timing table ------------------------------------------------------------------------------------------------------------

    static void TimingTable(TestRegistry t)
    {
        t.Test("timing table: every public delegate parameter of Gpx, Components, Kit, Headless and Testing has a line", () =>
        {
            var missing = PublicCallbackParameters().Select(p => p.Key).Where(k => !Table.Covers(k)).Distinct()
                .Select(k => $"{k.Type} | {k.Member} | {k.Parameter}").Order(StringComparer.Ordinal).ToList();
            if (missing.Count > 0) Assert.Fail($"{missing.Count} callback parameter(s) have no CallbackTiming.txt line:\n  " + string.Join("\n  ", missing));
        });

        t.Test("timing table: every exact line names a parameter or method body that exists", () =>
        {
            var compilation = ApiCompilation();
            var keys = PublicCallbackParameters().Select(p => p.Key).ToHashSet();
            var stale = new List<string>();
            foreach (var (type, member, parameter, _) in Table.Entries)
            {
                if (type.StartsWith("System.", StringComparison.Ordinal))
                {
                    if (compilation.GetTypeByMetadataName(type) is null) stale.Add($"{type} (no such type)");
                    continue;
                }
                if (member == "*" || parameter == "*") continue;
                bool exists = parameter == CallbackTimingTable.Body
                    ? compilation.GetTypeByMetadataName(type.Replace('+', '.'))?.GetMembers(member).Any() == true
                    : keys.Contains((type, member, parameter));
                if (!exists) stale.Add($"{type} | {member} | {parameter}");
            }
            if (stale.Count > 0) Assert.Fail("CallbackTiming.txt lines that match nothing:\n  " + string.Join("\n  ", stale));
        });

        t.Test("timing table: a malformed or duplicate line is rejected with its line number", () =>
        {
            Assert.True(Assert.Throws<FormatException>(() => CallbackTimingTable.Parse("# x\nGpx.App | Defer | f\n")).Message.Contains("line 2"));
            Assert.True(Assert.Throws<FormatException>(() => CallbackTimingTable.Parse("Gpx.App | Defer | f | Later\n")).Message.Contains("line 1"));
            Assert.True(Assert.Throws<FormatException>(() => CallbackTimingTable.Parse("A | b | c | Deferred\nA | b | c | Unknown\n")).Message.Contains("duplicate"));
        });

        t.Test("timing table: an exact member and parameter win over wildcards", () =>
        {
            var compilation = ApiCompilation();
            var app = compilation.GetTypeByMetadataName("Gpx.App")!;
            var spawn = app.GetMembers("Spawn").OfType<IMethodSymbol>().First().Parameters[0];
            var defer = app.GetMembers("Defer").OfType<IMethodSymbol>().First(m => !m.GetAttributes().Any()).Parameters[0];
            var table = CallbackTimingTable.Parse("Gpx.App | * | * | Deferred\nGpx.App | Spawn | f | SpawnBody\n");
            Assert.Equal(CallbackTiming.SpawnBody, table.ForParameter(spawn));
            Assert.Equal(CallbackTiming.Deferred, table.ForParameter(defer));
        });

        t.Test("timing table: a user type with a table name matches no line", () =>
        {
            var compilation = CSharpCompilation.Create("User", [CSharpSyntaxTree.ParseText("""
                namespace Gpx
                {
                    public sealed class App { public void Defer(System.Action<App> f) { } }
                    public interface IRender<T> { object Render(); }
                    public sealed class View : IRender<View> { public object Render() => this; }
                }
                """, Compiler.ParseOptions)], Compiler.Framework, Compiler.Options);
            var defer = compilation.GetTypeByMetadataName("Gpx.App")!.GetMembers("Defer").OfType<IMethodSymbol>().Single().Parameters[0];
            var render = compilation.GetTypeByMetadataName("Gpx.View")!.GetMembers("Render").OfType<IMethodSymbol>().Single();
            Assert.True(Table.ForParameter(defer) is null, $"user Gpx.App.Defer matched {Table.ForParameter(defer)}");
            Assert.True(Table.ForBody(render) is null, $"user Gpx.IRender<T>.Render matched {Table.ForBody(render)}");
            var app = ApiCompilation().GetTypeByMetadataName("Gpx.App")!;
            Assert.Equal(CallbackTiming.Deferred, Table.ForParameter(app.GetMembers("Defer").OfType<IMethodSymbol>().First(m => !m.GetAttributes().Any()).Parameters[0]));
        });

        // R12-REVIEW3 finding 13: the frame-phase lines checked against a headless window. Each callback records the phase the window
        // is in when it runs (the guard message of a paint method names it).
        t.Test("timing table: ContainerQuery and List builders run in Prepaint; UniformList rows in Layout and Prepaint; Render in Prepaint under them", () =>
        {
            using var cx = TestAppContext.New(new Size(200, 200));
            var window = cx.AddEmptyWindow();
            var seen = new SortedDictionary<string, SortedSet<string>>(StringComparer.Ordinal);
            void Record(string what, Window w)
            {
                if (!seen.TryGetValue(what, out var phases)) seen[what] = phases = new SortedSet<string>(StringComparer.Ordinal);
                phases.Add(PhaseOf(w));
            }
            var top = cx.New(() => new PhaseView(w => Record("Render", w)));
            var nested = cx.New(() => new PhaseView(w => Record("Render under ContainerQuery", w)));
            var row = cx.New(() => new PhaseView(w => Record("Render in a List row", w)));
            var cached = cx.New(() => new PhaseView(w => Record("Render of a cached view", w)));
            var list = new ListState(1);
            window.Draw((_, _) => Ui.Div().Size(200)
                .Child(top.ToAnyView())
                .Child(Ui.ContainerQuery((_, w, _) => { Record("ContainerQuery", w); return nested.ToAnyView(); }).W(50).H(20))
                .Child(Ui.List(list, (_, w, _) => { Record("List", w); return row.ToAnyView(); }).W(50).H(20))
                .Child(Ui.UniformList("rows", 1, (range, w, _) => { Record("UniformList", w); return range.Select(_ => Ui.Div().H(10)); }).W(50))
                .Child(cached.ToAnyView().Cached(s => s.Size(10))));
            Assert.Equal(
                "ContainerQuery: Prepaint; List: Prepaint; Render: Layout; Render in a List row: Prepaint; Render of a cached view: Prepaint; " +
                "Render under ContainerQuery: Prepaint; UniformList: Layout+Prepaint",
                string.Join("; ", seen.Select(e => e.Key + ": " + string.Join("+", e.Value))));
            // The builders run in Prepaint (ContainerQuery, List) or in both phases (UniformList): the table files them all as
            // FrameLayoutOrPrepaint, through Ui and through the element constructors.
            var api = ApiCompilation();
            string Builder(string type, string member) => $"{type}.{member}: " + Table.ForParameter(api.GetTypeByMetadataName(type)!.GetMembers(member)
                .OfType<IMethodSymbol>().SelectMany(m => m.Parameters).Single(p => p.Type.TypeKind == TypeKind.Delegate));
            Assert.Equal(
                "Gpx.Ui.ContainerQuery: FrameLayoutOrPrepaint; Gpx.Ui.List: FrameLayoutOrPrepaint; Gpx.Ui.UniformList: FrameLayoutOrPrepaint; " +
                "Gpx.ContainerQuery..ctor: FrameLayoutOrPrepaint; Gpx.ListElement..ctor: FrameLayoutOrPrepaint; Gpx.UniformList..ctor: FrameLayoutOrPrepaint",
                string.Join("; ", new[] { Builder("Gpx.Ui", "ContainerQuery"), Builder("Gpx.Ui", "List"), Builder("Gpx.Ui", "UniformList"),
                    Builder("Gpx.ContainerQuery", ".ctor"), Builder("Gpx.ListElement", ".ctor"), Builder("Gpx.UniformList", ".ctor") }));
        });

        t.Test("timing table: Window.ReplaceRoot builds the view the way App.New does, with its entity leased", () =>
        {
            using var cx = TestAppContext.New(new Size(100, 100));
            var window = cx.AddEmptyWindow();
            string? fromNew = null, fromReplaceRoot = null;
            cx.Update(app => app.New<PhaseView>(context => { fromNew = LeaseOf(context); return new PhaseView(_ => { }); }));
            window.Window.ReplaceRoot<PhaseView>(cx.App, (_, context) => { fromReplaceRoot = LeaseOf(context); return new PhaseView(_ => { }); });
            Assert.Equal("leased", fromNew);
            Assert.Equal("leased", fromReplaceRoot);
            Assert.Equal(CallbackTiming.InlineLeased, Table.ForParameter(ApiCompilation().GetTypeByMetadataName("Gpx.Window")!
                .GetMembers("ReplaceRoot").OfType<IMethodSymbol>().Single().Parameters[1]));
        });
    }

    /// <summary>The frame phase <paramref name="window"/> is in, read from the guard of a paint method ("called during Layout").</summary>
    static string PhaseOf(Window window)
    {
        try
        {
            window.PaintUnderline(new Point(0, 10), 20, new UnderlineStyle(1), Rgba.Black);
            return "Paint";
        }
        catch (InvalidOperationException error)
        {
            var match = System.Text.RegularExpressions.Regex.Match(error.Message, @"called during (\w+)");
            return match.Success ? match.Groups[1].Value : error.Message;
        }
    }

    /// <summary>"leased" when the context's entity is leased while its builder runs, else what an Update on it does.</summary>
    static string LeaseOf(Context<PhaseView> context)
    {
        try
        {
            context.Entity.Update(context, (_, _) => { });
            return "not leased";
        }
        catch (EntityAlreadyBorrowedException) { return "leased"; }
        catch (Exception error) { return error.GetType().Name; }
    }

    sealed class PhaseView(Action<Window> rendered) : IRender<PhaseView>
    {
        public IIntoElement Render(Window window, Context<PhaseView> cx)
        {
            rendered(window);
            return Ui.Div().Size(10);
        }
    }

    /// <summary>Every delegate-typed parameter of a public or protected member of a public type in the Gpx assemblies, except members
    /// that are [Obsolete(error: true)] guards (the compiler rejects every call).</summary>
    static IEnumerable<(IMethodSymbol Method, IParameterSymbol Parameter, (string Type, string Member, string Parameter) Key)> PublicCallbackParameters()
    {
        var compilation = ApiCompilation();
        var gpx = GpxSymbols.TryCreate(compilation)!;
        foreach (var assembly in compilation.References.Select(compilation.GetAssemblyOrModuleSymbol).OfType<IAssemblySymbol>()
                     .Where(a => a.Name is "Gpx" or "Gpx.Components" or "Gpx.Kit" or "Gpx.Platform.Headless" or "Gpx.Testing"))
            foreach (var type in Types(assembly.GlobalNamespace).Where(t => t.TypeKind != TypeKind.Delegate))
                foreach (var method in type.GetMembers().OfType<IMethodSymbol>())
                {
                    if (method.DeclaredAccessibility is not (Accessibility.Public or Accessibility.Protected or Accessibility.ProtectedOrInternal)) continue;
                    if (gpx.IsObsoleteError(method) || method.AssociatedSymbol is { } owner && gpx.IsObsoleteError(owner)) continue;
                    foreach (var parameter in method.Parameters)
                        if (parameter.Type.TypeKind == TypeKind.Delegate && parameter.RefKind != RefKind.Out)
                            yield return (method, parameter, CallbackTimingTable.Key(method, parameter));
                }
    }

    static IEnumerable<INamedTypeSymbol> Types(INamespaceSymbol ns)
    {
        foreach (var type in ns.GetTypeMembers())
            foreach (var t in Nested(type))
                yield return t;
        foreach (var child in ns.GetNamespaceMembers())
            foreach (var t in Types(child))
                yield return t;

        static IEnumerable<INamedTypeSymbol> Nested(INamedTypeSymbol type)
        {
            if (type.DeclaredAccessibility != Accessibility.Public) yield break;
            yield return type;
            foreach (var nested in type.GetTypeMembers())
                foreach (var t in Nested(nested))
                    yield return t;
        }
    }

    static readonly Lazy<CSharpCompilation> s_api = new(() => CSharpCompilation.Create("Api", [],
        Compiler.Framework.Concat(new[] { "Gpx", "Gpx.Components", "Gpx.Kit", "Gpx.Platform.Headless", "Gpx.Testing" }.Select(Compiler.GpxAssembly)),
        Compiler.Options));

    static CSharpCompilation ApiCompilation() => s_api.Value;

    // ---- classifier ------------------------------------------------------------------------------------------------------------

    static void Classifier(TestRegistry t)
    {
        t.Test("classifier: Render is layout; listeners, Spawn, Update and Canvas callbacks inside it have their own timing", () => Contexts("""
            using Gpx;

            sealed class View : IRender<View>
            {
                int count;
                Entity<View>? other;

                public IIntoElement Render(Window window, Context<View> cx)
                {
                    {|FrameLayout:count++|};
                    other?.Update(cx, (v, c) => {|InlineLeased:v.count++|});
                    other?.Read(cx, (v, a) => {|InlineUnleased:v.count|});
                    cx.Spawn(async (weak, app) => { await Task.Yield(); {|SpawnBody:count++|}; });
                    cx.Listener<ClickEvent>((v, e, w, c) => {|DeferredLeased:v.count++|});
                    app(cx).Defer(a => {|Deferred:count++|});
                    _ = cx.BackgroundExecutor.Run(() => {|OffThread:count++|});
                    _ = Task.Run(() => {|OffThread:count++|});
                    _ = Ui.Canvas((b, w, a) => {|FramePrepaint:count|}, (b, s, w, a) => {|FramePaint:count++|});
                    return Ui.Div().Id("root").OnClick((e, w, a) => {|Deferred:count++|});
                }

                static App app(App a) => a;
            }
            """));

        t.Test("classifier: the chain looks through inline callbacks to the frame phase or deferred context around them", () =>
        {
            var (source, expected) = Markup.Parse("""
                using Gpx;

                sealed class View : IRender<View>
                {
                    int count;
                    Entity<View>? other;

                    public IIntoElement Render(Window window, Context<View> cx)
                    {
                        other?.Update(cx, (v, c) => other.Read(c, (w, a) => {|Render:w.count|}));
                        return Ui.Div().OnClick((e, w, a) => other?.Update(a, (v, c) => {|Click:v.count++|}));
                    }
                }
                """);
            var compilation = Compiler.Compile(source);
            var model = compilation.GetSemanticModel(compilation.SyntaxTrees.First());
            string Chain(string id) => string.Join(" > ", ExecutionContexts.Chain(OperationAt(model, expected.Single(e => e.Id == id).Span), Table).Select(c => c.Timing));
            Assert.Equal("InlineUnleased > InlineLeased > FrameLayout", Chain("Render"));
            Assert.Equal("InlineLeased > Deferred", Chain("Click"));
        });

        t.Test("classifier: stored or user-passed lambdas, and plain methods, are Unknown", () => Contexts("""
            using Gpx;

            static class Probe
            {
                static void Run(Action a) => a();

                public static void Check(App app)
                {
                    int n = 0;
                    {|Unknown:n++|};
                    Action stored = () => {|Unknown:n++|};
                    Run(() => {|Unknown:n++|});
                    app.Defer(stored is null ? a => {|Deferred:n++|} : a => {|Deferred:n--|});
                }
            }
            """));

        t.Test("classifier: a local function takes the common context of its uses, else Unknown", () => Contexts("""
            using Gpx;

            static class Probe
            {
                public static void Check(App app)
                {
                    int n = 0;
                    void Later(App a) { {|Deferred:n++|}; }
                    void Mixed() { {|Unknown:n++|}; }
                    app.Defer(Later);
                    app.Defer(a => Later(a));
                    app.Defer(a => Mixed());
                    Mixed();
                }
            }
            """));

        t.Test("classifier: Element overrides run in their own phase", () => Contexts("""
            using Gpx;

            sealed class Box : Element<int, int>
            {
                int n;
                public override (LayoutId, int) RequestLayout(GlobalElementId id, Window window, App cx) { {|FrameLayout:n++|}; return default; }
                public override int Prepaint(GlobalElementId id, Bounds bounds, ref int layout, Window window, App cx) => {|FramePrepaint:n++|};
                public override void Paint(GlobalElementId id, Bounds bounds, ref int layout, ref int prepaint, Window window, App cx) { {|FramePaint:n++|}; }
            }
            """));
    }

    static void Contexts(string markup)
    {
        var (source, expected) = Markup.Parse(markup);
        var compilation = Compiler.Compile(source);
        var errors = Compiler.Diagnostics(compilation).Where(d => d.Severity == DiagnosticSeverity.Error).ToList();
        Assert.True(errors.Count == 0, "probe does not compile:\n  " + string.Join("\n  ", errors.Select(Compiler.Describe)));
        var tree = compilation.SyntaxTrees.First(); var model = compilation.GetSemanticModel(tree);
        var failures = new List<string>();
        foreach (var e in expected)
        {
            var operation = OperationAt(model, e.Span);
            var actual = ExecutionContexts.Classify(operation, Table);
            if (actual.Timing.ToString() != e.Id) failures.Add($"'{source.Substring(e.Span.Start, e.Span.Length)}' at {e.Span}: expected {e.Id}, got {actual}");
        }
        if (failures.Count > 0) Assert.Fail(string.Join("\n", failures));
    }

    static IOperation OperationAt(SemanticModel model, Microsoft.CodeAnalysis.Text.TextSpan span)
    {
        for (var node = model.SyntaxTree.GetRoot().FindNode(span, getInnermostNodeForTie: true); node is not null; node = node.Parent)
            if (model.GetOperation(node) is { } operation) return operation;
        throw new AssertionException($"no operation at {span}");
    }

    // ---- use-after -------------------------------------------------------------------------------------------------------------

    static void UseAfterHelper(TestRegistry t)
    {
        Case("straight line: B after A on every path", true, true, """
            static class P { static void M(System.IDisposable d) { {|A:d.Dispose()|}; {|B:d.ToString()|}; } }
            """);
        Case("B before A is not after it", false, false, """
            static class P { static void M(System.IDisposable d) { {|B:d.ToString()|}; {|A:d.Dispose()|}; } }
            """);
        Case("B in one branch: some path, not every path", true, false, """
            static class P { static void M(System.IDisposable d, bool f) { {|A:d.Dispose()|}; if (f) {|B:d.ToString()|}; } }
            """);
        Case("a reassignment in between resets the symbol", false, false, """
            static class P { static void M(System.IDisposable d, System.IDisposable e) { {|A:d.Dispose()|}; d = e; {|B:d.ToString()|}; } }
            """, symbol: "d");
        Case("a reassignment on one branch leaves the other path", true, false, """
            static class P { static void M(System.IDisposable d, System.IDisposable e, bool f) { {|A:d.Dispose()|}; if (f) d = e; {|B:d.ToString()|}; } }
            """, symbol: "d");
        Case("a loop brings B round after A", true, false, """
            static class P { static void M(System.IDisposable d, int n) { for (int i = 0; i < n; i++) { {|B:d.ToString()|}; {|A:d.Dispose()|}; } } }
            """);
        Case("a lambda body is not after the code around it", false, false, """
            static class P { static void M(System.IDisposable d) { {|A:d.Dispose()|}; System.Action a = () => {|B:d.ToString()|}; } }
            """);
        Case("inside one lambda, its own flow counts", true, true, """
            static class P { static void M(System.IDisposable d) { System.Action a = () => { {|A:d.Dispose()|}; {|B:d.ToString()|}; }; } }
            """);
        Case("after an await in an async method", true, true, """
            static class P { static async System.Threading.Tasks.Task M(System.IDisposable d) { {|A:await System.Threading.Tasks.Task.Yield()|}; {|B:d.ToString()|}; } }
            """);

        Case("a finally after A runs B on every path", true, true, """
            static class P { static void M(System.IDisposable d) { try { {|A:d.Dispose()|}; } finally { {|B:d.ToString()|}; } } }
            """);
        Case("a return inside the try still runs the finally", true, true, """
            static class P { static void M(System.IDisposable d, bool f) { try { {|A:d.Dispose()|}; if (f) return; d.GetHashCode(); } finally { {|B:d.ToString()|}; } } }
            """);
        Case("nested finally regions run innermost first, then the outer one", true, true, """
            static class P { static void M(System.IDisposable d) { try { try { {|A:d.Dispose()|}; } finally { d.GetHashCode(); } } finally { {|B:d.ToString()|}; } } }
            """);
        Case("a return through a finally does not reach the code after the try", false, false, """
            static class P { static void M(System.IDisposable d, bool f) { try { if (f) { {|A:d.Dispose()|}; return; } } finally { d.GetHashCode(); } {|B:d.ToString()|}; } }
            """);
        Case("normal completion of the try runs the finally, then the code after it", true, true, """
            static class P { static void M(System.IDisposable d) { try { {|A:d.Dispose()|}; } finally { d.GetHashCode(); } {|B:d.ToString()|}; } }
            """);
        Case("from inside a finally, the code after the try", true, true, """
            static class P { static void M(System.IDisposable d) { try { d.GetHashCode(); } finally { {|A:d.Dispose()|}; } {|B:d.ToString()|}; } }
            """);
        Case("a write in the finally resets the symbol", false, false, """
            static class P { static void M(System.IDisposable d, System.IDisposable e) { try { {|A:d.Dispose()|}; } finally { d = e; } {|B:d.ToString()|}; } }
            """, symbol: "d");

        void Case(string name, bool some, bool every, string markup, string? symbol = null) => t.Test($"use-after: {name}", () =>
        {
            var (source, expected) = Markup.Parse(markup);
            var compilation = Compiler.Compile(source);
            var errors = Compiler.Diagnostics(compilation).Where(d => d.Severity == DiagnosticSeverity.Error).ToList();
            Assert.True(errors.Count == 0, "probe does not compile:\n  " + string.Join("\n  ", errors.Select(Compiler.Describe)));
            var model = compilation.GetSemanticModel(compilation.SyntaxTrees.First());
            var root = OperationAt(model, model.SyntaxTree.GetRoot().DescendantNodes().OfType<Microsoft.CodeAnalysis.CSharp.Syntax.MethodDeclarationSyntax>().First().Span);
            IOperation Find(string id)
            {
                var span = expected.Single(e => e.Id == id).Span;
                return root.DescendantsAndSelf().Where(o => o.Syntax.Span == span).OrderBy(o => o.Syntax.Span.Length).First();
            }
            var a = Find("A"); var b = Find("B");
            ISymbol? s = symbol is null ? null : root.Descendants().OfType<IParameterReferenceOperation>().First(p => p.Parameter.Name == symbol).Parameter;
            Assert.Equal(some, UseAfter.IsReachedAfter(a, b, s, onEveryPath: false), "some path");
            Assert.Equal(every, UseAfter.IsReachedAfter(a, b, s, onEveryPath: true), "every path");
        });
    }

    // ---- unconditional and same-entity ------------------------------------------------------------------------------------------

    static void StatementHelpers(TestRegistry t)
    {
        t.Test("unconditional: branches, loops, ?? and ?., catch, lambdas and local functions are conditional; conditions are not", () =>
        {
            var (source, expected) = Markup.Parse("""
                static class P
                {
                    static int F() => 0;
                    static object? G() => null;
                    static void M(bool c, object? o, int[] xs)
                    {
                        {|U:F()|};
                        if ({|U:F()|} > 0) {|C:F()|}; else {|C:F()|};
                        _ = c ? {|C:F()|} : {|C:F()|};
                        _ = c && {|C:F()|} > 0;
                        _ = {|U:F()|} > 0 || c;
                        o ??= {|C:G()|};
                        _ = o ?? {|C:G()|};
                        _ = o?.Equals({|C:G()|});
                        foreach (var x in xs) {|C:F()|};
                        switch (o) { case null: {|C:F()|}; break; }
                        try { {|U:F()|}; } catch { {|C:F()|}; } finally { {|U:F()|}; }
                        System.Action a = () => {|U:F()|};
                        void L() { {|U:F()|}; }
                    }
                }
                """);
            var compilation = Compiler.Compile(source);
            var model = compilation.GetSemanticModel(compilation.SyntaxTrees.First());
            var failures = expected.Where(e => Statements.IsUnconditional(OperationAt(model, e.Span)) != (e.Id == "U"))
                .Select(e => $"{e.Id} '{source.Substring(e.Span.Start, e.Span.Length)}' at {e.Span}").ToList();
            if (failures.Count > 0) Assert.Fail("wrong verdicts:\n  " + string.Join("\n  ", failures));
        });

        t.Test("same entity: one symbol, a never-reassigned alias, cx.Entity, and the Context of an Update lambda", () =>
        {
            var (source, expected) = Markup.Parse("""
                using Gpx;

                sealed class S { }

                static class P
                {
                    static void M(Entity<S> e, Entity<S> f, App app)
                    {
                        var alias = e;
                        var moved = e;
                        moved = f;
                        e.Update(app, (s, cx) =>
                        {
                            _ = {|E1:e|};
                            _ = {|E2:alias|};
                            _ = {|E3:cx.Entity|};
                            _ = {|N1:f|};
                            _ = {|N2:moved|};
                        });
                    }
                }
                """);
            var compilation = Compiler.Compile(source);
            var model = compilation.GetSemanticModel(compilation.SyntaxTrees.First());
            var gpx = GpxSymbols.TryCreate(compilation)!;
            IOperation Op(string id) => OperationAt(model, expected.Single(x => x.Id == id).Span);
            foreach (string same in new[] { "E2", "E3" })
                Assert.True(Statements.IsSameEntity(Op("E1"), Op(same), gpx, Table), $"E1 and {same} should be the same entity");
            foreach (string other in new[] { "N1", "N2" })
                Assert.False(Statements.IsSameEntity(Op("E1"), Op(other), gpx, Table), $"E1 and {other} should not be proven the same");
        });
    }
}
