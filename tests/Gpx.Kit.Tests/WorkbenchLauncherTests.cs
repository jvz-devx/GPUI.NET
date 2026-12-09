using Gpx.Testing;

namespace Gpx.ComponentKit.Tests;

static class WorkbenchLauncherTests
{
    public static void Register(TestRegistry tests)
    {
        tests.Test("Workbench composition: every launcher uses the shared opener", () =>
        {
            foreach (var launcher in new[] { "Workbench", "WorkbenchWin", "WorkbenchLinux" })
            {
                var source = File.ReadAllText(TestFiles.Find($"examples/{launcher}/Program.cs"));
                Assert.False(source.Contains("new WorkbenchState(", StringComparison.Ordinal), $"{launcher} creates its own Workbench state");
                Assert.False(source.Contains("new WorkbenchView(", StringComparison.Ordinal), $"{launcher} creates its own Workbench view");
                Assert.False(source.Contains("WorkbenchKeys.Bindings(", StringComparison.Ordinal), $"{launcher} binds its own Workbench keys");
                Assert.True(source.Contains("WorkbenchApp.OpenWorkbench(", StringComparison.Ordinal), $"{launcher} does not use the shared opener");
            }
        });
    }
}
