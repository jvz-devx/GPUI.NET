# Styling in Gpx

Gpx mirrors the observable behavior of GPUI's `Styled` / `StyleRefinement` API (zed @ 7c643f45:
`crates/gpui/src/style.rs`, `styled.rs`, `gpui_macros/src/styles.rs`, `elements/div.rs`) with typed fluent C#:
Tailwind-flavored method chaining over a Taffy flexbox layout. It is **not CSS**: no selectors, stylesheets or cascade
beyond GPUI's text-style inheritance. Below: what matches upstream, what differs, which parts are .NET additions, and the
gaps (Gpx does not claim full parity).

Code: style model, layout, paint and invalidation in `src/Gpx/Style/**`, state refinements in
`src/Gpx/Interactivity/**`, themes, presets and provenance in `src/Gpx/Styling/**`. Tests: `tests/Gpx.Style.Tests`.
Demo app: `examples/StyleGallery`.

## Using it

```csharp
using Gpx;          // Ui.Div() and the fluent Styled methods
using Gpx.Styling;  // .NET conveniences: Theme, ThemeStyles presets, Refinements, StateStyles.Disabled

Ui.Div().Flex().FlexCol().Gap2().P4().RoundedMd().Bg(theme.Colors.Surface).Border1().BorderColor(theme.Colors.Border)
    .Id("save").Hover(s => s.Bg(theme.Colors.AccentHover)).Active(s => s.Bg(theme.Colors.AccentActive))
    .Child("Save");
```

Naming: snake_case becomes PascalCase and Tailwind suffixes keep their meaning: `p_4` → `P4()`, `rounded_md` →
`RoundedMd()`, `text_color(c)` → `TextColor(c)`, `w_1_2` → `W1_2()`, `size_full` → `SizeFull()`. One spacing unit is
0.25rem (`P4()` = 1rem); suffix `0` = 0px, `Px1` = 1px. Fractions (`1_2`, `1_3`, `2_3`, `1_4`, `3_4`, `Full`) are
relative to the parent and exist for width, height, size, min/max width and min/max height (`MinSize` and `MaxSize` take
only a `Length`). `Auto` exists for margin, width, height and size.

Only the base scale is generated. Upstream's negative helpers (`m_neg_4`), other fractions (`w_1_5`, `pl_1_4`), extra
steps (`p_112`, `border_7`) and inset, min and max `auto` take a `Length` instead: `M(-Length.Rems(1))`,
`W(Length.Fraction(0.2f))`, `P(Length.Rems(28))`, `Border(7)`, `Left(Length.Auto)`. Unary minus flips a `Length`.

## Percentage heights inside centred rows

A percentage height (`HFull()`, `H1_2()`, `MinHFull()`, `H(Length.Fraction(…))`) resolves only against a parent whose
height is definite, as in CSS and current Taffy. A flex item's height is definite when it is set, when its row stretches
it (the default `align-items`), or when it sits in a column of definite height. An item that an `ItemsCenter()`,
`ItemsStart()` or `ItemsEnd()` row does not stretch takes its height from its content, so a percentage height inside it
acts as auto. The same goes for a child with an auto height inside a plain `Ui.Div()` (display block, the default): a
block's child is only as definite as its own height. A percentage height is not auto either, so the item does not
stretch that child.

```csharp
// A 1 px divider between two labels in a centred toolbar row.
Ui.Div().Flex().ItemsCenter().H(Length.Rems(3)).Child(
    Ui.Div().Flex().Gap2()
        .Child("Left")
        .Child(Ui.Div().W(Length.Px(1)).HFull().Bg(theme.Colors.Border))   // before: as tall as the labels; now: 0 tall
        .Child("Right"));
```

The fix is one call: drop `HFull()` and let the inner row stretch the divider (`.W(Length.Px(1)).Bg(theme.Colors.Border)`), or give
the item a height (`.H(Length.Rems(2))`) or `SelfStretch()` so its children have a definite height to resolve against.
Widths are not affected: a percentage width always resolves against the parent's width.

`Ui.ContainerQuery(..)` is the case to watch for without a percentage in sight: it defaults to `SizeFull()`, so inside an
item that a centred row does not stretch it now gets a height of 0. Stretch the item (`.SelfStretch()`), give the item a
height, or give the container query its own `.H(..)`.

## Percentages inside a box that fits its content

