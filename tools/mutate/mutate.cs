#:package Microsoft.CodeAnalysis.CSharp@5.12.0
#:property PublishAot=false
#:property Nullable=enable
// Mutation testing for GPUI.NET's console test suites (Stryker.NET only drives vstest/mtp runners, these suites are plain exes).
// Run it ONLY in a disposable copy (a boat fork): it rewrites the target files in place while it runs and restores them at exit.
//   dotnet run --file tools/mutate/mutate.cs -- <src file>... --suite <test project>... [--select KEY-REGEX] [--filter TEST-PART]
// One build holds every mutant (a schema switched by GPX_MUT_ID); a baseline run records which tests reach which mutant
// (TestKit publishes the current test id as AppContext data "GpxCurrentTest"), and each mutant then runs only those tests
// (from the suite's pr-*.only contract), fail-fast, with a 3x-baseline timeout. Survivors rerun against every test that
// reaches the file. Keys (file|member|operator|original|replacement|ordinal) are stable across line moves;
// tools/mutate/equivalent.tsv lists keys proven equivalent, one "key<TAB>reason" per line.
//   dotnet run --file tools/mutate/mutate.cs -- --check-equivalent   (pr-check: every row still names a generated mutant; read-only)
using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

// --check-equivalent: every equivalent.tsv row must name a mutant the current source still generates and give a reason (no build).
if (args is ["--check-equivalent"]) return CheckEquivalent();
var o = Options.Parse(args);
string root = Directory.GetCurrentDirectory();
if (!File.Exists(Path.Combine(root, "Gpx.slnx"))) return Fail("run from the repository root");
string art = Path.Combine(root, "target", "mutate"); // target/ survives boat-home syncs
var backups = new Dictionary<string, string>();
foreach (var f in o.Files) backups[f] = File.ReadAllText(f);
void Restore() { foreach (var (f, text) in backups) File.WriteAllText(f, text); }
Console.CancelKeyPress += (_, _) => Restore();
try { return await Run(); }
finally { Restore(); }

