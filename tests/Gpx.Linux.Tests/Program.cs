using Gpx;
using Gpx.Linux.Tests;
using Gpx.Renderer.Wgpu;
using Gpx.Testing;

// Extra args (stripped before the TestKit runner): --env-json <file> writes environment facts used by results/linux/*.json.
// GPX_LINUX_REPORT=<file> makes the app/wgpu suites write their measurements (first frame, renderer info, pixel probes) there.
var rest = new List<string>();
string? envJson = null;
for (int index = 0; index < args.Length; index++)
{
    string option = args[index];
    if (option is not ("--env-json" or "--filter" or "--only" or "--results")) { rest.Add(option); continue; }
    if (++index == args.Length || string.IsNullOrWhiteSpace(args[index]) || args[index].StartsWith("--", StringComparison.Ordinal))
    { Console.Error.WriteLine($"{option} requires a value; nothing was run"); return 2; }
    if (option != "--env-json") { rest.Add(option); rest.Add(args[index]); continue; }
    if (envJson is not null) { Console.Error.WriteLine($"duplicate option {option}; nothing was run"); return 2; }
    envJson = args[index];
}
// The wgpu renderer is the GPU-API path on Linux (Vulkan; on a Linux headless host the adapter is Mesa lavapipe = CPU). GPX_RENDERER=software
// keeps every window on the labelled CPU fallback, so the same suite runs once per renderer.
Renderers.Register(new WgpuRendererFactory());
var env = Report.EnvironmentJson();
Console.WriteLine("env: " + env);

Console.WriteLine("renderer override (GPX_RENDERER): " + (Renderers.EnvironmentOverride ?? "-"));
int code = TestRunner.Run("Gpx.Linux.Tests", rest.ToArray(),
    LinuxImagingTests.Register, FuzzImagingTests.Register, FuzzTextTests.Register, FuzzTextTests.Regressions, PortableTests.Register, AbiTests.Register, TextTests.Register, BidiTests.Register, TextInputShapingTests.Register, TextShapingStateTests.Register, X11Tests.Register, X11ExtTests.Register, AppTests.Register, WgpuTests.Register,
    LinuxImagingTests.Register, FuzzImagingTests.Register, PortableTests.Register, AbiTests.Register, TextTests.Register, BidiTests.Register, TextInputShapingTests.Register, TextShapingStateTests.Register, X11Tests.Register, X11ExtTests.Register, AppTests.Register, WgpuTests.Register,
    LinuxImagingTests.Register, PngDecoderProperties.Register, GifDecoderProperties.Register, PortableTests.Register, AbiTests.Register, TextTests.Register, BidiTests.Register, TextInputShapingTests.Register, TextShapingStateTests.Register, X11Tests.Register, X11ExtTests.Register, AppTests.Register, WgpuTests.Register,
    LinuxImagingTests.Register, FuzzImagingTests.Register, PngDecoderProperties.Register, GifDecoderProperties.Register, PortableTests.Register, AbiTests.Register, TextTests.Register, BidiTests.Register, TextInputShapingTests.Register, TextShapingStateTests.Register, X11Tests.Register, X11ExtTests.Register, AppTests.Register, WgpuTests.Register,
    DBusTests.Register, DesktopTests.Register,
    ImeTests.Register, X11ComposeTests.Register, X11WindowKindTests.Register,
    AtspiTests.Register,
    PopupTests.Register,
    DifferentialClusterTests.Register,
    SystemTests.Register, X2Tests.Register, DispatcherDeadlineTests.Register, DispatcherCloseTests.Register,
    DispatcherSendTests.Register, DispatcherTurnTests.Register, KeyNameTableTests.Register,
    X11RendererLifetimeTests.Register, LinuxRendererSelectionTests.Register,
    WaylandCoreTests.Register,
    WaylandWindowTests.Register,
    WaylandRendererContractTests.Register,
    WaylandRendererStartupTests.Register,
    LinuxWindowSimulationTests.Register,
    LinuxBackendDispatchTests.Register,
    WaylandInputTests.Register, WaylandInputTests.RegisterRegressions,
    WaylandTextInputTests.Register,
    WaylandIntegrationTests.Register,
    SoftwarePresenterTests.Register,
    InvariantProperties.Register,
    ScriptToolingTests.Register,
    CoverageGapLinuxTests.Register);
if (code == 2) return code;
if (OperatingSystem.IsLinux())
{
    // Which shared objects this process actually mapped: proves no JIT runtime (libcoreclr/libclrjit) in Native AOT builds and
    // shows which system libraries (X11, xkbcommon, fontconfig, FreeType, Vulkan loader + lavapipe) were really used.
    var libs = File.ReadAllLines("/proc/self/maps").Select(l => l.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        .Where(p => p.Length >= 6 && p[5].Contains(".so")).Select(p => Path.GetFileName(p[5])).Distinct().Order().ToArray();
    Report.Add("process.mapped_libs", string.Join(" ", libs));
    Report.Add("process.jit_runtime_mapped", libs.Any(l => l.StartsWith("libcoreclr") || l.StartsWith("libclrjit")));
}
if (envJson is not null) File.WriteAllText(envJson, Report.EnvironmentJson());
Report.Flush();
return code;
