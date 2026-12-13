# Dogfooding: the Notes app

[examples/Notes](../../examples/Notes) is a small but complete desktop app built on Gpx and Gpx.Kit:

- a virtualized list of 10,000 notes with search;
- a multi-line editor with undo, redo and Ctrl+S;
- a settings window that shares theme and font size with the main window;
- open and save through the system file dialog;
- a confirmation dialog before unsaved edits are lost;
- keyboard navigation throughout.

[NotesLinux](../../examples/NotesLinux) and [NotesWin](../../examples/NotesWin) are the hosts.
[NotesUiTests](../../examples/NotesUiTests) drives every feature headless through `Gpx.Testing`.

Building it turned up the problems below, listed in the order they hurt. Each problem is either fixed in Gpx, with a test
that fails without the fix, or deferred with a reason. The app contains no workaround for a fixed problem.

## Fixed in Gpx

| # | Friction | Fix | Test |
| --- | --- | --- | --- |
| F13 | A multi-line `TextInput` inside a scrolling div did not keep its caret in view. Typing past the bottom of a long note wrote below the visible area. | "Keep a text field's caret in view inside a scrolling container" (5fd05be5): `Window.RequestAutoscroll(Bounds)` (GPUI `request_autoscroll`). The nearest scrolling ancestor scrolls the least distance that shows the rectangle. `TextInput` requests its caret after edits and caret moves. | Gpx.Input.Tests `autoscroll/*`; NotesUiTests `editor/the caret stays in view…` |
| F1 | GPX4003 reported `v._store.Update(...)` inside `weak.TryUpdate(app, (v, c) => ...)` after an await. That is the pattern the analyzer itself recommends. | "Stop GPX4003 from flagging fields read through a TryUpdate callback" (6aff7bac) | Gpx.Analyzers.Tests `GPX4003/fields read through a callback parameter…` |
| F2 | `Kit.TextField` had no way to name a field without a visible label (a search box). It also overwrote the input's `AccessibleLabel` with null, so the field had no accessible name. | "Add TextField.AriaLabel for fields without a visible label" (8c49680b) | Gpx.Kit.Tests `a11y/textfield: AriaLabel…` |
| F6 | `ListBoxState.Select` does not scroll, and nothing scrolled to an item by key. The app scanned its items for the index after creating or opening a note. | "Add ListBoxState.ScrollToRevealItem to show an item by key" (fe497a75). It is resolved at the next render, so it can name an item that render adds. | Gpx.Kit.Tests `listbox/ScrollToRevealItem…` |
| F3 | `TextInput.New(cx, text)` makes a single-line field and turns line breaks into spaces. Setting `MultiLine = true` afterwards cannot bring them back. Gpx's own test harness had to work around this. | "Add TextInput.NewMultiLine so an editor's initial text keeps its line breaks" (2406f63a) | Gpx.Input.Tests `textinput-options/multiline/NewMultiLine…` |
| F7 | Kit had no multi-line text area. The editor box (border, padding, radius, scroll) was styled by hand and had no focus ring. | "Add Kit.TextArea, a scrolling multi-line text box" (8ab89bed): the TextField settings and theme, a focus ring, `.Height`/`.Fill`, `.TextSize`, `.TrackScroll`. The Notes editor and the Kit Gallery notes field use it. | Gpx.Kit.Tests `textarea/*`, `a11y/textarea: …` |
| F5 | Plain text in a div (`Div().Child("Saved")`) was not in the accessibility tree. `GetByText` could not find it, and the app repeated each status text as `.Role(StaticText).AriaLabel(text)`. | "Put plain text in the accessibility tree as StaticText nodes" (8428bfea): each text element is a StaticText node named by its whole text, unless the nearest node names itself from its content (button, item, cell, StaticText…). Node ids are stable per element path, so unchanged frames reuse their nodes. The app's status lines are plain divs again. | Gpx.Core.Tests `text-a11y/*`; Gpx.Testing.Tests `locator/GetByText finds plain text…` |

T1 evidence: each test was run with its fix reverted in the worktree and failed:

- F13 `autoscroll`: "down #2: caret [0,52 1.5x26] outside the scroll view [0,0 200x60] (offset (0, 0))".
- F1: "diagnostics differ".
- F2: "expected one TextInput 'Search', found 0".
- F6: "item 700 is shown: 0..10".
- F3: "NewMultiLine makes a multi-line field".
- F5, without the text node: "expected <Saved|A long line that is cut off|3 of 10 notes|Count: 1>" and
  "Expect(GetByText("Saved to notes.txt")).ToBeVisible() failed after 60 retry frames".
- F7, with the ring and the label removed: "focus ring around the box" and "expected one TextInput 'Notes', found 0".

## Deferred

| # | Friction | Why deferred |
| --- | --- | --- |
| F4 | `using static Gpx.AccessibilityRole;` collides with Kit and Components types (`Button`, `Switch`, `Slider`, `TextInput`, `List`). The tests use the alias `using R = Gpx.AccessibilityRole;`. | Fixing it means renaming public enum members or types. The alias is a one-line, documented C# pattern. |
| F8 | `UiSession.OpenHeadless` hides the `TestAppContext`, which tests need for the file dialog stub (`Platform.PathPromptResponder`) and the window close button (`SimulateUserClose`). | `UiSession.Headless(TestAppContext, window)` already covers it. The harness opens its own context. |
| F9 | `PathPromptOptions` has no file-type filters (`*.txt`). | Needs work in all three platform backends and the headless stub. The app accepts any file. |
| F12 | `ListBox.OnSelectionChange` cannot veto a change. To ask before leaving an edited note, the app puts the selection back while the dialog is open. | Kit components follow the app-owned (controlled) state pattern, so restoring the state is the intended route. A veto hook would be a new pattern across Kit. |
| F10 | `Observe` and `Subscribe` callbacks run at the end of the update. Derived state, such as the filtered list, is stale later in the same handler. | By design, as in GPUI. The app recomputes the filtered list directly after it adds a note. |
| F11 | `Window.OnShouldClose` is synchronous. To ask about unsaved edits, the app vetoes the close, shows its dialog and calls `Close()` itself. | By design, as in GPUI (`on_window_should_close`). `Window.Close()` does not ask again. |
