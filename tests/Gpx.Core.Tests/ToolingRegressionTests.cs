using GpxApiTool;
using GpxPackaging;
using Gx;

namespace Gpx.Core.Tests;

/// <summary>Compiled metadata for the api-tool dump and compatibility checks.</summary>
public class ApiDumpProbe
{
    public void InstanceIn(in long value) { }
    public static void StaticIn(in Guid value) { }
    public virtual void VirtualIn(in decimal value) { }
    public void InstanceRef(ref long value) { }
    public static void StaticOut(out long value) => value = 0;
    public void InstanceRefReadonly(ref readonly long value) { }
    public virtual void VirtualRefReadonly(ref readonly long value) { }
    public void AcceptStackOnly<T>() where T : allows ref struct { }
    public string? Find(string key) => null;
    public void Read(Func<string?, int, string?[]>? callback) { }
    public (int, string?, string[]?)? Row { get; set; }
    public T? Lookup<TKey, T>(TKey key) where TKey : notnull where T : class? => default;
    public class Outer
    {
        public sealed class Inner
        {
            public string?[]? Names;
            public string? Echo(string? value) => value;
        }
    }

    public interface IContract
    {
        static abstract int Create();
        static abstract int Count { get; }
        static abstract event Action Changed;
        event Action<string?>? Message;
        void Implement(string label = " static ");
        static virtual int Default => 0;
        static void Helper() { }
        void Optional(string label = " abstract ") { }
    }

    public abstract class Base
    {
        public required int Number;
        public required int Value { get; init; }
        protected abstract void Update();
        public virtual int Score { get; protected set; }
        public int Limit { protected internal get; set; }
        public int Current { get; private set; }
        public int Legacy { get; [Obsolete("Use Value", true)] set; }
        [Obsolete("Use Update")] public void Warn() { }
        [Obsolete("Use Update", true)] public void Error() { }
    }
}

/// <summary>Regression properties for the dev tooling: scripts/gx/Policy.cs (the gx test driver), packaging/api-tool and the package
/// version rules (packaging/VersionRules.cs). Each test names the commit whose fix it pins.</summary>
static class ToolingRegressionTests
{
    static readonly string[] ValueOptions = ["--suite", "--group", "--results", "--filter", "--only", "--host"];
    static readonly string[] RunnerValueOptions = ["--filter", "--only", "--results", "--env-json", "--evidence"];
    static readonly string[] Statuses = ["pass", "fail", "skip"];

    static string Temp(string name)
    {
        string dir = Path.Combine(Path.GetTempPath(), "gpx-tooling-" + Environment.ProcessId, name);
        Directory.CreateDirectory(dir);
        return dir;
    }

    static SuiteResult Result(string status, int exit = 0) => new("S", status, exit, 0, "", "");

    static string ApiAssembly(string name)
    {
        string fixtures = Path.Combine(AppContext.BaseDirectory, TestFiles.OutputFolder, "api-tool");
        return Path.Combine(Directory.Exists(fixtures) ? fixtures : AppContext.BaseDirectory, name);
    }

