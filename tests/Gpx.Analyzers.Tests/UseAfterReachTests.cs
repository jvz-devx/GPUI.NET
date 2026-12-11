using Gpx.Testing;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.FlowAnalysis;
using Microsoft.CodeAnalysis.Operations;

namespace Gpx.Analyzers.Tests;

/// <summary>The R10-THREAD additions to the shared use-after helper: <see cref="UseAfter.Graph(ControlFlowGraph, IOperation, CancellationToken)"/>
/// and <see cref="UseAfter.ReachedAfter"/>. Markup: <c>A</c> marks the starts, <c>Y</c> operations reached after one, <c>N</c>
/// operations that are not.</summary>
public static class UseAfterReachTests
{
    public static void Register(TestRegistry t) => t.Group("use-after reach", t =>
    {
        Case(t, "straight line, and the code before the start is not reached", """
            static class P { static async Task M(IDisposable d) { {|N:d.ToString()|}; {|A:await Task.Yield()|}; {|Y:d.Dispose()|}; } }
            """);
        Case(t, "a call taking the awaited value is after the await; an argument before it is not", """
            static class P { static void Use(string s, int n) { } static async Task M(IDisposable d) { Use({|N:d.ToString()|}, {|A:await Task.FromResult(1)|}); {|Y:d.Dispose()|}; } }
            """, contains: "Use(");
        Case(t, "catch and finally handlers of an enclosing try are reached; code after the try too", """
            static class P { static async Task M(IDisposable d) { try { {|A:await Task.Yield()|}; } catch (Exception) { {|Y:d.Dispose()|}; } finally { {|Y:d.ToString()|}; } {|Y:d.GetHashCode()|}; } }
            """);
        Case(t, "a handler of a try that ended before the start is not reached", """
            static class P { static async Task M(IDisposable d) { try { d.ToString(); } catch (Exception) { {|N:d.Dispose()|}; } {|A:await Task.Yield()|}; {|Y:d.GetHashCode()|}; } }
            """);
        Case(t, "a loop brings the code before the start round", """
            static class P { static async Task M(IDisposable d, int n) { for (int i = 0; i < n; i++) { {|Y:d.ToString()|}; {|A:await Task.Yield()|}; } } }
            """);
        Case(t, "a write to the symbol ends the reach on that path", """
            static class P { static async Task M(IDisposable d, IDisposable e, bool f) { {|A:await Task.Yield()|}; {|Y:d.ToString()|}; if (f) { d = e; {|N:d.Dispose()|}; } {|Y:d.GetHashCode()|}; } }
            """, symbol: "d");
        Case(t, "a declarator in a loop gives the local a new value each turn", """
            static class P { static object? Get() => null; static async Task M(int n) { for (int i = 0; i < n; i++) { var e = Get(); {|N:e!.ToString()|}; {|A:await Task.Yield()|}; } } }
            """, symbol: "e");
        Case(t, "a pattern that declares the local after the start gives it a new value", """
            static class P { static object? Get() => null; static async Task M(object? e0) { {|A:await Task.Yield()|}; if (Get() is { } e) {|N:e.ToString()|}; } }
            """, symbol: "e");
        Case(t, "the end of a finally continues after the try, not back into the try", """
            static class P { static async Task M(IDisposable d) { try { {|N:d.ToString()|}; } finally { {|A:await Task.Yield()|}; } {|Y:d.Dispose()|}; } }
            """);
        Case(t, "a finally a branch runs before leaving the try is reached, and a write there ends the reach", """
            static class P { static async Task M(IDisposable d, IDisposable e) { {|A:await Task.Yield()|}; try { {|Y:d.ToString()|}; } finally { {|Y:d.GetHashCode()|}; d = e; } {|N:d.Dispose()|}; } }
            """, symbol: "d");
        Case(t, "a lambda created after the start is reached; its body belongs to its own graph", """
            static class P { static async Task M(IDisposable d) { {|A:await Task.Yield()|}; Action a = {|Y:() => d.Dispose()|}; } }
            """, lambdaBodyNotReached: true);

        t.Test("use-after reach: Graph from a root descends into the lambda that holds the operation", () =>
        {
            var (model, root, marks) = Parse("""
                static class P { static void M(IDisposable d) { Action a = () => { Func<Task> f = async () => { {|A:await Task.Yield()|}; {|Y:d.Dispose()|}; }; }; } }
                """);
            var graph = ControlFlowGraph.Create((IMethodBodyOperation)root);
            var start = marks.Single(m => m.Id == "A").Operation;
            var inner = UseAfter.Graph(graph, start);
            Assert.True(inner is not null && inner != graph, "lambda graph");
            Assert.True(UseAfter.ReachedAfter(inner!, [start]).Contains(marks.Single(m => m.Id == "Y").Operation), "reached inside the lambda graph");
        });
    });

    static void Case(TestRegistry t, string name, string markup, string? symbol = null, string? contains = null, bool lambdaBodyNotReached = false) =>
        t.Test("use-after reach: " + name, () =>
        {
            var (model, root, marks) = Parse(markup);
            var graph = UseAfter.Graph(ControlFlowGraph.Create((IMethodBodyOperation)root), marks.First(m => m.Id == "A").Operation)!;
            ISymbol? s = symbol is null ? null
                : (ISymbol?)root.Descendants().OfType<IParameterReferenceOperation>().FirstOrDefault(p => p.Parameter.Name == symbol)?.Parameter
                  ?? root.Descendants().OfType<ILocalReferenceOperation>().First(l => l.Local.Name == symbol).Local;
            var reach = UseAfter.ReachedAfter(graph, marks.Where(m => m.Id == "A").Select(m => m.Operation), s);
            var wrong = new List<string>();
            foreach (var (id, operation) in marks.Where(m => m.Id != "A"))
                if (reach.Contains(operation) != (id == "Y")) wrong.Add($"{id} '{operation.Syntax}'");
            if (contains is not null)
            {
                var call = root.Descendants().First(o => o is IInvocationOperation && o.Syntax.ToString().StartsWith(contains, StringComparison.Ordinal));
                if (!reach.Contains(call)) wrong.Add($"Y '{call.Syntax}'");
            }
            if (lambdaBodyNotReached && root.Descendants().OfType<IAnonymousFunctionOperation>().First().Body.Descendants().Any(reach.Contains))
                wrong.Add("lambda body reached");
            Assert.True(wrong.Count == 0, "wrong: " + string.Join(", ", wrong));
        });

    static (SemanticModel Model, IOperation Root, List<(string Id, IOperation Operation)> Marks) Parse(string markup)
    {
        var (source, spans) = Markup.Parse("using System;\nusing System.Threading.Tasks;\n" + markup);
        var compilation = Compiler.Compile(source);
        var errors = Compiler.Diagnostics(compilation).Where(d => d.Severity == DiagnosticSeverity.Error).ToList();
        Assert.True(errors.Count == 0, "probe does not compile:\n  " + string.Join("\n  ", errors.Select(Compiler.Describe)));
        var model = compilation.GetSemanticModel(compilation.SyntaxTrees.First());
        var method = model.SyntaxTree.GetRoot().DescendantNodes().OfType<MethodDeclarationSyntax>().Last();
        var root = model.GetOperation(method)!;
        var marks = spans.Select(e => (e.Id, root.DescendantsAndSelf().Where(o => o.Syntax.Span == e.Span).OrderBy(o => o.Syntax.Span.Length).ThenBy(o => o is IAnonymousFunctionOperation ? 0 : 1).First())).ToList();
        return (model, root, marks);
    }
}
