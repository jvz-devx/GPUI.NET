using Gpx;
using Gpx.Components;
using Gpx.Headless;
using Gpx.Testing;
using System.Security.Cryptography;
using static Gpx.Ui;

namespace Gpx.Input.Tests;

sealed record CloseDialog : IAction;

/// <summary>A small app with a modal-ish dialog that remembers the focused element and restores it on close. Stands in for
/// Gpx.Kit's dialog in the first DX11 fixture until K's dialog lands.</summary>
sealed class DialogScene
{
    public bool Open;
    public int Saves;
    public readonly List<string> Log = [];
    FocusHandle? _other, _opener, _ok, _cancel, _restore;

    public static (TestAppContext cx, DialogScene scene) Start()
    {
        var scene = new DialogScene();
        var (cx, _) = Harness.Open(scene.Render);
        cx.Update(app =>
        {
            app.ActionRegistry.Register(new Save());
            app.ActionRegistry.Register(new CloseDialog());
            app.BindKeys(new KeyBinding("escape", new CloseDialog(), "Dialog"));
        });
        cx.RunUntilParked();
        return (cx, scene);
    }

    void OpenDialog(Window w)
    {
        _restore = w.FocusedHandle;
        Open = true;
        Log.Add("open");
        w.Focus(_ok!);
    }

    void Close(Window w, string why)
    {
        if (!Open) return;
        Open = false;
        Log.Add("close:" + why);
        if (_restore is not null) w.Focus(_restore);
        w.Refresh();
    }

    IIntoElement Render(Window w, Context<TestView> c)
    {
        _other ??= c.FocusHandle().TabStop(true);
        _opener ??= c.FocusHandle().TabStop(true);
        _ok ??= c.FocusHandle().TabStop(true);
        _cancel ??= c.FocusHandle().TabStop(true);
        var root = Div().Id("app").KeyContext("App").Size(Length.Full).Relative().Flex().FlexCol()
            .OnAction<Save>((_, _, _) => { Saves++; Log.Add("save"); })
            .Child(Div().Id("other").W(80).H(30).TrackFocus(_other).OnClick((_, _, _) => Log.Add("other")))
            .Child(Div().Id("opener").W(80).H(30).TrackFocus(_opener).OnClick((_, w2, _) => OpenDialog(w2)));
        if (Open)
            root = root.Child(Div().Id("dialog").KeyContext("Dialog").Absolute().Left(150).Top(100).W(200).H(100).Occlude()
                .Flex().FlexRow().Gap(10)
                .OnAction<CloseDialog>((_, w2, _) => Close(w2, "escape"))
                .Child(Div().Id("ok").W(60).H(30).TrackFocus(_ok).OnClick((_, w2, _) => Close(w2, "ok")))
                .Child(Div().Id("cancel").W(60).H(30).TrackFocus(_cancel).OnClick((_, w2, _) => Close(w2, "cancel"))));
        return root;
    }
}

static class ReplayTests
{
    // The committed fixture: the copy next to the test binary (the csproj copies tests/fixtures/input/ to testdata/), else the
    // source checkout. Regenerating (--record-fixture) writes the checkout's file.
    static string FixturePath(string name) => TestFiles.Find("tests/fixtures/input/" + name);
    static string FixtureSourcePath(string name) => TestFiles.InSourceTree("tests/fixtures/input/" + name);

    static void ValidateReplay(string text)
    {
        var rec = InputRecording.Parse(text);
        var (cx, scene) = DialogScene.Start();
        using (cx)
        {
            Assert.Equal(rec.FinalFocus, cx.Replay(rec));
            Assert.Equal("view-1/app/opener", rec.FinalFocus);
            Assert.False(scene.Open);
            Assert.Equal(1, scene.Saves);
        }
    }

