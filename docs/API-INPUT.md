# Gpx input, focus, actions and keymap

Reference for the interactivity layer: mouse and keyboard listeners, focus, actions and key bindings, text input, testing
helpers, input record/replay, grid selection and surface input.

Use the following imports for the examples. The testing blocks use `TestAppContext` from Gpx.Platform.Headless and
`Assert` from the repository's `tests/Gpx.TestKit` runner.

```csharp
using System.Collections.Generic;
using System.IO;
using Gpx;
using Gpx.Components;
using Gpx.Headless;
using Gpx.Testing;
```

## Mouse

```csharp
Ui.Div().Id("save")                    // listeners that keep state between frames need an id
    .OnClick((e, w, cx) => Save())        // e.ClickCount: 2 for double click
    .Hover(s => s.Bg(theme.Hover))        // hover/active/focus/focus-visible/group-hover refinements
    .Active(s => s.Bg(theme.Pressed))
    .CursorPointer()
    .Tooltip("Save file")                 // shown after 500 ms of hover
    .Occlude();                           // block hit testing below (GPUI: every hitbox under the pointer is hovered)
```

Listeners: `OnMouseDown/Up/Move`, `OnScrollWheel`, `OnClick`, `OnAuxClick`, `OnHover`, `OnDrag(value, preview)`,
`OnDrop<T>`, `DragOver<T>(style)`, `GroupDragOver<T>(group, style)`, and `Capture*` variants. Dispatch runs capture root-to-leaf, then bubble leaf-to-root;
`cx.StopPropagation()` ends it. Style precedence matches div.rs compute_style: base, in-focus, focus, focus-visible, group
hover, hover, group drag-over, drag-over, group active, active. Hover state is updated by a capture-phase mouse-move
listener (as upstream), so it changes on the frame after the pointer moves, never during layout.

Forgetting `.Id(...)` throws with the fix: "…keeps state between frames, so the element needs an id. Add .Id(\"some-name\")…".

## Focus

```csharp
var focus = cx.FocusHandle().TabStop(true).TabIndex(1);
var field = Ui.Div().Id("field").TrackFocus(focus).FocusVisible(s => s.Border(2).BorderColor(theme.Ring));
var subscription = window.OnFocusIn(focus, cx, (w, app) => w.Refresh());
focus.Focus(window);
```

Keep the focus handle in view state and render `field`. The window retains the listener even if you drop the `IDisposable` handle.
Keep `subscription` if you want to call `Dispose()` to stop listening early. Tab and Shift-Tab move focus when unhandled.
To move it from code, use `window.FocusNext()` or `window.FocusPrev()`.

`FocusHandle.TabIndex(n)` sets the order but does not make a tab stop. Call `FocusHandle.TabStop(true)` for that.
On an element, `.TabIndex(n)` makes it a tab stop unless you explicitly disable it with `.TabStop(false)`.
`.TabGroup()` keeps children together in tab order. Deactivating the window fires focus-out but keeps focus; reactivation fires focus-in.

## Actions and key bindings

```csharp
sealed record SaveAction : IAction;
```

```csharp
app.ActionRegistry.Register(new SaveAction());                    // name for keymap JSON (default: type name)
app.BindKeys(new KeyBinding("cmd-s", new SaveAction(), "Editor")); // context predicate: "Editor", "a && !b", "Workspace > Editor"
Ui.Div().KeyContext("Editor").TrackFocus(focus).OnAction<SaveAction>((action, w, context) => Save());
window.DispatchAction(new SaveAction(), app);                      // from code or menus
```

Precedence: the deepest matching context wins, then the later binding. Multi-stroke bindings ("cmd-k cmd-s") wait for the next
key and replay the prefix after 1 s. `NoAction` disables a lower binding. `window.KeystrokeTextFor(action, cx)` and
`app.KeyEquivalentFor(action)` give menu shortcut text.

Diagnostics: set `GPX_DEBUG_INPUT=1` (or `Window.DebugInput = true`). Unhandled actions and keystrokes with bindings whose context
never matched log the dispatch path and the likely fix (nothing focused: call `handle.Focus(window)` and attach it with
`.TrackFocus(handle)`; handle not attached; element outside the context). Unknown action names in keymap JSON suggest the closest name.

## Text input

`Gpx.Components.TextInput` is a single-line field with grapheme-aware editing, IME composition (marked text underlined, candidate
window placement through `BoundsForRange`), selection, clipboard, undo/redo and a blinking caret. Default bindings follow the
OS: `TextInput.MacBindings` (cmd, alt words, emacs ctrl keys) or `TextInput.WindowsLinuxBindings` (ctrl-a/c/x/v/z/y,
ctrl-arrows, ctrl-backspace/delete). `TextInput.UseBindings(app, set)` picks a set explicitly. Custom editors implement
`IEntityInputHandler<T>` and call `window.HandleInput(focus, new ElementInputHandler<T>(view, bounds), cx)` in paint.

