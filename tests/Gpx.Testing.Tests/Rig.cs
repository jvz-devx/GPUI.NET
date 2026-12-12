namespace Gpx.Testing.Tests;

public sealed record SaveAction : IAction;

/// <summary>A test view whose body is a delegate, with counters the tests read.</summary>
sealed class Host : IRender<Host>
{
    public Func<Host, Window, Context<Host>, IIntoElement> Body = (_, _, _) => Ui.Empty();
    public int Clicks;
    public float ScrollY;
    public readonly List<string> Log = [];
    public readonly Dictionary<string, object> State = [];
    public FocusHandle? RootFocus;
    public IIntoElement Render(Window window, Context<Host> cx) => Body(this, window, cx);
    public T Get<T>(string key, T fallback) => State.TryGetValue(key, out var v) ? (T)v : fallback;
}

/// <summary>A headless app with one Host window and a session over it.</summary>
sealed class Rig : IDisposable
{
    public required TestAppContext Cx;
    public required Entity<Host> Host;
    public required UiSession Ui;
    public Host H => Cx.Read(Host);
    public void Dispose() { Ui.Dispose(); Cx.Dispose(); }

    public static Rig OpenField(string key, string label, UiTestOptions? options = null, string text = "") =>
        Open((host, _, _) => V.Root(host).Child(V.Field(host, key, 10, 10)), options,
            init: (host, _, context) => V.Input(host, context, key, label, text: text));

    public static Rig Open(Func<Host, Window, Context<Host>, IIntoElement> body, UiTestOptions? options = null,
        Action<Host, Window, Context<Host>>? init = null, Size? size = null)
    {
        var cx = TestAppContext.New(size ?? new Size(400, 300));
        cx.Update(app => { app.BindKeys(new KeyBinding("cmd-s", new SaveAction(), "TestHost")); TextInputActions.EnsureBindings(app); });
        var (host, vcx) = cx.AddWindowView<Host>((w, c) =>
        {
            var h = new Host { Body = body, RootFocus = c.FocusHandle() };
            init?.Invoke(h, w, c);
            return h;
        });
        return new Rig { Cx = cx, Host = host, Ui = UiSession.Headless(cx, vcx.Window, options) };
    }

    /// <summary>Changes the host after a virtual-time delay (a timer on the platform dispatcher).</summary>
    public void After(TimeSpan delay, Action<Host> change)
    {
        var host = Host;
        Cx.App.Spawn(async app =>
        {
            await app.BackgroundExecutor.Timer(delay);
#pragma warning disable GPX4003 // a host released before the timer fires is a test bug, so the throw should surface
            host.Update(app, (h, c) => { change(h); c.Notify(); return true; });
#pragma warning restore GPX4003
        });
    }
}

static class V
{
    public static Div Root(Host h) => Ui.Div().Id("root").KeyContext("TestHost").TrackFocus(h.RootFocus!).Relative().Size(Length.Full)
        .OnAction<SaveAction>((_, w, _) => { h.Log.Add("save"); w.Refresh(); });

    public static Div Field(Host h, string key, float x, float y) =>
        Ui.Div().Absolute().Left(Length.Px(x)).Top(Length.Px(y)).W(Length.Px(200)).H(Length.Px(24)).Child((Entity<TextInput>)h.State[key]);

    public static void Input(Host h, Context<Host> c, string key, string label, string text = "")
    {
        var e = TextInput.New(c, text, "");
        if (label.Length > 0) e.Read(c).AccessibleLabel = label;
        h.State[key] = e;
    }

    public static Div Button(Host h, string id, string label, float x, float y, float w = 80, float hgt = 24) =>
        Ui.Div().Id(id).Role(AccessibilityRole.Button).AriaLabel(label).Absolute().Left(Length.Px(x)).Top(Length.Px(y))
            .W(Length.Px(w)).H(Length.Px(hgt))
            .OnClick((_, win, _) => { h.Clicks++; h.Log.Add("click " + id); win.Refresh(); });
}
