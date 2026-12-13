# Rendering on macOS

How a Gpx frame becomes pixels on macOS: our own GPU commands, CPU work, and what the system compositor does. Behavior follows GPUI's
`gpui_macos` renderer (`crates/gpui/src/platform/mac/metal_renderer.rs`, `shaders.metal`, `metal_atlas.rs`, `window.rs`), read as a
reference. The Metal and WGSL shaders are written for this project; they share entry-point names, the published sRGB and Oklab
constants and a few boilerplate lines with upstream's shaders (see [Security and rights](SECURITY-AND-RIGHTS.md)).

## Renderer lanes

| Lane | Selected by | Status | Used for |
|---|---|---|---|
| **metal** (built in, this doc) | Auto when built-in Metal is available, `GPX_RENDERER=metal`, `WindowOptions.Renderer = Metal`, or fallback when explicit Wgpu cannot start | default macOS renderer | primary macOS rendering, reference pixels, parity tests |
| **wgpu** (`src/Gpx.Renderer.Wgpu`) | `GPX_RENDERER=wgpu`, `WindowOptions.Renderer = Wgpu`, or Auto when built-in Metal is unavailable and a `"wgpu"` factory is registered | optional cross-platform renderer | the same scene on Metal/Vulkan/DX12, wgpu surface producers |
| **coregraphics** (built in) | `GPX_RENDERER=cg`, or when CoreGraphics is configured on the platform | CPU fallback | CPU reference pixels |

Precedence: `GPX_RENDERER` > `WindowOptions.Renderer` > Auto; `GPX_RENDERER=auto` selects Auto even if the window asks for Wgpu. On macOS,
Auto picks built-in Metal when available and falls back to a registered `"wgpu"` factory only when built-in Metal is unavailable. With
explicit Wgpu, the window falls back to built-in Metal if wgpu is missing, incompatible, rejected by platform preflight or throws during
startup, provided the window can safely use it. Every explicit request that falls back prints the request, reason and actual renderer
to stderr. CPU aliases select a CPU renderer directly and are not fallbacks. A per-window Metal request falls back to software on
Windows and Linux, or to CoreGraphics if macOS cannot select built-in Metal. On macOS, explicit wgpu does not need the built-in Metal
context; a window created for an external renderer can switch to built-in Metal but not to CoreGraphics, and if it cannot switch,
opening fails with the original startup error. Any other registered factory name in `GPX_RENDERER` is strict and never falls back.
`Window.RendererInfo` says which lane draws a window; `GPX_DIAG=1` prints it once as JSON. Text shaping, glyph rasterization
(CoreText) and IME always stay in the macOS platform.

## One frame, step by step (metal lane)

1. **Request.** `IPlatformWindow.RequestFrame()` unpauses the window's display link (`-[NSView displayLinkWithTarget:selector:]`,
   macOS 14+), which pauses again in its first callback, so an idle window costs no frames and no CPU.
2. **Build (CPU, managed).** On the next vsync `OnRequestFrame` runs render → layout → prepaint → paint into a `Scene`: quads,
   shadows, underlines, monochrome sprites (glyphs) and polychrome sprites (emoji/images), each with a draw order and content mask. New
   glyphs are rasterized by CoreText (A8 text, BGRA premultiplied emoji; cached per font/glyph/size/subpixel variant) and uploaded into
   the atlas.
3. **Batch (CPU, managed).** `SceneSubmit` merges the lists in paint order into batches of one kind (and one atlas texture), without
   allocating. Each batch is a run of the structs in `Primitives.cs` (packed 4-byte fields; Quad 136, Shadow 72, Underline 64, Mono 88,
   Poly 96 bytes, checked at startup on both sides).
4. **Copy (CPU, native).** The shim copies all batches into one shared-storage `MTLBuffer` (256-byte aligned regions); 3 buffers per
   window, round-robin behind a semaphore, so the CPU never writes a buffer the GPU still reads.
5. **Encode (CPU, native).** The render pass targets the `CAMetalLayer nextDrawable` (BGRA8Unorm, sRGB colorspace); frames with paths
   first run a 4× MSAA coverage pass. The pass clears to `Scene.ClearColor`, then per batch binds the pipeline, instance buffer region
   (and atlas texture) and draws an instanced 4-vertex triangle strip.
