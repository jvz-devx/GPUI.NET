#!/usr/bin/env dotnet
#:property PublishAot=false
#:property InvariantGlobalization=true
#:include VersionRules.cs
// packaging/verify-consumer.cs — clean-consumer check of the local Gpx NuGet packages on macOS, Windows or Linux; needs only the .NET SDK.
//   dotnet run --file packaging/verify-consumer.cs -- [--feed DIR] [--sdk DIR] [--work DIR] [--rid RID] [--runs N] [--version V] [--release]
//        [--forbid PATH]... [--window auto|on|off | --no-window] [--no-uitests] [--results DIR] [--min-free-gib N]
//        [--app-timeout S] [--clean-work] [--negative-app-package ID]...
//   dotnet run --file packaging/verify-consumer.cs -- --compare RESULTS_A RESULTS_B [--out FILE]
//   dotnet run --file packaging/verify-consumer.cs -- --pe-imports FILE        (debug: list a PE file's imported DLLs)
// Each run gets a fresh <work>/consumer-<stamp>-r<N>/ with the feed's Gpx*.nupkg, a nuget.config (that feed for Gpx*, nuget.org for the
// rest, fallback folders cleared), a global.json pinning the SDK, and a cleared environment (private HOME/TMP/NUGET_PACKAGES). It runs
// "dotnet new console" + "dotnet add package" x6 with consumer/app; JIT build + self-tests (headless, plus a real window per renderer
// where a desktop exists, else a recorded skip); compile checks of the other OS branches; Native AOT publish for the RID + the same
// self-tests; a second project with Gpx.Testing + a reference running consumer/uitests (3/3); and an F# project with Gpx.FSharp, Gpx.Kit
// and Gpx.Testing running consumer/fsharp (1/1, JIT). Checks: 0 coded warnings, publish
// file set, native dependencies (otool -L / PE imports / ldd), no forbidden path in obj/bin/publish, restore sources, resolved versions,
// and no Gpx.Testing/Gpx.DevTools in the app's restore graph or AOT binary. --runs >= 2 compares hashes, resolution, publish list and
// warnings across runs. Each run writes result.json and summary.txt/summary.json.
// Versions follow packaging/version.sh. Without --version the feed's Gpx version is used and must be local (X.Y.Z-local[.N]); a public
// version needs --version or --release, and --release (the release workflow) refuses local versions.
// Exit: 0 all passed, 1 a step or check failed, 2 usage/setup error (incl. a feed without the RID's native assets), 3 disk gate.
using System.Diagnostics;
using System.IO.Compression;
using System.Reflection.PortableExecutable;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using static GpxPackaging.VersionRules;

return Verifier.Start(args);

sealed class Usage(string message) : Exception(message);

static class Verifier
{
    const string NuGetOrg = "https://api.nuget.org/v3/index.json";
    static readonly string[] AppPackages = ["Gpx.Kit", "Gpx.Renderer.Wgpu", "Gpx.Platform.Headless", "Gpx.Platform.Mac", "Gpx.Platform.Windows", "Gpx.Platform.Linux"];
    static readonly string[] DevNames = ["Gpx.DevTools", "Gpx.Testing", "UiSession", "LocatorAssertions", "ActionabilityTimeoutException"];

    // Options
    static string feed = "", sdk = "", work = "", rid = "", version = "", results = "";
    static string? sources, compareOut;
    static int runs = 2, appTimeoutS = 120;
    static double minFreeGiB = 30;
    static string window = "auto";
    static bool uiTests = true, cleanWork, release;
    static readonly List<string> forbid = [];
    static readonly List<string> negativeAppPackages = [];

    // Host
    static string os = "", hostRid = "", exe = "", sdkVersion = "11.0.100", here = "", stamp = "";
    static string? root;
    static StreamWriter? summary;

    public static int Start(string[] args)
    {
        try { return MainCore(args); }
        catch (Usage u) { Console.Error.WriteLine("verify-consumer: " + u.Message); return 2; }
    }

    static int MainCore(string[] args)
    {
        os = OperatingSystem.IsMacOS() ? "mac" : OperatingSystem.IsLinux() ? "linux" : OperatingSystem.IsWindows() ? "windows" : throw new Usage("unsupported host OS");
        var arch = RuntimeInformation.OSArchitecture;
        hostRid = (os, arch) switch
        {
            ("mac", Architecture.Arm64) => "osx-arm64", ("mac", _) => "osx-x64",
            ("linux", Architecture.Arm64) => "linux-arm64", ("linux", _) => "linux-x64",
            ("windows", Architecture.Arm64) => "win-arm64", _ => "win-x64",
        };
        exe = os == "windows" ? ".exe" : "";

        string? peFile = null; string[]? compare = null;
        var forbidArgs = new List<string>();
        for (int i = 0; i < args.Length; i++)
        {
            string Next() => i + 1 < args.Length ? args[++i] : throw new Usage($"{args[i]} needs a value");
            switch (args[i])
            {
                case "--feed": feed = Next(); break;
                case "--sdk": sdk = Next(); break;
                case "--work": work = Next(); break;
                case "--rid": rid = Next(); break;
                case "--runs": runs = int.TryParse(Next(), out var n) && n >= 1 ? n : throw new Usage("--runs needs a number >= 1"); break;
                case "--version": version = Next(); break;
                case "--release": release = true; break;
                case "--forbid": forbidArgs.Add(Next()); break;
                case "--window": window = Next() is "auto" or "on" or "off" ? args[i] : throw new Usage("--window auto|on|off"); break;
                case "--no-window": window = "off"; break;
                case "--no-uitests": uiTests = false; break;
                case "--results": results = Next(); break;
                case "--sources": sources = Next(); break;
                case "--sdk-version": sdkVersion = Next(); break;
                case "--min-free-gib": minFreeGiB = double.TryParse(Next(), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var g) ? g : throw new Usage("--min-free-gib needs a number"); break;
                case "--app-timeout": appTimeoutS = int.TryParse(Next(), out var t) && t > 0 ? t : throw new Usage("--app-timeout needs seconds"); break;
                case "--clean-work": cleanWork = true; break;
                case "--negative-app-package": negativeAppPackages.Add(Next()); break;
                case "--compare": compare = [Next(), Next()]; break;
                case "--out": compareOut = Next(); break;
                case "--pe-imports": peFile = Next(); break;
                case "-h": case "--help": Console.WriteLine(Help); return 0;
                default: throw new Usage($"unknown option {args[i]} (--help)");
            }
        }
        if (peFile is not null) { foreach (var d in PeImports(peFile)) Console.WriteLine(d); return 0; }
        if (compare is not null) return Compare(compare[0], compare[1], compareOut);
        return Verify(forbidArgs);
    }


    const string Help = "usage: dotnet run --file verify-consumer.cs -- [--feed DIR] [--sdk DIR] [--work DIR] [--rid RID] [--runs N] [--version V] [--release] [--forbid PATH]... [--window auto|on|off|--no-window] [--no-uitests] [--results DIR] [--min-free-gib N] [--app-timeout S] [--clean-work] [--negative-app-package ID]...\n       dotnet run --file verify-consumer.cs -- --compare RESULTS_A RESULTS_B [--out FILE]";