    static void CheckApiChanges(ApiDump dump)
    {
        const string probe = "Gpx.Core.Tests.ApiDumpProbe", contract = probe + ".IContract", baseType = probe + ".Base";
        var baseline = ApiText.Parse(dump.ToText());
        Assert.True(Diff.Compare(baseline, dump).IsEmpty, "A fresh API dump must round-trip");

        // Model the previous release by removing one compiled member or restoring its former signature.
        void Check(string type, string member, bool breaking, string? previous = null)
        {
            var members = baseline.Types[type].Members;
            Assert.True(members.Remove(member), $"{type}: missing {member}");
            if (previous != null) members.Add(previous);
            var diff = Diff.Compare(baseline, dump);
            Assert.Equal(previous != null ? 2 : breaking ? 1 : 0, diff.Breaking.Count, member);
            Assert.Equal(breaking ? 0 : 1, diff.Additions.Count, member);
            if (previous != null) members.Remove(previous);
            members.Add(member);
        }

        Check(contract, "method public static abstract int Create()", true);
        Check(contract, "property public static abstract int Count { get; }", true);
        Check(contract, "event public static abstract System.Action Changed", true);
        Check(contract, "event public abstract System.Action<string?>? Message", true, "event public abstract System.Action<string>? Message");
        Check(contract, "method public abstract void Implement(string label = \" static \")", true);
        Check(contract, "method public virtual void Optional(string label = \" abstract \")", false);
        Check(contract, "method public static void Helper()", false);
        Check(contract, "property public static virtual int Default { get; }", false);
        Check(baseType, "method protected abstract void Update()", true);
        Check(baseType, "method protected abstract void Update()", true, "method public abstract void Update()");
        Check(baseType, "field public required int Number", true);
        Check(baseType, "property public required int Value { get; init; }", true);
        Check(baseType, "property public virtual int Score { get; protected set; }", true, "property public virtual int Score { get; set; }");
        Check(baseType, "property public int Limit { protected internal get; set; }", true, "property public int Limit { get; set; }");
        Check(baseType, "property public int Current { get; }", true, "property public int Current { get; protected set; }");
        Check(baseType, "property public int Current { get; }", true, "property public virtual int Current { get; }");
        Check(baseType, "property public int Legacy { get; [Obsolete] set; }", true, "property public int Legacy { get; set; }");
        Check(baseType, "method [Obsolete] public void Error()", true, "method [Obsolete(warning)] public void Error()");
        Check(baseType, "method [Obsolete(warning)] public void Warn()", false);
        Check(probe, "method public void AcceptStackOnly<T>() where T : allows ref struct", true, "method public void AcceptStackOnly<T>()");
        Check(probe, "method public virtual void VirtualRefReadonly(ref readonly long value)", true, "method public virtual void VirtualRefReadonly(in long value)");
        Check(probe, "method public string? Find(string key)", true, "method public string Find(string key)");
        Check(probe, "method public void Read(System.Func<string?, int, string?[]>? callback)", true,
            "method public void Read(System.Func<string, int, string?[]>? callback)");
        Check(probe, "property public System.ValueTuple<int, string?, string[]?>? Row { get; set; }", true,
            "property public System.ValueTuple<int, string, string[]?>? Row { get; set; }");
        Check(probe, "method public T? Lookup<TKey, T>(TKey key) where TKey : notnull where T : class?", true,
            "method public T? Lookup<TKey, T>(TKey key) where T : class?");
        Check(probe + ".Outer.Inner", "field public string?[]? Names", true, "field public string?[] Names");
        Check(probe + ".Outer.Inner", "method public string? Echo(string? value)", true, "method public string Echo(string value)");
    }

