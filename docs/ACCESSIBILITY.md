# Accessibility in Gpx

> Status: agent D, updated 2026-12-06 02:21. Every statement about what works is checked against the code/tests listed in
> "How this was verified" at the end; anything not verified is marked as such.

Gpx is an unofficial clean-room port of GPUI's programming model to .NET. Since 2026-12-06 Gpx exposes an accessibility tree
to macOS (NSAccessibility) for elements that declare a role. **It has not been tried with VoiceOver itself** (that needs a
permission prompt this project does not request), so do not treat a Gpx app as screen-reader ready.
This page says what exists, what is missing, and how it compares with upstream GPUI.

## Summary

| Area | Gpx v0.1 (macOS arm64) | Upstream GPUI (zed main @ 7c643f45) |
|---|---|---|
| Accessibility tree exposed to the OS (NSAccessibility / VoiceOver) | **Yes, in-process verified; VoiceOver not tried.** Elements with a role become `NSAccessibilityElement`s under the content view (native/src/gpx_ax.m, agent A); collection stays off until an assistive client first asks. Tree changes post layout/value/focus/destroyed notifications. | Yes, via AccessKit (`accesskit`, `accesskit_macos`): nodes are built per frame from elements that have an `id` and a `role` (`gpui/src/window/a11y.rs`, `gpui/src/_accessibility.rs`). |
| Roles, labels, values (`.role()`, `.aria_label()`, `.aria_*()`, `on_a11y_action`) | **Yes** (agent C, src/Gpx/Interactivity/Accessibility.cs): `.Role(..)`, `.AriaLabel/Description/Value/Placeholder(..)`, `.AriaToggled/Selected/Expanded/Disabled(..)`, `.AriaNumericValue(..)`, `.AriaPositionInSet(..)`, `.AriaGridPosition/Size(..)`, `.AriaActiveDescendant(..)`, `.OnAccessibilityAction(..)`. Gpx.Components Button/Checkbox/Switch/TextInput set their roles. Gpx.Kit (agent K, since ~01:30) sets roles on Button, Switch, Checkbox, Tabs (TabList/Tab/TabPanel), Dialog, Select (ComboBox), lists, Tooltip and DataGrid (Grid/Row/Cell/ColumnHeader with grid positions, selection and the cursor cell as active descendant). | Implemented on `div` (`gpui/src/elements/div.rs`), demo in `gpui/examples/a11y.rs`. |
| Keyboard focus model (`FocusHandle`, `TrackFocus`, `Focus/Blur`) | See "Keyboard access" | Yes |
| Tab / Shift-Tab traversal, `TabIndex`, `TabStop` | See "Keyboard access" | Yes (`gpui/src/tab_stop.rs`) |
| Actions + key bindings (every pointer command reachable by keyboard if the app binds it) | See "Keyboard access" | Yes |
| Focus-visible styling (`.Focus(s => ..)`, `.FocusVisible(..)`) | See "Keyboard access" | Yes |
| Text input with IME (marked text, NSTextInputClient) | See "Text input and IME" | Yes |
| System settings: Increase Contrast, Reduce Motion, Reduce Transparency, Dynamic Type | **Not read.** Apps would have to query them themselves. | Partially (window appearance); no general support either |
| Full Keyboard Access (macOS system setting) | Not integrated: Gpx's own Tab traversal works regardless of the setting. | Same model (own traversal) |
| High-contrast / dark appearance change notifications | Not implemented | `window_appearance` |

## What this means in practice
- An assistive client can see and press the roles an app declares: buttons, checkboxes, switches, text fields (value and
  placeholder), lists and list items with position and selection, and custom elements given `.Role(..)`. Plain `Div`s without a role
  are not exposed. In the Workbench, a 100,000-row Kit DataGrid appears as one AXTable with only its rendered rows (24) as AXRow children.
- Nobody has run VoiceOver against a Gpx app. Until that happens, do not ship a Gpx app to users who rely on assistive technology.
- Keyboard-only users can operate an app **only as far as the app author binds actions to keys and makes controls focusable**
  (the examples in `examples/` do this; see below). There is no automatic keyboard access to arbitrary `OnClick` handlers.

