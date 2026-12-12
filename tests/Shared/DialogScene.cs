using Gpx.Headless;
using static Gpx.Ui;

// The recording stores the final namespace segment in the action name (Tests::Save).
namespace Gpx.Input.Tests;

sealed record Save : IAction;
sealed record CloseDialog : IAction;

/// <summary>The application and input sequence behind dialog-focus-restore.json.</summary>
sealed class DialogScene : IRender<DialogScene>
{
    public bool Open;
    public int Saves;
    public readonly List<string> Log = [];
    FocusHandle? _other, _opener, _ok, _cancel, _restore;

    public static (TestAppContext cx, DialogScene scene) Start()
    {
        var scene = new DialogScene();
        var cx = TestAppContext.New(new Size(400, 300));
        cx.OpenWindow(() => scene);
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

    public IIntoElement Render(Window w, Context<DialogScene> c)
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

    public static InputRecording Record(TestAppContext cx, Action<Point>? inspect = null)
    {
        var w = cx.Window!;
        cx.StartRecording(includeText: true);
        // Picks target a different element than the app's next click: the platform counts a consumed pick click like any click
        // (AppKit clickCount, mirrored by the headless platform), so a pick on the same spot right before an app click turns that
        // click into a double click. The recording then still holds exactly what the app received (clicks: 2), and replays that.
        inspect?.Invoke(new Point(20, 15));                          // "other"
        cx.SimulateClick(new Point(20, 45));                 // opener
        cx.AdvanceClock(TimeSpan.FromMilliseconds(120));
        inspect?.Invoke(new Point(150 + 30, 100 + 15));              // ok button inside the dialog
        cx.SimulateKeystrokes("tab");                        // ok -> cancel
        cx.DispatchAction(new Save());                       // top-level action
        cx.PlatformWindow().SimulateResize(new Size(420, 320), w.ScaleFactor);
        cx.RunUntilParked();
        cx.AdvanceClock(TimeSpan.FromMilliseconds(80));
        cx.SimulateKeystrokes("escape");                     // close, restore focus to the opener
        cx.AdvanceClock(TimeSpan.FromMilliseconds(600));
        cx.SimulateClick(new Point(20, 45));                 // open again
        cx.SimulateScroll(new Point(20, 10), new Point(0, -12));
        inspect?.Invoke(new Point(150 + 30, 100 + 15));              // ok button (the app clicks cancel next)
        cx.SimulateClick(new Point(150 + 70 + 30, 100 + 15)); // cancel
        return w.StopRecording()!;
    }
}
