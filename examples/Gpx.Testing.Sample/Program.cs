using System.Text.RegularExpressions;
using Gpx;
using Gpx.Components;
using Gpx.Testing;
using GpxTestingSample;

// Runner-agnostic: each test is a method; a failure is an exception (Gpx.Testing throws GpxTestingException subclasses with the
// diagnostics in the message); the exit code is the number of failed tests. Artifacts go to GPX_TESTING_ARTIFACTS or ./ui-artifacts.
var tests = new (string Name, Action Body)[]
{
    ("sign up enables the button and greets the user", SignUpFlow),
    ("Tab reaches the Create account button and Space signs up", SignUpKeyboard),
    ("strict mode reports duplicates and missing elements with suggestions", StrictDiagnostics),
    ("a failing expectation writes artifacts and the password stays redacted", FailureArtifacts),
};
int failed = 0;
foreach (var (name, body) in tests)
{
    try { body(); Console.WriteLine($"PASS {name}"); }
    catch (Exception e) { failed++; Console.WriteLine($"FAIL {name}\n{e.Message}"); }
}
Console.WriteLine($"== Gpx.Testing.Sample: {tests.Length - failed} passed, {failed} failed");
return failed;

static UiTestOptions Options(string test) => new()
{
    TestName = test,
    ArtifactsDirectory = Environment.GetEnvironmentVariable("GPX_TESTING_ARTIFACTS") is { Length: > 0 } d ? d : Path.Combine(AppContext.BaseDirectory, "ui-artifacts"),
};

// A fresh headless app per test: deterministic, virtual clock, private clipboard. The session owns the app.
static UiSession Open(string test, out Entity<SignUp> view) =>
    UiSession.OpenHeadless<SignUp>((w, c) => new SignUp(w, c), out view, Options(test), new Size(400, 240), TextInputActions.EnsureBindings);

static void SignUpFlow()
{
    using var ui = Open("sign-up", out var view);
    var create = ui.GetByRole(AccessibilityRole.Button, "Create account");
    ui.Expect(create).ToBeDisabled();
    ui.GetByLabel("Email").Fill("ada@example.com");
    ui.GetByLabel("Password").Fill("correct horse");
    ui.Expect(create).ToBeEnabled();
    ui.GetByTestId("create-account").Click();                  // the same element, found by test id
    ui.Expect(ui.GetByRole(AccessibilityRole.StaticText, new Regex("^Welcome"))).ToHaveText("Welcome, ada@example.com");
    if (view.Read(ui.App).Accounts != 1) throw new Exception($"accounts: {view.Read(ui.App).Accounts}");
}

static void SignUpKeyboard()
{
    using var ui = Open("sign-up-keyboard", out var view);
    ui.GetByLabel("Email").Fill("ada@example.com");
    ui.GetByLabel("Password").Fill("correct horse");
    ui.Keyboard.Press("tab");
    ui.Expect(ui.GetByTestId("create-account")).ToBeFocused();
    ui.Keyboard.Press("space");
    var status = ui.GetByRole(AccessibilityRole.StaticText, "Welcome, ada@example.com");
    ui.Expect(status).ToBeVisible();
    if (view.Read(ui.App).Accounts != 1) throw new Exception($"accounts: {view.Read(ui.App).Accounts}");
}

static void StrictDiagnostics()
{
    using var ui = Open("strict", out _);
    // Two text inputs match: a single-element action fails at once and lists both, with a suggestion.
    try { ui.GetByRole(AccessibilityRole.TextInput).Fill("x"); throw new Exception("expected a strict-mode error"); }
    catch (LocatorException e) when (e.Message.Contains("resolved to 2 elements", StringComparison.Ordinal) && e.Message.Contains("Suggestion:", StringComparison.Ordinal)) { }
    // Nothing matches: the wait times out on the virtual clock and names the condition that never held.
    try { ui.GetByRole(AccessibilityRole.Button, "Sign in").Click(); throw new Exception("expected a timeout"); }
    catch (ActionabilityTimeoutException e) when (e.Message.Contains("attached: no element matches", StringComparison.Ordinal) && e.Message.Contains("Button \"Create account\"", StringComparison.Ordinal)) { }
}

static void FailureArtifacts()
{
    using var ui = Open("failure", out _);
    UiTestFailedException? failure = null;
    try
    {
        ui.Run(() =>
        {
            ui.GetByLabel("Email").Fill("grace@example.com");
            ui.GetByLabel("Password").Fill("hunter2-hunter2");
            ui.Expect(ui.GetByRole(AccessibilityRole.Button, "Create account")).WithTimeoutFrames(3).ToBeDisabled();   // wrong on purpose
        });
    }
    catch (UiTestFailedException e) { failure = e; }
    if (failure?.ArtifactsDirectory is not { } dir) throw new Exception("expected a failure with artifacts");
    foreach (var f in new[] { "failure.txt", "metadata.json", "input-recording.json", "semantic-tree.txt" })
        if (!File.Exists(Path.Combine(dir, f))) throw new Exception($"missing {f} in {dir}");
    foreach (var f in Directory.GetFiles(dir))
        if (File.ReadAllText(f).Contains("hunter2", StringComparison.Ordinal)) throw new Exception($"{Path.GetFileName(f)} contains the password");
    Console.WriteLine($"  (expected failure; artifacts: {dir})");
}
