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
        t.Test("Run failure: every file, valid JSON, mode/outcome/doesNotProve, the recording replays to the same state", () =>
        {
            var dir = Dir("run-fail");
            string outDir;
            using (var b = Scene("run-fail", new UiTestOptions { ArtifactsDirectory = dir, TimeoutFrames = 2 }))
            {
                var ex = Assert.Throws<UiTestFailedException>(() => b.Ui.Run(() =>
                {
                    b.Ui.GetByRole(AccessibilityRole.Button, "Go").Click();
                    b.Ui.GetByLabel("Name").Type("Ada");
                    b.Ui.Expect(b.Ui.GetByRole(AccessibilityRole.Button, "Stop")).ToBeVisible();
                }));
                outDir = ex.ArtifactsDirectory!;
                Has.All(ex.Message, "mode=headless; artifacts: " + outDir);
                Assert.True(ex.InnerException is ExpectationFailedException);
            }
            foreach (var f in new[] { "failure.txt", "metadata.json", "input-recording.json", "semantic-tree.txt", "semantic-tree.json", "capture.png" })
                Assert.True(File.Exists(Path.Combine(outDir, f)), f);
            using var meta = JsonDocument.Parse(File.ReadAllText(Path.Combine(outDir, "metadata.json")));
            var m = meta.RootElement;
            Assert.Equal("headless", m.GetProperty("mode").GetString());
            Assert.Equal("failed", m.GetProperty("outcome").GetString());
            Assert.True(m.GetProperty("doesNotProve").GetArrayLength() >= 5);
            using var tree = JsonDocument.Parse(File.ReadAllText(Path.Combine(outDir, "semantic-tree.json")));
            Assert.Equal("gpx-semantic-tree", tree.RootElement.GetProperty("format").GetString());
            var png = File.ReadAllBytes(Path.Combine(outDir, "capture.png"));
            Assert.True(png.Length > 8 && png[1] == (byte)'P' && png[2] == (byte)'N' && png[3] == (byte)'G', "PNG signature");
            var rec = InputRecording.Parse(File.ReadAllText(Path.Combine(outDir, "input-recording.json")));
            using var again = Scene("run-fail-replay", new UiTestOptions());
            again.Cx.Replay(rec, again.Ui.Window);
            Assert.Equal("Ada", El.Text(again, "n"));
            Assert.Equal(1, again.P.Count("click go"));
        });

        // Corrected by lane T2 (was: "FINDING docs say artifacts default to ./ui-artifacts; with no ArtifactsDirectory a failure must
        // still leave artifacts"). Root decision on TV-T-artifacts-default-dir-doc: code and docs must agree on the safer default,
        // nothing written unless a directory is configured. The finding (docs promised ./ui-artifacts) is fixed in docs/TESTING.md;
        // this checks the code side and that the failure says how to turn artifacts on. Built without Bench so GPX_TESTING_ARTIFACTS
        // cannot set a directory. Reason recorded in coord/issues/T2-root-tv-test-corrections.md.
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

        t.Test("FINDING artifact directories are scoped per test: two different test names must not share a directory", () =>
        {
            var dir = Dir("collide");
            string a = Raw("login: ok", dir), z = Raw("login/ ok", dir);
            Assert.True(a != z, $"'login: ok' and 'login/ ok' both write to {a}");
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

        t.Test("Always policy after an exception thrown outside Run records outcome no-failure-observed (documented: use Run)", () =>
        {
            var dir = Dir("outside-run");
            string? outDir = null;
            try
            {
                using var b = Scene("outside-run", new UiTestOptions { ArtifactsDirectory = dir, Artifacts = ArtifactPolicy.Always, TimeoutFrames = 1 });
                outDir = Path.Combine(dir, "tv-outside-run");
                b.Ui.Expect(b.Ui.GetByRole(AccessibilityRole.Button, "Nope")).ToBeVisible();
            }
            catch (ExpectationFailedException) { }
            var meta = File.ReadAllText(Path.Combine(outDir!, "metadata.json"));
            Has.All(meta, "\"outcome\": \"no-failure-observed\"");
        });
    });
}
