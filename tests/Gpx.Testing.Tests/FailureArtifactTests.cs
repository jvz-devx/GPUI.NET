using System.Runtime.CompilerServices;
using Gpx.Components;

namespace Gpx.Testing.Tests;

static class FailureArtifactTests
{
    public static void Register(TestRegistry tests)
    {
        tests.Test("failure artifacts/app faults include the original stack and inner exception", AppFault);
        tests.Test("failure artifacts/app fault messages do not expose secure input", SecureAppFault);
    }

    static void AppFault() => CaptureAppFault(secure: false);

    static void SecureAppFault() => CaptureAppFault(secure: true);

    static void CaptureAppFault(bool secure)
    {
        const string input = "sample-app-input";
        var root = Path.Combine(Path.GetTempPath(), "gpx-app-failure-" + Guid.NewGuid().ToString("N"));
        try
        {
            using var rig = Rig.Open((host, _, _) => V.Root(host).Child(LocatorTests.Field(host, "field", 10, 10)),
                new UiTestOptions { ArtifactsDirectory = root }, init: (host, _, context) => LocatorTests.Input(host, context, "field", "Field"));
            var failure = Assert.Throws<UiTestFailedException>(() => rig.Ui.Run(() =>
            {
                if (secure)
                {
                    var field = rig.Ui.GetByLabel("Field");
                    rig.Ui.MarkSecure(field);
                    field.Fill(input);
                }
                ThrowAppFault(input);
            }));
            var directory = Assert.NotNull(failure.ArtifactsDirectory);
            var artifact = File.ReadAllText(Path.Combine(directory, "failure.txt"));
            Assert.True(artifact.Contains("   at " + typeof(FailureArtifactTests).FullName + "." + nameof(ThrowAppFault), StringComparison.Ordinal), artifact);
            Assert.True(artifact.Contains("System.FormatException:", StringComparison.Ordinal), artifact);
            Assert.False(artifact.Contains("cx.Spawn faulted", StringComparison.Ordinal), artifact);
            if (secure)
            {
                Assert.False(artifact.Contains(input, StringComparison.Ordinal), artifact);
                Assert.False(File.ReadAllText(Path.Combine(directory, "metadata.json")).Contains(input, StringComparison.Ordinal));
            }
            else
            {
                Assert.True(artifact.Contains("System.InvalidOperationException: app failed with " + input, StringComparison.Ordinal), artifact);
                Assert.True(artifact.Contains("System.FormatException: invalid " + input, StringComparison.Ordinal), artifact);
            }
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static void ThrowAppFault(string input) => throw new InvalidOperationException("app failed with " + input, new FormatException("invalid " + input));
}
