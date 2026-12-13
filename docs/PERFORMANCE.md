# Frame performance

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
`PaintOnly`, `LayoutNodes`, `AtlasTiles`, `AtlasBytes`, `AtlasTextures` and `Pipelines`. `Slowest` names the phase with the most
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
