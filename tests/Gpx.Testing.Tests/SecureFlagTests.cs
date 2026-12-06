using System.Text;
using Gpx.Components;

namespace Gpx.Testing.Tests;

/// <summary>Lane C2: redaction follows the core secure flag (AccessibilityNode.IsSecure from TextInput.Secure / .AriaSecure()), so a
/// password field with a label the word heuristic does not know ("Vault key" contains none of the heuristic's words) is still redacted.</summary>
static class SecureFlagTests
{
    public static void Register(TestRegistry t) => t.Group("secure-flag", t =>
    {
        t.Test("a TextInput.Secure field is secure by the core flag, whatever its label; artifacts hold only its length", () =>
        {
            string root = ArtifactTests.Root("secure-flag");
            string dir;
            using (var r = Rig.Open((h, w, c) => V.Root(h).Child(LocatorTests.Field(h, "vault", 10, 10)).Child(LocatorTests.Field(h, "name", 10, 60)),
                new UiTestOptions { TestName = "flag", ArtifactsDirectory = root, Artifacts = ArtifactPolicy.Always },
                init: (h, w, c) =>
                {
                    LocatorTests.Input(h, c, "vault", "Vault key");
                    ((Entity<TextInput>)h.State["vault"]).Read(c).Secure = true;
                    LocatorTests.Input(h, c, "name", "Name");
                }))
            {
                var vault = r.Ui.GetByLabel("Vault key");
                vault.Fill("swordfish");
                vault.Type("Zq");
                var node = vault.Element().Node;
                Assert.True(node.IsSecure, "core flag set by TextInput.Secure");
                Assert.Null(node.Value);
                Assert.Equal(11, node.ValueLength);
                Assert.True(r.Ui.IsSecure(node));
                Assert.False(r.Ui.IsSecure(r.Ui.GetByLabel("Name").Element().Node), "plain field with a neutral label is not secure");
                Assert.True(vault.Element().Describe().Contains("value=[redacted: 11 chars]", StringComparison.Ordinal), vault.Element().Describe());
                Assert.True(r.Ui.SnapshotText().Contains("TextInput \"Vault key\" value=[redacted: 11 chars]", StringComparison.Ordinal), r.Ui.SnapshotText());
                Assert.True(r.Ui.RedactedEventCount > 0, "typed events redacted");
                Assert.Equal("swordfishZq", ((Entity<TextInput>)r.H.State["vault"]).Read(r.Cx.App).Text, "the app has the real text");
                dir = r.Ui.WriteArtifacts();
            }
            foreach (var f in Directory.GetFiles(dir))
            {
                var text = Encoding.UTF8.GetString(File.ReadAllBytes(f));
                foreach (var secret in new[] { "swordfish", "Zq" })
                    Assert.False(text.Contains(secret, StringComparison.Ordinal), $"{Path.GetFileName(f)} contains '{secret}'");
            }
            var rec = File.ReadAllText(Path.Combine(dir, "input-recording.json"));
            Assert.False(rec.Contains("swordfish", StringComparison.Ordinal));
            Assert.True(rec.Contains("\"redacted\": true", StringComparison.Ordinal));
            var tree = File.ReadAllText(Path.Combine(dir, "semantic-tree.json"));
            Assert.True(tree.Contains("\"secure\": true", StringComparison.Ordinal) && tree.Contains("[redacted: 11 chars]", StringComparison.Ordinal), tree);
            Assert.False(File.Exists(Path.Combine(dir, "capture.png")), "no capture with a secret on screen");
        });

        t.Test("keyboard modifier 'secondary' maps to cmd on macOS and ctrl elsewhere", () =>
        {
            var m = Keys.Modifiers("secondary-shift");
            Assert.True(m.Shift);
            Assert.Equal(OperatingSystem.IsMacOS(), m.Platform);
            Assert.Equal(!OperatingSystem.IsMacOS(), m.Control);
        });
    });
}