    // ---------------------------------------------------------------------------------------------------------------------------------
    static int Verify(List<string> forbidArgs)
    {
        here = sources ?? AppContext.GetData("EntryPointFileDirectoryPath") as string
            ?? throw new Usage("cannot tell where verify-consumer.cs lives; pass --sources <dir containing consumer/>");
        here = Full(here);
        if (!Directory.Exists(Path.Combine(here, "consumer", "app"))) throw new Usage($"{here} has no consumer/app (keep verify-consumer.cs next to consumer/)");
        var parent = Path.GetDirectoryName(here)!;
        if (File.Exists(Path.Combine(parent, "global.json")) && Directory.Exists(Path.Combine(parent, "src", "Gpx")) && File.Exists(Path.Combine(parent, "scripts", "locked.sh")))
            root = parent;

        if (root is not null)
        {
            // In the checkout: checkout-relative defaults, and heavy work only under the shared lock.
            if (Environment.GetEnvironmentVariable("GPX_IN_LOCK") != "1" && Environment.GetEnvironmentVariable("GPX_NO_LOCK") != "1")
                throw new Usage("run through scripts/locked.sh (shared heavy-work lock), or set GPX_NO_LOCK=1");
            if (feed.Length == 0) feed = Path.Combine(root, "artifacts", "packages");
            if (sdk.Length == 0) sdk = Path.Combine(root, ".tools", "dotnet-sdk-11.0.100");
            if (work.Length == 0) work = Path.Combine(Path.GetDirectoryName(root)!, "work");
            forbid.Add(root);
            var gj = Path.Combine(root, "global.json");
            var m = Regex.Match(File.ReadAllText(gj), "\"version\"\\s*:\\s*\"([0-9.]+)\"");
            if (m.Success) sdkVersion = m.Groups[1].Value;
        }
        else
        {
            if (feed.Length == 0) throw new Usage("--feed is required outside a GPUI.NET checkout");
            if (work.Length == 0) throw new Usage("--work is required outside a GPUI.NET checkout");
            // The SDK running this verifier: <dotnet root>/shared/Microsoft.NETCore.App/<ver>/ -> <dotnet root>.
            if (sdk.Length == 0) sdk = Path.GetFullPath(Path.Combine(RuntimeEnvironment.GetRuntimeDirectory(), "..", "..", ".."));
            forbid.Add(here);   // nothing may point back to where the verifier (and its consumer sources) came from
        }
        feed = Full(feed); sdk = Full(sdk); work = Full(work);
        if (!Directory.Exists(feed)) throw new Usage($"feed {feed} does not exist");
        if (!File.Exists(Path.Combine(sdk, "dotnet" + exe))) throw new Usage($"no dotnet{exe} in --sdk {sdk}");
        if (root is null && !SameDir(Path.GetDirectoryName(feed)!, here) && !IsUnder(feed, here)) forbid.Add(feed);
        forbid.AddRange(forbidArgs.Select(Full));
        if (os != "windows" && work.Any(char.IsWhiteSpace))
            throw new Usage($"--work '{work}' contains whitespace: Native AOT on macOS/Linux cannot build there (ILCompiler 11.0.0's Unix targets pass " +
                "NativeLibrary/runtime archive paths unquoted to clang, and MSBuild Exec probes break with such a TMPDIR); use a path without spaces " +
                "(evidence: results/N3/spaces-probe/README.txt)");
        foreach (var f in forbid)
            if (IsUnder(work, f)) throw new Usage($"--work {work} is inside forbidden path {f}: the leak scan would flag the work dir itself");
        if (rid.Length == 0) rid = hostRid;

        bool explicitVersion = version.Length > 0;
        if (!explicitVersion)
        {
            var v = Directory.GetFiles(feed, "Gpx.*.nupkg").Select(p => Path.GetFileName(p)).Select(n => GpxCoreFile.Match(n))
                .Where(m => m.Success).Select(m => m.Groups[1].Value).Order(StringComparer.Ordinal).FirstOrDefault();
            version = v ?? throw new Usage($"no Gpx.<version>.nupkg in {feed}");
        }
        if (!PackageVersion.IsMatch(version))
            throw new Usage($"'{version}' is not a valid package version (SemVer 2.0, lower-case labels, no +build metadata; packaging/version.sh)");
        if (release && (IsLocalVersion(version) || version.Contains("local", StringComparison.Ordinal)))
            throw new Usage($"--release refuses local version {version}");
        if (!release && !explicitVersion && !IsLocalVersion(version))
            throw new Usage($"the feed holds public version {version}: name it with --version {version} or pass --release");

        Directory.CreateDirectory(work);
        double freeGiB = new DriveInfo(os == "windows" ? Path.GetPathRoot(work)! : work).AvailableFreeSpace / 1024.0 / 1024 / 1024;
        if (freeGiB < minFreeGiB)
        {
            Console.Error.WriteLine($"verify-consumer: refusing, only {freeGiB:F1} GiB free at {work} (need >= {minFreeGiB} GiB; --min-free-gib)");
            return 3;
        }

        stamp = DateTime.UtcNow.ToString("yyyyMMdd'T'HHmmss'Z'", System.Globalization.CultureInfo.InvariantCulture);
        if (results.Length == 0) results = root is not null
            ? Path.Combine(root, "results", Environment.GetEnvironmentVariable("GPX_AGENT") is { Length: > 0 } a ? a : "N3", $"consumer-net-{stamp}")
            : Path.Combine(work, $"results-{stamp}");
        results = Full(results);
        Directory.CreateDirectory(results);
        summary = new StreamWriter(Path.Combine(results, "summary.txt"), false, new UTF8Encoding(false)) { AutoFlush = true, NewLine = "\n" };
        Say($"stamp {stamp} host {os}/{hostRid} rid {rid} version {version} runs {runs} feed {feed} sdk {sdk} work {work}");
        Say($"implementation dotnet ({Environment.Version}, {RuntimeInformation.OSDescription}); sdk-pin {sdkVersion}; forbid {string.Join(" | ", forbid)}");

        // Feed inventory + the RID's native assets (a feed packed on one OS must carry the natives every RID needs).
        var problems = FeedInventory(Path.Combine(results, "feed-inventory.txt"));
        if (problems.Count > 0)
        {
            foreach (var p in problems) Say("feed not usable for " + rid + ": " + p);
            Say("verify-consumer: setup error (feed) -> " + results);
            return 2;
        }

        int total = 0;
        for (int i = 1; i <= runs; i++) total += RunOne(i);

        var repro = new SortedDictionary<string, bool>(StringComparer.Ordinal);
        bool? aotSame = null, graphSame = null;
        if (runs >= 2)
        {
            foreach (var f in new[] { "restored-sha512.txt", "resolved-gpx.txt", "publish-files.txt", "warnings.txt" })
            {
                bool same = SameAcrossRuns(f);
                repro[f] = same;
                Say($"repro: {f} identical across {runs} runs: {(same ? "true" : "false")}");
                if (!same) total++;
            }
            graphSame = SameAcrossRuns("restore-graph-app.txt");
            Say($"repro (info): app restore graph (restore-graph-app.txt) identical across runs: {(graphSame.Value ? "true" : "false")}");
            aotSame = SameAcrossRuns("aot-sha256.txt");
            Say($"repro (info): AOT executable byte-identical across runs: {(aotSame.Value ? "true" : "false")} (not required: the work dir path differs per run)");
        }

        using (var w = JsonWriter(Path.Combine(results, "summary.json")))
        {
            w.W.WriteStartObject();
            w.W.WriteString("stamp", stamp); w.W.WriteString("host", $"{os}/{hostRid}"); w.W.WriteString("rid", rid); w.W.WriteString("version", version);
            w.W.WriteNumber("runs", runs); w.W.WriteNumber("failures", total); w.W.WriteString("verdict", total == 0 ? "OK" : "FAIL");
            w.W.WriteString("implementation", "dotnet");
            w.W.WriteStartObject("repro"); foreach (var (k, v) in repro) w.W.WriteBoolean(k, v); w.W.WriteEndObject();
            if (aotSame is bool s1) w.W.WriteBoolean("aotIdentical", s1);
            if (graphSame is bool s2) w.W.WriteBoolean("restoreGraphIdentical", s2);
            w.W.WriteString("feed", feed); w.W.WriteString("sdk", sdk); w.W.WriteString("work", work);
            w.W.WriteEndObject();
        }
        if (total == 0) { Say($"verify-consumer: OK ({runs} runs) -> {results}"); return 0; }
        Say($"verify-consumer: {total} failure(s) -> {results}");
        return 1;
    }

    static bool SameAcrossRuns(string f)
    {
        byte[]? first = null; bool same = true;
        for (int i = 1; i <= runs; i++)
        {
            var p = Path.Combine(results, "r" + i, f);
            var b = File.Exists(p) ? File.ReadAllBytes(p) : null;
            if (i == 1) first = b; else if (b is null || first is null || !b.AsSpan().SequenceEqual(first)) same = false;
        }
        return same && first is not null;
    }

    // ---------------------------------------------------------------------------------------------------------------------------------
    sealed class Run(int i, string w, string r, string l)
    {
        public readonly int I = i; public readonly string W = w, R = r, L = l;
        public int Fails;
        public readonly List<(string Kind, string Name, bool Ok, string? Extra)> Items = [];
        public void Step(string name, int rc)
        {
            Items.Add(("step", name, rc == 0, rc.ToString(System.Globalization.CultureInfo.InvariantCulture)));
            if (rc == 0) Say($"r{I} ok   {name}"); else { Say($"r{I} FAIL {name} (exit {rc})"); Fails++; }
        }
        public void Skip(string name, string reason) { Items.Add(("skip", name, true, reason)); Say($"r{I} skip {name}: {reason}"); }
        public void Check(string name, bool ok, string detail)
        {
            Items.Add(("check", name, ok, null));
            if (ok) Say($"r{I} ok   {name}: {detail}"); else { Say($"r{I} FAIL {name}: {detail}"); Fails++; }
        }
    }