A box without a width that fits its content (an absolutely positioned popover, or an item that a centred or start-aligned
column does not stretch) first works out its width with its children's percentage widths counted as auto and their
percentage paddings and margins as zero. Those percentages then resolve against that width, as in CSS. So
`WFull()` on a child there makes it as wide as the box's widest other content, and `W(Length.Fraction(0.5f))` makes it
half of that; neither widens the box.

## Aspect ratio in a flex column

`AspectRatio(2)` means twice as wide as tall. The ratio applies to the border box, after sizing the known
dimension. For example, `H(60).MaxH(40).AspectRatio(2)` gives an empty, start-aligned item a width of 80 px.
Content can raise the automatic minimum. Set `MinW0()` to let a long word overflow the ratio width.

An auto-width column measures its items before they grow or shrink vertically. An empty `FlexGrow().AspectSquare()`
with no specified size adds nothing to that width. With `ItemsStart()` it can still grow into a square wider
than the column. With the default stretch alignment it takes the column's width instead.

In a start-aligned row, a 100 px wide square column gives a 50% child 50 px of height. Add an 80 px
sibling and the column grows to 130 px, but the first child stays 50 px tall. Use `MinH0()` or
`OverflowYHidden()` on the column to keep the square and let its children shrink or overflow.

## Absolute positioning between two vertical insets

With both `Top(...)` and `Bottom(...)`, an auto-height absolute child normally fills the space between them.
Add `SelfCenter()` or `SelfEnd()` to keep its content height and place its margin box in the middle or at the bottom.
This alignment stays vertical even in a column or under `FlexWrapReverse()`. Auto margins take precedence.

## Columns without a height grow with their content

A `FlexCol()` without a definite height is as tall as its content, as in CSS and Taffy, even where less height is available:
in a centred or top-aligned row, as an absolutely positioned popover, or as the window's root. Its items keep their own
heights and overflow that space; they do not shrink to fit it, and a wrapping column stays on one line. A column that its
row stretches (the default `align-items`), that sits in a column of definite height, or that has `.H(..)`, `SizeFull()` or
`.MaxH(..)` is bounded as before, and its items shrink to fit.

With `FlexWrap()`, a column can form several lines. Each line uses the same height, but a wide item can
make its own line wider than the container. Text on that line can then gain width without losing the
height it needed when measured at the narrower width.

```csharp
// A panel that should scroll when it is taller than the window: bound the column, then let the list take the rest.
Ui.Div().Flex().FlexCol().SizeFull().Child(header).Child(Ui.Div().Flex1().MinH0().OverflowYScroll().Child(list));
```

Without `SizeFull()` (or `.H(..)` or `.MaxH(..)`) that column grows to the list's height and nothing scrolls.

## Checking layout against Chromium

The Core suite compares every box in the saved hand-written, flex and grid cases. To test fresh trees without
rewriting those fixtures, run `node tests/Gpx.Core.Tests/LayoutConformance/generate.mjs --seed 12122026` with
Chromium on PATH. Set `GPX_LAYOUT_HOLDOUT` to the directory printed on the last line, then run
`dotnet run --file scripts/gx.cs -- test --suite Gpx.Core.Tests --filter "layout conformance"`.
This adds 400 flex and 300 grid trees to the normal checks. Use a different positive seed for another sample.
Set `GPX_LAYOUT_CONFORMANCE_REPORT=1` for the first differing node and largest error in each tree.

## Parity matrix

**Kind**: *exact* = same name (PascalCase) and values as upstream; *exact+* = plus a typed .NET overload; *.NET* = not
in upstream (labelled in XML docs). **Status**: PASS = covered by a passing test in `tests/Gpx.Style.Tests`; GAP = a test
runs as a known gap; MISSING = not in Gpx yet. Test names are `group/name` from `Gpx.Style.Tests --list`.