6. **GPU work.** Vertex shaders place each unit quad at the primitive's bounds (device pixels); the fragment shader computes coverage:
   - quads: rounded-rect SDF with per-corner radii, per-side borders, solid or dashed borders, solid or 2-stop linear gradient
     backgrounds, border over background;
   - shadows: Gaussian blur of a rounded rect (closed form along x with `erf`, 6 samples along y);
   - underlines: straight or wavy (sine), anti-aliased;
   - monochrome sprites: R8 atlas alpha × glyph color; polychrome sprites: premultiplied BGRA with opacity, grayscale and rounded
     corners.

   Every fragment shader clips to the content mask. Output is premultiplied; blending is `ONE, ONE_MINUS_SRC_ALPHA`. Shaders are
   compiled offline (`xcrun metal` → `.metallib`) and embedded; compiling the embedded source at runtime is only a fallback (the
   `GPX_DEBUG=1` diagnostics line says which ran).
7. **Present.** `[commandBuffer presentDrawable:]`, commit. During live resize the layer uses `presentsWithTransaction` and the frame
   is committed and presented synchronously in the resize callback, so content and frame change together.
8. **Compositor.** WindowServer/Core Animation composites the layer with the window frame, titlebar, shadow, rounded window
   corners and other windows; Gpx draws none of those.

The command buffer's completed handler records GPU time (`GPUEndTime − GPUStartTime`) and the drawable's presented handler records
`presentedTime`, feeding an internal per-window timing ring (read via the `GPX_FRAME` / `GPX_PRESENTED` trace lines). Layout, paint
and batching run on the main thread; buffer copy and encoding are reported per frame as `cpu_ms` (`GPX_FRAME`).

## Atlas

- Packing runs in C# (`MetalAtlas`, skyline bottom-left with a 1 px gap) on 1024×1024 textures: R8 for glyphs, BGRA8 for polychrome
  sprites, uploaded with `replaceRegion` into shared-storage textures. A tile that fits no page gets a new texture; oversized tiles get
  dedicated textures.
- `GetOrInsertWith(key, build)` caches by key, including empty results such as space glyphs; a glyph can be rasterized again after
  eviction. Glyph variants: 4 subpixel x positions (¼ px), raster bounds with a 1 px margin.
- Before adding a page that would exceed the 16 MiB soft budget, `AtlasPageBudget` drops warm references and collects released tiles;
  heavy pressure can trigger emergency collection. `MetalAtlas` releases a texture when its last tile goes away. Live leases keep their
  tiles, so the atlas can exceed the budget.

A renderer registered through `Renderers.Register` owns its atlas; out-of-tree atlases do not take part in the built-in tile collection
or frame-image residency hooks, so manage their texture lifetime and memory budget in the renderer.

### Atlas budgets and pressure diagnostics

These limits apply to every renderer, not only Metal. `GPX_DIAG=1` logs each blocking emergency collection to stderr; the `emergency full GC #` counter is per atlas and excludes background requests.

The native (Wgpu and Metal) soft budget is 16 MiB per atlas. `Gpx.Atlas.NativeEmergencyBudgetBytes` in `runtimeconfig.json` `configProperties` sets the emergency ceiling in bytes; default and minimum 83,886,080 (80 MiB: one maximum-sized Wgpu BGRA page plus the soft budget). Lower integers are clamped; missing or invalid values use the default. The ceiling applies to resident bytes, not the incoming page. After an emergency, the next waits until residency grows 64 MiB above the lowest point since, so background collection can catch up, whether that point is below or above the ceiling. Live leases are never evicted.

The headless managed policy requests background collection above 8,192 tiles; `Gpx.Atlas.ManagedEmergencyTileLimit` sets its emergency ceiling (default 65,536; missing, invalid and below-8,192 values use the default).

Custom `IPlatformAtlas` implementations with a finite texture limit should override `MaxTileSize` with the largest insertable edge after their packing gap (default `int.MaxValue`, no change needed otherwise). `Window.PaintImage` fits uploads to that edge without changing layout bounds or the decoded source.

Wgpu and Metal use dedicated rectangular textures when a padded tile dimension exceeds the 1024-pixel page, with one padding texel per dimension. Page accounting uses both dimensions and bytes per pixel.

The [image tile cache](PERFORMANCE.md#image-tile-cache) holds a lease on each cached packed image, separate from the glyph warm set. Eviction releases that lease. A packed page can be reclaimed once all its leases are gone and the atlas collects it. On wgpu, Metal and D3D11, `Window.PaintImage` sources of at least 512 × 512 pixels by area get dedicated pages outside the GC-based page budget. The last prepared frame or cache entry to drop a dedicated page releases it. A saved scene can still upload its pixel snapshot again. The cache keeps that snapshot while it holds the page, so large images may also cost CPU memory beyond the decoded cache.

The software atlas limits each `Window.PaintImage` upload to 8 MiB and keeps no more source pixels than the displayed bounds need. Offscreen tiles stay in the active lookup until eviction. Saved scenes keep their own leases and can draw even after eviction.

## CoreGraphics lane (CPU)

The same batches are replayed with CoreGraphics into a bitmap: rounded-rect paths, gradient fills, borders and dashes as strokes,
shadows via CG's shadow (drawn offset off-canvas), glyphs as image masks from the same atlas tiles (read back from Metal textures when a
device exists), emoji as images. The bitmap is the contents of a plain `CALayer`. Everything except compositing runs on the CPU and
`RendererInfo.IsSoftware` is true. Pixels match the Metal lane within small tested tolerances, not exactly.

