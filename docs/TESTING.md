# Testing Gpx UIs with Gpx.Testing

Gpx.Testing is a dev-only library for UI tests of Gpx apps. It finds elements in the accessibility tree (role, name,
label, test id), waits until they can take input, drives them through the app's real input path and checks the result.
It is not a test runner: use it from xUnit, NUnit, MSTest or a console program.

Status: 0.x. Source: `src/Gpx.Testing` (headless, AOT/trim clean) and `src/Gpx.Testing/Mac` (opt-in real window). The
Gpx.Testing package holds only the headless library; reference Gpx.Testing.Mac as a project from a checkout.

`UiDriver` is not an extension point. Its public members are `Mode`, `Window`, `App` and `Dispose`; the driver protocol
(input, frames, clock, clipboard, capture) is internal, implemented only by the headless driver and
`MacRealWindowDriver`. Start a session with `UiSession.Headless(...)` or `new UiSession(MacRealWindowDriver.Open(...))`.

## Keep it out of your app

Reference Gpx.Testing only from a test project, so a Release or Native AOT build of the app contains none of it. The
Workbench check in [Tests and pr-check](DEV-LOOP.md#tests-and-pr-check) greps the AOT binary for Gpx.Testing names
and expects 0 hits.

Your app needs no test code. Elements are found through accessibility data you already ship (`.Role(...)`,
`.AriaLabel(...)`, `.AccessibilityId(...)`). The test id is `.AccessibilityId("...")`, which is also the AXIdentifier.

## Quick start (headless)

From the checkout root, with the SDK from [Getting started](GETTING-STARTED.md#your-first-counter), create a console
project outside the checkout, copy [SignUp.cs](../examples/Gpx.Testing.Sample/SignUp.cs) (the view under test) into it
and reference Gpx.Components and Gpx.Testing:

```sh
GPX_SOURCE=$(pwd -P)
cd "$(mktemp -d)"
cp "$GPX_SOURCE/global.json" .
dotnet new console -n SignUpCheck --no-restore
cp "$GPX_SOURCE/examples/Gpx.Testing.Sample/SignUp.cs" SignUpCheck/
dotnet add SignUpCheck reference "$GPX_SOURCE/src/Gpx.Components/Gpx.Components.csproj" "$GPX_SOURCE/src/Gpx.Testing/Gpx.Testing.csproj"
```

Replace `SignUpCheck/Program.cs` with this, then `dotnet run --project SignUpCheck`:

```csharp
using Gpx;
using Gpx.Components;
using Gpx.Testing;
using GpxTestingSample;

using var ui = UiSession.OpenHeadless<SignUp>((w, c) => new SignUp(w, c), out var view,
    new UiTestOptions { TestName = "sign up" }, new Size(400, 240), TextInputActions.EnsureBindings);

var create = ui.GetByRole(AccessibilityRole.Button, "Create account");
ui.Expect(create).ToBeDisabled();
ui.GetByLabel("Email").Fill("ada@example.com");
ui.GetByLabel("Password").Fill("correct horse");
ui.Expect(create).ToBeEnabled();
create.Click();
const string welcome = "Welcome, ada@example.com";
ui.Expect(ui.GetByRole(AccessibilityRole.StaticText, welcome)).ToHaveText(welcome);
Console.WriteLine("PASS: sign up");
```

It prints `PASS: sign up` and exits 0. A failed action or expectation throws (`ActionabilityTimeoutException`,
`ExpectationFailedException` or `LocatorException`) with the condition that failed and a tree excerpt, and the process
exits nonzero.

`OpenHeadless` creates a fresh `TestAppContext` (headless platform, virtual clock, private clipboard), runs the setup
(key bindings, globals), opens the window and returns a session that owns the app. It writes no artifacts unless you set
`UiTestOptions.ArtifactsDirectory` ([Artifacts](#artifacts)). For a context you already have, use
`UiSession.Headless(testAppContext, window)` or `UiSession.Headless(visualTestContext)`.

The full [sample](../examples/Gpx.Testing.Sample/Program.cs) runs on Linux, macOS and Windows:

```sh
dotnet run --project examples/Gpx.Testing.Sample
```

A larger example: [Workbench UI tests](../examples/WorkbenchUiTests/Scenarios.cs).

## Locators

A locator is a query that re-runs every frame. Nothing resolves until an action or assertion runs.

| Query | Matches |
|---|---|
| `GetByRole(role, name?)` | role, and the accessible name (label; for text inputs the placeholder when there is no label) |
| `GetByLabel(text)` | the accessible label (aria-label / TextInput.AccessibleLabel); not StaticText nodes, whose name is their text |
| `GetByText(text, exact: false)` | name or value containing the text, case-insensitive; innermost match only |
| `GetByTestId(id)` | `.AccessibilityId(id)` |
| `GetByPlaceholder(text)` | the placeholder of a text input |
| `Where(predicate, description)` | any `AccessibilityNode` predicate |

Names take a `TextMatch`: a string is exact, a `Regex` is a pattern, `TextMatch.Contains("x")` is a case-insensitive
substring. Chain to scope: `ui.GetByRole(Dialog, "Command palette").GetByRole(ListItem, "Toggle sidebar")`. Pick with
`Nth(i)` (negative counts from the end), `First()`, `Last()`. Narrow with
`Filter(hasText:, has:, hasNot:, visible:, predicate:)`; `has`/`hasNot` run inside each candidate.

F# does not convert a string to the name of `GetByRole`. Write `TextMatch.Exact "Save"`. See
[headless tests in F#](FSHARP.md#headless-tests).

Only elements with both `.Id(...)` and `.Role(...)` are in the tree, plus plain text as StaticText nodes (not inside a
button, item or other node named from its content), so `GetByText("Saved")` finds a status line. Gpx.Testing turns
accessibility collection on.

Actions and single-element assertions need exactly one match. Several matches fail at once and list every candidate
(role, name, test id, bounds, visible, enabled, element id, tree path) with a narrower locator to try. No match makes the
action wait; on timeout the message lists elements with the requested role, or the top of the tree.

## Actionability

Before acting, Gpx.Testing waits until all of these hold:

| Condition | Meaning |
|---|---|
| attached | exactly one element matches |
| visible | non-empty bounds inside the viewport and every clip (scroll containers) |
| enabled | neither it nor an ancestor is disabled |
| editable | (Fill/Type/Clear) it is a text input; anything else fails at once |
| stable | its bounds are the same on two frames in a row |
| receives pointer events | (pointer actions) after moving the pointer to the click point and drawing a frame, the locator still resolves to the same element with the same bounds (if a hover handler removes or moves it, the action retries), and the window's hit test there includes it or a descendant. Non-blocking overlays do not occlude; a blocking one (`.Occlude()`) does and is named |

Waiting never uses the wall clock. Each retry advances the virtual clock by `FrameStep` (16 ms), runs until parked and
draws a frame. The budget is `TimeoutFrames` (60) or `Timeout` (1 s virtual), whichever ends first. The last step is
clamped so the last attempt lands exactly on `Timeout` (100 ms timeout, 16 ms frames: attempts at 0, 16, …, 96, 100 ms).
A 1 s timeout costs a few real milliseconds. `ActionabilityTimeoutException` names the condition that never held, the
last value seen (both bounds of a moving element, or the element in front) and a tree excerpt.
`ClickOptions { Force = true }` skips the checks.

The virtual clock does not drive `Task.Delay` or `Task.Run`; see
[waiting on async work](API-GUIDE.md#to-do-x-write-y) for the `BackgroundExecutor` replacements and
`FailOnSpawnFault`. `UiSession.Run` reports the number of unfinished spawns on timeout, and includes the first Spawn
fault's message in the failure and `failure.txt`.

## Actions

| Action | How the input arrives |
|---|---|
| `Click`, `DoubleClick` (`ClickOptions`: modifiers, button, position, click count) | mouse move, down, up through the platform window, as the OS sends them |
| `Hover` | mouse move |
| `Wheel(dx, dy)` | scroll-wheel event at the element (positive dy scrolls down) |
| `Fill(text)`, `Clear()` | focus, then replace the whole text through the window's input handler (IME/NSTextInputClient path) |
| `Type(text)` | focus, then text input events one at a time (insertText path) |
| `Press("cmd-shift-k")` | focus, then keystrokes through the keymap (bindings, key contexts) |
| `Focus()` | the element's accessibility Focus action (its tracked focus handle); never a click |
| `Blur()` | `Window.Blur()` when the element has focus |
| `Perform(AccessibilityAction)` | the element's accessibility action |
| `ui.Keyboard.Press/Type/InsertText` | the same, to whatever has focus |
| `ui.Clipboard.ReadText/WriteText` | the private clipboard only (headless: in memory; real window: the driver's named pasteboard) |
| `ui.Mouse` | raw pointer input without checks |

How `Fill`, `Type` and `Press` focus (nothing happens when the element already has keyboard or accessibility focus):

1. An element with a focus handle is focused through it, as `Focus()` does. No click is sent, so `Press("x")` on a
   button never fires its click handler. The recording stores a `focus` event (format version 2) with the element id,
   and `TestAppContext.Replay` focuses the same element, so recorded typing replays into the right field.
2. Focusing does not move a text input's caret: it stays at the end of text set with `TextInput.New(cx, text)` /
   `SetText`, otherwise after the last edit or selection. `Fill` replaces all text; `Type` inserts at the caret
   (replacing a selection); `Press` sends keys as is. Move the caret first with `Press("home")`, `Press("cmd-a")` or a
   positioned `Click`.
3. A text input without a focus handle gets one click at its center when the hit test reaches it, which also places the
   caret. Any other element without a focus handle fails with `LocatorException`; click it (or focus its container)
   yourself and send keys with `ui.Keyboard.Press`.

## Assertions

`ui.Expect(locator)` retries within the same frame/time budget. `.Not` negates; `.WithTimeoutFrames(n)` changes the
budget. Assertions: `ToBeVisible`, `ToBeHidden`, `ToBeEnabled`, `ToBeDisabled`, `ToBeFocused`, `ToBeAttached`,
`ToBeSelected`, `ToBeChecked`, `ToHaveText` (name, else value), `ToHaveValue`, `ToHaveAccessibleName`,
`ToHaveAccessibleDescription`, `ToHaveRole`, `ToHaveTestId`, `ToHaveCount`. `locator.WaitFor(state)` is strict in
every state, like an action: two or more matches fail at once. To wait until every match is gone (say, all toasts
closed), use `ui.Expect(locator).ToHaveCount(0)`, which is not strict and retries. A failure reads:

```
Expect(GetByRole(Grid, "Orders") >> GetByRole(TextInput)).ToBeFocused() failed after 60 retry frames (960 ms virtual; budget 60 frames / 1000 ms).
  expected: focused
  actual:   not focused (keyboard focus: view-2/workbench/main:panel/orders)
  element:  TextInput "" value="Litware Foods 1" bounds=(408, 149, 210×23) visible enabled id=… path=TabPanel "Orders" > Grid "Orders" > Row [row 1] > Cell [row 1, col 1] > TextInput ""
Tree excerpt (last frame):
  …
```

All exceptions derive from `GpxTestingException`: `LocatorException`, `ActionabilityTimeoutException`,
`ExpectationFailedException`, `WaitTimeoutException`, `ModeBoundaryException`, `UiTestFailedException`.

## Artifacts

Artifacts are off until `UiTestOptions.ArtifactsDirectory` is set (default null); a failure message then ends with
`artifacts: off (set UiTestOptions.ArtifactsDirectory …)`. Use a test-scoped directory, such as the runner's output.
`UiTestOptions.Artifacts` is `OnFailure` (default), `Always` or `Never`. Files go to
`ArtifactsDirectory/<sanitized TestName>`: letters, digits, `.`, `_` and `-` stay, anything else becomes `-`, and a
changed name gets `-` plus 8 hex digits of a hash of the full name, so different names never share a directory
(`"login: ok"` → `login-ok-<hash>`; `"login-ok"` stays). Wrap a test body in `ui.Run(() => ...)` so a failure writes
them and is rethrown as `UiTestFailedException` with the directory and mode; `ui.WriteArtifacts()` writes on demand.

Await async setup before `ui.Run`. Call it on the session's UI thread and keep UI work and assertions synchronous there;
do not start work that outlives the callback or block the UI thread on it. `Run` records a failure when the target
method has an async state-machine marker. It cannot see async work behind a synchronous callback, such as an
`asyncAction.Invoke` method group or a lambda that calls an `async void` method.

Only `ui.Run` knows the outcome: `metadata.json` says `"outcome": "passed"` or `"failed"`. Artifacts written outside it
(`WriteArtifacts()`, or `Always` at dispose) say `"no-failure-observed"` with an `outcomeNote`, even if the test threw
outside `Run`, and have no failure.txt.

| File | Content |
|---|---|
| `failure.txt` | the failure message |
| `input-recording.json` | every input the test sent, `gpx-input-recording` format; `TestAppContext.Replay(recording, window)` replays it |
| `semantic-tree.txt`, `semantic-tree.json` | the accessibility tree of the last frame, with focus, bounds, states |
| `capture.png` | headless only: the rendered frame (skipped, with the reason in `capture-skipped.txt`, while a secure field holds text) |
| `metadata.json` | format, test, `mode` (headless or real-window), outcome, failure, frames, virtual time, recording notes, what the mode proves and does not prove |

Headless artifacts are byte-identical across runs except `writtenAtUtc` in metadata.json. Focus changes outside input
events (accessibility Focus, `Focus()`, `Blur()`, the focus step of Fill/Type/Press) are recorded as `focus` / `blur`
and replay. Steps that cannot replay (accessibility Perform, focusing an element without an id) are listed under
`recording.replayNotes`.

### Secrets

A node is secure when, in this order:
1. core flags it: `AccessibilityNode.IsSecure`, set by `.AriaSecure()`, `TextInput.Secure` and
   `Kit.TextField(..).Secure()`. Core never exports its value (`Value` is null, `ValueLength` is the grapheme count);
2. you mark it: `ui.MarkSecure(locator)` or your own rule in `UiTestOptions.IsSecure`;
3. as a fallback for fields without the flag, a text input or combo box whose label, placeholder, description or test id
   contains the word `password`, `passcode`, `passphrase`, `secret`, `token`, `pin`, `api key` or `otp`. Prefer the flag.

For secure elements:
- recorded text becomes `"redacted": true` plus the length and never reaches `input-recording.json`;
- values in the tree, messages and assertions read `[redacted: N chars]` (UTF-16 length for heuristic matches,
  graphemes for flagged nodes);
- the expected value of a failing `ToHaveValue` / `ToHaveText` is redacted too (`ToHaveValue([redacted: 8 chars])`, a
  regex as `/[redacted pattern]/`) in the message, failure.txt and metadata.json;
- no `capture.png` is written while one holds text, typed by the test or set by the app. `TextInput.Secure` paints
  bullets, but heuristic and `MarkSecure` fields may not; `capture-skipped.txt` names the field.

The DevTools inspector shows no element values at all (test `findings/DevTools inspector …` in Gpx.Testing.Tests).
Gpx.Testing redacts secure-field text whatever `RecordText` says; `RecordText = false` stores only lengths for every
field. For your own `Window.StartRecording` see [below](#input-recordings-core-recorder). Do not use real credentials in
UI tests.

## Modes: headless and real window

| | Headless (default) | Real window (opt-in, macOS) |
|---|---|---|
| Platform | `TestAppContext`, no AppKit, no GPU | real NSWindow, Metal or wgpu renderer |
| Time | virtual clock; waits cost no real time | run loop pumped at most 16-50 ms per retry frame; frame-bounded |
| Determinism | byte-identical artifacts | outcomes repeat; timings and artifacts do not |
| Input | platform window input path | the app's own window only: NSEvents through `[NSWindow sendEvent:]`, text through NSTextInputClient |
| Clipboard | in-memory, private to the test | a private named pasteboard (GPX_PASTEBOARD_NAME, or one the driver names), never the general one |
| Capture | `capture.png` | none (Gpx.Testing never captures the screen) |
| Proves | layout, hit testing, focus, keymap, actions, a11y tree, app logic | that plus the AppKit event bridge, the real renderer presenting frames, OS window facts |
| Does not prove | OS keyboard focus and window activation, DPI and hardware pixels, IME candidate windows, real screen readers | presented pixels, IME candidate windows, screen readers, behaviour while active/frontmost |

The mode is in `ui.Mode`, every failure message and `metadata.json`. `ui.RealWindow` (scale factor, active, visible,
renderer) throws `ModeBoundaryException` in headless mode. `ui.Require(UiTestMode.RealWindow, "why")` guards a test that
only makes sense in a real window.

### Real window

Use the headless example's `SignUp.cs` and references plus `src/Gpx.Testing/Mac/Gpx.Testing.Mac.csproj` (repo-only).
Import `src/Gpx.Platform.Mac/build/Gpx.Platform.Mac.targets` in the executable project (path relative to its `.csproj`)
so the build copies the native shim. Set `GPX_NO_ACTIVATE=1` before running:

```csharp
using Gpx;
using Gpx.Components;
using Gpx.Testing;
using Gpx.Testing.Mac;
using GpxTestingSample;

using var driver = MacRealWindowDriver.Open<SignUp>(null, (w, c) => new SignUp(w, c), out _,
    new Size(400, 240), setup: TextInputActions.EnsureBindings);
using var ui = new UiSession(driver, new UiTestOptions { TestName = "real: sign up" });
```

The driver refuses to start without `GPX_NO_ACTIVATE=1`. The app runs in the background without activating, taking
keyboard focus, or showing a Dock icon or menus. It posts no CGEvents or global input, captures nothing and needs no TCC
permission. `AdvanceClock` throws in this mode.

The app never reaches your general pasteboard. `MacRealWindowDriver.SharedPlatform` (used by `Open(null, …)`) creates
its platform with a private named pasteboard: GPX_PASTEBOARD_NAME, else `dev.gpx.testing.<pid>.<random>`. The Find
pasteboard is private too (GPX_FIND_PASTEBOARD_NAME, else the clipboard name + `.find`). The app's own copy and paste and
`ui.Clipboard` all use it. The constructor and `Open` refuse a `MacPlatform` whose clipboard is the general pasteboard
(for example one created without `MacPlatformOptions.PasteboardName`) with `ModeBoundaryException` before the app
starts. AppKit keeps named pasteboards until logout; the generated ones hold only what the tests copied.

## Runner adapters

A test is a method that throws on failure, so every runner works. Use one session per test and dispose it. Each project
needs the headless example's `SignUp.cs` and references.

xUnit:

```csharp
using System;
using System.IO;
using Gpx;
using Gpx.Components;
using Gpx.Testing;
using GpxTestingSample;
using Xunit;

public sealed class SignUpTests
{
    [Fact]
    public void CreatesAccount()
    {
        // ArtifactsDirectory turns artifacts on; a failure leaves them under bin/…/ui-artifacts/CreatesAccount.
        using var ui = UiSession.OpenHeadless<SignUp>((w, c) => new SignUp(w, c), out _,
            new() { TestName = nameof(CreatesAccount), ArtifactsDirectory = Path.Combine(AppContext.BaseDirectory, "ui-artifacts") },
            new Size(400, 240), TextInputActions.EnsureBindings);
        ui.Run(() =>
        {
            ui.GetByLabel("Email").Fill("ada@example.com");
            ui.GetByLabel("Password").Fill("correct horse");
            ui.GetByRole(AccessibilityRole.Button, "Create account").Click();
            ui.Expect(ui.GetByText("Welcome, ada@example.com", exact: true)).ToBeVisible();
        });
    }
}
```

NUnit (one session per test through SetUp/TearDown):

```csharp
using Gpx;
using Gpx.Components;
using Gpx.Testing;
using GpxTestingSample;
using NUnit.Framework;

public sealed class SignUpTests
{
    UiSession _ui = null!;
    [SetUp] public void Open() => _ui = UiSession.OpenHeadless<SignUp>((w, c) => new SignUp(w, c), out _,
        new() { TestName = TestContext.CurrentContext.Test.Name, ArtifactsDirectory = TestContext.CurrentContext.WorkDirectory + "/ui-artifacts" },
        new Size(400, 240), TextInputActions.EnsureBindings);
    [TearDown] public void Close() => _ui.Dispose();

    [Test] public void CreateIsDisabledAtFirst() => _ui.Run(() => _ui.Expect(_ui.GetByRole(AccessibilityRole.Button, "Create account")).ToBeDisabled());
}
```

MSTest:

```csharp
using Gpx;
using Gpx.Components;
using Gpx.Testing;
using GpxTestingSample;
using Microsoft.VisualStudio.TestTools.UnitTesting;

[TestClass]
public sealed class SignUpTests
{
    public TestContext TestContext { get; set; } = null!;

    [TestMethod]
    public void CreatesAccount()
    {
        using var ui = UiSession.OpenHeadless<SignUp>((w, c) => new SignUp(w, c), out var view,
            new() { TestName = TestContext.TestName!, ArtifactsDirectory = TestContext.TestResultsDirectory + "/ui-artifacts" },
            new Size(400, 240), TextInputActions.EnsureBindings);
        ui.Run(() =>
        {
            ui.GetByLabel("Email").Fill("ada@example.com");
            ui.GetByLabel("Password").Fill("correct horse");
            ui.GetByTestId("create-account").Click();
            ui.Expect(ui.GetByRole(AccessibilityRole.StaticText, "Welcome, ada@example.com")).ToBeVisible();
            Assert.AreEqual(1, view.Read(ui.App).Accounts);
        });
    }
}
```

Headless tests that share nothing can run in parallel: each `OpenHeadless` has its own app, clock and clipboard.
Real-window tests share one AppKit main thread; run them one at a time on it.

## Input recordings (core recorder)

`Window.StartRecording(RecordingOptions)` / `TestAppContext.StartRecording` record what reaches the window's input
dispatch as `gpx-input-recording` JSON; `TestAppContext.Replay` plays it back headless. Gpx.Testing's
`input-recording.json` uses the same format. API example: [API-INPUT.md](API-INPUT.md#record-and-replay).

Format versions (`InputRecording.CurrentVersion` = 2):
- 1: mouse, scroll, key, modifiers, text, marked text, unmark, action, resize, activate.
- 2: adds `focus` (`target` = element id path) and `blur` events, and `"secure": true` on redacted events.

`ToJson` writes the lowest version that holds the events, so older builds read recordings without focus, blur or secure
events. `Parse` reads versions 1 and 2 and rejects newer ones with a FormatException.

A focus change made outside window input is recorded: code calling `Window.Focus` / `FocusHandle.Focus` /
`Window.Blur`, an accessibility Focus action, Gpx.Testing's focus step. Not recorded, because the replay repeats them:
changes caused by recorded input (a click, Tab) and changes the app makes while flushing effects (`cx.Defer`, observers,
subscriptions, such as a Kit dialog's auto-focus and focus restore). A focus on an element without an id is not recorded.
On replay a `focus` event focuses the element with that id through its tracked handle; Replay throws if it is missing.

Text sent to a secure field is always stored as its length with `"redacted": true, "secure": true`, even with
`IncludeText = true`. A field is secure when the focused element is marked `.AriaSecure()` (`TextInput.Secure`,
`Kit.TextField(..).Secure()`) or its input handler's `IElementInputHandler.IsSecure` is true (`Window.FocusIsSecure`).
This covers printable key downs and ups, IME marked text and commits, and every commit through the input handler (Fill,
Type, a platform paste). A paste shortcut (`cmd-v`) is recorded as the keystroke; the pasted text never is.

`Replay` refuses a recording with secure-redacted events before sending anything (InvalidOperationException naming the
first one). `new ReplayOptions { SecureTextPlaceholder = 'x' }` types that character per redacted UTF-16 unit instead.
Text redacted only because `IncludeText` was off replays as `x` placeholders of the recorded length.

## Limitations

- `GetByText` reads accessible names and values. Plain text has a node; text drawn another way (a canvas, a text
  input's placeholder) does not.
- Occlusion follows the dispatcher's hit test: the target is reachable when its hitbox or a descendant's is hovered. For
  a target without its own hitbox, an anonymous hitbox inside its bounds counts as part of it. An anonymous element in
  front of the target is reported by its bounds only.
- Accessibility Perform is not an input event and does not replay (listed in `replayNotes`).
- Real-window mode is macOS only, frame-bounded rather than time-bounded, and not byte-identical.

## Running the repository's own suites

The repository's test projects are console executables, not `dotnet test` projects. How to run them, what `pr-check`
enforces and the exit codes: [Tests and pr-check](DEV-LOOP.md#tests-and-pr-check).
