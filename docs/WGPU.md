# wgpu renderer (Gpx.Renderer.Wgpu)

Owner: agent W2 (from 01:16; before that agent W). Status 2026-12-06 02:15: macOS arm64 verified (hardware Metal backend); Windows and Linux bindings and assets are pinned
but untested here (agents G and L run them). Gpx is an unofficial clean-room port of GPUI. This renderer draws the same scene primitives
as the Gpx Metal lane (agent A). It is not a port of GPUI's renderers and claims no parity with Zed beyond the tests below.

## 1. What it is
`src/Gpx.Renderer.Wgpu` renders a Gpx `Scene` with wgpu, through a hand-written C binding to the official **wgpu-native** release.
It runs under Native AOT: no reflection, no runtime marshalling. With `Renderers.Register(new WgpuRendererFactory())` it is the
**default** window renderer on macOS (A's MacWindow picks a registered, supported "wgpu" factory for `RendererPreference.Auto`).
`GPX_RENDERER=metal` (or `cg`) still selects the built-in lanes, and if wgpu fails to start under Auto, MacWindow falls back to Metal
with a stderr line.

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
  unzip into `.tools/wgpu-native/v29.0.1.1/<rid>/`, a `.verified` marker, and a check that the release headers equal the pinned
  copies in `native/wgpu/include/webgpu/{webgpu.h,wgpu.h}` (CRLF-insensitive). `./gx bootstrap` runs it (agent E) and `./gx doctor`
  reports it.
- macOS arm64 files: `libwgpu_native.a` (34,356,312 B, sha256 7d8b688a…; statically linked into AOT apps) and
  `libwgpu_native.dylib` (6,933,424 B, sha256 e72e8f17…; JIT/dev runs only).
- Not built from source: no Rust toolchain on this machine, by rule.

## 3. Licenses
wgpu-native is MIT OR Apache-2.0 (texts in `native/wgpu/licenses/`). webgpu.h is BSD-3-Clause. The Rust crates linked into the
static library are all permissive (MIT, Apache-2.0, BSD-2/3, ISC, Zlib, CC0, Unlicense, Unicode-3.0). The per-crate inventory is
`native/wgpu/LICENSES-inventory.md` (139 crates from the tag's Cargo.lock, a superset of what is linked). THIRD_PARTY_NOTICES.md
has the section (agent E, from `coord/issues/W-notices-for-E.md`).

## 4. ABI validation
`native/wgpu/abi_probe.c` prints the size and alignment of about 60 C structs used by the binding, every field offset, and the enum
values the binding uses, compiled with `xcrun clang -std=c11 -Wall -Werror` against the pinned headers. The test project builds and runs
it (target `GpxWgpuAbiProbe`; `GpxWgpuAbiProbePublish` copies the output into AOT publish dirs), and test `abi/struct sizes and field offsets match clang probe` compares all **393** values with the C#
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
                                   ├─ WgpuSurfaceStore (DX13): one RGBA8Unorm texture per SurfaceId + WgpuSurfaceTarget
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
as A's `native/shaders/gpx.metal`.

Style primitives (coord/issues/B-style-7-8-12.md, W2): **InsetShadow** has its own pipeline (element rrect coverage × (1 − blurred
hole coverage), the hole uses the same blurred-rrect function as drop shadows). Quad backgrounds go through one WGSL `bg_fill`:
solid, sRGB gradient, **slash pattern** (≈1 px AA edge), **checkerboard**, **Oklab gradient** (sRGB → linear → Oklab, mix, back; alpha
linear). **Paths** (PARITY 2.13, same method as A's Metal lane): a pre-pass on the frame's encoder shelf-packs one region per path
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
  wgpu-native has no `presentsWithTransaction`. Live resize instead: A's window calls Resize and then a synchronous Draw inside the
  AppKit resize callback; when the presented size differs from the previous present, the renderer blocks after `wgpuSurfacePresent`
  until the GPU finished the frame (`wgpuDevicePoll(wait)`, ≈1.2 ms at 1024², `SyncResizePresents`, `LastSyncPresentWaitMs`), so the
  new-size frame is on the layer before AppKit continues the resize. Normal frames never wait.

**Readback:** copy texture → buffer with 256-byte-aligned rows, map, swizzle BGRA→RGBA, then un-premultiply with A's rounding.
`Capture()` on a window re-encodes the last frame into a fresh swapchain texture and copies it before presenting
(`LastCaptureSource = "swapchain"`). If no surface texture is available (occluded window), it re-renders into a temporary texture
(`"rerender"`).

**Cleanup:** `Dispose` waits for the GPU, then releases bind groups, buffers, targets, surfaces, the native surface and the atlas, then
the context reference. The last reference destroys pipelines, layouts, device, adapter and instance. Tests compare wgpu's own registry
counts (`wgpuGenerateReport`) before and after cycles.

## 5a. Surface configuration safety (lane WG1, 2026-12-06)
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
   second must pass before the gate opens). macOS and Linux set none (always allowed), as before.
3. Configure is lazy: Resize only marks the surface for reconfiguration; the configure happens right before the next acquire, after
   `wgpuSurfaceGetCapabilities` (which never aborts) confirmed the chosen format, alpha mode, present mode and usage. If the
   capabilities changed, the configuration is chosen again (`CapsReselections`); if they cannot be met, the frame is blocked.
4. Outdated / Lost from `wgpuSurfaceGetCurrentTexture` go through steps 1–3 again before the reconfigure.

While blocked, `Draw` still uploads the scene (so `Capture` re-renders it offscreen, `LastCaptureSource = "rerender"`) but neither
configures nor acquires; on macOS the deferred-present timer keeps retrying. The first acquire after the gate opens reconfigures from
scratch. A block that lasts `FallbackAfter` (default 3 s, `GPX_WGPU_FALLBACK_AFTER_MS`, `off` disables) raises `FallbackRequested`
once; WindowsWindow then posts itself a message and swaps in software-gdi outside Draw (`RendererSwitches`, `RendererFallbackReason`),
followed by a full refresh because the atlas changed. Since lane C2 the window switches back to wgpu once its present gate has stayed
open for 2 s (doubling after a quick re-fallback, bounded attempts; docs/WINDOWS-BACKEND.md section 6a, Rendering/RendererSwitcher.cs). Device polls (`WgpuContext.PollWait`) are skipped once the device is reported lost.
Diagnostics: `PresentBlockedReason`, `BlockedFrames`, `Recoveries`, `ConfigureCount`, `FallbackRequests`, `SurfaceLostRecoveries`,
`SurfaceOutdatedRecoveries`, `PresentErrors`, stderr lines `[gpx] wgpu: presenting blocked (…)` / `presenting resumed after N ms …` /
`presenting blocked too long (…); fallback requested` (`GPX_QUIET=1` hides them).

**Residual risk (cannot be predicted from managed code):** a hal-level configure failure while the platform precondition says yes
(a driver that refuses the swap chain without any visible session change), device loss that wgpu has not reported yet (the flag is set
by the device-lost callback, which fires during a poll), and the `SURFACE_VIEW_FORMATS` downlevel flag when a surface offers only sRGB
formats. Fixing these needs an error-returning configure in wgpu-native.

**Tests.** `gate/*` (11, portable): a fake surface (tests/Gpx.Wgpu.Tests/FakeSurface.cs) applies wgpu-core's configure rules and records
every call that would have aborted; each test asserts none happened (precondition closed from the start / while running, Outdated and
Lost, capability changes, fallback timing, a throwing precondition, device loss, the Windows gate driven with portable facts, its
decision table). `window/gate…` and `window/occlusion…` (macOS real windows): blocked frames and a live resize without configure, one
reconfigure on recovery at the new size; a window covered by another and uncovered presents again without reconfigure or errors.

## 6. Adapter and backend selection
- Backends: macOS Metal, Windows DX12, Linux Vulkan + GL. Override with `GPX_WGPU_BACKEND=metal|vulkan|dx12|gl|all`.
- Power preference: HighPerformance. `GPX_WGPU_FALLBACK=1` forces the fallback adapter (WARP / lavapipe / llvmpipe).
- `RendererInfo`: renderer "wgpu", backend (Metal/Vulkan/Dx12/Dx11/Gl), adapter name, device type, and IsSoftware (adapter type CPU,
  or name contains llvmpipe/lavapipe/SwiftShader/"Basic Render Driver"/softpipe → DeviceType Cpu, IsSoftware = true), plus the driver
  string "wgpu-native 29.0.1.1 (…)".
- Startup log on stderr (`GPX_QUIET=1` hides it): `[gpx] renderer: wgpu (Metal, Apple M5 Pro, IntegratedGpu, wgpu-native 29.0.1.1) — context ready in N ms`.
  `GPX_DIAG=1`: one JSON line `GPX_DIAG {"renderer":"wgpu","backend":"metal",…,"startup_ms":…,"gpu_timestamps":true,"timestamp_period_ns":1,
  "presented_ns":"unavailable: …"}` (without timestamps: `"gpu_timestamps":false,"gpu_timestamps_reason":"…"`) plus one line per capture
  (source, presented and skipped frames). `GPX_TRACE_STARTUP=1` / `GPX_TRACE_FRAMES=1`: E's `GPX_FIRST_PRESENT` / `GPX_FRAME` lines
  (section 6.1). `GPX_WGPU_LOG=warn|info|debug|trace`, `GPX_WGPU_VALIDATION=1`.

### 6.1 Frame timing (W2)
- **GPU time** per frame from `TIMESTAMP_QUERY` when the adapter has it (Apple M5 Pro: yes, period 1 ns/tick): the frame's render pass
  writes begin/end timestamps (`WGPUPassTimestampWrites`), `gpu_ms = (end − begin) × period`. `GPX_WGPU_TIMESTAMPS=0` turns it off.
  Without the feature every frame reports `gpu_ms: null` plus `gpu_ms_reason` (e.g. `adapter 'X' (Vulkan) does not support
  TIMESTAMP_QUERY`, `disabled by GPX_WGPU_TIMESTAMPS=0`); `WgpuRenderer.GpuTimingSupported` / `GpuTimingUnavailableReason`.
- **Late resolve.** On M5 Pro + wgpu-native 29 the end-of-pass timestamp reads 0 when the query set is resolved in the same command
  buffer (29/30 frames) or in the next submission (30/30). Dawn documents the same write/resolve race on Apple M1 and later. So the
  default resolves only after the frame's GPU work completed (`wgpuQueueOnSubmittedWorkDone`): a `gpx-wgpu-timing` thread waits
  (`wgpuDevicePoll(wait)`), submits resolve + copy into the slot's mappable buffer, maps it, and completes the frame (0/30 null).
  `GPX_WGPU_TS_RESOLVE=inline` restores the in-frame resolve for experiments. The ring has 8 slots; a frame that finds no free
  slot within 100 ms is reported with `gpu_ms: null`, `gpu_ms_reason: "all timing slots busy (GPU more than 8 frames behind)"`.
- **GPX_FRAME** (`GPX_TRACE_FRAMES=1`, E's format, coord/issues/E-trace-format.md), printed in submission order once the frame's GPU
  time is known: `{"n","uptime_ns","presented_ns":null,"cpu_ms","gpu_ms"[,"gpu_ms_reason"],"interval_ns","present_call_ns","gpu_done_ns","renderer":"wgpu"}`.
  `uptime_ns` = after queue submit (Metal: after commit), `cpu_ms` = Draw start → submit (upload, acquire, encode, submit),
  `interval_ns` = the window screen's `maximumFramesPerSecond` (8,333,333 ns here; offscreen: omitted), `present_call_ns` = when
  `wgpuSurfacePresent` returned, `gpu_done_ns` = when the timing thread saw the frame complete.
- **presented_ns stays null**: wgpu-native has no presentation-time callback (no CAMetalDrawable addPresentedHandler equivalent).
  GPX_DIAG says so. E's bench therefore measures wgpu frame intervals from commit-side `uptime_ns`, Metal's from `GPX_PRESENTED`.
- API: `DrainFrameTimings(List<WgpuFrameTiming>)`, `WaitForFrameTimings(timeout)`, `LastGpuMs`, `TimedFrames`, `PendingFrameTimings`,
  `DisplayIntervalNs`. `MacWindow.FrameStats` / `DrainFrameTimings` (A) are Metal-only, so apps' `gpu_samples_ms` stay empty on
  wgpu; E's driver reads GPX_FRAME `gpu_ms` for both lanes (`gpu_trace` in results/bench/*.json).

## 7. Build integration
Apps reference `src/Gpx.Renderer.Wgpu/Gpx.Renderer.Wgpu.csproj`, import `src/Gpx.Renderer.Wgpu/build/Gpx.Renderer.Wgpu.targets`, and
call `Renderers.Register(new WgpuRendererFactory())` before opening windows (all examples do this, via agent D).
- `GpxWgpu` (MSBuild): defaults to true when the pinned library for the rid exists. Otherwise it is false and the build prints a message
  saying how to enable it. `-p:GpxWgpu=false` builds without wgpu-native: the managed renderer stays, `Supports()` returns false at
  runtime, and windows use Metal. An explicit `-p:GpxWgpu=true` with the library missing is a build error naming `native/wgpu/fetch.sh`.
- Build/JIT: the shared library is copied next to the app.
- Native AOT on macOS: `libwgpu_native.a` is linked statically (`NativeLibrary` + `DirectPInvoke wgpu_native` + frameworks Metal,
  QuartzCore, CoreGraphics, Foundation, CoreFoundation, IOSurface, AppKit), giving a single executable with no dylib. Verified:
  `otool -L` lists no wgpu library, and the AOT test exe passes all tests.
- Native AOT on Windows: `wgpu_native.dll` next to the exe by default. `-p:GpxWgpuStaticWindows=true` tries the static .lib with a
  system-library list that has **not been verified**.

## 8. DX13 surfaces (app-produced images)
`WgpuRenderer` implements core's `ISurfaceHost` (B's contract, `coord/issues/B-surface-contract.md`):
- `UploadSurface(id, generation, size, rgba)`: straight-alpha RGBA8 into a host-owned RGBA8Unorm texture (one per id, reused while the
  size is unchanged, recreated on resize). Stale or equal generations are ignored. `DestroySurface(id)` and `Dispose` release it.
- `SurfaceSprite`: stretched to Bounds with linear filtering, clipped by ContentMask and the rounded-corner SDF, multiplied by Opacity,
  in paint order. An id with no content draws nothing (`SurfaceStats.Skipped`).
- GPU producers (wgpu-specific API): `WgpuSurfaceTarget target = renderer.CreateSurfaceTarget(id, size)` (from a window:
  `window.SurfaceHost is WgpuRenderer r`). This is a scoped handle with `Device`, `Queue`, `Texture`, `TextureView` (RGBA8Unorm,
  premultiplied content), `Present(generation)`, `IsValid` and `Dispose()`. The renderer owns the device. The target holds a context
  reference, so a producer thread never uses a destroyed device. The accessors throw once the surface is destroyed, the renderer is
  disposed or the device is lost. Present works from any thread, and submission order on the single queue makes a fence unnecessary.
  The app must still ask the window to repaint after Present when it uses this wgpu-specific handle directly.
- Portable GPU producers (B's DX13 phase 2): `WgpuRenderer` also implements core's `INativeSurfaceHost`. `CreateNativeTarget(id, size)`
  returns the same `WgpuSurfaceTarget` (`Backend = "wgpu"`, replacing an existing target for the id) or null when the renderer is
  disposed, the device is lost or the size is empty. `INativeSurfaceTarget.Present(generation)` returns false instead of throwing for a
  stale generation, a lost device or a destroyed target. One generation counter per id covers CPU uploads and GPU presents; the newest
  wins (a CPU upload into a target-backed id goes into its own texture and is shown until the next newer present). Core's
  SurfaceSource drives the repaint. Tests: group native-target (4).
- **No zero-copy claims:** frames from external decoders or other APIs must be uploaded or rendered into the target texture.

## 9. Measurements (Apple M5 Pro, macOS 26, 2026-12-06)
| What | Result |
|---|---|
| Context startup (instance + adapter + device + shaders + layouts) | 21–65 ms for the first context in a process (38 ms in a freshly published AOT Showcase, 3.6–5.4 ms on later launches); 1.2–2.0 ms when recreated in the same process |
| Context + 2 renderers + first offscreen frame | 4.1–4.6 ms (context already created once in the process) |
| 10,000 quads, one frame | encode + submit 0.43–0.52 ms CPU; render + readback 3.2–3.5 ms |
| Native AOT size, Counter | 8,939,048 B with wgpu vs 3,357,112 B without (**+5.58 MB**, +5.32 MiB), measured 00:42; later publishes grow with other agents' code (9,006,488 B at 00:57) |
| Native AOT size, Showcase | 9,321,688 B vs 3,739,736 B (**+5.58 MB**) |
| Metal-lane parity (offscreen, same scenes) | max channel diff **0** for quads/borders/radii, shadows, underlines, CoreText text + emoji, composite UI @1x and @2x, surfaces |
| Cleanup | wgpu registry counts unchanged after 20 renderer cycles, 60 surface cycles and 5 renderers disposed with live surfaces |

Sizes are from `./gx publish <App> --wgpu on|off` (executable only, 0 IL/AOT warnings).

**Benchmarks, wgpu vs Metal (W2, 01:47–01:50, published AOT apps, window on screen without activation, 600 measured frames × 3 runs).**
GPU = GPX_FRAME `gpu_ms` (wgpu: TIMESTAMP_QUERY render-pass time; Metal: command-buffer GPUEnd − GPUStart). CPU = the app's own
cpu_samples_ms (managed Draw + native encode). Intervals: Metal from presented_ns, wgpu from commit-side uptime_ns (no presented_ns on
wgpu), so "dropped" is not the same measurement on the two lanes.

| Bench (run 1 / 2 / 3) | GPU median ms | GPU p95 ms | CPU median ms | dropped (of ~603) |
|---|---|---|---|---|
| scroll Showcase, wgpu (results/bench/scroll-20261206T004747Z.json) | 0.536 / 0.483 / 0.483 | 1.153 / 1.055 / 1.049 | 2.94 / 2.99 / 2.94 | 3 / 1 / 1 (commit-side) |
| scroll Showcase, Metal (scroll-20261206T004836Z.json) | 0.768 / 0.530 / 0.578 | 1.254 / 1.093 / 1.117 | 3.08 / 3.04 / 3.12 | 2 / 0 / 0 (presented) |
| datagrid KitGallery, wgpu (datagrid-20261206T004920Z.json) | 0.881 / 0.876 / 0.883 | 1.470 / 1.435 / 1.468 | 3.40 / 3.41 / 3.41 | 14 / 10 / 14 (commit-side) |
| datagrid KitGallery, Metal (same file) | 0.880 / 0.956 / 0.988 | 1.446 / 1.541 / 1.557 | 3.54 / 3.59 / 3.55 | 0 / 1 / 1 (presented) |

GPU and CPU per frame are equal within run-to-run noise. The wgpu commit-side intervals jitter (datagrid p95 10.9 ms vs 8.33 nominal,
median 8.30) because they are submit times, not display times; with no presentation feedback in wgpu-native it is unknown how many of
those were real missed vsyncs. Commands: `GPX_AGENT=W2 ./gx bench scroll --package --renderer wgpu`, `./gx bench scroll --renderer metal`,
`./gx bench datagrid --package` (runs both lanes).

## 10. Known gaps and limitations (vs the Metal lane)
1. **Occluded windows get no frames.** wgpu-native checks the NSWindow's `occlusionState` and returns `Occluded` instead of a
   drawable, so frames drawn while a window is fully covered, on another Space, or ordered behind other apps' windows are not
   presented. The renderer keeps such a frame and presents it from a main-run-loop CFRunLoop timer (60 Hz for about 1 s, then every
   250 ms) once wgpu hands out a texture. A's MacWindow also forces a redraw when the window becomes visible. This covers the window
   that has just opened: its first frame is presented 24–70 ms later, without another Draw. A window that stays covered stays blank
   to wgpu. That is invisible to the user, but background-mode runs (`GPX_NO_ACTIVATE` → `orderBack`) record no GPX_FIRST_PRESENT,
   and their captures come from the re-render path (`[gpx] wgpu capture: source=rerender` with GPX_DIAG=1). The Metal lane renders
   into covered windows. For runs that must present, use `GPX_NO_ACTIVATE=1 GPX_BACKGROUND=0`
   (A: `orderFrontRegardless`, no activation): published Showcase then presented 51 frames, and every self-test capture came from the
   swapchain (results/wgpu/selftest-showcase-visible/). Diagnostics: `SkippedFrames`, `LastSkipReason`,
   `DeferredPresents`, and the stderr lines `[gpx] wgpu: frame skipped, deferred present armed` / `… retry N: still Occluded`.
   **Settled (W2 with A and E, 01:42):** every automated launcher uses `GPX_NO_ACTIVATE=1 GPX_BACKGROUND=0` (E: smoke, bench, doctor,
   bootstrap); no offscreen-target fallback. Evidence on the wgpu default at 01:46–01:47: `./gx smoke Counter` (wgpu 7/7 steps,
   first present 590 ms, results/smoke/20261206T004631Z) and `./gx smoke Showcase` (wgpu 36/36, results/smoke/20261206T004655Z), both
   with the metal baseline pass too and `no-focus-steal` PASS; `./gx bootstrap --exit-after-first-frame` first frame 632 ms, renderer
   "wgpu" (results/dx/bootstrap-20261206T004659Z/bootstrap.json). Rerun on the final code (paths, internal binding) at 02:14–02:15 after a
   fresh publish: Showcase wgpu 36/36, first present 569 ms (results/smoke/20261206T011426Z), Counter wgpu 7/7, 547 ms
   (results/smoke/20261206T011504Z), metal baselines PASS, no-focus-steal PASS.
2. `presented_ns` is null: wgpu-native has no presentation-time feedback (GPU time is measured, section 6.1). Adapters without
   TIMESTAMP_QUERY report `gpu_ms: null` with a reason.
3. No `presentsWithTransaction`. Live resize uses a GPU wait after present instead (section 5). Verified with programmatic resize
   cycles through the same native resize callback; a real mouse drag-resize is not automated here (it would need TCC permissions).
4. Paths: stroke joins are square and there is no dash support (B's PathBuilder; same on Metal). Path regions are packed per frame
   with no caching, so a frame with many large paths clears and fills a large MSAA texture (4 × 2 bytes per pixel of region area).
5. Device loss: the renderer stops drawing, and uploads and draws become no-ops. Recovery needs all renderers on that context disposed
   (the next renderer creates a fresh context). The window does not recreate it automatically. Since WG1 a window renderer raises
   `FallbackRequested` on device loss; Windows switches to software-gdi (and, since C2, tries wgpu again once the gate stays open; that gets a
   new device only when no other renderer still holds the lost context, otherwise the bounded retries end on software-gdi; not run on
   Windows yet), macOS keeps the stopped renderer (section 5a).
6. Windows: static-link library list unverified. DX12/WARP adapters and Win32Hwnd surfaces are untested by W (agent G runs them).
   Linux: Vulkan (lavapipe) + Xlib/Wayland surfaces untested by W (agent L).
7. GPU surface producers are wgpu-specific (`WgpuSurfaceTarget`). The portable core contract covers CPU uploads only.

## 11. Windows and Linux (agents G, L)
- Same binding and library name (`wgpu_native`). Fetch with `native/wgpu/fetch.sh win-x64` (or win-arm64, linux-x64). The targets copy
  `wgpu_native.dll` / `libwgpu_native.so` next to the app.
- Surfaces: `PlatformSurface(SurfaceKind.Win32Hwnd, HWND, HINSTANCE)`, `(XlibWindow, Display*, Window)`, `(WaylandSurface, wl_display*, wl_surface*)`.
- WARP ("Microsoft Basic Render Driver"), llvmpipe and lavapipe report `IsSoftware = true`, DeviceType Cpu.

## 12. Verification commands
```
native/wgpu/fetch.sh osx-arm64
GPX_AGENT=W2 scripts/locked.sh .tools/dotnet-sdk-11.0.100/dotnet run --project tests/Gpx.Wgpu.Tests -m:4 -- --results results/wgpu/tests-jit-w2.json
GPX_AGENT=W2 scripts/locked.sh .tools/dotnet-sdk-11.0.100/dotnet publish tests/Gpx.Wgpu.Tests -c Release -r osx-arm64 -o artifacts/wgpu/aot-tests -m:4
(cd artifacts/wgpu/aot-tests && GPX_AGENT=W2 ../../../scripts/locked.sh ./Gpx.Wgpu.Tests --results ../../../results/wgpu/tests-aot-w2.json)
GPX_AGENT=W2 scripts/locked.sh .tools/dotnet-sdk-11.0.100/dotnet run --project tests/Gpx.Style.Tests -m:4 -- --filter style-model-gpu
GPX_AGENT=W scripts/locked.sh ./gx publish Showcase --wgpu on     # and --wgpu off for the size delta
GPX_SELFTEST=1 GPX_NO_ACTIVATE=1 GPX_DIAG=1 GPX_PASTEBOARD_NAME=<private> artifacts/gx/publish/Showcase-wgpu/Showcase
```
Groups: abi (4), pixels (21), atlas (4), parity (6), style (7), path (6), surface (12), native-target (4), timing (4), lifecycle (3),
gate (11, WG1), window (9), for **91** tests in total (78 before WG1). WG1, 2026-12-06: JIT 91/91 ×10 (results/WG1/wgpu-x10/), Native AOT
91/91 with 0 IL/AOT warnings (results/WG1/wgpu-aot.json, results/WG1/publish-aot-wgpu-tests.log). 02:12: JIT 78/78 (results/wgpu/tests-jit-w2.json), AOT 78/78 with 0 IL2xxx/IL3xxx warnings
(results/wgpu/tests-aot-w2.json). Path tests use A's shapes and probe points (triangle, ring hole, non-zero twice, curve with AA edge,
separate windings + paint order, mask + gradient + checkerboard, star, 256 shelf-packed paths, PathBuilder fill/quadratic/cubic/stroke)
and diff each scene against the Metal lane (mean < 1, < 1% of pixels off by > 40). One JIT run at 02:00 failed `window/NSWindow renders
through wgpu surface…: idle window renders no frames: expected 2 but got 3` (an extra redraw while idle); the next JIT and AOT runs passed. Timing: monotonic non-null gpu_ms over 30 frames, GPU time grows with work (clear-only 0.006 ms vs
1500 shadows 4.7 ms at 1024²), GPX_FRAME parses as JSON, `GPX_WGPU_TIMESTAMPS=0` gives null + reason. Window: presented frames carry
gpu_ms and interval, resize cycles with readback of every presented frame at the new size and `SyncResizePresents`. `GPX_WGPU_TEST_BACKGROUND=1` runs the window group with windows ordered behind others (the deferred-present test is then skipped). Options:
`--filter <prefix>`, `GPX_RENDER_DUMP=<dir>` (PNG per scene, wgpu and Metal), `GPX_SKIP_WINDOW=1`.
