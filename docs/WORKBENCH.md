# Workbench: the flagship sample

[examples/Workbench](../examples/Workbench) is a small data tool built the way a real Gpx app would be. It uses
Gpx.Kit (agent K) for its components, Gpx.Components (agent C) for text input and grid selection, and the DX13 surface API
(B core, A Metal lane, W wgpu lane) for a live animated view. Every feature listed below is exercised by its self-test through
the real AppKit event path on **both** renderers (`GPX_RENDERER=metal` and `GPX_RENDERER=wgpu`).

```sh
./gx run Workbench                                   # JIT, Debug
GPX_RENDERER=metal ./gx run Workbench                # force the built-in Metal renderer
./gx publish Workbench                               # Native AOT; fails on any trim/AOT warning
```

## What it shows

| Feature | How | Code |
|---|---|---|
| Shared app state | one `WorkbenchState` entity, observed by the root view and the surface panel; every change emits a `WorkbenchEvent` | `WorkbenchState.cs` |
| Resizable split view | drag the splitter (mouse down on the handle, `OnAnyMouseMove` on the root), cmd-[ / cmd-] resize, cmd-b hides the sidebar | `WorkbenchView.cs` |
| Tabs | `Kit.Tabs("main", tab)`: Orders / Live surface; cmd-1 / cmd-2 | `WorkbenchView.cs` |
| Command palette | cmd-k opens `Kit.CommandPalette`; type to filter, Enter runs, Escape closes and restores focus | `WorkbenchView.cs` |
| Virtualized table | `Kit.DataGrid` over 100,000 orders: wheel/keyboard scroll, range selection (shift+arrows, shift+click), cmd-c copies TSV, Enter/F2/double-click edits, Enter commits, Escape cancels | `WorkbenchView.cs` |
| Editable fields with app state | "Dataset name" drives the header; "Filter customers" rebuilds the grid rows (the selection follows the same records) | `WorkbenchView.cs`, `WorkbenchState.SetFilter` |
| Dialog that restores focus | "Delete selected…" opens `Kit.Dialog`; Escape/Cancel return focus to the button; Delete removes the rows | `WorkbenchView.cs` |
| Animated surface next to controls | a background thread renders CPU frames into a `SurfaceSource`; the renderer uploads them to a GPU texture and composites them, clipped and rounded; pointer input on the surface reaches the app state and moves a crosshair; pause/speed controls beside it | `SurfacePanel.cs` |
| GPU-rendered surface ("Render on the GPU") | the same picture drawn by a shader straight into the renderer's own texture: `SurfaceSource.TryCreateNativeTarget` + `PresentNative`. WGSL on the wgpu renderer (`WgpuSurfaceTarget`), MSL on the Metal renderer (`MetalSurfaceTarget`). Frames are encoded on the main thread at about 60 per second; a resize takes a new target from `SurfaceSource.Resized`; switching off hands the surface back to the CPU thread | `GpuSurfaceRenderer.cs`, `MetalShaderRenderer.cs`, `WebGpuBinding.cs` |

## Self-test

`GPX_SELFTEST=1` (or `--self-test`) runs `WorkbenchSelfTest.cs`: synthetic NSEvents through `[NSWindow sendEvent:]` and text through
the view's NSTextInputClient methods, state and focus assertions, and frame readback. Copy is checked only when
`GPX_PASTEBOARD_NAME` names a private pasteboard; otherwise that step is recorded as BLOCKED. Steps a renderer cannot support are
recorded as BLOCKED (never as passed) under `blocked` in `selftest.json`, and `complete` is then false.

Steps: `grid:100k-rows`, `grid:click-selects-cell`, `grid:wheel-scroll`, `grid:cmd-down-last-row`, `grid:cmd-up-first-row`,
`grid:range-select`, `grid:copy-tsv`, `grid:edit-commit`, `grid:edit-cancel`, `grid:edit-number-column`, `field:filter-narrows-rows`,
`field:filter-cleared-selection-kept`, `field:name-updates-header`, `dialog:escape-restores-focus`, `dialog:delete-confirms`,
`split:drag-resizes-sidebar`, `split:cmd-]-widens`, `split:cmd-b-toggles-sidebar`, `palette:runs-command`, `surface:pixels-change`,
`surface:input-reaches-app`, `surface:pause-stops-frames`, `surface:gpu-mode`, `surface:gpu-pixels-change`, `surface:gpu-crosshair-at-pointer`,
`surface:gpu-follows-resize`, `surface:gpu-off-back-to-cpu`, `palette:opens-from-surface-controls`, `palette:dark-theme`,
`key:cmd-1-orders-tab`, `a11y:workbench-roles`, `a11y:grid-visible-rows-only`, `layout:grid-fills-tab`, `a11y:press-tab`, plus captures (`workbench-orders`, `workbench-surface`, `workbench-surface-gpu`, …). The orders and dark captures carry pixel probes:
the header and status-bar corners must have the Kit theme's background colour (white in light mode, #09090b in dark mode).