## Keyboard access
What exists (code: `src/Gpx/` focus and key dispatch, `src/Gpx.Components/Controls.cs`, `src/Gpx.Components/TextInput.cs`; reference
[API-INPUT.md](API-INPUT.md)):

- **Focus handles.** `cx.FocusHandle().TabStop(true)` plus `.TrackFocus(handle)` makes an element focusable. `window.Focus(h)` and
  `h.IsFocused(window)` move and test focus.
- **Tab / Shift-Tab.** When no key binding handles Tab, focus moves to the next/previous tab stop in element-tree order
  (`TabIndex(n)` changes the order). Verified through real AppKit key events in the Showcase self-test (steps `tab:note→list`, `shift-tab:list→note`) and
  the ActionsTodo self-test (`tab:focus-moves-to-list`).
- **Controls.** `Button`, `Checkbox` and `Switch` (Gpx.Components) are tab stops with a focus ring (`FocusVisible`). A focused
  control is activated by Enter or Space like a click. This was seen in the ActionsTodo self-test: Space on a focused button
  opened a window. Disabled controls are not tab stops.
- **Clicking focuses.** Clicking a focusable control moves keyboard focus to it, as in GPUI.
- **Actions and key bindings.** Any command can have a key binding (`cx.BindKeys(new KeyBinding("cmd-n", new OpenSummary(), "TodoList"))`).
  Gpx does **not** make arbitrary `OnClick` handlers keyboard-reachable: the app author has to make the element focusable
  or bind an action. All examples in `examples/` can be driven entirely from the keyboard; their key help is on screen.
- **Lists.** Arrow keys, Home/End and PageUp/PageDown in the examples' lists are app-level bindings (Showcase `RowsPanel`,
  CustomElementList `DataView`), not built into `UniformList`.
- Not implemented: focus restoration after a window closes (the app does it), and macOS Full Keyboard Access integration.

## Text input and IME
- The window's content view implements NSTextInputClient in the native shim (`native/src/gpx_window.m`: `insertText`,
  `setMarkedText:selectedRange:replacementRange:`, `unmarkText`, `markedRange`, `selectedRange`,
  `attributedSubstringForProposedRange`, `firstRectForCharacterRange`, `characterIndexForPoint`, `doCommandBySelector`).
  Key events go through `interpretKeyEvents`, so input methods (Japanese, Chinese, Korean), dead keys and the emoji picker
  reach the focused text input.
- `TextInput` (Gpx.Components) keeps a marked (composition) range, renders it underlined and reports the caret rectangle so the
  candidate window is placed next to the text. Default macOS bindings: arrows, option-arrows (words), cmd-arrows (line),
  shift variants (selection), cmd-a/c/x/v/z, cmd-shift-z, cmd-backspace, enter (submit).
- Verified in the Showcase self-test through AppKit's own entry points: `type:non-ascii via insertText` (é, CJK,
  emoji ZWJ, Arabic, Hebrew), `ime:marked text` (setMarkedText) and `ime:commit replaces marked` (insertText over the marked range). The candidate window
  itself is AppKit UI and was not screenshot-tested.
- Accessibility of text: a `TextInput` is an `AXTextField` with its value, placeholder and, since 02:15, a label (`TextInput.AccessibleLabel`,
  plus `AccessibleDescription`; Kit.TextField passes its `.Label(..)` through). It has no selected range or insertion point for assistive clients. Not implemented either: spell checking, dictation
  integration beyond what insertText delivers, and bidi-aware caret movement (the caret moves in logical UTF-16 order).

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
This is the Showcase list ([examples/Showcase/RowsPanel.cs](../examples/Showcase/RowsPanel.cs)). **Every element with a role needs an
`.Id(..)`**: without one the role is dropped silently (no node, no error). `Ui.List(..)` takes a role the same way (examples/Lists, step `a11y:log-visible-messages-only`). Only the rows a `UniformList` renders
exist in the tree (17 of 10,000 in the self-test), like everything else in the frame.