## Offscreen rendering and capture

- The internal `OffscreenRenderer.RenderMetal(scene)` runs the real pipelines into an offscreen `MTLTexture` and reads it back
  (straight-alpha RGBA); `RenderCoreGraphics(scene)` does the same on the CPU. `NativeRendererFactory.CreateOffscreen` wraps both as
  `IRenderer` for parity tests.
- `Window.CaptureFrame()` (internal `IPlatformWindow.CaptureFrame()`) re-encodes the last frame into a fresh drawable plus a readable
  texture, presents and waits. It reads our own textures, so it needs no screen-recording permission.

## App surfaces (CPU uploads and GPU producers)
The contract is `ISurfaceHost` in `src/Gpx/Platform/Surface.cs` and `SurfaceSprite`.
- **Who implements it.** On a Mac window `IPlatformWindow.SurfaceHost` is the internal `MetalSurfaceHost`
  (src/Gpx.Platform.Mac/Rendering/MetalSurfaceHost.cs); on the external (wgpu) lane it is whatever the factory's IRenderer implements,
  or null (`SurfaceStatus.Unsupported`). Offscreen, `NativeOffscreenRenderer` and `OffscreenRenderer.Surfaces` implement it.
  `RendererInfo.Driver` names the surface path.
- **Upload** (`gpx_surface_upload`, native/src/gpx_surface.m): straight-alpha RGBA8, top-down, copied during the call into a fresh
  `MTLTexture` (RGBA8Unorm, shared storage, `replaceRegion`). Frames already encoded keep the old texture alive, so nothing waits or is
  overwritten. A generation lower than or equal to the stored one is ignored. The host keeps an `NSData` copy for the CoreGraphics lane.
- **Draw (metal).** Pipeline 6, `surface_vertex`/`surface_fragment` (native/shaders/gpx.metal): one instanced quad per sprite with its
  own texture, linear sampling stretched to `Bounds`, content-mask clip, rounded-rect SDF, `× Opacity`, premultiplied output, in paint
  order with the other primitives.
- **Draw (CoreGraphics).** `draw_surface` (native/src/gpx_cg.m) draws a CGImage (`kCGImageAlphaLast`) from the CPU copy, clipped to
  mask + rounded rect, alpha = opacity. Metal vs CG mean difference on the test scene is under 6/255.
- **Unknown id or no upload yet:** nothing is drawn. `MacTestDiagnostics.Counters()` counts `SurfaceSpritesSkipped`, `SurfacesLive`,
  `SurfaceUploads`, `SurfaceSpritesDrawn`.
- **Destroy:** `DestroySurface(id)` drops the entry (in-flight textures are freed when their frames finish); window dispose disposes the
  host; upload after dispose throws ObjectDisposedException.
- **Cost:** one texture allocation + copy per upload (1000×600 is 2.4 MB per frame) and one draw call per sprite: fine for charts,
  previews and small video-rate surfaces. A producer that can render into a Metal texture can use a native target instead.
- Tests: Render.Tests `surface/*` (7).

### GPU producers on Metal
`INativeSurfaceHost` / `INativeSurfaceTarget` (src/Gpx/Platform/Surface.cs) are implemented by `MetalSurfaceHost` (and
`NativeOffscreenRenderer` on its Metal lane); `CreateNativeTarget` returns a `MetalSurfaceTarget`
(src/Gpx.Platform.Mac/Rendering/MetalSurfaceTarget.cs). Apps get it via `SurfaceSource.TryCreateNativeTarget(out reason)` and cast it.
- **What the producer gets.** `Device` (id<MTLDevice>), `Queue` (the renderer's id<MTLCommandQueue>), `Texture` (id<MTLTexture>,
  `MTLPixelFormatRGBA8Unorm`, private storage, render target + shader read/write, fixed `Size` in device px). Content is
  **premultiplied** (CPU uploads stay straight alpha), as in the wgpu target.