async Task<int> Run()
{
    var equivalent = LoadEquivalent(Path.Combine(root, "tools/mutate/equivalent.tsv"));
    var excluded = new HashSet<string>();
    var parse = ParseOptions();
    var trees = o.Files.ToDictionary(f => f, f => CSharpSyntaxTree.ParseText(backups[f], parse, f));
    foreach (var (f, t) in trees)
        if (t.GetDiagnostics().FirstOrDefault(d => d.Severity == DiagnosticSeverity.Error) is { } d) return Fail($"{f}: parse error {d}");
    List<Mutant> all = [];
    var exes = new Dictionary<string, string>();
    var restored = new HashSet<string>();
    for (int round = 1; ; round++)
    {
        all = [];
        var texts = new Dictionary<string, string>();
        int fileIndex = 0;
        foreach (var f in o.Files)
        {
            var rw = new Rewriter(f, all, excluded, o.Select);
            fileIndex++;
            var mutated = rw.Visit(trees[f].GetRoot()).ToFullString();
            texts[f] = mutated + Helper(fileIndex - 1, all.Count == 0 ? 1 : all[^1].Id + 1);
        }
        foreach (var (f, text) in texts) File.WriteAllText(f, text);
        Console.WriteLine($"round {round}: {all.Count} mutants, {excluded.Count} excluded for compile errors");
        var errors = new List<(string File, int Line, int Col, string Message)>();
        var start = DateTime.UtcNow;
        foreach (var s in o.Suites)
        {
            var (code, output) = await Exec("dotnet", ["build", $"tests/{s.Name}/{s.Name}.csproj", "-r", "linux-x64", $"-p:ArtifactsPath={art}",
                "-p:GpxMacNative=false", "-p:GpxWgpu=false", "-p:TreatWarningsAsErrors=false", "-p:WarningsAsErrors=", "-nologo", "-v", "q", "-m:8",
                .. restored.Contains(s.Name) ? new[] { "--no-restore" } : []], TimeSpan.FromMinutes(20));
            foreach (Match m in Regex.Matches(output, @"^[ \t]*(?<f>[^\s(][^(\r\n]*?)\((?<l>\d+),(?<c>\d+)\): error (?<m>[^\[\r\n]*)", RegexOptions.Multiline))
            {
                var path = Path.GetFullPath(m.Groups["f"].Value);
                var target = o.Files.FirstOrDefault(t => Path.GetFullPath(t) == path);
                if (target is null) return Fail($"build error outside the targets:\n{m.Value}");
                errors.Add((target, int.Parse(m.Groups["l"].Value), int.Parse(m.Groups["c"].Value), m.Groups["m"].Value));
            }
            if (errors.Count > 0) break;
            if (code != 0) return Fail($"build of {s.Name} failed without a mappable error:\n{output}");
            restored.Add(s.Name);
            var exe = Directory.GetFiles(Path.Combine(art, "bin", s.Name), s.Name, SearchOption.AllDirectories).Single(p => p.Contains("debug"));
            // Stale-binary guard: every assembly that compiles a target must have been rewritten by this build.
            foreach (var lib in o.Files.Select(AssemblyOf).Distinct())
                if (File.Exists(Path.Combine(Path.GetDirectoryName(exe)!, lib + ".dll")) && File.GetLastWriteTimeUtc(Path.Combine(Path.GetDirectoryName(exe)!, lib + ".dll")) < start)
                    return Fail($"{lib}.dll next to {s.Name} was not rebuilt");
            exes[s.Name] = exe;
        }
        if (errors.Count == 0) break;
        if (round == 10) return Fail("compile errors did not converge:\n" + string.Join("\n", errors.Take(20)));
        int before = excluded.Count;
        foreach (var e in errors) foreach (var key in Blame(texts[e.File], e.Line, e.Col, e.Message, all, parse)) excluded.Add(key);
        if (excluded.Count == before) return Fail("could not map compile errors to mutants:\n" + string.Join("\n", errors.Take(20)));
    }
    foreach (var m in all) if (equivalent.TryGetValue(m.Key, out var why)) { m.Status = "equivalent"; m.Detail = why; }

    // Baseline with per-test coverage, then a second plain run (the no-op control; also catches flaky tests).
    var cover = new Dictionary<int, Dictionary<string, HashSet<string>>>(); // id -> suite -> tests ("" = before any test)
    var testMs = new Dictionary<(string, string), double>();
    foreach (var s in o.Suites)
    {
        string covFile = Path.Combine(art, $"cover-{s.Name}");
        foreach (var old in Directory.GetFiles(art, $"cover-{s.Name}*")) File.Delete(old);
        var baseArgs = BaseArgs(s);
        var r = await RunSuite(exes[s.Name], baseArgs, 0, TimeSpan.FromMinutes(20), covFile, failFast: false);
        if (r.Code != 0) return Fail($"baseline of {s.Name} is not green (exit {r.Code}):\n{Tail(r.Output)}");
        foreach (Match m in Regex.Matches(r.Output, @"^PASS (.*) \(([0-9.]+) ms\)", RegexOptions.Multiline))
            testMs[(s.Name, m.Groups[1].Value)] = double.Parse(m.Groups[2].Value, System.Globalization.CultureInfo.InvariantCulture);
        foreach (var path in Directory.GetFiles(art, $"cover-{s.Name}.*"))
            foreach (var line in File.ReadLines(path))
            {
                var tab = line.IndexOf('\t');
                int id = int.Parse(line[..tab]);
                var bySuite = cover.TryGetValue(id, out var x) ? x : cover[id] = [];
                (bySuite.TryGetValue(s.Name, out var set) ? set : bySuite[s.Name] = []).Add(line[(tab + 1)..]);
            }
        var again = await RunSuite(exes[s.Name], baseArgs, 0, TimeSpan.FromMinutes(20), null, failFast: false);
        if (again.Code != 0) return Fail($"second baseline of {s.Name} failed (flaky?):\n{Tail(again.Output)}");
        Console.WriteLine($"baseline {s.Name}: {Regex.Match(r.Output, "^== .*$", RegexOptions.Multiline).Value}");
    }
    // File-level confirm set: every test that reaches any mutant of the target files (catches cross-test caches).
    var fileTests = o.Suites.ToDictionary(s => s.Name, s => cover.Values.SelectMany(c => c.GetValueOrDefault(s.Name) ?? []).ToHashSet());

    var queue = all.Where(m => m.Status == "pending").ToList();
    int done = 0;
    var sw = Stopwatch.StartNew();
    await Parallel.ForEachAsync(queue, new ParallelOptions { MaxDegreeOfParallelism = o.Jobs }, async (m, _) =>
    {
        var bySuite = cover.GetValueOrDefault(m.Id);
        if (o.Filter is null && bySuite is null) { m.Status = "no-coverage"; return; }
        foreach (var pass in new[] { "covering", "confirm" })
        {
            foreach (var s in o.Suites)
            {
                var covering = bySuite?.GetValueOrDefault(s.Name);
                HashSet<string>? tests = pass == "covering" ? covering : fileTests[s.Name];
                if (o.Filter is null && (tests is null || tests.Count == 0)) continue;
                if (pass == "confirm" && covering is not null && covering.SetEquals(tests!)) continue;
                string[] runArgs; double ms;
                if (o.Filter is not null || tests!.Contains("")) { runArgs = BaseArgs(s); ms = testMs.Where(k => k.Key.Item1 == s.Name).Sum(k => k.Value); }
                else
                {
                    var listed = tests.Where(t => testMs.ContainsKey((s.Name, t))).ToList();
                    if (listed.Count == 0) continue;
                    var only = Path.Combine(art, $"only-{m.Id}-{s.Name}.txt");
                    File.WriteAllLines(only, listed);
                    runArgs = ["--only", only];
                    ms = listed.Sum(t => testMs[(s.Name, t)]);
                }
                var r = await RunSuite(exes[s.Name], runArgs, m.Id, TimeSpan.FromMilliseconds(3 * ms + 10_000), null, failFast: true);
                m.Ms += r.Ms;
                if (r.Code == 124) { m.Status = "timeout"; m.Detail = s.Name; break; }
                if (r.FailedTest is not null || r.Code == 1) { m.Status = "killed"; m.Detail = $"{s.Name}: {r.FailedTest}"; break; }
                if (r.Code is 2 or 3 or 4) { m.Status = "error"; m.Detail = $"{s.Name} exit {r.Code}: {Tail(r.Output, 3)}"; break; }
                if (r.Code != 0) { m.Status = "killed"; m.Detail = $"{s.Name}: crash exit {r.Code}"; break; }
            }
            if (m.Status != "pending" || o.Filter is not null || o.NoConfirm) break;
        }
        if (m.Status == "pending") m.Status = "survived";
        int n = Interlocked.Increment(ref done);
        if (n % 25 == 0) Console.WriteLine($"  {n}/{queue.Count} run, {sw.Elapsed.TotalMinutes:F1} min");
    });

    // Report.
    foreach (var m in all.Where(m => m.Status is "survived" or "no-coverage" or "error"))
        Console.WriteLine($"{m.Status.ToUpperInvariant(),-11} {m.Rel}:{m.Line} {m.Member} [{m.Op}] {Short(m.Original)}  ->  {Short(m.Replacement)}{(m.Detail is null ? "" : "  (" + m.Detail + ")")}");
    var summary = all.GroupBy(m => m.Rel).Select(g => new FileScore(
        g.Key, g.Count(), g.Count(m => m.Status == "killed"), g.Count(m => m.Status == "timeout"),
        g.Count(m => m.Status == "survived"), g.Count(m => m.Status == "no-coverage"),
        g.Count(m => m.Status == "equivalent"), g.Count(m => m.Status == "error"),
        excluded.Count(k => k.StartsWith(g.Key + "|", StringComparison.Ordinal)))).ToList();
    foreach (var s in summary)
    {
        int detected = s.killed + s.timeout, valid = detected + s.survived + s.noCoverage;
        Console.WriteLine($"SCORE {s.file}: {detected}/{valid} = {(valid == 0 ? 0 : 100.0 * detected / valid):F1}% " +
            $"(killed {s.killed}, timeout {s.timeout}, survived {s.survived}, no coverage {s.noCoverage}, equivalent {s.equivalent}, compile errors {s.compileError}, errors {s.error})");
    }
    var report = new MutationReport(o.Files.Select(f => Path.GetRelativePath(root, f)), o.Suites.Select(s => s.Name),
        o.Select, o.Filter, summary, all.Select(m => new MutationResult(m.Key, m.Rel, m.Line, m.Col, m.Member,
            m.Op, m.Original, m.Replacement, m.Status, m.Detail, Math.Round(m.Ms))), excluded.Order());
    var json = JsonSerializer.Serialize(report, MutationJson.Default.MutationReport);
    if (o.Out is not null) File.WriteAllText(o.Out, json);
    Console.WriteLine("=====mutate-json-begin=====");
    Console.WriteLine(json);
    Console.WriteLine("=====mutate-json-end=====");
    return all.Any(m => m.Status == "error") ? 1 : 0;
}