    static void RecordFixture(string path, string text)
    {
        ValidateReplay(text);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(temporary, text);
            File.Move(temporary, path, overwrite: true);
        }
        finally { File.Delete(temporary); }
    }

    /// <summary>The scripted session behind the dialog fixture: open the dialog by clicking, tab inside it, save via an action,
    /// resize, close with escape, then open again and close with the cancel button.</summary>
    static InputRecording RecordDialogSession(out DialogScene scene, out TestAppContext cx)
    {
        (cx, scene) = DialogScene.Start();
        var w = cx.Window!;
        cx.StartRecording(includeText: true);
        cx.SimulateClick(new Point(20, 45));                 // opener
        cx.AdvanceClock(TimeSpan.FromMilliseconds(120));
        cx.SimulateKeystrokes("tab");                        // ok -> cancel
        cx.DispatchAction(new Save());                       // top-level action (recorded as an action event)
        cx.PlatformWindow().SimulateResize(new Size(420, 320), w.ScaleFactor);
        cx.RunUntilParked();
        cx.AdvanceClock(TimeSpan.FromMilliseconds(80));
        cx.SimulateKeystrokes("escape");                     // close, restore focus to the opener
        cx.AdvanceClock(TimeSpan.FromMilliseconds(600));
        cx.SimulateClick(new Point(20, 45));                 // open again
        cx.SimulateScroll(new Point(20, 10), new Point(0, -12));
        cx.SimulateClick(new Point(150 + 70 + 30, 100 + 15)); // cancel button
        return w.StopRecording()!;
    }

    public static void Register(TestRegistry t) => t.Group("replay", t =>
    {
        t.Test("record/dialog session records ids, virtual time, actions, resize; replay gives the same state and focus", () =>
        {
            var rec = RecordDialogSession(out var scene, out var cx);
            Assert.SequenceEqual(new[] { "open", "save", "close:escape", "open", "close:cancel" }, scene.Log);
            Assert.Equal("view-1/app/opener", rec.FinalFocus, "focus restored to the opener");
            Assert.True(rec.Events.Any(e => e.Kind == RecordedKind.MouseDown && e.Target == "view-1/app/opener"), "mouse targets carry element id paths");
            Assert.True(rec.Events.Any(e => e.Kind == RecordedKind.Action && e.Action is not null), "top-level action recorded");
            Assert.Equal(1, rec.Events.Count(e => e.Kind == RecordedKind.Action), "actions caused by keys (escape -> CloseDialog) are not recorded");
            Assert.True(rec.Events.Any(e => e.Kind == RecordedKind.Resize && e.Size == new Size(420, 320)), "resize recorded");
            Assert.True(rec.Events.Any(e => e.Kind == RecordedKind.Scroll), "scroll recorded");
            for (int i = 1; i < rec.Events.Count; i++) Assert.True(rec.Events[i].TimeMs >= rec.Events[i - 1].TimeMs, "monotonic timestamps");
            Assert.True(rec.Events[^1].TimeMs >= 800, "virtual clock time, not wall time");

            var json = rec.ToJson();
            var parsed = InputRecording.Parse(json);
            Assert.Equal(json, parsed.ToJson(), "JSON round-trips");

            var (cx2, scene2) = DialogScene.Start();
            var focus = cx2.Replay(parsed);
            Assert.Equal(rec.FinalFocus, focus);
            Assert.SequenceEqual(scene.Log, scene2.Log, "same handler sequence");
            Assert.Equal(scene.Saves, scene2.Saves);
            Assert.False(scene2.Open);
            Assert.Equal(cx.Window!.KeyContextPath(), cx2.Window!.KeyContextPath());
            Assert.Equal(rec.FinalDispatchPath, cx2.Window!.KeyContextPath());
        });

        t.Test("fixture/dialog-focus-restore.json replays to the recorded final focus (./gx record dialog-focus-restore regenerates)", () =>
        {
            const string Name = "dialog-focus-restore.json";
            var recording = RecordDialogSession(out _, out var context);
            using var recordedContext = context;
            var fresh = recording.ToJson().Replace("\r\n", "\n");
            if (t.RecordFixture) RecordFixture(FixtureSourcePath(Name), fresh + "\n");
            else
            {
                var text = File.ReadAllText(FixturePath(Name)).Replace("\r\n", "\n");
                Assert.Equal(fresh, text.TrimEnd('\n'), "recording format or behavior drifted from the committed fixture; run ./gx record dialog-focus-restore if intended");
                ValidateReplay(text);
            }
        });

        t.Test("invalid replay candidate leaves the existing fixture untouched", () =>
        {
            var scratch = Directory.CreateTempSubdirectory("gpx-input-replay-");
            try
            {
                var original = FixturePath("dialog-focus-restore.json");
                var path = Path.Combine(scratch.FullName, Path.GetFileName(original));
                File.Copy(original, path);
                var hash = SHA256.HashData(File.ReadAllBytes(path));
                var candidate = InputRecording.Parse(File.ReadAllText(path));
                candidate.FinalFocus = "wrong-focus";
                var failure = Assert.Throws<AssertionException>(() => RecordFixture(path, candidate.ToJson() + "\n"));
                Assert.True(failure.Message.Contains("wrong-focus", StringComparison.Ordinal));
                Assert.SequenceEqual(hash, SHA256.HashData(File.ReadAllBytes(path)));
                Assert.Equal(1, scratch.GetFiles().Length);
            }
            finally { scratch.Delete(recursive: true); }
        });

        t.Test("redaction/typed text is stored as lengths unless IncludeText; replay types placeholders", () =>
        {
            Entity<TextInput>? input = null;
            (TestAppContext, WindowHandle<TestView>) OpenField() { input = null; return Harness.Open((w, ctx) =>
            {
                input ??= TextInput.New(ctx, "", "");
                return Div().Id("form").W(200).H(30).Child(input);
            }); }
            var (cx, _) = OpenField();
            var first = input!;
            cx.Update(app => first.Read(app).FocusHandle.Focus(cx.Window!));
            cx.RunUntilParked();
            cx.StartRecording();
            cx.SimulateInput("hunter2");
            cx.SimulateKeystrokes("secondary-a backspace");   // cmd-a on macOS, ctrl-a on Windows/Linux (TextInput.DefaultBindings)
            cx.SimulateImeCommit("日本");
            var rec = cx.Window!.StopRecording()!;
            var json = rec.ToJson();
            foreach (var secret in new[] { "hunter2", "\"h\"", "日本", "\"2\"" })
                Assert.False(json.Contains(secret), "secret leaked into the recording: " + secret);
            Assert.True(rec.Events.Any(e => e.Redacted && e.Kind == RecordedKind.Text && e.TextLength == 2), "IME text stored as its length");
            Assert.True(rec.Events.Any(e => e.Keystroke == Keystroke.Parse("secondary-a").ToString()), "shortcuts (ctrl/cmd) are not text and stay readable");

            var (cx2, _) = OpenField();
            var second = input!;
            cx2.Update(app => second.Read(app).FocusHandle.Focus(cx2.Window!));
            cx2.RunUntilParked();
            cx2.Replay(InputRecording.Parse(json));
            Assert.Equal("xx", cx2.Read(second).Text, "redacted text replays as placeholders of the same length");
        });

        t.Test("errors/unknown event types and non-recordings fail with a clear message", () =>
        {
            var ex = Assert.Throws<FormatException>(() => InputRecording.Parse("{\"a\":1}"));
            Assert.True(ex.Message.Contains("gpx-input-recording"), ex.Message);
            var ex2 = Assert.Throws<FormatException>(() => InputRecording.Parse(
                "{\"format\":\"gpx-input-recording\",\"version\":1,\"window\":{\"width\":1,\"height\":1},\"events\":[{\"t\":0,\"type\":\"teleport\"}]}"));
            Assert.True(ex2.Message.Contains("teleport") && ex2.Message.Contains("mouse_down"), ex2.Message);
        });
    });
}
