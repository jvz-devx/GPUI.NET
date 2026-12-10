# Rendering on macOS

How a Gpx frame becomes pixels on macOS: what runs as our own GPU commands, what runs on the CPU, and what the system compositor does.
Behaviour follows GPUI's `gpui_macos` renderer (`crates/gpui/src/platform/mac/metal_renderer.rs`, `shaders.metal`,
`metal_atlas.rs`, `window.rs`), which was read as a reference. The Metal and WGSL shaders are written for this project; they share
entry-point names, the published sRGB and Oklab constants and a few boilerplate lines with upstream's shaders (see
[Security and rights](SECURITY-AND-RIGHTS.md)).

## Renderer lanes

| Lane | Selected by | Status | Used for |
|---|---|---|---|
| **wgpu** (`src/Gpx.Renderer.Wgpu`) | `GPX_RENDERER=wgpu`, `WindowOptions.Renderer = Wgpu`, or Auto when a `"wgpu"` factory is registered | intended cross-platform renderer | the same scene on Metal/Vulkan/DX12 |
| **metal** (built in, this doc) | `GPX_RENDERER=metal`, or when Auto or Wgpu cannot start wgpu | baseline + diagnostic lane, always kept working | reference pixels, parity tests, fallback when wgpu cannot start |
| **coregraphics** (built in) | `GPX_RENDERER=cg`, or when the built-in Metal context is unavailable | CPU fallback | machines/VMs without Metal, CPU reference pixels |

Order of precedence: `GPX_RENDERER` > `WindowOptions.Renderer` > Auto. Setting `GPX_RENDERER=auto` selects Auto even if the window asks
for Wgpu. With Auto or Wgpu, the window uses the built-in renderer if wgpu is missing, incompatible, rejected by platform preflight,
or throws during startup, provided the window can safely use that renderer. Every explicit request that falls back prints the request,
reason, and actual renderer to stderr. CPU aliases select a CPU renderer directly and do not count as fallbacks. For example, a per-window
Metal request falls back to software on Windows and Linux, or to CoreGraphics if macOS cannot select built-in Metal.
On macOS, explicit wgpu does not require the built-in Metal context. A window created for an external renderer
can switch to built-in Metal, but not to CoreGraphics. If it cannot switch to the chosen fallback, opening the window fails with the original
startup error. A different registered factory name in `GPX_RENDERER` is strict and does not fall back.
`Window.RendererInfo` says which lane draws a window; `GPX_DIAG=1` prints it once as JSON.

Text shaping, glyph rasterization (CoreText) and IME always stay in the macOS platform, whatever the lane.

## One frame, step by step (metal lane)

1. **Request.** Something calls `IPlatformWindow.RequestFrame()`. The window's display link (`-[NSView displayLinkWithTarget:selector:]`,
   macOS 14+) is unpaused. It is paused again in its first callback, so an idle window costs no frames and no CPU.
2. **Build (CPU, managed).** On the next vsync the display link calls `OnRequestFrame`; the core runs render → layout → prepaint →
   paint and fills a `Scene`: quads, shadows, underlines, monochrome sprites (glyphs), polychrome sprites (emoji/images), each with a draw
   order and a content mask. New glyphs are rasterized by CoreText on the CPU (A8 for text, BGRA premultiplied for color emoji) and uploaded
   into the atlas (below).
3. **Batch (CPU, managed).** `SceneSubmit` merges the primitive lists in paint order into batches of one kind (and one atlas texture for sprites),
   without allocating. Each batch is a contiguous run of structs exactly as the C# `Primitives.cs` defines them (packed 4-byte fields;
   sizes Quad 136, Shadow 72, Underline 64, Mono 88, Poly 96 bytes, checked at startup on both sides).
4. **Copy (CPU, native).** The shim copies all batches into one shared-storage `MTLBuffer` (256-byte aligned regions). There are 3 such
   buffers per window, used round-robin and guarded by a semaphore, so the CPU never writes a buffer the GPU is still reading.
