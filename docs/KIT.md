# Gpx.Kit: a starter component kit

Project: `src/Gpx.Kit` (package `Gpx.Kit`, namespace `Gpx.ComponentKit`, base layer `Gpx.ComponentKit.Base`).
Tests: `tests/Gpx.Kit.Tests`. Gallery: `examples/KitGallery`.

The namespace is not `Gpx.Kit` on purpose. Code in a `Gpx.*` namespace (the examples live in `Gpx.Examples`) would bind the
simple name `Kit` to the namespace `Gpx.Kit` before the static class `Kit`, so `Kit.Button(...)` would stop compiling.

Gpx.Kit is a **starter kit**. It borrows two ideas from GPUI Kit (gpui-kit.com) and shadcn/ui: a split between unstyled
behavior (Base) and styled components, and source you own and can change. It does **not** cover all of GPUI Kit. The code is
a C# implementation on Gpx with no CSS, React, markup or WebView. No code, styles, assets or text were copied from GPUI Kit,
shadcn/ui or Zed. Gpx core has no dependency on it.

## Use it

```csharp
using Gpx;
using Gpx.ComponentKit;

public IIntoElement Render(Window window, Context<MyView> cx) =>
    Kit.Root(Ui.Div().P(16).Flex().FlexCol().Gap(8)
        .Child(Kit.Button("Save").Primary().Small().OnClick((e, w, app) => Save(app)))
        .Child(Kit.Switch("wifi", _wifi).Label("Wi-Fi").OnChange((v, w, _) => { _wifi = v; w.Refresh(); }))
        .Child(Kit.Dialog("confirm", _open).Title("Delete file?")
            .Footer(Kit.Button("Cancel").Outline().OnClick((_, w, _) => { _open = false; w.Refresh(); }),
                    Kit.Button("Delete").Destructive().OnClick((_, w, app) => Delete(app)))
            .OnOpenChange((v, w, _) => { _open = v; w.Refresh(); })));
```

- Everything starts at the static class `Kit`: type `Kit.` and the IDE lists every component.
- **State is app-owned.** Checked, selected, open and text values live in your view. You pass them in and update them in the
  change handlers, as in GPUI. Kit keeps only interaction state, such as menu highlight, focus handles and scroll position,
  keyed by element id.
- **Handlers can update just the view.** `(v, w, _) => { _x = v; w.Refresh(); }` redraws the whole window. Inside a view,
  `cx.Listener` gives a handler of the same shape that updates the view and notifies only it:
  `Kit.Switch("wifi", _wifi).OnChange(cx.Listener<bool>((self, v, w, c) => { self._wifi = v; c.Notify(); }))`.
  `MenuItem.OnSelect` and `Command.OnRun` take no value, so they keep the `(w, cx)` form.
- **Controlled and uncontrolled open state.** `Dialog(id, open)` and `CommandPalette(id, open)` take the open flag from you
  (a dialog has no trigger). `Popover(id, label)` opens from its trigger and accepts `.Open(bool)` when you want to control it.
  `DropdownMenu` and `Select` keep their open state themselves.
- **Wrap your root view in `Kit.Root(...)`.** It paints the theme background and hosts overlays: dialogs, menus, popovers,
  tooltips, toasts and the command palette. Without it, the first overlay throws an error that says this.
- Ids: controls default to an id derived from their label (`"button:Save"`). If two controls in one view share an id, Kit
  throws an error that names the id and gives the fix (`.Id("save-draft")`).

## Base vs Component

| Layer | Namespace | What it is |
|---|---|---|
| Base | `Gpx.ComponentKit.Base` | Unstyled behaviors: `Pressable`/`Toggle` (click, Enter/Space, disabled, focus), `RovingFocusGroup` (arrow keys, one tab stop), `FocusScope` (trap, auto-focus, restore on unmount), `DismissableLayer` (Escape, outside click, topmost-only), `Collapsible`, `ListNavigator` (up/down/home/end, typeahead with repeated-letter cycling), overlay portal + placement (`Overlays.Request`, flip/shift inside the window), retained state (`KitState`). |
| Component | `Gpx.ComponentKit` | Styled controls built only from Base + Gpx elements + Gpx.Components text input and grid primitives: Button, Checkbox, Switch, TextField, Tabs, DropdownMenu, ContextMenu, Select, Dialog, Popover, Tooltip, Toast, CommandPalette, DataGrid, Tree. |