    static int RunOne(int i)
    {
        string W = Path.Combine(work, $"consumer-{stamp}-r{i}"), R = Path.Combine(results, "r" + i), L = Path.Combine(W, "logs");
        // A container may mount its source feed at /feed. Don't give the private copy the
        // same suffix: the binary leak check would then flag NuGet's legitimate restore path.
        string feedDir = Path.Combine(W, PathComparer.Equals(Path.GetFileName(feed), "feed") ? "packages" : "feed");
        foreach (var d in new[] { R, L, feedDir, Path.Combine(W, "home"), Path.Combine(W, "tmp"), Path.Combine(W, "nuget"), Path.Combine(W, "nuget-http") })
            Directory.CreateDirectory(d);
        var run = new Run(i, W, R, L);

        foreach (var p in Directory.GetFiles(feed, "Gpx*.nupkg")) File.Copy(p, Path.Combine(feedDir, Path.GetFileName(p)), true);

        // The SDK must not live under a forbidden path (its own files would point back there): macOS always uses an APFS clone (no extra
        // disk); elsewhere it is copied only when it sits under a forbidden path.
        string DN = sdk;
        if (os == "mac") { RunTool("/bin/cp", ["-cR", sdk, Path.Combine(W, "sdk")], W, Path.Combine(L, "sdk-copy.log")); DN = Path.Combine(W, "sdk"); }
        else if (forbid.Any(f => IsUnder(sdk, f)))
        {
            if (os == "linux") RunTool("/bin/cp", ["-a", "--reflink=auto", sdk, Path.Combine(W, "sdk")], W, Path.Combine(L, "sdk-copy.log"));
            else CopyDir(sdk, Path.Combine(W, "sdk"));
            DN = Path.Combine(W, "sdk");
        }
        File.WriteAllText(Path.Combine(W, "nuget.config"), $"""
            <?xml version="1.0" encoding="utf-8"?>
            <configuration>
              <packageSources>
                <clear />
                <add key="gpx-local" value="{Xml(feedDir)}" />
                <add key="nuget.org" value="{NuGetOrg}" />
              </packageSources>
              <fallbackPackageFolders>
                <clear />
              </fallbackPackageFolders>
              <packageSourceMapping>
                <packageSource key="gpx-local"><package pattern="Gpx" /><package pattern="Gpx.*" /></packageSource>
                <packageSource key="nuget.org"><package pattern="*" /></packageSource>
              </packageSourceMapping>
            </configuration>

            """.ReplaceLineEndings("\n"));
        File.WriteAllText(Path.Combine(W, "global.json"), $"{{\n  \"sdk\": {{ \"version\": \"{sdkVersion}\", \"rollForward\": \"disable\", \"allowPrerelease\": false }}\n}}\n");

        var env = BaseEnv(W, DN);
        string dotnet = Path.Combine(DN, "dotnet" + exe);
        int Dn(string log, bool append, params string[] a) => Exec(dotnet, a, W, env, Path.Combine(L, log), append, 30 * 60);

        Dn("sdk-version.txt", false, "--version"); run.Step("sdk-version", LastRc);
        string sdkOut = File.ReadAllLines(Path.Combine(L, "sdk-version.txt")).Select(s => s.Trim()).LastOrDefault(s => s.Length > 0) ?? "";
        run.Check("sdk-pinned", sdkOut == sdkVersion, $"dotnet --version = {sdkOut}");
        Dn("nuget-config-paths.txt", false, "nuget", "config", "paths");   // info: the NuGet config files restore reads (recorded, not judged)
        run.Step("dotnet new console", Dn("new.log", false, "new", "console", "-n", "GpxConsumer", "-o", "app"));
        string appProj = Path.Combine("app", "GpxConsumer.csproj");
        foreach (var p in AppPackages)
            run.Step($"dotnet add package {p}", Dn("add-package.log", true, "add", appProj, "package", p, "--version", version));
        foreach (var p in negativeAppPackages)   // negative control only: the app must then fail the dev/test isolation checks
            run.Step($"dotnet add package {p} (negative control)", Dn("add-package.log", true, "add", appProj, "package", p, "--version", version));
        string appDir = Path.Combine(W, "app");
        File.Delete(Path.Combine(appDir, "Program.cs"));
        foreach (var f in Directory.GetFiles(Path.Combine(here, "consumer", "app"), "*.cs")) File.Copy(f, Path.Combine(appDir, Path.GetFileName(f)), true);
        File.WriteAllText(Path.Combine(appDir, "Directory.Build.props"), """
            <Project>
              <PropertyGroup>
                <PublishAot>true</PublishAot>
                <InvariantGlobalization>true</InvariantGlobalization>
                <GpxConsumerOs Condition="'$(GpxConsumerOs)' == '' and $([MSBuild]::IsOSPlatform('OSX'))">mac</GpxConsumerOs>
                <GpxConsumerOs Condition="'$(GpxConsumerOs)' == '' and $([MSBuild]::IsOSPlatform('Windows'))">windows</GpxConsumerOs>
                <GpxConsumerOs Condition="'$(GpxConsumerOs)' == ''">linux</GpxConsumerOs>
                <DefineConstants Condition="'$(GpxConsumerOs)' == 'mac'">$(DefineConstants);GPX_MAC</DefineConstants>
                <DefineConstants Condition="'$(GpxConsumerOs)' == 'windows'">$(DefineConstants);GPX_WINDOWS</DefineConstants>
                <DefineConstants Condition="'$(GpxConsumerOs)' == 'linux'">$(DefineConstants);GPX_LINUX</DefineConstants>
              </PropertyGroup>
            </Project>

            """.ReplaceLineEndings("\n"));
        File.WriteAllText(Path.Combine(appDir, "Directory.Build.targets"), "<Project />\n");
        CopyIfExists(Path.Combine(appDir, "GpxConsumer.csproj"), Path.Combine(R, "GpxConsumer.csproj"));

        // JIT build (RID-less, framework-dependent) + self-tests.
        run.Step("dotnet build (JIT)", Dn("build.log", false, "build", "app", "-c", "Release", "-m:4", "-nodeReuse:false"));
        string jit = Path.Combine(appDir, "bin", "Release", "net11.0", "GpxConsumer" + exe);
        SelfTests(run, "jit", jit, env);
        foreach (var j in SelfTestFiles(W, "jit"))
        {
            var na = JsonFact(j, "nativeAot");
            if (na == "false") run.Check($"{Path.GetFileNameWithoutExtension(j)} ran on JIT", true, "nativeAot=false");
            else run.Check($"{Path.GetFileNameWithoutExtension(j)} ran on JIT", false, "nativeAot fact not false");
        }

        // Compile check of the other platform branches against the packages (no run).
        foreach (var other in new[] { "mac", "windows", "linux" }.Where(o => o != os))
            run.Step($"compile check GPX_{other.ToUpperInvariant()} branch", Dn($"build-compilecheck-{other}.log", false, "build", "app", "-c", "Release", "-m:4", "-nodeReuse:false", "--no-restore",
                $"-p:GpxConsumerOs={other}", $"-p:IntermediateOutputPath=obj/cc-{other}/", $"-p:OutputPath=bin/cc-{other}/"));

        // Native AOT publish + self-tests.
        string pub = Path.Combine(W, "publish");
        run.Step($"dotnet publish (Native AOT {rid})", Dn("publish.log", false, "publish", "app", "-c", "Release", "-r", rid, "-m:4", "-nodeReuse:false", "-o", pub));
        string aot = Path.Combine(pub, "GpxConsumer" + exe);
        SelfTests(run, "aot", aot, env, macRenderers: ["metal"]);
        if (os == "mac")
        {
            string pubWgpu = Path.Combine(W, "publish-wgpu");
            run.Step($"dotnet publish (Native AOT {rid}, GpxWgpu=true)", Dn("publish-wgpu.log", false, "publish", "app", "-c", "Release", "-r", rid,
                "-p:GpxWgpu=true", "-p:IntermediateOutputPath=obj/pub-wgpu/", "-m:4", "-nodeReuse:false", "-o", pubWgpu));
            string aotWgpu = Path.Combine(pubWgpu, "GpxConsumer" + exe);
            long defaultBytes = File.Exists(aot) ? new FileInfo(aot).Length : 0;
            long wgpuBytes = File.Exists(aotWgpu) ? new FileInfo(aotWgpu).Length : 0;
            run.Check("opt-in GpxWgpu=true AOT binary exists and is larger than default Metal-only binary",
                File.Exists(aotWgpu) && File.Exists(aot) && wgpuBytes > defaultBytes,
                $"default={defaultBytes} bytes, wgpu={wgpuBytes} bytes");
            SelfTests(run, "aot-wgpu", aotWgpu, env, macRenderers: ["wgpu"]);
        }
        foreach (var j in SelfTestFiles(W, "aot"))
        {
            var na = JsonFact(j, "nativeAot");
            if (na == "true") run.Check($"{Path.GetFileNameWithoutExtension(j)} ran Native AOT", true, "nativeAot=true");
            else run.Check($"{Path.GetFileNameWithoutExtension(j)} ran Native AOT", false, "nativeAot fact not true");
        }

        // Gpx.Testing from a separate test project (dotnet new console + dotnet add package Gpx.Testing + dotnet add reference app).
        string utDir = Path.Combine(W, "uitests");
        if (uiTests)
        {
            run.Step("dotnet new console (uitests)", Dn("uitests-new.log", false, "new", "console", "-n", "GpxConsumer.UiTests", "-o", "uitests"));
            string utProj = Path.Combine("uitests", "GpxConsumer.UiTests.csproj");
            run.Step("dotnet add package Gpx.Testing (uitests)", Dn("uitests-add.log", false, "add", utProj, "package", "Gpx.Testing", "--version", version));
            run.Step("dotnet add reference app (uitests)", Dn("uitests-add.log", true, "add", utProj, "reference", appProj));
            File.Delete(Path.Combine(utDir, "Program.cs"));
            if (Directory.Exists(utDir))
            {
                foreach (var f in Directory.GetFiles(Path.Combine(here, "consumer", "uitests"), "*.cs")) File.Copy(f, Path.Combine(utDir, Path.GetFileName(f)), true);
                File.WriteAllText(Path.Combine(utDir, "Directory.Build.props"), "<Project>\n  <PropertyGroup>\n    <InvariantGlobalization>true</InvariantGlobalization>\n  </PropertyGroup>\n</Project>\n");
                File.WriteAllText(Path.Combine(utDir, "Directory.Build.targets"), "<Project />\n");
            }
            CopyIfExists(Path.Combine(utDir, "GpxConsumer.UiTests.csproj"), Path.Combine(R, "GpxConsumer.UiTests.csproj"));
            run.Step("dotnet build (uitests, JIT)", Dn("uitests-build.log", false, "build", "uitests", "-c", "Release", "-m:4", "-nodeReuse:false"));
            var utEnv = new Dictionary<string, string>(env, env.Comparer) { ["GPX_NO_ACTIVATE"] = "1" };
            run.Step("uitests run (Gpx.Testing, headless)", Exec(Path.Combine(utDir, "bin", "Release", "net11.0", "GpxConsumer.UiTests" + exe), [Path.Combine(W, "uitests-artifacts")], W, utEnv,
                Path.Combine(L, "uitests-run.log"), false, appTimeoutS));
            string ut = ReadLines(Path.Combine(L, "uitests-run.log")).LastOrDefault(s => s.StartsWith("== GpxConsumer.UiTests:", StringComparison.Ordinal)) ?? "";
            run.Check("Gpx.Testing consumer tests: 3 passed, 0 failed", ut == "== GpxConsumer.UiTests: 3 passed, 0 failed", ut.Length > 0 ? ut : "no summary line");
        }

        // Gpx.FSharp from an F# project (the only package with a third-party dependency, FSharp.Core).
        string fsDir = Path.Combine(W, "fsharp");
        if (uiTests)
        {
            run.Step("dotnet new console -lang F#", Dn("fsharp-new.log", false, "new", "console", "-lang", "F#", "-n", "GpxConsumer.FSharp", "-o", "fsharp"));
            string fsProj = Path.Combine("fsharp", "GpxConsumer.FSharp.fsproj");
            foreach (var p in new[] { "Gpx.FSharp", "Gpx.Kit", "Gpx.Testing" })
                run.Step($"dotnet add package {p} (F#)", Dn("fsharp-add.log", true, "add", fsProj, "package", p, "--version", version));
            if (Directory.Exists(fsDir))
            {
                File.Copy(Path.Combine(here, "consumer", "fsharp", "Program.fs"), Path.Combine(fsDir, "Program.fs"), true);
                foreach (var f in new[] { "Directory.Build.props", "Directory.Build.targets" }) CopyIfExists(Path.Combine(utDir, f), Path.Combine(fsDir, f));
            }
            CopyIfExists(Path.Combine(W, fsProj), Path.Combine(R, "GpxConsumer.FSharp.fsproj"));
            run.Step("dotnet build (F#, JIT)", Dn("fsharp-build.log", false, "build", "fsharp", "-c", "Release", "-m:4", "-nodeReuse:false"));
            run.Step("F# run (Gpx.FSharp, headless)", Exec(Path.Combine(fsDir, "bin", "Release", "net11.0", "GpxConsumer.FSharp" + exe), [], W, env,
                Path.Combine(L, "fsharp-run.log"), false, appTimeoutS));
            string fs = ReadLines(Path.Combine(L, "fsharp-run.log")).LastOrDefault(s => s.StartsWith("== GpxConsumer.FSharp:", StringComparison.Ordinal)) ?? "";
            run.Check("Gpx.FSharp consumer: 1 passed, 0 failed", fs == "== GpxConsumer.FSharp: 1 passed, 0 failed", fs.Length > 0 ? fs : "no summary line");
        }

        // ---- checks
        var logs = new List<string> { Path.Combine(L, "build.log"), Path.Combine(L, "publish.log") };
        if (File.Exists(Path.Combine(L, "publish-wgpu.log"))) logs.Add(Path.Combine(L, "publish-wgpu.log"));
        logs.AddRange(Directory.GetFiles(L, "build-compilecheck-*.log").Order(StringComparer.Ordinal));
        logs.Add(Path.Combine(L, "uitests-build.log"));
        logs.Add(Path.Combine(L, "fsharp-build.log"));
        var wall = logs.SelectMany(ReadLines).Where(s => s.Contains("warning", StringComparison.OrdinalIgnoreCase) && !Regex.IsMatch(s, @"^ *[0-9]+ Warning\(s\)"))
            .Select(s => Regex.Replace(s, @" \[[^\]]*\]$", "")).Distinct().Order(StringComparer.Ordinal).ToList();
        var wcoded = wall.Where(s => Regex.IsMatch(s, "warning [A-Z]+[0-9]+")).ToList();
        var wother = wall.Where(s => !Regex.IsMatch(s, "warning [A-Z]+[0-9]+") && s.Length > 0).ToList();
        WriteLines(Path.Combine(L, "warnings.txt"), wcoded); WriteLines(Path.Combine(L, "warnings-tool-uncoded.txt"), wother);
        int nil = wcoded.Count(s => Regex.IsMatch(s, "warning (IL[0-9]{4}|IL[0-9]{3}|AOT[0-9]+)"));
        run.Check("0 coded warnings (CS/IL/AOT/NU/MSB) in build + compile checks + Native AOT publish + uitests and F# builds", wcoded.Count == 0, $"{wcoded.Count} coded lines, IL/AOT: {nil}");
        if (wother.Count > 0) Say($"r{i} info uncoded tool warnings ({wother.Count}): {string.Join("|", wother.Take(3).Select(s => Cut(s.TrimStart(), 160)))}");

        if (File.Exists(aot)) run.Check("aot binary exists", true, $"{new FileInfo(aot).Length} bytes"); else run.Check("aot binary exists", false, $"{aot} missing");
        var pubFiles = Directory.Exists(pub) ? Directory.EnumerateFileSystemEntries(pub).Select(p => Path.GetFileName(p)!).Order(StringComparer.Ordinal).ToList() : [];
        WriteLines(Path.Combine(L, "publish-files.txt"), pubFiles);
        string wgpuLib = rid switch { "win-x64" => "wgpu_native.dll", "linux-x64" => "libwgpu_native.so", _ => "" };
        var allowed = new HashSet<string>(StringComparer.Ordinal) { "GpxConsumer" + exe, "GpxConsumer.dSYM", "GpxConsumer.dbg", "GpxConsumer.pdb" };
        if (rid.StartsWith("osx", StringComparison.Ordinal) || wgpuLib.Length == 0)
            run.Check("publish output is the executable only", pubFiles.All(allowed.Contains) && pubFiles.Contains("GpxConsumer" + exe), "files: " + string.Join(" ", pubFiles) + " ");
        else
        {
            allowed.Add(wgpuLib);
            run.Check("publish output is the executable + wgpu-native only", pubFiles.All(allowed.Contains) && pubFiles.Contains("GpxConsumer" + exe) && pubFiles.Contains(wgpuLib),
                "files: " + string.Join(" ", pubFiles) + " ");
        }
        if (File.Exists(aot)) NativeDependencies(run, aot);
        if (wgpuLib.Length > 0 && File.Exists(Path.Combine(pub, wgpuLib))) WgpuNativeDependencies(run, Path.Combine(pub, wgpuLib));

        foreach (var f in forbid)
        {
            var hits = ScanForPath([Path.Combine(appDir, "obj"), Path.Combine(appDir, "bin"), pub, Path.Combine(utDir, "obj"), Path.Combine(utDir, "bin"), Path.Combine(fsDir, "obj"), Path.Combine(fsDir, "bin")], f);
            run.Check($"no '{f}' in obj/ (project.assets.json, nuget.g.*), bin/, publish/ (app + uitests + F#)", hits.Count == 0, hits.Count == 0 ? "0 files" : string.Join(" ", hits));
        }
        var appAssets = Assets.Load(Path.Combine(appDir, "obj", "project.assets.json"));
        var required = new HashSet<string>(PathComparer) { NormDir(feedDir), NuGetOrg };
        var allowedSources = new HashSet<string>(required, PathComparer);
        // The .NET SDK adds its own <sdk>/library-packs directory via RestoreAdditionalProjectSources on Windows installers.
        string sdkLibraryPacks = Path.Combine(DN, "library-packs");
        if (Directory.Exists(sdkLibraryPacks)) allowedSources.Add(NormDir(sdkLibraryPacks));
        bool srcOk = appAssets is not null
            && required.All(r => appAssets.Sources.Any(s => PathComparer.Equals(NormDir(s), r)))
            && appAssets.Sources.All(s => allowedSources.Contains(NormDir(s)));
        run.Check("restore sources = the copied local feed + nuget.org only", srcOk, appAssets is null ? "no project.assets.json" : "sources: " + string.Join(" ", appAssets.Sources));
        var resolved = appAssets?.Libraries.Where(l => l.Id.StartsWith("Gpx", StringComparison.Ordinal)).Select(l => $"\"{l.Id}/{l.Version}\"").Order(StringComparer.Ordinal).ToList() ?? [];
        WriteLines(Path.Combine(L, "resolved-gpx.txt"), resolved);
        run.Check($"resolved Gpx packages are all {version}", resolved.Count > 0 && resolved.All(s => s.EndsWith($"/{version}\"", StringComparison.Ordinal)), string.Join(" ", resolved) + " ");
        var appDev = appAssets?.Libraries.Where(l => l.Id is "Gpx.DevTools" or "Gpx.Testing").Select(l => $"\"{l.Id}/{l.Version}\"").ToList() ?? [];
        run.Check("app restore graph (project.assets.json) has no Gpx.DevTools / Gpx.Testing", appAssets is not null && appDev.Count == 0, appDev.Count == 0 ? (appAssets is null ? "no project.assets.json" : "none") : string.Join(" ", appDev));
        if (appAssets is not null) WriteLines(Path.Combine(L, "restore-graph-app.txt"), appAssets.Libraries.Select(l => $"{l.Id}/{l.Version} {l.Type} {l.Sha512}"));
        if (uiTests)
        {
            var utAssets = Assets.Load(Path.Combine(utDir, "obj", "project.assets.json"));
            var utRes = utAssets?.Libraries.Where(l => l.Id == "Gpx.Testing").Select(l => $"\"{l.Id}/{l.Version}\"").ToList() ?? [];
            bool fromFeed = utAssets is not null && utAssets.Sources.Any(s => PathComparer.Equals(NormDir(s), NormDir(feedDir)));
            run.Check($"uitests resolved Gpx.Testing {version} from the local feed", utRes.Count == 1 && utRes[0] == $"\"Gpx.Testing/{version}\"" && fromFeed, utRes.Count == 0 ? "none" : string.Join(" ", utRes) + " ");
            if (utAssets is not null) WriteLines(Path.Combine(L, "restore-graph-uitests.txt"), utAssets.Libraries.Select(l => $"{l.Id}/{l.Version} {l.Type} {l.Sha512}"));
            string utDll = Path.Combine(utDir, "bin", "Release", "net11.0", "GpxConsumer.UiTests.dll");
            int refs = File.Exists(utDll) ? CountOccurrences(File.ReadAllBytes(utDll), Encoding.UTF8.GetBytes("Gpx.Testing")) : 0;
            run.Check("positive control: the uitests assembly does reference Gpx.Testing", refs > 0, $"{refs} matching lines");
        }
        var dev = File.Exists(aot) ? FindNames(File.ReadAllBytes(aot), DevNames) : [];
        run.Check("AOT binary contains no Gpx.DevTools / Gpx.Testing (names + UiSession/LocatorAssertions/ActionabilityTimeoutException)",
            File.Exists(aot) && dev.Count == 0, dev.Count == 0 ? (File.Exists(aot) ? "none found" : "no AOT binary") : string.Join(" ", dev) + " ");

        // Records for the run-to-run comparison.
        var nugetDir = Path.Combine(W, "nuget");
        WriteLines(Path.Combine(L, "restored-sha512.txt"), Directory.GetDirectories(nugetDir, "gpx*")
            .SelectMany(d => Directory.GetFiles(d, "*.nupkg.sha512", SearchOption.AllDirectories))
            .Select(f => Path.GetRelativePath(nugetDir, f).Replace('\\', '/') + " " + File.ReadAllText(f).Trim()).Order(StringComparer.Ordinal));
        if (File.Exists(aot)) File.WriteAllText(Path.Combine(L, "aot-sha256.txt"), Sha256(aot) + "\n");

        foreach (var f in Directory.GetFiles(L)) if (f.EndsWith(".txt", StringComparison.Ordinal) || f.EndsWith(".log", StringComparison.Ordinal)) File.Copy(f, Path.Combine(R, Path.GetFileName(f)), true);
        foreach (var f in Directory.GetFiles(W, "selftest-*.json")) File.Copy(f, Path.Combine(R, Path.GetFileName(f)), true);
        var uta = Path.Combine(W, "uitests-artifacts");
        if (Directory.Exists(uta)) WriteLines(Path.Combine(R, "uitests-artifacts.txt"), Directory.GetFiles(uta, "*", SearchOption.AllDirectories).Select(f => Path.GetRelativePath(W, f).Replace('\\', '/')).Order(StringComparer.Ordinal));
        foreach (var j in Directory.GetFiles(W, "selftest-*.json").Order(StringComparer.Ordinal))
        {
            var (ok, passed, tot) = JsonCounts(j);
            Say($"r{i} selftest {Path.GetFileNameWithoutExtension(j)}: ok={ok} {passed}/{tot} checks, nativeAot={JsonFact(j, "nativeAot")} renderer={JsonFact(j, "renderer")}");
        }
        using (var jw = JsonWriter(Path.Combine(R, "result.json")))
        {
            var w = jw.W;
            w.WriteStartObject(); w.WriteNumber("run", i); w.WriteString("work", W); w.WriteNumber("failures", run.Fails);
            w.WriteStartArray("items");
            foreach (var (kind, name, ok, extra) in run.Items)
            {
                w.WriteStartObject();
                if (kind == "step") { w.WriteString("step", name); w.WriteNumber("exit", int.Parse(extra!, System.Globalization.CultureInfo.InvariantCulture)); }
                else if (kind == "skip") { w.WriteString("step", name); w.WriteString("skipped", extra); }
                else { w.WriteString("check", name); w.WriteBoolean("ok", ok); }
                w.WriteEndObject();
            }
            w.WriteEndArray(); w.WriteEndObject();
        }
        Say($"r{i} done: {run.Fails} failure(s); work dir {W}");
        if (cleanWork)
        {
            try { Directory.Delete(W, true); Say($"r{i} info --clean-work: removed {W}"); }
            catch (Exception e) { Say($"r{i} info --clean-work: could not remove {W}: {e.Message}"); }
        }
        return run.Fails;
    }

