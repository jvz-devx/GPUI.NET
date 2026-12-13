# Accessibility in Gpx

Gpx, an opinionated .NET take on GPUI's programming model (not affiliated with Zed Industries), exposes an accessibility tree to macOS (NSAccessibility), Windows (UI
Automation) and Linux (AT-SPI2) for elements that declare a role. **VoiceOver has not been tried** (it needs a permission prompt this
project does not request), so do not treat a Gpx app as screen-reader ready. This page says what exists, what is missing and how it
compares with upstream GPUI (zed main @ 7c643f45).

## Summary

| Area | Gpx (macOS arm64) | Upstream GPUI |
|---|---|---|
| Accessibility tree exposed to the OS (NSAccessibility / VoiceOver) | **Yes, verified in-process and with a separate AX client; VoiceOver not tried.** Elements with a role become `NSAccessibilityElement`s under the content view (native/src/gpx_ax.m); collection stays off until an assistive client first asks. Tree changes post layout/value/focus/destroyed notifications. | Yes, via AccessKit (`accesskit`, `accesskit_macos`): nodes built per frame from elements with an `id` and a `role` (`gpui/src/window/a11y.rs`, `gpui/src/_accessibility.rs`). |
| Roles, labels, values (`.role()`, `.aria_label()`, `.aria_*()`, `on_a11y_action`) | **Yes** (src/Gpx/Interactivity/Accessibility.cs): `.Role(..)`, `.AriaLabel/Description/Value/Placeholder(..)`, `.AriaToggled/Selected/Expanded/Disabled(..)`, `.AriaOrientation(..)`, `.AriaMultiSelectable(..)`, `.AriaNumericValue(..)`, `.AriaPositionInSet(..)`, `.AriaGridPosition/Size(..)`, `.AriaActiveDescendant(..)`, `.OnAccessibilityAction(..)`. Gpx.Components TextInput sets its role. Gpx.Kit sets roles on Button, Switch, Checkbox, Tabs (TabList/Tab/TabPanel), Dialog, Select (ComboBox), lists, Tooltip and DataGrid (Grid/Row/Cell/ColumnHeader with grid positions, selection and the cursor cell as active descendant). | On `div` (`gpui/src/elements/div.rs`), demo in `gpui/examples/a11y.rs`. |
| Focus model, Tab traversal (`TabIndex`, `TabStop`), actions + key bindings, focus-visible styling | See "Keyboard access" | Yes (`gpui/src/tab_stop.rs`) |
| Text input with IME (marked text, NSTextInputClient) | See "Text input and IME" | Yes |
| System settings: Increase Contrast, Reduce Motion, Reduce Transparency, Dynamic Type | **Not read**; apps must query them. | Partially (window appearance) |
| Full Keyboard Access (macOS setting) | Not integrated; Gpx's own Tab traversal works regardless. | Same model |
| High-contrast / dark appearance change notifications | Not implemented | `window_appearance` |

In practice: an assistive client can see and press the roles an app declares (buttons, checkboxes, switches, text fields with value
and placeholder, lists and items with position and selection, custom elements given `.Role(..)`). Plain `Div`s without a role are
not exposed. A 100,000-row Kit DataGrid appears as one AXTable whose AXRow children are only its rendered rows. Until someone runs
VoiceOver against a Gpx app, do not ship one to users who rely on assistive technology.

## Keyboard access
Code: `src/Gpx/` focus and key dispatch, `src/Gpx.Kit/Base/Behaviors.cs`, `src/Gpx.Components/TextInput.cs`; reference
[API-INPUT.md](API-INPUT.md).

- **Focus handles.** `cx.FocusHandle().TabStop(true)` plus `.TrackFocus(handle)` makes an element focusable; `window.Focus(h)` and
  `h.IsFocused(window)` move and test focus. Clicking a focusable control focuses it, as in GPUI.
- **Tab / Shift-Tab.** When no binding handles Tab, focus moves to the next/previous tab stop in element-tree order (`TabIndex(n)`
  changes it). Verified with real AppKit key events (ActionsTodo `tab:focus-moves-to-list`).
