using System.Diagnostics;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text;

namespace Gpx.Testing;

/// <summary>Collects tests. Usage: <c>t.Test("layout/row gap", () => { ... Assert.Equal(...); });</c></summary>
public sealed class TestRegistry
{
    internal readonly List<(string Name, Action Body, string? Skip)> Tests = [];
    readonly HashSet<string> _ids = new(StringComparer.Ordinal);
    string _prefix = "";
    public bool RecordFixture { get; internal init; }
    public void Group(string prefix, Action<TestRegistry> body) { var old = _prefix; _prefix = old + prefix + "/"; body(this); _prefix = old; }
    /// <summary>Registers a synchronous callback that runs on the runner thread. The runner rejects callbacks whose target
    /// methods have an async state-machine marker; it cannot detect async work started by a synchronous callback.</summary>
    public void Test(string name, Action body) => Add(name, body, null);
    /// <summary>Registers a seeded property. Generation and checking start only when this test is selected.</summary>
    public void Property<T>(string name, Func<Gen, T> generate, Action<T> check, int cases = Prop.DefaultCases, ulong seed = Prop.DefaultSeed) =>
        Test(name, () => Prop.ForAll(generate, check, cases, seed));

    public void Skip(string name, string reason) => Add(name, () => { }, reason);

    void Add(string name, Action body, string? skip)
    {
        string id = _prefix + name;
        if (!_ids.Add(id)) throw new DuplicateTestIdException(id);
        Tests.Add((id, body, skip));
    }
}

internal sealed class DuplicateTestIdException(string id) : Exception($"duplicate test id '{id}'");

/// <summary>Skips the selected test when a runtime prerequisite is unavailable.</summary>
public sealed class TestSkippedException(string reason) : Exception(reason);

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
    {
        if (!float.IsFinite(eps) || eps < 0) throw new AssertionException($"{msg}{(msg is null ? "" : ": ")}tolerance must be finite and nonnegative, got {eps}");
        if (!(MathF.Abs(expected - actual) <= eps)) throw new AssertionException($"{msg}{(msg is null ? "" : ": ")}expected {expected} ± {eps} but got {actual}");
    }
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

/// <summary>Runs registered suites. Args: --filter &lt;substring&gt;, --only &lt;allowlist file&gt;, --results &lt;file.json&gt;, --list.
/// Exit code 0 on success, 1 for failed tests, 2 for invalid arguments, an unresolved allowlist or duplicate test IDs,
/// 3 for an empty selection, 4 when all selected tests skip.</summary>
public static class TestRunner
{
    public static void RequireSynchronous(Delegate body)
    {
        foreach (var callback in body.GetInvocationList())
            if (callback.Method.IsDefined(typeof(AsyncStateMachineAttribute), inherit: false))
                throw new AssertionException("Test callbacks must run synchronously; async void is not supported. Complete async setup before the callback; keep test work and assertions synchronous on the runner thread.");
    }

