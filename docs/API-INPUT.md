# Gpx input, focus, actions and keymap

Mouse and keyboard listeners, focus, actions and key bindings, text input, testing helpers, record/replay, grid
selection and surface input. The examples use these imports; the test blocks use `TestAppContext` from
Gpx.Platform.Headless and `Assert` from the repository's `tests/Gpx.TestKit` runner.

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
`OnDrop<T>`, `DragOver<T>(style)`, `GroupDragOver<T>(group, style)`, and `Capture*` variants. Dispatch runs capture
root-to-leaf, then bubble leaf-to-root; `cx.StopPropagation()` ends it. Style precedence follows div.rs compute_style
([STYLING.md](STYLING.md#state-precedence-mirrors-divrs-compute_style)). A capture-phase mouse-move listener updates
hover state (as upstream), so it changes on the frame after the pointer moves, never during layout. Forgetting
`.Id(...)` throws with the fix: "…keeps state between frames, so the element needs an id. Add .Id(\"some-name\")…".

## Focus

```csharp
var focus = cx.FocusHandle().TabStop(true).TabIndex(1);
var field = Ui.Div().Id("field").TrackFocus(focus).FocusVisible(s => s.Border(2).BorderColor(theme.Ring));
var subscription = window.OnFocusIn(focus, cx, (w, app) => w.Refresh());
focus.Focus(window);
```

Keep the focus handle in view state and render `field`. The window retains the listener even if you drop the
`IDisposable`; keep `subscription` only to `Dispose()` it early. Unhandled Tab and Shift-Tab move focus;
`window.FocusNext()` / `window.FocusPrev()` do it from code. `FocusHandle.TabIndex(n)` sets the order but does not make
a tab stop (`FocusHandle.TabStop(true)` does). On an element, `.TabIndex(n)` makes a tab stop unless `.TabStop(false)`.
`.TabGroup()` keeps children together in tab order. Deactivating the window fires focus-out but keeps focus;
reactivation fires focus-in.

## Actions and key bindings

```csharp
sealed record SaveAction : IAction;
```

```csharp
app.ActionRegistry.Register(new SaveAction());                    // name for keymap JSON (default: "Namespace::Type")
app.BindKeys(new KeyBinding("cmd-s", new SaveAction(), "Editor")); // context predicate: "Editor", "a && !b", "Workspace > Editor"
Ui.Div().KeyContext("Editor").TrackFocus(focus).OnAction<SaveAction>((action, w, context) => Save());
window.DispatchAction(new SaveAction(), app);                      // from code or menus
```

A registry name belongs to one action type: registering the same type again replaces its factory, and any other registration
under the name throws `ArgumentException` and keeps the first one. The type is the declared action type (sealed or not); for a
factory declared with an interface or abstract type, such as `Register<IAction>("x", ...)`, it is the action the factory builds,
so two different actions registered that way also throw. Only such a factory is called during `Register`, once with null
arguments, to find that type. If it needs arguments, its type is unknown until the first `Build`, which checks it; until then no
other registration can take the name.

Precedence: the deepest matching context wins, then the later binding. Multi-stroke bindings ("cmd-k cmd-s") wait for
the next key and replay the prefix after 1 s. `NoAction` disables a lower binding. `window.KeystrokeTextFor(action, cx)`
and `app.KeyEquivalentFor(action)` give menu shortcut text.

A name belongs to one action type. Registering it again for the same type replaces the factory; registering it for
another type throws `ArgumentException`. Two types such as `Editor.Copy` and `Terminal.Copy` in one namespace share the
default name `Ui::Copy`, so give one of them its own `Name`.

Diagnostics: with `GPX_DEBUG_INPUT=1`, unhandled actions and keystrokes whose binding context never matched log the
dispatch path and the likely fix (nothing focused: call `handle.Focus(window)` and attach it with `.TrackFocus(handle)`;
handle not attached; element outside the context). Unknown action names in keymap JSON suggest the closest name.

## Text input

`Gpx.Components.TextInput` is a text field (single-line unless `MultiLine`) with grapheme-aware editing, IME
composition (marked text underlined, candidate window placed through `BoundsForRange`), selection, clipboard, undo/redo
and a blinking caret. Its actions are nested in `TextInputActions` (`TextInputActions.Copy`, name `input::Copy`), so
they do not clash with an app's own `Copy` or `Undo`. Default bindings follow the OS: `TextInputActions.MacBindings`
(cmd, alt words, emacs ctrl keys) or `TextInputActions.WindowsLinuxBindings` (ctrl-a/c/x/v/z/y, ctrl-arrows,
ctrl-backspace/delete). `TextInputActions.EnsureBindings(app)` binds the OS set once;
`TextInputActions.UseBindings(app, set)` picks one. Custom editors implement `IEntityInputHandler<T>` and call
`window.HandleInput(focus, new ElementInputHandler<T>(view, bounds), cx)` in paint.

The field cannot see a label next to it, so its owner sets `input.Read(cx).AccessibleLabel = "Name"`,
`AccessibleDescription` (help or error text) and `AccessibleDisabled` (semantic only). They render as
`.AriaLabel/.AriaDescription/.AriaDisabled` on the TextInput node; null means none. Set them before the frame renders
(Kit's TextField does this in its Render) or call `cx.Notify()` on the input.

### TextInput options

Set these on the input (`input.Update(cx, (t, c) => t.ReadOnly = true)`) before the frame renders, or follow with
`cx.Notify()`:

| Property | Default | Effect |
|---|---|---|
| `ReadOnly` | `false` | The field still takes focus, moves the caret, selects and copies. Typing, paste, cut, deletion, undo/redo, line breaks and IME composition change nothing. `SetText` still replaces the text, since it is the app's own call. |
| `MaxLength` | `null` (no limit) | Limit in UTF-16 code units. Typing, paste and IME commits insert only the whole graphemes that fit (a surrogate pair or combining sequence is never split); if nothing fits, nothing changes. IME preedit may exceed the limit while composing and is trimmed on commit. `SetText` is not clamped, lowering the limit keeps existing text, and deletion always works. Values below 0 throw `ArgumentOutOfRangeException`. |
| `SelectionColor` | `null` | Selection fill while focused. `null` uses the active theme's accent at 35 % of its alpha; without a theme, or with the built-in light accent, the classic blue `Rgba(0.2, 0.5, 1, 0.35)`. An unfocused selection is always neutral gray. |
| `MultiLine` | `false` | Keeps line breaks (CRLF and CR become LF). See below. |
| `SoftWrap` | `false` | With `MultiLine`: long lines wrap at the field's width into rows. See below. |

A multi-line field gets the key context `TextInput multiline`; its extra bindings use the predicate
`TextInputActions.MultiLineKeyContext` (`"TextInput && multiline"`):

| Action | macOS | Windows and Linux |
|---|---|---|
| `Newline` | enter, shift-enter | enter, shift-enter |
| `Submit` (raises `TextInputSubmitted`) | cmd-enter | ctrl-enter |
| `Up` / `Down` (keep the caret's x) | up / down, ctrl-p / ctrl-n | up / down |
| `SelectUp` / `SelectDown` | shift-up / shift-down | shift-up / shift-down |
| `LineStart` / `LineEnd` | home / end, cmd-left / cmd-right, ctrl-a / ctrl-e | home / end |
| `SelectToLineStart` / `SelectToLineEnd` | shift-home / shift-end, cmd-shift-left / cmd-shift-right | shift-home / shift-end |
| start / end of the text | cmd-up / cmd-down (shift to select) | ctrl-home / ctrl-end (shift to select) |

Up from the first line goes to the start of the text, down from the last line to the end. The field is one line
height tall per line; lines do not wrap, a long line scrolls horizontally.

With `SoftWrap`, a line longer than the field wraps at word boundaries (a word longer than the field breaks between
characters), and the field is one line height tall per row. Up and down move by row and keep the caret's x; home and end
go to the row's start and end. On a row that breaks at a space, end stops before that space. On a row that breaks inside
a word, end goes after the row's last character and the caret shows at the row's end. Up, down, clicking and dragging
can also put the caret there. Moving right or typing to the same offset puts the caret at the start of the next row.
Selection rectangles follow the rows, with no line-break mark at a soft break. IME bounds measure the current text
before the next frame. `DeleteToLineStart` (cmd-backspace) still deletes to the
start of the LF-separated line. Each line is shaped on its own, so an edit reshapes only its line. A `Secure` field keeps the single-line layout
and keys. Turning `MultiLine` off keeps line breaks already in the text. A single-line field keeps the plain `TextInput`
context, its bindings and enter-to-submit. Create an editor with `TextInput.NewMultiLine(cx, text)`: `TextInput.New` makes
a single-line field, which turns the line breaks of its initial text into spaces before `MultiLine = true` can be set.

`TextEditModel` has the same `ReadOnly` and `MaxLength` rules, plus `LineStart(offset)`, `LineEnd(offset)` and
`MoveLineStart(extend)` / `MoveLineEnd(extend)` for custom editors. Kit's `TextField` forwards `.ReadOnly()` and
`.MaxLength(n)` but not `MultiLine` (its box has a fixed height). The accessibility tree does not yet mark a field as
read-only or multi-line.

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

Each helper runs the app until parked. Tests use the headless platform's own clipboard (`cx.ClipboardText`), never the
user's pasteboard.

## Inspector data

`window.InputSnapshot()` returns focus, dispatch path, keyboard modality, pending keystrokes, hovered hitboxes, cursor,
tab order, drag/tooltip state and, while `window.CollectInputNodes` is true, one `InputNodeInfo` per interactive element
(hover, active, focus, focus-visible, contains-focus, tab stop, key context, listeners, scroll). `window.FocusPath` lists
element ids and key contexts from the root to the focus. `window.InputInterceptor` sees (and may consume) every input
event first, for pick modes.

## Record and replay

```csharp
cx.StartRecording(includeText: true);            // virtual-clock timestamps; real windows need RecordingOptions.AllowRealInput
cx.SimulateClick(new Point(20, 45)); cx.SimulateKeystrokes("tab escape");
var rec = cx.Window!.StopRecording()!;            // FinalFocus = element id path, FinalDispatchPath = key contexts
File.WriteAllText("tests/fixtures/input/flow.json", rec.ToJson());
// later, in a fresh app with the same view:
Assert.Equal(rec.FinalFocus, cx2.Replay(InputRecording.Parse(json)));
```

Recording is opt-in and local to one window: no global hooks, no screen or clipboard capture. Typed text and printable
keys are stored as lengths unless `IncludeText`; replay types `x` placeholders of that length. Mouse events store the
GlobalElementId path under the pointer and the offset in it, so replays follow layout changes. Actions are recorded only
when dispatched from code, not when caused by recorded input. The JSON uses Utf8JsonWriter/JsonDocument (Native AOT
safe). Example fixture: tests/fixtures/input/dialog-focus-restore.json (Gpx.Input.Tests replay/*). Format versions,
focus events and secure fields: [TESTING.md](TESTING.md#input-recordings-core-recorder).

## Grid selection and keyboard

```csharp
var rows = GridRows.From(keys);                     // display order + key index; rebuild after each refresh
var sel = new GridSelection<int>();
GridActions.EnsureBindings(app);                     // arrows, page keys, home/end, cmd/ctrl first/last, select-all, copy
GridActions.Wire(Ui.Div().Id("grid").KeyContext(GridActions.KeyContext).TrackFocus(focus), sel, () => rows, columnCount: 4,
    pageRows: () => visibleRows, cell: (row, col) => data[row][col]);
sel.Reconcile(GridRows.From(newKeys));                // after sort/filter/insert/delete: selection follows row identity
```

Copy writes TSV (`Tsv.Format`, Excel quoting for tabs, newlines and quotes; `Tsv.Parse` reads it back) to the app
clipboard (`App.WriteClipboardText`; in tests read it with `cx.ClipboardText`).

## Surface input

```csharp
Ui.Surface(source).Id("chart").TrackFocus(focus)
    .OnSurfacePointer((e, w, cx) => producer.Pointer(e.Kind, e.Position))   // surface-local device px
    .OnKeyDown((e, w, cx) => producer.Key(e.Keystroke));
```

Events: Enter, Leave, Down, Up, Move, Scroll. A press that starts inside keeps delivering Move/Up outside
(`Inside = false`) until release. Precise (trackpad) scroll deltas are device px. A surface with `.TrackFocus` is
focused by a press and is in the Tab order; an occluding element above it takes the pointer.

## Files from the OS, force touch, pinch

```csharp
Ui.Div().Id("inbox").DragOver<ExternalPaths>(s => s.Bg(theme.DropHighlight))
    .OnDrop<ExternalPaths>((files, w, cx) => Import(files.Paths));         // Finder drag: an in-app drag of ExternalPaths
Ui.Div().Id("map").OnPinch((e, w, cx) => zoom *= 1 + e.Delta)              // Delta > 0 zooms in
    .OnMousePressure((e, w, cx) => { if (e.Stage == PressureStage.Force) Peek(); });
```

Platforms send `FileDropEvent` (Entered with paths, Pending, Submit, Exited); core turns it into left-button-held
mouse moves and a mouse up, so drag-over styles and drop listeners work as for in-app drags. Recordings never contain
file paths, pressure or pinch. Tests: `cx.SimulateFileDrop(point, ["/tmp/a.txt"])` (true when a target took them),
`SimulateFileDragOver`, `SimulateFileDragExit`, `SimulatePinch`, `SimulateMousePressure`.

## Scrolling

```csharp
var scroll = new ScrollHandle();
Ui.Div().Id("list").OverflowYScroll().TrackScroll(scroll).Children(rows);
scroll.ScrollToItem(42);                 // minimal scroll that shows child 42 (after the next layout)
scroll.ScrollToBottomAfterLayout();      // e.g. chat logs
int top = scroll.TopItem, bottom = scroll.BottomItem;
```

Precise (trackpad) deltas are pixels; line deltas use the line height. Inner containers consume the delta until they
hit their limit, then the outer one scrolls. Started/Moved/Ended (momentum) phases all apply. Test helper:
`cx.SimulateScroll(point, new Point(0, -120))`.

A `TextInput` inside a scrolling div keeps its caret in view: after an edit or a caret move it calls
`window.RequestAutoscroll(caretBounds)` from prepaint, and the nearest scrolling ancestor scrolls the least distance that
shows that rectangle (GPUI: `request_autoscroll`). `SetText` does not scroll. Custom elements can make the same request.

## Character palette

`window.ShowCharacterPalette()` opens the system emoji & symbols picker (macOS: NSApp orderFrontCharacterPalette).
The chosen character arrives like typed text through the focused element's input handler. Platforms without one ignore
the call.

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

Only elements with an id and a role become nodes; children attach to the nearest node above. Plain text (a string child, `StyledText`) is a StaticText node named by its whole text, unless the nearest node above names itself from its content: a button, checkbox, item, cell, heading, link, label or StaticText already speaks for its caption. `OnClick` adds the Click
action, `TrackFocus` adds Focus. The focused node follows keyboard focus; `.AriaActiveDescendant(true)` marks the
current item of a focused list or grid. When focus stays elsewhere (a combobox or palette query field while Up/Down move
the highlight in a sibling list), put `.AriaActiveDescendantFor(queryFocusHandle, isHighlighted)` on the option: while
that handle has focus, wherever its element is, the option is the focused node (`AccessibilityTree.Focused`, `Focused`
on the node). The last claim painted wins and overrides the ancestor rule; typing still goes to the field.

A role without an id produces no node; each case is listed once in `Window.AccessibilityWarnings` and printed once as
`[gpx] a11y: ...` on stderr (while collection is on). `Window.AccessibilityTreeChanged` fires after a frame that changed
the tree. TextInput and the Gpx.Kit controls carry their roles, labels and toggle state. The window hands an internal
`IPlatformAccessibility` adapter to its platform window; on macOS it exports the tree through NSAccessibility.
