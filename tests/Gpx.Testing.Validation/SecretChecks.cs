using System.Text;

namespace Gpx.Testing.Validation;

static class SecretChecks
{
    static Bench Login(string test, UiTestOptions? o = null, string pwText = "", string pwLabel = "Password") =>
        Bench.Open(test, (p, w, c) => El.Root(p).Child(El.Field(p, "user", 10, 10)).Child(El.Field(p, "pw", 10, 60)),
            o, init: (p, w, c) => { El.Input(p, c, "user", "User"); El.Input(p, c, "pw", pwLabel, text: pwText); });

    static string Dir(string name)
    {
        var root = Environment.GetEnvironmentVariable("GPX_TESTING_ARTIFACTS") is { Length: > 0 } e ? Path.Combine(e, "_secrets") : Path.Combine(AppContext.BaseDirectory, "tv-artifacts", "_secrets");
        var d = Path.Combine(root, name);
        if (Directory.Exists(d)) Directory.Delete(d, true);   // only our own per-test directory
        Directory.CreateDirectory(d);
        return d;
    }

    static string AllText(string dir) => string.Join("\n", Directory.GetFiles(dir).Select(f => Path.GetFileName(f) + ": " + Encoding.UTF8.GetString(File.ReadAllBytes(f))));

    public static void Register(TestRegistry t) => t.Group("secrets", t =>
    {
        t.Test("Press of single letters into a password field: no keystroke names or chars in the recording", () =>
        {
            var dir = Dir("press");
            string outDir;
            using (var b = Login("press", new UiTestOptions { ArtifactsDirectory = dir }))
            {
                b.Ui.GetByLabel("Password").Press("q shift-w 7 z");
                Assert.Equal("qW7z", El.Text(b, "pw"));
                outDir = b.Ui.WriteArtifacts();
            }
            var rec = File.ReadAllText(Path.Combine(outDir, "input-recording.json"));
            Has.None(rec, "\"q\"", "\"shift-w\"", "\"W\"", "\"7\"", "\"z\"");
            Has.All(rec, "\"redacted\": true");
        });

        t.Test("Keyboard.InsertText and paste into a focused password field are redacted; tree shows only the length", () =>
        {
            var dir = Dir("insert");
            string outDir;
            using (var b = Login("insert", new UiTestOptions { ArtifactsDirectory = dir }))
            {
                b.Ui.GetByLabel("Password").Focus();
                b.Ui.Keyboard.InsertText("Tr0ub4dor");
                b.Ui.Clipboard.WriteText("&3");
                b.Ui.Keyboard.Press("secondary-v");   // the host's paste key: cmd-v on macOS, ctrl-v on Windows/Linux
                Assert.Equal("Tr0ub4dor&3", El.Text(b, "pw"));
                outDir = b.Ui.WriteArtifacts();
            }
            var all = AllText(outDir);
            Has.None(all, "Tr0ub4dor");
            Has.All(all, "value=[redacted: 11 chars]");
        });

        t.Test("FINDING a failing ToHaveValue on a password field must not echo the expected secret", () =>
        {
            var dir = Dir("expected-echo");
            using var b = Login("expected-echo", new UiTestOptions { ArtifactsDirectory = dir, TimeoutFrames = 1 });
            b.Ui.GetByLabel("Password").Fill("hunter2");
            var ex = Assert.Throws<UiTestFailedException>(() => b.Ui.Run(() => b.Ui.Expect(b.Ui.GetByLabel("Password")).ToHaveValue("hunter2!")));
            var all = AllText(ex.ArtifactsDirectory!);
            Assert.False(ex.Message.Contains("hunter2", StringComparison.Ordinal) || all.Contains("hunter2", StringComparison.Ordinal),
                "the expected secret appears in the exception message and/or failure.txt: " + ex.Message.Split('\n')[0]);
        });

        t.Test("FINDING a secret pre-filled by the app (not typed by the test) must not be written to capture.png", () =>
        {
            var dir = Dir("prefilled");
            string outDir;
            using (var b = Login("prefilled", new UiTestOptions { ArtifactsDirectory = dir }, pwText: "prefilled-secret"))
            {
                var d = b.Ui.GetByLabel("Password").Element().Describe();
                Has.All(d, "value=[redacted: 16 chars]");
                outDir = b.Ui.WriteArtifacts();
            }
            Assert.False(File.Exists(Path.Combine(outDir, "capture.png")),
                "capture.png was written while a secure field showed 16 chars of unmasked text (TextInput has no masking)");
        });

        t.Test("policy limit (documented): a password field labelled in another language is not detected unless MarkSecure/IsSecure is used", () =>
        {
            using (var b = Login("nl-label", pwLabel: "Wachtwoord"))
            {
                b.Ui.GetByLabel("Wachtwoord").Fill("geheim123");
                Has.All(b.Ui.GetByLabel("Wachtwoord").Element().Describe(), "value=\"geheim123\"");
            }
            using (var b = Login("nl-label-rule", new UiTestOptions { IsSecure = n => n.Label == "Wachtwoord" }, pwLabel: "Wachtwoord"))
            {
                b.Ui.GetByLabel("Wachtwoord").Fill("geheim123");
                Has.All(b.Ui.GetByLabel("Wachtwoord").Element().Describe(), "value=[redacted: 9 chars]");
            }
        });

        t.Test("word-boundary rule: 'Pin' / 'Token' fields are secure, 'Shipping' / 'Spinner' / 'Tokenizer' are not", () =>
        {
            foreach (var (label, secure) in new[] { ("PIN", true), ("API key", true), ("Access token", true), ("Shipping address", false), ("Spinner", false), ("Tokenizer", false) })
            {
                using var b = Login("rule-" + label.Replace(' ', '-'), pwLabel: label);
                Assert.Equal(secure, b.Ui.IsSecure(b.Ui.GetByLabel(label).Element().Node), label);
            }
        });
    });
}