    public static void Register(TestRegistry tests) => tests.Group("regress", t =>
    {
        t.Test("gx: run lists each example once and selects its host project", () =>
        {
            string[] names = ["ActionsTodo", "Canvas", "Counter", "Gpx.Testing.Sample", "Inbox", "KitGallery", "Notes", "StyleGallery", "Workbench"];
            foreach (string host in new[] { "linux", "windows", "macos" })
            {
                Assert.True(Policy.Parse(["run"], ".", host).ExampleProject == null);
                Assert.SequenceEqual(names, Example.Catalog.Select(e => e.Name));
                foreach (var example in Example.Catalog)
                {
                    Assert.True(!string.IsNullOrWhiteSpace(example.Description));
                    string suffix = (example.Name, host) switch
                    {
                        ("Inbox" or "KitGallery" or "Notes" or "Workbench", "linux") => "Linux",
                        ("Inbox" or "KitGallery" or "Notes" or "Workbench", "windows") => "Win",
                        ("Inbox" or "Notes", "macos") => "Mac",
                        _ => ""
                    };
                    string project = example.Name + suffix;
                    var run = Policy.Parse(["run", example.Name.ToLowerInvariant(), "--", "--evidence", "my dir"], ".", host);
                    Assert.Equal($"examples/{project}/{project}.csproj", run.ExampleProject);
                    Assert.Equal(example.Name == "Gpx.Testing.Sample", run.Headless);
                    Assert.SequenceEqual(new[] { "--evidence", "my dir" }, run.RunnerArgs);
                }
                Assert.Throws<ArgumentException>(() => Policy.Parse(["run", "../Counter"], ".", host));
                Assert.Throws<ArgumentException>(() => Policy.Parse(["run", "Counter", "Notes"], ".", host));
                Assert.Equal(host != "macos", Policy.Parse(["run", "KitGallery", "--", "--list"], ".", host).Headless);
            }
        });

        // 61bf388
        t.Test("gx: an option value that is missing, blank or another option is a usage error", () =>
        {
            string root = Temp("parse-root");
            Prop.ForAll(g =>
            {
                bool wrapper = g.Bool();
                string option = wrapper && g.Bool() ? g.Pick(RunnerValueOptions) : g.Pick(ValueOptions);
                if (wrapper && option == "--host") option = "--results-dir";
                string[] value = g.Pick<string[]>([], [""], ["  "], ["\t"], ["--list"], ["--" + g.String(1, 5, "abcxyz")]);
                string[] head = wrapper ? ["wrapper-test", root] : ["test"];
                return (string[])[.. head, option, .. value];
            }, args =>
            {
                var error = Assert.Throws<ArgumentException>(() => Policy.Parse(args, Temp("parse-root"), "linux"));
                string option = args[args[0] == "wrapper-test" ? 2 : 1];
                Assert.Equal($"Missing value for {option}.", error.Message);
            });
        });

        // 61bf388
        t.Test("gx: the wrapper rejects repeated or foreign runner options and accepts the allowed ones", () =>
        {
            string root = Temp("runner"), only = Path.Combine(root, "one.only");
            File.WriteAllText(only, "x\n");
            string[] foreign = ["--real-window", "--env-json", "--evidence", "--verbose"];
            Prop.ForAll(g =>
            {
                var suite = g.Pick(Suite.Catalog);
                List<string[]> allowed = [["--list"], ["--results", "r.json"], g.Bool() ? ["--filter", "a"] : ["--only", only]];
                if (suite.Name == "Gpx.Testing.Validation") allowed.Add(["--real-window"]);
                if (suite.Name is "Gpx.Linux.Tests" or "Gpx.Windows.Tests") allowed.Add(["--env-json", "e.json"]);
                if (suite.Name == "Gpx.Windows.Tests") allowed.Add(["--evidence", "ev"]);
                var chosen = allowed.Where(_ => g.Bool()).ToList();
                bool bad = false;
                if (g.Chance(0.3) && chosen.Count > 0) { chosen.Insert(g.Int(0, chosen.Count), chosen[g.Int(0, chosen.Count - 1)]); bad = true; }
                if (g.Chance(0.3))
                {
                    string option = g.Pick(foreign.Where(f => !allowed.Any(a => a[0] == f)).ToArray());
                    chosen.Insert(g.Int(0, chosen.Count), option is "--env-json" or "--evidence" ? [option, "x"] : [option]);
                    bad = true;
                }
                return (suite.Name, Host: suite.Host ?? "linux", Args: chosen.SelectMany(a => a).ToArray(), Bad: bad);
            }, x =>
            {
                string[] args = ["wrapper-test", root, "--suite", x.Name, .. x.Args];
                if (x.Bad) Assert.Throws<ArgumentException>(() => Policy.Parse(args, root, x.Host));
                else
                {
                    var o = Policy.Parse(args, root, x.Host);
                    Assert.Equal(x.Args.Contains("--list"), o.List);
                    Assert.Equal(x.Args.Contains("--filter") ? "a" : null, o.Filter);
                }
            });
        });

        // 61bf388
        t.Property("gx: a runner that skipped everything or rejected its arguments stays skipped or invalid in the summary",
            g => (Rc: g.Pick(0, 1, 2, 3, 4, 124, 5, -1, 137), Filter: g.Bool() ? "f" : null), x =>
            {
                string status = Policy.SuiteStatus(0, x.Rc, x.Filter);
                string expected = x.Rc switch { 0 => "pass", 2 => "invalid", 3 when x.Filter != null => "no_matches", 4 => "skipped", 124 => "timeout", _ => "fail" };
                Assert.Equal(expected, status, $"rc {x.Rc}");
                Assert.Equal("build_failed", Policy.SuiteStatus(1, x.Rc, x.Filter));
                // A runner that ran writes its results file, which the wrapper copies into the evidence directory.
                if (status is "pass" or "skipped" or "no_matches" || x.Rc is 1 or 3) Assert.True(Policy.RanTests(x.Rc), $"rc {x.Rc} keeps its results");
                var (overall, ok, exit) = Policy.Outcome([Result(status, x.Rc)], list: false, required: false);
                if (status == "skipped") Assert.Equal(("skipped", false, 4), (overall, ok, exit));
                if (status == "invalid") Assert.Equal(("fail", false, 2), (overall, ok, exit));
            });

        // ae43c9c
        t.Property("gx: a run in which no suite passed never succeeds",
            g => (Statuses: g.List(1, 6, h => h.Pick("skipped", "no_matches", "fail", "timeout", "build_failed", "invalid")),
                List: g.Bool(), Required: g.Bool()), x =>
            {
                var (overall, ok, exit) = Policy.Outcome(x.Statuses.Select(s => Result(s, s == "skipped" ? 4 : 1)).ToList(), x.List, x.Required);
                Assert.False(ok, overall);
                Assert.NotEqual(0, exit, overall);
                if (!x.Required && x.Statuses.Contains("skipped") && x.Statuses.All(s => s is "skipped" or "no_matches"))
                    Assert.Equal(("skipped", 4), (overall, exit));
            });

        // 1fdcfb6
        t.Property("gx: a filter that matches in only some suites passes when one suite passed and none failed",
            g =>
            {
                var statuses = g.List(0, 6, h => h.Pick("pass", "no_matches", "skipped"));
                statuses.Insert(g.Int(0, statuses.Count), "pass");
                bool failure = g.Bool();
                if (failure) statuses.Insert(g.Int(0, statuses.Count), g.Pick("fail", "timeout", "build_failed"));
                return (statuses, List: g.Bool());
            }, x =>
            {
                var (overall, ok, exit) = Policy.Outcome(x.statuses.Select(s => Result(s, s == "pass" ? 0 : 3)).ToList(), x.List, required: false);
                bool failed = x.statuses.Any(s => s is not ("pass" or "no_matches" or "skipped"));
                Assert.Equal(!failed, ok, overall);
                Assert.Equal(failed ? 1 : 0, exit, overall);
                if (!failed) Assert.Equal(x.List ? "listed" : "pass", overall);
            });

        // 392a075 (duplicate ids) and b4aa51d (unlisted tests of any status in portable suites)
        t.Test("gx: the exact-ID check reports duplicate, missing and unlisted ids without throwing", () =>
        {
            string[] pool = ["a", "b", "c", "d", "e", "f"];
            Prop.ForAll(g =>
            {
                var required = pool.Where(_ => g.Chance(0.5)).ToList();
                if (required.Count == 0) required.Add(g.Pick(pool));
                // Mostly one result per id and mostly passing, so missing, unlisted and duplicate ids each decide some cases alone.
                var results = pool.Where(id => required.Contains(id) ? g.Chance(0.9) : g.Chance(0.3))
                    .Select(id => (id, g.Chance(0.6) ? "pass" : g.Pick(Statuses), g.Bool() ? "boom" : null)).ToList();
                if (g.Chance(0.2) && results.Count > 0) results.Insert(g.Int(0, results.Count), results[g.Int(0, results.Count - 1)]);
                return (Required: required, Results: results, AllowSkipped: g.Bool());
            }, x =>
            {
                var errors = new StringWriter();
                int code = Policy.CheckContract("S", "list.only", ["# comment", "", .. x.Required], x.Results.Select(r => ((string, string, string?))r).ToList(), x.AllowSkipped, errors);
                var names = x.Results.Select(r => r.Item1).ToList();
                bool duplicate = names.Count != names.Distinct().Count();
                bool missing = x.Required.Any(id => !x.Results.Any(r => r.Item1 == id && r.Item2 == "pass"));
                bool unlisted = x.Results.Any(r => !x.Required.Contains(r.Item1) && (!x.AllowSkipped || r.Item2 == "pass"));
                Assert.Equal(duplicate ? 1 : missing ? 4 : unlisted ? 1 : 0, code, errors.ToString());
                Assert.Equal(code != 0, errors.ToString().Length > 0, errors.ToString());
            });
        });

        // 3fefd97
        t.Test("gx: wrapper file arguments resolve from the caller's directory", () =>
        {
            string root = Temp("wrapper-root");
            Prop.ForAll(g =>
            {
                // A bare "--..." is an option, not a path. Keep such file names in the sample as ./--...
                static string Segment(Gen h)
                {
                    string name = h.String(1, 6, "abcdefgh0123456789-_");
                    return name.StartsWith("--", StringComparison.Ordinal) ? Path.Combine(".", name) : name;
                }
                string caller = Path.Combine(Temp("callers"), Segment(g), Segment(g));
                string onlyName = Path.Combine(g.List(0, 2, Segment).Append(Segment(g) + ".only").ToArray());
                return (Caller: caller, Results: Segment(g) + ".json", Dir: Path.Combine(Segment(g), Segment(g)), Only: g.Bool() ? onlyName : null);
            }, x =>
            {
                if (x.Only != null)
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(Path.Combine(x.Caller, x.Only))!);
                    File.WriteAllText(Path.Combine(x.Caller, x.Only), "id\n");
                }
                else Directory.CreateDirectory(x.Caller);
                string[] runner = x.Only != null ? ["--only", x.Only] : ["--filter", x.Results];
                var o = Policy.Parse(["wrapper-test", x.Caller, "--suite", "CounterTests", "--results-dir", x.Dir, "--results", x.Results, .. runner], root, "linux");
                Assert.Equal(Path.GetFullPath(x.Dir, x.Caller), o.Results);
                Assert.Equal(Path.GetFullPath(x.Results, x.Caller), o.RunnerResults);
                string[] expected = x.Only != null
                    ? ["--results", Path.GetFullPath(x.Results, x.Caller), "--only", Path.GetFullPath(x.Only, x.Caller)]
                    : ["--results", Path.GetFullPath(x.Results, x.Caller), "--filter", x.Results];
                Assert.SequenceEqual(expected, o.RunnerArgs);
            }, cases: 100);
        });

