using System.Text;
using System.Text.Json;

namespace Gpx.Testing.Tests;

// The session creates the directory only if it writes artifacts.
sealed class TemporaryArtifacts(string name) : IDisposable
{
    public string DirectoryPath { get; } = Path.Combine(Path.GetTempPath(), $"gpx-{name}-{Guid.NewGuid():N}");

    public void Dispose()
    {
        if (Directory.Exists(DirectoryPath)) Directory.Delete(DirectoryPath, recursive: true);
    }
}

static class ArtifactTests
{
    internal static string Root(string name)
    {
        var baseDir = Environment.GetEnvironmentVariable("GPX_TESTING_ARTIFACTS") is { Length: > 0 } env ? env : Path.Combine(AppContext.BaseDirectory, "ui-artifacts");
        var dir = Path.Combine(baseDir, name);
        if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);   // only our own per-test directory
        Directory.CreateDirectory(dir);
        return dir;
    }

    internal static void CheckSecrets(string dir, params string[] secrets)
    {
        foreach (var f in Directory.GetFiles(dir))
        {
            var text = Encoding.UTF8.GetString(File.ReadAllBytes(f));
            foreach (var secret in secrets)
                Assert.False(text.Contains(secret, StringComparison.Ordinal), $"{Path.GetFileName(f)} contains '{secret}'");
        }
    }

    static Rig Scenario(string dir, string test, ArtifactPolicy policy = ArtifactPolicy.Always, bool recordText = true) =>
        Rig.Open((h, w, c) => V.Root(h).Child(V.Button(h, "go", "Go", 10, 10)).Child(V.Field(h, "name", 10, 60)).Child(V.Field(h, "pw", 10, 110)),
            new UiTestOptions { TestName = test, ArtifactsDirectory = dir, Artifacts = policy, RecordText = recordText },
            init: (h, w, c) => { V.Input(h, c, "name", "Name"); V.Input(h, c, "pw", "Password"); });

    static void Drive(UiSession ui)
    {
        ui.GetByRole(AccessibilityRole.Button, "Go").Click();
        ui.GetByLabel("Name").Fill("Ada");
        ui.GetByLabel("Name").Type(" L");
        ui.GetByLabel("Name").Press("left");
    }

    public static void Register(TestRegistry t) => t.Group("artifacts", t =>
    {
        t.Test("deterministic rerun: two runs write byte-identical artifacts (metadata differs only in writtenAtUtc)", () =>
        {
            string a = Root("det-a"), b = Root("det-b");
            foreach (var dir in new[] { a, b })
            {
                using var r = Scenario(dir, "det-run");
                Drive(r.Ui);
            }
            string da = Path.Combine(a, "det-run"), db = Path.Combine(b, "det-run");
            var fa = Directory.GetFiles(da).Select(Path.GetFileName).Order().ToArray();
            var fb = Directory.GetFiles(db).Select(Path.GetFileName).Order().ToArray();
            Assert.SequenceEqual(fa, fb);
            foreach (var f in new[] { "capture.png", "input-recording.json", "metadata.json", "semantic-tree.json", "semantic-tree.txt" })
                Assert.True(fa.Contains(f), $"{f} written: {string.Join(", ", fa)}");
            foreach (var f in fa)
            {
                var x = File.ReadAllBytes(Path.Combine(da, f!));
                var y = File.ReadAllBytes(Path.Combine(db, f!));
                if (f == "metadata.json")
                {
                    string Strip(byte[] s) => string.Join("\n", Encoding.UTF8.GetString(s).Split('\n').Where(l => !l.Contains("\"writtenAtUtc\"", StringComparison.Ordinal)));
                    Assert.Equal(Strip(x), Strip(y), "metadata.json without writtenAtUtc");
                }
                else Assert.True(x.AsSpan().SequenceEqual(y), $"{f} differs between runs");
            }
            var meta = File.ReadAllText(Path.Combine(da, "metadata.json"));
            Assert.True(meta.Contains("\"mode\": \"headless\"", StringComparison.Ordinal) && meta.Contains("\"outcome\": \"no-failure-observed\"", StringComparison.Ordinal), meta);
        });

        t.Test("Run: a failure writes failure.txt + recording + tree + capture (valid JSON, PNG) and throws with the path; the recording replays", () =>
        {
            string root = Root("fail");
            string? dir = null;
            using (var r = Scenario(root, "fails here", ArtifactPolicy.OnFailure))
            {
                var ex = Assert.Throws<UiTestFailedException>(() => r.Ui.Run(() =>
                {
                    Drive(r.Ui);
                    r.Ui.Expect(r.Ui.GetByLabel("Name")).WithTimeoutFrames(2).ToHaveValue("Grace");
                }));
                dir = ex.ArtifactsDirectory;
                Assert.True(ex.InnerException is ExpectationFailedException, ex.InnerException?.GetType().Name ?? "null");
                Assert.True(ex.Message.Contains("mode=headless; artifacts: ", StringComparison.Ordinal), ex.Message);
            }
            Assert.NotNull(dir);
            foreach (var f in new[] { "failure.txt", "metadata.json", "input-recording.json", "semantic-tree.txt", "semantic-tree.json", "capture.png" })
                Assert.True(File.Exists(Path.Combine(dir!, f)), $"{f} in {dir}");
            var meta = File.ReadAllText(Path.Combine(dir!, "metadata.json"));
            foreach (var s in new[] { "\"outcome\": \"failed\"", "ExpectationFailedException", "\"doesNotProve\"", "OS keyboard focus and window activation", "real screen readers" })
                Assert.True(meta.Contains(s, StringComparison.Ordinal), $"missing {s} in {meta}");
            using (var json = JsonDocument.Parse(meta))
            {
                Assert.Equal("headless", json.RootElement.GetProperty("mode").GetString());
                Assert.Equal("failed", json.RootElement.GetProperty("outcome").GetString());
                Assert.True(json.RootElement.GetProperty("doesNotProve").GetArrayLength() >= 5, meta);
            }
            using (var json = JsonDocument.Parse(File.ReadAllText(Path.Combine(dir!, "semantic-tree.json"))))
                Assert.Equal("gpx-semantic-tree", json.RootElement.GetProperty("format").GetString());
            var png = File.ReadAllBytes(Path.Combine(dir!, "capture.png"));
            Assert.True(png.Length > 8 && png[1] == (byte)'P' && png[2] == (byte)'N' && png[3] == (byte)'G', "PNG signature");
            var tree = File.ReadAllText(Path.Combine(dir!, "semantic-tree.txt"));
            Assert.True(tree.Contains("TextInput \"Name\" value=\"Ada L\"", StringComparison.Ordinal), tree);
            var failure = File.ReadAllText(Path.Combine(dir!, "failure.txt"));
            Assert.True(failure.Contains("expected: value \"Grace\"", StringComparison.Ordinal) && failure.Contains("actual:   value \"Ada L\"", StringComparison.Ordinal), failure);

            // The recording is the DX11 format: replay it into a fresh app and get the same field value.
            var rec = InputRecording.Parse(File.ReadAllText(Path.Combine(dir!, "input-recording.json")));
            Assert.True(rec.Events.Count > 5, $"{rec.Events.Count} events");
            using var again = Scenario(Root("fail-replay"), "replay", ArtifactPolicy.Never);
            again.Cx.Replay(rec, again.Ui.Window);
            again.Ui.Expect(again.Ui.GetByLabel("Name")).ToHaveValue("Ada L");
            Assert.Equal(1, again.H.Clicks, "the click replays");
        });

        t.Test("secure fields: typed and filled secrets never reach the recording, tree or metadata; no capture once one holds text", () =>
        {
            string root = Root("secure");
            string dir;
            using (var r = Scenario(root, "secure"))
            {
                r.Ui.GetByLabel("Name").Fill("Ada");
                r.Ui.GetByLabel("Password").Fill("hunter2");
                r.Ui.GetByLabel("Password").Type("Zq9!");
                r.Ui.Keyboard.Type("xyz");   // goes to the focused secure field too
                Assert.True(r.Ui.GetByLabel("Password").Element().Describe().Contains("value=[redacted: 14 chars]", StringComparison.Ordinal),
                    r.Ui.GetByLabel("Password").Element().Describe());
                var ex = Assert.Throws<ExpectationFailedException>(() => r.Ui.Expect(r.Ui.GetByLabel("Password")).WithTimeoutFrames(1).ToHaveValue("nope"));
                Assert.False(ex.Message.Contains("hunter2", StringComparison.Ordinal), ex.Message);
                Assert.True(r.Ui.RedactedEventCount > 0, "redacted events");
                dir = r.Ui.WriteArtifacts();
            }
            CheckSecrets(dir, "hunter2", "Zq9", "xyz");
            var rec = File.ReadAllText(Path.Combine(dir, "input-recording.json"));
            Assert.True(rec.Contains("\"text\": \"Ada\"", StringComparison.Ordinal), "non-secure text stays verbatim");
            Assert.True(rec.Contains("\"redacted\": true", StringComparison.Ordinal), "secure text is redacted");
            Assert.True(File.ReadAllText(Path.Combine(dir, "semantic-tree.txt")).Contains("TextInput \"Password\" value=[redacted: 14 chars]", StringComparison.Ordinal));
            Assert.False(File.Exists(Path.Combine(dir, "capture.png")), "no capture with a secret on screen");
            Assert.True(File.ReadAllText(Path.Combine(dir, "capture-skipped.txt")).Contains("secure field", StringComparison.Ordinal));
        });

        t.Test("MarkSecure and UiTestOptions.IsSecure extend the built-in rule; RecordText=false stores lengths only", () =>
        {
            string root = Root("secure2");
            using (var r = Scenario(root, "marked"))
            {
                r.Ui.MarkSecure(r.Ui.GetByLabel("Name"));
                r.Ui.GetByLabel("Name").Fill("opensesame");
                var dir = r.Ui.WriteArtifacts();
                Assert.False(File.ReadAllText(Path.Combine(dir, "input-recording.json")).Contains("opensesame", StringComparison.Ordinal));
            }
            using (var r = Rig.OpenField("card", "Card number", new UiTestOptions { TestName = "rule", ArtifactsDirectory = root, IsSecure = n => n.Label == "Card number" }))
            {
                Assert.True(r.Ui.IsSecure(r.Ui.GetByLabel("Card number").Element().Node));
            }
            using (var r = Scenario(root, "no-text", recordText: false))
            {
                r.Ui.GetByLabel("Name").Fill("Ada");
                var dir = r.Ui.WriteArtifacts();
                Assert.False(File.ReadAllText(Path.Combine(dir, "input-recording.json")).Contains("Ada", StringComparison.Ordinal));
            }
        });
    });
}
