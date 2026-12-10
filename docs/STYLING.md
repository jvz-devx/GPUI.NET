# Styling in Gpx

Gpx mirrors the observable behavior of GPUI's `Styled` / `StyleRefinement` API (zed @ 7c643f45: `crates/gpui/src/style.rs`,
`styled.rs`, `gpui_macros/src/styles.rs`, `elements/div.rs`) with typed fluent C#. GPUI styling is Tailwind-flavored method
chaining over a Taffy flexbox layout; it is **not CSS**, and neither is Gpx: no selectors, no cascade beyond the text-style
inheritance GPUI has, no stylesheets. This page lists what matches upstream, what differs, and which parts are .NET conveniences
that upstream does not have. It does not claim full GPUI parity; the gaps are listed below with their issue files.

Owners: B (style model, layout, paint, invalidation: `src/Gpx/Style/**`), C (state refinements, `src/Gpx/Interactivity/**`),
S (this page, `src/Gpx/Styling/**`, `tests/Gpx.Style.Tests`, `examples/StyleGallery`).

## Using it

```csharp
using Gpx;          // Ui.Div() and the fluent Styled methods
using Gpx.Styling;  // .NET conveniences: Theme, ThemeStyles presets, Refinements, StateStyles.Disabled

Ui.Div().Flex().FlexCol().Gap2().P4().RoundedMd().Bg(theme.Colors.Surface).Border1().BorderColor(theme.Colors.Border)
    .Id("save").Hover(s => s.Bg(theme.Colors.AccentHover)).Active(s => s.Bg(theme.Colors.AccentActive))
    .Child("Save");
```

Naming: upstream snake_case becomes PascalCase, and Tailwind suffixes keep their meaning: `p_4` → `P4()`, `rounded_md` →
`RoundedMd()`, `text_color(c)` → `TextColor(c)`, `w_1_2` → `W1_2()`, `size_full` → `SizeFull()`.
Spacing scale: one unit = 0.25rem (`P4()` = 1rem); suffix `0` = 0px, `Px1` = 1px. Fractions (`1_2`, `1_3`, `2_3`, `1_4`,
`3_4`, `Full`) are relative to the parent and exist for width, height, size, min width, min height, max width and max height
(`MinSize` and `MaxSize` take only a `Length`). `Auto` exists for margin, width,
height and size.

Gpx generates the base scale only. Upstream's negative helpers (`m_neg_4`), other fractions (`w_1_5`, `pl_1_4`), extra steps
(`p_112`, `border_7`) and inset, min and max `auto` take a `Length` argument instead: `M(-Length.Rems(1))`,
`W(Length.Fraction(0.2f))`, `P(Length.Rems(28))`, `Border(7)`, `Left(Length.Auto)`. Unary minus on `Length` flips the sign.

## Parity matrix

