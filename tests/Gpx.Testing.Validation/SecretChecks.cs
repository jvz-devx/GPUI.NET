using System.Text;

namespace Gpx.Testing.Validation;

static class SecretChecks
{
    static Bench Login(string test, UiTestOptions? o = null, string pwLabel = "Password") =>
        Bench.Open(test, (p, w, c) => El.Root(p).Child(El.Field(p, "user", 10, 10)).Child(El.Field(p, "pw", 10, 60)),
            o, init: (p, w, c) => { El.Input(p, c, "user", "User"); El.Input(p, c, "pw", pwLabel); });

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

        // "Wachtwoord" is the documented limit: the rule knows English words only; other languages need MarkSecure or UiTestOptions.IsSecure.
        t.Test("word-boundary rule: 'Pin' / 'Token' fields are secure, 'Shipping' / 'Spinner' / 'Tokenizer' / 'Wachtwoord' are not", () =>
        {
            foreach (var (label, secure) in new[] { ("PIN", true), ("API key", true), ("Access token", true), ("Shipping address", false), ("Spinner", false), ("Tokenizer", false), ("Wachtwoord", false) })
            {
                using var b = Login("rule-" + label.Replace(' ', '-'), pwLabel: label);
                Assert.Equal(secure, b.Ui.IsSecure(b.Ui.GetByLabel(label).Element().Node), label);
            }
        });
    });
}