5. **Encode (CPU, native).** The main render pass writes to the drawable from `CAMetalLayer nextDrawable` (BGRA8Unorm, sRGB colorspace).
   Frames with paths first run a 4× MSAA coverage pass.
   The pass clears to `Scene.ClearColor`, then for each batch: bind the pipeline, bind the instance buffer region (and the atlas texture),
   draw an instanced 4-vertex triangle strip (one instance per primitive).
6. **GPU work (our commands).** Vertex shaders place each unit quad at the primitive's bounds (device pixels, scaled by the window's backing
   scale) and pass the instance id flat to the fragment shader, which reads the primitive and computes coverage:
   - quads: signed distance to a rounded rectangle with per-corner radii, per-side border widths, solid or dashed borders, solid or 2-stop
     linear gradient backgrounds; the border is drawn over the background;
   - shadows: Gaussian blur of a rounded rectangle (closed form along x with `erf`, 6-sample integration along y, clamped to the shape);
   - underlines: straight or wavy (sine) lines with anti-aliased edges;
   - monochrome sprites: alpha from the R8 atlas texture × the glyph color;
   - polychrome sprites: premultiplied BGRA from the atlas, with opacity, grayscale and rounded-corner clipping.
   Every fragment shader also clips to the primitive's content mask (and discards outside it). Output is premultiplied alpha; blending is
   `ONE, ONE_MINUS_SRC_ALPHA`. All shaders are compiled offline at build time (`xcrun metal` → `.metallib`) and embedded in the binary;
   compiling the embedded source at runtime is only a fallback (the `GPX_DEBUG=1` diagnostics line says which one ran).
7. **Present.** `[commandBuffer presentDrawable:]`, commit. During a live resize the layer uses `presentsWithTransaction` and the frame is
   committed, scheduled and presented synchronously inside the resize callback, so content and window frame change together.
8. **Compositor (system).** WindowServer/Core Animation composites the presented `CAMetalLayer` contents with the window frame, titlebar,
   shadow and other windows. We do not draw the titlebar, window shadow or rounded window corners; those are AppKit/WindowServer.

Completion and presentation are reported asynchronously: the command buffer's completed handler records GPU time
(`GPUEndTime − GPUStartTime`) and the drawable's presented handler records `presentedTime`; both feed the per-window timing ring
(internal; read it through the `GPX_FRAME` / `GPX_PRESENTED` trace lines).

## Atlas

- Packing runs in C# (`MetalAtlas`, skyline bottom-left with a 1 px gap) on 1024×1024 textures: R8 for monochrome glyphs, BGRA8 for
  polychrome sprites. Pixels are uploaded with `replaceRegion` into shared-storage textures.
- When no existing page can fit a tile, the atlas allocates a new texture. Oversized tiles get dedicated textures.
- `GetOrInsertWith(key, build)` caches by key, including empty results such as space glyphs. A glyph can be rasterized again after eviction.
- Before adding a cached page that would exceed the 16 MiB soft budget, `AtlasPageBudget` drops warm references and collects released tiles.
  Heavy pressure can also trigger emergency collection. `MetalAtlas` releases the texture when its last tile goes away. Live leases keep
  their tiles resident, so the atlas can exceed the budget.
- Glyph variants: 4 subpixel x positions (¼ px), raster bounds with a 1 px margin.

A renderer registered through `Renderers.Register` owns its atlas. Out-of-tree atlases do not participate in the built-in tile
collection or frame-image residency hooks, so manage their texture lifetime and memory budget in the renderer.

### Atlas budgets and pressure diagnostics

These limits apply to every renderer, not only Metal.

Set `GPX_DIAG=1` to log each blocking emergency collection to standard error. The `emergency full GC #` counter is per atlas instance and excludes background requests.
The native (Wgpu and Metal) soft budget is 16 MiB per atlas. `Gpx.Atlas.NativeEmergencyBudgetBytes` in the application's `runtimeconfig.json` `configProperties` sets the emergency ceiling in bytes; the default and minimum are 83,886,080 bytes (80 MiB: one maximum-sized Wgpu BGRA page plus the soft budget). Integers below the minimum are clamped; missing or invalid values use the default. The ceiling applies to already-resident bytes, not the incoming page. After an emergency, the next one waits until residency grows 64 MiB (four times the soft budget) above the lowest point seen since, so the background collector can catch up. This margin applies whether that low point is below or above the ceiling. Live leases are never evicted to meet these limits.
The headless managed policy is independent: it requests background collection above 8,192 tiles and uses `Gpx.Atlas.ManagedEmergencyTileLimit` for the emergency ceiling (default 65,536 tiles; missing, invalid and below-8,192 values use the default).