- **Controls.** Kit `Button`, `Checkbox` and `Switch` are tab stops with a focus ring; Enter or Space activates a focused control
  like a click. Disabled controls are not tab stops. Style focus with `.Focus(s => ..)` and `.FocusVisible(..)`.
- **Actions.** Any command can have a binding (`cx.BindKeys(new KeyBinding("cmd-n", new OpenSummary(), "TodoList"))`). Gpx does
  **not** make arbitrary `OnClick` handlers keyboard-reachable; the author must make the element focusable or bind an action. All
  examples in `examples/` can be driven from the keyboard and show their key help.
- **Lists.** Arrow keys in the examples' lists are app bindings (ActionsTodo `TodoListView`), not built into `UniformList`. Kit's
  DataGrid binds its own navigation keys (Workbench `grid:cmd-down-last-row`, `grid:cmd-up-first-row`).
- Not implemented: focus restoration after a window closes (the app does it), macOS Full Keyboard Access integration.

## Text input and IME
- The content view implements NSTextInputClient (`native/src/gpx_window.m`: `insertText`, `setMarkedText:selectedRange:replacementRange:`,
  `unmarkText`, `markedRange`, `selectedRange`, `attributedSubstringForProposedRange`, `firstRectForCharacterRange`,
  `characterIndexForPoint`, `doCommandBySelector`). Keys go through `interpretKeyEvents`, so input methods (Japanese, Chinese,
  Korean), dead keys and the emoji picker reach the focused text input.
- `TextInput` (Gpx.Components) keeps a marked range, underlines it and reports the caret rectangle for the candidate window. Default
  macOS bindings: arrows, option-arrows (words), cmd-arrows (line), shift variants (selection), cmd-a/c/x/v/z, cmd-shift-z,
  cmd-backspace, enter (submit).
