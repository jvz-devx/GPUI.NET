# Gpx parity plan: staged, executable backlog (overnight 2026-12-05 → 06)

> Historical record from December 5–6, 2026. Not maintained.

Goal set by Jens: v0.1 is **Milestone 1 only**. Target = a GPUI port whose public API, behavior and macOS features match the pinned
upstream (zed main @ 7c643f45, crates/gpui + gpui_macos + gpui_apple + gpui_platform) feature group by feature group, each proven by
observable tests. No placeholders/stubs presented as features, no hardcoded demos, no copied upstream code (clean-room: behavior only).
Authoritative per-API matrix with status/evidence: docs/API-MAPPING.md (agent F). This file is the staged backlog that drives the work.

Status values: TODO / WIP / DONE (evidence) / PARKED (reason) / OUT (not available in this environment — never claimed).
Every DONE needs: implementation in the owner's area + a named test (headless suite, Render.Tests offscreen pixels, or a sample
self-test step through the real AppKit path) + an entry in docs/API-MAPPING.md. F verifies DONE items independently.

## Stage M1 — baseline (gates 1–3 of docs/PHASE1.md) — must land first, do not destabilize it
AOT .app + Metal window (Counter), Showcase with controls/keyboard/shared state, tests, packaging, benchmarks, F's verification report.