    // Self-tests: headless everywhere; a real window per renderer of the host where a desktop exists (recorded skip with the reason otherwise).
    static void SelfTests(Run run, string label, string exePath, Dictionary<string, string> env, string[]? macRenderers = null)
    {
        run.Step($"{label} self-test headless", Exec(exePath, ["--self-test", "--headless", "--out", Path.Combine(run.W, $"selftest-{label}-headless.json")], run.W, env,
            Path.Combine(run.L, $"run-{label}-headless.log"), false, appTimeoutS));
        string[] renderers = os switch
        {
            "mac" => macRenderers ?? ["metal", "wgpu"],
            "windows" when Environment.GetEnvironmentVariable("GPX_TEST_D3D11") == "1" => ["wgpu", "d3d11", "software"],
            _ => ["wgpu", "software"],
        };
        string? noDesktop = window == "off" ? "--no-window" : window == "on" ? null : NoDesktopReason();
        foreach (var rr in renderers)
        {
            string name = $"{label} self-test window {rr}";
            if (noDesktop is not null) { run.Skip(name, noDesktop); continue; }
            var wenv = new Dictionary<string, string>(env, env.Comparer) { ["GPX_NO_ACTIVATE"] = "1", ["GPX_RENDERER"] = rr };
            if (os == "linux")
                foreach (var k in new[] { "DISPLAY", "WAYLAND_DISPLAY", "WAYLAND_SOCKET", "GPX_LINUX_BACKEND", "GPX_WAYLAND_CLIENT_LIB", "GPX_WAYLAND_CURSOR_LIB", "XDG_RUNTIME_DIR", "XAUTHORITY", "XDG_SESSION_TYPE", "DBUS_SESSION_BUS_ADDRESS" })
                    if (Environment.GetEnvironmentVariable(k) is { Length: > 0 } v) wenv[k] = v;
            if (os == "linux" && !wenv.ContainsKey("XAUTHORITY") && Environment.GetEnvironmentVariable("HOME") is { Length: > 0 } h && File.Exists(Path.Combine(h, ".Xauthority")))
                wenv["XAUTHORITY"] = Path.Combine(h, ".Xauthority");   // HOME is private in the child, so point X11 at the caller's cookie
            run.Step(name, Exec(exePath, ["--self-test", "--out", Path.Combine(run.W, $"selftest-{label}-window-{rr}.json")], run.W, wenv,
                Path.Combine(run.L, $"run-{label}-window-{rr}.log"), false, appTimeoutS));
        }
    }