    public static int Run(string suiteName, string[] args, params Action<TestRegistry>[] suites)
    {
        string? filter = null, results = null, only = null; bool list = false, recordFixture = false;
        var seen = new HashSet<string>(StringComparer.Ordinal);
        for (int i = 0; i < args.Length; i++)
        {
            var option = args[i];
            if (!seen.Add(option)) { Console.Error.WriteLine($"duplicate option {option}; nothing was run"); return 2; }
            if (option == "--list") { list = true; continue; }
            if (option == "--record-fixture" && suiteName is ("Gpx.Input.Tests" or "Gpx.Kit.Tests"))
            { recordFixture = true; continue; }
            if (option is not ("--filter" or "--only" or "--results")) { Console.Error.WriteLine($"unknown argument '{option}'; nothing was run"); return 2; }
            if (++i == args.Length || string.IsNullOrWhiteSpace(args[i]) || args[i].StartsWith("--", StringComparison.Ordinal))
            { Console.Error.WriteLine($"{option} requires a value; nothing was run"); return 2; }
            if (option == "--filter") filter = args[i];
            else if (option == "--only") only = args[i];
            else results = args[i];
        }
        if (recordFixture && (filter is null || list || only is not null))
        { Console.Error.WriteLine("--record-fixture requires --filter and cannot be combined with --list or --only"); return 2; }
        var reg = new TestRegistry { RecordFixture = recordFixture };
        try
        {
            foreach (var suite in suites) suite(reg);
        }
        catch (DuplicateTestIdException error)
        {
            Console.Error.WriteLine($"{suiteName}: {error.Message}; nothing was run");
            return 2;
        }
        HashSet<string>? allow = null;
        if (only is not null)
        {
            if (filter is not null) { Console.Error.WriteLine("--only cannot be combined with --filter (an allowlist run selects exact ids only); nothing was run"); return 2; }
            string[] lines;
            try { lines = File.ReadAllLines(only); }
            catch (Exception e) { Console.Error.WriteLine($"--only {only}: cannot read the allowlist ({e.Message}); nothing was run"); return 2; }
            allow = ResolveAllowlist(reg.Tests.Select(x => x.Name).ToList(), lines, out var problems);
            if (allow is null) { foreach (var p in problems) Console.Error.WriteLine(p); Console.Error.WriteLine("allowlist not resolved; nothing was run"); return 2; }
            Console.WriteLine($"allowlist {only}: {allow.Count} exact test id(s)");
        }
        int selected = 0, pass = 0, fail = 0, skip = 0;
        var json = new StringBuilder("[");
        var total = Stopwatch.StartNew();
        // --list writes UTF-8 whatever the console code page is (a Windows OEM code page turned "→" into 0x1A, so allowlists built from
        // --list did not match), without changing the console's own code page.
        using var listOut = list ? new StreamWriter(Console.OpenStandardOutput(), new UTF8Encoding(false)) { AutoFlush = true } : null;
        foreach (var (name, body, skipReason) in reg.Tests)
        {
            if (filter is not null && !name.Contains(filter, StringComparison.OrdinalIgnoreCase)) continue;
            if (allow is not null && !allow.Contains(name)) continue;
            selected++;
            if (list) { listOut!.WriteLine(name); continue; }
            string status; string? error = null; var sw = Stopwatch.StartNew();
            if (skipReason is not null) { status = "skip"; skip++; error = skipReason; }
            else
            {
                try
                {
                    RequireSynchronous(body);
                    AppContext.SetData("GpxCurrentTest", name); // per-test coverage for tools/mutate
                    body(); status = "pass"; pass++;
                }
                catch (TestSkippedException e) { status = "skip"; skip++; error = e.Message; }
                catch (Exception e) { status = "fail"; fail++; error = e is AssertionException ? e.Message : e.ToString(); }
            }
            sw.Stop();
            var tag = status switch { "pass" => "PASS", "fail" => "FAIL", _ => "SKIP" };
            Console.WriteLine($"{tag} {name} ({sw.Elapsed.TotalMilliseconds:F1} ms){(error is null ? "" : " :: " + error)}");
            if (json.Length > 1) json.Append(',');
            json.Append(ResultJson(name, status, sw.Elapsed.TotalMilliseconds, error));
        }
        json.Append(']');
        Console.WriteLine($"== {suiteName}: {pass} passed, {fail} failed, {skip} skipped in {total.Elapsed.TotalSeconds:F2} s");
        if (results is not null) File.WriteAllText(results, json.ToString());
        if (selected == 0)
        {
            Console.Error.WriteLine(filter is null ? $"{suiteName}: no tests registered" : $"{suiteName}: no tests match --filter '{filter}'");
            return 3;
        }
        return fail != 0 ? 1 : !list && pass == 0 ? 4 : 0;
    }
    /// <summary>Resolves an --only allowlist (one exact test id per line; blank lines and lines starting with '#' are ignored; ids are
    /// compared ordinally, whole line, after trimming the line end only). Fails closed: returns null and lists every problem when an id is
    /// not registered, is registered more than once (ambiguous), or is listed twice, or when the list names no test.</summary>
    internal static HashSet<string>? ResolveAllowlist(IReadOnlyList<string> registered, IEnumerable<string> lines, out List<string> problems)
    {
        problems = [];
        var counts = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var n in registered) counts[n] = counts.GetValueOrDefault(n) + 1;
        var allow = new HashSet<string>(StringComparer.Ordinal);
        int lineNo = 0;
        foreach (var raw in lines)
        {
            lineNo++;
            var id = raw.TrimEnd('\r', '\n');
            if (id.Length == 0 || id.StartsWith('#')) continue;
            if (!counts.TryGetValue(id, out var c)) problems.Add($"allowlist line {lineNo}: no test has the exact id '{id}'");
            else if (c > 1) problems.Add($"allowlist line {lineNo}: ambiguous id '{id}' ({c} tests are registered under it)");
            else if (!allow.Add(id)) problems.Add($"allowlist line {lineNo}: '{id}' is listed twice");
        }
        if (allow.Count == 0 && problems.Count == 0) problems.Add("allowlist names no test");
        return problems.Count == 0 ? allow : null;
    }

    /// <summary>One --results entry. Strict JSON (RFC 8259): see <see cref="JsonString"/>; ms always with a '.' decimal point.</summary>
    internal static string ResultJson(string name, string status, double ms, string? error) =>
        "{\"name\":" + JsonString(name) + ",\"status\":" + JsonString(status) + ",\"ms\":" + ms.ToString("F2", CultureInfo.InvariantCulture) +
        (error is null ? "" : ",\"error\":" + JsonString(error)) + "}";

    /// <summary>A JSON string literal (RFC 8259 section 7): quote and backslash escaped, every control character U+0000..U+001F
    /// escaped (short forms for \b \f \n \r \t, \u00XX otherwise), U+007F/U+2028/U+2029 escaped for line-based readers, and a lone
    /// UTF-16 surrogate (not encodable as UTF-8) written as U+FFFD.</summary>
    internal static string JsonString(string s)
    {
        var sb = new StringBuilder(s.Length + 2).Append('"');
        for (int i = 0; i < s.Length; i++)
        {
            char c = s[i];
            switch (c)
            {
                case '"': sb.Append("\\\""); break;
                case '\\': sb.Append("\\\\"); break;
                case '\b': sb.Append("\\b"); break;
                case '\f': sb.Append("\\f"); break;
                case '\n': sb.Append("\\n"); break;
                case '\r': sb.Append("\\r"); break;
                case '\t': sb.Append("\\t"); break;
                default:
                    if (c < 0x20 || c == '\u007f' || c == '\u2028' || c == '\u2029') sb.Append("\\u").Append(((int)c).ToString("x4", CultureInfo.InvariantCulture));
                    else if (char.IsHighSurrogate(c) && i + 1 < s.Length && char.IsLowSurrogate(s[i + 1])) { sb.Append(c).Append(s[i + 1]); i++; }
                    else if (char.IsSurrogate(c)) sb.Append("\\ufffd");
                    else sb.Append(c);
                    break;
            }
        }
        return sb.Append('"').ToString();
    }
}