Use Base to build a component with your own look. Use Component when the default look fits.

### Gpx.Components vs Gpx.Kit

The two packages split by dependency, not by styled versus unstyled:

- **`Gpx.Components`** holds interactive building blocks that run on core Gpx alone, with no `Kit.Root`, `KitTheme` or
  `KitState`: `TextInput` and `TextEditModel` (text editing and IME) and the grid selection and keyboard model (`GridSelection`,
  `GridActions`, `Tsv`). Their actions are nested in `TextInputActions` and `GridActions`, so `using Gpx.Components;` adds no
  names such as `Copy`, `Undo` or `Delete` next to your own actions. A multi-line text area or an editor buffer would go here.
- **`Gpx.Kit`** holds everything that runs on Kit's runtime: the Base behaviors, overlays, `KitState`, the theme and the styled
  controls. A styled wrapper such as `Kit.TextField` goes here.

Kit's API takes Components types (`Kit.TextField(Entity<TextInput>)`, `Kit.DataGrid(id, state, IGridRows<TKey>)`), so a Kit
app usually imports both namespaces. The Gpx.Kit package depends on Gpx.Components, so referencing Gpx.Kit is enough.

## Theming

`KitTheme` holds semantic tokens: `Background, Foreground, Card, Popover, Primary, Secondary, Muted, Accent, Destructive,
Border, Input, Ring, Overlay, Success, Warning` (each with a `*Foreground` pair where text sits on it), `Radius` (Sm, Md,
Lg, Xl, Full), `Typography` (font families, Xs to Xl, weights) and `Spacing`. They come from `Gpx.Styling.Theme`
(`KitTheme.FromTheme`), so the app theme and the Kit theme stay in step.

```csharp
using Gpx;
using Gpx.ComponentKit;
using Gpx.Styling;

cx.SetKitAppearance(ThemeAppearance.Dark);                                   // sets the app theme too
cx.SetKitThemeOverride(t => t with { Colors = t.Colors with { Primary = Colors.Rgb(0x7c3aed) } });  // brand override
cx.SetKitTheme(myTheme);                                                     // or a whole custom KitTheme
```

A theme switch repaints without new layout. The tests check that bounds stay the same and the pixels change.

## Source ownership

Every file in `src/Gpx.Kit/Components` is plain C# built on the public Base API. State styles go through
`.Hover(StyleRefinement)`, `.Active(..)` and `.FocusVisible(..)`, never `Interactivity` fields. To restyle a component past
what the theme tokens allow, copy it into your app and change it. That is the shadcn model. `./gx add` is macOS-only and
uses `plutil` to read the registry. It copies from this repository only, never from the network:

```sh
./gx add --list                                   # what can be copied
./gx add dialog select --to examples/MyApp/Ui     # copies Dialog.cs, Menu.cs (Select needs it), Select.cs + LocalKit.cs
```

- Each copy starts with a provenance header: Gpx version, source path, sha256 of the source and the date.
- The namespace becomes yours: by default the nearest `.csproj` name plus the folders below it, or `--namespace`.
- Copies call `LocalKit.X(...)`. `LocalKit.cs` is Kit's factory class in your namespace, so it builds your copies where they
  exist and Gpx.Kit's components otherwise. Use `LocalKit.Dialog(...)` in your app to get your version.
