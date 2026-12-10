# wgpu renderer (Gpx.Renderer.Wgpu)

The hardware Metal backend was verified on macOS arm64. See [platform verification](PLATFORMS.md) for Windows and Linux coverage.
This renderer draws the same scene primitives as Gpx's Metal renderer. It is not a port of GPUI's renderers and claims no parity
with Zed beyond the tests below.

## 1. What it is
`src/Gpx.Renderer.Wgpu` renders a Gpx `Scene` with wgpu, through a hand-written C binding to the official **wgpu-native** release.
It runs under Native AOT: no reflection, no runtime marshalling. With `Renderers.Register(new WgpuRendererFactory())` it is the
**default** window renderer on macOS (`MacWindow` picks a registered, supported "wgpu" factory for `RendererPreference.Auto`).
`GPX_RENDERER=metal` (or `cg`) still selects the built-in lanes, and if wgpu fails to start under Auto, MacWindow falls back to Metal
with a stderr line.
The public types are `WgpuRendererFactory` and `WgpuSurfaceTarget` (the GPU producer target, section 8). `WgpuRenderer` and the
renderer and surface-host contracts it implements (`IRenderer`, `ISurfaceHost`, `INativeSurfaceHost`, `IPresentGatedRenderer`) are
internal. Apps read the result through `Window.RendererInfo`.

## 2. Pin and provenance
- **wgpu-native v29.0.1.1**: https://github.com/gfx-rs/wgpu-native, tag `v29.0.1.1`, commit `6aed50955d934ac36049ba8d002034841633ae02`.
- Assets are official GitHub release zips. SHA-256 values are the digests GitHub publishes for each asset; `native/wgpu/fetch.sh`
  recomputes them and refuses on a mismatch:

| rid | asset | sha256 |
|---|---|---|
| osx-arm64 | wgpu-macos-aarch64-release.zip | a5797a37b1adf720bcd5dcffb291edbbd5b7b14be0a3874c28e6393a655a7a3e |
| osx-x64 | wgpu-macos-x86_64-release.zip | 8e2f7378548ddd0e2cf21e7d864dda46e953f0af724855a33778b85ead206d41 |
| win-x64 | wgpu-windows-x86_64-msvc-release.zip | 7e67d7445c42aeb85e30f88930fd8d7d83ee769e3390aeb1ada75ebf3cf78132 |
| win-arm64 | wgpu-windows-aarch64-msvc-release.zip | 4a876421a8c1e5fe72f849b3722214280fe485cb1c56f77f8b0c82414be5b29f |
| linux-x64 | wgpu-linux-x86_64-release.zip | 95a4d90c071005a98d03eab348beaa6b07e16eb00d1dcdb9f8348f75eb97ec5a |

- `native/wgpu/fetch.sh [rid…]` (default: host rid): disk guard (≥ 30 GiB free), `curl --proto =https --tlsv1.2`, SHA-256 check,
  unzip into `.tools/wgpu-native/v29.0.1.1/<rid>/`, a check that the release contains `include/webgpu/{webgpu.h,wgpu.h}`, and a
  `.verified` marker. The checkout has no copy of these headers; the zip's SHA-256 pins them. `./gx bootstrap` runs it and
  `./gx doctor` reports it.
- macOS arm64 files: `libwgpu_native.a` (34,356,312 B, sha256 7d8b688a…; statically linked into AOT apps) and
  `libwgpu_native.dylib` (6,933,424 B, sha256 e72e8f17…; JIT/dev runs only).
- Not built from source: no Rust toolchain on this machine, by rule.