    static string? NoDesktopReason()
    {
        if (os == "windows")
            return Process.GetCurrentProcess().SessionId == 0
                ? "no interactive desktop: Windows session 0 (SSH/service); run from the logged-on console session for the window self-tests" : null;
        if (os == "linux")
            return string.IsNullOrEmpty(Environment.GetEnvironmentVariable("WAYLAND_DISPLAY"))
                && string.IsNullOrEmpty(Environment.GetEnvironmentVariable("WAYLAND_SOCKET"))
                && string.IsNullOrEmpty(Environment.GetEnvironmentVariable("DISPLAY"))
                ? "no desktop: neither WAYLAND_DISPLAY nor DISPLAY is set" : null;
        return null;   // macOS: verify-consumer runs in the logged-on GUI session (background windows, GPX_NO_ACTIVATE=1)
    }

    static void NativeDependencies(Run run, string aot)
    {
        if (os == "mac")
        {
            var log = Path.Combine(run.L, "otool-raw.txt");
            RunTool("/usr/bin/otool", ["-L", aot], run.W, log);
            var deps = ReadLines(log).Skip(1).Select(s => s.Trim().Split(' ')[0]).Where(s => s.Length > 0).ToList();
            WriteLines(Path.Combine(run.L, "otool-L.txt"), deps);
            var nonsys = deps.Where(d => !d.StartsWith("/usr/lib/", StringComparison.Ordinal) && !d.StartsWith("/System/Library/", StringComparison.Ordinal)).ToList();
            run.Check("AOT binary links system libraries only (otool -L)", deps.Count > 0 && nonsys.Count == 0, $"{deps.Count} deps" + (nonsys.Count > 0 ? ", non-system: " + string.Join(" ", nonsys) : ""));
        }
        else if (os == "windows")
        {
            List<string> deps;
            try { deps = PeImports(aot); } catch (Exception e) { deps = []; Say($"r{run.I} info PE import parse failed: {e.Message}"); }
            WriteLines(Path.Combine(run.L, "pe-imports.txt"), deps);
            var sys = Environment.SystemDirectory;
            var nonsys = deps.Select(d => d.Replace(" (delay)", "", StringComparison.Ordinal))
                .Where(d => !d.StartsWith("api-ms-win-", StringComparison.OrdinalIgnoreCase) && !d.StartsWith("ext-ms-", StringComparison.OrdinalIgnoreCase) && !File.Exists(Path.Combine(sys, d))).ToList();
            run.Check("AOT binary imports system DLLs only (PE import table)", deps.Count > 0 && nonsys.Count == 0, $"{deps.Count} imports" + (nonsys.Count > 0 ? ", non-system: " + string.Join(" ", nonsys) : ""));
        }
        else
        {
            var log = Path.Combine(run.L, "ldd.txt");
            RunTool("ldd", [aot], run.W, log);
            var lines = ReadLines(log).Select(s => s.Trim()).Where(s => s.Length > 0).ToList();
            Say($"r{run.I} info ldd: {string.Join(" ", lines.Select(s => s.Split(' ')[0]))}");
            var missing = lines.Where(s => s.Contains("not found", StringComparison.Ordinal)).ToList();
            run.Check("AOT binary's linked libraries all resolve (ldd)", lines.Count > 0 && missing.Count == 0, missing.Count == 0 ? $"{lines.Count} entries" : "not found: " + string.Join(" | ", missing));
        }
    }

