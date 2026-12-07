using System.Reflection;
using Gpx;
using Gpx.Renderer.Wgpu;
using Gpx.Testing;
using Gpx.Windows.Tests;

static class Program
{
    // [STAThread]: the UI thread must be STA for OLE drag and drop (OleInitialize fails with RPC_E_CHANGED_MODE on .NET's default
    // MTA Main; lane W2, RESULTS-WINDOWS.md bug 4). Native AOT honours the attribute on Main too.
    [STAThread]
    static int Main(string[] args)
    {
        // Child-process scenarios (LifecycleTests/RendererFallbackTests start this exe again): --gpx-child <scenario>
        if (args.Length > 0 && args[0] == ChildProcess.Flag)
        {
            if (args.Length == 2 && !string.IsNullOrWhiteSpace(args[1]) && !args[1].StartsWith("--", StringComparison.Ordinal))
                return ChildProcess.Run(args[1]);
            Console.Error.WriteLine($"{ChildProcess.Flag} requires exactly one scenario; nothing was run");
            return 2;
        }

        // Extra args (stripped before the TestKit runner):
        //   --env-json <file>   writes the environment facts (OS build, arch, runtime, aot/jit mode, session kind)
        //   --evidence <file>   writes one self-contained result file in F's format (coord/issues/F-windows-evidence.md): environment,
        //                       build provenance, wgpu adapter, utc, exact command line, exit code, counts, per-test results, full log.
        //                       The file is produced on the machine that ran the tests, by the tests themselves.
        var rest = new List<string>();
        string? evidence = null, envJson = null;
        for (int index = 0; index < args.Length; index++)
        {
            string option = args[index];
            if (option is not ("--env-json" or "--evidence" or "--filter" or "--only" or "--results")) { rest.Add(option); continue; }
            if (++index == args.Length || string.IsNullOrWhiteSpace(args[index]) || args[index].StartsWith("--", StringComparison.Ordinal))
            { Console.Error.WriteLine($"{option} requires a value; nothing was run"); return 2; }
            if (option is not ("--env-json" or "--evidence")) { rest.Add(option); rest.Add(args[index]); continue; }
            ref string? path = ref (option == "--env-json" ? ref envJson : ref evidence);
            if (path is not null) { Console.Error.WriteLine($"duplicate option {option}; nothing was run"); return 2; }
            path = args[index];
        }
        // Every test uses the process-private clipboard: nothing here may write the real Windows clipboard.
        if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable("GPX_PASTEBOARD_NAME"))) Environment.SetEnvironmentVariable("GPX_PASTEBOARD_NAME", "gpx-windows-tests");
        // agent W's wgpu renderer is the GPU path on Windows (DX12). GPX_RENDERER=software keeps every window on the labelled CPU
        // fallback, so the same suite can run once per renderer.
        Renderers.Register(new WgpuRendererFactory());

        var startUtc = DateTime.UtcNow;
        var log = new StringWriter();
        var original = Console.Out;
        if (evidence is not null) Console.SetOut(new Tee(original, log));
        Console.WriteLine("env: " + Gpx.Platform.Windows.WindowsEnvironment.Json());
        Console.WriteLine("renderer override (GPX_RENDERER): " + (Renderers.EnvironmentOverride ?? "-"));

        string? resultsFile = null;
        if (evidence is not null)
        {
            int ri = rest.IndexOf("--results");
            if (ri >= 0 && ri + 1 < rest.Count) resultsFile = rest[ri + 1];
            else { resultsFile = evidence + ".tests.json"; rest.Add("--results"); rest.Add(resultsFile); }
        }
        int code = TestRunner.Run("Gpx.Windows.Tests", rest.ToArray(),
            PortableTests.Register, TextTests.Register, WindowTests.Register, AppTests.Register, AccessibilityTests.Register, SystemTests.Register, ImagingTests.Register, WgpuTests.Register,
            DesktopRendererMatrixTests.Register, PlatformRendererContractTests.Register, RendererFallbackTests.Register, UnsupportedRendererTests.Register, LifecycleTests.Register, PresentGateTests.Register, SwitchBackTests.Register,
            DispatcherStopTokenTests.Register,
            ServicesPortableTests.Register, ServicesTests.Register, DispatcherTests.Register, DispatcherDeadlineTests.Register, PlatformShutdownTests.Register, WindowKindTests.Register);

        if (evidence is not null) Console.SetOut(original);
        if (code == 2) return code;
        if (envJson is not null) File.WriteAllText(envJson, Gpx.Platform.Windows.WindowsEnvironment.Json());
        if (evidence is not null)
        {
            File.WriteAllText(evidence, Evidence.Build(startUtc, code, resultsFile!, log.ToString()));
            Console.WriteLine("evidence: " + evidence);
        }
        return code;
    }
}

