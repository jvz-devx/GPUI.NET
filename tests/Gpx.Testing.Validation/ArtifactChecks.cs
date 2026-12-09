using System.Text;
using System.Text.Json;

namespace Gpx.Testing.Validation;

static class ArtifactChecks
{
    static string Dir(string name)
    {
        var root = Environment.GetEnvironmentVariable("GPX_TESTING_ARTIFACTS") is { Length: > 0 } e ? Path.Combine(e, "_artifacts") : Path.Combine(AppContext.BaseDirectory, "tv-artifacts", "_artifacts");
        var d = Path.Combine(root, name);
        if (Directory.Exists(d)) Directory.Delete(d, true);   // only our own per-test directory
        Directory.CreateDirectory(d);
        return d;
    }

    static Bench Scene(string test, UiTestOptions o) =>
        Bench.Open(test, (p, w, c) => El.Root(p).Child(El.Button(p, "go", "Go", 10, 10)).Child(El.Field(p, "n", 10, 60)), o,
            init: (p, w, c) => El.Input(p, c, "n", "Name"));

    static void CheckAsyncVoid()
    {
        var gate = new TaskCompletionSource();
        bool entered = false;
        using var bench = Scene("async-void", new UiTestOptions { ArtifactsDirectory = Dir("async-void") });
        Action body = async () =>
        {
            entered = true;
            await gate.Task;
            Assert.Fail("delayed assertion");
        };
        var failure = Assert.Throws<UiTestFailedException>(() => bench.Ui.Run(body));
        Assert.False(entered);
        Assert.True(failure.InnerException is ArgumentException && failure.Message.Contains("async void", StringComparison.Ordinal), failure.Message);
        Assert.True(failure.Message.Contains("Complete async setup before the callback", StringComparison.Ordinal), failure.Message);
        Assert.True(failure.Message.Contains("owning UI thread", StringComparison.Ordinal), failure.Message);
        var directory = Assert.NotNull(failure.ArtifactsDirectory);
        Assert.Equal(directory, bench.Ui.LastArtifactsDirectory);
        using var metadata = JsonDocument.Parse(File.ReadAllText(Path.Combine(directory, "metadata.json")));
        Assert.Equal("failed", metadata.RootElement.GetProperty("outcome").GetString());
    }

    /// <summary>A session with exactly this TestName (no "tv-" prefix); writes artifacts once and returns the directory.</summary>
    static string Raw(string testName, string dir)
    {
        var cx = Gpx.Headless.TestAppContext.New(new Size(100, 100));
        try
        {
            var (_, vcx) = cx.AddWindowView<Probe>((w, c) => new Probe());
            using var ui = UiSession.Headless(cx, vcx.Window, new UiTestOptions { TestName = testName, ArtifactsDirectory = dir, Artifacts = ArtifactPolicy.Never });
            return ui.WriteArtifacts();
        }
        finally { cx.Dispose(); }
    }

    public static void Register(TestRegistry t) => t.Group("artifacts", t =>
    {
        t.Test("async-void body writes a failed outcome without running", CheckAsyncVoid);
        // Open the session directly so GPX_TESTING_ARTIFACTS cannot supply an artifact directory through the harness.
        t.Test("FINDING artifacts default: with no ArtifactsDirectory nothing is written and the failure says how to turn artifacts on", () =>
        {
            var cx = Gpx.Headless.TestAppContext.New(new Size(100, 100));
            try
            {
                var (_, vcx) = cx.AddWindowView<Probe>((w, c) => new Probe());
                var before = Directory.Exists("ui-artifacts");
                using var ui = UiSession.Headless(cx, vcx.Window, new UiTestOptions { TestName = "tv-no-dir", TimeoutFrames = 1 });
                Assert.True(ui.Options.ArtifactsDirectory is null, "default ArtifactsDirectory");
                var ex = Assert.Throws<UiTestFailedException>(() => ui.Run(() => ui.Expect(ui.GetByRole(AccessibilityRole.Button, "Nope")).ToBeVisible()));
                Assert.True(ex.ArtifactsDirectory is null && ui.LastArtifactsDirectory is null, "artifacts were written without a configured directory");
                Assert.Equal(before, Directory.Exists("ui-artifacts"));
                Has.All(ex.Message, "artifacts: off (set UiTestOptions.ArtifactsDirectory");
            }
            finally { cx.Dispose(); }
        });

        t.Test("stale files: a later passing write drops an earlier failure.txt; unknown files are left alone", () =>
        {
            var dir = Dir("stale");
            string outDir;
            using (var b = Scene("stale", new UiTestOptions { ArtifactsDirectory = dir })) outDir = b.Ui.WriteArtifacts(new InvalidOperationException("first"));
            Assert.True(File.Exists(Path.Combine(outDir, "failure.txt")));
            File.WriteAllText(Path.Combine(outDir, "mine.txt"), "keep");
            using (var b = Scene("stale", new UiTestOptions { ArtifactsDirectory = dir })) b.Ui.WriteArtifacts();
            Assert.False(File.Exists(Path.Combine(outDir, "failure.txt")));
            Assert.True(File.Exists(Path.Combine(outDir, "mine.txt")));
        });

        t.Test("test names cannot escape the artifacts root", () =>
        {
            var dir = Dir("escape");
            foreach (var name in new[] { "../../evil", "..", "/abs/path", "a\\..\\b", "" })
            {
                var d = Path.GetFullPath(Raw(name, dir));
                Assert.True(d.StartsWith(Path.GetFullPath(dir) + Path.DirectorySeparatorChar, StringComparison.Ordinal), $"{name} -> {d}");
            }
        });
    });
}