    // wgpu-native is loaded at run time (not in the executable's imports), so its own dependencies are checked separately. Windows: the
    // official wgpu_native.dll imports VCRUNTIME140.dll (Visual C++ 2015-2022 runtime), which a bare Windows install may not have.
    static void WgpuNativeDependencies(Run run, string lib)
    {
        if (os == "windows")
        {
            List<string> deps;
            try { deps = PeImports(lib); } catch (Exception e) { deps = []; Say($"r{run.I} info PE import parse failed: {e.Message}"); }
            WriteLines(Path.Combine(run.L, "pe-imports-wgpu.txt"), deps);
            var sys = Environment.SystemDirectory;
            var missing = deps.Select(d => d.Replace(" (delay)", "", StringComparison.Ordinal))
                .Where(d => !d.StartsWith("api-ms-win-", StringComparison.OrdinalIgnoreCase) && !d.StartsWith("ext-ms-", StringComparison.OrdinalIgnoreCase) && !File.Exists(Path.Combine(sys, d))).ToList();
            var vc = deps.Where(d => d.StartsWith("VCRUNTIME", StringComparison.OrdinalIgnoreCase) || d.StartsWith("MSVCP", StringComparison.OrdinalIgnoreCase)).ToList();
            run.Check("wgpu-native DLL imports resolve on this host (PE import table)", deps.Count > 0 && missing.Count == 0,
                $"{deps.Count} imports" + (vc.Count > 0 ? $", needs the VC++ runtime ({string.Join(" ", vc)})" : "") + (missing.Count > 0 ? ", missing: " + string.Join(" ", missing) : ""));
        }
        else if (os == "linux")
        {
            var log = Path.Combine(run.L, "ldd-wgpu.txt");
            RunTool("ldd", [lib], run.W, log);
            var lines = ReadLines(log).Select(s => s.Trim()).Where(s => s.Length > 0).ToList();
            var missing = lines.Where(s => s.Contains("not found", StringComparison.Ordinal)).ToList();
            run.Check("wgpu-native library's linked libraries all resolve (ldd)", lines.Count > 0 && missing.Count == 0, missing.Count == 0 ? $"{lines.Count} entries" : "not found: " + string.Join(" | ", missing));
        }
    }

    // ---------------------------------------------------------------------------------------------------------------------------------
    // Feed inventory: per package, the RIDs it carries natives for. Returns problems that make the feed unusable for the target RID.
    static List<string> FeedInventory(string outPath)
    {
        var problems = new List<string>();
        var lines = new List<string>();
        var natives = new Dictionary<string, SortedSet<string>>(StringComparer.Ordinal);
        foreach (var p in Directory.GetFiles(feed, "Gpx*.nupkg").Order(StringComparer.Ordinal))
        {
            var id = PackageFileVersion.Replace(Path.GetFileName(p), "");
            var set = new SortedSet<string>(StringComparer.Ordinal);
            using var zip = ZipFile.OpenRead(p);
            foreach (var e in zip.Entries.Select(e => e.FullName).Order(StringComparer.Ordinal))
            {
                if (e.StartsWith("runtimes/", StringComparison.Ordinal) || e.StartsWith("staticlib/", StringComparison.Ordinal) || e.StartsWith("buildTransitive/", StringComparison.Ordinal))
                    lines.Add($"{id} {e}");
                var m = Regex.Match(e, @"^(runtimes|staticlib)/([^/]+)/(native/)?[^/]+$");
                if (m.Success) set.Add($"{m.Groups[2].Value}:{m.Groups[1].Value}/{Path.GetFileName(e)}");
            }
            natives[id] = set;
            lines.Add($"{id} sha256 {Sha256(p)}");
        }
        WriteLines(outPath, lines);
        Say("feed: " + natives.Count + " packages; native assets: " + string.Join("; ", natives.Where(kv => kv.Value.Count > 0).Select(kv => kv.Key + " " + string.Join(" ", kv.Value))));
        // What each RID needs from the packages it references (only checked for packages present in the feed: a missing package is a
        // restore failure the run itself reports).
        var need = new List<(string Id, string Asset)>();
        switch (rid)
        {
            case "osx-arm64":
                need.Add(("Gpx.Platform.Mac", "osx-arm64:runtimes/libgpx_native.dylib")); need.Add(("Gpx.Platform.Mac", "osx-arm64:staticlib/libgpx_native.a"));
                need.Add(("Gpx.Renderer.Wgpu", "osx-arm64:runtimes/libwgpu_native.dylib")); need.Add(("Gpx.Renderer.Wgpu", "osx-arm64:staticlib/libwgpu_native.a")); break;
            case "win-x64": need.Add(("Gpx.Renderer.Wgpu", "win-x64:runtimes/wgpu_native.dll")); break;
            case "linux-x64": need.Add(("Gpx.Renderer.Wgpu", "linux-x64:runtimes/libwgpu_native.so")); break;
            default: problems.Add($"no package in this feed carries native assets for {rid} (shipped RIDs: osx-arm64, win-x64, linux-x64)"); break;
        }
        foreach (var (id, asset) in need)
            if (natives.TryGetValue(id, out var have) && !have.Contains(asset)) problems.Add($"{id} lacks {asset}");
        return problems;
    }