Custom `IPlatformAtlas` implementations with a finite texture limit should override `MaxTileSize` with the largest insertable edge, after subtracting their packing gap. Existing implementations need no change: the default is `int.MaxValue`. `Window.PaintImage` fits uploads to that edge without changing the layout bounds or the decoded source.

Wgpu and Metal use dedicated rectangular textures when either padded tile dimension exceeds the 1024-pixel shared-page size. Each dedicated texture has one padding texel per dimension. Page accounting uses both dimensions and the texture's bytes per pixel.

For `Window.PaintImage` sources of at least 512 × 512 pixels by area, Wgpu and Metal use dedicated pages owned by prepared renderer frames. A cached view or saved scene keeps an upload snapshot, not a GPU page; drawing it again re-uploads the pixels if needed. The renderer releases a page after its last prepared frame drops the image. These known-live pages are separate from the GC-based budget, which still applies to raw `GetOrInsertWith` and `Insert` tiles and to glyphs. The frame path does not cap the total size of simultaneously visible images or snapshots retained by saved scenes.

The software atlas limits each `Window.PaintImage` upload to 8 MiB and avoids keeping more source pixels than the displayed bounds need. An image tile that leaves the presented scene leaves the active lookup, even if a saved scene still holds its pixels. The budget does not cap decoded data, the total of simultaneously visible images, or caller-retained scene copies.

## CoreGraphics lane (CPU)

The same batches are replayed with CoreGraphics into a bitmap: rounded-rect paths, gradient fills, borders and dashes as strokes, shadows via
CG's shadow (drawn offset off-canvas), glyphs as image masks from the same atlas tiles (read back from the Metal textures when a Metal device
exists), emoji as images. The bitmap becomes the contents of a plain `CALayer`. Everything except compositing runs on the CPU;
`RendererInfo.IsSoftware` is true. Pixels agree with the Metal lane within small tolerances (tested), not exactly.

## Offscreen rendering and capture