Legend. **Kind**: *exact* = same API name (PascalCase) and values as upstream; *exact+* = same plus a typed .NET overload;
*.NET* = convenience upstream does not have (labelled in XML docs). **Status**: PASS = covered by a passing test in
`tests/Gpx.Style.Tests`; GAP = test exists and runs as a known gap (see issue); MISSING = upstream API not available in Gpx yet.
Test names are `group/name` from `Gpx.Style.Tests --list`.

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
| Gaps | `gap_*`, `gap_x_*`, `gap_y_*` incl. fractions | `Gap2()`, `GapX(Length.Fraction(0.25f))`… | exact | layout/gap: fixed and fractional; layout/flex: wrap with gap_x/gap_y | PASS |
| Flex wrap | stretched items fill their **line** (not the container) in multi-line containers | same API | exact | layout/flex: wrap: text chips size to their text… | PASS |
| Padding | `p_*`, `px_*`, `py_*`, `pt/pr/pb/pl_*`, fractions, percentages | `P4()`, `Pl(Length.Fraction(0.25f))`, `P(Length)`… | exact | layout/padding: spacing scale, per side, and % of the containing block width | PASS |
| Margins | `m_*` incl. `_neg_` variants and `auto` | `M4()`, `M(-Length.Rems(1))`, `MxAuto()`… | exact | layout/margin: fixed, negative, percentage; layout/margin: auto… | PASS (negative values are `Length` arguments, not `Neg` helpers) |
| Position | `relative`, `absolute`, `top/right/bottom/left/inset_*` incl. negative, auto, fractions | `Absolute()`, `Top4()`, `Left(-Length.Rems(0.5f))`, `Left(Length.Auto)`… | exact | layout/absolute: insets resolve against the padding box; …border…; …does not take part in flex flow | PASS |
| Position | insets on `relative` elements shift after layout | same API | exact | layout/relative: insets shift the element… | PASS |
| Display | `block`, `flex`, `hidden` (display none), `visible`, `invisible` | same names | exact | layout/display none takes no space; invisible keeps its space; scene/visibility hidden… | PASS |
| Overflow | `overflow_hidden`, `overflow_x/y_hidden`; scroll via `overflow_*_scroll` (+ `.TrackScroll`) | same names | exact | scene/overflow hidden clips…; scene/nested clipping…; layout/flex: overflow_hidden lets an item shrink… | PASS |
| Overflow | clip rect inset by visible border widths (`Style::overflow_mask`) | same API | exact | scene/overflow mask is inset by visible border widths | PASS |
| Overflow | scrollbar painting | `ScrollbarHidden()` | .NET | scene/nested clipping (uses it) | PASS (Gpx paints an overlay thumb; upstream div paints none) |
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
| Cursor | `cursor_crosshair/context_menu/vertical_text/alias/copy/nesw/nwse/col/row/n/e/s/w_resize` | — | — | — | MISSING (S-lead-cursor-styles.md: 13 enum members) |
| Typography | `font_family`, `font(Font)`, `text_*` sizes (xs…3xl), `text_size`, `font_weight`, `italic`, `not_italic`, `line_height`, `text_color` | same names | exact | surface/text size scale…; surface/text helpers…; text/line height… | PASS (`font` sets family/weight/style/features/fallbacks) |
| Typography | `font_features(FontFeatures)`, `font_fallbacks(FontFallbacks)`, `Font { features, fallbacks }` | `FontFeatures(..)`, `FontFallbacks(..)`, `Font.Features/Fallbacks` | model exact; rendering per platform | style-model-fonts/FontFeatures: canonical order…; …Font identity includes features and fallbacks…; …features and fallbacks inherit…; headless fallback simulation… | PARTIAL: modelled, inherited and part of the font identity on every platform. Applied by CoreText on macOS (Render text-features/liga=0 turns the ffi ligature off, text-features/fallbacks…). Windows uses IDWriteTypography and IDWriteFontFallback; the tests had not run on Windows. **Linux: features are modelled but not applied** (no HarfBuzz feature pass). Headless simulates fallbacks only. |
| Typography | `underline`, `line_through`, `text_decoration_*` (color, solid, wavy, 0/1/2/4/8, none) | same names | exact | surface/text decoration helpers…; text/underline inherits…; text/decoration helpers…; text/line_through… | PASS |
| Typography | `whitespace_normal/nowrap`, `text_ellipsis`, `truncate`, `text_overflow`, `text_align`, `text_left/center/right` | same names | exact | text/whitespace_nowrap…; text/truncate…; text/text_center / text_right… | PASS |
| Typography | `line_clamp(n)` (also hides overflow on both axes) | `LineClamp(n)` | exact | text/line_clamp(2) limits…; surface/text: line_clamp clips both axes | PASS |
| Typography | `text_ellipsis_start/middle` (`TextOverflow::TruncateStart/Middle`) | `TextEllipsisStart()`, `TextEllipsisMiddle()` | exact | surface/text_ellipsis_start / middle… (+ B's `truncate/*` geometry tests) | PASS |
| Inheritance | text style inherits through nested elements; nearer refinements override only the fields they set | — | exact | text/color and size inherit…; text/a nearer refinement overrides… | PASS |
| Refinement | `StyleRefinement` merge: set fields win, unset fall through | `StyleRefinement.Refine` | exact | surface/refinement merge…; state/refinements merge per field… | PASS |
| States | `hover`, `active`, `focus`, `in_focus`, `focus_visible`, `group`, `group_hover`, `group_active` (C) | same names | exact | state/hover applies…; state/active…; state/precedence…; state/in_focus…; state/group_hover…; state/group_active… | PASS |
| States | hover text style reaches child text in the same frame | same API | exact | state/state text style cascades… | PASS |
| States | disabled | `.Disabled(bool, style?)` (`Gpx.Styling.StateStyles`) | .NET | state/Disabled (.NET convenience)… | PASS (upstream has no disabled refinement) |
| Debug | `debug`, `debug_below` (red 1px outlines, debug builds only) | `Debug()`, `DebugBelow()` | exact | scene/debug / debug_below… | PASS |
| Themes | (none upstream) | `Theme`, `ThemeColors/Spacing/Radii/Typography`, `App.Theme()/SetTheme/ToggleTheme/ObserveTheme` | .NET | theme/* | PASS |
| Presets | (none upstream; Zed's ui crate builds its own) | `Refinements.Apply/Compose/Then/Build`, `ThemeStyles.Card/ButtonPrimary/FocusRing/…` | .NET | surface/presets…; theme/theme presets resolve… | PASS |
| Invalidation | notify → render+layout+paint; scroll offset / `RefreshPaint` → paint-only frame | B's `Window.Diagnostics` | exact (paint-only frames are B's .NET extension) | invalidation/* | PASS |
| Invalidation | color-only re-render reuses the previous layout (`Diagnostics.LayoutReuses`) | — | .NET (B's extension; upstream always re-lays out) | invalidation/theme switch with unchanged sizes reuses layout | PASS |
| HiDPI | scene in device pixels | — | exact | scene/HiDPI… | PASS |
| Pixels | the same scenes on both GPU backends | — | — | pixels/metal: … and pixels/wgpu: … (7 each, offscreen) | PASS |
| DX10 | token provenance: which theme token / preset / state layer produced each resolved value | `StyleProvenance.Explain/Of/Named` (`Gpx.Styling`) | .NET (dev-only, off by default) | provenance/* (8, incl. end to end on B's InspectorNode.Interactivity) | PASS (used by E's DevTools inspector) |

### Generated surface
From the repository root, run `python3 tools/stylegen/generate.py` to regenerate both generated files:
`src/Gpx/Style/Styled.cs` (the fluent setters) and `src/Gpx/Style/StyleFields.g.cs` (the `Style` auto-properties, the `StyleRefinement`
and `TextStyleRefinement` properties with their presence masks and per-field loops, and the provenance field table). It uses
the Python standard library and needs no network or upstream checkout.

Edit the inputs in `tools/stylegen/`, not the generated C#. `families.tsv` maps method prefixes to style fields.
`base-values.tsv` lists each scale's method suffixes, C# values and descriptions in emission order. In `Styled.cs.tmpl`,
`@expand` applies a scale to the named prefixes. Methods outside a scale are written directly in the template.
`style-fields.tsv` and `text-fields.tsv` list each style and text field once, in order, with its type, flags (`layout`, `ref` for a
reference type,
`noprovenance`) and doc comment. `noprovenance` leaves a field out of the style provenance table (`Debug` and `DebugBelow` use it). Style rows also carry the field's default and an optional `refinement_doc` that replaces the refinement property's
doc. Adding a row adds the `Style` auto-property, its refinement property and its presence bit. `Style` has no public fields, so
code cannot take a `ref` to a style value.

`python3 tools/stylegen/test_generate.py` regenerates twice in a temporary directory and compares both outputs against the
checked-in bytes. The independent `tests/Gpx.Style.Tests/SurfaceTable.g.cs` checks 1009 box, border and corner helpers
field by field against upstream (`gpui_macros/src/styles.rs` at Zed commit `7c643f45`). The generator does not read or
write those expectations.

## State precedence (C's Interactivity, mirrors div.rs compute_style)

`base < in_focus < focus < focus_visible < group_hover < hover < group_drag_over < drag_over < group_active < active`, applied
field by field. Observable rules verified by `state/*`:
- Keyboard input makes nothing hovered until the next mouse move (upstream `HitboxId::is_hovered`), so hover and focus_visible
  never apply at the same time.
- `in_focus` means "inside the focused element (or focused itself)" and needs the element's own tracked focus handle. There is no
  "focus-within" style for ancestors.
- `active` and `group_active` need an element id. `.Disabled(true)` (.NET) removes hover/active refinements and applies its look
  to the base; it does not remove listeners.

## Themes and refinements (.NET conveniences)

GPUI has no built-in theme; Zed's app defines its own. Gpx ships a small typed one so apps and Gpx.Kit share tokens:
`Theme(Name, Appearance, Colors, Spacing, Radii, Typography)` records with `Theme.Light` and `Theme.Dark`. It is an `App`
global: `cx.Theme()` reads it, `cx.SetTheme(t)` stores it and refreshes every window (no-op if equal), `cx.ToggleTheme()`,
`cx.ObserveTheme((theme, app) => …)`. Derive variants with `with`: `Theme.Light with { Colors = Theme.Light.Colors with { Accent = … } }`.
A color-only switch keeps every bound identical (`theme/switching light → dark changes paint only`) and reuses the previous
layout (B's layout reuse, a Gpx extension: `invalidation/theme switch with unchanged sizes reuses layout`).

Presets are `Func<StyleRefinement, StyleRefinement>`: `el.Apply(theme.Card())`, compose with `Refinements.Compose(a, b)` or
`a.Then(b)`, inspect with `.Build()`. They work in state refinements too: `.Hover(theme.CardHover())`.

## Token provenance (DX10, dev-only .NET convenience)

`StyleProvenance` answers "where did this value come from?" for an inspector. Off by default; enable with
`StyleProvenance.Enabled = true` or `GPX_STYLE_PROVENANCE=1` before rendering. While off, presets are returned unwrapped (no
per-frame cost); release builds can trim it with the `Gpx.Styling.StyleProvenance.IsSupported` feature switch.

```csharp
var rows = StyleProvenance.Explain(node.LayoutStyle!, node.Interactivity, cx.Theme()); // node: B's InspectorNode
// Background = #27272A  layer=Hover  source=ThemeStyles.CardHover  tokens=[Colors.SurfaceRaised]
// PaddingLeft = 1rem    layer=Base   source=ThemeStyles.Card       tokens=[Spacing.Md]
```
Name your own presets with `StyleProvenance.Named("MyApp.Toolbar", s => …, theme)`. Without a recorded preset, tokens are matched
by value within the field's token group (colors for color fields, Spacing for box lengths, Radii for corners, Typography for text).

## StyleGallery (examples/StyleGallery)
A real Mac app: layout playground (⌘D direction, ⌘J justify), typography, borders/radii/shadows/gradients, state styles (hover,
press, disabled, focus-visible via Tab, group hover) and a light/dark switch on ⌘T. `GPX_SELFTEST=1` drives it through
synthesized AppKit events and checks the presented frame's pixels (17 steps; evidence JSON + PNGs in artifacts/selftest/).
Run: `GPX_AGENT=<you> scripts/locked.sh sh -c 'GPX_RENDERER=metal GPX_SELFTEST=1 GPX_NO_ACTIVATE=1 artifacts/bin/StyleGallery/debug_osx-arm64/StyleGallery'`
after building examples/StyleGallery (`GPX_RENDERER=wgpu` for the wgpu renderer).

## Test formats
- Geometry: hand-computed bounds (`layout/*`), never read back from the engine to build the expectation.
- Scene snapshot (`Snapshot.Text`): one line per primitive in paint order, device px:
  `quad [x,y wxh] r=tl/tr/br/bl bg=#RRGGBBAA|grad(angle,#from@p,#to@p) b=t/r/b/l #color dashed clip=[x,y wxh]`,
  `shadow [..] blur=… r=… #color`, `underline [..] t=… wavy #color`, `glyph …`; `clip` is omitted when it covers the viewport.
- Pixels: headless software raster (approximate), A's Metal `OffscreenRenderer` (`pixels/metal: …`) and W's wgpu offscreen
  renderer (`pixels/wgpu: …`), both on the real GPU. examples/StyleGallery self-test checks the presented window frame on both.
- Known gaps run on every invocation and print `SKIP KNOWN GAP (issue): <current failure>`; when the owner fixes the behavior
  they pass without an edit. `GPX_STYLE_STRICT=1` reports them as failures.

Run: `GPX_AGENT=<you> scripts/locked.sh sh -c '.tools/dotnet-sdk-11.0.100/dotnet build tests/Gpx.Style.Tests -m:4 -nodeReuse:false -v:q; artifacts/bin/Gpx.Style.Tests/debug_osx-arm64/Gpx.Style.Tests [--filter text] [--list]'`