Latest result: 40/40 on metal and on wgpu, JIT Debug and the Native AOT binary (2026-12-06 02:15); `./gx publish Workbench` 0 IL/AOT warnings,
10,055,016 bytes. The GPU steps: the shader's frames arrive while the CPU thread is idle (`surface:gpu-mode`), sampled pixels change
between two readbacks 250 ms apart, a click puts the shader's crosshair (rgb 255,219,0) under the pointer, a sidebar toggle gives a
new target at the new size (1192×1328 → 2004×1328 device px) that keeps rendering, and switching off resumes CPU frames.

See the [historical QA checklist](history/QA-CHECKLIST.md) and [reliability report](RELIABILITY.md) for the commands and results from those runs.

## API gaps found while building it

Each gap is filed with its owner. "Workaround" is what the sample does today.

| # | Gap | Owner / issue | Workaround in the sample |
|---|---|---|---|
| 1 | (fixed 01:34 by K2) `Kit.Tabs` content could not fill the remaining height, and `DataGrid.Height` needed a definite length. Now `Kit.Tabs(..).Fill()` + `Kit.DataGrid(..).Fill()`. | K: coord/issues/D-K-workbench-gaps.md | the sample uses `.Fill()`; the self-test step `layout:grid-fills-tab` checks the grid ends just above the status bar and follows a window resize |
| 2 | (fixed 01:34 by K2) `DataGridState` did not expose the grid's focus handle. Now `DataGridState.FocusHandle` and `.Focus(window)`. | K: same issue | the self-test compares `window.FocusedHandle` with `Grid.FocusHandle` |
| 3 | (fixed 01:34 by K2) DataGrid rows ended at the sum of the column widths. They now span the grid. | K: same issue | none needed |
| 4 | (fixed 02:15 by C2: controls follow `cx.SetTheme`, or `cx.SetControlTheme(..)`) Two theme systems: Gpx.Components controls read the global `ControlTheme.Current`, while Kit reads `KitTheme` and S's `Theme`. Switching the Kit appearance does not restyle C's Button/Checkbox/Switch (the Showcase had dark text on a dark background until it set `ControlTheme.Current` by hand). | C (with S/K): coord/issues/D-C-control-theme.md | Showcase now calls `cx.SetControlTheme(..)` from its state observer (verified 02:20) |
| 5 | (resolved for the sample, 02:15) Both renderers now hand out GPU targets (`WgpuSurfaceTarget`, `MetalSurfaceTarget`), but neither ships a public binding to draw into them: the wgpu P/Invoke declarations and structs are internal (since 02:06), and Gpx has no public Objective-C/Metal helper. The target gives plain handles (device, queue, texture/view, format number), so an app brings its own declarations. There is no zero-copy path for external decoders on either lane. | W/A (FYI): coord/issues/D-W-A-gpu-producer-bindings.md | `WebGpuBinding.cs` declares 24 wgpu-native functions and the webgpu.h structs they take (same library name, so JIT and AOT bind to the renderer's library); `MetalShaderRenderer.cs` calls objc_msgSend directly |
| 5c | GPU targets are released on the main thread (resize, window close) and expose no lease, so a producer thread cannot safely keep encoding into one while the main thread replaces it. | W/A (FYI): same issue | the sample encodes its GPU frames on the main thread |
| 5b | (fixed 01:08 by K) The command palette's list did not match the typed query after its first use, so Enter could run the wrong command. | K: coord/issues/D-K-palette-stale-list.md (verified fixed) | none needed now; `palette:dark-theme` passes |
| 6 | When the focused element disappears (for example the sidebar is hidden), focus stays on an unrendered handle and keys dispatch from the window root, outside the app's key context, so app shortcuts stop working. This matches GPUI, but there is no helper to fall back to a view's focus. | C (FYI, design question): coord/issues/D-C-control-theme.md, second section | before hiding the sidebar, if `_sidebarFocus.ContainsFocused(window)`, focus the root view |

Not gaps but worth knowing: `Window.OnNextFrame` runs before the next frame's tree is current, so focus checks inside it still
see the old tree. Use the current tree before you change the UI, as the sample does.