## Testing it in-process (no permission prompt)
`MacWindow` has test hooks that call the NSAccessibility protocol on your own view, as an assistive client would
([src/Gpx.Platform.Mac/MacWindow.Accessibility.cs](../src/Gpx.Platform.Mac/MacWindow.Accessibility.cs), agent A):
`AccessibilityDump()` (the tree as text; the first call activates collection), `AccessibilityPerform(label, action)`
(1 handled, 0 refused, -1 not allowed, -2 no such element), `AccessibilityHitTest(point)` and `AccessibilityNotifications`.
See the `a11y:*` steps at the end of [examples/Showcase/ShowcaseSelfTest.cs](../examples/Showcase/ShowcaseSelfTest.cs).

## Still missing vs upstream GPUI (zed main @ 7c643f45: gpui/src/window/a11y.rs, gpui/src/_accessibility.rs via AccessKit)
1. Text-field details for assistive clients: selected range, insertion point, line/character queries.
2. Announcements for live regions.
3. A test with VoiceOver itself (needs the Accessibility permission; out of scope for unattended runs).

## How this was verified
- Code read on 2026-12-06: `native/src/gpx_ax.m` and `gpx_ax.h` (NSAccessibility elements, notifications), `src/Gpx.Platform.Mac/MacWindow.Accessibility.cs`
  (role mapping, test hooks), `src/Gpx/Interactivity/Accessibility.cs` (builders), `src/Gpx.Components/Controls.cs` and `TextInput.cs`
  (roles), `native/src/gpx_window.m` (NSTextInputClient). Gpx.Kit components (roles added by K around 01:30).
- Showcase self-test, real AppKit event path plus the NSAccessibility protocol in-process (no Accessibility permission), 36/36 on
  `GPX_RENDERER=metal` and on `wgpu`, 2026-12-06 01:00. Accessibility steps: `a11y:off-until-asked`, `a11y:tree-roles-and-labels`
  (buttons −1/+1/Reset, checkboxes, the Dark theme switch as AXCheckBox/AXSwitch, the note AXTextField with label "Note"), `a11y:press-button`,
  `a11y:toggle-checkbox`, `a11y:hit-test`, `a11y:unknown-element`, `a11y:list-visible-rows-only`, `a11y:focus-follows-selection`.
  Dumps: `artifacts/selftest-d/Showcase-{metal,wgpu}/a11y-dump.txt` and `a11y-dump-list.txt`. Commands: [QA-CHECKLIST.md](QA-CHECKLIST.md).
- Workbench self-test (Gpx.Kit), 40/40 on metal and wgpu, 2026-12-06 02:20: `a11y:workbench-roles` (AXTextField "Dataset name" and "Filter customers", AXTable "Orders", AXTabGroup with the
  "Orders"/"Live surface" tab buttons, column header cells, AXButton "Commands ⌘K"), `a11y:grid-visible-rows-only` (24 AXRow for 99,997 rows),
  `a11y:press-tab` (AXPress on "Live surface" switches the tab, "Orders" switches back). The focused element reported is the grid's cursor
  cell. Dump: `artifacts/selftest-d/Workbench-{metal,wgpu}/a11y-dump.txt`.
- Keyboard and IME steps: Showcase (`tab:note→list`, `shift-tab:list→note`, `type:non-ascii via insertText`, `ime:marked text`,
  `ime:commit replaces marked`) and ActionsTodo (`tab:focus-moves-to-list`), on both renderers.
- Not verified: VoiceOver itself, the IME candidate window's placement on screen.