- Copies keep using Gpx.Kit's Base layer, theme and `KitStyle`, so keep the Gpx.Kit reference.
- Existing files are never overwritten without `--force`, and every target is checked before anything is written.
- Not copyable: toast (Kit.Root draws Gpx.Kit's own toast queue) and the Base layer. The list lives in `src/Gpx.Kit/registry.json`.
- The registry records the sha256 of every copyable file (`fileHashes`). The test `registry/registry.json matches the component
  sources` fails when a component file changes without a hash update, when a listed file or type is missing, or when a new file in
  `Components/` is neither listed nor in `notCopyable`. After changing a component, update its hash (`shasum -a 256`).

## Overlays

Kit draws overlays through its own portal layer (`OverlayLayerElement` inside `Kit.Root`). Each component registers a
request while it renders. The layer lays requests out last with `LayoutAsRoot`, places them against their anchor (flipping
and shifting to stay in the window) and paints them on top. Kit needs this registry for stacking (Escape closes only the
topmost layer), for detecting focus-scope unmount (focus restore) and for toasts.

Kit uses its own overlay layer because switching to `Deferred` and `Anchored` would change the behavior:
- Kit builds overlay content in the layer's prepaint, after the trigger's bounds are known in the same frame. `Deferred` lays its
  child out in the normal layout pass, so `Anchored.Attach(target)` would place a menu against the trigger's bounds from the
  previous frame (one frame late on open, resize and scroll).
- Focus restore detects unmounted focus scopes at the end of the layer's prepaint. Deferred prepaint runs after the whole root,
  so that check would need a hook after deferred draws, which Kit does not have.
- Kit's stacking order (`OverlayRequest.Index`: Escape and outside clicks go to the topmost layer) would have to map onto
  `Deferred` priorities shared with any non-Kit deferred elements.
- The gain is small: Kit.Root's layer already paints last, above all app content.

## Component status

DONE means implemented and covered by a passing test. On December 6, 2026, `tests/Gpx.Kit.Tests` passed 51/51 and
KitGallery passed 21/21 self-test steps with AppKit events in JIT and Native AOT builds on wgpu and Metal. After adding
TextInput labels and an active descendant for the palette, the suites recorded 51/51 and 22/22 respectively, including
`a11y:palette-active-descendant`.

| Component | Status | Tests (group/name) |
|---|---|---|
| Pressable, Toggle | DONE | button/*, toggles/* |
| RovingFocusGroup | DONE | base/roving |
| FocusScope (trap/restore) | DONE | base/focusscope, dialog/*, replay/kit-dialog-focus-restore |
| DismissableLayer | DONE | dialog/*, menu/*, popover+tooltip+toast/* |
| ListNavigator + typeahead | DONE | base/listnav/* |
| Overlay placement | DONE | base/placement |
| Theme (tokens, light/dark, overrides) | DONE | theme/*, KitGallery theme:* |
| Button | DONE | button/* |
| Checkbox, Switch | DONE | toggles/* |
| TextField | DONE | textfield/* |
| Tabs | DONE | tabs/* |
| DropdownMenu, ContextMenu | DONE | menu/* |
| Select | DONE | select/* |
| Dialog | DONE | dialog/*, replay/kit-dialog-focus-restore |
| Popover, Tooltip, Toast | DONE | popover+tooltip+toast/* |
| CommandPalette | DONE | palette/* |
| DataGrid | DONE | datagrid/* (virtualization-bounded-node-count, selection-stable-on-refresh, edit-commit-cancel-focus-restore, copy-tsv, column resize) |
| Tree | DONE | tree/* |
| Accessibility semantics | DONE | a11y/* (one test per component), KitGallery a11y:* |
| `./gx add` registry | DONE | registry/*, scratch-app copies compile |

## Keyboard

| Component | Keys |
|---|---|
| Button, Checkbox, Switch | Tab to focus; Enter/Space activates |
| Tabs | Left/Right (or Up/Down when vertical), Home/End; one tab stop |
| Menus, Select | Down/Up/Enter/Space open from the trigger; Up/Down/Home/End move; letters jump (typeahead); Enter/Space choose; Escape closes and focus returns to the trigger; Tab closes |
| Dialog | Focus moves in (initial focus or first field); Tab/Shift+Tab cycle inside; Escape closes (unless `.Alert()`); focus returns to the opener |
| Tree | Up/Down, Right expands then enters, Left collapses then goes to the parent, Home/End, Enter activates, letters jump |
| CommandPalette | Type to filter; Up/Down (Ctrl+P/N) move; Enter runs; Escape closes and focus returns |
| DataGrid | `GridActions`: arrows, Shift extends, Home/End, Cmd+Up/Down, Page Up/Down, Cmd+A, Cmd+C (TSV); Kit adds Enter/F2 to edit, Enter commits, Escape cancels |

### Shortcut labels per OS

`KeyDisplay` (Components/Menu.cs) turns binding syntax into the label an OS shows, like upstream's keystroke display with an
explicit operating system (crates/gpui/src/platform/keystroke.rs at the pinned commit). Menus, the command palette and the examples
use it, so no Kit UI hard-codes `⌘`.

| `KeyDisplayOs` | "cmd-shift-p" / "ctrl-shift-p" | Multi-stroke "ctrl-k ctrl-s" |
|---|---|---|
| `MacOS` | ⇧⌘P (glyphs in AppKit menu order ⌃⌥⇧⌘; ↩ ⌫ ⌦ ⇥ arrows) | ⌃K ⌃S |
| `Windows` | Ctrl+Shift+P (same words as the native Win32 menu text, `WindowsKeyDisplay`; the platform key is "Win") | Ctrl+K, Ctrl+S |
| `Linux` | ctrl-shift-P (upstream's non-macOS display; super is "❖") | ctrl-K ctrl-S |

- `Format(keys)` and `ForAction(cx, action)` use the host OS. Pass a `KeyDisplayOs` (`Format(keys, os)`, `ForAction(cx, action, os)`)
  to show another OS's labels; there is no process-wide setting.
- `KeyDisplay.ForAction(cx, action)` reads the label from the app's keymap, so a label always matches the chord that is bound.
- Bind app shortcuts once for every OS with GPUI's `secondary-` modifier: `new KeyBinding("secondary-k", new OpenPalette())` is cmd-k on
  macOS and ctrl-k on Windows and Linux (`Keystroke.Parse` resolves it for the host; `new KeyBinding(keys, action, context,
  secondaryIsPlatform)` builds another OS's keymap in tests). `KeyDisplay.Format("secondary-k", os)` resolves it for the OS it
  formats for. A plain `cmd-` means the Windows/Super key off macOS. (The earlier `KeyDisplay.PlatformKeys` helper was removed in
  favour of `secondary-`; it was never released.)
- Deviation from upstream on macOS: upstream writes Control as "^" and orders ⌘ before ⇧; Kit keeps the AppKit menu order and ⌃ so Kit
  menus match the native menu bar.

### Password fields

`Kit.TextField(input).Label("Password").Secure()` sets `TextInput.Secure` on the input. A secure input:
- paints one `TextInput.MaskChar` (U+2022) per grapheme; caret, selection, clicks and IME geometry follow the bullets;
- ignores copy and cut (paste works), moves/deletes by word to the start/end, and selects everything on double click, so word
  boundaries are not revealed;
- keeps IME composition working (the marked text is shown masked and underlined; an input method reading text back gets mask
  characters except for its own marked text);
- marks its accessibility node `.AriaSecure()`: core exports `IsSecure = true` and `ValueLength` (graphemes), never the value; label and
  placeholder stay. Gpx.Testing redacts by this flag.
- `TextInput.Text` still returns the real text to the app. See [platform accessibility](ACCESSIBILITY.md) for how each backend exports secure fields.

## Accessibility

Kit components describe themselves in the accessibility tree with `.Role()` and `.Aria*()` builders. The macOS platform
mirrors that tree to NSAccessibility. Collection is off until an assistive client asks, so it costs nothing
by default. Mapping:

| Component | Nodes and properties | Actions |
|---|---|---|
| Button | Button: label (`.AriaLabel(..)` overrides it for icon buttons), disabled; menu/popover triggers report expanded | Click, Focus |
| Checkbox, Switch | CheckBox / Switch: label, description, toggled, disabled | Click (toggles), Focus |
| TextField | TextInput node: label = field label, description = help text or error, disabled, value, placeholder (via `TextInput.AccessibleLabel/AccessibleDescription/AccessibleDisabled`; no wrapper Group). `.Secure()`: the node is `IsSecure` with `ValueLength` only, never the value | Focus on the input |
| Tabs | TabList (`.AriaLabel`) > Tab (label, selected, position in set, disabled); TabPanel labelled with the selected tab | Click selects |
| DropdownMenu, ContextMenu | Menu (labelled with the trigger or `ContextMenu.AriaLabel`) > MenuItem (label, key shortcut, position in set, toggled for checkable items, disabled). The highlighted item is the focused node (active descendant). The context-menu area is a Group | Click chooses; ShowMenu on the area opens the menu |
| Select | ComboBox (`.AriaLabel`, value = selected option, placeholder, expanded) + List > ListItem (selected, disabled); highlight is the focused node | Click opens / chooses |
| Dialog | Dialog (AlertDialog with `.Alert()`): label = title, description; content and footer are inside it | Escape closes (keyboard) |
| Popover, Tooltip | Popover panel: Dialog labelled with the trigger. Tooltip: Tooltip node with the text while shown | Click on the trigger |
| Toast | Group "Notifications" > per toast a Group (AlertDialog for Destructive): label = title, description; close button "Dismiss notification" | Click dismisses |
| CommandPalette | Dialog "Command palette" > query TextInput (label "Search commands") + List "Commands" > ListItem (label, group as description, key shortcut, selected = highlight). The highlighted command is the focused node while the query field has focus (`.AriaActiveDescendantFor(queryFocusHandle)`) | Click runs |
| DataGrid | Grid (`.AriaLabel`, size = all rows + header row, columns) > Row 0 with ColumnHeader cells, then Row r+1 > Cell (label = text, grid position, selected). Only visible rows have nodes. The cursor cell is the focused node while the grid has focus | Click on a cell moves the cursor there |
| Tree | List (`.AriaLabel`) > ListItem (label, level, expanded on nodes with children, position among siblings, selected); the selected row is the focused node | Click selects, Expand, Collapse |

An accessibility press on a Kit control focuses it first, like a mouse click, so dialogs and menus opened that way return focus
to it. TextField puts its label,
help/error text and disabled state on the TextInput node (the labelled wrapper Group is gone), and the palette reports the highlighted
command as the active descendant of the query field (core resolves it into `AccessibilityTree.Focused`, which the Mac export already
reads as the focused element; KitGallery `a11y:palette-active-descendant` checks it). The macOS export (`MacWindow.Accessibility.cs`) carries
roles, labels, descriptions, values, placeholders, enabled, selected, expanded, focus and the press/focus/increment/decrement
actions. Level, position in set, grid size, key shortcuts and the Expand/Collapse/ShowMenu actions are in the core tree (tested
headless) but are not exported to NSAccessibility yet.

Tests: `a11y/*` in Gpx.Kit.Tests (tree shape, labels, state after interaction, actions reaching app state). On the Mac, the
KitGallery self-test reads its own window's NSAccessibility tree in-process (`MacWindowSimulation.AccessibilityDump`, no VoiceOver, no
TCC permission): `a11y:kit-roles-and-labels` (expects `AXTextField label=Name`), `a11y:grid-visible-cells-only`, `a11y:press-checkbox`, `a11y:dialog`, `a11y:menu`,
`a11y:palette-active-descendant` (C2: open the palette by an AX press, the focused element is "Open dialog", after Down "Show toast")
(dumps in artifacts/selftest/KitGallery*/a11y-dump*.txt).

