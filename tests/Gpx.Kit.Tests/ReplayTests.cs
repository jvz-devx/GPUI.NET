using Gpx;
using Gpx.ComponentKit;
using Gpx.ComponentKit.Base;
using Gpx.Headless;
using Gpx.Testing;
using System.Security.Cryptography;
using static Gpx.Ui;

namespace Gpx.ComponentKit.Tests;

/// <summary>DX11 first replay scenario with the real Kit dialog: closing a dialog (Escape, then Cancel) restores focus to its
/// opener. Uses C's recorder (Window.StartRecording / TestAppContext.Replay).</summary>
static class ReplayTests
{
    sealed class Scene
    {
        public bool Open;
        public readonly List<string> Log = [];
        public readonly KitAnchor Opener = new(), Cancel = new();

        public TestAppContext Start() => H.Open((w, app) => Div().P(20).Flex().FlexCol().Gap(8)
            .Child(Kit.Button("Open dialog").Id("opener").OnClick((_, w2, _) => { Open = true; Log.Add("open"); w2.Refresh(); }).AnchoredBy(Opener))
            .Child(Kit.Button("Other").Id("other"))
            .Child(Kit.Dialog("confirm", Open).Title("Discard changes?").Description("Unsaved edits will be lost.")
                .Footer(Kit.Button("Cancel").Id("cancel").Outline().OnClick((_, w2, _) => { Open = false; Log.Add("cancel"); w2.Refresh(); }).AnchoredBy(Cancel),
                        Kit.Button("Discard").Id("discard").Destructive().OnClick((_, w2, _) => { Open = false; Log.Add("discard"); w2.Refresh(); }))
                .OnOpenChange((v, w2, _) => { Open = v; Log.Add(v ? "open" : "dismiss"); w2.Refresh(); })), new Size(480, 360));
    }

    // The committed fixture: the copy next to the test binary (the csproj copies tests/fixtures/input/ to testdata/), else the
    // source checkout. Regenerating (--record-fixture) writes the checkout's file.
    static string FixturePath(string name) => TestFiles.Find("tests/fixtures/input/" + name);

    static void ValidateReplay(string text, Scene recorded)
    {
        var rec = InputRecording.Parse(text);
        var scene = new Scene();
        using var cx = scene.Start();
        var focus = cx.Replay(rec);
        Assert.Equal(rec.FinalFocus, focus, "replay ends on the recorded focus");
        Assert.SequenceEqual(recorded.Log, scene.Log, "same handler sequence on replay");
        Assert.False(scene.Open);
    }

    static void RecordFixture(string path, string text, Scene recorded)
    {
        ValidateReplay(text, recorded);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(temporary, text);
            File.Move(temporary, path, overwrite: true);
        }
        finally { File.Delete(temporary); }
    }

    static (InputRecording Rec, Scene Scene, TestAppContext Cx) Record()
    {
        var scene = new Scene();
        var cx = scene.Start();
        cx.StartRecording(includeText: true);
        cx.SimulateClick(H.Center(scene.Opener));
        cx.AdvanceClock(TimeSpan.FromMilliseconds(100));
        cx.SimulateKeystrokes("tab tab escape");
        cx.AdvanceClock(TimeSpan.FromMilliseconds(100));
        cx.SimulateClick(H.Center(scene.Opener));
        cx.AdvanceClock(TimeSpan.FromMilliseconds(100));
        cx.SimulateClick(H.Center(scene.Cancel));
        cx.RunUntilParked();
        return (cx.Window!.StopRecording()!, scene, cx);
    }

    public static void Register(TestRegistry t)
    {
        t.Group("replay", t =>
        {
            t.Test("kit-dialog-focus-restore fixture (Escape and Cancel return focus to the opener; ./gx record kit-dialog-focus-restore regenerates)", () =>
            {
                var (rec, scene, cx) = Record();
                using var recordedContext = cx;
                Assert.SequenceEqual(new[] { "open", "dismiss", "open", "cancel" }, scene.Log, "recorded session");
                Assert.False(scene.Open);
                Assert.True(rec.FinalFocus is not null && rec.FinalFocus.EndsWith("opener", StringComparison.Ordinal), "final focus is the opener: " + rec.FinalFocus);

                const string Name = "kit-dialog-focus-restore.json";
                var fresh = rec.ToJson().Replace("\r\n", "\n");
                if (t.RecordFixture) RecordFixture(TestFiles.InSourceTree("tests/fixtures/input/" + Name), fresh + "\n", scene);
                else
                {
                    var text = File.ReadAllText(FixturePath(Name)).Replace("\r\n", "\n");
                    Assert.Equal(fresh, text.TrimEnd('\n'), "recording drifted from the committed fixture; run ./gx record kit-dialog-focus-restore if intended");
                    ValidateReplay(text, scene);
                }
            });

            t.Test("invalid replay candidate leaves the existing fixture untouched", () =>
            {
                var scratch = Directory.CreateTempSubdirectory("gpx-kit-replay-");
                try
                {
                    var original = FixturePath("kit-dialog-focus-restore.json");
                    var path = Path.Combine(scratch.FullName, Path.GetFileName(original));
                    File.Copy(original, path);
                    var hash = SHA256.HashData(File.ReadAllBytes(path));
                    var (candidate, scene, cx) = Record();
                    using var recordedContext = cx;
                    candidate.FinalFocus = "wrong-focus";
                    var failure = Assert.Throws<AssertionException>(() => RecordFixture(path, candidate.ToJson() + "\n", scene));
                    Assert.True(failure.Message.Contains("replay ends on the recorded focus", StringComparison.Ordinal));
                    Assert.SequenceEqual(hash, SHA256.HashData(File.ReadAllBytes(path)));
                    Assert.Equal(1, scratch.GetFiles().Length);
                }
                finally { scratch.Delete(recursive: true); }
            });
        });
    }
}
