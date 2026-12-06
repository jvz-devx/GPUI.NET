using Gpx;
using Gpx.ComponentKit;
using Gpx.ComponentKit.Base;
using Gpx.Headless;
using Gpx.Testing;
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
    // source checkout. Regenerating (GPX_UPDATE_FIXTURES=1) writes the checkout's file.
    static string FixturePath(string name) => TestFiles.Find("tests/fixtures/input/" + name);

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
            t.Test("kit-dialog-focus-restore fixture (Escape and Cancel return focus to the opener; GPX_UPDATE_FIXTURES=1 regenerates)", () =>
            {
                var (rec, scene, cx) = Record();
                Assert.SequenceEqual(new[] { "open", "dismiss", "open", "cancel" }, scene.Log, "recorded session");
                Assert.False(scene.Open);
                Assert.True(rec.FinalFocus is not null && rec.FinalFocus.EndsWith("opener", StringComparison.Ordinal), "final focus is the opener: " + rec.FinalFocus);

                const string Name = "kit-dialog-focus-restore.json";
                var fresh = rec.ToJson().Replace("\r\n", "\n");
                string path;
                if (Environment.GetEnvironmentVariable("GPX_UPDATE_FIXTURES") == "1")
                {
                    path = TestFiles.InSourceTree("tests/fixtures/input/" + Name);
                    Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                    File.WriteAllText(path, fresh + "\n");
                }
                else path = FixturePath(Name);
                var text = File.ReadAllText(path).Replace("\r\n", "\n");
                Assert.Equal(fresh, text.TrimEnd('\n'), "recording drifted from the committed fixture; rerun with GPX_UPDATE_FIXTURES=1 if intended");

                var scene2 = new Scene();
                var cx2 = scene2.Start();
                var focus = cx2.Replay(InputRecording.Parse(text));
                Assert.Equal(rec.FinalFocus, focus, "replay ends on the recorded focus");
                Assert.SequenceEqual(scene.Log, scene2.Log, "same handler sequence on replay");
                Assert.False(scene2.Open);
            });
        });
    }
}