## Stage M2 — core framework parity (macOS)
| # | Group (upstream reference) | Deliverable | Observable test | Owner |
|---|---|---|---|---|
| 2.1 | App/Window lifecycle (app.rs, window.rs, examples/window.rs, on_window_close_quit.rs, window_positioning.rs) | multiple windows, WindowHandle/AnyWindowHandle update/read, window bounds/positioning/min size/kinds (normal, popup), activate/minimize/zoom/fullscreen, quit-on-last-window-closed option, on_window_closed, app.windows(), active window | headless: open/close N windows, entity release on close; Mac: Showcase self-test opens/closes a 2nd window | B (+A native) |
| 2.2 | Entity/Context semantics (app/context.rs, entity_map.rs, _ownership_and_data_flow.rs, move_entity_between_windows.rs) | observe/subscribe/emit/release/observe_release/observe_new/on_release, globals (set/update/observe_global), defer, effect flush order, re-entrancy errors, entity shared across windows | Gpx.Core.Tests entity suite (ordering cases mirror upstream behavior) | B |
| 2.3 | Executor/async (executor.rs) | foreground/background executors, cx.Spawn with WeakEntity, Task cancellation on drop/release, timers, run_until_parked in tests | Core.Tests async suite | B |
| 2.4 | Element pipeline (element.rs, view.rs) | request_layout/prepaint/paint with typed state, AnyView, cached views (`cached(style)`), element state keyed by GlobalElementId, deferred draw (`deferred`), `anchored` overlays | Core.Tests element-state retention + overlay ordering | B |
| 2.5 | Styling (style.rs, styled.rs, taffy.rs, grid_layout.rs) | full Styled surface incl. grid (grid-cols/rows/span), aspect ratio, absolute/insets, margins incl. auto, overflow x/y hidden/scroll, opacity, visibility, z-order, box shadows, gradients, border styles (dashed), text styles incl. decoration/whitespace/truncate/line clamp, rem sizing | Core.Tests layout matrix vs hand-computed expectations; grid sample | B |
| 2.6 | Text (text_system/*, elements/text.rs, text.rs/text_layout.rs/text_wrapper.rs examples) | StyledText runs, InteractiveText (click on ranges), line clamp/ellipsis, wrapping (UAX#14-ish), font fallback, font features, OpenType weights, emoji, bidi display, text selection data | Render.Tests shaping + Core.Tests wrapping; sample text_layout | B + A |
| 2.7 | Lists (uniform_list.rs, list.rs, examples/list_example.rs, data_table.rs, tree.rs) | uniform_list + **list (variable height, ListState, scroll to item, measuring)**, scroll handles, data table + tree samples | Core.Tests virtualization ranges; sample self-test scroll | B + D |
| 2.8 | Scroll/overflow (scrollable.rs) | ScrollHandle API, nested scroll, scrollbar rendering, precise vs line deltas, momentum phases, clamp, scroll-into-view | Input.Tests scroll suite | C |
| 2.9 | Interactivity (interactive.rs, div.rs) | all listeners (mouse down/up/move/pressure?, scroll, key, modifiers, click, hover, active, group hover `group()`), tooltips, **drag & drop** (on_drag/on_drop/drag preview, examples/drag_drop.rs), cursor styles, stop_propagation/prevent_default, occlude/block mouse | Input.Tests per listener + drag/drop flows | C |
| 2.10 | Focus/keyboard (tab_stop.rs, focus_visible.rs, key_dispatch.rs, keymap/*) | FocusHandle full API, tab stops/index/groups, focus-visible, keymap with contexts, multi-stroke, pending input, unbound/no_action, action registry by name, actions from JSON-like keymap text, menus showing key equivalents | Input.Tests keymap/focus suites | C |
| 2.11 | Text input + IME (examples/input.rs, input.rs) | EntityInputHandler parity, marked text, IME candidate rect, selection drawing, undo/redo, word/line movement, clipboard, character palette (`show_character_palette`) | Input.Tests editing + Mac self-test typing incl. setMarkedText path | C + A |
| 2.12 | Animation (elements/animation.rs, examples/animation.rs, spring.rs) | with_animation, easings, repeat, spring; frames requested only while animating | Core.Tests animation timeline (fake clock) + idle-CPU check | B |
| 2.13 | Images/SVG/paths (img.rs, svg.rs, path_builder.rs, painting.rs, image_gallery.rs, gradient.rs, pattern.rs, opacity.rs, shadow.rs, window_shadow.rs) | img (ImageIO decode, image cache, object-fit), svg (own renderer or CoreSVG-free path via CG rasterize → polychrome sprite), Path primitive + PathBuilder (Metal path rasterization), pattern fills, opacity layers | Render.Tests pixels for each primitive; image_gallery-like sample | A (+B APIs) |

## Stage M3 — platform/OS integration (macOS)
| # | Group | Deliverable | Observable test | Owner |
|---|---|---|---|---|
| 3.1 | Menus (set_menus.rs, platform.rs set_menus/set_dock_menu) | app menus with actions + key equivalents from keymap, dock menu, os actions | Mac self-test invokes a menu item via NSMenu performActionForItemAtIndex | A + C |
| 3.2 | Window chrome (window_shadow.rs, window_movable.rs, popover.rs) | background appearance (opaque/transparent/blurred), titlebar options, start_window_move, popover/popup windows, edited flag | Render/Mac tests | A |
| 3.3 | System services | appearance (dark/light) + change notification, displays + scale, open_url (no actual URL opened in tests), reveal_path, prompt_for_paths/new_path (API + headless test; real panel not auto-driven), keyboard layout change, should_auto_hide_scrollbars | headless + Mac unit checks | A |
| 3.4 | Accessibility (_accessibility.rs, a11y.rs — upstream uses AccessKit) | element ids → accessibility nodes (roles, labels, values, actions) exported via NSAccessibility (own implementation, no AccessKit), focus sync, press/increment actions | Mac in-process test walks the NSAccessibility tree of our own window (no TCC needed for in-process query) | A + C + D |
| 3.5 | Testing (test.rs, app/test_context.rs, visual_test_context.rs) | TestAppContext/VisualTestContext parity: simulate_keystrokes/input/click/mouse move/scroll, dispatch_action, run_until_parked, deterministic executor | Input.Tests + Core.Tests use them | B + C |
| 3.6 | Credentials, notifications, screen capture, Quick Look | keychain (write/read credentials), system notifications, screen capture sources | **PARKED by default**: need OS permission prompts/keychain writes on Jens's machine → not done overnight; API surface may be added with headless tests only | — |

## Stage M4 — other platforms
- **Windows (agent G, added 23:05 on Jens's request):** test VM = SSH host "windows-vm (a remote host a Windows test VM)" (Home/Machines, tag test-vm),
  existing saved SSH/SFTP connection as user testuser, one disposable workspace only, no installs/settings/scheduled tasks/VM power actions.
  Deliverables: docs/WINDOWS-BACKEND.md (Win32 + DirectWrite + D3D11 design, GPU/RDP/virtual-display limits), src/Gpx.Platform.Windows,
  offscreen D3D11 + DirectWrite tests run on the VM over SSH, measured results with exact environment. Native AOT on Windows only if the VM
  already has .NET 11 SDK + MSVC linker; otherwise JIT self-contained, labelled as such. On-screen window launch needs an interactive-session
  launch (scheduled task) → PARKED until Jens allows it. Must not delay macOS parity.
- **Linux (agent L, added 23:31 after Fleet verified a Linux headless host):** NixOS 26.11 x86_64, no hardware GPU (lavapipe/llvmpipe), Xvfb headless, `ssh a Linux headless host` + `lab-run`, user-scoped ~/gpx-scratch only; no Fleet/config/service/port/package changes, no VNC password. Deliverables: docs/LINUX-BACKEND.md, src/Gpx.Platform.Linux (X11 first, fontconfig/FreeType text, wgpu Vulkan), offscreen + Xvfb window tests on a Linux headless host with exact environment; RC-SDK builds labelled test-only. Wayland and real IME: state status honestly.
- Web: **OUT**. Media/video (FFmpeg) stack: not in scope (architecture discussion only).

## Renderer: wgpu is the intended cross-platform renderer (Jens, 23:20) — agent W
Seam: src/Gpx/Platform/Renderer.cs (IRenderer/IRendererFactory/RendererInfo/PlatformSurface). Metal (A) stays as baseline/diagnostic lane with its pixel tests.
| # | Requirement | Observable test | Owner |
|---|---|---|---|
| R1 | Pinned official wgpu-native release + matching headers; SHA-256; license/provenance review | docs/WGPU.md + fetch script refuses mismatches; THIRD_PARTY_NOTICES entry | W (+E) |
| R2 | AOT-safe binding: LibraryImport/function pointers, blittable structs validated against header sizes/offsets by a C probe | Wgpu.Tests abi/* | W |
| R3 | Device/surface/pipelines for all Scene primitives, clipping (content mask), glyph atlas, alpha/sRGB, HiDPI, resize, orderly cleanup, offscreen readback | Wgpu.Tests pixel suites + cleanup cycles; Metal-vs-wgpu parity within tolerance | W |
| R4 | Window integration: macOS CAMetalLayer surface; Showcase/Counter on wgpu by default once R3 passes; RendererInfo (adapter, backend, device type, software?) logged and in self-test JSON | smoke JSON + on-screen capture | W + A + D |
| R5 | Windows: same binding with Win32Hwnd surface, DX12 (or WARP — reported as software) on a Windows test VM | results/windows/*.json | G + W |
| R6 | Linux (Vulkan via lavapipe, software): a Linux headless host handed off as verified by Fleet (23:31) — agent L lane: X11 under Xvfb, wgpu Vulkan surface + offscreen readback, RendererInfo IsSoftware=true, no GPU perf claims; RC SDK 11.0.100-rc.1 only (test-only artifacts, never shipped) | results/linux/*.json from real vps runs | L + W |

## Style system parity (Jens, 23:20) — agent S (tests/themes/gallery/docs), B (model/layout/paint/invalidation), C (state refinements)
Mirror observable GPUI Styled/StyleRefinement at the pinned revision with typed fluent C#: sizing/min/max, flex/grid/alignment/gaps, padding/margins,
position/insets, overflow/scroll/clipping, borders/radius/shadows/backgrounds, typography/color, text inheritance, hover/pressed/focus/disabled states,
themes/tokens + reusable refinements (.NET convenience, labelled), distinct layout vs paint invalidation. Tests: geometry + scene snapshot + pixel,
and combinations (theme change, nested clipping, state precedence). docs/STYLING.md matrix marks exact-upstream vs .NET convenience; never claims CSS.

## Component kit: Gpx.Kit (Jens, 23:27; inspired by GPUI Kit's Base vs Component split + shadcn-style source ownership) — agent K
Separate layer on top of core; no new dependencies in Gpx core; no markup, CSS, React or WebView; app-owned state; clean-room (gpui-kit.com docs = behavior/style
reference only, no copied implementations/assets). Builds on C's behavior (focus, keymap, TextInput/TextEditModel in Gpx.Components), S's theme tokens
(src/Gpx/Styling), B's overlays/anchored/deferred, A/C accessibility. Must never claim "all GPUI Kit components" from a starter gallery.
| # | Deliverable | Observable acceptance tests (independent: F) | Phase |
|---|---|---|---|
| K1 | Gpx.Kit.Base: unstyled behavior primitives (pressable, toggle state, roving focus group, focus scope/trap + restore, dismissable layer: Escape/outside click, disclosure/collapsible, listbox/menu navigation with typeahead, portal/overlay layer) | headless Input-style tests: keyboard nav, focus trap/restore, dismiss, typeahead | 1 |
| K2 | Gpx.Kit theme: semantic tokens (background/foreground/primary/secondary/muted/accent/destructive/border/input/ring, radius scale, typography, spacing) built on S's tokens; light/dark + user overrides at runtime | token-switch test: paint changes only; snapshot per theme | 1 |
| K3 | Styled controls (fluent C#, variants/sizes, focus-visible ring, disabled): Button, TextField, Checkbox, Switch, Tabs, Menu (dropdown/context), Dialog (modal, focus trap/restore, Esc) | per control: variant scene snapshots + pixel checks, interactive actions, keyboard focus order, accessibility semantics (roles/labels once 3.4 lands), AOT publish of the gallery with 0 warnings | 1 |
| K4 | examples/KitGallery: polished gallery app with a self-test through the real AppKit path (and wgpu renderer when available) | smoke JSON: actions, focus, theme switch, pixels | 1 |
| K5 | Select, Popover, Tooltip, Toast, Command palette, virtualized Table and Tree | same test kinds | 2 (as primitives land) |
| K6 | Copy-source registry / `./gx add <component>` with provenance header, from the local repo only (no fetching scripts) | gx add copies source into an app; builds | 3 (after core/build stability; E + K) |

## DX gate (Jens, 23:16 — acceptance gate, not cosmetic, not a substitute for parity)
| # | Requirement | Observable check | Owner |
|---|---|---|---|
| DX1 | Idiomatic, fluent, discoverable C# API; no XAML/designer files/reflection magic; ONE obvious path for entity → view → Notify → layout → keymap → custom element | docs/API-GUIDE.md "one way" table; H's new-user run uses only documented API; F checks no reflection-based APIs in public surface | B, C (API), D (guide) |
| DX2 | XML docs on every public member (IDE completion), exceptions/diagnostics that state the exact fix (e.g. re-entrant update, released entity, OnClick without Id, missing TrackFocus for key context, wrong thread, layout misuse); optional Roslyn analyzer for compile-time mistakes | build with GenerateDocumentationFile and CS1591 NOT suppressed for public core API → 0 warnings; tests assert exception messages contain the fix | B, C |
| DX3 | Examples ladder: simple counter → real multi-window + shared state → advanced custom rendering (custom Element + canvas/paths) | each builds/runs via ./gx run X and has a self-test | D |
| DX4 | Bootstrap from a clean documented checkout with pinned tools: one command fetches the pinned SDK (official URL + SHA-512), restores, builds, runs the first window | H runs it in a fresh copy with no unstated env vars/paths | E |
| DX5 | One-command dev/test/package/smoke + `./gx doctor` (SDK, Xcode/clang, Metal device/GPU/driver, renderer in use, native lib versions, disk) | ./gx doctor output in results/; H uses it | E (+A for renderer/driver data) |
| DX6 | Fast dev loop: dotnet watch hot reload (JIT, dev-only) where it works, with the window refreshing (MetadataUpdateHandler); honest fallback = fast incremental rebuild + restart when an edit is rude/unsupported; NEVER imply AOT hot reload | measured: time-to-first-window (fresh), cold vs warm edit-to-visible, no-op build, for UI (Render body) vs core/host edits (entity fields, platform code, native shim) | E measures, B handler, H verifies independently |
| DX7 | Testability API: TestAppContext/VisualTestContext with simulate* and scene/pixel assertions, documented with examples | docs + a test in examples/ that a new user can copy | B, C, D |
| DX8 | Same documented experience on Windows/Linux only where a real lane exists (Windows lane G); no placeholder docs | G's doc section backed by VM results | G |

## DX must-haves (Jens, 23:35 — accepted as required; built on real integrated primitives, no placeholder acceptance)
| # | Requirement | Observable acceptance | Owners |
|---|---|---|---|
| DX9 | **Workbench** flagship example (examples/Workbench): resizable split sidebar, tabs, key-driven command palette, virtualized table, editable field with app state, dialog that restores focus; built on Gpx.Kit + shared input/scene/style; same automated self-test on every supported platform/renderer (Metal baseline, wgpu; Windows when G's lane runs); API gaps found → issues | self-test JSON through the real AppKit path (resize split, switch tabs, palette via key, scroll table, edit field, open/close dialog → focus restored), pixel checks, AOT publish 0 warnings; gap list in docs/WORKBENCH.md | D (app), K (components), B/C (gaps) |
| DX10 | **Inspector** (dev-only, in-app): pick any node → highlight bounds + clip, show layout style/constraints and resolved size, resolved theme tokens, state (hover/active/focus/disabled), focus path, invalidation/paint reason, frame stats. Not in release: separate assembly (src/Gpx.DevTools) referenced only in dev builds + feature switch trimmed in AOT; no uploads, no broad diagnostics | headless test: inspector data for a known tree; Mac self-test toggles it (dev build) and captures highlight pixels; release AOT binary contains no DevTools types (nm/strings check) and size delta recorded | E (src/Gpx.DevTools UI/package), B (Window.Diagnostics: per-node layout/constraints, invalidation + paint reasons, frame stats), C (focus/state per node), S (token provenance) |
| DX11 | **Record/replay** (opt-in, deterministic): only the app's own window or synthetic test input — no global hooks, no screen capture, no clipboard contents, no user text or secrets by default (text recorded only in fixtures/demo mode, otherwise redacted to lengths/actions). Monotonic virtual timestamps, stable node ids (GlobalElementId paths), click/key/action/resize/scroll events serialized (AOT-safe) to a local fixture; headless replay asserts the same final state + focus. First scenario: dialog close restores focus. Recording real user input requires an explicit dev-only consent flag + redaction. | Input.Tests replay suite; fixture in tests/fixtures/; ./gx replay <fixture> passes headless; F checks redaction defaults | C (recorder/replayer in input dispatch + TestAppContext replay), E (./gx record/replay wrappers), K/D (dialog scenario) |

## Must-haves (Jens, 23:40): virtualized DataGrid + custom GPU/native surface API
| # | Requirement | Named acceptance tests (independent: F) | Owners |
|---|---|---|---|
| DX12 | **Gpx.Kit DataGrid** (Workbench headline): lazy/virtual item model + row recycling (never 100k elements), 100,000 synthetic rows, keyboard navigation + range selection stable across data refresh (selection keyed by row identity), inline edit with commit (Enter) / cancel (Esc) + focus restore, copy selection as TSV (Excel-compatible quoting) through the app clipboard adapter — tests use the headless/private-pasteboard adapter only, never Jens's real clipboard; optional column/header resizing and accessible semantics as primitives permit | Kit.Tests datagrid/virtualization-bounded-node-count (rendered rows ≤ viewport/rowHeight + overscan at 100k rows, constant while scrolling), datagrid/scroll-frame-metrics (bench: frame time p50/p95 scrolling 100k rows, recorded with renderer info), datagrid/selection-stable-on-refresh, datagrid/edit-commit-cancel-focus-restore, datagrid/copy-tsv (quoting tabs/newlines/quotes), Workbench self-test on Metal + wgpu, AOT publish 0 warnings | K (DataGrid), B (virtual list/row recycling, element-state reuse), C (selection/keyboard, clipboard adapter), D (Workbench), E (bench) |
| DX13 | **Custom GPU/native surface API in core**: composable `Surface` element with shared layout, clipping (content mask + rounded corners), DPI/reflow, z-order with other primitives, pointer hit tests, keyboard focus, redraw/invalidation (surface frame ready → paint-only frame), resize (size in device px reported to the producer) and dispose; bounded concurrency + lifetime (producer may render on a background thread into host-owned textures; frames handed over with a fence/generation; at most N in flight; disposal waits/cancels safely). Scene: new `SurfaceSprite` primitive referencing a `SurfaceId`. **wgpu**: real texture-backed surface via host-owned wgpu textures/handles with safe device ownership (renderer owns the device; app gets a scoped handle), cleanup, stable public API; **Metal lane**: MTLTexture-backed equivalent (backend-specific). Demo: animated synthetic frames or a GPU chart inside the Workbench next to controls. External decoders/GPU interop = backend-specific; no portable zero-copy claims; no FFmpeg/player | Core.Tests surface/* (layout, clip, z-order, hit-test, focus, invalidation, resize, dispose, concurrency/lifetime under a fake producer), Wgpu.Tests surface/* (host-texture render + readback pixels, resize, cleanup cycles, device-loss/dispose safety), Render.Tests surface/* (Metal lane), Workbench self-test (animated surface pixels change between frames; input on the surface reaches the app) | B (core element, SurfaceSprite, frame/invalidation), W (wgpu texture surfaces), A (Metal lane surfaces), C (hit-test/focus semantics), D (Workbench demo), F (verify) |

Scheduling by dependency: DX13 core contract (B) → W/A backends → Workbench demo (D); DX12 virtualization (B) + selection/clipboard (C) → DataGrid (K) → Workbench headline (D) + bench (E). Unfinished rows stay listed with the exact remaining work at handoff.

## Rules for the overnight run
- Heavy work only via the shared lock; disk gate 30 GiB free (check `df -Pk` before heavy steps); never delete others' outputs.
- An item that fails 3× for the same reason → PARKED with the error. Items needing Jens (permissions, keychain, accounts) → PARKED.
- Order: finish M1 → M2 (2.1, 2.2, 2.4, 2.5, 2.7, 2.9, 2.10, 2.11 first) → M2 rest → M3. Keep the tree compiling at all times.
