using Gpx.Testing;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.FlowAnalysis;
using Microsoft.CodeAnalysis.Operations;

namespace Gpx.Analyzers.Tests;

/// <summary>The R10-THREAD additions to the shared use-after helper: <see cref="UseAfter.Graph(ControlFlowGraph, IOperation, CancellationToken)"/>
/// and <see cref="UseAfter.ReachedAfter"/>. Markup: <c>A</c> marks the starts, <c>Y</c> operations reached after one, <c>N</c>
/// operations that are not.</summary>
public static class UseAfterReachTests
{
    const string Usings = "using System;\nusing System.Threading.Tasks;\n";

    public static void Register(TestRegistry t) => t.Group("use-after reach", t =>
    {
        Case(t, "straight line, and the code before the start is not reached",
            "{|N:d.ToString()|}; {|A:await Task.Yield()|}; {|Y:d.Dispose()|};");
        Case(t, "a call taking the awaited value is after the await; an argument before it is not",
            "Use({|N:d.ToString()|}, {|A:await Task.FromResult(1)|}); {|Y:d.Dispose()|};", contains: "Use(", helper: "static void Use(string s, int n) { } ");
        Case(t, "catch and finally handlers of an enclosing try are reached; code after the try too",
            "try { {|A:await Task.Yield()|}; } catch (Exception) { {|Y:d.Dispose()|}; } finally { {|Y:d.ToString()|}; } {|Y:d.GetHashCode()|};");
        Case(t, "a handler of a try that ended before the start is not reached",
            "try { d.ToString(); } catch (Exception) { {|N:d.Dispose()|}; } {|A:await Task.Yield()|}; {|Y:d.GetHashCode()|};");
        Case(t, "a loop brings the code before the start round",
            "for (int i = 0; i < n; i++) { {|Y:d.ToString()|}; {|A:await Task.Yield()|}; }", parameters: "IDisposable d, int n");
        Case(t, "a write to the symbol ends the reach on that path",
            "{|A:await Task.Yield()|}; {|Y:d.ToString()|}; if (f) { d = e; {|N:d.Dispose()|}; } {|Y:d.GetHashCode()|};", symbol: "d", parameters: "IDisposable d, IDisposable e, bool f");
        Case(t, "a declarator in a loop gives the local a new value each turn",
            "for (int i = 0; i < n; i++) { var e = Get(); {|N:e!.ToString()|}; {|A:await Task.Yield()|}; }", symbol: "e", parameters: "int n", helper: "static object? Get() => null; ");
        Case(t, "a pattern that declares the local after the start gives it a new value",
            "{|A:await Task.Yield()|}; if (Get() is { } e) {|N:e.ToString()|};", symbol: "e", parameters: "object? e0", helper: "static object? Get() => null; ");
        Case(t, "the end of a finally continues after the try, not back into the try",
            "try { {|N:d.ToString()|}; } finally { {|A:await Task.Yield()|}; } {|Y:d.Dispose()|};");
        Case(t, "a finally a branch runs before leaving the try is reached, and a write there ends the reach",
            "{|A:await Task.Yield()|}; try { {|Y:d.ToString()|}; } finally { {|Y:d.GetHashCode()|}; d = e; } {|N:d.Dispose()|};", symbol: "d", parameters: "IDisposable d, IDisposable e");
        Case(t, "a lambda created after the start is reached; its body belongs to its own graph",
            "{|A:await Task.Yield()|}; Action a = {|Y:() => d.Dispose()|};", lambdaBodyNotReached: true);

        t.Test("use-after reach: Graph from a root descends into the lambda that holds the operation", () =>
        {
            var (root, marks) = Markup.Method(Usings + """
                static class P { static void M(IDisposable d) { Action a = () => { Func<Task> f = async () => { {|A:await Task.Yield()|}; {|Y:d.Dispose()|}; }; }; } }
                """);
            var graph = ControlFlowGraph.Create(root);
            var start = marks.Single(m => m.Id == "A").Operation;
            var inner = UseAfter.Graph(graph, start);
            Assert.True(inner is not null && inner != graph, "lambda graph");
            Assert.True(UseAfter.ReachedAfter(inner!, [start]).Contains(marks.Single(m => m.Id == "Y").Operation), "reached inside the lambda graph");
        });
    });

    static void Case(TestRegistry t, string name, string body, string? symbol = null, string? contains = null,
        bool lambdaBodyNotReached = false, string parameters = "IDisposable d", string helper = "") =>
        t.Test("use-after reach: " + name, () =>
        {
            var (root, marks) = Markup.Method(Usings + $"static class P {{ {helper}static async Task M({parameters}) {{ {body} }} }}");
            var graph = UseAfter.Graph(ControlFlowGraph.Create(root), marks.First(m => m.Id == "A").Operation)!;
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
}