        // e6077b3 (IBus) and 1d11b83 (system bus)
        t.Test("gx: pr-check leaves no host display, session, accessibility, IBus or system bus address", () =>
        {
            string[] host = ["DISPLAY", "WAYLAND_DISPLAY", "WAYLAND_SOCKET", "XDG_RUNTIME_DIR", "DBUS_SESSION_BUS_ADDRESS",
                "AT_SPI_BUS_ADDRESS", "IBUS_ADDRESS", "IBUS_ADDRESS_FILE", "DBUS_SYSTEM_BUS_ADDRESS"];
            var saved = host.ToDictionary(key => key, Environment.GetEnvironmentVariable);
            try
            {
                Prop.ForAll(g => host.Where(_ => g.Bool()).Select(key => (key, "unix:path=/run/" + g.String(1, 8, "abc123"))).ToList(), set =>
                {
                    foreach (var (key, value) in set) Environment.SetEnvironmentVariable(key, value);
                    Policy.IsolateFromHostSession(linux: true);
                    foreach (string key in host[..^1]) Assert.Null(Environment.GetEnvironmentVariable(key), key);
                    // The system bus goes to a socket that does not exist, never to the host's bus.
                    string bus = Environment.GetEnvironmentVariable("DBUS_SYSTEM_BUS_ADDRESS") ?? "";
                    Assert.True(bus.StartsWith("unix:path=", StringComparison.Ordinal) && !File.Exists(bus["unix:path=".Length..]), bus);
                    Assert.False(set.Any(entry => entry.Item2 == bus), bus);
                }, cases: 50);
            }
            finally { foreach (var (key, value) in saved) Environment.SetEnvironmentVariable(key, value); }
        });

