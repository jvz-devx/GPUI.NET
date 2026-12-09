using System.Text;
using Gpx.Components;
using Gpx.DevTools;

namespace Gpx.Testing.Tests;

/// <summary>Regression tests for UI testing behavior and secure fields in the DevTools inspector and recorder.</summary>
static class FindingFixTests
{
    static Div FocusButton(Host h, Context<Host> c, string id, string label, float x, float y)
    {
        if (!h.State.TryGetValue("fh-" + id, out var o)) h.State["fh-" + id] = o = c.FocusHandle();
        return V.Button(h, id, label, x, y).TrackFocus((FocusHandle)o);
    }

    static string AllText(string dir) => string.Join("\n", Directory.GetFiles(dir).Select(f => Path.GetFileName(f) + ": " + Encoding.UTF8.GetString(File.ReadAllBytes(f))));

    public static void Register(TestRegistry t) => t.Group("findings", t =>
    {
        t.Test("Press on a focusable button focuses it through its focus handle and does not click it", () =>
        {
            using var r = Rig.Open((h, w, c) => V.Root(h).Child(FocusButton(h, c, "ok", "OK", 20, 20)));
            r.Ui.GetByRole(AccessibilityRole.Button, "OK").Press("x");
            r.Ui.Expect(r.Ui.GetByRole(AccessibilityRole.Button, "OK")).ToBeFocused();
            Assert.Equal(0, r.H.Clicks);
            // Lane C3: the focus step is now a recorded focus event (format version 2), so it is no longer a replay note.
            Assert.Equal(0, r.Ui.NotRecordedSteps.Count, string.Join("; ", r.Ui.NotRecordedSteps));
            Assert.True(r.Ui.Recording()!.Events.Any(e => e.Kind == RecordedKind.Focus && e.Target == r.Ui.GetByRole(AccessibilityRole.Button, "OK").Element().Id),
                "focus event with the button's id");
        });

        t.Test("Press on a button without a focus handle fails with a fix-it and never clicks it", () =>
        {
            using var r = Rig.Open((h, w, c) => V.Root(h).Child(V.Button(h, "plain", "Plain", 20, 20)));
            var ex = Assert.Throws<LocatorException>(() => r.Ui.GetByRole(AccessibilityRole.Button, "Plain").Press("enter"));
            Assert.True(ex.Message.Contains("cannot take keyboard focus", StringComparison.Ordinal) && ex.Message.Contains(".TrackFocus(handle)", StringComparison.Ordinal)
                && ex.Message.Contains("does not click to focus", StringComparison.Ordinal), ex.Message);
            Assert.Equal(0, r.H.Clicks);
        });

        // Lane C3 (root decision on T2's text-field focus): Fill/Type/Press focus a TextInput through the focus path, recorded as a focus
        // event, instead of clicking it.
        t.Test("Type into a text field focuses it through the focus path (no click); the recorded focus event replays the typing", () =>
        {
            using var r = Rig.Open((h, w, c) => V.Root(h).Child(LocatorTests.Field(h, "n", 10, 10)), init: (h, w, c) => LocatorTests.Input(h, c, "n", "Name"));
            r.Ui.GetByLabel("Name").Type("Ada");
            Assert.Equal(0, r.Ui.NotRecordedSteps.Count, string.Join("; ", r.Ui.NotRecordedSteps));
            var rec = r.Ui.Recording()!;
            Assert.False(rec.Events.Any(e => e.Kind is RecordedKind.MouseDown or RecordedKind.MouseUp), "no click was sent to focus the field");
            Assert.True(rec.Events.Any(e => e.Kind == RecordedKind.Focus), "focus event recorded");
            using var again = Rig.Open((h, w, c) => V.Root(h).Child(LocatorTests.Field(h, "n", 10, 10)), init: (h, w, c) => LocatorTests.Input(h, c, "n", "Name"));
            again.Cx.Replay(rec, again.Ui.Window);
            Assert.Equal("Ada", ((Entity<TextInput>)again.H.State["n"]).Read(again.Cx.App).Text);
        });

        t.Test("Click on an element that removes itself on hover fails with 'attached' and sends no press", () =>
        {
            using var r = Rig.Open((h, w, c) => h.Get("gone", false) ? V.Root(h)
                : V.Root(h).Child(V.Button(h, "shy", "Shy", 20, 20).OnHover((on, win, _) => { if (on) { h.State["gone"] = true; win.Refresh(); } })),
                new UiTestOptions { TimeoutFrames = 3 });
            var ex = Assert.Throws<ActionabilityTimeoutException>(() => r.Ui.GetByRole(AccessibilityRole.Button, "Shy").Click());
            Assert.True(ex.Message.Contains("Condition that never held: attached", StringComparison.Ordinal), ex.Message);
            Assert.True(r.H.Get("gone", false), "hover removed it");
            Assert.Equal(0, r.H.Clicks);
            Assert.False(r.Ui.Recording()!.Events.Any(e => e.Kind == RecordedKind.MouseDown), "no press was sent");
        });

        t.Test("a failing ToHaveValue / ToHaveText on a secure field prints neither the actual nor the expected secret", () =>
        {
            string root = ArtifactTests.Root("t2-expected-echo");
            using var r = Rig.Open((h, w, c) => V.Root(h).Child(LocatorTests.Field(h, "pw", 10, 10)),
                new UiTestOptions { TestName = "echo", ArtifactsDirectory = root, TimeoutFrames = 1 }, init: (h, w, c) => LocatorTests.Input(h, c, "pw", "Password"));
            r.Ui.GetByLabel("Password").Fill("hunter2");
            var ex = Assert.Throws<UiTestFailedException>(() => r.Ui.Run(() => r.Ui.Expect(r.Ui.GetByLabel("Password")).ToHaveValue("hunter2!")));
            Assert.False(ex.Message.Contains("hunter2", StringComparison.Ordinal), ex.Message);
            Assert.True(ex.Message.Contains("ToHaveValue([redacted: 8 chars])", StringComparison.Ordinal) && ex.Message.Contains("value [redacted: 7 chars]", StringComparison.Ordinal), ex.Message);
            Assert.False(AllText(ex.ArtifactsDirectory!).Contains("hunter2", StringComparison.Ordinal), "artifacts hold the secret");
            var ex2 = Assert.Throws<ExpectationFailedException>(() => r.Ui.Expect(r.Ui.GetByLabel("Password")).Not.ToHaveValue(new System.Text.RegularExpressions.Regex("^hun")));
            Assert.False(ex2.Message.Contains("hun", StringComparison.Ordinal), ex2.Message);
        });

        t.Test("a secure field pre-filled by the app (not typed by the test) suppresses capture.png with a stated reason", () =>
        {
            string root = ArtifactTests.Root("t2-prefilled");
            string dir;
            using (var r = Rig.Open((h, w, c) => V.Root(h).Child(LocatorTests.Field(h, "pw", 10, 10)),
                new UiTestOptions { TestName = "prefilled", ArtifactsDirectory = root }, init: (h, w, c) => LocatorTests.Input(h, c, "pw", "Password", text: "prefilled-secret")))
                dir = r.Ui.WriteArtifacts();
            Assert.False(File.Exists(Path.Combine(dir, "capture.png")), "capture written with a secret on screen");
            var why = File.ReadAllText(Path.Combine(dir, "capture-skipped.txt"));
            Assert.True(why.Contains("holds text (set by the app", StringComparison.Ordinal), why);
            Assert.True(File.ReadAllText(Path.Combine(dir, "semantic-tree.txt")).Contains("value=[redacted: 16 chars]", StringComparison.Ordinal), "the tree shows only the length");
            Assert.False(AllText(dir).Contains("prefilled-secret", StringComparison.Ordinal), "artifacts hold the secret");
            // An empty secure field does not suppress the capture.
            string root2 = ArtifactTests.Root("t2-empty-secure");
            using (var r = Rig.Open((h, w, c) => V.Root(h).Child(LocatorTests.Field(h, "pw", 10, 10)),
                new UiTestOptions { TestName = "empty", ArtifactsDirectory = root2 }, init: (h, w, c) => LocatorTests.Input(h, c, "pw", "Password")))
                dir = r.Ui.WriteArtifacts();
            Assert.True(File.Exists(Path.Combine(dir, "capture.png")), "capture of a screen without secrets");
        });

        t.Test("artifact directories: names that differ only in punctuation get different directories; clean names stay as they are", () =>
        {
            string root = ArtifactTests.Root("t2-names");
            string Write(string name)
            {
                using var r = Rig.Open((h, w, c) => V.Root(h), new UiTestOptions { TestName = name, ArtifactsDirectory = root, Artifacts = ArtifactPolicy.Never });
                return r.Ui.WriteArtifacts();
            }
            string a = Write("login: ok"), b = Write("login/ ok"), clean = Write("login-ok");
            Assert.True(a != b && a != clean && b != clean, $"{a} | {b} | {clean}");
            Assert.Equal(Path.Combine(root, "login-ok"), clean);
            Assert.True(Path.GetFileName(a).StartsWith("login-ok-", StringComparison.Ordinal) && Path.GetFileName(a).Length == "login-ok-".Length + 8, a);
            Assert.Equal(a, Write("login: ok"));   // stable across runs
        });

        t.Test("outside Run the metadata says the outcome is unknown (outcomeNote), also when the Always policy writes after a failed expectation", () =>
        {
            const string unknown = "\"outcomeNote\": \"the outcome is only known inside UiSession.Run";
            string root = ArtifactTests.Root("t2-outside-run");
            string dir;
            using (var r = Rig.Open((h, w, c) => V.Root(h), new UiTestOptions { TestName = "outside", ArtifactsDirectory = root }))
                dir = r.Ui.WriteArtifacts();
            var meta = File.ReadAllText(Path.Combine(dir, "metadata.json"));
            Assert.True(meta.Contains("\"outcome\": \"no-failure-observed\"", StringComparison.Ordinal) && meta.Contains(unknown, StringComparison.Ordinal), meta);
            // An expectation that fails outside Run does not mark the session failed: the Always policy still writes on dispose.
            string always = ArtifactTests.Root("t2-outside-run-always");
            using (var r = Rig.Open((h, w, c) => V.Root(h), new UiTestOptions { TestName = "outside", ArtifactsDirectory = always, Artifacts = ArtifactPolicy.Always, TimeoutFrames = 1 }))
                Assert.Throws<ExpectationFailedException>(() => r.Ui.Expect(r.Ui.GetByRole(AccessibilityRole.Button, "Nope")).ToBeVisible());
            meta = File.ReadAllText(Path.Combine(always, "outside", "metadata.json"));
            Assert.True(meta.Contains("\"outcome\": \"no-failure-observed\"", StringComparison.Ordinal) && meta.Contains(unknown, StringComparison.Ordinal), meta);
        });

        t.Test("DevTools inspector: rows and the painted panel of a secure field (and of every node) never show its value", () =>
        {
            const string secret = "correct-horse-battery";
            using var r = Rig.Open((h, w, c) => V.Root(h).Child(Ui.Div().Id("pwbox").Absolute().Left(Length.Px(10)).Top(Length.Px(10)).W(Length.Px(220)).H(Length.Px(24))
                    .Child((Entity<TextInput>)h.State["pw"])),
                init: (h, w, c) =>
                {
                    LocatorTests.Input(h, c, "pw", "Vault", text: secret);
                    ((Entity<TextInput>)h.State["pw"]).Read(c).Secure = true;
                });
            var ins = Inspector.Install(r.Ui.Window);
            ins.Activate();
            r.Cx.RunUntilParked();
            r.Ui.Frame();
            var frame = ins.LastFrame ?? throw new InvalidOperationException("inspector got no frame");
            Assert.True(r.Ui.GetByLabel("Vault").Element().Node.IsSecure, "precondition: core secure flag");
            var all = new StringBuilder();
            foreach (var n in frame.Nodes)
                all.Append(InspectorModel.Format(InspectorModel.Describe(frame.Nodes, n, frame, ins.LastInput, r.Ui.Window.FocusPath, null))).Append('\n');
            Assert.False(all.ToString().Contains(secret, StringComparison.Ordinal), "inspector rows show the secret");
            Assert.False(all.ToString().Contains("horse", StringComparison.Ordinal), "inspector rows show part of the secret");
            // The panel paints exactly these rows (Inspector.BuildPanel). Pick the field the way a user does and check again.
            var box = InspectorModel.FindById(frame.Nodes, "pwbox")!;
            ins.Activate(pick: true);
            r.Ui.Mouse.Click(box.Bounds.Center);
            r.Ui.Frame();
            Assert.True(ins.Selected is not null, "picked");
            Assert.False(r.Ui.SnapshotText().Contains(secret, StringComparison.Ordinal), "tree shows the secret");
            ins.Deactivate();
        });

        // The core recorder redacts secure-field text itself.
        t.Test("recorder: IncludeText = true must still redact text typed into a secure field", () =>
        {
            using var r = Rig.Open((h, w, c) => V.Root(h).Child(LocatorTests.Field(h, "pw", 10, 10)),
                new UiTestOptions { RecordInput = false }, init: (h, w, c) => { LocatorTests.Input(h, c, "pw", "Vault"); ((Entity<TextInput>)h.State["pw"]).Read(c).Secure = true; });
            var rec = r.Cx.StartRecording(includeText: true, r.Ui.Window);
            r.Ui.GetByLabel("Vault").Fill("swordfish");
            r.Ui.GetByLabel("Vault").Type("Zq9");
            r.Ui.Keyboard.Type("k7");
            var done = r.Ui.Window.StopRecording()!;
            var json = done.ToJson();
            Assert.False(json.Contains("swordfish", StringComparison.Ordinal) || json.Contains("Zq9", StringComparison.Ordinal) || json.Contains("\"q\"", StringComparison.Ordinal)
                || json.Contains("\"k\"", StringComparison.Ordinal) || json.Contains("k7", StringComparison.Ordinal), json);
            Assert.True(done.Events.Where(e => e.Kind is RecordedKind.Text or RecordedKind.KeyDown or RecordedKind.KeyUp && (e.Text is not null || e.KeyChar is not null || e.Redacted))
                .All(e => e.Redacted && e.Secure), "every text-bearing event is redacted and marked secure");
            Assert.True(done.Events.Any(e => e.Kind == RecordedKind.Text && e.Secure && e.TextLength == 9), "Fill stored as its length");
            Assert.Equal("swordfishZq9k7", ((Entity<TextInput>)r.H.State["pw"]).Read(r.Cx.App).Text, "precondition: the field got the text");
        });
    });
}
