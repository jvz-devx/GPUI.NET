# Frame performance

## Stale views

Run a Debug build with `GPX_CHECK_VIEW_REUSE=1` to check every eligible frame, or use a positive interval such as
`GPX_CHECK_VIEW_REUSE=30` to sample every 30th frame. Leave it unset or set it to `0` for normal reuse.
Keep the inspector closed while reproducing the problem. An active inspector disables reuse, as does `GPX_VIEW_REUSE=0`.

On a sampled frame, Gpx renders a plain child view it could have reused and compares its paint output with the
recorded scene for that view. It shows the fresh result. A mismatch prints the view type, entity and first different
primitive to stderr. Open DevTools and select an element to see the last warning under **frame** > **stale view**,
or read `window.Diagnostics.LastStaleViewWarning`. Check for a missing `cx.Notify()` or `cx.Observe(...)` first.
For [`State<T>`](API-GUIDE.md#simple-state), check for in-place edits behind `.Value`. Assigning a different
value invalidates the recording. With the inspector open, look for `StateChanged` and the optional cell name.
Time, randomness and other untracked inputs can also change the output.

The check needs another full frame, for example when a sibling notifies. It doesn't request a frame itself.
It skips views without replayable paint, views with changed dependencies, and comparisons across changes to the
view's bounds, mask or opacity. It compares drawing primitives, not event handlers or accessibility data.
Recording and comparing scenes costs time and memory, so leave it off for profiling. Release builds omit the check
and return `null` for the warning.

## Long frames

A frame profile says where one frame's UI-thread time went. Turn it on per window with
`window.Diagnostics.ProfileFrames = true`, or for every window with `GPX_TRACE_LONG_FRAMES=1`. That variable also prints
each long frame to stderr as one JSON line:

```text
GPX_LONG_FRAME {"n":412,"total_ms":23.418,"budget_ms":16.667,"slowest":"paint","app_ms":0.812,"render_ms":1.204,...,"alloc_bytes":91232,...}
```

`GPX_TRACE_LONG_FRAMES=<ms>` (for example `8.3`) sets the budget instead of the display's refresh interval.

Each frame's `FrameProfile` (`window.Diagnostics.LastProfile`) covers the UI thread from the end of the window's previous frame
to the end of this one. Idle time is not counted. The phases do not overlap; time in a nested phase (a view's Render during
layout, an atlas upload during paint) counts only there:

| Phase | What it covers |
|---|---|
| `App` | Input handlers, effects (observers, subscriptions, `Defer`), foreground tasks, timers and next-frame callbacks |
| `Render` | Views' `Render` methods |
| `Layout` | Building and computing the layout tree |
| `Prepaint` | Bounds, hitboxes, scroll offsets, list rows |
| `Paint` | Scene primitives and text for paint |
| `Commit` | After paint: element states, text cache, input and accessibility trees |
| `Scene` | Draw-order settling and batching (`Scene.Finish`, batch collection) |
| `Renderer` | The renderer's buffer uploads, encoding and submit |
| `Pipeline` | GPU pipeline creation (shader compilation) on the UI thread, or waiting for a prewarm thread to finish one |
| `Atlas` | Rasterizing and uploading glyph, icon and image tiles; creating or growing atlas textures |
| `Acquire` | Waiting for the next surface texture (the swap chain is full) |
| `Present` | Handing the frame to the compositor, plus the synchronous present of a live resize |

A profile also has `GcPauseMs` (collections since the previous frame, from `GC.GetTotalPauseDuration`, already inside the phases
they interrupted), `AllocatedBytes` (UI thread, since the previous frame) and counters: `ViewsRendered`, `LayoutComputed`,
`PaintOnly`, `LayoutNodes`, `LayoutVisits` (node sizes the layout engine computed instead of taking from its cache, in every
layout pass of the frame, including list rows laid out in prepaint), `AtlasTiles`, `AtlasBytes`, `AtlasTextures` and `Pipelines`. `Slowest` names the phase with the most
time.

A frame is long when `TotalMs` exceeds `window.Diagnostics.LongFrameBudget`: by default one refresh interval of the window's
display, or 16.7 ms when the platform reports no rate. The last 32 long frames stay in `window.Diagnostics.LongFrames`.

The DevTools inspector turns profiling on while it is active. Its frame section shows the last frame's profile (`profile ms`) and
the last long frame (`long frame ms`).

Costs and limits:

- Off, each hook is one static field read. On, a frame costs a few clock reads per phase and per view render, plus one
  `FrameProfile` (about 200 bytes), which is allocated after the frame's allocation count is read.
- App time belongs to the app, not to a window: with several windows, each window's next frame reports it.
- The wgpu renderer splits out `Pipeline`, `Acquire` and `Present`, reusing the timestamps behind `GPX_FRAME` (`GPX_TRACE_FRAMES=1`,
  see [wgpu frame timing](WGPU.md#61-frame-timing)). Direct3D 11, Metal and the software renderers report their whole draw as
  `Renderer`. GPU time is not part of the profile; read `gpu_ms` from `GPX_FRAME`.
- Unlike `WindowDiagnostics.Enabled` and an attached inspector, profiling does not change how frames are drawn: views are still
  reused and nothing extra is captured per element.

## Image tile cache

The built-in renderers keep recently drawn images across frames. The default 64 MiB fits 121 Inbox photos at
480 × 288 × 4 bytes, shared across the app's windows. A tile costs four bytes per pixel at its uploaded size.
The least recently drawn tiles go first. A tile larger than the limit can still be drawn but doesn't enter the cache.
The limit covers reusable pixels, not total GPU memory. Frames, saved scenes and unused space in shared atlas pages
can cost more. See [atlas budgets](RENDERING.md#atlas-budgets-and-pressure-diagnostics).

Set `app.ImageTileCacheBudget` on the UI thread, in bytes. Lowering it trims the cache immediately.
Zero restores drop-when-offscreen behavior. Null removes the limit. Call `app.ClearImageTileCache()` to release
the cache's references without changing the limit or forcing another decode. A later draw can cache the tile again.
The separate `app.DecodedImageCacheBudget` limits the default CPU cache to 8 MiB. A fresh decode gets a new tile ID.

DevTools shows `ImageTileCacheBytes`, `ImageTileCacheBudget` and cumulative `ImageTileCacheEvictions` in the frame
profile. The corresponding `GPX_LONG_FRAME` fields are `image_tile_cache_bytes`, `image_tile_cache_budget` and
`image_tile_cache_evictions`. Compare those totals with `AtlasBytes`, which counts new uploads in that frame.

## Stutter guards

Stutter usually comes from work a frame should not do: compiling a pipeline, laying out rows that are off screen, uploading a
glyph or image that is already in the atlas, or allocating enough to bring the next GC closer. The stutter guards run scripted
flows of the example apps after a warm-up and check each frame's `FrameProfile` counters, not its time, so they give the same
answer on every machine and run in CI (`test --group portable` and `examples-check`):

```sh
dotnet run --file scripts/gx.cs -- test --suite NotesUiTests --filter stutter/
dotnet run --file scripts/gx.cs -- test --suite InboxUiTests --filter stutter/
```

Each test prints the measured values next to its bounds. The flows drive input through `TestAppContext` (wheel, keys, resize)
and collect every frame's profile with `tests/Shared/FrameLog.cs`, which fails if a frame was missed. They do not use
`UiSession` locators for measured steps: a locator draws its frame with `WindowDiagnostics.Enabled` on, which turns view reuse
off. Steps that count allocations run inside a no-GC region (`Alloc.Measure`).

| Guard | Flow | What it protects |
|---|---|---|
| Rows on screen only | Notes list and Inbox list: 30 wheel steps near the top and half way down | `LayoutNodes` per scroll frame stays under a fixed bound (Notes 130, Inbox 260) and `LayoutVisits` under 3 or 7 per node, wherever the list is: virtualized lists keep laying out only the visible rows |
| No tiles for text already drawn | Notes: type a word again, scroll back over rows, resize back to a size already drawn | `AtlasTiles` and `AtlasTextures` are 0: the glyph cache keeps its tiles, nothing grows the atlas |
| First image once | Inbox: open a message with a photo, then redraw | the photo is uploaded in one frame, and redraws with it on screen build no tile |
| Returning images | Inbox: scroll down and back over warm rows, switch messages and reopen a photo | `AtlasTiles` and `AtlasTextures` stay at 0 in every frame |
| One-row change keeps the layout | Inbox: star and unstar the selected message | `LayoutComputed` is false. Inbox notifies the owning view, which builds a new list but reuses the window layout. |
| Warm list scroll | Inbox: scroll down 30 steps after warming the same rows | at most 300 layout visits and 195,000 B per frame, mean at most 110,000 B |
| Allocation budget | Notes typing and list scroll, Inbox list scroll | `AllocatedBytes` per frame and its mean stay within budgets set 10-20% above the measured values |

Each bound failed with the protected behavior removed (T1): rows laid out 4,000 px past the viewport, the layout engine's
measure cache never hit, the atlas cache never hit, layout reuse turned off, and 12-64 KB more allocated per frame (the smaller
amounts fail only the mean budgets).

The `kept list rows` tests in Gpx.Core.Tests check that scrolling one row builds and lays out one new row, and
notifying a model read by just one variable-height row rebuilds only that row. They compare the scene and pixels with
view reuse disabled. Both `Ui.List` and Kit's `UniformList` rows can keep layout for trees of divs, text, images without
placeholders, SVGs and empty elements. Changes to layout inputs such as available width, scale or inherited text style
require layout again. Custom elements and components still get their layout callback. Prepaint and paint run at the
new position, including hit testing and accessibility.

Not covered by the headless guards:

- Pipeline creation. Headless has no GPU, and the gate builds without wgpu, so `Pipelines` is always 0 there. On a real window,
  `GPX_TRACE_LONG_FRAMES=0.001` logs every frame as a `GPX_LONG_FRAME` line; after the first frames every line should have
  `"pipelines":0`. The pipeline tests in Gpx.Wgpu.Tests check on a real device when pipelines are created.
- Wall-clock time. Frame times depend on the machine, so they are a local tool: `GPX_TRACE_FRAMES=1` prints one `GPX_FRAME` line
  per frame with CPU and present times, and `bench/compare` measures p50/p95/p99 frame intervals against Avalonia on real
  displays.