        // 0899aaf
        t.Property("gx: the missing-SDK hint names the current host's setup command only",
            g => (Host: g.Pick("linux", "windows", "macos"), Pin: $"{g.Int(8, 12)}.0.{g.Int(100, 400)}"), x =>
            {
                string hint = Policy.SdkHint(x.Host, x.Pin);
                Assert.Equal(x.Host == "windows", hint.Contains("gx.cmd", StringComparison.Ordinal), hint);
                Assert.Equal(x.Host == "macos", hint.Contains("./gx", StringComparison.Ordinal), hint);
                Assert.Equal(x.Host == "linux", hint.Contains(x.Pin, StringComparison.Ordinal), hint);
            }, cases: 50);

        // 0767174
        t.Test("gx: a test run checks free space on the volume of every output it writes, including folders not created yet", () =>
        {
            string base_ = Path.Combine(Path.GetTempPath(), "gx-space");
            Prop.ForAll(g =>
            {
                static string Segment(Gen h) => h.String(1, 5, "abcdef0123_");
                // The expected folders are recorded as the arguments are made, not recomputed from the finished list.
                var runner = new List<string>();
                var written = new List<string>();
                foreach (string option in g.List(0, 5, h => h.Pick("--results", "--env-json", "--evidence", "--only", "--filter", "--list")))
                {
                    runner.Add(option);
                    if (option == "--list") continue;
                    string[] parts = [.. g.List(1, 3, Segment)];
                    bool absolute = g.Bool();
                    runner.Add(absolute ? Path.Combine([base_, .. parts]) : Path.Combine(parts));
                    if (option is "--results" or "--env-json" or "--evidence")
                        written.Add(Path.Combine([absolute ? base_ : Directory.GetCurrentDirectory(), .. parts[..^1]]));
                }
                string? results = g.Bool() ? null : Path.Combine(base_, Segment(g));
                string[] segments = [.. g.List(1, 5, Segment)];
                return (Artifacts: Path.Combine(base_, "artifacts"), Results: results, Runner: runner.ToArray(), Written: written, Segments: segments, Existing: g.Int(0, segments.Length));
            }, x =>
            {
                List<(string, string)> expected = [("artifacts", x.Artifacts)];
                if (x.Results != null) expected.Add(("results", x.Results));
                expected.AddRange(x.Written.Select(folder => ("results", folder)));
                Assert.SequenceEqual(expected, Policy.TestSpaceTargets(x.Artifacts, x.Results, x.Runner));

                string existing = Path.GetFullPath(Path.Combine([base_, .. x.Segments.Take(x.Existing)]));
                string target = Path.Combine([base_, .. x.Segments]);
                bool Exists(string p) => p == existing || existing.StartsWith(p.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar, StringComparison.Ordinal);
                Assert.Equal(existing, Policy.ExistingAncestor("results", target, Exists), target);
            }, cases: 60);
        });