sealed class Tee(TextWriter a, TextWriter b) : TextWriter
{
    public override System.Text.Encoding Encoding => a.Encoding;
    public override void Write(char value) { a.Write(value); b.Write(value); }
    public override void Write(string? value) { a.Write(value); b.Write(value); }
    public override void WriteLine(string? value) { a.WriteLine(value); b.WriteLine(value); }
    public override void Flush() { a.Flush(); b.Flush(); }
}

static class Evidence
{
    internal static string Q(string? value)
    {
        if (value is null) return "null";
        var json = new System.Text.StringBuilder(value.Length + 2).Append('"');
        foreach (char c in value)
        {
            if (c < 0x20) json.Append("\\u").Append(((int)c).ToString("x4", System.Globalization.CultureInfo.InvariantCulture));
            else
            {
                if (c is '"' or '\\') json.Append('\\');
                json.Append(c);
            }
        }
        return json.Append('"').ToString();
    }

    static string Meta(string key)
    {
        foreach (var a in typeof(Evidence).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>())
            if (a.Key == key) return a.Value ?? "";
        return "";
    }

    static string Adapter()
    {
        try
        {
            if (!WgpuContext.IsLibraryAvailable) return "{\"available\":false,\"reason\":\"wgpu-native library not loadable\"}";
            using var r = WgpuRenderer.CreateOffscreen(new IntSize(4, 4), 1);
            var i = r.Info;
            return "{\"available\":true,\"renderer\":" + Q(i.Renderer) + ",\"backend\":" + Q(i.Backend) + ",\"adapter\":" + Q(i.Adapter)
                + ",\"device_type\":" + Q(i.DeviceType) + ",\"software\":" + (i.IsSoftware ? "true" : "false") + ",\"driver\":" + Q(i.Driver)
                + ",\"label\":" + Q(i.IsSoftware ? "software adapter (not GPU evidence)" : "hardware adapter") + "}";
        }
        catch (Exception e) { return "{\"available\":false,\"reason\":" + Q(e.GetType().Name + ": " + e.Message) + "}"; }
    }

    public static string Build(DateTime startUtc, int exitCode, string resultsFile, string log)
    {
        string tests = File.Exists(resultsFile) ? File.ReadAllText(resultsFile) : "[]";
        int pass = Count(tests, "\"status\":\"pass\""), fail = Count(tests, "\"status\":\"fail\""), skip = Count(tests, "\"status\":\"skip\"");
        var env = Gpx.Platform.Windows.WindowsEnvironment.Json();
        return "{\"suite\":\"Gpx.Windows.Tests\""
            + ",\"environment\":" + env
            + ",\"build\":{\"host\":" + Q(Meta("GpxBuildHost"))            + ",\"note\":" + Q(OperatingSystem.IsWindows() && !Meta("GpxBuildHost").Contains("Windows", StringComparison.OrdinalIgnoreCase)
                ? "cross-compiled on another OS, executed on this machine" : "built and executed on this OS") + "}"
            + ",\"renderer_override\":" + Q(Renderers.EnvironmentOverride)
            + ",\"wgpu\":" + Adapter()
            + ",\"utc_start\":" + Q(startUtc.ToString("O")) + ",\"utc_end\":" + Q(DateTime.UtcNow.ToString("O"))
            + ",\"command\":" + Q(Environment.CommandLine)
            + ",\"exit_code\":" + exitCode
            + ",\"passed\":" + pass + ",\"failed\":" + fail + ",\"skipped\":" + skip
            + ",\"tests\":" + tests
            + ",\"log\":" + Q(log) + "}";
    }

    static int Count(string s, string needle) { int n = 0, i = 0; while ((i = s.IndexOf(needle, i, StringComparison.Ordinal)) >= 0) { n++; i += needle.Length; } return n; }
}