    // ---------------------------------------------------------------------------------------------------------------------------------
    // --compare: verdict maps of two results dirs: per-run steps/checks, repro, overall.
    static int Compare(string a, string b, string? outPath)
    {
        var va = Verdicts(Full(a)); var vb = Verdicts(Full(b));
        var lines = new List<string> { $"compare A={Full(a)}", $"        B={Full(b)}" };
        int diff = 0, same = 0;
        foreach (var k in va.Keys.Union(vb.Keys).Order(StringComparer.Ordinal))
        {
            bool inA = va.TryGetValue(k, out var x), inB = vb.TryGetValue(k, out var y);
            if (inA && inB && x == y) { same++; lines.Add($"same    {x,-5} {k}"); }
            else { diff++; lines.Add($"DIFF    A={(inA ? x : "(absent)")} B={(inB ? y : "(absent)")} {k}"); }
        }
        lines.Add($"verdict keys: A {va.Count}, B {vb.Count}; identical {same}; different or one-sided {diff}");
        lines.Add(diff == 0 ? "compare: SAME VERDICTS" : "compare: VERDICTS DIFFER");
        foreach (var l in lines) Console.WriteLine(l);
        if (outPath is not null) WriteLines(outPath, lines);
        return diff == 0 ? 0 : 1;
    }

    static SortedDictionary<string, string> Verdicts(string dir)
    {
        var v = new SortedDictionary<string, string>(StringComparer.Ordinal);
        foreach (var rd in Directory.GetDirectories(dir, "r*").Where(d => Regex.IsMatch(Path.GetFileName(d), @"^r[0-9]+$")))
        {
            var rj = Path.Combine(rd, "result.json");
            if (!File.Exists(rj)) continue;
            using var doc = JsonDocument.Parse(File.ReadAllBytes(rj));
            string run = Path.GetFileName(rd);
            foreach (var it in doc.RootElement.GetProperty("items").EnumerateArray())
            {
                if (it.TryGetProperty("check", out var c)) v[$"{run} check {c.GetString()}"] = it.GetProperty("ok").GetBoolean() ? "pass" : "fail";
                else if (it.TryGetProperty("step", out var s))
                    v[$"{run} step  {s.GetString()}"] = it.TryGetProperty("skipped", out _) ? "skip" : it.GetProperty("exit").GetInt32() == 0 ? "pass" : "fail";
            }
        }
        var sj = Path.Combine(dir, "summary.json");
        bool haveRepro = false;
        if (File.Exists(sj))
        {
            using var doc = JsonDocument.Parse(File.ReadAllBytes(sj));
            if (doc.RootElement.TryGetProperty("repro", out var rp))
                foreach (var p in rp.EnumerateObject()) { v[$"repro {p.Name}"] = p.Value.GetBoolean() ? "pass" : "fail"; haveRepro = true; }
            v["overall"] = doc.RootElement.GetProperty("failures").GetInt32() == 0 ? "OK" : "FAIL";
        }
        var st = Path.Combine(dir, "summary.txt");
        if (!haveRepro && File.Exists(st))   // older results without "repro" in summary.json
            foreach (var l in File.ReadLines(st))
                if (Regex.Match(l, @"repro: (\S+) identical across [0-9]+ runs: (true|false)") is { Success: true } m) v[$"repro {m.Groups[1].Value}"] = m.Groups[2].Value == "true" ? "pass" : "fail";
        return v;
    }

    // ---------------------------------------------------------------------------------------------------------------------------------
    // Helpers
    static int LastRc;

    static Dictionary<string, string> BaseEnv(string W, string DN)
    {
        var cmp = os == "windows" ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
        string home = Path.Combine(W, "home"), tmp = Path.Combine(W, "tmp");
        var e = new Dictionary<string, string>(cmp)
        {
            ["HOME"] = home, ["TMPDIR"] = tmp, ["DOTNET_ROOT"] = DN, ["DOTNET_CLI_HOME"] = home,
            ["NUGET_PACKAGES"] = Path.Combine(W, "nuget"), ["NUGET_HTTP_CACHE_PATH"] = Path.Combine(W, "nuget-http"),
            ["DOTNET_CLI_TELEMETRY_OPTOUT"] = "1", ["DOTNET_NOLOGO"] = "1", ["DOTNET_SKIP_FIRST_TIME_EXPERIENCE"] = "1", ["DOTNET_MULTILEVEL_LOOKUP"] = "0",
            ["DOTNET_GENERATE_ASPNET_CERTIFICATE"] = "false", ["DOTNET_CLI_WORKLOAD_UPDATE_NOTIFY_DISABLE"] = "1", ["DOTNET_CLI_UI_LANGUAGE"] = "en",
            ["DOTNET_CLI_USE_MSBUILD_SERVER"] = "0", ["UseSharedCompilation"] = "false", ["LANG"] = "C", ["LC_ALL"] = "C",
        };
        if (os == "mac") e["PATH"] = $"{DN}:/usr/bin:/bin:/usr/sbin:/sbin";
        else if (os == "linux") e["PATH"] = $"{DN}:/usr/local/bin:/usr/bin:/bin:/usr/sbin:/sbin";
        else
        {
            // Windows: what the SDK, MSBuild and the Native AOT linker lookup (vswhere/findvcvarsall.bat via cmd) need; nothing else.
            foreach (var k in new[] { "SystemRoot", "windir", "SystemDrive", "ComSpec", "PATHEXT", "ProgramFiles", "ProgramFiles(x86)", "ProgramW6432", "ProgramData",
                         "CommonProgramFiles", "CommonProgramFiles(x86)", "CommonProgramW6432", "ALLUSERSPROFILE", "PUBLIC", "NUMBER_OF_PROCESSORS",
                         "PROCESSOR_ARCHITECTURE", "PROCESSOR_IDENTIFIER", "PROCESSOR_LEVEL", "PROCESSOR_REVISION", "OS", "COMPUTERNAME", "USERNAME", "USERDOMAIN" })
                if (Environment.GetEnvironmentVariable(k) is { Length: > 0 } v) e[k] = v;
            string sr = e.TryGetValue("SystemRoot", out var s) ? s : @"C:\Windows";
            e["TEMP"] = tmp; e["TMP"] = tmp; e["USERPROFILE"] = home;
            e["APPDATA"] = Path.Combine(home, "AppData", "Roaming"); e["LOCALAPPDATA"] = Path.Combine(home, "AppData", "Local");
            Directory.CreateDirectory(e["APPDATA"]); Directory.CreateDirectory(e["LOCALAPPDATA"]);
            e["PATH"] = string.Join(';', DN, Path.Combine(sr, "System32"), sr, Path.Combine(sr, "System32", "Wbem"));
        }
        return e;
    }

    static int Exec(string file, IEnumerable<string> args, string cwd, Dictionary<string, string> env, string log, bool append, int timeoutS)
    {
        var psi = new ProcessStartInfo(file) { WorkingDirectory = cwd, UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true, RedirectStandardInput = true };
        foreach (var a in args) psi.ArgumentList.Add(a);
        psi.Environment.Clear();
        foreach (var (k, v) in env) psi.Environment[k] = v;
        using var sw = new StreamWriter(new FileStream(log, append ? FileMode.Append : FileMode.Create, FileAccess.Write, FileShare.Read), new UTF8Encoding(false)) { AutoFlush = true, NewLine = "\n" };
        var gate = new object();
        using var p = new Process { StartInfo = psi };
        p.OutputDataReceived += (_, e) => { if (e.Data is not null) lock (gate) sw.WriteLine(e.Data); };
        p.ErrorDataReceived += (_, e) => { if (e.Data is not null) lock (gate) sw.WriteLine(e.Data); };
        try { p.Start(); }
        catch (Exception e) { lock (gate) sw.WriteLine($"[verify-consumer] cannot start {file}: {e.Message}"); return LastRc = 127; }
        p.StandardInput.Close();
        p.BeginOutputReadLine(); p.BeginErrorReadLine();
        if (!p.WaitForExit(TimeSpan.FromSeconds(timeoutS)))
        {
            try { p.Kill(entireProcessTree: true); } catch (InvalidOperationException) { }
            p.WaitForExit();
            lock (gate) sw.WriteLine($"[verify-consumer] killed after {timeoutS} s (time limit)");
            return LastRc = 124;
        }
        p.WaitForExit();
        return LastRc = p.ExitCode;
    }