- **Sync: single-queue ordering, no MTLSharedEvent.** The producer encodes into `Texture` with command buffers from `Queue` (any
  thread), commits, then calls `Present(generation)` (or `SurfaceSource.PresentNative(target)`). Work committed before Present runs
  before later frames, and Metal's hazard tracking orders the producer's next write after a frame that samples the texture, so a frame
  never samples a half-written texture. Work on another queue is **not** synchronized. One texture per target: a newer frame committed
  before the window draws may show under the older generation (newest wins).
- **Generations** are shared with CPU uploads per id: `Present` returns false unless its generation is newer; a newer upload replaces
  GPU content and vice versa. Counters: `NativeTargetsCreated`, `NativePresents`.
- **Lifetime.** A new target for the id, `DestroySurface(id)` or host disposal make `IsValid` false and `Present` return false. The
  target retains device/queue/texture until `Dispose`, so a producer never sees a dangling handle. Present/Dispose are thread-safe (lock
  per target; `@synchronized` entry table, atomic entry properties).
- **Not supported:** the CoreGraphics lane (`CreateNativeTarget` → null with a reason; the CG replay skips GPU targets and counts
  them), cross-process sharing, and **zero-copy** for external sources: an IOSurface/CVPixelBuffer still needs the producer's own blit
  or render pass into `Texture`.
- Tests: Render.Tests `surface/GPU target: …` (4) and `surface-core/GPU producer through SurfaceSource on a Metal window`; the test
  producer is `MetalSurfaceTarget.DebugClear` (a clear pass committed on `Queue`).

## SVG transformations
`MacPlatform.Images.cs` overrides `IPlatformBackend.RasterizeSvg(svg, size, unitToOutput)`: the NSImage is drawn with `unitToOutput`
as the CTM (y flipped), so rotation/scale/translation apply to the vectors, not a bitmap. It renders at 4× supersampling (2× / 1× when
the buffer would pass 16 Mpx) and box-filters down in premultiplied space, which hides most seams CoreGraphics leaves between abutting
shapes at 1×. On the 45° test (`image/SVG transform: …`) mean alpha error against an 8× reference is 0.043/255, versus 0.394/255 for
the interface's software default (render, then bilinear resample). The sprite stays an axis-aligned MonochromeSprite whose tile
covers the rotated bounds.

## Paths
A `PathPrimitive` is a list of triangles (`Scene.PathVertices`) plus a Background. Each triangle adds +1 or −1 (its orientation in
y-down device space) where it covers, except outside a curve (Loop-Blinn: `s² − t > 0`); a pixel is filled where the sum is not 0.
- **Metal**: an extra render pass before the main pass shelf-packs one region per path (bounds ∩ content mask ∩ viewport) into a 4×
  MSAA R16Float texture and draws its triangles with additive blending, one fragment per sample. In the main pass a path is one quad:
  coverage = share of the 4 samples with non-zero winding, times the Background. Separate regions keep overlapping paths' windings
  apart. Cost: one extra pass and one transient texture per frame with paths.
- **CoreGraphics**: the same windings counted on the CPU at the same 4 sample positions, turned into an 8-bit mask used as a clip.
- More than 16384 rows of packed regions in one frame: the remaining paths are skipped (counted), never drawn as something else.

## Inset shadows and pattern backgrounds
- `InsetShadow` has its own pipeline: alpha = coverage(element rounded rect) × (1 − blurred coverage(hole)), with the drop-shadow blur.
- Background kinds for quads and paths: 0 solid, 1 sRGB gradient, 2 slash stripes, 3 checkerboard, 4 Oklab gradient, evaluated in the
  fragment shader (`background_at`). The CoreGraphics lane draws kinds 2–4 from a per-pixel CPU image with the same formulas.

## Limits

- No opacity layers. The atlas budget is soft; pages with live tiles cannot be reclaimed.
- The main pass uses analytic anti-aliasing (e.g. rounded rects); paths use the separate 4× MSAA coverage pass.
- Shadows approximate (6 y samples) and match the CoreGraphics lane within tolerance, not exactly.

## Diagnostics

`GPX_DEBUG=1` prints the platform diagnostics (device, GPU family, shader library, ABI, macOS, displays). `GPX_TRACE_STARTUP=1` /
`GPX_TRACE_FRAMES=1` print first-present and per-frame timing lines; `GPX_TRACE_LONG_FRAMES=1` splits each slow frame's time by phase
([Long frames](PERFORMANCE.md#long-frames)). `Gpx.Platform.Mac.Testing.MacTestDiagnostics.Counters()` gives
live native objects and per-handler input counts. `GPX_RENDERER=cg` is the quickest way to tell a GPU problem from a scene problem.
