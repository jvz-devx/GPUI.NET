using System.Diagnostics;
using System.Text;

namespace Gpx.Testing;

/// <summary>Collects tests. Usage: <c>t.Test("layout/row gap", () => { ... Assert.Equal(...); });</c></summary>
public sealed class TestRegistry
{
    internal readonly List<(string Name, Action Body, string? Skip)> Tests = [];
    string _prefix = "";
    public void Group(string prefix, Action<TestRegistry> body) { var old = _prefix; _prefix = old + prefix + "/"; body(this); _prefix = old; }
    public void Test(string name, Action body) => Tests.Add((_prefix + name, body, null));
    public void Skip(string name, string reason) => Tests.Add((_prefix + name, () => { }, reason));
}

public sealed class AssertionException(string message) : Exception(message);

public static class Assert
{
    public static void True(bool cond, string? msg = null) { if (!cond) throw new AssertionException(msg ?? "expected true"); }
    public static void False(bool cond, string? msg = null) { if (cond) throw new AssertionException(msg ?? "expected false"); }
    public static void Equal<T>(T expected, T actual, string? msg = null)
    { if (!EqualityComparer<T>.Default.Equals(expected, actual)) throw new AssertionException($"{msg}{(msg is null ? "" : ": ")}expected <{expected}> but got <{actual}>"); }
    public static void NotEqual<T>(T notExpected, T actual, string? msg = null)
    { if (EqualityComparer<T>.Default.Equals(notExpected, actual)) throw new AssertionException($"{msg}{(msg is null ? "" : ": ")}did not expect <{actual}>"); }
    public static void Near(float expected, float actual, float eps = 0.01f, string? msg = null)
    { if (MathF.Abs(expected - actual) > eps) throw new AssertionException($"{msg}{(msg is null ? "" : ": ")}expected {expected} ± {eps} but got {actual}"); }
    public static T NotNull<T>(T? value, string? msg = null) where T : class => value ?? throw new AssertionException(msg ?? "expected non-null");
    public static void Null(object? value, string? msg = null) { if (value is not null) throw new AssertionException(msg ?? $"expected null but got <{value}>"); }
    public static TEx Throws<TEx>(Action a) where TEx : Exception
    {
        try { a(); } catch (TEx e) { return e; } catch (Exception e) { throw new AssertionException($"expected {typeof(TEx).Name} but got {e.GetType().Name}: {e.Message}"); }
        throw new AssertionException($"expected {typeof(TEx).Name} but nothing was thrown");
    }
    public static void SequenceEqual<T>(IEnumerable<T> expected, IEnumerable<T> actual, string? msg = null)
    {
        var e = expected.ToList(); var a = actual.ToList();
        if (!e.SequenceEqual(a)) throw new AssertionException($"{msg}{(msg is null ? "" : ": ")}expected [{string.Join(", ", e)}] but got [{string.Join(", ", a)}]");
    }
    public static void Fail(string msg) => throw new AssertionException(msg);
}

/// <summary>Runs registered suites. Args: --filter &lt;substring&gt;, --results &lt;file.json&gt;, --list. Exit code 0 when all pass.</summary>
public static class TestRunner
{
    public static int Run(string suiteName, string[] args, params Action<TestRegistry>[] suites)
    {
        var reg = new TestRegistry();
        foreach (var s in suites) s(reg);
        string? filter = null, results = null; bool list = false;
        for (int i = 0; i < args.Length; i++)
        {
            if (args[i] == "--filter" && i + 1 < args.Length) filter = args[++i];
            else if (args[i] == "--results" && i + 1 < args.Length) results = args[++i];
            else if (args[i] == "--list") list = true;
        }
        int pass = 0, fail = 0, skip = 0;
        var json = new StringBuilder("[");
        var total = Stopwatch.StartNew();
        foreach (var (name, body, skipReason) in reg.Tests)
        {
            if (filter is not null && !name.Contains(filter, StringComparison.OrdinalIgnoreCase)) continue;
            if (list) { Console.WriteLine(name); continue; }
            string status; string? error = null; var sw = Stopwatch.StartNew();
            if (skipReason is not null) { status = "skip"; skip++; error = skipReason; }
            else
            {
                try { body(); status = "pass"; pass++; }
                catch (Exception e) { status = "fail"; fail++; error = e is AssertionException ? e.Message : e.ToString(); }
            }
            sw.Stop();
            var tag = status switch { "pass" => "PASS", "fail" => "FAIL", _ => "SKIP" };
            Console.WriteLine($"{tag} {name} ({sw.Elapsed.TotalMilliseconds:F1} ms){(error is null ? "" : " :: " + error)}");
            if (json.Length > 1) json.Append(',');
            json.Append($"{{\"name\":{Q(name)},\"status\":\"{status}\",\"ms\":{sw.Elapsed.TotalMilliseconds:F2}{(error is null ? "" : ",\"error\":" + Q(error))}}}");
        }
        json.Append(']');
        Console.WriteLine($"== {suiteName}: {pass} passed, {fail} failed, {skip} skipped in {total.Elapsed.TotalSeconds:F2} s");
        if (results is not null) File.WriteAllText(results, json.ToString());
        return fail == 0 ? 0 : 1;
    }
    static string Q(string s) => "\"" + s.Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("\n", "\\n").Replace("\r", "") + "\"";
}