## DataGrid

`Kit.DataGrid(id, state, rows)` builds on `GridSelection<TKey>`, `GridActions` and `Tsv`
(`src/Gpx.Components/Grid.cs`) and on `UniformList`. Only visible rows become elements. Selection is keyed by row
identity. When you pass a new `IGridRows` after sorting, filtering or reloading, the grid calls `Reconcile`, and the
same records stay selected. Copy writes TSV to the app clipboard (in headless tests, the test platform's own clipboard:
`cx.ClipboardText`). Rows span the full grid width, so row separators reach the right edge even when the columns are
narrower than the grid. `DataGridState.Focus(window)` / `.FocusHandle` put focus on the grid or check it. `.Fill()` makes the
grid take the remaining height of a flex-column parent; with `Kit.Tabs(..).Fill()` a grid can fill a tab panel.

## Gallery

`examples/KitGallery` shows every component in light and dark. Run it with `./gx run KitGallery`. `GPX_SELFTEST=1` drives it
through real AppKit events (`MacWindowSimulation.Simulate*`) and checks pixels, focus restore, menus, the palette, grid selection and
the theme switch. Evidence goes to `artifacts/selftest/KitGallery/selftest.json` plus PNGs. Set `GPX_PASTEBOARD_NAME` to
include the copy step (it uses a private pasteboard).
