// GPUI.NET clean-consumer UI tests (lane N2). packaging/verify-consumer.sh creates a fresh "dotnet new console" test project next to the
// consumer app, adds ONLY the local Gpx.Testing package plus a project reference to the app (dotnet add package / dotnet add reference),
// copies this file in, builds and runs it. Runner-agnostic like Gpx.Testing itself: each test is a method, a failure is an exception, the
// exit code is the number of failed tests. Headless (Gpx.Platform.Headless, virtual clock): no window, no GPU, no pasteboard.
// The app project never references Gpx.Testing; verify-consumer.sh checks that its Native AOT binary contains none of it.
using Gpx;
using Gpx.Testing;
using GpxConsumer;

var artifacts = args.Length > 0 ? args[0] : Path.Combine(AppContext.BaseDirectory, "ui-artifacts");
var tests = new (string Name, Action Body)[]
{
    ("locator + click + assert: the Kit button increments the count", ButtonClick),
    ("switch and checkbox toggle through their accessible names", Toggles),
    ("strict mode: a locator that matches nothing times out with a diagnostic", MissingElement),
};
int failed = 0;
foreach (var (name, body) in tests)
{
    try { body(); Console.WriteLine($"PASS {name}"); }
    catch (Exception e) { failed++; Console.WriteLine($"FAIL {name}\n{e}"); }
}
Console.WriteLine($"== GpxConsumer.UiTests: {tests.Length - failed} passed, {failed} failed");
return failed;

UiSession Open(string test, out Entity<ConsumerView> view) =>
    UiSession.OpenHeadless<ConsumerView>((w, c) => new ConsumerView(), out view,
        new UiTestOptions { TestName = test, ArtifactsDirectory = artifacts }, new Size(480, 320));

void ButtonClick()
{
    using var ui = Open("consumer-button", out var view);
    var button = ui.GetByRole(AccessibilityRole.Button, "Click me");
    ui.Expect(button).ToBeVisible();
    ui.Expect(button).ToBeEnabled();
    ui.Expect(ui.GetByTestId("count")).ToHaveText("0 click(s)");
    button.Click();
    ui.Expect(ui.GetByTestId("count")).ToHaveText("1 click(s)");
    button.Click();
    ui.Expect(ui.GetByRole(AccessibilityRole.StaticText, "2 click(s)")).ToBeVisible();
    if (view.Read(ui.App).Clicks != 2) throw new Exception($"view state: clicks={view.Read(ui.App).Clicks}, expected 2");
}

void Toggles()
{
    using var ui = Open("consumer-toggles", out var view);
    var sw = ui.GetByRole(AccessibilityRole.Switch, "Notifications");
    var cb = ui.GetByRole(AccessibilityRole.CheckBox, "Accept");
    sw.Click();
    ui.Expect(sw).ToBeChecked();
    cb.Click();
    ui.Expect(cb).ToBeChecked();
    var v = view.Read(ui.App);
    if (!v.Notify || !v.Accepted) throw new Exception($"view state: notify={v.Notify} accepted={v.Accepted}");
}

void MissingElement()
{
    using var ui = Open("consumer-missing", out _);
    try
    {
        ui.GetByRole(AccessibilityRole.Button, "Does not exist").Click();
        throw new Exception("expected an ActionabilityTimeoutException");
    }
    catch (ActionabilityTimeoutException e) when (e.Message.Contains("Click me", StringComparison.Ordinal)) { }
}