## 3. Licenses
wgpu-native is MIT OR Apache-2.0 (texts in `native/wgpu/licenses/`). webgpu.h is BSD-3-Clause. The Rust crates linked into the
static library are all permissive (MIT, Apache-2.0, BSD-2/3, ISC, Zlib, CC0, Unlicense, Unicode-3.0). The per-crate inventory is
`native/wgpu/LICENSES-inventory.md` (139 crates from the tag's Cargo.lock, a superset of what is linked). See also
[Third-party notices](../THIRD_PARTY_NOTICES.md).

## 4. ABI validation
`native/wgpu/abi_probe.c` prints the size and alignment of about 60 C structs used by the binding, every field offset, and the enum
values the binding uses, compiled with `xcrun clang -std=c11 -Wall -Werror` against the pinned release headers in
`.tools/wgpu-native/<tag>/<rid>/include`. On macOS the test project builds and runs it (target `GpxWgpuAbiProbe`; the build stops
with a `native/wgpu/fetch.sh <rid>` hint when the headers are not fetched; `GpxWgpuAbiProbePublish` copies the output into AOT publish dirs), and test `abi/struct sizes and field offsets match clang probe` compares all **393** values with the C#
layouts (`Unsafe.SizeOf` and field-address differences on blittable structs). Further checks: `wgpuGetVersion()` must equal the
pin (29.0.1.1), and scene primitive sizes must match the WGSL storage layouts (Quad 136 B, Shadow 72, Underline 64, Mono 88, Poly 96,
Surface 80, InsetShadow 104; the renderer-built GPath is 112).
The raw binding (`Gpx.Renderer.Wgpu.Native`) is `internal` (visible to Gpx.Wgpu.Tests only); the public API is documented and the
project builds with CS1591 enabled (DX2, 0 warnings).

## 5. Architecture
```
WgpuRendererFactory ("wgpu") ──> WgpuRenderer (one per window / offscreen target)
                                   ├─ WgpuContext (shared, refcounted): instance, adapter, device, queue, WGSL module,
                                   │    sampler, bind-group/pipeline layouts, pipelines per target format, RendererInfo
                                   ├─ WgpuAtlas: R8Unorm (mono) / BGRA8Unorm (poly) textures, skyline packer,
                                   │    growth by doubling with a GPU copy, extra textures when full
                                   ├─ WgpuSurfaceStore: one RGBA8Unorm texture per SurfaceId + WgpuSurfaceTarget
                                   ├─ per-kind storage buffers (shadows, quads, underlines, monos, polys, surfaces, paths, inset shadows)
                                   ├─ paths (WgpuRenderer.Paths.cs): 4x MSAA R16Float coverage texture, vertex buffer, pre-pass
                                   └─ timing (WgpuRenderer.Timing.cs): TIMESTAMP_QUERY set, resolve/read buffers, 8-slot ring,
                                        "gpx-wgpu-timing" thread that resolves, maps and prints GPX_FRAME
```
Per frame (`Draw`): the primitive lists are uploaded verbatim (`wgpuQueueWriteBuffer`) into one read-only storage buffer per kind.
The buffers grow in powers of two, starting at 4 KiB. Then one render pass replays `Scene.Batches()` in paint order with one instanced
triangle-strip draw per batch (`first_instance` addresses the batch). Surface sprites use one draw each, because each has its own
texture. Clipping is a fragment discard against ContentMask (half-open, like Metal). Colors arrive straight-alpha and sRGB-encoded.
Shaders premultiply them and blend (One, OneMinusSrcAlpha) into a **non-sRGB** target (BGRA8Unorm surface view, RGBA8Unorm offscreen),
so blending runs on sRGB-encoded values exactly like the Metal lane and GPUI. Shader math (rounded-rect SDF, per-side and dashed
borders, CSS-angle gradients, Gaussian shadow, wavy underline, grayscale, rounded sprite edges) is original WGSL with the same formulas
as `native/shaders/gpx.metal`.

**InsetShadow** has its own pipeline (element rrect coverage × (1 − blurred
hole coverage), the hole uses the same blurred-rrect function as drop shadows). Quad backgrounds go through one WGSL `bg_fill`:
solid, sRGB gradient, **slash pattern** (≈1 px AA edge), **checkerboard**, **Oklab gradient** (sRGB → linear → Oklab, mix, back; alpha
linear). **Paths** (PARITY 2.13, same method as the Metal renderer): a pre-pass on the frame's encoder shelf-packs one region per path
(Bounds ∩ ContentMask ∩ viewport, rounded out) into a 4x MSAA R16Float texture and draws its triangles there with additive ±1 winding
(sign of (b−a)×(c−a), y-down) and the Loop-Blinn test s² − t ≤ 0 per sample (scissored to the region). In the main pass each path is one
quad at its paint order: coverage = fraction of the 4 samples with non-zero winding × its Background (all kinds above). Separate regions
keep paths' windings apart; regions that do not fit in one texture (max 2D dimension rows) are skipped and counted (`PathsSkipped`).
When timed, the frame's begin timestamp is written by the pre-pass, so `gpu_ms` covers both passes. A primitive kind without a
pipeline (a future PrimitiveKind) is skipped and logged once (`UnsupportedPrimitivesSkipped`); a background kind above 4 is drawn as an
sRGB gradient and logged once.

**Where the work happens:**
- CPU: scene build (core), a memcpy of the primitive lists, batch iteration, and command encoding (~0.5 ms for 10k quads).
- GPU: all rasterization, SDFs, blur and blending.
- Compositor: the frame is presented to the window's CAMetalLayer (`wgpuSurfacePresent`, Fifo). The macOS window server composites it.
  wgpu-native has no `presentsWithTransaction`. Live resize instead: `MacWindow` calls Resize and then a synchronous Draw inside the
  AppKit resize callback; when the presented size differs from the previous present, the renderer blocks after `wgpuSurfacePresent`
  until the GPU finished the frame (`wgpuDevicePoll(wait)`, ≈1.2 ms at 1024², `SyncResizePresents`, `LastSyncPresentWaitMs`), so the
  new-size frame is on the layer before AppKit continues the resize. Normal frames never wait.

**Readback:** copy texture → buffer with 256-byte-aligned rows, map, swizzle BGRA→RGBA, then un-premultiply using the same rounding as the Metal renderer.
`Capture()` on a window re-encodes the last frame into a fresh swapchain texture and copies it before presenting
(`LastCaptureSource = "swapchain"`). If no surface texture is available (occluded window), it re-renders into a temporary texture
(`"rerender"`).

**Cleanup:** `Dispose` closes admission to new renderer operations. A window renderer releases its swapchain on the window thread.
Once admitted operations finish, cleanup waits for GPU work and timing callbacks before releasing frame resources and the renderer's
context reference. A native surface target holds its own reference until disposal. Each context's final release destroys its pipelines,
layouts, device, adapter and instance. Tests compare wgpu's registry counts (`wgpuGenerateReport`) before and after cycles.

## 5a. Surface configuration safety
**Problem.** wgpu-native v29.0.1.1 (and its trunk at the time of writing) handles every surface configuration error with
`handle_error_fatal` (src/lib.rs, `wgpuSurfaceConfigure`): a Rust panic inside an `extern "C"` function, which cannot unwind into .NET,
so the process aborts. There is no error-returning configure, and the error never reaches the device's error sink, so error scopes
(`wgpuDevicePushErrorScope`/`PopErrorScope`) do not cover it. `wgpuSurfaceGetCurrentTexture` also aborts when the surface is not
configured or the device is invalid, and `wgpuDevicePoll` aborts when the poll returns an error. wgpu-core 29.0.1 `configure_surface`
re-queries the surface capabilities and fails on: invalid device, capabilities unavailable, format / present mode / alpha mode not
listed (Auto alpha needs Opaque or Inherit), usage not a subset, size above the device limit, zero area, an acquired texture still
outstanding, a GPU wait timeout, and any hal configure error (DXGI 0x887A0022 in a session without a desktop → InvalidSurface).

**What the renderer does now.** Every configure and acquire goes through one gate (`WgpuRenderer.Gate.cs`):
1. Device lost → the frame is blocked, and `FallbackRequested` fires at once (this renderer cannot present again).
2. The platform precondition (`IPresentGatedRenderer.PresentPrecondition`, core contract in src/Gpx/Platform/Renderer.cs) → blocked
   with its reason. Windows sets it (`Rendering/PresentGate.cs`: window handle alive, window station visible, Remote Desktop session
   connect state cached 100 ms, `GPX_WINDOWS_FORCE_PRESENT_BLOCK=1` for tests; after a block, one DXGI swap-chain probe at most once per
   second must pass before the gate opens). Wayland requires an open, configured surface with positive logical dimensions.
   macOS and X11 do not set a platform precondition.
3. Configure is lazy: Resize only marks the surface for reconfiguration; the configure happens right before the next acquire, after
   `wgpuSurfaceGetCapabilities` (which never aborts) confirmed the chosen format, alpha mode, present mode and usage. If the
   capabilities changed, the configuration is chosen again (`CapsReselections`); if they cannot be met, the frame is blocked.
4. Outdated / Lost from `wgpuSurfaceGetCurrentTexture` go through steps 1–3 again before the reconfigure.

While blocked, `Draw` still uploads the scene (so `Capture` re-renders it offscreen, `LastCaptureSource = "rerender"`) but neither
configures nor acquires; on macOS the deferred-present timer keeps retrying. The first acquire after the gate opens reconfigures from
scratch. A block that lasts `FallbackAfter` (default 3 s, `GPX_WGPU_FALLBACK_AFTER_MS`, `off` disables) raises `FallbackRequested`
once. Windows swaps to software-gdi, X11 and Wayland swap to their software renderers, and macOS installs built-in Metal. The windows
defer the swap until outside `Draw` and request a full redraw because the atlas changed. Windows tries wgpu again once its present gate
has stayed open for 2 s, with longer waits after a quick repeat fallback and a limit on attempts. See
[Windows backend, section 6a](WINDOWS-BACKEND.md). `WgpuContext.PollWait` skips the native device poll after reported device loss.
Diagnostics: `PresentBlockedReason`, `BlockedFrames`, `Recoveries`, `ConfigureCount`, `FallbackRequests`, `SurfaceLostRecoveries`,
`SurfaceOutdatedRecoveries`, `PresentErrors`, stderr lines `[gpx] wgpu: presenting blocked (…)` / `presenting resumed after N ms …` /
`presenting blocked too long (…); fallback requested` (`GPX_QUIET=1` hides them).

**Residual risk (cannot be predicted from managed code):** a hal-level configure failure while the platform precondition says yes
(a driver that refuses the swap chain without any visible session change), device loss that wgpu has not reported yet to the
device-loss callback, and the `SURFACE_VIEW_FORMATS` downlevel flag when a surface offers only sRGB
formats. Fixing these needs an error-returning configure in wgpu-native.

**Tests.** `gate/*` (11, portable): a fake surface (tests/Gpx.Wgpu.Tests/FakeSurface.cs) applies wgpu-core's configure rules and records
every call that would have aborted; each test asserts none happened (precondition closed from the start / while running, Outdated and
Lost, capability changes, fallback timing, a throwing precondition, device loss, the Windows gate driven with portable facts, its
decision table). `window/gate…` and `window/occlusion…` (macOS real windows): blocked frames and a live resize without configure, one
reconfigure on recovery at the new size; a block that lasts `FallbackAfter` requests fallback once and the window keeps drawing on
built-in Metal; a window covered by another and uncovered presents again without reconfigure or errors.

## 6. Adapter and backend selection
- Backends: macOS Metal, Windows DX12, Linux Vulkan + GL. Override with `GPX_WGPU_BACKEND=metal|vulkan|dx12|gl|all`.
- Power preference: HighPerformance. `GPX_WGPU_FALLBACK=1` forces the fallback adapter (WARP / lavapipe / llvmpipe).
- `RendererInfo`: renderer "wgpu", backend (Metal/Vulkan/Dx12/Dx11/Gl), adapter name, device type, and IsSoftware (adapter type CPU,
  or name contains llvmpipe/lavapipe/SwiftShader/"Basic Render Driver"/softpipe → DeviceType Cpu, IsSoftware = true), plus the driver
  string "wgpu-native 29.0.1.1 (…)".
- Startup log on stderr (`GPX_QUIET=1` hides it): `[gpx] renderer: wgpu (Metal, Apple M5 Pro, IntegratedGpu, wgpu-native 29.0.1.1) — context ready in N ms`.
  `GPX_DIAG=1`: one JSON line `GPX_DIAG {"renderer":"wgpu","backend":"metal",…,"startup_ms":…,"gpu_timestamps":true,"timestamp_period_ns":1,
  "presented_ns":"unavailable: …"}` (that is with `GPX_WGPU_TIMESTAMPS=1`; by default `"gpu_timestamps":false,"gpu_timestamps_reason":"…"`)
  plus one line per capture (source, presented and skipped frames). `GPX_TRACE_STARTUP=1` / `GPX_TRACE_FRAMES=1`: `GPX_FIRST_PRESENT` /
  `GPX_FRAME` lines (section 6.1). `GPX_WGPU_LOG=warn|info|debug|trace`, `GPX_WGPU_VALIDATION=1`.

### 6.1 Frame timing
- **GPU time** per frame is opt-in: set `GPX_WGPU_TIMESTAMPS=1` (default off). Any other value, or leaving it unset, requests no
  `TIMESTAMP_QUERY` feature, so no query set, readback buffers or timing thread exist. With `=1` and an adapter that has the feature
  (Apple M5 Pro: yes, period 1 ns/tick), the frame's render pass writes begin/end timestamps (`WGPUPassTimestampWrites`), and
  `gpu_ms = (end − begin) × period`. Otherwise every frame reports `gpu_ms: null` plus `gpu_ms_reason`: `off by default (set
  GPX_WGPU_TIMESTAMPS=1)`, `disabled by GPX_WGPU_TIMESTAMPS=0`, or e.g. `adapter 'X' (Vulkan) does not support TIMESTAMP_QUERY`.
  `WgpuRenderer.GpuTimingSupported` / `GpuTimingUnavailableReason` report the same.
- **Late resolve.** Resolving before the frame's GPU work completes can return a zero end-of-pass timestamp on Apple GPUs.
  The default waits for `wgpuQueueOnSubmittedWorkDone`. A `gpx-wgpu-timing` thread polls the device, submits the resolve and copy
  into the slot's mappable buffer, maps it, and completes the timing result.
  `GPX_WGPU_TS_RESOLVE=inline` restores the in-frame resolve for experiments. The ring has 8 slots; a frame that finds no free
  slot within 100 ms is reported with `gpu_ms: null`, `gpu_ms_reason: "all timing slots busy (GPU more than 8 frames behind)"`.
- **GPX_FRAME** (`GPX_TRACE_FRAMES=1`), printed in submission order once the frame's GPU
  time is known: `{"n","uptime_ns","presented_ns":null,"cpu_ms","gpu_ms"[,"gpu_ms_reason"],"interval_ns","present_call_ns","gpu_done_ns","renderer":"wgpu"}`.
  `uptime_ns` = after queue submit (Metal: after commit), `cpu_ms` = Draw start → submit (upload, acquire, encode, submit),
  `interval_ns` = the display interval derived from the window screen's `maximumFramesPerSecond` (omitted offscreen), `present_call_ns` = when
  `wgpuSurfacePresent` returned, `gpu_done_ns` = when the timing thread saw the frame complete.
- **presented_ns stays null**: wgpu-native has no presentation-time callback (no CAMetalDrawable addPresentedHandler equivalent).
  wgpu frame intervals therefore come from commit-side `uptime_ns`; Metal intervals come from `GPX_PRESENTED`.
- The timing ring (`DrainFrameTimings`, `WaitForFrameTimings`, `LastGpuMs`, `TimedFrames`, `PendingFrameTimings`, `DisplayIntervalNs`)
  is internal to the renderer and its tests. Apps read wgpu GPU time from `GPX_FRAME`'s `gpu_ms` field. The Mac window's own frame
  statistics cover Metal only, so apps' `gpu_samples_ms` stay empty on wgpu.

## 7. Build integration
Apps reference `src/Gpx.Renderer.Wgpu/Gpx.Renderer.Wgpu.csproj`, import `src/Gpx.Renderer.Wgpu/build/Gpx.Renderer.Wgpu.targets`, and
call `Renderers.Register(new WgpuRendererFactory())` before opening windows (the examples do this).
- `GpxWgpu` (MSBuild): defaults to true when the pinned library for the rid exists. Otherwise it is false and the build prints a message
  saying how to enable it. `-p:GpxWgpu=false` builds without wgpu-native: the managed renderer stays, `Supports()` returns false at
  runtime, and windows use Metal. An explicit `-p:GpxWgpu=true` with the library missing is a build error naming `native/wgpu/fetch.sh`.
- Build/JIT: the shared library is copied next to the app.
- Native AOT on macOS: `libwgpu_native.a` is linked statically (`NativeLibrary` + `DirectPInvoke wgpu_native` + frameworks Metal,
  QuartzCore, CoreGraphics, Foundation, CoreFoundation, IOSurface, AppKit), giving a single executable with no dylib. Verified:
  `otool -L` lists no wgpu library, and the AOT test exe passes all tests.
- Native AOT on Windows: `wgpu_native.dll` next to the exe by default. `-p:GpxWgpuStaticWindows=true` tries the static .lib with a
  system-library list that has **not been verified**.

## 8. Surfaces (app-produced images)
`WgpuRenderer` implements core's [`ISurfaceHost`](../src/Gpx/Platform/Surface.cs):
- `UploadSurface(id, generation, size, rgba)`: straight-alpha RGBA8 into a host-owned RGBA8Unorm texture (one per id, reused while the
  size is unchanged, recreated on resize). Stale or equal generations are ignored. `DestroySurface(id)` and `Dispose` release it.
- `SurfaceSprite`: stretched to Bounds with linear filtering, clipped by ContentMask and the rounded-corner SDF, multiplied by Opacity,
  in paint order. An id with no content draws nothing (`SurfaceStats.Skipped`).
- GPU producer handle: on this renderer, `SurfaceSource.TryCreateNativeTarget(out reason)` returns a `WgpuSurfaceTarget`; cast it.
  It is a scoped handle with `Device`, `Queue`, `Texture`, `TextureView` (RGBA8Unorm, premultiplied content), `Present(generation)`,
  `IsValid` and `Dispose()`. The renderer owns the device. The target holds a context reference, so a producer thread never uses a
  destroyed device. The accessors throw once the surface is destroyed, the renderer is disposed or the device is lost. Present works
  from any thread, and submission order on the single queue makes a fence unnecessary. An app that calls
  `INativeSurfaceHost.CreateNativeTarget` itself instead of going through `SurfaceSource` must ask the window to repaint after Present.
- GPU producers: `WgpuRenderer` also implements core's `INativeSurfaceHost`. `CreateNativeTarget(id, size)`
  returns the same `WgpuSurfaceTarget` (`Backend = "wgpu"`, replacing an existing target for the id) or null when the renderer is
  disposed, the device is lost or the size is empty. `INativeSurfaceTarget.Present(generation)` returns false instead of throwing for a
  stale generation, a lost device or a destroyed target. One generation counter per id covers CPU uploads and GPU presents; the newest
  wins (a CPU upload into a target-backed id goes into its own texture and is shown until the next newer present). Core's
  SurfaceSource drives the repaint. Tests: group native-target (4).
- **No zero-copy claims:** frames from external decoders or other APIs must be uploaded or rendered into the target texture.

## 9. Measuring wgpu and Metal

The packaged macOS scroll and datagrid benches are retired; the [HeadlessBench README](../bench/Gpx.HeadlessBench/README.md#what-is-not-measured) lists what is no longer measured,
including GPU time and present pacing on a real window. On macOS, `./gx smoke Workbench --renderer wgpu` and
`./gx smoke Workbench --renderer metal` launch the packaged app on each renderer and record which one ran.
Use `./gx publish Workbench --wgpu on` and `./gx publish Workbench --wgpu off` to compare executable sizes.
Frame intervals from the two renderers are not directly comparable: wgpu's come from submission times (`GPX_FRAME`
`uptime_ns`), while Metal's come from actual presentations (`GPX_PRESENTED`).

## 10. Known gaps and limitations (vs the Metal lane)
1. **Occluded windows get no frames.** wgpu-native checks the NSWindow's `occlusionState` and returns `Occluded` instead of a
   drawable, so frames drawn while a window is fully covered, on another Space, or ordered behind other apps' windows are not
   presented. The renderer keeps such a frame and presents it from a main-run-loop CFRunLoop timer (60 Hz for about 1 s, then every
   250 ms) once wgpu hands out a texture. `MacWindow` also forces a redraw when the window becomes visible. This covers the window
   that has just opened: it can present its first frame without another draw. A window that stays covered stays blank
   to wgpu. That is invisible to the user, but background-mode runs (`GPX_NO_ACTIVATE` → `orderBack`) record no GPX_FIRST_PRESENT,
   and their captures come from the re-render path (`[gpx] wgpu capture: source=rerender` with GPX_DIAG=1). The Metal lane renders
   into covered windows. For runs that must present, use `GPX_NO_ACTIVATE=1 GPX_BACKGROUND=0` to order the window to the front
   without activation. Diagnostics: `SkippedFrames`, `LastSkipReason`,
   `DeferredPresents`, and the stderr lines `[gpx] wgpu: frame skipped, deferred present armed` / `… retry N: still Occluded`.
2. `presented_ns` is null: wgpu-native has no presentation-time feedback (GPU time is measured, section 6.1). Adapters without
   TIMESTAMP_QUERY report `gpu_ms: null` with a reason.
3. No `presentsWithTransaction`. Live resize uses a GPU wait after present instead (section 5). Verified with programmatic resize
   cycles through the same native resize callback; a real mouse drag-resize is not automated here (it would need TCC permissions).
4. Paths: stroke joins are square and there is no dash support (`PathBuilder` has the same limitation on Metal). Path regions are packed per frame
   with no caching, so a frame with many large paths clears and fills a large MSAA texture (4 × 2 bytes per pixel of region area).
5. Device loss: the affected renderer stops uploading and drawing, and window renderers request fallback. New renderers acquire a
   fresh context without waiting for existing renderers or native surface targets to let go. The lost context is torn down when its
   last holder releases it. Windows can switch back to wgpu on the fresh context once the present gate stays open. See section 5a
   for fallback behavior on each platform.
6. The Windows static-link library list is unverified. On Linux, [platform verification](PLATFORMS.md#linux) records
   72 passed, 0 failed and 22 skipped for wgpu Native AOT on native Wayland with Intel UHD 630 Vulkan
   (that run did not cover Xlib or lavapipe; separate Xvfb/Xlib/lavapipe test runs are recorded in [LINUX-BACKEND.md](LINUX-BACKEND.md)).
7. GPU surface producers are wgpu-specific (`WgpuSurfaceTarget`). The portable core contract covers CPU uploads only.

## 11. Windows and Linux
- Same binding and library name (`wgpu_native`). Fetch with `native/wgpu/fetch.sh win-x64` (or win-arm64, linux-x64). The targets copy
  `wgpu_native.dll` / `libwgpu_native.so` next to the app.
- Surfaces: `PlatformSurface(SurfaceKind.Win32Hwnd, HWND, HINSTANCE)`, `(XlibWindow, Display*, Window)`, `(WaylandSurface, wl_display*, wl_surface*)`.
- WARP ("Microsoft Basic Render Driver"), llvmpipe and lavapipe report `IsSoftware = true`, DeviceType Cpu.

## 12. Verification commands
On Linux x64, run the suite without wgpu-native using the SDK pinned in `global.json`:

```sh
dotnet run --project tests/Gpx.Wgpu.Tests -r linux-x64 -p:GpxMacNative=false -p:GpxWgpu=false
```

The suite reports **116** test results in this configuration: 25 pass and 91 skip when native wgpu and macOS window checks are unavailable.
The groups cover ABI, atlas, context lifetime, gate, lifecycle, native lifetime, native targets, parity, paths, pixels, style, surfaces,
timing and windows.

On macOS arm64, use a desktop session for the window checks:

```sh
native/wgpu/fetch.sh osx-arm64
mkdir -p artifacts/wgpu
dotnet run --project tests/Gpx.Wgpu.Tests -r osx-arm64 -- --results artifacts/wgpu/tests-jit.json
dotnet publish tests/Gpx.Wgpu.Tests -c Release -r osx-arm64 -o artifacts/wgpu/aot-tests
./artifacts/wgpu/aot-tests/Gpx.Wgpu.Tests --results artifacts/wgpu/tests-aot.json
dotnet run --project tests/Gpx.Style.Tests -r osx-arm64 -- --filter style-model-gpu
./gx smoke Workbench --renderer wgpu
```

On macOS, the path tests compare matching scenes against Metal. The timing tests check `GPX_FRAME` JSON and the reason field when
timestamps are disabled. The window tests cover present, resize readback and deferred presentation.
Use `--filter <prefix>` to select tests, `GPX_RENDER_DUMP=<dir>` to save per-scene images, or `GPX_SKIP_WINDOW=1` to skip window tests.
`GPX_WGPU_TEST_BACKGROUND=1` orders test windows behind others and skips the deferred-present check.
