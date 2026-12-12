using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.Json.Nodes;
using Gpx.Testing;

namespace Gpx.TestShared;

// PublishAot also turns dynamic code off for JIT builds. The platform report must
// identify how this process actually runs, not infer it from that switch.
static class ExecutionModeCheck
{
    internal static void Jit(string childFlag, string expected)
    {
        string host = Path.GetFullPath(Path.Combine(RuntimeEnvironment.GetRuntimeDirectory(), "..", "..", "..",
            OperatingSystem.IsWindows() ? "dotnet.exe" : "dotnet"));
        string dll = Path.Combine(AppContext.BaseDirectory, typeof(ExecutionModeCheck).Assembly.GetName().Name + ".dll");
        string config = Path.ChangeExtension(dll, ".runtimeconfig.json");
        if (!File.Exists(host) || !File.Exists(config))
            throw new TestSkippedException($"needs a framework-dependent JIT run with the dotnet host ({host}) and {Path.GetFileName(config)}");
        var json = JsonNode.Parse(File.ReadAllText(config))!;
        var options = json["runtimeOptions"]!;
        (options["configProperties"] ??= new JsonObject())["System.Runtime.CompilerServices.RuntimeFeature.IsDynamicCodeSupported"] = false;
        string copy = Path.Combine(Path.GetTempPath(), $"gpx-{Guid.NewGuid():N}.runtimeconfig.json");
        try
        {
            File.WriteAllText(copy, json.ToJsonString());
            var start = new ProcessStartInfo(host)
            {
                UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true,
                ArgumentList = { "exec", "--runtimeconfig", copy, dll, childFlag, "execution-mode" }
            };
            using var child = Process.Start(start)!;
            var stdout = child.StandardOutput.ReadToEndAsync();
            var stderr = child.StandardError.ReadToEndAsync();
            if (!child.WaitForExit(60_000))
            {
                child.Kill(entireProcessTree: true);
                Assert.Fail("execution-mode child did not exit within 60 seconds");
            }
            string show = stdout.Result.Trim() + " | " + stderr.Result.Trim();
            Assert.Equal(0, child.ExitCode, show);
            Assert.True(stdout.Result.Contains("dynamic-code=False", StringComparison.Ordinal), "dynamic code was not disabled: " + show);
            Assert.True(stdout.Result.Contains(expected, StringComparison.Ordinal), $"expected {expected}: " + show);
        }
        finally { File.Delete(copy); }
    }
}
