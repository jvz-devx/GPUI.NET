# Gpx.Kit: a starter component kit

Project: `src/Gpx.Kit` (package `Gpx.Kit`, namespace `Gpx.ComponentKit`, base layer `Gpx.ComponentKit.Base`).
Tests: `tests/Gpx.Kit.Tests`. Gallery: `examples/KitGallery`.

The namespace is not `Gpx.Kit` on purpose: inside a `Gpx.*` namespace (the examples use `Gpx.Examples`) the simple name
`Kit` would bind to the namespace `Gpx.Kit` before the static class `Kit`, and `Kit.Button(...)` would stop compiling.

Gpx.Kit is a **starter kit**. It takes two ideas from GPUI Kit (gpui-kit.com) and shadcn/ui: unstyled behavior (Base)
split from styled components, and source you own and can change. It does **not** cover all of GPUI Kit. It is C# on Gpx
with no CSS, React, markup or WebView; no code, styles, assets or text were copied from GPUI Kit, shadcn/ui or Zed. Gpx
core does not depend on it.

## Use it

To try a component with sample data, add a static `[Preview]` method returning `IIntoElement` and run
[`gx preview`](DEV-LOOP.md#live-previews). The host supplies the Kit root, theme switch and inspector.

Reference `src/Gpx.Kit/Gpx.Kit.csproj` (it brings Gpx and Gpx.Components) and a platform project, as in
[Getting started](GETTING-STARTED.md#your-first-counter). A complete view:

```csharp
using Gpx;
using Gpx.ComponentKit;

public sealed class Settings : IRender<Settings>
{
    bool _wifi, _confirmOpen;
    public int Saves { get; private set; }

    public IIntoElement Render(Window window, Context<Settings> cx) =>
        Kit.Root(Ui.Div().P(16).Flex().FlexCol().Gap(8)
            .Child(Kit.Button("Save").Primary().Small().OnClick((_, w, _) => { Saves++; w.Refresh(); }))
            .Child(Kit.Switch("wifi", _wifi).Label("Wi-Fi").OnChange((v, w, _) => { _wifi = v; w.Refresh(); }))
            .Child(Kit.Button("Delete file").Destructive().OnClick((_, w, _) => { _confirmOpen = true; w.Refresh(); }))
            .Child(Kit.Dialog("confirm", _confirmOpen).Title("Delete file?")
                .Footer(Kit.Button("Cancel").Outline().OnClick((_, w, _) => { _confirmOpen = false; w.Refresh(); }),
                        Kit.Button("Delete").Destructive().OnClick((_, w, _) => { _confirmOpen = false; w.Refresh(); }))
                .OnOpenChange((v, w, _) => { _confirmOpen = v; w.Refresh(); })));
}
```

Open it with `app.OpenWindow(options, (_, app) => app.New(() => new Settings()))`, or test it headless with
`UiSession.OpenHeadless<Settings>((_, _) => new Settings(), out var view)` and
`ui.GetByRole(AccessibilityRole.Switch, "Wi-Fi").Click()` ([Testing](TESTING.md)).

- Everything starts at the static class `Kit`; type `Kit.` and the IDE lists every component.
- **State is app-owned.** Checked, selected, open and text values live in your view: pass them in and update them in the
  change handlers, as in GPUI. Kit keeps only interaction state (menu highlight, focus handles, scroll position), keyed
  by element id.
- **Handlers can update just the view.** `(v, w, _) => { _x = v; w.Refresh(); }` redraws the window. Inside a view,
  `cx.Listener` gives the same shape but updates and notifies only the view:
  `Kit.Switch("wifi", _wifi).OnChange(cx.Listener<bool>((self, v, w, c) => { self._wifi = v; c.Notify(); }))`.
  `MenuItem.OnSelect` and `Command.OnRun` take no value and keep the `(w, cx)` form.
- **Open state.** `Dialog(id, open)` and `CommandPalette(id, open)` take the open flag from you (a dialog has no
  trigger). `Popover(id, label)` opens from its trigger and accepts `.Open(bool)` to control it. `DropdownMenu` and
  `Select` keep their open state themselves.
- **Wrap your root view in `Kit.Root(...)`.** It paints the theme background and hosts dialogs, menus, popovers,
  tooltips, toasts and the command palette. Without it the first overlay throws an error saying so.
- Ids default to one derived from the label (`"button:Save"`). Two controls with the same id in one view throw an error
  that names the id and the fix (`.Id("save-draft")`).

## Base vs Component

| Layer | Namespace | What it is |
|---|---|---|
| Base | `Gpx.ComponentKit.Base` | Unstyled behaviors: `Pressable`/`Toggle` (click, Enter/Space, disabled, focus), `RovingFocusGroup` (arrow keys, one tab stop), `FocusScope` (trap, auto-focus, restore on unmount), `DismissableLayer` (Escape, outside click, topmost-only), `Collapsible`, `ListNavigator` (up/down/home/end, typeahead with repeated-letter cycling), overlay portal + placement (`Overlays.Request`, flip/shift inside the window), retained state (`KitState`). |
| Component | `Gpx.ComponentKit` | Styled controls built only from Base + Gpx elements + Gpx.Components text input and grid primitives: Button, Checkbox, Switch, RadioGroup, Slider, ProgressBar, Expander, Splitter, NumericUpDown, Calendar, DatePicker, TextField, TextArea, Tabs, DropdownMenu, ContextMenu, Select, Dialog, Popover, Tooltip, Toast, CommandPalette, DataGrid, Tree, ListBox. |

Use Base to build a component with your own look, Component when the default look fits.

### Gpx.Components vs Gpx.Kit

The packages split by dependency, not by styling:

- **`Gpx.Components`** runs on core Gpx alone (no `Kit.Root`, `KitTheme` or `KitState`): `TextInput` and
  `TextEditModel` (text editing and IME) and the grid selection and keyboard model (`GridSelection`, `GridActions`,
  `Tsv`). Their actions are nested in `TextInputActions` and `GridActions`, so `using Gpx.Components;` adds no `Copy`,
  `Undo` or `Delete` next to your own actions. A multi-line text area or an editor buffer would go here.
- **`Gpx.Kit`** holds everything on Kit's runtime: Base behaviors, overlays, `KitState`, the theme and the styled
  controls, including wrappers such as `Kit.TextField`.

Kit's API takes Components types (`Kit.TextField(Entity<TextInput>)`, `Kit.DataGrid(id, state, IGridRows<TKey>)`), so a
Kit app usually imports both namespaces. Gpx.Kit depends on Gpx.Components, so referencing Gpx.Kit is enough.

## Theming

`KitTheme` holds semantic tokens: `Background, Foreground, Card, Popover, Primary, Secondary, Muted, Accent,
Destructive, Border, Input, Ring, Overlay, Success, Warning` (each with a `*Foreground` pair where text sits on it),
`Radius` (Sm, Md, Lg, Xl, Full), `Typography` (font families, Xs to Xl, weights) and `Spacing`. They come from
`Gpx.Styling.Theme` (`KitTheme.FromTheme`), so the app and Kit themes stay in step.

```csharp
using Gpx;
using Gpx.ComponentKit;
using Gpx.Styling;

cx.SetKitAppearance(ThemeAppearance.Dark);                                   // sets the app theme too
cx.SetKitThemeOverride(t => t with { Colors = t.Colors with { Primary = Colors.Rgb(0x7c3aed) } });  // brand override
cx.SetKitTheme(myTheme);                                                     // or a whole custom KitTheme
```

For the gallery's shadcn-inspired neutral palette, call `cx.SetKitThemeOverride(KitTheme.Neutral)`.
The gallery's **Customize** panel applies overrides at runtime and keeps them when you switch between light and dark.
For example, to keep the appearance switch and use your own accent, dimensions and animation speed:

```csharp
cx.SetKitThemeOverride(source =>
{
    var t = KitTheme.Neutral(source);
    return t with
    {
        Colors = t.Colors with { Primary = Rgba.FromRgb(0x1d4ed8), PrimaryForeground = Rgba.White },
        Radius = t.Radius with { Md = Length.Px(6) },
        Spacing = t.Spacing with { Md = Length.Px(12) },
        Typography = t.Typography with { Sm = Length.Px(14) },
        ControlHeight = Length.Px(34),
        MotionDuration = TimeSpan.FromMilliseconds(150),
    };
});
```

`ControlHeight` sizes medium buttons, text fields, selects and date pickers. `Spacing.Md` controls medium button padding.
`MotionDuration` controls the switch spring and overlay entrances. The neutral preset uses 180 ms; the original themes
have no transition by default. Set it to zero to disable transitions. `App.ReduceMotion` always wins.
Changing only the palette keeps control bounds stable. Geometry and type overrides can change layout.

## Source ownership

Every file in `src/Gpx.Kit/Components` is plain C# on the public Base API. State styles go through
`.Hover(StyleRefinement)`, `.Active(..)` and `.FocusVisible(..)`, never `Interactivity` fields. To restyle past what the
theme tokens allow, copy the component into your app and change it (the shadcn model). `./gx add` (`scripts/gx/add.sh`)
reads the registry with `plutil` on macOS (`jq` elsewhere), and copies local files from this repository, never from the network:

```sh
./gx add --list                                   # what can be copied
./gx add dialog select --to MyApp/Controls       # copies Dialog.cs, Menu.cs (Select needs it), Select.cs + LocalKit.cs
```

On Linux run `scripts/gx/add.sh` from the checkout the same way (`./gx` is the macOS wrapper); it needs `jq`.

- `--dry-run` shows what it would write. Each copy starts with a provenance header: Gpx version, source path, sha256 of
  the source and the date.
- The namespace becomes yours: the nearest `.csproj` name plus the folders below it, or `--namespace`. The default folder
  is `Controls`. A namespace ending in `.Ui` or `.Kit` is refused: inside `MyApp`, `Ui.Div()` and `Kit.Button()` would
  look in `MyApp.Ui` or `MyApp.Kit` and stop compiling.
- Adding a component whose dependency an earlier add already copied keeps that copy (`./gx add select` after
  `./gx add command-palette` keeps your `Menu.cs`). A component you name again is refused unless you pass `--force`.
- Copies shadow Gpx.Kit's types of the same name, so a file with both `using Gpx.ComponentKit;` and `using MyApp.Controls;`
  gets CS0104 on `Command` or `Dialog`. Build through `LocalKit` (`LocalKit.Command("Open")`) or qualify the name.
- Copies call `LocalKit.X(...)`. `LocalKit.cs` is Kit's factory class in your namespace: it builds your copies where they
  exist and Gpx.Kit's components otherwise. Use `LocalKit.Dialog(...)` in your app to get your version.
- Copies keep using Gpx.Kit's Base layer, theme and `KitStyle`, so keep the Gpx.Kit reference.
- Existing files are never overwritten without `--force`; every target is checked before anything is written.
- Not copyable: toast (Kit.Root draws Gpx.Kit's own toast queue) and the Base layer. The list is in
  `src/Gpx.Kit/registry.json`.
- The registry records the sha256 of every copyable file (`fileHashes`). The test `registry/registry.json matches the
  component sources` fails when a component file changes without a hash update, a listed file or type is missing, or a
  new file in `Components/` is neither listed nor in `notCopyable`. After changing a component, update its hash
  (`shasum -a 256`).

[PACKAGING.md](PACKAGING.md#gx-add-check) describes `kit-add-check.sh`, which proves copies compile outside the repo.

## Overlays

Register a custom overlay in an `IRenderOnce` component, not directly in a view's `Render`. A view can reuse its
element tree and skip that call. The component registers its overlay on each layout. Keys are local to the owning
view and enclosing overlay. A structured key such as `("row", 7)` stays distinct from the string `"row-7"`.

Kit draws overlays through its own portal layer (`OverlayLayerElement` in `Kit.Root`). Each component registers a request
while it renders; the layer lays requests out last with `LayoutAsRoot`, places them against their anchor (flipping and
shifting to stay in the window) and paints them on top. The registry drives stacking (Escape closes only the topmost
layer), focus-scope unmount detection (focus restore) and toasts.

Kit does not use `Deferred` and `Anchored`: `Anchored.Attach(target)` would place overlays against the previous frame's
trigger bounds (one frame late on open, resize and scroll), focus-scope unmount detection would need a hook after
deferred draws, and Kit's stacking (`OverlayRequest.Index`) would have to share `Deferred` priorities with non-Kit
elements.

## Component status

Every component below is implemented and covered by a passing test in `tests/Gpx.Kit.Tests` or the KitGallery
self-test (AppKit events, JIT and Native AOT, wgpu and Metal).

| Component | Tests (group/name) |
|---|---|
| Pressable, Toggle, Button, Checkbox, Switch | button/*, toggles/* |
| RadioGroup | radio/* |
| Slider, ProgressBar | slider/*, progress/* |
| Expander | expander/* |
| Splitter | splitter/* |
| NumericUpDown | numeric/* |
| Calendar, DatePicker | calendar/*, date-picker/* |
| RovingFocusGroup, ListNavigator + typeahead, overlay placement | base/roving, base/listnav/*, base/placement |
| FocusScope (trap/restore), Dialog | base/focusscope, dialog/*, replay/kit-dialog-focus-restore |
| DismissableLayer | dialog/*, menu/*, popover+tooltip+toast/* |
| Theme (tokens, light/dark, overrides) | theme/*, KitGallery theme:* |
| TextField, TextArea, Tabs, Select, CommandPalette, Tree | textfield/*, textarea/*, tabs/*, select/*, palette/*, tree/* |
| ListBox | listbox/* |
| DropdownMenu, ContextMenu | menu/* |
| Popover, Tooltip, Toast | popover+tooltip+toast/* |
| DataGrid | datagrid/* (virtualization-bounded-node-count, selection-stable-on-refresh, edit-commit-cancel-focus-restore, copy-tsv, column resize) |
| Accessibility semantics | a11y/* (one test per component), KitGallery a11y:* |
| `./gx add` registry | registry/*, scratch-app copies compile |

## Keyboard

| Component | Keys |
|---|---|
| Button, Checkbox, Switch | Tab to focus; Enter/Space activates |
| RadioGroup | One tab stop, on the checked radio (else the first enabled one); any arrow key moves to the next or previous enabled radio and checks it, wrapping; Space checks the focused radio |
| Slider | Right/Up step up, Left/Down step down (Left and Right swap with `.RightToLeft()`); Page Up/Down jump by `.PageStep` (default a tenth of the range); Home/End go to the minimum and maximum |
| Expander | Tab to the header; Enter/Space shows or hides the content |
| Splitter | Tab to the handle; Left/Right (Up/Down when stacked) move it by `.KeyStep` (default 10 px), Left and Right swap with `.RightToLeft()`; Home/End give the first or the second pane its minimum |
| NumericUpDown | Tab to the field; type a number; Up/Down add or subtract a step, Page Up/Down a page step, Home/End go to the range's minimum and maximum (`NumericUpDownActions`; without a range they move the caret); Enter or leaving the field commits; Escape throws the typing away. The − and + buttons are no tab stops and repeat while held |
| Calendar | Tab to the month buttons, then to the grid (one tab stop); Left/Right a day (swapped with `.RightToLeft()`), Up/Down a week, Home/End the week's first and last day, Page Up/Down a month, Shift+Page Up/Down a year; Enter/Space choose |
| DatePicker | Enter, Space or Down on the trigger opens the calendar with the grid focused on the chosen day; choosing a day or Escape closes it and focus returns to the trigger |
| TextArea | Tab to the box; Enter inserts a line break; Up/Down move by row; the box scrolls to keep the caret in view (TextInput multi-line keys) |
| Tabs | Left/Right (or Up/Down when vertical), Home/End; one tab stop |
| Menus, Select | Down/Up/Enter/Space open from the trigger; Up/Down/Home/End move; letters jump (typeahead); Enter/Space choose; Escape closes and focus returns to the trigger; Tab closes |
| Dialog | Focus moves in (initial focus or first field); Tab/Shift+Tab cycle inside; Escape closes (unless `.Alert()`); focus returns to the opener |
| Tree | Up/Down, Right expands then enters, Left collapses then goes to the parent, Home/End, Enter activates, letters jump |
| ListBox | Up/Down, Page Up/Down, Home/End and letters move the cursor and select it; Enter activates. Multiple selection: Shift+move extends from the anchor, Ctrl+move (Cmd on macOS) moves the cursor only, Space toggles, Shift+Space selects anchor to cursor, Ctrl/Cmd+A selects all |
| CommandPalette | Type to filter; Up/Down (Ctrl+P/N) move; Enter runs; Escape closes and focus returns |
| DataGrid | `GridActions`: arrows, Shift extends, Home/End, Cmd+Up/Down, Page Up/Down, Cmd+A, Cmd+C (TSV); Kit adds Enter/F2 to edit, Enter commits, Escape cancels |

### Shortcut labels per OS

`KeyDisplay` (Components/Menu.cs) turns binding syntax into an OS's label, like upstream's keystroke display
(crates/gpui/src/platform/keystroke.rs at the pinned commit) with an explicit OS. Menus, the command palette and the
examples use it, so no Kit UI hard-codes `⌘`.

| `KeyDisplayOs` | "cmd-shift-p" / "ctrl-shift-p" | Multi-stroke "ctrl-k ctrl-s" |
|---|---|---|
| `MacOS` | ⇧⌘P (glyphs in AppKit menu order ⌃⌥⇧⌘; ↩ ⌫ ⌦ ⇥ arrows) | ⌃K ⌃S |
| `Windows` | Ctrl+Shift+P (same words as the native Win32 menu text, `WindowsKeyDisplay`; the platform key is "Win") | Ctrl+K, Ctrl+S |
| `Linux` | ctrl-shift-P (upstream's non-macOS display; super is "❖") | ctrl-K ctrl-S |

- `Format(keys)` and `ForAction(cx, action)` use the host OS; pass a `KeyDisplayOs` (`Format(keys, os)`,
  `ForAction(cx, action, os)`) for another OS. There is no process-wide setting.
- `KeyDisplay.ForAction(cx, action)` reads the app's keymap, so the label always matches the bound chord.
- Bind app shortcuts once for every OS with GPUI's `secondary-` modifier:
  `new KeyBinding("secondary-k", new OpenPalette())` is cmd-k on macOS and ctrl-k on Windows and Linux.
  `Keystroke.Parse` resolves it for the host, `new KeyBinding(keys, action, context, secondaryIsPlatform)` builds another
  OS's keymap in tests, and `KeyDisplay.Format("secondary-k", os)` resolves it for the target OS. A plain `cmd-` means
  the Windows/Super key off macOS.
- On macOS Kit deviates from upstream (which writes Control as "^" and puts ⌘ before ⇧): it keeps ⌃ and the AppKit menu
  order so Kit menus match the native menu bar.

### Password fields

`Kit.TextField(input).Label("Password").Secure()` sets `TextInput.Secure`. A secure input:
- paints one `TextInput.MaskChar` (U+2022) per grapheme; caret, selection, clicks and IME geometry follow the bullets;
- ignores copy and cut (paste works), moves and deletes by word to the start/end, and selects all on double click, so
  word boundaries stay hidden;
- keeps IME composition (marked text shown masked and underlined; an input method reading text back gets mask
  characters except its own marked text);
- marks its accessibility node `.AriaSecure()`: core exports `IsSecure = true` and `ValueLength` (graphemes), never the
  value; label and placeholder stay. Gpx.Testing redacts by this flag.

`TextInput.Text` still returns the real text to the app. How each backend exports secure fields:
[ACCESSIBILITY.md](ACCESSIBILITY.md).

## Accessibility

Kit components describe themselves with `.Role()` and `.Aria*()` builders; the macOS platform mirrors the tree to
NSAccessibility. Collection is off until an assistive client asks, so it costs nothing by default.

| Component | Nodes and properties | Actions |
|---|---|---|
| Button | Button: label (`.AriaLabel(..)` overrides it for icon buttons), disabled; menu/popover triggers report expanded | Click, Focus |
| Checkbox, Switch | CheckBox / Switch: label, description, toggled, disabled | Click (toggles), Focus |
| RadioGroup | Group (`.AriaLabel`, disabled) > RadioButton (label, description, toggled = checked, position in set, disabled) | Click checks and focuses |
| Slider | Slider (`.AriaLabel`, numeric value, min, max, step, value text from `.ValueText`, orientation, disabled) | Increment, Decrement, Focus |
| ProgressBar | ProgressIndicator (`.AriaLabel`, numeric value, min, max, value text, default the percentage); an indeterminate bar has no value. Not focusable | none |
| Expander | Button (label = title, description, expanded, disabled); while open, a Group labelled with the title holds the content | Click toggles and focuses; Expand, Collapse |
| Splitter | Separator on the handle (WAI-ARIA window splitter): `.AriaLabel` (default "Resize"), value = the first pane's share in percent, min and max = the share each pane's minimum allows, orientation = the handle's line (vertical between side-by-side panes, horizontal when `.Vertical()`), disabled | Increment, Decrement, Focus |
| NumericUpDown | SpinButton (`.AriaLabel`, value = the shown number, numeric value and step, min and max only with `.Range`, disabled) > TextInput (same label, value = the text) + Button "Decrease …" and "Increase …" (disabled at the ends) | Increment, Decrement; Click on the buttons steps |
| Calendar | Group (`.AriaLabel`, default the month) > Heading (the month, polite live region) + Button "Previous month"/"Next month" + Grid (labelled with the month, 7 by 7) > Row > ColumnHeader (day name) and Cell (full date, selected = the value, disabled outside the range, grid row and column). The cursor's cell is the grid's active descendant | Click on a cell chooses it and focuses the grid |
| DatePicker | Button (`.AriaLabel`, default "Date"; value = the formatted date; placeholder; expanded); while open, a Dialog with the same label holds the Calendar | Click opens |
| TextField | TextInput node: label = `.AriaLabel(..)`, else the field label, description = help text or error, disabled, value, placeholder (via `TextInput.AccessibleLabel/AccessibleDescription/AccessibleDisabled`; no wrapper Group). `.Secure()`: the node is `IsSecure` with `ValueLength` only, never the value | Focus on the input |
| TextArea | The multi-line TextInput node, named as for TextField (`.AriaLabel(..)`, else the label; description = help text or error; disabled); its value keeps line breaks | Focus |
| Tabs | TabList (`.AriaLabel`) > Tab (label, selected, position in set, disabled); TabPanel labelled with the selected tab | Click selects |
| DropdownMenu, ContextMenu | Menu (labelled with the trigger or `ContextMenu.AriaLabel`) > MenuItem (label, key shortcut, position in set, toggled for checkable items, disabled). The highlighted item is the focused node (active descendant). The context-menu area is a Group | Click chooses; ShowMenu on the area opens the menu |
| Select | ComboBox (`.AriaLabel`, value = selected option, placeholder, expanded) + List > ListItem (selected, disabled); highlight is the focused node | Click opens / chooses |
| Dialog | Dialog (AlertDialog with `.Alert()`): label = title, description; content and footer are inside it | Escape closes (keyboard) |
| Popover, Tooltip | Popover panel: Dialog labelled with the trigger. Tooltip: Tooltip node with the text while shown | Click on the trigger |
| Toast | Group "Notifications" > per toast a Group (AlertDialog for Destructive): label = title, description; close button "Dismiss notification" | Click dismisses |
| CommandPalette | Dialog "Command palette" > query TextInput (label "Search commands") + List "Commands" > ListItem (label, group as description, key shortcut, selected = highlight). The highlighted command is the focused node while the query field has focus (`.AriaActiveDescendantFor(queryFocusHandle)`) | Click runs |
| DataGrid | Grid (`.AriaLabel`, size = all rows + header row, columns) > Row 0 with ColumnHeader cells, then Row r+1 > Cell (label = text, grid position, selected). Only visible rows have nodes. The cursor cell is the focused node while the grid has focus | Click on a cell moves the cursor there |
| Tree | List (`.AriaLabel`) > ListItem (label, level, expanded on nodes with children, position among siblings, selected); the selected row is the focused node | Click selects, Expand, Collapse |
| ListBox | List (`.AriaLabel`, disabled, multiselectable with `ListBoxSelectionMode.Multiple`) > ListItem (label, selected, position in set); the cursor item is the focused node. Only visible rows have nodes | Click selects (toggles with multiple selection) |

An accessibility press on a Kit control focuses it first, like a click, so dialogs and menus opened that way return
focus to it. Core resolves the palette's active descendant into `AccessibilityTree.Focused`, which the Mac export reads
as the focused element. The macOS export (`MacWindow.Accessibility.cs`) carries roles, labels, descriptions, values,
placeholders, enabled, selected, expanded, focus and the press/focus/increment/decrement actions. Level, position in
set, grid size, key shortcuts and the Expand/Collapse/ShowMenu actions are in the core tree (tested headless) but not
exported to NSAccessibility yet.

Tests: `a11y/*` in Gpx.Kit.Tests, and the KitGallery self-test steps `a11y:kit-roles-and-labels` (expects
`AXTextField label=Name`),
`a11y:grid-visible-cells-only`, `a11y:press-checkbox`, `a11y:dialog`, `a11y:menu` and
`a11y:palette-active-descendant`. They read the window's own NSAccessibility tree in-process
(`MacWindowSimulation.AccessibilityDump`, no VoiceOver or TCC permission); dumps go to
artifacts/selftest/KitGallery*/a11y-dump*.txt.

## RadioGroup

`Kit.RadioGroup(id, value)` shows a few options at once, where a `Select` would hide them. The value is app-owned and null
means nothing is checked:

```csharp
Kit.RadioGroup("density", _density).AriaLabel("Density")
    .Option("compact", "Compact", "More rows on screen.")
    .Option("comfortable", "Comfortable")
    .Option("spacious", "Spacious", disabled: true)
    .OnChange((v, w, _) => { _density = v; w.Refresh(); })
```

`.Horizontal()` lays the radios out in a row; the arrow keys work the same in both layouts. `.Disabled()` disables the
whole group. A radio reports its checked state as `Toggled`, as a checkbox does, so `Expect(...).ToBeChecked()` works on it.

## Slider

`Kit.Slider(id, value)` picks a number from a range by dragging or with the keys. The value is app-owned:

```csharp
Kit.Slider("volume", _volume).Range(0, 100).Step(5).AriaLabel("Volume")
    .ValueText(v => v + " %")
    .OnChange((v, w, _) => { _volume = v; w.Refresh(); })
```

- The slider reports only values inside `Range` and on a `Step` counted from the minimum, and never the same value twice in
  a row. When the range is not a whole number of steps, the largest value is the last step below the maximum, as in an
  HTML range input. `Step(0)` makes it continuous.
- A value from the app outside the range or between steps is shown at the nearest allowed value; NaN shows the minimum.
  `Range` and `Step` throw `ArgumentOutOfRangeException` for NaN, infinite or reversed bounds and negative steps.
- A click on the track moves the thumb there, and the drag keeps following the pointer outside the slider until the
  button is released.
- `.Vertical()` puts the minimum at the bottom; `.RightToLeft()` puts it on the right of a horizontal slider and swaps
  Left and Right. `.TrackLength(..)` sets the length along the axis (default: full width, or 10rem when vertical).

## ProgressBar

`Kit.ProgressBar(id, value)` shows how far some work is (default range 0 to 100, clamped). A null value shows an
indeterminate bar, a segment that sweeps along the track:

```csharp
Kit.ProgressBar("upload", _sent).Range(0, _total).AriaLabel("Uploading report.pdf")
Kit.ProgressBar("sync", null).AriaLabel("Syncing")
```

The sweep repaints without rendering: a canvas draws the segment from `App.Now` and asks for the next frame with
`Window.RefreshPaint()` every 1/60 s, so no view renders and no layout runs while it moves. It stops when the bar is no
longer painted, and with `App.ReduceMotion` the bar stays still. `.RightToLeft()` fills from the right and sweeps right to
left.

## Expander

`Kit.Expander(id, title)` is a section whose header shows and hides its content:

```csharp
Kit.Expander("advanced", "Advanced").Description("Proxy and DNS")
    .Content(() => AdvancedSettings())
```

Kit keeps the open state; `.DefaultOpen()` starts it open. To keep the state yourself, pass `.Open(_open)` and set
`_open` in `.OnOpenChange`. The content builder runs only while the section is open, so a closed section costs one header.
`.Disabled()` stops the header from toggling but leaves open content visible. `.RightToLeft()` puts the chevron on the
right.

## Splitter

`Kit.Splitter(id, first, second)` puts two panes side by side (or stacked with `.Vertical()`) with a handle between
them. Nest a splitter inside a pane for more panes:

```csharp
Kit.Splitter("main", Sidebar(), Kit.Splitter("work", Editor(), Terminal()).Vertical().DefaultSplit(0.7))
    .DefaultSplit(0.25).MinSizes(160, 320).AriaLabel("Resize sidebar")
```

- The split is the first pane's share of the container, 0 to 1. Kit keeps it; `.DefaultSplit` sets where it starts, and
  `.Split(_split)` with `.OnSplitChange` lets you keep it yourself (to save it between runs, for example).
- `.MinSizes(first, second)` are pixels. Layout applies them, so the panes and the handle fill the container exactly
  also while the window shrinks. When the container is smaller than both minimums, the first pane keeps its minimum and
  the second pane is cut off.
- The pane contents are clipped to their pane: wide content does not push the handle.
- A drag moves the handle by the pointer's travel, from wherever it was grabbed. Keys and drags start from the size on
  screen, so after the window shrank the first key already moves the handle.
- Stacked splitters need a definite height: `.Height(...)`, or a parent with one.
- Not done: Enter to collapse a pane and F6 to move between panes (both optional in the WAI-ARIA window splitter pattern).

## NumericUpDown

`Kit.NumericUpDown(id, value)` is a number field with − and + buttons. The value is app-owned, like the slider's:

```csharp
Kit.NumericUpDown("qty", _qty).Range(1, 99).AriaLabel("Quantity")
    .OnChange((v, w, _) => { _qty = v; w.Refresh(); })
```

- Kit keeps a `TextInput` per field, so typing, selection, IME and undo work as in a TextField. Typed text is committed
  by Enter, by leaving the field and before a step or a button click. Text that is not a number goes back to the value.
- Reported values are inside `.Range` (default: any finite number) and rounded to `.Decimals`. Without `.Decimals`, the
  field shows as many decimals as `.Step` and the range bounds have.
- If the handler does not store the value, the field shows the old one again.
- Numbers are formatted and parsed with the current culture. A group separator counts only where the culture groups
  digits ("1.500,25" in de-DE, "1,000" in en-US). If a dot doesn't form a valid group, the field also accepts it as
  a decimal point. In de-DE, "1.5" means one and a half, but "1.500" means fifteen hundred.
- With `.Range` set, Home and End set the minimum and maximum (WAI-ARIA spin button). Without a range they move the caret.
- Pressing a button steps at once; holding it repeats the step after 400 ms, then every 60 ms, until the button is
  released (anywhere), the value reaches the bound, the window deactivates, or the field is disabled or removed.
- Up, Down, Page Up, Page Down, Home, End, Enter and Escape are bound in the "KitNumericUpDown > TextInput" context
  (`NumericUpDownActions.DefaultBindings`); replace them with `NumericUpDownActions.UseBindings`.

## Calendar and DatePicker

`Kit.Calendar(id, value)` is a month grid and `Kit.DatePicker(id, value)` a trigger that opens one in a popover. The
value is an app-owned `DateOnly?`:

```csharp
Kit.DatePicker("due", _due).Range(today, today.AddYears(1)).AriaLabel("Due date")
    .OnChange((d, w, _) => { _due = d; w.Refresh(); })
```

- The shown month is the month of the keyboard cursor. The cursor starts on the value (else on `.Today`, which defaults
  to the local date) and moves to the value whenever the app passes a new one.
- The cursor never leaves `.Range`; days outside it are disabled. Keys at 0001-01-01 or 9999-12-31 stop there.
- Each month gets six week rows, so the calendar keeps its size. Days of the previous and next month stay empty.
- Day and month names, the first day of the week (`.FirstDayOfWeek` overrides it) and the trigger's date format
  (`.Format`, default the long date pattern) come from the current culture, with the Gregorian calendar when that
  culture defaults to another one.
- The trigger is at least 12rem wide and grows to fit the date; `.Width` fixes its width instead.
- Not done: typing a date, disabling single days, and week numbers.

## TextArea

`Kit.TextArea(input)` is a labeled, scrolling box around a multi-line `TextInput`. Create the input once with
`TextInput.NewMultiLine(cx, text, placeholder)`:

```csharp
_notes = TextInput.NewMultiLine(cx, "", "Write a note");

Kit.TextArea(_notes).Label("Notes").Height(Length.Rems(8))
```

- It has the TextField settings `.Label`, `.AriaLabel`, `.Description`, `.Error`, `.Disabled`, `.ReadOnly`, `.MaxLength` and
  `.Width`, the same border, card background and focus ring.
- `.Height(..)` (default 8 rem) or `.Fill()` (the parent column's remaining height) sizes the box. Taller text scrolls,
  and the caret stays in view while typing (`Window.RequestAutoscroll`). `.TrackScroll(handle)` exposes the scroll position.
- `.SoftWrap(false)` turns wrapping off (default on). `.TextSize(..)` overrides the theme's small text size, for an editor
  whose font size is a setting.
- A click anywhere in the box focuses the input.

## ContextMenu

`Kit.ContextMenu(id, content).Items(...)` opens a menu at the mouse on a right click anywhere over `content` (and at the
area's center on the ShowMenu accessibility action). The area is as large as its content. `.Fill()` makes it grow in a flex
column parent and lay its content out as a flex column, so a virtualized list inside it (`Ui.List(state, row).Flex1()`) gets
the space. When the list's [overlay scrollbar](API-GUIDE.md#lists) is visible, its edge strip (10 px idle, 14 px while
hovered) takes presses, so a right click on a visible scrollbar doesn't open the row menu; when auto-hidden and idle, the
full row edge is clickable.

## ListBox

`Kit.ListBox(id, state, items, label)` lists items by key and lets the user pick one or several. Like the tree and the
grid it keeps its state in an app-owned `ListBoxState<TKey>`, and only visible rows become elements:

```csharp
readonly ListBoxState<string> _files = new();

Kit.ListBox("files", _files, _names, n => n).AriaLabel("Files")
    .SelectionMode(ListBoxSelectionMode.Multiple)
    .OnSelectionChange((selected, w, _) => { _count = selected.Count; w.Refresh(); })
    .OnActivate((name, w, _) => Open(name))
```

- Keys must be unique. The list box indexes them once per list: pass a new list after a change instead of editing the
  old one in place, as with `GridRows.From`. A frame then reads only the visible items, so 100,000 items cost about what
  30 do.
- Items that leave the list leave the selection, the cursor and the anchor at the next render. Switching to
  `ListBoxSelectionMode.Single` keeps one selected item (the cursor item if it is selected).
- `state.Selected`, `IsSelected`, `FocusedItem`, `Select`, `SetSelected` and `ClearSelection` read and set the selection
  from code; these do not run `OnSelectionChange` and do not scroll. `state.ScrollToRevealItem(key)` scrolls the least
  distance that shows an item at the next render, so it can name an item that render adds (a note just created).
- `.ItemContent(key => ...)` draws custom rows; `label` stays the accessible name and the typeahead text.
- Multiple selection follows the desktop model (the WAI-ARIA listbox "alternative" keyboard model): a plain arrow or
  click selects one item. Core has no multiselectable flag yet, so assistive technology is not told that several items
  can be selected.

## DataGrid

`Kit.DataGrid(id, state, rows)` builds on `GridSelection<TKey>`, `GridActions` and `Tsv` (`src/Gpx.Components/Grid.cs`)
and on `UniformList`. Only visible rows become elements. Selection is keyed by row identity: pass a new `IGridRows`
after sorting, filtering or reloading and the grid calls `Reconcile`, keeping the same records selected. Copy writes TSV
to the app clipboard (`cx.ClipboardText` in headless tests). Rows span the grid width, so separators reach the right
edge even when the columns are narrower. `DataGridState.Focus(window)` / `.FocusHandle` focus the grid or check it.
When the columns are wider than the grid, horizontal scrolling moves the headings with the rows. Keyboard navigation
reveals the cursor column. Vertical scrolling keeps the headings in place.
`.Fill()` takes the remaining height of a flex-column parent; with `Kit.Tabs(..).Fill()` a grid can fill a tab panel.

## Gallery

`examples/KitGallery` shows every component in light and dark; run it with `./gx run KitGallery`. `GPX_SELFTEST=1`
drives it through real AppKit events (`MacWindowSimulation.Simulate*`) and checks pixels, focus restore, menus, the
palette, grid selection and the theme switch. Evidence: `artifacts/selftest/KitGallery/selftest.json` plus PNGs. Set
`GPX_PASTEBOARD_NAME` to include the copy step (on a private pasteboard). Windows and Linux galleries:
[DEV-LOOP.md](DEV-LOOP.md#run-kitgallery-on-windows).