        // 304d8f1
        t.Test("api-tool: in, ref, out and ref readonly parameters dump with their own modifier", () =>
        {
            var dump = ApiDump.Load(ApiAssembly("Gpx.Core.Tests.dll"));
            CheckApiChanges(dump);
            var probe = dump.Types["Gpx.Core.Tests.ApiDumpProbe"];
            (string Method, string Modifier)[] expected = [("InstanceIn", "in"), ("StaticIn", "in"), ("VirtualIn", "in"), ("InstanceRef", "ref"),
                ("StaticOut", "out"), ("InstanceRefReadonly", "ref readonly")];
            Prop.ForAll(g => g.Pick(expected), x =>
            {
                string line = probe.Members.Single(member => member.Contains(" " + x.Method + "(", StringComparison.Ordinal));
                string parameter = line[(line.IndexOf('(') + 1)..];
                Assert.Equal(x.Modifier, parameter.StartsWith("ref readonly ", StringComparison.Ordinal) ? "ref readonly" : parameter.Split(' ')[0], line);
            }, cases: 30);
        });

        // a561a87
        t.Test("api-tool: a type declaration names no interface its declaring assembly keeps internal", () =>
        {
            var core = ApiDump.Load(ApiAssembly("Gpx.dll"));
            var publicNames = core.Types.Keys.Select(name => name.Split('<')[0]).ToHashSet(StringComparer.Ordinal);
            var headless = ApiDump.Load(ApiAssembly("Gpx.Platform.Headless.dll"));
            var declared = headless.Types.Values.Where(type => type.Declaration.Contains(" : ", StringComparison.Ordinal)).ToArray();
            Assert.True(declared.Any(type => type.Declaration.Contains("Gpx.IPlatform", StringComparison.Ordinal)), "HeadlessPlatform lists Gpx.IPlatform");
            Prop.ForAll(g => g.Pick(declared), type =>
            {
                foreach (string name in type.Declaration.Split(" : ", 2)[1].Split(" where ")[0].Split(", ").Select(part => part.Split('<')[0].Trim()))
                    if (name.StartsWith("Gpx.", StringComparison.Ordinal)) Assert.True(publicNames.Contains(name), $"{type.Name}: {name} in '{type.Declaration}'");
            }, cases: 60);
        });

