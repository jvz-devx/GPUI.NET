using Gpx;
using Gpx.Testing;
using Gpx.Testing.Mac;
using WorkbenchExample;

namespace WorkbenchUiTests;

/// <summary>One Workbench window under test: the session, the app state and the view. Opens headless or as a background real window.</summary>
sealed class Wb : IDisposable
{
    public required UiSession Ui;
    public required Entity<WorkbenchState> State;
    public required Entity<WorkbenchView> View;
    MacRealWindowDriver? _driver;

    public WorkbenchState S => State.Read(Ui.App);
    public Locator Grid => Ui.GetByRole(AccessibilityRole.Grid, "Orders");
    public Locator Palette => Ui.GetByRole(AccessibilityRole.Dialog, "Command palette");
    public Locator Cell(string name) => Grid.GetByRole(AccessibilityRole.Cell, name);
    /// <summary>The data row that shows the given customer (row identity by the visible text, as a user would find it).</summary>
    public Locator RowOf(string customer) => Grid.GetByRole(AccessibilityRole.Row).Filter(has: Ui.GetByRole(AccessibilityRole.Cell, customer));

    public void Dispose() { Ui.Dispose(); _driver?.Dispose(); }

    static readonly Size WindowSize = new(1280, 820);

    /// <summary>The key bindings Workbench's Program.cs installs (the view handles the actions).</summary>
    static void Bind(App app) => app.BindKeys(WorkbenchKeys.Bindings());

    public static UiTestOptions Options(string test, string mode)
    {
        // GPX_TESTING_ARTIFACTS set: always write artifacts there (the determinism check compares them run against run).
        var dir = Environment.GetEnvironmentVariable("GPX_TESTING_ARTIFACTS");
        return new UiTestOptions
        {
            TestName = mode + "-" + test,
            ArtifactsDirectory = dir is { Length: > 0 } ? dir : Path.Combine(AppContext.BaseDirectory, "ui-artifacts"),
            Artifacts = dir is { Length: > 0 } ? ArtifactPolicy.Always : ArtifactPolicy.OnFailure,
            // Real windows pump the run loop per retry frame; give them more frames than the headless default.
            TimeoutFrames = mode == "real" ? 240 : 60,
        };
    }

    public static Wb Headless(string test)
    {
        Entity<WorkbenchState>? state = null;
        var ui = UiSession.OpenHeadless<WorkbenchView>((w, c) => new WorkbenchView(state!, () => "headless", w, c), out var view, Options(test, "headless"),
            WindowSize, app => { Bind(app); state = app.New(() => new WorkbenchState()); });
        return new Wb { Ui = ui, State = state!, View = view };
    }

    public static Wb Real(string test)
    {
        Entity<WorkbenchState>? state = null;
        var driver = MacRealWindowDriver.Open<WorkbenchView>(null, (w, c) => new WorkbenchView(state!, () => "real window", w, c), out var view, WindowSize,
            app => { Bind(app); state = app.New(() => new WorkbenchState()); }, "Workbench UI test");
        try { return new Wb { Ui = new UiSession(driver, Options(test, "real")), State = state!, View = view, _driver = driver }; }
        catch { driver.Dispose(); throw; }
    }
}