The field cannot see the label next to it, so its owner names it for assistive technology: `input.Read(cx).AccessibleLabel = "Name"`,
`AccessibleDescription` (help or error text) and `AccessibleDisabled` (semantic only). They are rendered as `.AriaLabel/.AriaDescription/
.AriaDisabled` on the TextInput node; null means none. Set them before the frame renders (Kit's TextField does this in its own Render)
or call `cx.Notify()` on the input.

Built-in Button, Checkbox and Switch take their colors from `ControlTheme.For(cx)`: `cx.SetControlTheme(theme)` if set, else an explicit
`ControlTheme.Current`, else `ControlTheme.FromTheme(cx.Theme())` when the app set a theme with `cx.SetTheme(..)` (Kit's appearance switch
does), else `ControlTheme.Light`. One appearance switch restyles Kit and these controls together.

## Testing helpers (Gpx.Headless.TestAppContext)

```csharp
var cx = TestAppContext.New(new Size(400, 300));
cx.OpenWindow(() => new MyView());
cx.SimulateClick(new Point(20, 10));            // move, down, up (two calls = double click)
cx.SimulateKeystrokes("cmd-a backspace h i");    // through bindings; unhandled printable keys type text
cx.SimulateInput("héllo 日本");                   // ASCII as keys, the rest as IME commits
cx.SimulateImeCompose("にほ"); cx.SimulateImeCommit("日本");
cx.SimulateDrag(from, to); cx.SimulateScroll(at, new Point(0, -40));
cx.SimulateWindowActivation(false); cx.DispatchAction(new SaveAction()); cx.SimulateMenuAction(new SaveAction());
Assert.Equal("hi", cx.Read(input).Text);
```

Each helper runs the app until parked. The clipboard in tests is the headless platform's own (`cx.ClipboardText`), never the
user's pasteboard.

## Inspector data

`window.InputSnapshot()` returns focus, dispatch path, keyboard modality, pending keystrokes, hovered hitboxes, cursor, tab order,
drag/tooltip state and, while `window.CollectInputNodes` is true, one `InputNodeInfo` per interactive element (hover, active,
focus, focus-visible, contains-focus, tab stop, key context, listeners, scroll). `window.FocusPath` lists element ids and key
contexts from the root to the focus. `window.InputInterceptor` sees (and may consume) every input event first, for pick modes.

## Record and replay

```csharp
cx.StartRecording(includeText: true);            // virtual-clock timestamps; real windows need RecordingOptions.AllowRealInput
cx.SimulateClick(new Point(20, 45)); cx.SimulateKeystrokes("tab escape");
var rec = cx.Window!.StopRecording()!;            // FinalFocus = element id path, FinalDispatchPath = key contexts
File.WriteAllText("tests/fixtures/input/flow.json", rec.ToJson());
// later, in a fresh app with the same view:
Assert.Equal(rec.FinalFocus, cx2.Replay(InputRecording.Parse(json)));
```

Recording is opt-in and local to one window: no global hooks, no screen or clipboard capture. Typed text and printable keys are
stored as lengths unless `IncludeText`; replay types `x` placeholders of the same length. Mouse events store the
GlobalElementId path under the pointer and the offset inside it, so replays follow layout changes. Actions are recorded only
when dispatched from code (not when caused by recorded input). The JSON uses Utf8JsonWriter/JsonDocument (Native AOT safe).
Example fixture: tests/fixtures/input/dialog-focus-restore.json (Gpx.Input.Tests replay/*).

## Grid selection and keyboard

```csharp
var rows = GridRows.From(keys);                     // display order + key index; rebuild after each refresh
var sel = new GridSelection<int>();
GridKeys.EnsureBindings(app);                        // arrows, page keys, home/end, cmd/ctrl first/last, select-all, copy
GridKeys.Wire(Ui.Div().Id("grid").KeyContext(GridKeys.Context).TrackFocus(focus), sel, () => rows, columnCount: 4,
    pageRows: () => visibleRows, cell: (row, col) => data[row][col], clipboard: new AppClipboard(app));
sel.Reconcile(GridRows.From(newKeys));                // after sort/filter/insert/delete: selection follows row identity
```

Copy writes TSV (`Tsv.Format`, Excel quoting for tabs, newlines and quotes; `Tsv.Parse` reads it back) through an
`IClipboardAdapter`: `AppClipboard` uses the platform clipboard (headless in tests), `MemoryClipboard` keeps it in memory.

## Surface input

```csharp
Ui.Surface(source).Id("chart").TrackFocus(focus)
    .OnSurfacePointer((e, w, cx) => producer.Pointer(e.Kind, e.Position))   // surface-local device px
    .OnKeyDown((e, w, cx) => producer.Key(e.Keystroke));
```

Events: Enter, Leave, Down, Up, Move, Scroll. A press that starts inside keeps delivering Move/Up outside (with `Inside = false`)
until release. Scroll deltas are device px for precise (trackpad) scrolling. A surface with `.TrackFocus` is focused by a press
and takes part in Tab order; an occluding element above it takes the pointer.

## Files from the OS, force touch, pinch

```csharp
Ui.Div().Id("inbox").DragOver<ExternalPaths>(s => s.Bg(theme.DropHighlight))
    .OnDrop<ExternalPaths>((files, w, cx) => Import(files.Paths));         // Finder drag: an in-app drag of ExternalPaths
Ui.Div().Id("map").OnPinch((e, w, cx) => zoom *= 1 + e.Delta)              // Delta > 0 zooms in
    .OnMousePressure((e, w, cx) => { if (e.Stage == PressureStage.Force) Peek(); });
```

Platforms send `FileDropEvent` (Entered with paths, Pending, Submit, Exited); core turns it into mouse moves with the left button held and a
mouse up, so drag-over styles and drop listeners behave as for in-app drags. Recordings never contain file paths, pressure or pinch.
Tests: `cx.SimulateFileDrop(point, ["/tmp/a.txt"])` (returns true when a target took them), `SimulateFileDragOver`, `SimulateFileDragExit`,
`SimulatePinch`, `SimulateMousePressure`.

## Scrolling

```csharp
var scroll = new ScrollHandle();
Ui.Div().Id("list").OverflowYScroll().TrackScroll(scroll).Children(rows);
scroll.ScrollToItem(42);                 // minimal scroll that shows child 42 (after the next layout)
scroll.ScrollToBottomAfterLayout();      // e.g. chat logs
int top = scroll.TopItem, bottom = scroll.BottomItem;
```

Precise (trackpad) deltas are pixels, line deltas use the line height. Inner containers consume the delta until they hit their
limit, then the outer container scrolls. Started/Moved/Ended (momentum) phases all apply their deltas.
Test helper: `cx.SimulateScroll(point, new Point(0, -120))`.

## Character palette

`window.ShowCharacterPalette()` opens the system emoji & symbols picker (macOS: NSApp orderFrontCharacterPalette). The chosen
character arrives through the focused element's text input handler like typed text. Platforms without one ignore the call.

## Accessibility

```csharp
Ui.Div().Id("volume").Role(AccessibilityRole.Slider).AriaLabel("Volume").AriaNumericValue(v, 0, 100)
    .OnAccessibilityAction(AccessibilityAction.Increment, (w, cx) => SetVolume(v + 5));
window.AccessibilityActive = true;                        // the platform turns this on when an assistive app connects
// After a frame has rendered the slider:
var tree = window.AccessibilityTree;                      // nodes: id, role, label, value, toggled, bounds, actions, parent
foreach (var node in tree.Nodes)
    if (node.AuthorId == "volume")
        window.PerformAccessibilityAction(node.Id, AccessibilityAction.Increment, cx);
```

Only elements with an id and a role become nodes; children attach to the nearest node above them. `OnClick` adds the Click
action, `TrackFocus` adds Focus. The focused node follows keyboard focus; `.AriaActiveDescendant(true)` marks the current item of
a focused list or grid. When focus stays somewhere else (a combobox or command-palette query field while Up/Down move the highlight
in a sibling list), use `.AriaActiveDescendantFor(queryFocusHandle, isHighlighted)` on the option: it is reported as the focused node
(`AccessibilityTree.Focused`, `Focused` on the node) while that handle has focus, wherever the handle's element is; the last claim
painted wins and it overrides the ancestor rule. Typing still goes to the focused field. Elements with a role but no id produce no node;
each such case is listed once in `Window.AccessibilityWarnings` and printed once as `[gpx] a11y: ...` on stderr (only while
collection is on). `Window.AccessibilityTreeChanged` fires after a frame that changed the tree. Built-in Button, Checkbox,
Switch and TextInput carry their roles, labels and toggle state. The window hands an `IPlatformAccessibility` adapter to `IPlatformWindow.Accessibility`; the macOS adapter exports the tree through NSAccessibility.
