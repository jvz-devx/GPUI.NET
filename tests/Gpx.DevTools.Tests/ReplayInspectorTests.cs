// M2 lane 2 (worker R): DX10 inspector x DX11 record/replay integration, headless. Owner tests for each half live in
// InspectorTests.cs (DevTools) and tests/Gpx.Input.Tests/ReplayTests.cs (recorder); these check that they work together:
//  - a committed fixture replays the same way twice with the inspector active, and the inspector model of a picked node is identical
//    both times and matches the layout numbers;
//  - inspector input (hotkey, pick, hover, select, Escape) never reaches a recording, and recordings stay redacted by default.
// Test names carry the fixture name so `./gx replay dialog-focus-restore` runs them next to the recorder's own fixture test.
using Gpx;
using Gpx.DevTools;
using Gpx.Headless;
using Gpx.Testing;
using static Gpx.Ui;

namespace Gpx.DevTools.Tests;

sealed record Save : IAction;
sealed record CloseDialog : IAction;

/// <summary>The scene behind tests/fixtures/input/dialog-focus-restore.json, element for element the same as DialogScene in
/// tests/Gpx.Input.Tests/ReplayTests.cs (same ids, sizes, key context, actions "Tests::Save"/"Tests::CloseDialog"), so the committed
/// fixture replays here unchanged.</summary>
sealed class DialogScene
{
    public bool Open;
    public int Saves;
    public readonly List<string> Log = [];
    FocusHandle? _other, _opener, _ok, _cancel, _restore;

