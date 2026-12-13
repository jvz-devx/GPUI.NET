# wgpu renderer (Gpx.Renderer.Wgpu)

This renderer draws the same scene primitives as Gpx's Metal renderer, verified on macOS arm64 (see [Platforms](PLATFORMS.md) for
Windows and Linux). It is not a port of GPUI's renderers and claims no parity with Zed beyond the tests below.

## 1. What it is
`src/Gpx.Renderer.Wgpu` renders a Gpx `Scene` with wgpu through a hand-written C binding to a pinned **wgpu-native** build. It
runs under Native AOT: no reflection, no runtime marshalling. On macOS, built-in Metal is the default for
`RendererPreference.Auto` when available; after `Renderers.Register(new WgpuRendererFactory())`, `GPX_RENDERER=wgpu` or
`WindowOptions.Renderer = Wgpu` (or Auto when built-in Metal is unavailable) selects wgpu. If wgpu fails to start, `MacWindow`
falls back to built-in Metal with a stderr line. Public types: `WgpuRendererFactory` and `WgpuSurfaceTarget` (section 8). `WgpuRenderer` and its contracts (`IRenderer`,
`ISurfaceHost`, `INativeSurfaceHost`, `IPresentGatedRenderer`) are internal; apps read the result through `Window.RendererInfo`.

