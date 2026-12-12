using Gpx.Testing;

namespace Gpx.Analyzers.Tests;

/// <summary>One call-site expression placed in the code shapes a user might write it in (adversarial cases for the constant-argument and
/// action rules). The expression may use the parameters <c>App app</c> and <c>IAction action</c>; its markup moves with it unchanged, so
/// the same marked diagnostics must appear in every shape.</summary>
public static class CallSiteShapes
{
    /// <summary>A probe expression: extra using directives, extra type declarations, and the expression with markup.</summary>
    public readonly record struct Probe(string Usings, string Declarations, string Expression);

    public static void Register(TestRegistry t, (string Name, Probe Probe)[] cases, string? helper = null)
    {
        foreach (var (name, probe) in cases)
            t.Test($"adversarial: {name} is reported in every shape", () => Check(helper is null ? probe : probe with
            {
                Declarations = probe.Declarations + "\nstatic class Helpers { public static object Run(Action a) " + helper + " }",
                Usings = probe.Usings + "\nusing static Helpers;"
            }));
    }

    public static void Check(Probe probe)
    {
        foreach (var (shape, source) in All(probe))
            try { Verify.Diagnostics(source); }
            catch (AssertionException e) { throw new AssertionException($"shape '{shape}': {e.Message}"); }
    }

    /// <summary>Shape name and the full file for <paramref name="probe"/>.</summary>
    public static IEnumerable<(string Name, string Source)> All(Probe probe)
    {
        string head = "using Gpx;\n" + probe.Usings + (probe.Usings.Length > 0 ? "\n" : "") + probe.Declarations + "\n";
        string e = probe.Expression;
        string Statement(string body) => Source.Probe(head, Source.Block("public static void Check(App app, IAction action)", body));

        yield return ("statement", Statement($$"""
            _ = {{e}};
            """));
        yield return ("expression-bodied method", Source.Probe(head, $$"""
            public static object Check(App app, IAction action) => {{e}};
            """));
        yield return ("expression lambda", Statement($$"""
            Func<object> f = () => {{e}};
            _ = f();
            """));
        yield return ("static lambda", Source.Probe(head, $$"""
            public static Func<App, IAction, object> Check() => static (app, action) => {{e}};
            """));
        yield return ("locals aliasing renamed parameters", Source.Probe(head, $$"""
            public static void Check(App first, IAction second)
            {
                var app = first;
                IAction action = second;
                _ = {{e}};
            }
            """));
        yield return ("local function", Statement($$"""
            _ = Local();
            object Local() { var result = {{e}}; return result; }
            """));
        yield return ("async local function", Statement($$"""
            _ = Local();
            async Task<object> Local() { await Task.Yield(); return {{e}}; }
            """));
        yield return ("nested lambdas", Statement($$"""
            Action outer = () => { Func<object> inner = () => {{e}}; _ = inner(); };
            outer();
            """));
        yield return ("generic wrapper", Source.Probe(head, $$"""
            public static object Check<T>(T value, App app, IAction action) where T : class => value is null ? null! : {{e}};
            """));
        yield return ("partial class", head + $$"""
            static partial class Probe
            {
                public static object Check(App app, IAction action) => {{e}};
            }

            static partial class Probe
            {
            }
            """);
        yield return ("switch expression arm", Source.Probe(head, $$"""
            public static object Check(App app, IAction action, int kind) => kind switch { 0 => {{e}}, _ => new object() };
            """));
    }
}