        // 25f5e12
        t.Test("packaging: a package file name splits into its id and any valid version", () =>
        {
            string[] ids = ["Gpx", "Gpx.Kit", "Gpx.Components", "Gpx.Platform.Windows", "Gpx.Platform.Linux", "Gpx.Platform.Mac",
                "Gpx.Platform.Headless", "Gpx.Renderer.Wgpu", "Gpx.Testing", "Gpx.DevTools"];
            Prop.ForAll(g =>
            {
                static string Number(Gen h) => h.Int(0, 12).ToString(System.Globalization.CultureInfo.InvariantCulture);
                string label = g.Pick("", "-local", "-local." + Number(g), "-preview." + Number(g), "-rc." + Number(g), "-alpha", "-beta.2.x-y");
                return (Id: g.Pick(ids), Version: $"{Number(g)}.{Number(g)}.{Number(g)}{label}");
            }, x =>
            {
                string file = $"{x.Id}.{x.Version}.nupkg";
                Assert.True(VersionRules.PackageVersion.IsMatch(x.Version), x.Version);
                Assert.Equal(x.Id, VersionRules.PackageFileVersion.Replace(file, ""), file);
                var core = VersionRules.GpxCoreFile.Match(file);
                Assert.Equal(x.Id == "Gpx", core.Success, file);
                if (core.Success) Assert.Equal(x.Version, core.Groups[1].Value, file);
                Assert.Equal(x.Version.Contains("-local", StringComparison.Ordinal), VersionRules.IsLocalVersion(x.Version), x.Version);
            });
        });
    });
}
