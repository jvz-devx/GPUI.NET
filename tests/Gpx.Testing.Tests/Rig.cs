using Gpx.Components;
using Gpx.Headless;

namespace Gpx.Testing.Tests;

public sealed record SaveAction : IAction;

/// <summary>A test view whose body is a delegate, with counters the tests read.</summary>
sealed class Host : IRender<Host>
{
    public Func<Host, Window, Context<Host>, IIntoElement> Body = (_, _, _) => Ui.Empty();
    public int Clicks, LastClickCount;
    public Modifiers LastModifiers;
    public bool Hovered;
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

    public static Rig Open(Func<Host, Window, Context<Host>, IIntoElement> body, UiTestOptions? options = null,
        Action<Host, Window, Context<Host>>? init = null, Size? size = null)
    {
        var cx = TestAppContext.New(size ?? new Size(400, 300));
        cx.Update(app => { app.BindKeys(new KeyBinding("cmd-s", new SaveAction(), "TestHost")); TextInput.EnsureDefaultBindings(app); });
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
            host.Update(app, (h, c) => { change(h); c.Notify(); return true; });
        });
    }

    /// <summary>Changes the host every period, count times (count &lt; 0: forever).</summary>
    public void Every(TimeSpan period, int count, Action<Host> change)
    {
        var host = Host;
        Cx.App.Spawn(async app =>
        {
            for (int i = 0; count < 0 || i < count; i++)
            {
                await app.BackgroundExecutor.Timer(period);
                host.Update(app, (h, c) => { change(h); c.Notify(); return true; });
            }
        });
    }
}

static class V
{
    public static Div Root(Host h) => Ui.Div().Id("root").KeyContext("TestHost").TrackFocus(h.RootFocus!).Relative().Size(Length.Full)
        .OnAction<SaveAction>((_, w, _) => { h.Log.Add("save"); w.Refresh(); });

    public static Div Button(Host h, string id, string label, float x, float y, float w = 80, float hgt = 24) =>
        Ui.Div().Id(id).Role(AccessibilityRole.Button).AriaLabel(label).Absolute().Left(Length.Px(x)).Top(Length.Px(y))
            .W(Length.Px(w)).H(Length.Px(hgt))
            .OnClick((e, win, _) => { h.Clicks++; h.LastClickCount = e.Down?.ClickCount ?? 0; h.LastModifiers = e.Down?.Modifiers ?? default; h.Log.Add("click " + id); win.Refresh(); });
}