## 2. Pin and provenance
Gpx builds [wgpu-native b83eb64](https://github.com/gfx-rs/wgpu-native/commit/b83eb6454f908f179a06e149ba212d57a1468ad0) without patches.
This revision exposes [device memory hints](https://github.com/gfx-rs/wgpu-native/pull/619). Every device request chains
`WGPUDeviceExtras` with `MemoryUsage`, including backend retries. This requests smaller initial allocations, not a memory cap.
The private build ID `29.184.62.182` encodes the ABI major and first three revision bytes. Gpx rejects mismatched binaries.

Run `native/wgpu/fetch.sh` on each target host. It requires Bash, curl, tar, rustup with Cargo, a native linker and libclang
(on Windows use Git Bash, MSVC and LLVM; on macOS use Xcode). The pinned project selects Rust 1.93. The script checks
SHA-256 for the source archive and its webgpu-headers submodule before extraction and builds with `cargo build --locked --release`.
The disk guard requires 30 GiB free by default, configurable down to 10 via `GPX_MIN_FREE_GIB`.
The resulting headers and libraries live under `.tools/wgpu-native/<commit>/<rid>/`. Their hashes, revision, RID and build ID
are checked against the local `.verified` receipt on reuse. This detects accidental changes, not a forged receipt.
For cross-target packages, see [packaging](PACKAGING.md#feed-portability-pack-on-macos-verify-anywhere).

## 3. Licenses
wgpu-native is MIT OR Apache-2.0 (texts in `native/wgpu/licenses/`). webgpu.h is BSD-3-Clause. The Rust crates linked into the static
library are all permissive (MIT, Apache-2.0, BSD-2/3, ISC, Zlib, CC0, Unlicense, Unicode-3.0); the per-crate inventory is
`native/wgpu/LICENSES-inventory.md` (139 crates from the pinned Cargo.lock, a superset of what is linked). See also
[Third-party notices](../THIRD_PARTY_NOTICES.md).

## 4. ABI validation
`native/wgpu/abi_probe.c` prints the size and alignment of 67 C structs, field offsets and selected enum values,
compiled with clang against the pinned headers in `.tools/wgpu-native/<commit>/<rid>/include`. On macOS and Linux the
test project builds and runs it (target `GpxWgpuAbiProbe`; without headers the layout test skips with a `native/wgpu/fetch.sh`
hint; `GpxWgpuAbiProbePublish` copies the output into AOT publish dirs). Test `abi/struct sizes and field offsets match clang probe`
compares the independent probe with the public instance fields of each mirrored, blittable struct. Both JIT and Native AOT check sizes, alignments, offsets and constants in both directions. `wgpuGetVersion()` must equal the pin (29.184.62.182), and scene primitive sizes must match
the WGSL storage layouts (Quad 136 B, Shadow 72, Underline 64, Mono 88, Poly 96, Surface 80, InsetShadow 104; the renderer-built GPath
is 112). The raw binding (`Gpx.Renderer.Wgpu.Native`) is `internal` (visible to Gpx.Wgpu.Tests only); the project builds with CS1591
enabled and 0 warnings.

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
Per frame (`Draw`): the primitive lists are uploaded (`wgpuQueueWriteBuffer`, only the changed instances, see Partial redraw) into one read-only storage buffer per kind,
growing in powers of two from 4 KiB. One render pass replays `Scene.Batches()` in paint order with one instanced triangle-strip draw
per batch (`first_instance` addresses the batch); surface sprites draw one each (own texture). Clipping is a fragment discard against
ContentMask (half-open, like Metal). Colors arrive straight-alpha and sRGB-encoded; shaders premultiply and blend (One,
OneMinusSrcAlpha) into a **non-sRGB** target (BGRA8Unorm surface view, RGBA8Unorm offscreen), so blending runs on sRGB-encoded values
like the Metal lane and GPUI. Shader math (rounded-rect SDF, per-side and dashed borders, CSS-angle gradients, Gaussian shadow, wavy
underline, grayscale, rounded sprite edges) is original WGSL with the formulas of `native/shaders/gpx.metal`.

**InsetShadow** has its own pipeline (element rrect coverage × (1 − blurred hole coverage), using the drop-shadow blur). Quad
backgrounds go through one WGSL `bg_fill`: solid, sRGB gradient, **slash pattern** (≈1 px AA edge), **checkerboard**, **Oklab
gradient** (sRGB → linear → Oklab, mix, back; alpha linear). **Paths** use the Metal method ([RENDERING.md](RENDERING.md), Paths):
a pre-pass on the frame's encoder packs one region per path into a 4x MSAA R16Float texture with additive ±1 winding and the
Loop-Blinn test; the main pass draws one quad per path. Regions that do not fit one texture (max 2D dimension rows) are skipped and
counted (`PathsSkipped`). When timed, the pre-pass writes the begin timestamp, so `gpu_ms`
covers both passes. A primitive kind without a pipeline is skipped and logged once; a background kind above 4 is drawn as an sRGB
gradient and logged once.

**Partial redraw** (`WgpuRenderer.Damage.cs`, default on, `GPX_WGPU_PARTIAL=0` turns it off): each kind list is compared with the
previous frame's bytes, only changed instances are written, and the damage is the union of the old and new pixel rectangles of the
changed instances (vertex rectangle within the content mask; shadows include their blur margin). The frame is drawn into a retained
target: the offscreen texture, or for a window a texture of the swapchain's view format that a blit pass then draws into the
swapchain image (swapchains need not allow COPY_DST, and wgpu-native has no damage-region present). When the retained target holds
the previous frame and the damage covers at most 60% of the target, the pass loads it, scissors to the damage, clears the damage with
an unblended quad and draws every batch again inside it. Full redraws: first frame, size, format or clear-color change, paths or
surfaces in this or the previous frame, a frame not drawn into the retained target. A primitive that appears or disappears moves
the Order of everything painted after it: a list is compared as a prefix equal to the previous frame's, a suffix equal but for an
Order moved by one delta, and the middle, whose old and new instances are damage. The frame is drawn in full only when lists move by
different deltas, or by more than one while a kept instance is painted after a moved one (their order could change). Two full
frames in a row (scrolling) skip the retained target and its blit. Pixels equal a full redraw: `partial redraw/differential` (Gpx.Wgpu.Tests,
offscreen) and `wgpu/X11 differential` (Gpx.Linux.Tests, through a swapchain).

**Where the work happens:** CPU: scene build, a memcpy of the primitive lists, batch iteration and encoding (~0.5 ms for 10k quads).
GPU: all rasterization, SDFs, blur and blending. Compositor: the frame is presented to the window's CAMetalLayer (`wgpuSurfacePresent`,
Fifo) and the macOS window server composites it. wgpu-native has no `presentsWithTransaction`, so for live resize `MacWindow` calls
Resize and then a synchronous Draw inside the AppKit resize callback; when the presented size differs from the previous present, the
renderer waits after `wgpuSurfacePresent` until the GPU finished the frame (`wgpuDevicePoll(wait)`, ≈1.2 ms at 1024²,
`SyncResizePresents`, `LastSyncPresentWaitMs`), so the new-size frame is on the layer before AppKit continues. Normal frames never wait.
The same wait runs for direct HWND and Wayland surfaces but not for an Xlib window (`SyncResizePresent`): the X11 backend has no resize
handshake (`_NET_WM_SYNC_REQUEST`) for it to order, and on the R14 Linux desktop (UHD 630, XWayland) dropping it raised the refresh
slots per second that got a new frame during continuous resize from 46.5 to 52.4 (bench/compare/REPORT.md).

On Windows, DX12 can present through a DirectComposition visual. The first buffer matches the client. On resize,
the renderer grows in 256 by 192 pixel steps and shrinks when there are more than two steps of spare room on either
axis. A viewport keeps one device pixel per rendered pixel, including retained blits and captures. The window clips
the excess. These frames do not wait for GPU completion after presenting. Lost or blocked surfaces still require a
fresh configure. Set `GPX_WGPU_DX12_PRESENTATION=hwnd` before creating the first context for the exact-size path.

**Readback:** texture → buffer copy with 256-byte-aligned rows, map, swizzle BGRA→RGBA, un-premultiply with the Metal renderer's
rounding. `Capture()` on a window re-encodes the last frame into a fresh swapchain texture and copies it before presenting
(`LastCaptureSource = "swapchain"`); without a surface texture (occluded window) it re-renders into a temporary texture (`"rerender"`).

**Cleanup:** `Dispose` closes admission to new operations; a window renderer releases its swapchain on the window thread. After admitted
operations finish, cleanup waits for GPU work and timing callbacks, then releases frame resources and the context reference. A native
surface target holds its own reference until disposal. A context's final release destroys its pipelines, layouts, device, adapter and
instance. Tests compare wgpu's registry counts (`wgpuGenerateReport`) before and after cycles.

## 5a. Surface configuration safety
**Problem.** The pinned wgpu-native build handles every surface configuration error with `handle_error_fatal` (src/lib.rs,
`wgpuSurfaceConfigure`): a Rust panic inside an `extern "C"` function, which cannot unwind into .NET, so the process aborts. There is no
error-returning configure, and the error never reaches the device's error sink, so error scopes (`wgpuDevicePushErrorScope`/
`PopErrorScope`) do not cover it. `wgpuSurfaceGetCurrentTexture` also aborts on an unconfigured surface or invalid device, and
`wgpuDevicePoll` aborts when the poll errors. wgpu-core 29.0.1 `configure_surface` fails on: invalid device, capabilities unavailable,
format / present mode / alpha mode not listed (Auto alpha needs Opaque or Inherit), usage not a subset, size above the device limit,
zero area, an acquired texture outstanding, a GPU wait timeout, and any hal error (DXGI 0x887A0022 without a desktop → InvalidSurface).

**What the renderer does.** Every configure and acquire goes through one gate (`WgpuRenderer.Gate.cs`):
1. Device lost → the frame is blocked and `FallbackRequested` fires at once (this renderer cannot present again).
2. The platform precondition (`IPresentGatedRenderer.PresentPrecondition`, src/Gpx/Platform/Renderer.cs) → blocked with its reason.
   Windows sets it (`Rendering/PresentGate.cs`: window alive, window station visible, Remote Desktop state cached 100 ms,
   `GPX_WINDOWS_FORCE_PRESENT_BLOCK=1`; after a block, a DXGI swap-chain probe at most once per second must pass). Wayland requires an
   open, configured surface with positive logical size. macOS and X11 set none.
3. Configure is lazy: Resize marks the surface; the configure runs right before the next acquire, after `wgpuSurfaceGetCapabilities`
   (which never aborts) confirmed format, alpha mode, present mode and usage. Changed capabilities pick a new configuration
   (`CapsReselections`); unmet ones block the frame.
4. Outdated / Lost from `wgpuSurfaceGetCurrentTexture` go through steps 1–3 again before reconfiguring.

While blocked, `Draw` still uploads the scene (so `Capture` re-renders offscreen, `LastCaptureSource = "rerender"`) but neither
configures nor acquires; macOS's deferred-present timer keeps retrying. The first acquire after the gate opens reconfigures from
scratch. A block lasting `FallbackAfter` (default 3 s, `GPX_WGPU_FALLBACK_AFTER_MS`, `off` disables) raises `FallbackRequested` once:
Windows swaps to software-gdi, X11 and Wayland to their software renderers, macOS to built-in Metal. The swap is deferred until outside
`Draw`, with a full redraw because the atlas changed. Windows can switch back to its GPU renderer ([Windows backend, section 6a](WINDOWS-BACKEND.md)).
On Windows, Auto uses the built-in Direct3D 11 renderer when a hardware device exists, so wgpu draws a window there only when it is
requested (`RendererPreference.Wgpu`, `GPX_RENDERER=wgpu`) or Direct3D 11 cannot start ([Direct3D 11](WINDOWS-BACKEND.md#direct3d-11)).
`WgpuContext.PollWait` skips the native poll after reported device loss. Diagnostics: `PresentBlockedReason`, `BlockedFrames`,
`Recoveries`, `ConfigureCount`, `FallbackRequests`, `SurfaceLostRecoveries`, `SurfaceOutdatedRecoveries`, `PresentErrors`; stderr
`[gpx] wgpu: presenting blocked (…)` / `presenting resumed after N ms …` / `presenting blocked too long (…); fallback requested`
(`GPX_QUIET=1` hides them).

**Residual risk** (not predictable from managed code): a hal-level configure failure while the platform precondition says yes (a driver
that refuses the swap chain without a visible session change); device loss that wgpu has not yet reported to the device-loss callback;
and the `SURFACE_VIEW_FORMATS` downlevel flag when a surface offers only sRGB formats. Fixing these needs an error-returning configure.

When a draw cannot acquire a surface texture, the renderer still submits queued uploads. Otherwise each skipped
frame can retain staging buffers until the next successful submission. Hardware adapters never wait on this path.
On consecutive skips a CPU adapter can fall behind without swap-chain pacing. The renderer polls for outstanding
submissions with an 8 ms budget before adding more work. The latest frame remains available for capture and retry.

**Tests.** `gate/*` use a fake surface (tests/Gpx.Wgpu.Tests/FakeSurface.cs) that applies wgpu-core's configure rules
and asserts no call would have aborted; `window/gate…` and `window/occlusion…` cover real macOS windows.

## 6. Adapter and backend selection
- Backends: macOS Metal, Windows DX12, Linux Vulkan + GL. Override with `GPX_WGPU_BACKEND=metal|vulkan|dx12|gl|all`.
- Finding an adapter does not prove that it can draw a Gpx scene. The shaders use vertex storage buffers
  and per-sample interpolation for path coverage. If wgpu reports a shader or layout error while building
  the shared objects, Gpx rejects that context before the first submission. A desktop window can then use
  its platform fallback. An offscreen caller receives the initialization error instead.
- Windows render-only rule (`WgpuBackendChoice`): when no hardware GPU owns a DXGI output and only Microsoft's basic adapters
  (Basic Render/Display, WARP) do, as on a VM with a GPU virtual function, the context tries Vulkan first. It keeps Vulkan only if
  wgpu's Vulkan adapter is one of those hardware GPUs (same vendor and device id) and the device and shared objects are created;
  otherwise it releases everything and uses D3D12. On the R14 VM D3D12 presented through a software path there (67% of a core for
  an idle animation at 15 fps, 3-4% with Vulkan on the same GPU). Hybrid laptops are untouched: the integrated GPU owns the screen,
  so D3D12 stays, and HighPerformance still picks the discrete GPU. Outputs DXGI cannot list (session 0) keep D3D12.
  `GPX_WGPU_BACKEND=dx12` turns the rule off. `GPX_DIAG` reports `backend_reason` and `backend_probe_ms`.
  The rule only adds a Vulkan attempt in front of the default chain (D3D12, then the platform's software renderer); it never
  shortens it. A window whose surface fails on the rule's Vulkan context (surface creation, capabilities, or the validation of the
  first configure, which runs at creation under the rule) turns the rule off for the process, detaches that context so no new window
  gets it, and creates the renderer once more on a fresh context, which runs D3D12. Later contexts report the failure in
  `backend_reason` ("Vulkan failed at a surface earlier (…), D3D12"). If the capabilities fail between creation and the first frame,
  the rule is turned off and the fallback is requested at once, so the window passes through software-gdi and its switch back lands
  on D3D12. After Vulkan configured a surface once, blocks are handled as on any backend. A configure that passes this validation
  and then fails inside the Vulkan driver still aborts the process (section 5a), as it would on D3D12.
- Power preference: HighPerformance. `GPX_WGPU_FALLBACK=1` forces the fallback adapter (WARP / lavapipe / llvmpipe).
- Pipelines: as soon as a window's surface format is chosen, one below-normal background thread creates every render pipeline of
  that format (`GPX_WGPU_PREWARM=0` turns it off), so the compiles overlap the window's first layout, and once the thread is done
  no frame that first draws an image, a path or an underline compiles one. The order is quad, partial redraw's unblended quad, monochrome
  sprites, shadows, the retained-frame blit, then the other kinds and the path coverage pipeline. A frame that needs a pipeline
  the thread is creating waits for that one and never creates a second; a kind the thread has not reached yet is created by the
  frame itself, under that kind's gate, while the thread works on another (offscreen renderers only create on use). Device
  loss stops the thread and teardown joins it; the join waits for at most the one pipeline being compiled, since wgpu cannot
  cancel a compile.
- Device limits: `max_non_sampler_bindings` is requested at 65,536 instead of wgpu's 1,000,000. D3D12 sizes its shader-visible
  descriptor heap from it; the other backends ignore it. `GPX_WGPU_NON_SAMPLER_BINDINGS=<n>|default` overrides it.
- `RendererInfo`: renderer "wgpu", backend (Metal/Vulkan/Dx12/Gl), adapter name, device type, and IsSoftware (adapter type CPU, or
  a name containing llvmpipe/lavapipe/SwiftShader/"Basic Render Driver"/softpipe → DeviceType Cpu, IsSoftware = true; this covers WARP,
  llvmpipe and lavapipe on Windows and Linux), plus the driver string "wgpu-native 29.184.62.182 (…)".
- Startup log on stderr (`GPX_QUIET=1` hides it): `[gpx] renderer: wgpu (Metal, Apple M5 Pro, IntegratedGpu, wgpu-native 29.184.62.182) — context ready in N ms`.
  `GPX_DIAG=1`: one JSON line `GPX_DIAG {"renderer":"wgpu","backend":"metal",…,"startup_ms":…,"gpu_timestamps":true,"timestamp_period_ns":1,
  "presented_ns":"unavailable: …"}` (with `GPX_WGPU_TIMESTAMPS=1`; by default `"gpu_timestamps":false,"gpu_timestamps_reason":"…"`)
  plus one line per capture (source, presented and skipped frames). `GPX_TRACE_STARTUP=1` / `GPX_TRACE_FRAMES=1`: `GPX_FIRST_PRESENT` /
  `GPX_FRAME` lines (section 6.1). `GPX_TRACE_LONG_FRAMES=1`: a `GPX_LONG_FRAME` line per frame over budget, with its time split by
  phase ([Long frames](PERFORMANCE.md#long-frames)). `GPX_WGPU_LOG=warn|info|debug|trace`, `GPX_WGPU_VALIDATION=1`.

### 6.1 Frame timing
- **GPU time** is opt-in: `GPX_WGPU_TIMESTAMPS=1` (default off). Any other value or none requests no `TIMESTAMP_QUERY` feature, so no
  query set, readback buffers or timing thread exist. With `=1` and an adapter that has the feature, the render pass writes begin/end
  timestamps (`WGPUPassTimestampWrites`) and `gpu_ms = (end − begin) × period`. Otherwise frames report `gpu_ms: null` plus
  `gpu_ms_reason`: `off by default (set GPX_WGPU_TIMESTAMPS=1)`, `disabled by GPX_WGPU_TIMESTAMPS=0`, or e.g. `adapter 'X' (Vulkan)
  does not support TIMESTAMP_QUERY`. `WgpuRenderer.GpuTimingSupported` / `GpuTimingUnavailableReason` report the same.
- **Late resolve.** Resolving before the frame's GPU work completes can return a zero end timestamp on Apple GPUs, so by default the
  `gpx-wgpu-timing` thread waits for `wgpuQueueOnSubmittedWorkDone`, then polls, submits the resolve and copy into the slot's mappable
  buffer, maps it and completes the result. `GPX_WGPU_TS_RESOLVE=inline` restores the in-frame resolve for experiments. The ring has 8
  slots; a frame that finds none free within 100 ms reports `gpu_ms: null`, `gpu_ms_reason: "all timing slots busy (GPU more than 8 frames behind)"`.
- **GPX_FRAME** (`GPX_TRACE_FRAMES=1`), printed in submission order once the GPU time is known:
  `{"n","uptime_ns","presented_ns":null,"cpu_ms","gpu_ms"[,"gpu_ms_reason"],"interval_ns","present_call_ns","gpu_done_ns","acquire_ms","present_ms","redraw","renderer":"wgpu"}`;
  `redraw` is `partial`, `retained` or `direct` (see Partial redraw in section 5).
  `uptime_ns` = after queue submit (Metal: after commit); `cpu_ms` = Draw start → submit (upload, acquire, encode, submit);
  `interval_ns` = display interval from the screen's `maximumFramesPerSecond` (omitted offscreen); `present_call_ns` = when
  `wgpuSurfacePresent` returned; `gpu_done_ns` = when the timing thread saw the frame complete; `acquire_ms` = the part of
  `cpu_ms` spent in `wgpuSurfaceGetCurrentTexture` (it blocks while a FIFO swapchain is full); `present_ms` = time inside
  `wgpuSurfacePresent`. The last two are omitted offscreen. `GPX_DIAG=1` also prints `GPX_WGPU_SURFACE` with the chosen and
  offered present modes at each surface configure.
- **presented_ns stays null**: wgpu-native has no presentation-time callback (no CAMetalDrawable addPresentedHandler equivalent), so
  wgpu frame intervals come from commit-side `uptime_ns` and Metal intervals from `GPX_PRESENTED`.
- The timing ring (`DrainFrameTimings`, `WaitForFrameTimings`, `LastGpuMs`, `PendingFrameTimings`, `DisplayIntervalNs`) is internal.
  Apps read wgpu GPU time from `GPX_FRAME` `gpu_ms`; the Mac window's frame statistics cover Metal only, so `gpu_samples_ms` stays
  empty on wgpu.

## 7. Build integration
Apps reference `src/Gpx.Renderer.Wgpu/Gpx.Renderer.Wgpu.csproj`, import `src/Gpx.Renderer.Wgpu/build/Gpx.Renderer.Wgpu.targets`, and
call `Renderers.Register(new WgpuRendererFactory())` before opening windows (the examples do).
- `GpxWgpu` (MSBuild) defaults to false on macOS Native AOT publishes (built-in Metal is the default, so `libwgpu_native.a` is
  omitted unless you pass `-p:GpxWgpu=true`; `Gpx.Wgpu.Tests` keeps it enabled when fetched). Otherwise it defaults to true when the
  pinned library for the rid exists, or false with a message saying how to enable it. `-p:GpxWgpu=false` builds without wgpu-native:
  the managed renderer stays, `Supports()` returns false and windows use the platform's built-in renderer. An explicit `-p:GpxWgpu=true`
  with the library missing is a build error naming `native/wgpu/fetch.sh`.
- Build/JIT: the shared library is copied next to the app (`wgpu_native.dll` / `libwgpu_native.so` / dylib; library name `wgpu_native`
  everywhere). Fetch other rids with `native/wgpu/fetch.sh win-x64` (or win-arm64, linux-x64).
- Native AOT on macOS: `libwgpu_native.a` is omitted by default (Metal-only executable); with `-p:GpxWgpu=true` it is linked statically
  (`NativeLibrary` + `DirectPInvoke wgpu_native` + frameworks Metal, QuartzCore, CoreGraphics, Foundation, CoreFoundation, IOSurface,
  AppKit): one executable, no dylib (`otool -L` lists no wgpu library).
- Native AOT on Windows: `wgpu_native.dll` next to the exe by default. `-p:GpxWgpuStaticWindows=true` tries the static .lib with a
  system-library list that has **not been verified**.

## 8. Surfaces (app-produced images)
`WgpuRenderer` implements core's [`ISurfaceHost`](../src/Gpx/Platform/Surface.cs):
- `UploadSurface(id, generation, size, rgba)`: straight-alpha RGBA8 into a host-owned RGBA8Unorm texture (one per id, reused while the
  size is unchanged). Stale or equal generations are ignored. `DestroySurface(id)` and `Dispose` release it.
- `SurfaceSprite`: stretched to Bounds with linear filtering, clipped by ContentMask and the rounded-corner SDF, times Opacity, in paint
  order. An id with no content draws nothing (`SurfaceStats.Skipped`).
- GPU producers: `SurfaceSource.TryCreateNativeTarget(out reason)` returns a `WgpuSurfaceTarget`; cast it. It has `Device`, `Queue`,
  `Texture`, `TextureView` (RGBA8Unorm, premultiplied content), `Present(generation)`, `IsValid` and `Dispose()`. The renderer owns the
  device; the target holds a context reference so a producer thread never uses a destroyed device. Accessors throw once the surface is
  destroyed, the renderer disposed or the device lost. Present works from any thread; submission order on the single queue makes a
  fence unnecessary.
- `WgpuRenderer` also implements `INativeSurfaceHost`: `CreateNativeTarget(id, size)` returns the same target (`Backend = "wgpu"`,
  replacing an existing one) or null when the renderer is disposed, the device lost or the size empty. `Present(generation)` returns
  false for a stale generation, lost device or destroyed target. One generation counter per id covers CPU uploads and GPU presents;
  the newest wins. Core's SurfaceSource drives the repaint; an app calling `CreateNativeTarget` directly must request a repaint after
  Present. Tests: group native-target (4).
- **No zero-copy claims:** frames from external decoders or other APIs must be uploaded or rendered into the target texture.

## 9. Measuring wgpu and Metal

The packaged macOS scroll and datagrid benches are retired; the [HeadlessBench README](../bench/Gpx.HeadlessBench/README.md#what-is-not-measured)
lists what is no longer measured, including GPU time and present pacing on a real window. On macOS, `./gx smoke Workbench --renderer wgpu`
and `./gx smoke Workbench --renderer metal` launch the packaged app on each renderer and record which one ran;
`./gx publish Workbench --wgpu on` and `--wgpu off` compare executable sizes. wgpu frame intervals (`GPX_FRAME` `uptime_ns`, submission
times) are not directly comparable with Metal's (`GPX_PRESENTED`, actual presentations).

## 10. Known gaps and limitations (vs the Metal lane)
1. **Occluded windows get no frames.** wgpu-native checks the NSWindow's `occlusionState` and returns `Occluded` instead of a drawable,
   so frames drawn while a window is covered, on another Space or behind other apps are not presented. The renderer keeps such a frame
   and presents it from a main-run-loop CFRunLoop timer (60 Hz for about 1 s, then every 250 ms) once wgpu hands out a texture;
   `MacWindow` also forces a redraw when the window becomes visible. A window that stays covered stays blank to wgpu: background-mode
   runs (`GPX_NO_ACTIVATE` → `orderBack`) record no GPX_FIRST_PRESENT and capture via re-render (`[gpx] wgpu capture: source=rerender`
   with GPX_DIAG=1). The Metal lane renders into covered windows. For runs that must present, use `GPX_NO_ACTIVATE=1 GPX_BACKGROUND=0`.
   Diagnostics: `SkippedFrames`, `LastSkipReason`, `DeferredPresents`, stderr `[gpx] wgpu: frame skipped, deferred present armed` /
   `… retry N: still Occluded`.
2. `presented_ns` is null and adapters without TIMESTAMP_QUERY report `gpu_ms: null` with a reason (section 6.1).
3. No `presentsWithTransaction`; live resize waits for the GPU after present (section 5). Checked with programmatic resizes through the
   native resize callback; a real mouse drag-resize is not automated (it would need TCC permissions).
4. Paths: square stroke joins, no dashes (`PathBuilder` has the same limit on Metal). Regions are packed per frame without caching, so
   many large paths clear and fill a large MSAA texture (4 × 2 bytes per pixel of region area).
5. Device loss: a lost device never presents again in this renderer. It stops uploading and drawing, and window renderers request
   fallback (section 5a). New renderers get a fresh context without waiting for existing renderers or native targets; the lost context
   is torn down when its last holder releases it. Windows can switch back to wgpu on the fresh context once the present gate stays open.
6. The Windows static-link library list is unverified. On Linux, the wgpu suite under Native AOT passed 72 checks with 22 skips and no
   failures on native Wayland with Intel UHD 630 Vulkan; that run did not cover Xlib or lavapipe (see [LINUX-BACKEND.md](LINUX-BACKEND.md)
   for the Xvfb, Xlib and lavapipe tests).
7. GPU surface producers are wgpu-specific (`WgpuSurfaceTarget`); the portable core contract covers CPU uploads only.

## 11. Windows and Linux
Same binding and library name. Surfaces: `PlatformSurface(SurfaceKind.Win32Hwnd, HWND, HINSTANCE)`, `(XlibWindow, Display*, Window)`,
`(WaylandSurface, wl_display*, wl_surface*)`. Fetching, copying and software-adapter detection are in sections 6 and 7.

## 12. Verification commands
On Linux x64, run the suite without wgpu-native using the SDK pinned in `global.json`:

```sh
dotnet run --project tests/Gpx.Wgpu.Tests -r linux-x64 -p:GpxMacNative=false -p:GpxWgpu=false
```

This reports **116** results: 25 pass and 91 skip without native wgpu and macOS windows. The groups cover ABI, atlas, context lifetime,
gate, lifecycle, native lifetime, native targets, parity, paths, pixels, style, surfaces, timing and windows. The `parity`
group draws each scene through Metal and wgpu and requires a channel difference of at most 3 on at least 99.5% of pixels and
a mean absolute channel difference of at most 0.5.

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

On macOS the path tests compare matching scenes against Metal, the timing tests check `GPX_FRAME` JSON and the disabled-timestamp
reason, and the window tests cover present, resize readback and deferred presentation. Use `--filter <prefix>` to select tests,
`GPX_RENDER_DUMP=<dir>` to save per-scene images, `GPX_SKIP_WINDOW=1` to skip window tests, and `GPX_WGPU_TEST_BACKGROUND=1` to order
test windows behind others (skips the deferred-present check).