- The internal `OffscreenRenderer.RenderMetal(scene)` (used by the repo's parity tests) runs the real pipelines into an offscreen `MTLTexture` and reads it back (straight-alpha RGBA);
  `RenderCoreGraphics(scene)` does the same on the CPU. `NativeRendererFactory.CreateOffscreen` wraps both as `IRenderer` for parity tests.
- `Window.CaptureFrame()` (the internal `IPlatformWindow.CaptureFrame()`) on a Mac window re-encodes the last frame's instance data into a fresh drawable plus a texture it can read back, presents it,
  and waits for completion. It needs no screen-recording permission because it reads our own textures, not the screen.

## What costs what

| Work | Where |
|---|---|
| Layout, paint, scene building, batching | CPU, managed (main thread) |
| Text shaping, glyph rasterization | CPU, CoreText (cached per font/glyph/size/subpixel variant) |
| Buffer copy, command encoding | CPU, native (shim); reported per frame as `cpu_ms` (`GPX_FRAME`) |
| Coverage, SDFs, blur, blending, clipping | GPU, our Metal shaders |
| Window compositing, titlebar, window shadow | WindowServer / Core Animation |

## App surfaces (CPU uploads and GPU producers)
The contract is `ISurfaceHost` in `src/Gpx/Platform/Surface.cs` and `SurfaceSprite`.
- **Who implements it.** Built-in lanes: `IPlatformWindow.SurfaceHost` on a Mac window is the internal `MetalSurfaceHost` (src/Gpx.Platform.Mac/Rendering/MetalSurfaceHost.cs).
  On the external (wgpu) lane it is whatever the factory's IRenderer implements, or null; the core then reports `SurfaceStatus.Unsupported`.
  Offscreen: the internal `NativeOffscreenRenderer` and `OffscreenRenderer.Surfaces` implement it too. `RendererInfo.Driver` names the surface path.
- **Upload** (`gpx_surface_upload`, native/src/gpx_surface.m): straight-alpha RGBA8, top-down, copied during the call. Each upload creates a fresh
  `MTLTexture` (RGBA8Unorm, shared storage, `replaceRegion`). Frames already encoded keep the old texture alive because Metal retains it,
  so nothing waits and nothing is overwritten while the GPU reads it. An upload with a generation lower than or equal to the stored one is ignored.
  The host also keeps an `NSData` copy of the pixels for the CoreGraphics lane.
- **Draw (metal).** Pipeline 6, `surface_vertex`/`surface_fragment` (native/shaders/gpx.metal): one instanced quad per sprite, its own texture bound,
  linear sampling stretched to `Bounds`, content-mask clip, rounded-rect SDF like quads, `× Opacity`, output premultiplied. Sprites keep paint
  order with the other primitives because SceneSubmit merges them into the same batch sequence.
- **Draw (CoreGraphics).** `draw_surface` in native/src/gpx_cg.m makes a CGImage (`kCGImageAlphaLast`) from the CPU copy, clips to mask + rounded rect,
  draws with alpha = opacity. Metal vs CG mean difference on the test scene is under 6/255.
- **Unknown id or no upload yet:** nothing is drawn; `MacTestDiagnostics.Counters().SurfaceSpritesSkipped` counts it. Also counted:
  `SurfacesLive`, `SurfaceUploads`, `SurfaceSpritesDrawn`.
- **Destroy:** `DestroySurface(id)` drops the entry (textures still used by in-flight frames are freed when those finish); window dispose
  disposes the host. Upload after dispose throws ObjectDisposedException.
- **Cost:** one texture allocation + copy per upload (a 1000×600 surface is 2.4 MB per frame) and one draw call per sprite. Fine for charts,
  previews and video-rate small surfaces. A producer that can render directly into a Metal texture can use a native target instead.
- Tests: Render.Tests `surface/*` (7 tests: metal composite, CG agreement, generations/opacity, unknown id, resize + 200 create/destroy cycles,
  IRenderer adapter, window capture).

### GPU producers on Metal
Contract: `INativeSurfaceHost` / `INativeSurfaceTarget` (src/Gpx/Platform/Surface.cs). `MetalSurfaceHost` implements it on the Metal lane
(and `NativeOffscreenRenderer` on its Metal lane); `CreateNativeTarget` returns a `MetalSurfaceTarget` (src/Gpx.Platform.Mac/Rendering/MetalSurfaceTarget.cs).
Apps get it through `SurfaceSource.TryCreateNativeTarget(out reason)` and cast it.
- **What the producer gets.** `Device` (id<MTLDevice>), `Queue` (the renderer's own id<MTLCommandQueue>), `Texture` (id<MTLTexture>,
  `MTLPixelFormatRGBA8Unorm`, private storage, usage render target + shader read/write, fixed `Size` in device px). Content is
  **premultiplied** alpha (the surface shader gets a per-draw flag; CPU uploads stay straight alpha). Same convention as the wgpu target.
- **Sync model: single-queue ordering, no MTLSharedEvent.** The producer encodes into `Texture` with command buffers from `Queue` (any thread),
  commits them, then calls `Present(generation)` (or `SurfaceSource.PresentNative(target)`). Work committed to the queue before Present runs
  before any frame the renderer commits afterwards; Metal's hazard tracking (tracked resources, one queue) orders the producer's next write after
  a frame that samples the texture, so a frame never samples a half-written texture. Work on another queue is **not** synchronized: use `Queue`.
  There is one texture per target: a producer that commits a newer frame before the window draws may show it under the older generation (newest wins).
- **Generations** are shared with CPU uploads per id: `Present` returns false unless its generation is newer than the last upload/present,
  and a later upload with a newer generation replaces the GPU content (and vice versa). Counters: `NativeTargetsCreated`, `NativePresents`.
- **Lifetime.** A new target for the same id, `DestroySurface(id)`, host disposal (window close) make `IsValid` false and `Present` return false.
  The target retains its device/queue/texture until `Dispose`, so a producer thread never sees a dangling handle. Present/Dispose are
  thread-safe (lock per target; the host's entry table is `@synchronized`, entry content properties are atomic).
- **Not supported:** the CoreGraphics lane (no device: `CreateNativeTarget` → null and core reports the reason); the CG replay does not read GPU
  targets back (sprite skipped, counted). No cross-process sharing and **no zero-copy claim** for external sources: an IOSurface/CVPixelBuffer
  from a decoder still needs the producer's own blit or render pass into `Texture`.
- Tests: Render.Tests `surface/GPU target: …` (4: present + shared generations + premultiplied, stretch/clip/rounded, lifetime/invalidations,
  producer thread vs main-thread rendering) and `surface-core/GPU producer through SurfaceSource on a Metal window` (real core, PresentNative
  → paint-only frame → pixels in the window's frame). The test producer is `MetalSurfaceTarget.DebugClear` (a clear pass committed on `Queue`).

## SVG transformations
`MacPlatform.Images.cs` overrides `IPlatformBackend.RasterizeSvg(svg, size, unitToOutput)`. The NSImage is
drawn with `unitToOutput` as the CoreGraphics CTM (y flipped, drawing rect = the lengths the unit axes map to), so rotation/scale/translation are
applied to the vectors, not to a bitmap. It renders at 4× supersampling (2× / 1× when the buffer would pass 16 Mpx) and box-filters down in
premultiplied space: CoreGraphics antialiases each shape's edges on its own, which leaves a seam between abutting shapes at 1×; at 4× the seam
mostly averages out. Measured on the 45° test (Render.Tests `image/SVG transform: …`): mean alpha error against an 8× reference 0.043/255,
versus 0.394/255 for the interface's software default (render, then bilinear resample). The sprite stays an axis-aligned MonochromeSprite
whose tile covers the rotated bounds (core computes the tile size).

## Paths
A `PathPrimitive` is a list of triangles (`Scene.PathVertices`) plus a Background. Each triangle adds +1 or −1 (its orientation in y-down
device space) wherever it covers, except outside a curve (Loop-Blinn: `s² − t > 0`); a pixel is filled where the sum is not 0 (non-zero rule).
- **Metal**: before the main pass, the frame's command buffer runs one extra render pass. Each path gets its own region (its bounds ∩ content
  mask ∩ viewport) shelf-packed into a 4× MSAA R16Float texture; its triangles are drawn there with additive blending, one fragment per sample.
  In the main pass a path is one quad at its paint order: coverage = share of the pixel's 4 samples with non-zero winding, times the Background.
  Separate regions mean overlapping paths never add up their windings. Cost: one extra pass and one transient texture per frame with paths.
- **CoreGraphics**: the same windings are counted on the CPU at the same 4 sample positions, turned into an 8-bit mask and used as a clip.
- More than 16384 rows of packed regions in one frame: the remaining paths are skipped (counted), never drawn as something else.

## Inset shadows and pattern backgrounds (style #7/#8)
- `InsetShadow` has its own pipeline: alpha = coverage(element rounded rect) × (1 − blurred coverage(hole)), with the drop-shadow blur.
- Background kinds for quads and paths: 0 solid, 1 sRGB gradient, 2 slash stripes, 3 checkerboard, 4 Oklab gradient. All are evaluated in
  the fragment shader (`background_at`). The CoreGraphics lane draws kinds 2–4 from a per-pixel CPU image with the same formulas.

## Limits (v0.1)

- No opacity layers.
- The atlas budget is soft. Pages with live tiles cannot be reclaimed.
- The main pass uses analytic anti-aliasing for shapes such as rounded rectangles; paths use the separate 4× MSAA coverage pass.
- Shadows are approximations (y integration with 6 samples); they match the CoreGraphics lane within tolerance, not exactly.

## Diagnostics

`GPX_DEBUG=1` prints the platform diagnostics (device, GPU family, shader library, ABI, macOS, displays). `GPX_TRACE_STARTUP=1` /
`GPX_TRACE_FRAMES=1` print first-present and per-frame timing lines. `Gpx.Platform.Mac.Testing.MacTestDiagnostics.Counters()` gives live native objects and per-handler
input counts. `GPX_RENDERER=cg` is the quickest way to tell a GPU problem from a scene problem.