string[] BaseArgs(Suite s) => o.Filter is not null ? ["--filter", o.Filter] : ["--only", s.OnlyList];

async Task<SuiteRun> RunSuite(string exe, string[] runArgs, int id, TimeSpan timeout, string? coverFile, bool failFast)
{
    var tmp = Path.Combine(Path.GetTempPath(), $"gpx-mut-{Guid.NewGuid():N}");
    Directory.CreateDirectory(tmp);
    var info = new ProcessStartInfo(exe) { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
    foreach (var a in runArgs) info.ArgumentList.Add(a);
    info.Environment["GPX_MUT_ID"] = id.ToString();
    if (coverFile is not null) info.Environment["GPX_MUT_COVER"] = coverFile; else info.Environment.Remove("GPX_MUT_COVER");
    info.Environment["TMPDIR"] = tmp;
    info.Environment["GPX_NO_ACTIVATE"] = "1";
    info.Environment["GPX_BACKGROUND"] = "1";
    info.Environment["DOTNET_GCHeapHardLimit"] = "0xC0000000"; // 3 GiB: a runaway allocation dies instead of taking the fork down
    foreach (var v in new[] { "DISPLAY", "WAYLAND_DISPLAY", "WAYLAND_SOCKET", "DBUS_SESSION_BUS_ADDRESS", "AT_SPI_BUS_ADDRESS", "XDG_RUNTIME_DIR", "GPX_UPDATE_FIXTURES" })
        info.Environment.Remove(v);
    var sw = Stopwatch.StartNew();
    using var p = Process.Start(info)!;
    var output = new StringBuilder();
    string? failed = null;
    var killedEarly = new TaskCompletionSource();
    p.OutputDataReceived += (_, e) =>
    {
        if (e.Data is null) return;
        lock (output) output.AppendLine(e.Data);
        if (failFast && failed is null && e.Data.StartsWith("FAIL ", StringComparison.Ordinal))
        {
            failed = e.Data[5..Math.Min(e.Data.Length, 160)];
            killedEarly.TrySetResult();
        }
    };
    p.ErrorDataReceived += (_, e) => { if (e.Data is not null) lock (output) output.AppendLine(e.Data); };
    p.BeginOutputReadLine(); p.BeginErrorReadLine();
    var exit = p.WaitForExitAsync();
    var first = await Task.WhenAny(exit, killedEarly.Task, Task.Delay(timeout));
    int code;
    if (first == exit) { await exit; code = p.ExitCode; }
    else { try { p.Kill(entireProcessTree: true); } catch (InvalidOperationException) { } await p.WaitForExitAsync(); code = first == killedEarly.Task ? 1 : 124; }
    try { Directory.Delete(tmp, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    lock (output) return new SuiteRun(code, output.ToString(), failed, sw.Elapsed.TotalMilliseconds);
}

// Blames the mutant(s) behind a compile error at (line, col) of the mutated text: the innermost switch whose alternative holds the
// error, else (an error at a use site, e.g. a definite-assignment error after a deleted statement) every switch before it in the member.
static IEnumerable<string> Blame(string text, int line, int col, string message, List<Mutant> all, CSharpParseOptions parse)
{
    var tree = CSharpSyntaxTree.ParseText(text, parse);
    var pos = tree.GetText().Lines[Math.Max(0, line - 1)].Start + Math.Max(0, col - 1);
    var token = tree.GetRoot().FindToken(Math.Min(pos, text.Length - 1));
    // An operator error (CS0019, e.g. an enum compared with a mutated 0) points at the binary expression: blame its operands.
    var operands = token.Parent!.AncestorsAndSelf().OfType<BinaryExpressionSyntax>().Where(b => b.SpanStart == pos)
        .SelectMany(b => new[] { b.Left, b.Right }).Select(SwitchId).OfType<int>().ToHashSet();
    if (operands.Count > 0) return all.Where(m => operands.Contains(m.Id)).Select(m => m.Key);
    foreach (var a in token.Parent!.AncestorsAndSelf())
        if (SwitchId(a) is int id) return all.Where(m => m.Id == id).Select(m => m.Key);
    var member = token.Parent!.AncestorsAndSelf().FirstOrDefault(n => n is MemberDeclarationSyntax);
    if (member is null) return [];
    // Statement switches (deleted assignments) first: they are what breaks definite assignment at a later use.
    var statements = member.DescendantNodes().OfType<IfStatementSyntax>().ToList();
    // CS0165 names the local: only the deletions that assign it can leave it unassigned.
    var unassigned = Regex.Match(message, @"CS0165: Use of unassigned local variable '(?<v>\w+)'");
    var ids = statements.Where(n => n.SpanStart < pos && (!unassigned.Success || n.DescendantNodes().OfType<AssignmentExpressionSyntax>()
        .Any(a => a.Left is IdentifierNameSyntax { Identifier.Text: var v } && v == unassigned.Groups["v"].Value))).Select(n => SwitchId(n)).OfType<int>().ToHashSet();
    if (ids.Count == 0) ids = statements.Select(n => SwitchId(n)).OfType<int>().ToHashSet();
    if (ids.Count == 0) ids = member.DescendantNodes().Where(n => n.SpanStart < pos).Select(SwitchId).OfType<int>().ToHashSet();
    return all.Where(m => ids.Contains(m.Id)).Select(m => m.Key);
}

static int? SwitchId(SyntaxNode n)
{
    if (n is ParenthesizedExpressionSyntax p) return SwitchId(p.Expression);
    ExpressionSyntax? cond = n switch { ConditionalExpressionSyntax c => c.Condition, IfStatementSyntax i => i.Condition, _ => null };
    if (cond is PrefixUnaryExpressionSyntax { RawKind: (int)SyntaxKind.LogicalNotExpression } not) cond = not.Operand;
    return cond is InvocationExpressionSyntax { Expression: MemberAccessExpressionSyntax { Expression: IdentifierNameSyntax { Identifier.Text: "__GpxMut" } }, ArgumentList.Arguments: [var arg] }
        && arg.Expression is LiteralExpressionSyntax lit ? (int)lit.Token.Value! : null;
}

static string Helper(int fileIndex, int count) => $$"""

// {{"GPX_MUTATION" + "_ACTIVE"}}: rewritten by tools/mutate in a disposable copy; never commit.
// Sources linked into the analyzer project (KeymapSyntax.cs) compile this too, where reading the environment is banned.
#pragma warning disable RS1035
file static class __GpxMut
{
    static readonly int Active = int.TryParse(System.Environment.GetEnvironmentVariable("GPX_MUT_ID"), out var v) ? v : 0;
    static readonly string? CoverPath = System.Environment.GetEnvironmentVariable("GPX_MUT_COVER");
    static readonly object Gate = new();
    static readonly System.Collections.Generic.HashSet<(int, string)> Hits = new();
    static readonly string?[] Last = new string?[{{count}}];
    static bool hooked;
    internal static bool Is(int id)
    {
        if (CoverPath is not null) Hit(id);
        return id == Active;
    }
    static void Hit(int id)
    {
        string test = System.AppContext.GetData("GpxCurrentTest") as string ?? "";
        if (id < Last.Length && ReferenceEquals(System.Threading.Volatile.Read(ref Last[id]), test)) return;
        lock (Gate)
        {
            if (id < Last.Length) Last[id] = test;
            Hits.Add((id, test));
            if (!hooked) { hooked = true; System.AppDomain.CurrentDomain.ProcessExit += (_, _) => Flush(); }
        }
    }
    static void Flush()
    {
        lock (Gate)
        {
            using var w = new System.IO.StreamWriter(CoverPath + ".{{fileIndex}}", append: true);
            foreach (var (id, t) in Hits) w.WriteLine(id + "\t" + t);
        }
    }
}
""";

static string AssemblyOf(string file)
{
    for (var dir = Path.GetDirectoryName(Path.GetFullPath(file)); dir is not null; dir = Path.GetDirectoryName(dir))
        if (Directory.GetFiles(dir, "*.csproj").FirstOrDefault() is { } proj) return Path.GetFileNameWithoutExtension(proj);
    throw new InvalidOperationException($"no project for {file}");
}

static Dictionary<string, string> LoadEquivalent(string path) => File.Exists(path)
    ? File.ReadLines(path).Where(l => l.Length > 0 && !l.StartsWith('#')).Select(l => l.Split('\t', 2)).ToDictionary(p => p[0], p => p.Length > 1 ? p[1] : "")
    : [];

static async Task<(int, string)> Exec(string file, string[] argv, TimeSpan timeout)
{
    var info = new ProcessStartInfo(file) { RedirectStandardOutput = true, RedirectStandardError = true };
    foreach (var a in argv) info.ArgumentList.Add(a);
    using var p = Process.Start(info)!;
    var outTask = p.StandardOutput.ReadToEndAsync();
    var errTask = p.StandardError.ReadToEndAsync();
    using var cts = new CancellationTokenSource(timeout);
    await p.WaitForExitAsync(cts.Token);
    return (p.ExitCode, await outTask + await errTask);
}

static string Tail(string s, int lines = 30) => string.Join("\n", s.Split('\n').TakeLast(lines));
static string Short(string s) => s.Length > 90 ? s[..87] + "..." : s;
static int Fail(string message) { Console.Error.WriteLine("mutate: " + message); return 2; }

static CSharpParseOptions ParseOptions() => new(LanguageVersion.Preview, preprocessorSymbols: ["DEBUG", "TRACE", "NET", "NETCOREAPP", "NET11_0_OR_GREATER"]);

static int CheckEquivalent()
{
    if (!File.Exists("Gpx.slnx")) return Fail("run from the repository root");
    var rows = LoadEquivalent("tools/mutate/equivalent.tsv");
    int bad = 0;
    foreach (var file in rows.Keys.GroupBy(k => k.Split('|')[0]))
    {
        var all = new List<Mutant>();
        if (File.Exists(file.Key)) new Rewriter(file.Key, all, [], null).Visit(CSharpSyntaxTree.ParseText(File.ReadAllText(file.Key), ParseOptions(), file.Key).GetRoot());
        var keys = all.Select(m => m.Key).ToHashSet();
        foreach (var key in file.Where(k => !keys.Contains(k))) { Console.WriteLine($"stale (matches no mutant): {key}"); bad++; }
    }
    foreach (var (key, why) in rows.Where(r => r.Value.Trim().Length == 0)) { Console.WriteLine($"no reason: {key}"); bad++; }
    Console.WriteLine(bad == 0 ? $"equivalent.tsv: {rows.Count} rows, each matches a mutant and gives a reason" : $"equivalent.tsv: {bad} bad rows");
    return bad == 0 ? 0 : 1;
}

sealed record Suite(string Name, string OnlyList);
sealed record SuiteRun(int Code, string Output, string? FailedTest, double Ms);

// Preserve the existing report's JSON names, including its mixed-case keys.
sealed record FileScore(string file, int total, int killed, int timeout, int survived, int noCoverage,
    int equivalent, int error, int compileError);
sealed record MutationResult(string Key, string file, int Line, int Col, string Member, string Op,
    string Original, string Replacement, string Status, string? Detail, double ms);
sealed record MutationReport(IEnumerable<string> files, IEnumerable<string> suites, string? Select, string? Filter,
    List<FileScore> summary, IEnumerable<MutationResult> mutants, IEnumerable<string> compileErrors);

[JsonSerializable(typeof(MutationReport))]
partial class MutationJson : JsonSerializerContext;

sealed class Options
{
    public List<string> Files = [];
    public List<Suite> Suites = [];
    public string? Select, Filter, Out;
    public int Jobs = 4;
    public bool NoConfirm;

    static readonly Dictionary<string, string> Contracts = new()
    {
        ["Gpx.Linux.Tests"] = "scripts/gx/pr-linux.only", ["Gpx.Windows.Tests"] = "scripts/gx/pr-windows-linux.only",
        ["Gpx.Style.Tests"] = "scripts/gx/pr-style-linux.only", ["Gpx.Wgpu.Tests"] = "scripts/gx/pr-wgpu.only",
    };

    public static Options Parse(string[] args)
    {
        var o = new Options();
        for (int i = 0; i < args.Length; i++)
        {
            string Next() => ++i < args.Length ? args[i] : throw new ArgumentException($"{args[i - 1]} needs a value");
            switch (args[i])
            {
                case "--suite":
                    var name = Next();
                    o.Suites.Add(new(name, Contracts.GetValueOrDefault(name) ?? $"scripts/gx/pr-{name.ToLowerInvariant()}.only"));
                    break;
                case "--select": o.Select = Next(); break;   // only mutants whose key matches this regex
                case "--filter": o.Filter = Next(); break;   // run these tests (runner --filter) instead of the covering ones
                case "--jobs": o.Jobs = int.Parse(Next()); break;
                case "--out": o.Out = Next(); break;
                case "--no-confirm": o.NoConfirm = true; break;
                default:
                    if (args[i].StartsWith("--", StringComparison.Ordinal) || !File.Exists(args[i])) throw new ArgumentException($"bad argument {args[i]}");
                    o.Files.Add(args[i]);
                    break;
            }
        }
        if (o.Files.Count == 0 || o.Suites.Count == 0) throw new ArgumentException("usage: mutate <file.cs>... --suite <Name>... [--select K] [--filter F] [--jobs N] [--out F]");
        return o;
    }
}

sealed class Mutant(int id, string key, string rel, int line, int col, string member, string op, string original, string replacement)
{
    public int Id = id; public string Key = key, Rel = rel, Member = member, Op = op, Original = original, Replacement = replacement;
    public int Line = line, Col = col;
    public string Status = "pending";
    public string? Detail;
    public double Ms;
}

// Builds the mutant schema: each mutation point becomes `(__GpxMut.Is(id) ? alternative : original)` (or an `if` for statements),
// so one build holds every mutant and GPX_MUT_ID picks the active one at run time. Alternatives reuse the ORIGINAL children: only
// one mutant is active at a time, so nested switches never need to compose.
sealed class Rewriter(string file, List<Mutant> all, HashSet<string> excluded, string? select) : CSharpSyntaxRewriter
{
    readonly string _rel = file.Replace('\\', '/');
    readonly Dictionary<string, int> _ordinals = [];

    ExpressionSyntax Wrap(ExpressionSyntax original, ExpressionSyntax visited, string op, params string[] alternatives)
    {
        if (!Mutable(original)) return visited;
        var text = visited.WithoutTrivia().ToFullString();
        bool any = false;
        foreach (var alt in alternatives.Reverse())
            if (Add(original, op, alt) is int id) { text = $"(__GpxMut.Is({id}) ? ({alt}) : {text})"; any = true; }
        return any ? SyntaxFactory.ParseExpression(text).WithTriviaFrom(visited) : visited;
    }

    StatementSyntax WrapStatement(StatementSyntax original, StatementSyntax visited, string op, string replacement, Func<int, string> build)
    {
        if (!Mutable(original) || Add(original, op, replacement) is not int id) return visited;
        return SyntaxFactory.ParseStatement(build(id)).WithTriviaFrom(visited);
    }

    int? Add(SyntaxNode node, string op, string replacement)
    {
        var span = node.GetLocation().GetLineSpan().StartLinePosition;
        string member = MemberName(node), original = Squash(node.ToString()), rep = Squash(replacement);
        string baseKey = $"{_rel}|{member}|{op}|{original}|{rep}";
        int ordinal = _ordinals[baseKey] = _ordinals.GetValueOrDefault(baseKey) + 1;
        string key = $"{baseKey}|{ordinal}";
        if (excluded.Contains(key) || select is not null && !Regex.IsMatch(key, select)) return null;
        int id = all.Count == 0 ? 1 : all[^1].Id + 1;
        all.Add(new Mutant(id, key, _rel, span.Line + 1, span.Character + 1, member, op, original, rep));
        return id;
    }

    static string Squash(string s) => Regex.Replace(s, @"\s+", " ");

    static string MemberName(SyntaxNode node)
    {
        var parts = new List<string>();
        foreach (var a in node.Ancestors())
        {
            string? name = a switch
            {
                BaseTypeDeclarationSyntax t => t.Identifier.Text,
                MethodDeclarationSyntax m => m.Identifier.Text,
                PropertyDeclarationSyntax p => p.Identifier.Text,
                IndexerDeclarationSyntax => "this[]",
                ConstructorDeclarationSyntax => "ctor",
                OperatorDeclarationSyntax op => "op" + op.OperatorToken.Text,
                ConversionOperatorDeclarationSyntax => "conversion",
                LocalFunctionStatementSyntax l => l.Identifier.Text,
                FieldDeclarationSyntax f => f.Declaration.Variables.First().Identifier.Text,
                _ => null,
            };
            if (name is not null) parts.Add(name);
        }
        parts.Reverse();
        return string.Join(".", parts);
    }

    static bool Mutable(SyntaxNode node)
    {
        if (node.ContainsDiagnostics || node.ContainsDirectives) return false;
        // Duplicating a subtree that declares variables (out var, is T t) would declare them twice.
        if (node.DescendantNodesAndSelf().Any(n => n is SingleVariableDesignationSyntax or DeclarationExpressionSyntax or ParenthesizedVariableDesignationSyntax))
            return false;
        if (node.DescendantTrivia().Any(t => t.IsKind(SyntaxKind.SingleLineCommentTrivia))) return false;
        foreach (var a in node.AncestorsAndSelf())
        {
            switch (a)
            {
                case AttributeListSyntax or PatternSyntax or CaseSwitchLabelSyntax or EnumMemberDeclarationSyntax or InterpolatedStringExpressionSyntax
                    or ThrowStatementSyntax or ThrowExpressionSyntax or ParameterSyntax or GlobalStatementSyntax:
                    return false;
                case FieldDeclarationSyntax f when f.Modifiers.Any(SyntaxKind.ConstKeyword): return false;
                case LocalDeclarationStatementSyntax l when l.IsConst: return false;
                case InvocationExpressionSyntax inv when inv.Expression.ToString() is "nameof" || inv.Expression.ToString().StartsWith("Debug.", StringComparison.Ordinal):
                    return false;
            }
        }
        return true;
    }

    public override SyntaxNode? VisitBinaryExpression(BinaryExpressionSyntax node)
    {
        var visited = (ExpressionSyntax)base.VisitBinaryExpression(node)!;
        string l = node.Left.ToString(), r = node.Right.ToString();
        string With(string op) => $"{l} {op} {r}";
        bool stringy = node.Left is LiteralExpressionSyntax { RawKind: (int)SyntaxKind.StringLiteralExpression } or InterpolatedStringExpressionSyntax
            || node.Right is LiteralExpressionSyntax { RawKind: (int)SyntaxKind.StringLiteralExpression } or InterpolatedStringExpressionSyntax;
        return node.Kind() switch
        {
            SyntaxKind.LessThanExpression => Wrap(node, visited, "relational", With("<=")),
            SyntaxKind.LessThanOrEqualExpression => Wrap(node, visited, "relational", With("<")),
            SyntaxKind.GreaterThanExpression => Wrap(node, visited, "relational", With(">=")),
            SyntaxKind.GreaterThanOrEqualExpression => Wrap(node, visited, "relational", With(">")),
            SyntaxKind.EqualsExpression => Wrap(node, visited, "equality", With("!=")),
            SyntaxKind.NotEqualsExpression => Wrap(node, visited, "equality", With("==")),
            SyntaxKind.LogicalAndExpression => Wrap(node, visited, "logical", With("||")),
            SyntaxKind.LogicalOrExpression => Wrap(node, visited, "logical", With("&&")),
            SyntaxKind.AddExpression when !stringy => Wrap(node, visited, "arithmetic", With("-")),
            SyntaxKind.SubtractExpression => Wrap(node, visited, "arithmetic", With("+")),
            SyntaxKind.MultiplyExpression => Wrap(node, visited, "arithmetic", With("/")),
            SyntaxKind.DivideExpression => Wrap(node, visited, "arithmetic", With("*")),
            SyntaxKind.ModuloExpression => Wrap(node, visited, "arithmetic", With("*")),
            _ => visited,
        };
    }

    public override SyntaxNode? VisitPrefixUnaryExpression(PrefixUnaryExpressionSyntax node)
    {
        var visited = (ExpressionSyntax)base.VisitPrefixUnaryExpression(node)!;
        return node.Kind() is SyntaxKind.LogicalNotExpression or SyntaxKind.UnaryMinusExpression or SyntaxKind.BitwiseNotExpression
            ? Wrap(node, visited, "unary", node.Operand.ToString()) : visited;
    }

    public override SyntaxNode? VisitLiteralExpression(LiteralExpressionSyntax node)
    {
        var visited = (ExpressionSyntax)base.VisitLiteralExpression(node)!;
        if (!node.IsKind(SyntaxKind.NumericLiteralExpression) || node.Token.Value is float or double or decimal) return visited;
        // The neighbours as literals of the same type (suffix kept), so `byte b = 3` style conversions still compile.
        var t = node.Token.Text;
        var suffix = new string(t.Reverse().TakeWhile(c => c is 'u' or 'U' or 'l' or 'L').Reverse().ToArray());
        var v = Convert.ToDecimal(node.Token.Value);
        bool unsigned = node.Token.Value is uint or ulong or byte or ushort;
        var alts = new List<string> { (v + 1).ToString(System.Globalization.CultureInfo.InvariantCulture) + suffix };
        if (!(unsigned && v == 0)) alts.Add((v - 1 < 0 ? $"({v - 1})" : (v - 1).ToString(System.Globalization.CultureInfo.InvariantCulture)) + suffix);
        return Wrap(node, visited, "constant", [.. alts]);
    }

    // default, null and numeric zero already are what "default" would return.
    static bool IsDefault(ExpressionSyntax e) => e is LiteralExpressionSyntax l && (l.IsKind(SyntaxKind.DefaultLiteralExpression)
        || l.IsKind(SyntaxKind.NullLiteralExpression) || l.IsKind(SyntaxKind.NumericLiteralExpression) && Convert.ToDouble(l.Token.Value) == 0);

    public override SyntaxNode? VisitReturnStatement(ReturnStatementSyntax node)
    {
        var visited = (ReturnStatementSyntax)base.VisitReturnStatement(node)!;
        if (node.Expression is not { } e || node.Expression is RefExpressionSyntax || IsDefault(e)) return visited;
        string alt = e.IsKind(SyntaxKind.TrueLiteralExpression) ? "false" : e.IsKind(SyntaxKind.FalseLiteralExpression) ? "true" : "default";
        return visited.WithExpression(Wrap(e, visited.Expression!, "return", alt));
    }

    public override SyntaxNode? VisitArrowExpressionClause(ArrowExpressionClauseSyntax node)
    {
        var visited = (ArrowExpressionClauseSyntax)base.VisitArrowExpressionClause(node)!;
        bool voidish = node.Parent switch
        {
            MethodDeclarationSyntax m => m.ReturnType.ToString() == "void",
            LocalFunctionStatementSyntax l => l.ReturnType.ToString() == "void",
            AccessorDeclarationSyntax a => !a.IsKind(SyntaxKind.GetAccessorDeclaration),
            ConstructorDeclarationSyntax or DestructorDeclarationSyntax => true,
            _ => false,
        };
        var e = node.Expression;
        if (voidish || e is RefExpressionSyntax || e is ThrowExpressionSyntax) return visited;
        string alt = e.IsKind(SyntaxKind.TrueLiteralExpression) ? "false" : e.IsKind(SyntaxKind.FalseLiteralExpression) ? "true" : "default";
        if (IsDefault(e)) return visited;
        return visited.WithExpression(Wrap(e, visited.Expression, "return", alt));
    }

    public override SyntaxNode? VisitExpressionStatement(ExpressionStatementSyntax node)
    {
        var visited = (StatementSyntax)base.VisitExpressionStatement(node)!;
        var e = node.Expression is AwaitExpressionSyntax aw ? aw.Expression : node.Expression;
        if (e is not (InvocationExpressionSyntax or AssignmentExpressionSyntax or PostfixUnaryExpressionSyntax or PrefixUnaryExpressionSyntax)) return visited;
        var body = visited.WithoutTrivia().ToFullString();
        return WrapStatement(node, visited, "delete", "/* deleted */", id => $"{{ if (!__GpxMut.Is({id})) {{ {body} }} }}");
    }

    public override SyntaxNode? VisitBreakStatement(BreakStatementSyntax node) =>
        InLoop(node) ? WrapStatement(node, node, "break-continue", "continue;", id => $"{{ if (__GpxMut.Is({id})) continue; break; }}") : node;

    public override SyntaxNode? VisitContinueStatement(ContinueStatementSyntax node) =>
        InLoop(node) ? WrapStatement(node, node, "break-continue", "break;", id => $"{{ if (__GpxMut.Is({id})) break; continue; }}") : node;

    static bool InLoop(SyntaxNode node) => node.Ancestors().FirstOrDefault(a => a is SwitchStatementSyntax or ForStatementSyntax or ForEachStatementSyntax
        or WhileStatementSyntax or DoStatementSyntax or AnonymousFunctionExpressionSyntax or LocalFunctionStatementSyntax) is
        ForStatementSyntax or ForEachStatementSyntax or WhileStatementSyntax or DoStatementSyntax;

    ExpressionSyntax Negate(ExpressionSyntax original, ExpressionSyntax visited) => Wrap(original, visited, "negate-cond", $"!({original})");

    public override SyntaxNode? VisitIfStatement(IfStatementSyntax node)
    {
        var v = (IfStatementSyntax)base.VisitIfStatement(node)!;
        return v.WithCondition(Negate(node.Condition, v.Condition));
    }

    public override SyntaxNode? VisitWhileStatement(WhileStatementSyntax node)
    {
        var v = (WhileStatementSyntax)base.VisitWhileStatement(node)!;
        return v.WithCondition(Negate(node.Condition, v.Condition));
    }

    public override SyntaxNode? VisitConditionalExpression(ConditionalExpressionSyntax node)
    {
        var v = (ConditionalExpressionSyntax)base.VisitConditionalExpression(node)!;
        return v.WithCondition(Negate(node.Condition, v.Condition));
    }
}