    static int RunTool(string file, string[] args, string cwd, string log)
    {
        var env = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var k in new[] { "PATH", "SystemRoot", "windir", "LANG", "LC_ALL" }) if (Environment.GetEnvironmentVariable(k) is { Length: > 0 } v) env[k] = v;
        if (!env.ContainsKey("PATH")) env["PATH"] = "/usr/bin:/bin";
        return Exec(file, args, cwd, env, log, false, 30 * 60);
    }

    static string Full(string p) => Path.TrimEndingDirectorySeparator(Path.GetFullPath(p));
    static StringComparer PathComparer => OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
    static string NormDir(string s) => s.StartsWith("http", StringComparison.OrdinalIgnoreCase) ? s : Full(s);
    static bool SameDir(string a, string b) => PathComparer.Equals(Full(a), Full(b));
    static bool IsUnder(string path, string dir)
    {
        string p = Full(path), d = Full(dir);
        var c = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        return p.Equals(d, c) || p.StartsWith(d + Path.DirectorySeparatorChar, c) || p.StartsWith(d + '/', c);
    }
    static string Xml(string s) => System.Security.SecurityElement.Escape(s) ?? s;
    static string Cut(string s, int n) => s.Length <= n ? s : s[..n];
    static IEnumerable<string> ReadLines(string p) => File.Exists(p) ? File.ReadAllLines(p) : [];
    static void WriteLines(string p, IEnumerable<string> lines)
    {
        var sb = new StringBuilder();
        foreach (var l in lines) sb.Append(l).Append('\n');
        File.WriteAllText(p, sb.ToString(), new UTF8Encoding(false));
    }
    static void CopyIfExists(string from, string to) { if (File.Exists(from)) File.Copy(from, to, true); }
    static void CopyDir(string from, string to)
    {
        Directory.CreateDirectory(to);
        foreach (var d in Directory.GetDirectories(from, "*", SearchOption.AllDirectories)) Directory.CreateDirectory(Path.Combine(to, Path.GetRelativePath(from, d)));
        foreach (var f in Directory.GetFiles(from, "*", SearchOption.AllDirectories)) File.Copy(f, Path.Combine(to, Path.GetRelativePath(from, f)), true);
    }
    static string Sha256(string p) { using var s = File.OpenRead(p); return Convert.ToHexStringLower(SHA256.HashData(s)); }
    static void Say(string msg)
    {
        var line = "[consumer] " + msg;
        Console.Error.WriteLine(line);
        summary?.WriteLine(line);
    }

    sealed class JsonOut : IDisposable
    {
        readonly string _path;
        readonly MemoryStream _ms = new();
        public readonly Utf8JsonWriter W;
        public JsonOut(string path)
        {
            _path = path;
            W = new Utf8JsonWriter(_ms, new JsonWriterOptions { Indented = false, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping });
        }
        public void Dispose() { W.Flush(); W.Dispose(); _ms.WriteByte((byte)'\n'); File.WriteAllBytes(_path, _ms.ToArray()); }
    }
    static JsonOut JsonWriter(string path) => new(path);

    static IEnumerable<string> SelfTestFiles(string W, string label) => Directory.GetFiles(W, $"selftest-{label}-*.json").Order(StringComparer.Ordinal);
    static string JsonFact(string path, string key)
    {
        try { using var d = JsonDocument.Parse(File.ReadAllBytes(path)); return d.RootElement.TryGetProperty(key, out var v) ? v.ToString() : ""; }
        catch (JsonException) { return ""; }
    }
    static (string Ok, int Passed, int Total) JsonCounts(string path)
    {
        try
        {
            using var d = JsonDocument.Parse(File.ReadAllBytes(path));
            var r = d.RootElement;
            return (r.GetProperty("ok").GetBoolean() ? "true" : "false", r.GetProperty("passed").GetInt32(), r.GetProperty("total").GetInt32());
        }
        catch (Exception e) when (e is JsonException or KeyNotFoundException or InvalidOperationException) { return ("?", 0, 0); }
    }

    sealed record Lib(string Id, string Version, string Type, string Sha512);
    sealed class Assets
    {
        public List<string> Sources = [];
        public List<Lib> Libraries = [];
        public static Assets? Load(string path)
        {
            if (!File.Exists(path)) return null;
            using var d = JsonDocument.Parse(File.ReadAllBytes(path));
            var a = new Assets();
            if (d.RootElement.TryGetProperty("project", out var pr) && pr.TryGetProperty("restore", out var rs) && rs.TryGetProperty("sources", out var src))
                a.Sources = [.. src.EnumerateObject().Select(p => p.Name)];
            if (d.RootElement.TryGetProperty("libraries", out var libs))
                foreach (var l in libs.EnumerateObject())
                {
                    int slash = l.Name.IndexOf('/');
                    a.Libraries.Add(new Lib(l.Name[..slash], l.Name[(slash + 1)..], l.Value.TryGetProperty("type", out var t) ? t.GetString() ?? "" : "",
                        l.Value.TryGetProperty("sha512", out var h) ? h.GetString() ?? "" : ""));
                }
            a.Libraries.Sort((x, y) => string.CompareOrdinal(x.Id + "/" + x.Version, y.Id + "/" + y.Version));
            return a;
        }
    }

    // Binary-safe search for a path: as written, with '/' separators and JSON-escaped ('\\'), each as UTF-8 and UTF-16LE; ASCII case-
    // insensitive on Windows.
    static List<string> ScanForPath(IEnumerable<string> roots, string path)
    {
        bool ci = OperatingSystem.IsWindows();
        var variants = new HashSet<string>(StringComparer.Ordinal) { path, path.Replace('\\', '/'), path.Replace("\\", "\\\\", StringComparison.Ordinal) };
        var pats = variants.SelectMany(v => new[] { Encoding.UTF8.GetBytes(ci ? v.ToLowerInvariant() : v), Encoding.Unicode.GetBytes(ci ? v.ToLowerInvariant() : v) }).ToList();
        var hits = new List<string>();
        foreach (var r in roots.Where(Directory.Exists))
            foreach (var f in Directory.EnumerateFiles(r, "*", new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = 0, IgnoreInaccessible = false }).Order(StringComparer.Ordinal))
            {
                var bytes = File.ReadAllBytes(f);
                if (ci) for (int k = 0; k < bytes.Length; k++) if (bytes[k] is >= (byte)'A' and <= (byte)'Z') bytes[k] = (byte)(bytes[k] + 32);
                if (pats.Any(p => bytes.AsSpan().IndexOf(p) >= 0)) hits.Add(f);
            }
        return hits;
    }

    static List<string> FindNames(byte[] bytes, string[] names) =>
        [.. names.Where(n => bytes.AsSpan().IndexOf(Encoding.UTF8.GetBytes(n)) >= 0 || bytes.AsSpan().IndexOf(Encoding.Unicode.GetBytes(n)) >= 0).Order(StringComparer.Ordinal)];

    static int CountOccurrences(byte[] hay, byte[] needle)
    {
        int n = 0, at = 0;
        while (at < hay.Length) { int k = hay.AsSpan(at).IndexOf(needle); if (k < 0) break; n++; at += k + needle.Length; }
        return n;
    }

    // Imported DLL names of a PE file (import + delay-import directories), via System.Reflection.PortableExecutable headers.
    static List<string> PeImports(string path)
    {
        byte[] img = File.ReadAllBytes(path);
        using var pe = new PEReader(new MemoryStream(img));
        var h = pe.PEHeaders;
        var hdr = h.PEHeader ?? throw new InvalidDataException("not a PE image");
        int Off(int rva)
        {
            foreach (var s in h.SectionHeaders)
                if (rva >= s.VirtualAddress && rva < s.VirtualAddress + Math.Max(s.VirtualSize, s.SizeOfRawData)) return rva - s.VirtualAddress + s.PointerToRawData;
            return -1;
        }
        string Str(int rva)
        {
            int o = Off(rva); if (o < 0) return "?";
            int e = o; while (e < img.Length && img[e] != 0) e++;
            return Encoding.ASCII.GetString(img, o, e - o);
        }
        var names = new List<string>();
        if (hdr.ImportTableDirectory.Size > 0)
            for (int o = Off(hdr.ImportTableDirectory.RelativeVirtualAddress); o >= 0 && o + 20 <= img.Length; o += 20)
            {
                int nameRva = BitConverter.ToInt32(img, o + 12);
                if (nameRva == 0) break;
                names.Add(Str(nameRva));
            }
        if (hdr.DelayImportTableDirectory.Size > 0)
            for (int o = Off(hdr.DelayImportTableDirectory.RelativeVirtualAddress); o >= 0 && o + 32 <= img.Length; o += 32)
            {
                int nameRva = BitConverter.ToInt32(img, o + 4);
                if (nameRva == 0) break;
                names.Add(Str(nameRva) + " (delay)");
            }
        return names;
    }
}
