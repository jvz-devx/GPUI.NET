using Gpx.Components;
using Gpx.Headless;

namespace Gpx.Testing.Validation;

public sealed record PingAction : IAction;

/// <summary>View under test: the body is a delegate over a mutable state bag.</summary>
sealed class Probe : IRender<Probe>
{
    public Func<Probe, Window, Context<Probe>, IIntoElement> Body = (_, _, _) => Ui.Empty();
    public readonly Dictionary<string, object> S = [];
    public readonly List<string> Events = [];
    public FocusHandle? RootFocus;
    public readonly Dictionary<string, FocusHandle> Handles = [];
    public IIntoElement Render(Window window, Context<Probe> cx) => Body(this, window, cx);
    public T Get<T>(string key, T fallback) => S.TryGetValue(key, out var v) ? (T)v : fallback;
    public int Count(string prefix) => Events.Count(e => e.StartsWith(prefix, StringComparison.Ordinal));
}

sealed class Bench : IDisposable
{
    public required TestAppContext Cx;
    public required Entity<Probe> View;
    public required UiSession Ui;
    public Probe P => Cx.Read(View);
    public void Dispose() { Ui.Dispose(); Cx.Dispose(); }

    /// <summary>GPX_TESTING_ARTIFACTS set: every bench writes artifacts (Always) under it, named after the test.</summary>
    public static UiTestOptions Opts(string test, UiTestOptions? o = null)
    {
        var env = Environment.GetEnvironmentVariable("GPX_TESTING_ARTIFACTS");
        o ??= new UiTestOptions();
        if (env is { Length: > 0 } && o.ArtifactsDirectory is null) o = o with { ArtifactsDirectory = env, Artifacts = ArtifactPolicy.Always };
        return o with { TestName = "tv-" + test };
    }

    public static Bench Open(string test, Func<Probe, Window, Context<Probe>, IIntoElement> body, UiTestOptions? o = null,
        Action<Probe, Window, Context<Probe>>? init = null, Size? size = null)
    {
        var cx = TestAppContext.New(size ?? new Size(400, 300));
        cx.Update(app => { app.BindKeys(new KeyBinding("cmd-p", new PingAction(), "Probe")); TextInputActions.EnsureBindings(app); });
        var (view, vcx) = cx.AddWindowView<Probe>((w, c) =>
        {
            var p = new Probe { Body = body, RootFocus = c.FocusHandle() };
            init?.Invoke(p, w, c);
            return p;
        });
        return new Bench { Cx = cx, View = view, Ui = UiSession.Headless(cx, vcx.Window, Opts(test, o)) };
    }

    /// <summary>Changes the view once, delay of virtual time from now.</summary>
    public void At(TimeSpan delay, Action<Probe> change)
    {
        var v = View;
#pragma warning disable GPX4003 // a view released before the timer fires is a test bug, so the throw should surface
        Cx.App.Spawn(async app => { await app.BackgroundExecutor.Timer(delay); v.Update(app, (p, c) => { change(p); c.Notify(); return true; }); });
#pragma warning restore GPX4003
    }

    /// <summary>Changes the view every period, n times (n &lt; 0: forever).</summary>
    public void Every(TimeSpan period, int n, Action<Probe> change)
    {
        var v = View;
        Cx.App.Spawn(async app =>
        {
#pragma warning disable GPX4003 // a view released before the timer fires is a test bug, so the throw should surface
            for (int i = 0; n < 0 || i < n; i++) { await app.BackgroundExecutor.Timer(period); v.Update(app, (p, c) => { change(p); c.Notify(); return true; }); }
#pragma warning restore GPX4003
        });
    }
}

static class El
{
    public static Div Root(Probe p) => Ui.Div().Id("root").KeyContext("Probe").TrackFocus(p.RootFocus!).Relative().Size(Length.Full)
        .OnAction<PingAction>((_, w, _) => { p.Events.Add("ping"); w.Refresh(); });

    public static Div Box(string id, float x, float y, float w = 80, float h = 24) =>
        Ui.Div().Id(id).Absolute().Left(Length.Px(x)).Top(Length.Px(y)).W(Length.Px(w)).H(Length.Px(h));

    public static Div Button(Probe p, string id, string label, float x, float y, float w = 80, float h = 24) =>
        Box(id, x, y, w, h).Role(AccessibilityRole.Button).AriaLabel(label)
            .OnClick((e, win, _) => { p.Events.Add("click " + id); win.Refresh(); });

    public static Div Field(Probe p, string key, float x, float y) =>
        Ui.Div().Absolute().Left(Length.Px(x)).Top(Length.Px(y)).W(Length.Px(200)).H(Length.Px(24)).Child((Entity<TextInput>)p.S[key]);

    public static void Input(Probe p, Context<Probe> c, string key, string label, string placeholder = "", string text = "")
    {
        var e = TextInput.New(c, text, placeholder);
        if (label.Length > 0) e.Read(c).AccessibleLabel = label;
        p.S[key] = e;
    }

    public static string Text(Bench b, string key) => ((Entity<TextInput>)b.P.S[key]).Read(b.Cx.App).Text;
}

static class Has
{
    public static void All(string text, params string[] parts)
    {
        foreach (var s in parts) Assert.True(text.Contains(s, StringComparison.Ordinal), $"missing '{s}' in:\n{text}");
    }
    public static void None(string text, params string[] parts)
    {
        foreach (var s in parts) Assert.False(text.Contains(s, StringComparison.Ordinal), $"unexpected '{s}' in:\n{text}");
    }
}