| Area | Upstream API | Gpx API | Kind | Test | Status |
|---|---|---|---|---|---|
| Sizing | `w_*`, `h_*`, `size_*` (scale, px, rems, fractions, full, auto) | `W4()`, `H(Length)`, `W1_2()`, `SizeFull()`, `WAuto()`… | exact | surface/box/border/corner helpers (generated table); layout/sizing: px, rems, fractions…; layout/sizing: nested fractions and size_full | PASS |
| Sizing | `min_w_*`, `max_w_*`, `min_h_*`, `max_h_*`, `min_size_*`, `max_size_*` | `MinW4()`, `MaxW(Length)`, `MaxWFull()`, `MinSize(Length)`, `MaxSize(Length)`… | exact (`min_size_*`/`max_size_*` scale helpers are `MinSize(Length)`/`MaxSize(Length)`) | layout/sizing: min/max clamp | PASS |
| Sizing | `aspect_ratio`, `aspect_square` | `AspectRatio(f)`, `AspectSquare()` | exact | layout/sizing: aspect ratio… | PASS |
| Sizing | rem-relative lengths follow `window.rem_size` | `Length.Rems`, `Window.RemSize` | exact | layout/sizing: rem size change…; text/rem-based text size… | PASS |
| Flex | `flex`, `flex_row/col`, `*_reverse`, `flex_wrap`, `flex_wrap_reverse`, `flex_nowrap` | same names | exact | layout/flex: row_reverse…; layout/flex: wrap…; layout/flex: wrap_reverse… | PASS |
| Flex | `flex_1`, `flex_auto`, `flex_initial`, `flex_none`, `flex_grow`, `flex_shrink`, `flex_shrink_0`, `flex_basis` | same names (+`FlexGrow1`, `FlexShrink1` with upstream defaults) | exact | surface/flex shorthands; layout/flex: basis + grow…; flex_1…; flex_none… | PASS |
| Alignment | `items_*`, `justify_*`, `content_*`, `self_*` | same names | exact | surface/alignment helpers; layout/flex col + items_center; layout/flex: align_self… | PASS |
| Alignment | `items_start/end` and `content_start/end` → FlexStart/FlexEnd (flex-relative), `justify_start/end`, `self_start/end` → Start/End, `self_flex_start/end` | same names | exact | surface/alignment helpers (+ B's `align/*` reverse-direction tests in Gpx.Core.Tests) | PASS |
| Grid | `grid`, `grid_cols(_min/max_content)`, `grid_rows*`, `col_start/end(_auto)`, `col_span(_full)`, `row_*` | same names | exact | grid/* (8 hand-computed cases: tracks + gap, spans, lines, minmax(0,1fr), implicit auto column stretch) | PASS |
| Grid | track lists (CSS `grid-template-columns/rows`; GPUI has only `repeat(n, minmax(x, 1fr))`) | `GridCols("Auto, *")`, `GridCols("200, *")`, `GridRows("Auto, *, Auto")`, CSS lists (`"200px 1fr"`, `"minmax(100px, 2fr) auto"`, `repeat()`), or `GridCols(GridTrack.Px(200), GridTrack.Fr())`; `GridTemplate.Parse`/`Of` | Gpx extension | grid/regress/track lists…; grid-template/*; layout conformance hand cases `tracks …` (Chromium) | PASS (no fit-content(), named lines or subgrid) |
| Gaps | `gap_*`, `gap_x_*`, `gap_y_*` incl. fractions | `Gap2()`, `GapX(Length.Fraction(0.25f))`… | exact | layout/gap: fixed and fractional; layout/flex: wrap with gap_x/gap_y | PASS |
| Flex wrap | stretched items fill their **line** (not the container) in multi-line containers | same API | exact | layout/flex: wrap: text chips size to their text… | PASS |
| Padding | `p_*`, `px_*`, `py_*`, `pt/pr/pb/pl_*`, fractions, percentages | `P4()`, `Pl(Length.Fraction(0.25f))`, `P(Length)`… | exact | layout/padding: spacing scale, per side, and % of the containing block width | PASS |
| Margins | `m_*` incl. `_neg_` variants and `auto` | `M4()`, `M(-Length.Rems(1))`, `MxAuto()`… | exact | layout/margin: fixed, negative, percentage; layout/margin: auto… | PASS (negative values are `Length` arguments, not `Neg` helpers) |
| Position | `relative`, `absolute`, `top/right/bottom/left/inset_*` incl. negative, auto, fractions | `Absolute()`, `Top4()`, `Left(-Length.Rems(0.5f))`, `Left(Length.Auto)`… | exact | layout/absolute: insets resolve against the padding box; …border…; …does not take part in flex flow | PASS |
| Position | insets on `relative` elements shift after layout | same API | exact | layout/relative: insets shift the element… | PASS |
| Display | `block`, `flex`, `hidden` (display none), `visible`, `invisible` | same names | exact | layout/display none takes no space; invisible keeps its space; scene/visibility hidden… | PASS |
| Overflow | `overflow_hidden`, `overflow_x/y_hidden`; scroll via `overflow_*_scroll` (+ `.TrackScroll`) | same names | exact | scene/overflow hidden clips…; scene/nested clipping…; layout/flex: overflow_hidden lets an item shrink… | PASS |
| Overflow | clip rect inset by visible border widths (`Style::overflow_mask`) | same API | exact | scene/overflow mask is inset by visible border widths | PASS |
| Overflow | scrollbar painting and input | `ScrollbarHidden()` | .NET | scene/nested clipping (uses it); input `scrollbar/*` | PASS (Gpx paints an overlay thumb following `App.ScrollbarSettings`: auto-hide leaves no hit strip while idle and reveals on scroll for 1.2 s; visible bars use a 10 px idle strip widening to 14 px on hover/drag; track click follows Page vs JumpToClick with Alt/Option inverting; focused scroll containers handle PageUp/PageDown/Home/End; no strip without overflow) |
| Overflow | `scrollbar_width` (gutter only on scrolling axes) | `ScrollbarWidth(Length)` | exact | layout/scrollbar_width reserves a gutter only on scrolling axes | PASS |
| Borders | `border_*` widths (0,1,2,3,4,5,6,7,8,9–12,16,20,24,32,px) per side/axis, `border_color`, `border_dashed` | `Border2()`, `BorderT4()`, `BorderX(16)`, `BorderDashed()`… (0,1,2,4,8 generated; other widths via `Border*(Length)`) | exact | surface/table; scene/border: per side widths, dashed style…; pixels/metal: dashed border has gaps | PASS |
| Radii | `rounded_*` scale (xs 0.125rem … full) and per side/corner | `RoundedMd()`, `RoundedTlLg()`, `Rounded(Length)` | exact | surface/table; surface/rounded_xs / rounded_sm…; scene/corner radii… | PASS |
| Shadows | `shadow_2xs`, `shadow_xs`, `shadow_sm` (two layers), `shadow_md/lg/xl/2xl`, `shadow_none`, `shadow(Vec<BoxShadow>)` | same names | exact | surface/shadow presets…; surface/shadow_sm matches upstream; scene/shadow presets emit one primitive per layer | PASS |
| Shadows | inset shadows (`BoxShadow { inset: true }`) | `new BoxShadow(..) { Inset = true }`, `.AsInset()` | exact (own `InsetShadow` primitive) | style-model/inset shadow: painted after the background…; …hole radii never go below 0…; headless raster: inset shadow…; style-model-gpu/* (Metal + wgpu) | PASS |
| Backgrounds | `bg(color)`, `linear_gradient(angle, from, to)`, `linear_color_stop` | `Bg(Rgba/Background)` (`Hsla` converts to `Rgba`), `Backgrounds.LinearGradient`, `Backgrounds.LinearColorStop` | exact | scene/linear gradient background; pixels/{metal,wgpu}: linear gradient 90°…; …180° | PASS |
| Backgrounds | `pattern_slash`, `checkerboard`, gradient color space (Oklab) | `Backgrounds.PatternSlash`, `Backgrounds.Checkerboard`, `.WithColorSpace(ColorSpace.Oklab)` | exact | style-model/pattern and color-space constructors…; headless raster: checkerboard…, slash pattern…, Oklab gradient…; style-model-gpu/* (Metal + wgpu) | PASS |
| Opacity | `opacity(f)` multiplies through descendants | `Opacity(f)` | exact | scene/opacity multiplies…; pixels/metal: opacity 0.5 blends… | PASS |
| Paint order | drop shadows → background → children → border | — | exact | scene/shadow, background, children, border in paint order | PASS |
| Cursor | `cursor_default/pointer/text/move/not_allowed/no_drop/grab/grabbing/ew_resize/ns_resize`, `cursor(style)` | same names | exact | surface/color/border/background/opacity/cursor helpers | PASS |
| Cursor | `cursor_crosshair/context_menu/vertical_text/alias/copy/nesw/nwse/col/row/n/e/s/w_resize` | — | — | — | MISSING (13 enum members) |
| Typography | `font_family`, `font(Font)`, `text_*` sizes (xs…3xl), `text_size`, `font_weight`, `italic`, `not_italic`, `line_height`, `text_color` | same names | exact | surface/text size scale…; surface/text helpers…; text/line height… | PASS (`font` sets family/weight/style/features/fallbacks) |
| Typography | `font_features(FontFeatures)`, `font_fallbacks(FontFallbacks)`, `Font { features, fallbacks }` | `FontFeatures(..)`, `FontFallbacks(..)`, `Font.Features/Fallbacks` | model exact; rendering per platform | style-model-fonts/FontFeatures: canonical order…; …Font identity includes features and fallbacks…; …features and fallbacks inherit…; headless fallback simulation… | PARTIAL: modelled, inherited and part of the font identity on every platform. Applied by CoreText on macOS (Render text-features/liga=0 turns the ffi ligature off, text-features/fallbacks…). Windows uses IDWriteTypography and IDWriteFontFallback; the tests had not run on Windows. **Linux: features are modelled but not applied** (no HarfBuzz feature pass). Headless simulates fallbacks only. |
| Typography | `underline`, `line_through`, `text_decoration_*` (color, solid, wavy, 0/1/2/4/8, none) | same names | exact | surface/text decoration helpers…; text/underline inherits…; text/decoration helpers…; text/line_through… | PASS |
| Typography | `whitespace_normal/nowrap`, `text_ellipsis`, `truncate`, `text_overflow`, `text_align`, `text_left/center/right` | same names | exact | text/whitespace_nowrap…; text/truncate…; text/text_center / text_right… | PASS |
| Typography | `line_clamp(n)` (also hides overflow on both axes) | `LineClamp(n)` | exact | text/line_clamp(2) limits…; surface/text: line_clamp clips both axes | PASS |
| Typography | `text_ellipsis_start/middle` (`TextOverflow::TruncateStart/Middle`) | `TextEllipsisStart()`, `TextEllipsisMiddle()` | exact | surface/text_ellipsis_start / middle… (+ `truncate/*` geometry tests) | PASS |
| Inheritance | text style inherits through nested elements; nearer refinements override only the fields they set | — | exact | text/color and size inherit…; text/a nearer refinement overrides… | PASS |
| Refinement | `StyleRefinement` merge: set fields win, unset fall through | `StyleRefinement.Refine` | exact | surface/refinement merge…; state/refinements merge per field… | PASS |
| States | `hover`, `active`, `focus`, `in_focus`, `focus_visible`, `group`, `group_hover`, `group_active` | same names | exact | state/hover applies…; state/active…; state/precedence…; state/in_focus…; state/group_hover…; state/group_active… | PASS |
| States | hover text style reaches child text in the same frame | same API | exact | state/state text style cascades… | PASS |
| States | disabled | `.Disabled(bool, style?)` (`Gpx.Styling.StateStyles`) | .NET | state/Disabled (.NET convenience)… | PASS (upstream has no disabled refinement) |
| Debug | `debug`, `debug_below` (red 1px outlines, debug builds only) | `Debug()`, `DebugBelow()` | exact | scene/debug / debug_below… | PASS |
| Themes | (none upstream) | `Theme`, `ThemeColors/Spacing/Radii/Typography`, `App.Theme()/SetTheme/ToggleTheme/ObserveTheme` | .NET | theme/* | PASS |
| Presets | (none upstream; Zed's ui crate builds its own) | `Refinements.Apply/Compose/Then/Build`, `ThemeStyles.Card/ButtonPrimary/FocusRing/…` | .NET | surface/presets…; theme/theme presets resolve… | PASS |
| Invalidation | notify → render+layout+paint; scroll offset / `RefreshPaint` → paint-only frame | `Window.Diagnostics` | exact (paint-only frames are a .NET extension) | invalidation/* | PASS |
| Invalidation | notify during render, prepaint or paint of an entity the drawing window displayed on its last frame, when no other window displayed it: the entity is invalidated for the next frame, but no frame is scheduled and no observer runs, including an observer that would update another window. So a model synced inside Render or paint keeps its old value in views drawn before the sync and in cached views until something else asks for a frame | — | exact. Upstream (gpui 72729192, the rev Zed 9d874209 pins): `App::notify` (app.rs:3444-3478) calls only the invalidators of windows that tracked the entity on their last frame (reads and updates both track it, entity_map.rs:287, 296); `WindowInvalidator::invalidate_view` (window.rs:177-202) records the id and returns false, with no Notify effect and no dirty flag, while `draw_phase != None`; observers run only from that effect (app.rs:2526). Render and layout run under `DrawPhase::Prepaint` (window.rs:4456), paint under `Paint` (window.rs:4531) and the focus listeners under `Focus` (window.rs:4290). Differences: a notify of an entity first read this frame or also shown in another window takes the normal path and draws one more frame (GPUI runs those observers too but skips that frame); a notify from a focus listener fired at the end of the frame takes the normal path (GPUI runs focus listeners inside the draw and skips both); the next frame renders a cached view that read the entity again, while GPUI's `mark_view_dirty` (window.rs:2860-2871) marks view ids only, so its cached readers of a model stay stale | notify/during-draw…; notify/outside-draw…; hazards/GPX2002… | PASS |
| Invalidation | color-only re-render reuses the previous layout (`Diagnostics.LayoutReuses`) | — | .NET (Gpx extension; upstream always re-lays out) | invalidation/theme switch with unchanged sizes reuses layout | PASS |
| HiDPI | scene in device pixels | — | exact | scene/HiDPI… | PASS |
| Pixels | the same scenes on both GPU backends | — | — | pixels/metal: … and pixels/wgpu: … (7 each, offscreen) | PASS |
| Dev tools | token provenance: which theme token / preset / state layer produced each resolved value | `StyleProvenance.Explain/Of/Named` (`Gpx.Styling`) | .NET (dev-only, off by default) | provenance/* (8, incl. end to end on `InspectorNode.Interactivity`) | PASS (used by the DevTools inspector) |

### Generated surface

`python3 tools/stylegen/generate.py` (from the repository root) regenerates `src/Gpx/Style/Styled.cs` (the fluent
setters) and `src/Gpx/Style/StyleFields.g.cs` (the `Style` auto-properties, the `StyleRefinement` and
`TextStyleRefinement` properties with presence masks and per-field bit tests, and the provenance field table). It needs only
the Python standard library, no network or upstream checkout.

Edit the inputs in `tools/stylegen/`, not the C#. `families.tsv` maps method prefixes to style fields;
`base-values.tsv` lists each scale's suffixes, C# values and descriptions in emission order; in `Styled.cs.tmpl`,
`@expand` applies a scale to named prefixes. Setters that are not one value of a scale are hand-written in
`src/Gpx/Style/StyledExtensions.cs`, the other part of the partial class, which the generator does not touch. `style-fields.tsv` and
`text-fields.tsv` list each field once with its type, flags (`layout`, `ref` for a reference type, `noprovenance` to
skip the provenance table, as `Debug` and `DebugBelow` do; `rare` for a style or text field most elements leave unset, which the
refinement keeps in a lazily created object so a refinement without such fields stays small) and doc; style rows add the default and an optional
`refinement_doc`. A row adds the `Style` auto-property, its refinement property and presence bit. `Style` has no public
fields, so code cannot take a `ref` to a style value.

Every setter, generated or hand-written, takes its `<typeparam>`, `e` and `<returns>` docs from
`src/Gpx/Style/StyledExtensions.docs.xml` through `<include file='StyledExtensions.docs.xml' path='docs/setter/*'/>`
and documents its own value parameters inline. The test `doc coverage/every fluent style setter documents its type
parameters, parameters and return value` in Gpx.Testing.Tests fails for a setter that skips either.

`python3 tools/stylegen/test_generate.py` regenerates twice in a temp directory and compares both outputs with the
checked-in bytes. Separately, `tests/Gpx.Style.Tests/SurfaceTable.cs` pairs 1009 typed box, border and corner setters
with independent scales and field sets from upstream (`gpui_macros/src/styles.rs` at `7c643f45`).
The test rejects missing or duplicate calls. The production generator does not supply the expected values.

## State precedence (mirrors div.rs compute_style)

`base < in_focus < focus < focus_visible < group_hover < hover < group_drag_over < drag_over < group_active < active`,
applied field by field. Rules checked by `state/*`:
- Keyboard input makes nothing hovered until the next mouse move (upstream `HitboxId::is_hovered`), so hover and
  focus_visible never apply together.
- `in_focus` means "inside the focused element, or focused itself" and needs the element's own tracked focus handle.
  There is no "focus-within" style for ancestors.
- `active` and `group_active` need an element id. `.Disabled(true)` (.NET) removes hover/active refinements and applies
  its look to the base; it keeps listeners.

## Themes and refinements (.NET conveniences)

GPUI has no built-in theme (Zed defines its own). Gpx ships a small typed one shared by apps and Gpx.Kit:
`Theme(Name, Appearance, Colors, Spacing, Radii, Typography)` records with `Theme.Light` and `Theme.Dark`. It is an
`App` global: `cx.Theme()` reads it, `cx.SetTheme(t)` stores it and refreshes every window (no-op if equal), plus
`cx.ToggleTheme()` and `cx.ObserveTheme((theme, app) => …)`. Derive variants with `with`:
`Theme.Light with { Colors = Theme.Light.Colors with { Accent = … } }`. A color-only switch keeps every bound
(`theme/switching light → dark changes paint only`) and reuses the previous layout, a Gpx extension
(`invalidation/theme switch with unchanged sizes reuses layout`). Presets are `Func<StyleRefinement, StyleRefinement>`:
`el.Apply(theme.Card())`, `Refinements.Compose(a, b)` or `a.Then(b)`, `.Build()` to inspect, and in state refinements
`.Hover(theme.CardHover())`.

## Token provenance (dev-only .NET convenience)

`StyleProvenance` tells an inspector where a value came from. Enable it with `StyleProvenance.Enabled = true` or
`GPX_STYLE_PROVENANCE=1` before rendering; while off, presets are returned unwrapped (no per-frame cost). Release builds
can trim it with the `Gpx.Styling.StyleProvenance.IsSupported` feature switch.

```csharp
var rows = StyleProvenance.Explain(node.LayoutStyle!, node.Interactivity, cx.Theme()); // node: an InspectorNode
// Background = #27272A  layer=Hover  source=ThemeStyles.CardHover  tokens=[Colors.SurfaceRaised]
// PaddingLeft = 1rem    layer=Base   source=ThemeStyles.Card       tokens=[Spacing.Md]
```

Name your own presets with `StyleProvenance.Named("MyApp.Toolbar", s => …, theme)`. Without a recorded preset, tokens
are matched by value within the field's group (colors for color fields, Spacing for box lengths, Radii for corners,
Typography for text).

## StyleGallery (examples/StyleGallery)

A Mac app: layout playground (⌘D direction, ⌘J justify), typography, borders/radii/shadows/gradients, state styles
(hover, press, disabled, focus-visible via Tab, group hover) and a light/dark switch on ⌘T. `GPX_SELFTEST=1` drives it
with synthesized AppKit events and checks the presented frame's pixels (17 steps; evidence JSON + PNGs in
artifacts/selftest/). After building examples/StyleGallery, run
`scripts/locked.sh sh -c 'GPX_RENDERER=metal GPX_SELFTEST=1 GPX_NO_ACTIVATE=1 artifacts/bin/StyleGallery/debug_osx-arm64/StyleGallery'`
(`GPX_RENDERER=wgpu` for wgpu).

## Test formats

- Geometry: hand-computed bounds (`layout/*`), never read back from the engine to build the expectation.
- Scene snapshot (`Snapshot.Text`): one line per primitive in paint order, device px:
  `quad [x,y wxh] r=tl/tr/br/bl bg=#RRGGBBAA|grad(angle,#from@p,#to@p) b=t/r/b/l #color dashed clip=[x,y wxh]`,
  `shadow [..] blur=… r=… #color`, `underline [..] t=… wavy #color`, `glyph …`; `clip` is omitted when it covers the viewport.
- Pixels: the headless software raster (approximate), and on the real GPU the Metal `OffscreenRenderer`
  (`pixels/metal: …`) and the wgpu offscreen renderer (`pixels/wgpu: …`). The StyleGallery self-test checks the
  presented window frame on both.
- Known gaps run every time and print `SKIP KNOWN GAP (issue): <current failure>`; once fixed they pass without an edit.
  `GPX_STYLE_STRICT=1` reports them as failures.

Run: `scripts/locked.sh sh -c '.tools/dotnet-sdk-11.0.100/dotnet build tests/Gpx.Style.Tests -m:4 -nodeReuse:false -v:q; artifacts/bin/Gpx.Style.Tests/debug_osx-arm64/Gpx.Style.Tests [--filter text] [--list]'`