## Secure (password) fields on macOS (lane M3)
A node marked secure (`.AriaSecure()`; Gpx.Components `TextInput.Secure` and Kit `TextField.Secure()` set it) reaches NSAccessibility the
way NSSecureTextField reports itself. AccessKit 0.26.3, which upstream @7c643f45 locks, maps `Role::PasswordInput` to the same role and
subrole; it passes the app's value through, so upstream apps supply masked text themselves.
- Role `AXTextField`, subrole `AXSecureTextField` (a secure node with another role keeps its role and is still masked).
- `AXValue` is one U+2022 per hidden character (the core's `ValueLength`, in graphemes). The core never exports the text, and the bridge
  ignores a value on a secure node if one arrives (src/Gpx.Platform.Mac/MacWindow.Accessibility.cs, native/src/gpx_ax.m).
- `AXNumberOfCharacters` is that count, `AXSelectedText` is empty, and `AXStringForRange` / `AXAttributedStringForRange` answer bullets.
  This holds for property reads, attribute-name reads and parameterized reads.
- `AXValue` and `AXSelectedText` are not settable on a secure field.
- A length change posts `AXValueChanged`. A node that stops being secure loses the subrole and the masking.
- Secure event input (keyboard isolation while the field has focus) is described in [WINDOW-CHROME.md](WINDOW-CHROME.md#secure-text-fields-lane-m3-2026-12-06).
  The core forwards secure focus through the input handler, including when assistive tree collection is off.
- Verified in-process (no permission prompt, no VoiceOver): Render `secure-text-mac/` (a fake tree, plus the real core with
  `Div().Role(TextInput).AriaValue(secret).AriaSecure()`). The dump is checked for the absence of the secret. 10/10 locked runs:
  results/M3/render-x10.

## Windows: UI Automation (lane W1, 2026-12-06; this section is owned by lane W1)

On C2, every full Windows console run passed all 20 accessibility cases, and five dedicated console Native AOT runs passed 100/100. The wider Windows acceptance run had failures. Narrator, physical input and DPI changes remain unverified. [C2 Windows host report](evidence/WINDOWS-HOST-20261206T125851Z.md).

Gpx serves UI Automation itself (`src/Gpx.Platform.Windows/Accessibility/`). Upstream GPUI uses AccessKit's Windows adapter instead.
The HWND answers `WM_GETOBJECT(UiaRootObjectId)` with a fragment root. Every node of the window's accessibility tree is a fragment
backed by a hand-built COM object (`UiaCom`, `UiaTextRange`; native vtables of `[UnmanagedCallersOnly]` functions, AOT-safe).

### The COM boundary (crash fix)
- A Windows regression test exposed an unguarded write at the UIA COM boundary. It caused a managed failure under JIT and terminated the Native AOT process. The guard now covers out-parameter initialization as well as the provider call.
- **Now:** every entry point (121 vtable slots over 16 interfaces, 79 `[UnmanagedCallersOnly]` methods) runs inside one guard
  (`UiaCom.Call/Out`, `UiaTextRange.Call/Out`). Null out-pointers and null interface pointers are rejected before any provider code runs,
  with `E_INVALIDARG` (`E_POINTER` for `QueryInterface`'s `ppv`). Out-parameters are written only inside the `try` block and reset to empty
  on failure, but never from a catch handler, and only when an earlier write through the same pointer succeeded (lane W3, see
  "Lane W3 additions" below). A removed element answers `UIA_E_ELEMENTNOTAVAILABLE` from every method except `IUnknown` and `get_ProviderOptions`.
  A managed exception becomes `UIA_E_ELEMENTNOTAVAILABLE` if the element went away during the call, `E_INVALIDARG` for an
  `ArgumentException`, `E_OUTOFMEMORY`, or else `E_FAIL`.
- **Diagnostics:** `UiaBoundary.Faults`, `UiaBoundary.Rejected` and `UiaBoundary.Recent` (the last 64 entries, each naming the entry point
  and exception type), and one `[gpx] uia: fault …` line on stderr per entry point, for the first 10 entry points per process.
  Tree-change events, `WM_GETOBJECT` and text refresh are guarded the same way, so accessibility cannot break a frame.
- A wild pointer that is not null and not in the low null range is still a hard crash, as in any native COM server.

### Node lifecycle
- When a node leaves the tree, its element is marked removed and unregistered. `UiaDisconnectProvider` is called, and the element drops
  its own reference. References a client still holds stay valid and answer `UIA_E_ELEMENTNOTAVAILABLE`; the client's last `Release` frees
  the object and its GCHandle. A lookup of a removed id gets a new, unregistered dead element. A node that comes back gets a new live
  element with a new runtime id.
- **Second bug found:** when collection is switched off, core (`Window.AccessibilityEndFrame`) empties its tree without raising
  `TreeChanged`, so the Windows layer never saw the removal (the VM's "removed nodes are disconnected" FAIL). The Windows layer now
  reconciles with `IPlatformAccessibility.Tree` after every frame (`WindowsAccessibility.SyncTree`, called from `RefreshText` in
  `WindowsWindow.Draw`). The core behaviour itself is reported to root (coord/issues/W1-root-a11y-tree-cleared-without-event.md); macOS
  and Linux may have the same gap.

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
- **Grid, GridItem, Table and TableItem patterns:** upstream has none. AccessKit 0.34 implements Toggle, Invoke, Value, RangeValue,
  ScrollItem, SelectionItem, Selection, Text, ExpandCollapse and Window ("TODO: tables (#29)" in node.rs). Gpx adds the four table patterns,
  so Narrator can read "Score, 7" for a cell. This goes beyond upstream; it is not parity.
- **Missing in Gpx:** the ScrollItem and Window patterns, and the properties LocalizedControlType, AriaRole, AriaProperties, Culture,
  LiveSetting, Orientation, IsRequiredForForm, ControllerFor and ProviderDescription. Gpx maps the node's description to HelpText; upstream
  maps the placeholder to HelpText and the description to FullDescription. Upstream computes SizeOfSet from the container when the node has
  none; Gpx only reports it when it is set.
- **Selection:** upstream's `IsSelectionRequired` follows aria-required and `CanSelectMultiple` follows aria-multiselectable. Gpx answers
  true for tab lists only, and `CanSelectMultiple` is always false (the tree has no multiselect flag). Upstream also maps radio buttons to
  SelectionItem through their toggled state; Gpx exposes radios with the Toggle pattern.
- **Removed nodes:** upstream keeps provider objects and resolves the node id against the current tree on every call, so a removed node
  answers `UIA_E_ELEMENTNOTAVAILABLE` and an id that reappears makes the old provider live again. It does not call `UiaDisconnectProvider`.
  Gpx disconnects for good and hands out a new element when the id returns.
- **Errors:** upstream methods return `Result` → HRESULT. A Rust panic inside a COM method (for example SAFEARRAY allocation failure,
  util.rs `panic!("SAFEARRAY allocation failed")`) cannot unwind through `extern "system"` and aborts. Gpx returns
  `E_OUTOFMEMORY` there and catches every managed exception at the boundary.

### UIA regression coverage

- The Native AOT guard only clears an output on failure if it could initialize that output. The Windows regression test checks the failure HRESULT and that the process survives.
- **Lifecycle in the console session.** `a11y/lifecycle/a node removed by a re-render…` failed 5/5 in the console session: when other UIA
  clients listen, `ApplyTree` created and registered an element for every unchanged node while raising events. Elements are now created
  only for nodes whose properties changed. The test no longer counts live elements; it checks that the removed node's element was
  registered before and is not after, and that no registered element lies outside the tree.
- **Secure text (C2's `IsSecure` flag).** A secure node reports `UIA_IsPasswordPropertyId` = TRUE (as AccessKit 0.34 does for
  `Role::PasswordInput`). `ValuePattern.get_Value`, `UIA_ValueValuePropertyId`, value-change events and the TextPattern text are one
  U+2022 per grapheme (`ValueLength`), never the secret; the TextPattern snapshot stores only the bullets. `SetValue` on a secure field
  replaces its text without the old value passing through UIA. Upstream gpui at the pin has no secure node, so the masking choice is Gpx's (it matches
  what Win32 `ES_PASSWORD` edits expose). Tests `a11y/boundary/secure (password) nodes…` (portable) and `a11y/secure/a secure TextInput…`
  (Windows).

### Verification
Mac (portable, JIT): `Gpx.Windows.Tests --filter a11y/boundary/`, 8 tests (5 by lane W1, 3 by lane W3):
- `a11y/boundary/every [UnmanagedCallersOnly] method of the UIA bridge sits in a provider vtable slot, and every slot is a listed entry point`
- `a11y/boundary/removed (disconnected) elements answer UIA_E_ELEMENTNOTAVAILABLE from every provider method and reset its out-parameter`
- `a11y/boundary/null out-pointers and null interface pointers are rejected with E_INVALIDARG …`
- `a11y/boundary/a provider method that throws returns a failure HRESULT, resets its out-parameter and is recorded; …`
- `a11y/boundary/HRESULT policy: …`
- `a11y/boundary/an invalid non-null out-pointer faults on its first write: …` (W3)
- `a11y/boundary/IDropTarget guard: …` (W3)
- `a11y/boundary/secure (password) nodes: …` (W3)

The provider objects are real, and every slot is called through its function pointer. On the Mac, provider code that reaches a Windows
API fails inside the guard; that failure is what the throwing-provider test relies on.

The GO-2 Windows host report records repeated console AOT accessibility runs and their scope. The tests covered removed-node lifetimes, secure fields and provider failures. [Windows verification](evidence/WINDOWS-HOST-20261206T110440Z.md).

## Linux AT-SPI2 on X11

On C2, 16 fake-bus cases and one read-only accessibility-bus status check passed on Linux. Registry embedding was omitted because accessibility was disabled on that desktop. The later cache, editing and Unicode tests ran against a fake bus on macOS under JIT and Native AOT. Orca and those later cases on Linux still need verification. [C2 Linux host report](evidence/LINUX-HOST-20261206T125420Z.md).

Gpx serves AT-SPI2 itself (`src/Gpx.Platform.Linux/Accessibility/`), over the project's own D-Bus client (`src/Gpx.Platform.Linux/DBus/`).
Upstream GPUI uses AccessKit's Unix adapter (accesskit_unix 0.22.1 and accesskit_atspi_common 0.19.1, as locked by zed 7c643f45 Cargo.lock).
No AccessKit code was copied. Those crates were read for behaviour only.

### How it connects
1. The bridge starts when the first window gets an accessibility adapter (`X11Window` → `LinuxPlatform.AttachAtspi`). It subscribes to
   `PropertiesChanged` of `org.a11y.Status` on the session bus, then reads `IsEnabled` and `ScreenReaderEnabled` from `org.a11y.Bus`.
2. While both are false, nothing else happens. Tree collection (`IPlatformAccessibility.Active`) stays off, as on macOS and Windows,
   where collection starts only when an assistive client asks.
3. When either becomes true, the bridge asks `org.a11y.Bus.GetAddress` for the accessibility bus and connects to it. It then calls
   `org.a11y.atspi.Socket.Embed` on the registry with `(own unique name, /org/a11y/atspi/accessible/root)`. Collection turns on only after
   Embed replies.
4. When both turn false again, or the accessibility bus closes, or the last window closes, every object is reported defunct.
   The bridge then sends `Unembed`, closes the connection and turns collection off.

Environment: `GPX_LINUX_A11Y=0` or `NO_AT_BRIDGE=1` turn the bridge off. `GPX_LINUX_A11Y=1` turns it on without an assistive
technology (for testing). `AT_SPI_BUS_ADDRESS` replaces the address from GetAddress. `LinuxPlatform.AccessibilityState` reports
the current state as text, for example `on (IsEnabled=True, ScreenReaderEnabled=False): embedded as :1.42 under :1.0 /org/a11y/atspi/accessible/root`.

### Objects
- `/org/a11y/atspi/accessible/root` is the application (role application, Application interface, ToolkitName "Gpx"). Its children
  are the windows.
- Each window is a frame at `…/w{N}`, named by the window title, with the states active, resizable, focusable and the usual
  visible/showing/enabled/sensitive set.
- Each node is `…/w{N}/n{K}`. K is assigned per node id and never reused. A node that leaves the tree is defunct for good: it answers
  `GetState` with `{defunct}` and every other call with `UnknownObject`. A node whose id comes back gets a new path.
- One D-Bus subtree handler serves all nodes (`DBusConnection.RegisterObjectTree`), so tree changes do not register or unregister D-Bus objects.

| Interface | When | What |
|---|---|---|
| Accessible | every object | role, name (label; static text and cells fall back to their value), description, parent, children, index in parent, state set, attributes (`level`, `posinset`, `setsize`, `placeholder-text`, `keyshortcuts`, `rowindex`/`colindex` 1-based, `rowcount`, `colcount`), AccessibleId (author id) |
| Component | every node and frame | extents in screen, window and parent coordinates (device pixels: logical bounds × scale + the window's client origin), `Contains`, `GetAccessibleAtPoint` (deepest node), layer, `GrabFocus` → Focus action, `ScrollTo` → ScrollIntoView |
| Action | nodes with actions | click, focus, increment, decrement, expand, collapse, scroll-into-view, show-menu, routed to `Window.PerformAccessibilityAction` |
| Text | text inputs, labels, static text, headings | content in code points (Gpx strings are UTF-16), character/word/sentence/line boundaries, caret and selection of the focused input from `IPlatformInputHandler`, character and range extents measured by the input handler |
| Cache | cache object | `GetItems` returns the application, frames and materialized descendants. `AddAccessible` and `RemoveAccessible` signal changes on the cache path. |
| EditableText | enabled, nonsecure text inputs | Set, insert, copy, cut, delete and paste through the active window's focused editable input handler. Copy, cut and paste use the window clipboard. |
| Value | sliders, progress, nodes with a numeric value | current/min/max/step. Setting CurrentValue does one Increment or Decrement toward it, because Gpx has no set-value action. |
| Selection | lists, tab lists, grids/tables | selected children; `SelectChild` clicks the item. Deselect and select-all answer false. |
| Table / TableCell | grids and tables | `NRows`/`NColumns` from the model's row and column counts. A 100,000-row virtualized grid reports 100,000 rows, but only rendered rows are children; `GetAccessibleAt` for an unrendered row returns the null reference. Cells report their (row, column), table, column header cells and span 1×1. |

Secure text inputs (`IsSecure`, lane C2) have role password text (40). Their Text interface returns `ValueLength` bullets (U+2022).
The bridge never asks the input handler for a secure field's text, and no event carries it.

### Events
After each tree change the bridge compares the old and new trees and emits, in this order:
- `ChildrenChanged` remove/add on the parent (or the frame);
- `StateChanged defunct` for removed nodes;
- `PropertyChange` accessible-name/description/role/value;
- `TextChanged` insert/delete for text inputs whose value changed;
- `BoundsChanged`;
- `StateChanged` for each changed state;
- `SelectionChanged` on the container;
- focus last: `StateChanged focused` 0 then 1, and `Focus:Focus`.

After each frame it emits `TextCaretMoved` and `TextSelectionChanged` for the focused input, and `PropertyChange accessible-name`
on the frame when the title changed. Window focus in and out sends `StateChanged active` and `Window:Activate`/`Deactivate`. Opening
and closing windows sends a root `ChildrenChanged` and `Window:Create`/`Destroy`.

### Compared with AccessKit's Unix adapter (accesskit_unix 0.22.1, accesskit_atspi_common 0.19.1)
- **Activation:** AccessKit watches only `IsEnabled` (`StatusProxy::receive_is_enabled_changed`, context.rs). Gpx also turns on for
  `ScreenReaderEnabled`. Both honour `AT_SPI_BUS_ADDRESS`.
- Both adapters implement Cache. The fake-bus tests check the snapshot's registry parent and the types and paths of add/remove signals.
- **Actions:** AccessKit exposes one action, "click" (node.rs). Gpx exposes every action the node declares (focus, increment,
  decrement, expand, collapse, scroll-into-view, show-menu).
- **Tables:** AccessKit maps grids to role table and cells to table cell, but has no Table or TableCell interfaces. Gpx implements both,
  so the row count, row index and column headers of a virtualized grid are available. This goes beyond upstream; it is not parity.
- AccessKit at the pin exposes Hyperlink. Gpx's integrated evidence covers a link role and click action. Hyperlink, ControllerFor and live announcements are pending integration and verification of the author metadata. LabelledBy remains open. The pinned Unix adapter has no Hypertext or EditableText interface.
- The pinned adapter supports character, word, line and paragraph queries and returns an unsupported-granularity error for sentences. Gpx counts text offsets in Unicode scalars. A character query returns an extended grapheme cluster. Word and sentence segmentation use the host ICU4C when available, with letter/number word groups and basic sentence punctuation as fallbacks. Line and paragraph queries use hard breaks. The tree supplies no soft-wrap positions. Only the focused input reports its live caret and selection. Tests cover consecutive edits and UTF-8 byte lengths for insertion.
- **Removed nodes:** AccessKit resolves ids against the current tree, so an id that comes back makes the old path live again. Gpx gives it
  a new path and keeps the old one defunct.
- **Password text:** both map secure inputs to role password text.

### Limits
- X11 only: the bridge is attached in `X11Window`. Wayland windows are out of scope here.
- Handlers run on the UI thread through the platform dispatcher. A slow frame delays assistive-technology replies.
- Character and range extents come from the input handler only for the focused input, and only on the UI thread. Otherwise they fall back to the node's bounds, and `GetOffsetAtPoint` returns -1.
- In a secure input, caret and selection offsets come from the input handler's UTF-16 offsets, clamped to the bullet count. They are
  exact only when every character is one UTF-16 unit.
- Speech output, link metadata, relation-set navigation and live-region delivery have no Orca evidence.

### What Orca testing still has to prove
Nobody has tried Orca. A person on a Linux desktop (GNOME or another with at-spi2-core) would have to check that:
1. Orca announces the Workbench and Showcase windows, and Tab/Shift-Tab focus changes read the focused control's name and role.
2. Buttons, checkboxes and switches can be pressed from Orca, and the new state is read.
3. In a text input, Orca reads characters, words and lines while moving the caret, and reads the selection. A secure input reads "bullet" or nothing, never the text.
4. In the 100,000-row DataGrid, Orca's table navigation reads "row N of 100000", the column header and the cell. Watch how Orca behaves when
   it navigates to rows that are not rendered.
5. Enabling and disabling Orca at runtime switches collection on and off without a crash or a stale tree. Accerciser shows no defunct
   objects as live.
6. Opening, updating and closing a large tree keeps the Orca view current through cache additions and removals.
7. Editing, selection, copy, cut and paste target the focused field. Confirm that secure fields expose neither editable text nor their contents. Check grapheme clusters, words, sentences and hard lines in multilingual text.
8. After the metadata work is integrated, check how Orca follows a link, navigates controller relations and speaks a live change.

### Verification
Mac (portable, JIT), `Gpx.Linux.Tests`, group `atspi`: 16 portable tests, all passing (results/L2/linux-portable-5.json). They cover:
- role numbers and names against at-spi2-core;
- code-point text and boundaries;
- `RegisterObjectTree`;
- activation through `org.a11y.Status` (on, off, ScreenReaderEnabled, and the disabled, no-bus and no-org.a11y.Bus cases);
- the exact Accessible replies of the root, the frame and a button;
- extents and hit testing;
- action routing;
- the focused entry's text, caret and selection;
- secure text;
- list selection and tree-like items;
- the 100,000-row grid through Table/TableCell;
- exact event bodies for name, state, value, children and focus changes;
- defunct on removal and when collection turns off;
- window activation, title and close;
- D-Bus errors.

The later L7 runs passed all 21 portable AT-SPI cases on macOS under JIT and osx-arm64 Native AOT. The five added cases cover cache snapshots, cache changes, consecutive edits, rejected edits and Unicode ranges. They use a fake bus and a private in-memory clipboard. The real-bus tests skipped there. The older Linux status check and pending registry embedding are described in the [C2 host report](evidence/LINUX-HOST-20261206T125420Z.md).