- Tests: ActionsTodo `ime-text+cmd-enter:adds-item` (umlauts, CJK, emoji through AppKit's `insertText`) and
  `tests/Gpx.Render.Tests/WindowTests.cs` (marked text). The candidate window itself was not screenshot-tested.
- A `TextInput` is an `AXTextField` with value, placeholder and label (`TextInput.AccessibleLabel`, `AccessibleDescription`;
  Kit.TextField passes `.Label(..)`). It has no selected range or insertion point for assistive clients. Not implemented: spell
  checking, dictation beyond what insertText delivers, bidi-aware caret movement (the caret moves in logical UTF-16 order).

## How to make your own elements accessible
```csharp
Ui.Div().Id("rows").TrackFocus(focus)
    .Role(AccessibilityRole.List).AriaLabel("Rows")                     // a list
    .Child(Ui.Div().Id(("row", ix))
        .Role(AccessibilityRole.ListItem).AriaLabel($"Item {ix}")         // each visible row
        .AriaPositionInSet(ix + 1, total).AriaSelected(selected)
        .AriaActiveDescendant(selected)                                   // focus on the list reports the selected row
        .OnClick(...));
```
**Every element with a role needs an `.Id(..)`**: without one the role is dropped silently. `Ui.List(..)` takes a role the same way.
Only the rows a list renders exist in the tree, like everything else in the frame.
Plain text needs nothing: each text element is a `StaticText` node named by its whole text (also when it shows truncated),
with an id under its nearest element id. Inside a node that names itself from its content (Button, CheckBox, Switch,
RadioButton, TextInput, Label, StaticText, Heading, Link, Image, ListItem, Cell, ColumnHeader, MenuItem, Tab, Slider,
ProgressIndicator, ComboBox, SpinButton, Separator, Tooltip) the text is that node's caption and gets no node of its own.
[examples/Gpx.Testing.Sample/SignUp.cs](../examples/Gpx.Testing.Sample/SignUp.cs) shows roles and labels on plain elements.

## Testing it in-process (no permission prompt)
`Gpx.Platform.Mac.Testing.MacWindowSimulation` ([source](../src/Gpx.Platform.Mac/Testing/MacWindowSimulation.cs)) calls the
NSAccessibility protocol on your own view as an assistive client would: `window.AccessibilityDump()` (the tree as text; the first call
activates collection), `window.AccessibilityPerform(label, action)` (1 handled, 0 refused, -1 not allowed, -2 no such element) and
`window.IsAccessibilityRequested()`. The hit-test and notification probes are internal to the repo's tests. Examples: the `a11y:*`
steps of [examples/Workbench/WorkbenchSelfTest.cs](../examples/Workbench/WorkbenchSelfTest.cs) (roles, visible grid rows only, AXPress
on a tab) and `tests/Gpx.Render.Tests/AccessibilityTests.cs`.

## Still missing vs upstream GPUI (zed main @ 7c643f45: gpui/src/window/a11y.rs, gpui/src/_accessibility.rs via AccessKit)
1. Text-field details for assistive clients: selected range, insertion point, line/character queries.
2. Announcements for live regions.
3. A test with VoiceOver itself (needs the Accessibility permission; out of scope for unattended runs). The IME candidate window's
   on-screen placement is also unverified.

## Secure (password) fields on macOS
A node marked secure (`.AriaSecure()`; Gpx.Components `TextInput.Secure` and Kit `TextField.Secure()` set it) reports itself the way
NSSecureTextField does. AccessKit 0.26.3 (locked by upstream @7c643f45) maps `Role::PasswordInput` to the same role and subrole but
passes the app's value through, so upstream apps mask text themselves.
- Role `AXTextField`, subrole `AXSecureTextField` (a secure node with another role keeps its role and is still masked).
- `AXValue` is one U+2022 per hidden character (the core's `ValueLength`, in graphemes). The core never exports the text, and the
  bridge ignores a value on a secure node (src/Gpx.Platform.Mac/MacWindow.Accessibility.cs, native/src/gpx_ax.m).
- `AXNumberOfCharacters` is that count, `AXSelectedText` is empty, and `AXStringForRange` / `AXAttributedStringForRange` answer
  bullets, for property, attribute-name and parameterized reads. `AXValue` and `AXSelectedText` are not settable.
- A length change posts `AXValueChanged`. A node that stops being secure loses the subrole and the masking.
- Secure event input is described in [WINDOW-CHROME.md](WINDOW-CHROME.md#secure-text-fields). The core forwards secure focus through
  the input handler, even when tree collection is off.
- Tests: Render `secure-text-mac/` (a fake tree, plus the real core with `Div().Role(TextInput).AriaValue(secret).AriaSecure()`); the
  dump is checked for the absence of the secret.

## Windows: UI Automation

Gpx serves UI Automation itself (`src/Gpx.Platform.Windows/Accessibility/`); upstream uses AccessKit's Windows adapter. The HWND
answers `WM_GETOBJECT(UiaRootObjectId)` with a fragment root; every tree node is a fragment backed by a hand-built COM object
(`UiaCom`, `UiaTextRange`; native vtables of `[UnmanagedCallersOnly]` functions, AOT-safe). A separate UI Automation client
verified names, roles, focus, editing, toggle and invoke actions and secure values. Narrator speech, physical input and moves
between monitors with different DPI settings are unverified; see [Platforms](PLATFORMS.md#windows).

### The COM boundary (crash fix)
- Every entry point (121 vtable slots over 16 interfaces, 79 `[UnmanagedCallersOnly]` methods) runs inside one guard (`UiaCom.Call/Out`,
  `UiaTextRange.Call/Out`). Null out-pointers and null interface pointers are rejected before provider code runs, with `E_INVALIDARG`
  (`E_POINTER` for `QueryInterface`'s `ppv`).
- Out-parameters are written only inside the `try` block and reset to empty on failure, never from a catch handler, and only when an
  earlier write through the same pointer succeeded (under Native AOT a second fault in a catch handler kills the process).
- A removed element answers `UIA_E_ELEMENTNOTAVAILABLE` from every method except `IUnknown` and `get_ProviderOptions`. A managed
  exception becomes `UIA_E_ELEMENTNOTAVAILABLE` if the element went away during the call, `E_INVALIDARG` for an `ArgumentException`,
  `E_OUTOFMEMORY`, or else `E_FAIL`.
- Diagnostics: `UiaBoundary.Faults`, `UiaBoundary.Rejected`, `UiaBoundary.Recent` (last 64 entries: entry point and exception type), and
  one `[gpx] uia: fault …` stderr line per entry point for the first 10 entry points per process. Tree-change events, `WM_GETOBJECT`
  and text refresh are guarded too, so accessibility cannot break a frame.
- A wild pointer that is neither null nor in the low null range is still a hard crash, as in any native COM server.

### Node lifecycle
- A node that leaves the tree has its element marked removed and unregistered; `UiaDisconnectProvider` is called and the element drops
  its own reference. Client-held references stay valid and answer `UIA_E_ELEMENTNOTAVAILABLE`; the client's last `Release` frees the
  object and its GCHandle. A lookup of a removed id gets a new, unregistered dead element; a node that comes back gets a new live
  element with a new runtime id.
- When collection is switched off, core (`Window.AccessibilityEndFrame`) empties its tree without raising `TreeChanged`, so the Windows
  layer reconciles with `IPlatformAccessibility.Tree` after every frame (`WindowsAccessibility.SyncTree`, called from `RefreshText` in
  `WindowsWindow.Draw`). Whether macOS and Linux have the same gap was not verified.
- `ApplyTree` creates elements only for nodes whose event-relevant properties changed, not for every unchanged node while other UIA
  clients listen. Test `a11y/lifecycle/a node removed by a re-render…` checks that the removed node's element was registered before and
  not after, and that no registered element lies outside the tree (`IsRegistered`, `RegisteredOutsideTree`).

### Compared with upstream (accesskit_windows 0.34.0, as locked by zed 7c643f45 Cargo.lock)
Sources read: `accesskit_windows-0.34.0/src/node.rs` (`control_type`, `patterns!`, `properties!`, selection helpers) and `adapter.rs`,
plus `gpui_windows/src/window.rs` and `events.rs` at 7c643f45 (`a11y_init`, `handle_wm_getobject`).

| Role (Gpx / AccessKit) | Upstream control type | Gpx control type | Patterns upstream | Patterns Gpx |
|---|---|---|---|---|
| Grid / Grid | DataGrid | DataGrid | Selection if selectable children | Grid, Table (when it has column headers), Selection if selectable items |
| Table / Table | Table | Table | Selection if selectable children | Grid, Table |
| Row / Row | DataItem | DataItem | SelectionItem: no | none (rows are not grid items) |
| Cell / Cell, GridCell | DataItem | DataItem | SelectionItem always for GridCell | GridItem, TableItem (cells with a grid position); SelectionItem when `AriaSelected` is set |
| ColumnHeader / ColumnHeader | DataItem | **HeaderItem** | none | GridItem when positioned; listed by Table/TableItem column headers |
| — / RowHeader | DataItem | no role in Gpx | none | — (`GetRowHeaders` is always empty) |
| List / List, ListBox | List | List | Selection if selectable children | Selection if selectable items |
| ListItem / ListItem, ListBoxOption | ListItem | ListItem | SelectionItem when selected is set | SelectionItem when `AriaSelected` is set; ExpandCollapse when `AriaExpanded` is set |
| — / Tree, TreeItem, TreeGrid | Tree, TreeItem, DataGrid | **no roles in Gpx** | SelectionItem (TreeItem), ExpandCollapse | Gpx.Kit Tree exports List/ListItem with level, position, expanded and selected (src/Gpx.Kit/Components/Tree.cs) |

Other differences:
- **Grid, GridItem, Table and TableItem patterns** go beyond upstream (not parity): AccessKit 0.34 implements Toggle, Invoke, Value,
  RangeValue, ScrollItem, SelectionItem, Selection, Text, ExpandCollapse and Window ("TODO: tables (#29)"). With them Narrator can read
  "Score, 7" for a cell.
- **Missing in Gpx:** ScrollItem and Window patterns; properties LocalizedControlType, AriaRole, AriaProperties, Culture, LiveSetting,
  IsRequiredForForm, ControllerFor and ProviderDescription. Gpx maps the description to HelpText; upstream maps the
  placeholder to HelpText and the description to FullDescription. Upstream computes SizeOfSet from the container when unset; Gpx
  reports it only when set.
- **Selection:** upstream's `IsSelectionRequired` follows aria-required and `CanSelectMultiple` aria-multiselectable. Gpx answers
  `IsSelectionRequired` true for tab lists only; `CanSelectMultiple` is the node's `MultiSelectable` (`.AriaMultiSelectable()`, set by
  a Kit ListBox with multiple selection). As upstream, a radio button has SelectionItem with IsSelected = its toggled state, and no
  Toggle pattern.
- **Orientation:** `UIA_OrientationPropertyId` is the node's `.AriaOrientation(..)`; a slider, progress bar or separator without one
  is horizontal, any other node none. The AT-SPI bridge uses the same defaults for its horizontal and vertical states.
- **Spin buttons and separators:** `SpinButton` is a Spinner, `Separator` a Separator (with RangeValue when it has a value, as the
  Kit Splitter handle).
- **Removed nodes:** upstream resolves the node id against the current tree on every call, so an id that reappears revives the old
  provider, and never calls `UiaDisconnectProvider`. Gpx disconnects for good and hands out a new element.
- **Errors:** a Rust panic inside an upstream COM method (e.g. util.rs `panic!("SAFEARRAY allocation failed")`) cannot unwind through
  `extern "system"` and aborts. Gpx returns `E_OUTOFMEMORY` there and catches every managed exception at the boundary.
- **Secure text (`IsSecure`):** `UIA_IsPasswordPropertyId` = TRUE (as AccessKit 0.34 for `Role::PasswordInput`).
  `ValuePattern.get_Value` and `UIA_ValueValuePropertyId` return one U+2022 per grapheme (`ValueLength`). The focused
  TextPattern snapshot uses bullets in the handler's UTF-16 units. Switching to secure mode invalidates the previous
  text snapshot before sending notifications and omits the previous plaintext from the value-change event.
  Upstream gpui has no secure node at the pin; the masking matches Win32 `ES_PASSWORD` edits. Tests
  `a11y/boundary/secure (password) nodes…` (portable) and `a11y/secure/a secure TextInput…` (Windows).

### Verification
`Gpx.Windows.Tests --filter a11y/boundary/` runs 8 portable tests on the Mac (JIT) through the real provider vtables: slot coverage,
removed elements, null pointers, throwing providers, the HRESULT policy, an invalid non-null out-pointer (`E_FAIL`, one recorded fault,
process alive), the IDropTarget guard and secure nodes. The Windows console AOT tests cover removed-node lifetimes, secure fields and
provider failures.

## Linux AT-SPI2

Gpx serves AT-SPI2 itself (`src/Gpx.Platform.Linux/Accessibility/`) over its own D-Bus client (`src/Gpx.Platform.Linux/DBus/`).
Upstream uses AccessKit's Unix adapter (accesskit_unix 0.22.1, accesskit_atspi_common 0.19.1, locked by zed 7c643f45 Cargo.lock); no
AccessKit code was copied, the crates were read for behavior only. The fake-bus tests did not cover Orca;
[Platforms](PLATFORMS.md#linux) lists the later Orca checks on Linux desktops.

### How it connects
1. `X11Window` and `WaylandWindow` attach to the same bridge, which starts with the first window. It subscribes to `PropertiesChanged`
   of `org.a11y.Status` on the session bus, then reads `IsEnabled` and `ScreenReaderEnabled` from `org.a11y.Bus`.
2. While both are false, nothing else happens; tree collection (`IPlatformAccessibility.Active`) stays off, as on macOS and Windows.
3. When either becomes true, the bridge gets the accessibility bus from `org.a11y.Bus.GetAddress`, connects and calls
   `org.a11y.atspi.Socket.Embed` on the registry with `(own unique name, /org/a11y/atspi/accessible/root)`. Collection turns on only
   after Embed replies.
4. When both turn false, the accessibility bus closes or the last window closes, every object is reported defunct; the bridge sends
   `Unembed`, closes the connection and turns collection off.

Environment: `GPX_LINUX_A11Y=0` or `NO_AT_BRIDGE=1` turn the bridge off. `GPX_LINUX_A11Y=1` turns it on without an assistive
technology (for testing). `AT_SPI_BUS_ADDRESS` replaces the address from GetAddress. `LinuxPlatform.AccessibilityState` reports
the state as text, for example `on (IsEnabled=True, ScreenReaderEnabled=False): embedded as :1.42 under :1.0 /org/a11y/atspi/accessible/root`.

### Objects
- `/org/a11y/atspi/accessible/root` is the application (role application, Application interface, ToolkitName "Gpx"); its children are
  the windows. Each window is a frame at `…/w{N}`, named by the title, with states active, resizable, focusable and the usual
  visible/showing/enabled/sensitive set.
- Each node is `…/w{N}/n{K}`; K is assigned per node id and never reused. A removed node is defunct for good (`GetState` →
  `{defunct}`, every other call → `UnknownObject`); a returning id gets a new path. One D-Bus subtree handler serves all nodes
  (`DBusConnection.RegisterObjectTree`), so tree changes register no D-Bus objects.

| Interface | When | What |
|---|---|---|
| Accessible | every object | role, name (label; static text and cells fall back to their value), description, parent, children, index in parent, state set, attributes (`level`, `posinset`, `setsize`, `placeholder-text`, `keyshortcuts`, `rowindex`/`colindex` 1-based, `rowcount`, `colcount`), AccessibleId (author id) |
| Component | every node and frame | extents in screen, window and parent coordinates in device pixels, `Contains`, `GetAccessibleAtPoint` (deepest node), layer, `GrabFocus` → Focus action, `ScrollTo` → ScrollIntoView |
| Action | nodes with actions | click, focus, increment, decrement, expand, collapse, scroll-into-view, show-menu, routed to `Window.PerformAccessibilityAction` |
| Text | text inputs, labels, static text, headings | content in code points (Gpx strings are UTF-16), character/word/sentence/line boundaries, caret and selection of the focused input from `IPlatformInputHandler`, character and range extents measured by the input handler |
| Cache | cache object | `GetItems` returns the application, frames and materialized descendants. `AddAccessible` and `RemoveAccessible` signal changes on the cache path. |
| EditableText | enabled, nonsecure text inputs | Set, insert, copy, cut, delete and paste through the active window's focused editable input handler. Copy, cut and paste use the window clipboard. |
| Value | sliders, progress, nodes with a numeric value | current/min/max/step. Setting CurrentValue does one Increment or Decrement toward it, because Gpx has no set-value action. |
| Selection | lists, tab lists, grids/tables | selected children; `SelectChild` clicks the item. Deselect and select-all answer false. |
| Table / TableCell | grids and tables | `NRows`/`NColumns` from the model's row and column counts. A 100,000-row virtualized grid reports 100,000 rows, but only rendered rows are children; `GetAccessibleAt` for an unrendered row returns the null reference. Cells report their (row, column), table, column header cells and span 1×1. |

On X11, screen positions include the window's client origin. Wayland does not expose that origin, so screen-coordinate positions are
window-relative there. Secure text inputs (`IsSecure`) have role password text (40); their Text interface returns `ValueLength`
bullets (U+2022). The bridge never asks the input handler for a secure field's text, and no event carries it.
Switching a focused field to secure mode drops the old selection and updates the interface cache so retained clients
stop offering EditableText. A change in scale sends updated device bounds even when the logical tree is unchanged.

### Events
After each tree change the bridge diffs the trees and emits, in this order: `ChildrenChanged` remove/add on the parent (or frame);
`StateChanged defunct` for removed nodes; `PropertyChange` accessible-name/description/role/value; `TextChanged` insert/delete for
inputs whose value changed; `BoundsChanged`; `StateChanged` per changed state; `SelectionChanged` on the container; focus last
(`StateChanged focused` 0 then 1, and `Focus:Focus`). After each frame: `TextCaretMoved` and `TextSelectionChanged` for the focused
input, and `PropertyChange accessible-name` on the frame when the title changed. Window focus in/out sends `StateChanged active` and
`Window:Activate`/`Deactivate`; opening and closing windows sends a root `ChildrenChanged` and `Window:Create`/`Destroy`.

### Compared with AccessKit's Unix adapter (accesskit_unix 0.22.1, accesskit_atspi_common 0.19.1)
- **Activation:** AccessKit watches only `IsEnabled` (`StatusProxy::receive_is_enabled_changed`, context.rs); Gpx also turns on for
  `ScreenReaderEnabled`. Both honour `AT_SPI_BUS_ADDRESS`.
- Both implement Cache. The fake-bus tests check the snapshot's registry parent and the types and paths of add/remove signals.
- **Actions:** AccessKit exposes only "click" (node.rs); Gpx exposes every declared action.
- **Tables:** AccessKit maps grids to role table and cells to table cell without Table or TableCell interfaces. Gpx implements both
  (row count, row index and column headers of a virtualized grid). This goes beyond upstream; it is not parity.
- AccessKit at the pin exposes Hyperlink. Gpx covers a link role and click action; Hyperlink, ControllerFor and live announcements
  await integration and verification of the author metadata, and LabelledBy is open. The pinned adapter has no Hypertext or
  EditableText interface.
- Text: the pinned adapter supports character, word, line and paragraph queries and rejects sentences. Gpx counts offsets in Unicode
  scalars; a character query returns an extended grapheme cluster; word and sentence segmentation use host ICU4C when available, with
  letter/number word groups and basic sentence punctuation as fallbacks; line and paragraph queries use hard breaks (the tree has no
  soft-wrap positions). Only the focused input reports its live caret and selection.
- **Removed nodes:** AccessKit revives the old path when an id returns; Gpx gives a new path and keeps the old one defunct.
- **Password text:** both map secure inputs to role password text.

### Limits
- Handlers run on the UI thread through the platform dispatcher, so a slow frame delays replies.
- Character and range extents come from the input handler only for the focused input on the UI thread; otherwise they fall back to
  the node's bounds and `GetOffsetAtPoint` returns -1.
- In a secure input, caret and selection offsets are the handler's UTF-16 offsets clamped to the bullet count, exact only when every
  character is one UTF-16 unit.
- Speech output, link metadata, relation-set navigation and live-region delivery have no Orca evidence.

### What Orca testing still has to prove
Orca has inspected the AT-SPI export over a separate bus ([Platforms](PLATFORMS.md#linux)), but none of these items has
been checked. A person on a Linux desktop with at-spi2-core would check that:
1. Orca announces the Workbench and KitGallery windows, and Tab/Shift-Tab read the focused control's name and role.
2. Buttons, checkboxes and switches can be pressed from Orca, and the new state is read.
3. In a text input, Orca reads characters, words, lines and the selection; a secure input reads "bullet" or nothing, never the text.
4. In the 100,000-row DataGrid, table navigation reads "row N of 100000", the column header and the cell. Watch what Orca does
   on rows that are not rendered: `GetAccessibleAt` returns the null reference for them (see Table / TableCell above).
5. Enabling and disabling Orca at runtime switches collection without a crash or stale tree; Accerciser shows no defunct object as live.
6. Opening, updating and closing a large tree keeps Orca current through cache additions and removals.
7. Editing, selection, copy, cut and paste target the focused field; secure fields expose neither editable text nor contents;
   grapheme clusters, words, sentences and hard lines work in multilingual text.
8. After the metadata work lands, how Orca follows a link, navigates controller relations and speaks a live change.

### Verification
`Gpx.Linux.Tests` group `atspi`: 21 portable tests against a fake bus and in-memory clipboard (JIT and Native AOT on macOS),
including role numbers against at-spi2-core, activation, exact replies and event bodies, tables, secure text, cache and edits. The
real-bus tests skip off Linux; with accessibility disabled on the desktop, registry embedding skips.
