using Gpx.Platform.Linux.Interop;
using Gpx.Testing;

namespace Gpx.Linux.Tests;

/// <summary>Compares the hand-written struct offsets with the C probe's output from the real headers on the test host
/// (scripts/linux/abi_probe.c; the run script passes its output file in GPX_LINUX_ABI_PROBE).</summary>
static class AbiTests
{
    public static void Register(TestRegistry t) => t.Group("abi", t =>
    {
        var probe = Environment.GetEnvironmentVariable("GPX_LINUX_ABI_PROBE");
        if (!OperatingSystem.IsLinux() || string.IsNullOrEmpty(probe) || !File.Exists(probe))
        {
            t.Skip("offsets match the C probe", "needs Linux and GPX_LINUX_ABI_PROBE=<abi_probe output>");
            return;
        }
        t.Test("offsets match the C probe", () =>
        {
            var map = new Dictionary<string, int>();
            foreach (var line in File.ReadAllLines(probe))
            {
                var parts = line.Split(' ');
                if (parts.Length == 3 && (parts[0] == "size" || parts[0] == "off")) map[parts[0] + " " + parts[1]] = int.Parse(parts[2]);
            }
            var bad = new List<string>();
            foreach (var (name, value) in XOff.Checked)
            {
                if (!map.TryGetValue(name, out var real)) bad.Add(name + ": missing in probe output");
                else if (real != value) bad.Add($"{name}: C# {value}, C {real}");
            }
            Assert.True(bad.Count == 0, string.Join("; ", bad));
            Assert.True(XOff.Checked.Length >= 60, "checked fields: " + XOff.Checked.Length);
        });
    });
}
