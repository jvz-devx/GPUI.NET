namespace Gpx.Testing.Tests;

static class SpawnFailureTests
{
    public static void Register(TestRegistry tests)
    {
        tests.Test("spawn failures/Run preserves the original fault in its exception and artifact", PreserveFault);
        tests.Test("spawn failures/Run timeout names a spawn waiting on Task.Delay", ReportUnfinishedSpawn);
    }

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
            Assert.True(artifact.StartsWith("A task started with cx.Spawn faulted:\n", StringComparison.Ordinal), artifact);
            Assert.True(artifact.Contains("   at ", StringComparison.Ordinal), artifact);
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
    }

    static void ReportUnfinishedSpawn()
    {
        using var rig = Rig.Open((_, _, _) => Ui.Empty(), new UiTestOptions { TimeoutFrames = 1 });
        using var cancel = new CancellationTokenSource();
        bool done = false;
        var error = Assert.Throws<UiTestFailedException>(() => rig.Ui.Run(() =>
        {
            _ = rig.Cx.App.Spawn(async app => { await Task.Delay(100, cancel.Token); done = true; });
            rig.Ui.WaitFor(() => done, "spawn completed");
        }));
        Assert.True(error.InnerException is WaitTimeoutException, error.Message);
        Assert.True(error.Message.Contains("1 unfinished spawned task", StringComparison.Ordinal), error.Message);
        Assert.True(error.Message.Contains("BackgroundExecutor.Timer", StringComparison.Ordinal), error.Message);
        rig.Cx.Quit();
        Assert.Equal(0, rig.Cx.PendingSpawnCount);
        cancel.Cancel();
    }
}
