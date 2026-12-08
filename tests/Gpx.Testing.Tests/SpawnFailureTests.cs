namespace Gpx.Testing.Tests;

static class SpawnFailureTests
{
    public static void Register(TestRegistry tests) =>
        tests.Test("spawn failures/Run preserves the original fault in its exception and artifact", PreserveFault);

    static void PreserveFault()
    {
        var root = Path.Combine(Path.GetTempPath(), "gpx-spawn-failure-" + Guid.NewGuid().ToString("N"));
        try
        {
            using var rig = Rig.Open((_, _, _) => Ui.Empty(), new UiTestOptions { ArtifactsDirectory = root, TestName = "spawn-failure" });
            var failure = new InvalidOperationException("boom in spawn");
            var error = Assert.Throws<UiTestFailedException>(() => rig.Ui.Run(() =>
            {
                _ = rig.Cx.App.Spawn(async app =>
                {
                    await app.BackgroundExecutor.Timer(TimeSpan.FromMilliseconds(10));
                    throw failure;
                });
                rig.Ui.AdvanceClock(TimeSpan.FromMilliseconds(10));
            }));
            Assert.Equal(failure, error.InnerException);
            Assert.True(error.Message.Contains(failure.Message, StringComparison.Ordinal), error.Message);
            var artifact = File.ReadAllText(Path.Combine(Assert.NotNull(error.ArtifactsDirectory), "failure.txt"));
            Assert.True(artifact.Contains("System.InvalidOperationException: boom in spawn", StringComparison.Ordinal), artifact);
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
    }
}
