# Testing Gpx UIs with Gpx.Testing

Gpx.Testing is a dev-only library for UI tests of Gpx apps. It finds elements in the accessibility tree (role, name, label, test
id), waits until they can take input, drives them through the app's real input path, and checks the result. It is a library,
not a test runner: use it from xUnit, NUnit, MSTest or a plain console program.

Status: 0.x, local. Source: `src/Gpx.Testing` (headless, AOT/trim clean) and `src/Gpx.Testing/Mac` (opt-in real window). The
Gpx.Testing package contains only the headless library. Gpx.Testing.Mac is not packed: reference it as a project from a repo checkout.

`UiDriver` is not an extension point. Its public surface is `Mode`, `Window`, `App` and `Dispose`; the driver protocol (input, frames,
clock, clipboard, capture) is internal, so only the headless driver and `MacRealWindowDriver` implement it. Start a session with
`UiSession.Headless(...)` or `new UiSession(MacRealWindowDriver.Open(...))`.

## Keep it out of your app

Reference Gpx.Testing only from a test project. Your app project never references it, so a Release or Native AOT build of the app
contains none of it. The Workbench check (see [Verification](#verification)) publishes Workbench with Native AOT and greps the
binary for Gpx.Testing names: 0 hits.

Gpx.Testing needs nothing from your app's code. Elements are found through accessibility data you already ship
(`.Role(...)`, `.AriaLabel(...)`, `.AccessibilityId(...)`). The test id is `.AccessibilityId("...")`, which is also the AXIdentifier, so it
costs nothing extra.

## Quick start (headless)

Copy [SignUp.cs](../examples/Gpx.Testing.Sample/SignUp.cs) from the sample into a console project. Add project references to
`src/Gpx.Components/Gpx.Components.csproj` and `src/Gpx.Testing/Gpx.Testing.csproj`, then use this as `Program.cs`:

```csharp
using Gpx;
using Gpx.Components;
using Gpx.Testing;
using GpxTestingSample;

using var ui = UiSession.OpenHeadless<SignUp>((w, c) => new SignUp(w, c), out var view,
    new UiTestOptions { TestName = "sign up" }, new Size(400, 240), TextInput.EnsureDefaultBindings);

var create = ui.GetByRole(AccessibilityRole.Button, "Create account");
ui.Expect(create).ToBeDisabled();
ui.GetByLabel("Email").Fill("ada@example.com");
ui.GetByLabel("Password").Fill("correct horse");
ui.Expect(create).ToBeEnabled();
create.Click();
const string welcome = "Welcome, ada@example.com";
ui.Expect(ui.GetByRole(AccessibilityRole.StaticText, welcome)).ToHaveText(welcome);
```

`OpenHeadless` creates a fresh `TestAppContext` (headless platform, virtual clock, private clipboard), runs the setup (key bindings,
globals), opens the window and returns a session that owns the app. The quick start writes no artifacts: set
`UiTestOptions.ArtifactsDirectory` to keep them on failure ([Artifacts](#artifacts)). To test a context you already have, use
`UiSession.Headless(testAppContext, window)` or `UiSession.Headless(visualTestContext)`.

Run the full headless [sample](../examples/Gpx.Testing.Sample/Program.cs) from the checkout root on Linux, macOS or Windows:

```sh
dotnet run --project examples/Gpx.Testing.Sample
```

For a larger example, see [Workbench UI tests](../examples/WorkbenchUiTests/Scenarios.cs).

## Locators

A locator is a query, re-run on every frame. Nothing is resolved until an action or assertion runs.

| Query | Matches |
|---|---|
| `GetByRole(role, name?)` | role, and the accessible name (label; for text inputs the placeholder when there is no label) |
| `GetByLabel(text)` | the accessible label (aria-label / TextInput.AccessibleLabel) |
| `GetByText(text, exact: false)` | name or value containing the text, case-insensitive; innermost match only |
| `GetByTestId(id)` | `.AccessibilityId(id)` |
| `GetByPlaceholder(text)` | the placeholder of a text input |
| `Where(predicate, description)` | any `AccessibilityNode` predicate |

Names take a `TextMatch`: a string is exact, a `Regex` is a pattern, `TextMatch.Contains("x")` is a case-insensitive substring.

Chain to scope: `ui.GetByRole(Dialog, "Command palette").GetByRole(ListItem, "Toggle sidebar")`. Pick with `Nth(i)` (negative counts
from the end), `First()`, `Last()`. Narrow with `Filter(hasText:, has:, hasNot:, visible:, predicate:)`; `has`/`hasNot` locators are run
inside each candidate.

Only elements with both `.Id(...)` and `.Role(...)` are in the tree. Gpx.Testing turns accessibility collection on for its window.

### Strict mode and diagnostics

Actions and single-element assertions need exactly one match.

- More than one: fails at once (no waiting) and lists every candidate with role, name, test id, bounds, visible/hidden,
  enabled/disabled, element id and tree path, then suggests a narrower locator (`.First()`, `GetByTestId`, scoping).
- None: the action waits (see below). On timeout the message lists the elements with the asked role (near misses), or the top of the
  tree, and reminds you that only elements with `.Id(...)` and `.Role(...)` are in the tree.

## Actionability

Before acting, Gpx.Testing waits until all of these hold for the target:

| Condition | Meaning |
|---|---|
| attached | exactly one element matches |
| visible | non-empty bounds inside the viewport and every clip (scroll containers) |
| enabled | neither it nor an ancestor is disabled |
| editable | (Fill/Type/Clear) it is a text input; anything else fails at once |
| stable | its bounds are the same on two frames in a row |
| receives pointer events | (pointer actions) the pointer is moved to the click point and a frame is drawn; the locator still resolves to the same element with the same bounds there (an element that a hover handler removes or moves fails as "attached"/"stable" and the action retries, so no press lands on empty space); and the window's own hit test there, the hovered hitboxes the dispatcher delivers the press to, includes it or a descendant. Non-blocking overlays in front do not count as occluding; a blocking one (`.Occlude()`) does and is named |

Waiting never uses the wall clock. Each retry advances the virtual clock by `FrameStep` (16 ms), runs until parked and draws a frame.
The budget is `TimeoutFrames` (60) and `Timeout` (1 s of virtual time), whichever runs out first. The last retry step is clamped to
the virtual time left, so the last attempt lands exactly on `Timeout`, never past it (with `Timeout` = 100 ms and 16 ms frames: attempts at
0, 16, …, 96 and 100 ms). A 1 s timeout takes a few milliseconds of real time. On timeout, `ActionabilityTimeoutException` names the condition that never held, the last value seen (for
example both bounds when the element kept moving, or the element in front of it) and a tree excerpt.

Use `await app.BackgroundExecutor.Timer(delay)` for delays and `await app.BackgroundExecutor.Run(...)` for background work in headless tests. The virtual clock does not drive real-time awaits such as `Task.Delay` and `Task.Run`. `UiSession.Run` includes the number of unfinished spawns on timeout if any are still pending. By default, `RunUntilParked` and `AdvanceClock` throw and clear the first Spawn fault, and `UiSession.Run` includes its message in the failure and `failure.txt`. If the test intentionally awaits or inspects a faulted task, set `TestAppContext.FailOnSpawnFault = false` before starting it.

`ClickOptions { Force = true }` skips the checks.

## Actions

| Action | How the input arrives |
|---|---|
| `Click`, `DoubleClick` (`ClickOptions`: modifiers, button, position, click count) | mouse move, down, up through the platform window, as the OS would send them |
| `Hover` | mouse move |
| `Wheel(dx, dy)` | scroll-wheel event at the element (positive dy scrolls down) |
| `Fill(text)`, `Clear()` | focus (below), then replace the whole text through the window's input handler (the IME/NSTextInputClient path) |
| `Type(text)` | focus (below), then text input events one after another (insertText path) |
| `Press("cmd-shift-k")` | focus (below), then keystrokes through the keymap (bindings, key contexts) |
| `Focus()` | the element's accessibility Focus action (its tracked focus handle); never a click |
| `Blur()` | `Window.Blur()` when the element has focus |
| `Perform(AccessibilityAction)` | the element's accessibility action |
| `ui.Keyboard.Press/Type/InsertText` | the same, to whatever has focus |
| `ui.Clipboard.ReadText/WriteText` | the private clipboard only (headless: in memory; real window: the driver's private named pasteboard) |
| `ui.Mouse` | raw pointer input without checks |

How `Fill`, `Type` and `Press` focus the element (nothing happens when it already has keyboard or accessibility focus):

1. Every element with a focus handle, text inputs and buttons alike, is focused through it: the accessibility Focus action, exactly
   what `Focus()` does. No click is sent, so `Press("x")` on a button never fires its click handler. The window's input recording
   stores the step as a `focus` event (format version 2) with the element's id, and `TestAppContext.Replay` focuses the same element
   again, so the artifacts' recording replays the typing into the right field without a click.
2. Caret placement on a text input: focusing does not move the caret. It stays where the field had it: at the end of text set with
   `TextInput.New(cx, text)` / `SetText`, otherwise after the last edit or selection. `Fill` replaces the whole text whatever the caret;
   `Type` inserts at the caret (replacing a selection); `Press` sends keys to the field as it is. To type somewhere else, move the caret
   first (`Press("home")`, `Press("cmd-a")`, or `Click` with a position).
3. A text input without a focus handle (no Focus action) is focused with one click at its center when the hit test reaches it (the
   only way to focus it; the click places the caret there). Any other element without a focus handle fails with `LocatorException`
   and a fix-it: Gpx.Testing does not click it to focus it; click it (or focus its container) yourself and send keys with
   `ui.Keyboard.Press`.

## Assertions

`ui.Expect(locator)` retries until the condition holds or the same frame/time budget runs out. `.Not` negates,
`.WithTimeoutFrames(n)` changes the budget.

`ToBeVisible`, `ToBeHidden`, `ToBeEnabled`, `ToBeDisabled`, `ToBeFocused`, `ToBeAttached`, `ToBeSelected`, `ToBeChecked`,
`ToHaveText` (name, else value), `ToHaveValue`, `ToHaveAccessibleName`, `ToHaveAccessibleDescription`, `ToHaveRole`, `ToHaveTestId`,
`ToHaveCount`.

A failure reads:

```
Expect(GetByRole(Grid, "Orders") >> GetByRole(TextInput)).ToBeFocused() failed after 60 retry frames (960 ms virtual; budget 60 frames / 1000 ms).
  expected: focused
  actual:   not focused (keyboard focus: view-2/workbench/main:panel/orders)
  element:  TextInput "" value="Litware Foods 1" bounds=(408, 149, 210×23) visible enabled id=… path=TabPanel "Orders" > Grid "Orders" > Row [row 1] > Cell [row 1, col 1] > TextInput ""
Tree excerpt (last frame):
  …
```

(This one was a real Kit bug the Workbench tests found; it is fixed.)

All exceptions derive from `GpxTestingException`: `LocatorException`, `ActionabilityTimeoutException`, `ExpectationFailedException`,
`WaitTimeoutException`, `ModeBoundaryException`, `UiTestFailedException`.

## Artifacts

Artifacts are off until you set a directory: `UiTestOptions.ArtifactsDirectory` defaults to null, and then nothing is written,
whatever the policy (a failure message then ends with `artifacts: off (set UiTestOptions.ArtifactsDirectory …)`). Pick a test-scoped
directory, for example under the runner's output (see the adapters below). `UiTestOptions.Artifacts`: `OnFailure` (default),
`Always` or `Never`. They go to `ArtifactsDirectory/<sanitized TestName>`: letters, digits, `.`, `_` and `-` are kept, anything else
becomes `-`, and a name that had to change gets `-` plus 8 hex digits of a hash of the full name, so two different test names never share
a directory (`"login: ok"` → `login-ok-<hash>`; `"login-ok"` stays `login-ok`). Wrap a test body in `ui.Run(() => ...)` so a
failure writes them and is rethrown as `UiTestFailedException` with the directory and mode in the message; `ui.WriteArtifacts()` writes
them on demand.

Await asynchronous setup before entering the callback. Call `ui.Run` on the session's owning UI thread, and keep UI work and
assertions synchronous on that thread. Do not start work that outlives the callback or block the UI thread waiting for it.
`Run` checks the target method's metadata for an async state-machine marker and records a failure if it finds one.
It does not detect async work hidden behind a synchronous callback, including an `asyncAction.Invoke` method group or a lambda
that calls an `async void` method.

The outcome is only known inside `ui.Run`: `metadata.json` says `"outcome": "passed"` or `"failed"` there. Artifacts written outside
`Run` (`WriteArtifacts()` or the `Always` policy at dispose) say `"no-failure-observed"` with an `outcomeNote`, even when the test
threw outside `Run`, and carry no failure.txt.

| File | Content |
|---|---|
| `failure.txt` | the failure message |
| `input-recording.json` | every input the test sent, in the existing `gpx-input-recording` format; `TestAppContext.Replay(recording, window)` replays it |
| `semantic-tree.txt`, `semantic-tree.json` | the accessibility tree of the last frame, with focus, bounds, states |
| `capture.png` | headless only: the rendered frame (skipped, with the reason in `capture-skipped.txt`, when a secure field holds text: typed by the test or set by the app) |
| `metadata.json` | format, test, `mode` (headless or real-window), outcome, failure, frames, virtual time, recording notes, what the mode proves and does not prove |

Headless artifacts are deterministic: the same test writes byte-identical files every run, except `writtenAtUtc` in metadata.json.
Focus changes made outside input events (accessibility Focus action, `Focus()`, `Blur()`, the focus step of Fill/Type/Press) are
recorded as `focus` / `blur` events and replay. Steps that still do not go through input events (accessibility Perform, a focus
step on an element without an id) are listed under `recording.replayNotes`, since a replay cannot repeat them.

### Secrets

Gpx.Testing treats a node as secure, in this order:
1. the core flag: `AccessibilityNode.IsSecure`, set by `.AriaSecure()` and by `TextInput.Secure` / `Kit.TextField(..).Secure()`.
   Core never exports such a node's value (`Value` is null, `ValueLength` holds the grapheme count), so nothing downstream can leak it;
2. `ui.MarkSecure(locator)` (one element) and `UiTestOptions.IsSecure` (your own rule);
3. fallback for fields that do not set the flag: a text input (or combo box) whose label, placeholder, description or test id matches
   `password`, `passcode`, `passphrase`, `secret`, `token`, `pin`, `api key` or `otp` (as words). This label heuristic is kept for
   apps that render their own password fields without `.AriaSecure()`; prefer the flag.

For secure elements:
- recorded text is replaced by `"redacted": true` and the length; the text never reaches `input-recording.json`,
- values in the tree, in messages and in assertions read `[redacted: N chars]` (N = UTF-16 length for heuristic matches, graphemes for
  flagged nodes, whose value core never exports),
- the expected value of a failing `ToHaveValue` / `ToHaveText` on a secure field is redacted too (`ToHaveValue([redacted: 8 chars])`,
  a regex as `/[redacted pattern]/`), in the message, failure.txt and metadata.json: the expected password is itself the secret,
- no `capture.png` is written while one holds text, whether the test typed it or the app put it there (a restored session, "remember
  me"). Flagged `TextInput.Secure` fields paint bullets, but heuristic and `MarkSecure` fields may paint the text unmasked, so
  captures stay off for all of them; `capture-skipped.txt` names the field.

The DevTools inspector shows no element values at all (its rows are type, ids, layout, paint, input state, focus and tokens), so a
secure field's text never appears in it (test `findings/DevTools inspector …` in Gpx.Testing.Tests). A Gpx.Testing recording redacts
secure-field text whatever `RecordText` says. A recording you start yourself with `Window.StartRecording` stores text as lengths
by default, and text sent to a secure field is redacted even with `RecordingOptions.IncludeText = true`; see "Input recordings" below.

`RecordText = false` stores only lengths for every field. Still, do not use real credentials in UI tests.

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

The mode is in `ui.Mode`, in every failure message and in `metadata.json`. `ui.RealWindow` (scale factor, active, visible, renderer)
throws `ModeBoundaryException` in headless mode and says what headless cannot tell you. `ui.Require(UiTestMode.RealWindow, "why")` guards
a test that only makes sense in a real window.

### Real window

Use the same `SignUp.cs` and project references as the headless example, plus `src/Gpx.Testing/Mac/Gpx.Testing.Mac.csproj` (repo-only,
not published as a package).
Import `src/Gpx.Platform.Mac/build/Gpx.Platform.Mac.targets` in your executable project, using a path relative to its `.csproj`,
so the build copies the native shim. On macOS, set `GPX_NO_ACTIVATE=1` before running this `Program.cs`:

```csharp
using Gpx;
using Gpx.Components;
using Gpx.Testing;
using Gpx.Testing.Mac;
using GpxTestingSample;

using var driver = MacRealWindowDriver.Open<SignUp>(null, (w, c) => new SignUp(w, c), out _,
    new Size(400, 240), setup: TextInput.EnsureDefaultBindings);
using var ui = new UiSession(driver, new UiTestOptions { TestName = "real: sign up" });
```

The driver refuses to start without `GPX_NO_ACTIVATE=1`. The app runs in the background without activating, taking keyboard focus,
or showing a Dock icon or menus. It posts no CGEvents and no global input, captures nothing and needs no TCC permission.

The app under test can never reach your general pasteboard. `MacRealWindowDriver.SharedPlatform` (what `Open(null, …)` uses) creates
its platform with a private named pasteboard before the app starts: GPX_PASTEBOARD_NAME when set, otherwise a unique name
`dev.gpx.testing.<pid>.<random>`; the Find pasteboard is private too (GPX_FIND_PASTEBOARD_NAME, else the clipboard name + `.find`). So
the app's own copy and paste (cmd-c in a grid, a Copy command) and `ui.Clipboard` all use that pasteboard. The constructor and `Open`
refuse (`ModeBoundaryException`, before any app starts) a `MacPlatform` whose clipboard is the general pasteboard, for example one you
created yourself without `MacPlatformOptions.PasteboardName`. AppKit keeps a named pasteboard until logout; the generated ones hold
only what the tests copied. `AdvanceClock` throws in this mode (no virtual clock).

## Runner adapters

Gpx.Testing has no runner dependency. A test is a method that throws on failure, so every runner works. One session per test; dispose
it at the end. In each runner's test project, add the same `SignUp.cs` and project references as the headless example.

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
        // ArtifactsDirectory turns artifacts on (off by default); a failure then leaves them under bin/…/ui-artifacts/CreatesAccount.
        using var ui = UiSession.OpenHeadless<SignUp>((w, c) => new SignUp(w, c), out _,
            new() { TestName = nameof(CreatesAccount), ArtifactsDirectory = Path.Combine(AppContext.BaseDirectory, "ui-artifacts") },
            new Size(400, 240), TextInput.EnsureDefaultBindings);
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
        new Size(400, 240), TextInput.EnsureDefaultBindings);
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
            new Size(400, 240), TextInput.EnsureDefaultBindings);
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

Tests that share nothing can run in parallel: each `OpenHeadless` has its own app, clock and clipboard. Real-window tests share
one AppKit main thread; run them one at a time on the main thread.

## Input recordings (core recorder)

`Window.StartRecording(RecordingOptions)` / `TestAppContext.StartRecording` record what reaches the window's own input dispatch into the
`gpx-input-recording` JSON format; `TestAppContext.Replay` plays it back headlessly. Gpx.Testing's `input-recording.json` is the same format.

Format versions (`InputRecording.CurrentVersion` = 2):
- 1: mouse, scroll, key, modifiers, text, marked text, unmark, action, resize, activate.
- 2: adds `focus` (`target` = element id path) and `blur` events, and `"secure": true` on redacted events.
`ToJson` writes the lowest version that holds the events, so a recording without focus/blur or secure events stays version 1 and older
builds read it. `Parse` reads versions 1 and 2 and rejects newer ones with a FormatException.

Focus events: a focus change made outside window input (code calling `Window.Focus` / `FocusHandle.Focus` / `Window.Blur` directly,
an accessibility Focus action, Gpx.Testing's focus step) is recorded. Not recorded, because the replay repeats them by itself: a change
caused by recorded input (a click, Tab) and a change the app makes while it flushes effects (`cx.Defer`, observers, subscriptions; e.g.
a Kit dialog's auto-focus and focus restore). A focus on an element without an id cannot be targeted and is not recorded. On replay a `focus` event focuses the element with that id
through its tracked focus handle; if the replayed window has no such element, Replay throws.

Secure fields: text that goes to a secure field is always stored as its length with `"redacted": true, "secure": true`, also with
`IncludeText = true`. A field is secure when the focused element is marked `.AriaSecure()` (`TextInput.Secure`,
`Kit.TextField(..).Secure()`) or its input handler's `IElementInputHandler.IsSecure` is true (`Window.FocusIsSecure`). This covers
printable key downs and key ups, IME marked text and commits, and every commit through the input handler (Fill, Type, a platform
paste). A paste shortcut (`cmd-v`) is recorded as the keystroke only; the pasted text is never recorded.

Replaying secure text: the secret is not in the recording, so `Replay` refuses a recording with secure-redacted events before it sends
any event (InvalidOperationException naming the first such event). Pass `new ReplayOptions { SecureTextPlaceholder = 'x' }` to type that
character for each redacted UTF-16 unit instead; the replay then ends with placeholders in the secure field, by that documented rule.
Text redacted only because `IncludeText` was off (not secure) replays as `x` placeholders of the recorded length, as before.

## Limitations

- `GetByText` reads accessible names and values, not painted text that has no accessibility node.
- Occlusion follows the dispatcher's hit test: the target is reachable when its hitbox (or a descendant's) is among the hovered
  hitboxes. For a target without a hitbox of its own, an anonymous hitbox inside its bounds is treated as part of it. An anonymous
  element in front of the target is reported by its bounds only.
- Accessibility Perform is not an input event; it is listed in `replayNotes` and does not replay. Focus/Blur steps are recorded as
  focus/blur events and replay (they need an element id; one without is listed in `replayNotes`).
- Secure fields: the core flag first; the label heuristic only catches fields that do not set it (above).
- Real-window mode is macOS only and frame-bounded rather than time-bounded; it does not produce byte-identical artifacts.

## Verification

The test projects are console executables with their own runner. `dotnet test` does not discover or execute their assertions. A successful `dotnet test` is not a passing suite.

From the checkout root with the pinned SDK:

```sh
dotnet run --file scripts/gx.cs -- test --group portable --list-suites
dotnet run --file scripts/gx.cs -- test --group portable
dotnet run --file scripts/gx.cs -- test --suite CounterTests --list
```

Portable tests need the pinned SDK and NuGet packages, but no GPU, display server, session bus or Mac shim. On macOS use `./gx test --group portable`; on Windows use `gx.cmd test --group portable`; on Linux use the command above. The direct driver also requires 30 GiB of free space by default.

`portable` runs Core, Input, Kit, Testing, Testing.Validation, CounterTests and the managed Style and DevTools suites. `desktop` runs the full Style and DevTools suites, renderer suites and the host's desktop backend. Use a configured desktop with the platform libraries and pinned wgpu-native. On macOS, desktop builds also need Xcode with the Metal Toolchain. With no group or suite, `test` runs both groups, so the managed Style and DevTools checks run twice.

`--group soak` runs the reliability suite on the host RID. `QA_SCALE` controls its cycle counts. Preview a host without building or running tests with `test --list-suites --group desktop --host windows` or `--host macos`.

The driver writes a build log, runner log and JSON results per suite plus `summary.json` in `results/tests/<stamp>/`. For `gx.cs` and Windows `gx.cmd test`, `--results DIR` selects an empty evidence directory. `GPX_ARTIFACTS_PATH` redirects MSBuild output.

On Linux, `pr-check` runs the full Linux, Windows, Style and wgpu test suites without a display or accessible system or
session bus and with wgpu-native disabled. The `scripts/gx/pr-*.only` files list the tests expected to pass in that environment. A required test that
skips or disappears fails the gate, as does a newly passing test missing from its list. Review any change to the expected IDs
against the suite JSON in `artifacts/pr-check/tests/`. On a Linux host with `power-profiles-daemon`, run
`dotnet run --file scripts/gx.cs -- test --suite Gpx.Linux.Tests --filter 'real system bus'` for the live system bus check.

`pr-check` also checks the suite catalog, builds the negative-compile cases, and checks relative documentation links.
It needs Python 3 for `scripts/qa/doc-links.py`. Negative-compile cases use the `.cs.txt` suffix in
`tests/Gpx.Core.Tests/NegativeCompile/` so normal builds leave them alone. Run
`dotnet run --file scripts/gx.cs -- negative-compile` to build each case independently and check for CS0619 and the
callback guidance. Each build log is under `artifacts/pr-check/negative-compile/`.

### Adding a suite or example

Put a new suite under `tests/<name>/<name>.csproj` and add it to `Suite.Catalog` in `scripts/gx.cs`. Choose `portable`,
`desktop`, or `soak` and restrict it to a host only if it cannot build or run elsewhere. Add non-soak suites to
`Gpx.slnx` and to `scripts/gx/linux.slnf` if they belong in the Linux solution filter. Leave soak suites out of both.
`gx catalog-check` and `scripts/gx/catalog-check.sh` use the same catalog to catch uncataloged projects under `tests/`
and `examples/*Tests*/`. For CI on Linux, put a required suite in the portable group or give it an exact-ID contract if
it has expected skips. Examples under `examples/` are built automatically by `scripts/gx/examples-check.sh`.

On macOS, `scripts/dev.sh test CounterTests --results counter.json` writes the runner's JSON file and returns its exit code. All arguments after the suite name belong to that runner, so `scripts/dev.sh test Gpx.Testing.Validation --real-window --list` lists the real-window checks without opening a window. `./gx test` uses the same catalog. In the shell wrappers, use `--results-dir DIR` for aggregate evidence; `--results FILE` goes to each selected runner. Choose one suite to keep that file from being overwritten by the next. `GPX_MAXCPU` limits build workers (default 4). `GPX_TEST_TIMEOUT` limits each suite's run in seconds (default 600), not its build.

A `--filter` may match tests in just one suite. The summary marks the other suites `no_matches`. The command fails if the filter matches nothing across all selected suites (including with `--list`), or if any build or test fails.

When `./gx test` writes `summary.json`, its top-level `status` and `ok` describe the whole run:

| Exit code | `status` | `ok` | Meaning |
| --- | --- | --- | --- |
| `0` | `pass` | `true` | At least one test passed and no suite failed. |
| `0` | `listed` | `true` | `--list` succeeded; no tests ran. |
| `1` | `fail` | `false` | A build or runner failed, a suite timed out, or nothing matched. |
| `2` | `fail` | `false` | A runner rejected its arguments, such as an unresolved `--only` list. The affected suite has status `invalid`. |
| `4` | `skipped` | `false` | Every selected test skipped; none passed or failed. |

Argument parsing errors exit `2` before a summary is written. An existing, non-empty `--results` directory is rejected with
exit `1` before the run starts. These are wrapper exit codes, not the codes of the individual test executables.

When run directly, the repository's test executables use exit `3` for an empty selection and exit `4` when every selected test skips.

For the macOS app isolation check, run `./gx publish Workbench` and inspect the published binary with `strings -a artifacts/gx/publish/Workbench/Workbench | grep -c Gpx.Testing`. Expect zero matches.