    public static (TestAppContext cx, DialogScene scene) Start()
    {
        var scene = new DialogScene();
        var cx = TestAppContext.New(new Size(400, 300));
        cx.OpenWindow(() => new TestView(scene.Render));
        cx.SimulateWindowActivation(true);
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

static class ReplayInspectorTests
{
    const string Fixture = "dialog-focus-restore.json";
    static readonly string[] ExpectedLog = ["open", "save", "close:escape", "open", "close:cancel"];

    static string FixturePath(string name)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "Gpx.slnx"))) dir = dir.Parent;
        if (dir is null) throw new InvalidOperationException("project root (Gpx.slnx) not found above " + AppContext.BaseDirectory);
        return Path.Combine(dir.FullName, "tests", "fixtures", "input", name);
    }

    /// <summary>One fresh context: inspector installed and active, the committed fixture replayed, then the node under the recorded
    /// opener click picked. Returns everything the comparison needs.</summary>
    static (string? Focus, InspectorNode Picked, Bounds? Layout, string[] Rows, List<string> Log, long FramesSeen) ReplayWithInspector(InputRecording rec)
    {
        var (cx, scene) = DialogScene.Start();
        var w = cx.Window!;
        var ins = Inspector.Install(w);
        // Panel off: it prints the previous frame's text-cache counters, which differ between two contexts in one process (shared
        // glyph cache), and its glyphs would then change the scene counts. Outline, frame capture and the model are unaffected.
        ins.ShowPanel = false;
        ins.Activate();
        cx.RunUntilParked(); cx.Draw();
        var first = Assert.NotNull(ins.LastFrame, "inspector receives frames before the replay").Frame;
        var focus = cx.Replay(rec);
        cx.Draw();
        Assert.True(ins.Active, "the replay did not turn the inspector off");
        long frames = ins.LastFrame!.Frame - first;
        // Pick at the recorded click point of the opener (what a user's click in pick mode does), with a deterministic last reason.
        var picked = Assert.NotNull(ins.SelectAt(new Point(20, 45)), "picked a node at the opener");
        cx.Draw();
        var sel = Assert.NotNull(ins.Selected, "selection survives the next frame");
        // Timings vary; FocusId/handle numbers are process-wide counters (a second context in the same process gets new ones), so
        // they are normalized; focus is compared through the element-id focus path and the per-node focus state instead.
        var rows = ins.Rows(cx.App).Where(r => r.Key != "time ms")
            .Select(r => r.Section + "." + r.Key + " = " + System.Text.RegularExpressions.Regex.Replace(r.Value, @"(FocusId\(|focus #)\d+", "$1N")).ToArray();
        return (focus, sel, w.BoundsOfElement("view-1/app/opener"), rows, scene.Log, frames);
    }

    /// <summary>The scripted dialog session of the fixture (same steps and virtual times as Input.Tests' RecordDialogSession). With
    /// an inspector, it is used between the steps: hotkey, hover, click-select and Escape, on the element the next step targets.</summary>
    static InputRecording RecordDialogSession(bool withInspector, out DialogScene scene, out Inspector? inspector)
    {
        (var cx, scene) = DialogScene.Start();
        var w = cx.Window!;
        var ins = withInspector ? Inspector.Install(w) : null;
        inspector = ins;
        cx.StartRecording(includeText: true);
        void Inspect(Point p)
        {
            if (ins is null) return;
            cx.SimulateKeystrokes("cmd-alt-i");               // toggle: on + pick mode
            Assert.True(ins.Active && ins.PickMode, "hotkey turned pick mode on");
            cx.SimulateMouseMove(p); cx.Draw();              // hover highlight
            Assert.NotNull(ins.Hovered, "hover highlighted a node");
            cx.SimulateClick(p); cx.Draw();                  // select
            Assert.NotNull(ins.Selected, "click selected a node");
            cx.SimulateKeystrokes("escape");                  // selection shown: Escape turns the inspector off
            Assert.False(ins.Active, "Escape turned the inspector off");
        }
        // Picks target a different element than the app's next click: the platform counts a consumed pick click like any click
        // (AppKit clickCount, mirrored by the headless platform), so a pick on the same spot right before an app click turns that
        // click into a double click. The recording then still holds exactly what the app received (clicks: 2), and replays that.
        Inspect(new Point(20, 15));                          // "other"
        cx.SimulateClick(new Point(20, 45));                 // opener
        cx.AdvanceClock(TimeSpan.FromMilliseconds(120));
        Inspect(new Point(150 + 30, 100 + 15));              // ok button inside the dialog
        cx.SimulateKeystrokes("tab");                        // ok -> cancel
        cx.DispatchAction(new Save());                       // top-level action
        cx.PlatformWindow().SimulateResize(new Size(420, 320), w.ScaleFactor);
        cx.RunUntilParked();
        cx.AdvanceClock(TimeSpan.FromMilliseconds(80));
        cx.SimulateKeystrokes("escape");                     // close, restore focus to the opener
        cx.AdvanceClock(TimeSpan.FromMilliseconds(600));
        cx.SimulateClick(new Point(20, 45));                 // open again
        cx.SimulateScroll(new Point(20, 10), new Point(0, -12));
        Inspect(new Point(150 + 30, 100 + 15));              // ok button (the app clicks cancel next)
        cx.SimulateClick(new Point(150 + 70 + 30, 100 + 15)); // cancel
        return w.StopRecording()!;
    }

    public static void Register(TestRegistry t) => t.Group("replay+inspector", t =>
    {
        t.Test("dialog-focus-restore.json replays twice in fresh contexts with the inspector active: same final focus, same picked-node model, bounds = layout", () =>
        {
            var rec = InputRecording.Parse(File.ReadAllText(FixturePath(Fixture)));
            var a = ReplayWithInspector(rec);
            var b = ReplayWithInspector(rec);
            foreach (var (run, name) in new[] { (a, "first"), (b, "second") })
            {
                Assert.Equal(rec.FinalFocus, run.Focus, name + " replay: final focus");
                Assert.SequenceEqual(ExpectedLog, run.Log, name + " replay: handler sequence (Escape reached the dialog)");
                Assert.True(run.FramesSeen > 0, name + ": the inspector saw the replayed frames");
                Assert.Equal("opener", run.Picked.Id?.Last.ToString(), name + ": picked node");
                // Layout numbers: app is a flex column at the origin; "other" 80x30 at y 0, "opener" 80x30 right below it.
                Assert.Equal(new Bounds(0, 30, 80, 30), run.Picked.Bounds, name + ": picked bounds");
                Assert.Equal((Bounds?)run.Picked.Bounds, run.Layout, name + ": inspector bounds = the window's laid-out hitbox bounds");
                string Row(string key) => run.Rows.FirstOrDefault(r => r.StartsWith(key + " = ", StringComparison.Ordinal))
                    ?? throw new AssertionException($"no row {key}:\n{string.Join("\n", run.Rows)}");
                Assert.Equal("layout.bounds = x 0 y 30 w 80 h 30", Row("layout.bounds"));
                Assert.True(Row("state.focus").Contains("focused yes", StringComparison.Ordinal), Row("state.focus"));
                Assert.True(Row("focus.path").Contains("opener", StringComparison.Ordinal), Row("focus.path"));
                Assert.True(Row("frame.reason").Contains("select", StringComparison.Ordinal), Row("frame.reason"));
            }
            var diff = a.Rows.Zip(b.Rows).Where(p => p.First != p.Second).Select(p => p.First + "  <>  " + p.Second).ToList();
            Assert.True(a.Rows.Length == b.Rows.Length && diff.Count == 0, "inspector model (all rows but timings) differs between the replays:\n" + string.Join("\n", diff));
        });

        t.Test("dialog-focus-restore.json session with inspector use between the steps records the same JSON as without it (= the committed fixture)", () =>
        {
            var plain = RecordDialogSession(false, out var s1, out _);
            var inspected = RecordDialogSession(true, out var s2, out var ins);
            Assert.SequenceEqual(ExpectedLog, s1.Log);
            Assert.SequenceEqual(s1.Log, s2.Log, "inspector use changed what the app saw");
            Assert.False(ins!.Active);
            var json = inspected.ToJson();
            var pl = plain.ToJson().Split('\n'); var il = json.Split('\n');
            var firstDiff = Enumerable.Range(0, Math.Min(pl.Length, il.Length)).FirstOrDefault(i => pl[i] != il[i], -1);
            Assert.True(firstDiff < 0 && pl.Length == il.Length, $"inspector use changed the recording (line {firstDiff}: '{(firstDiff >= 0 ? pl[firstDiff].Trim() : "")}' vs '{(firstDiff >= 0 ? il[firstDiff].Trim() : "")}'; {pl.Length} vs {il.Length} lines)\n{json}");
            Assert.Equal(File.ReadAllText(FixturePath(Fixture)).TrimEnd('\n'), json, "recording with inspector use = committed fixture");
            Assert.False(json.Contains("cmd-alt-i", StringComparison.Ordinal), "hotkey (down or up) not recorded");
        });

        t.Test("redaction: with the inspector picking, typed keys are still redacted by default and no inspector event is recorded", () =>
        {
            var (cx, scene) = DialogScene.Start();
            var w = cx.Window!;
            var ins = Inspector.Install(w);
            cx.StartRecording();                              // default options: IncludeText off
            cx.SimulateKeystrokes("cmd-alt-i");               // inspector on, pick mode
            cx.SimulateMouseMove(new Point(20, 45)); cx.Draw();
            Assert.Equal("opener", ins.Hovered?.Id?.Last.ToString());
            cx.SimulateKeystrokes("h u n t e r 2");           // keys are not the inspector's: the app gets them, redacted
            cx.SimulateClick(new Point(20, 15)); cx.Draw();   // pick "other": inspector only, the app must not see it
            Assert.Equal("other", ins.Selected?.Id?.Last.ToString());
            cx.SimulateKeystrokes("escape");                  // selection shown: inspector off
            Assert.False(ins.Active);
            cx.SimulateClick(new Point(20, 45));              // app click: opens the dialog
            var rec = w.StopRecording()!;
            var json = rec.ToJson();
            Assert.False(rec.IncludeText);
            Assert.True(scene.Open && !scene.Log.Contains("other"), "app saw only its own click: " + string.Join(",", scene.Log));
            var keys = rec.Events.Where(e => e.Kind is RecordedKind.KeyDown or RecordedKind.KeyUp).ToList();
            Assert.Equal(14, keys.Count, "7 typed keys, down + up; no hotkey or Escape events");
            Assert.True(keys.All(e => e.Redacted && e.TextLength == 1 && e.Keystroke is null && e.KeyChar is null), json);
            foreach (var secret in new[] { "hunter2", "\"h\"", "\"2\"", "cmd-alt-i", "escape", "alt-cmd" })
                Assert.False(json.Contains(secret, StringComparison.Ordinal), "leaked into the recording: " + secret);
            Assert.Equal(1, rec.Events.Count(e => e.Kind == RecordedKind.MouseDown), "only the app's click is recorded");
            Assert.Equal(1, rec.Events.Count(e => e.Kind == RecordedKind.MouseUp), "the pick click's mouse-up is not recorded either");
            Assert.Equal("view-1/app/opener", rec.Events.First(e => e.Kind == RecordedKind.MouseDown).Target);
        });
    });
}
