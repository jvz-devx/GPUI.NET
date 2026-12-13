# Gpx vs Avalonia: December 11 baseline

These are historical results, not a performance sign-off for the current checkout. The main measurements
predate default view reuse, the new Wayland scheduling policy, Windows adapter selection and the low-memory
wgpu-native build. The Windows tables describe DX12, the default on this VM at the time of the run.
Do not extrapolate the memory savings from a patched DLL to a packaged build without measuring it.

For a new comparison, record the actual backend, binary hashes and refresh rate. Repeat the interleaved runs
in [the benchmark guide](README.md) with the same workloads on both sides. On Windows check both DX12 and
Vulkan on a normal-refresh display. On Wayland report time from input sample to presentation separately from
time from commit to presentation. Compare allocations per present as well as total CPU time.

The same data-grid app (SPEC.md) built on Gpx and on Avalonia 12.2.1, measured on real desktops on 2026-12-11. Every number
below is the median over 5 interleaved runs with the [min-max] range where it is given. Raw data and the exact builds are under
`results/`; each folder's `ENV.md` names the binaries and conditions. Anything not in a table here was not measured.

## Summary

Gpx wins on size, Linux startup and memory, CPU while scrolling and typing, and typing frame rate. It loses on idle CPU with
the animation running, on Windows startup and memory, and on Wayland resize. On Wayland scroll it matches Avalonia's frame rate,
and beats its latency only when the CPU runs at high clocks. At the default clocks Gpx pays about one refresh of latency for the
frame rate, while Avalonia keeps its latency with a frame loop that spins and holds the CPU at 3.8 GHz.

| | Linux (UHD 630) | Windows VM |
|---|---|---|
| Size, publish folder | Gpx 17.0 MB, Avalonia 40.8 MB | Gpx 14.6 MB, Avalonia 42.6 MB |
| Startup, warm, to first frame | Gpx 181 ms, Avalonia 338 ms (X11) | Gpx 843 ms, Avalonia 301 ms |
| Memory, idle | Gpx 88.8 MB, Avalonia 148.5 MB (X11) | Gpx 343 MB, Avalonia 87.5 MB |
| CPU, idle with the animation | Gpx 43.3%, Avalonia 8.4% (X11) | Gpx 67.6%, Avalonia 9.4% |
| Scroll | even on X11 (59.7 fps each); Wayland below | not valid (the VM composites at 15.6 Hz) |
| Typing into the filter | Gpx 54.6 fps, Avalonia 18.5 fps (X11) | not run |
| Resize | even on X11 after the fix; Gpx behind on Wayland | not run |

Linux idle CPU and allocation per frame moved after these runs: see [Performance lane: R15](#performance-lane-r15).

## Method

- **App and workloads:** SPEC.md. Both apps compile the same `shared/CompareCore.cs` (data, filter, workload timing, markers).
  The workloads drive themselves from the frame callback, so no input is injected.
- **Builds:** Native AOT, Release, self-contained, net11.0 (.NET SDK 11.0.100), `OptimizationPreference=Speed`. Gpx renders with
  wgpu-native 29.0.1.1 (Vulkan on Linux, DX12 on Windows). Avalonia 12.2.1 with Avalonia.Controls.DataGrid 12.1.2 uses its
  default GPU backend with the software fallback removed: GLX on X11, EGL on its opt-in Wayland backend, ANGLE on D3D11 on
  Windows.
- **Runners:** `tools/run_bench.py` (Linux) and `tools/run_win.ps1` (Windows) run every measurement for every app before the next
  one and flip the app order each repetition; `tools/analyze.py` writes the tables. On Linux the present hook
  (`tools/presenthook.c`, LD_PRELOAD) timestamps each present. `tools/latency.sh` measures Wayland latency from the
  compositor's presentation feedback (README "Latency on Wayland").
- **Clocks:** every Linux run logs the all-core mean CPU clock and the i915 GPU clock. The CPU clock moves frame times more than
  many code changes do, so the latency section reports two regimes. The GPU sat at its 350 MHz floor in every run, for both
  apps.

## Machines

| Machine | Hardware | OS and stack | Raw data |
|---|---|---|---|
| linux-uhd630 | Intel Core i5-8400, UHD 630, 16 GB, one 1920x1080 output at 60 Hz | NixOS, kernel 6.18, GNOME Shell / Mutter 50 Wayland session, XWayland 24.1, Mesa 26.2.5 | `results/linux-uhd630/2026-12-11/` |
| windows-vm | VM on an Intel N100 host: 2 vCPUs, 4 GB, Intel UHD virtual function (driver 32.0.101.7088), 640x480 session | Windows 11 Enterprise Evaluation, build 26200 | `results/windows-vm/2026-12-11/` |

## Size

Publish folder without `.dbg`/`.pdb` files, in MB (10^6 bytes).

| | Gpx exe | Gpx folder | Avalonia exe | Avalonia folder |
|---|---|---|---|---|
| linux-x64 | 7.7 | 17.0 (exe, libwgpu_native.so) | 26.9 | 40.8 (exe, libSkiaSharp, libHarfBuzzSharp) |
| linux-x64, Avalonia's Wayland build | | | 27.8 | 41.8 |
| win-x64 | 5.5 | 14.6 (exe, wgpu_native.dll) | 23.8 | 42.6 (exe, libSkiaSharp, libHarfBuzzSharp, av_libglesv2) |

Linux sizes are from the final builds. Windows sizes are from the build at 1490670d that produced the Windows results.

## Linux: startup, memory, idle CPU

From `results/linux-uhd630/2026-12-11/main` (Gpx at 36bbceca; the later changes touch only resize and Wayland frame pacing).

| | Gpx X11 | Avalonia X11 | Gpx Wayland | Avalonia Wayland |
|---|---|---|---|---|
| Startup cold, ms | 232.5 [229.7-240.1] | 426.0 [417.4-466.9] | 223.6 [209.5-253.2] | 397.1 [392.1-402.6] |
| Startup warm, ms | 180.8 [168.5-195.4] | 338.0 [335.7-356.0] | 191.0 [169.9-202.3] | 310.8 [283.0-315.1] |
| RSS idle, MB | 88.8 [88.7-88.8] | 148.5 [148.3-149.3] | 87.6 [87.5-87.7] | 147.1 [146.6-148.0] |
| RSS after 60 s of scroll, MB | 103.1 [102.9-103.3] | 156.2 [155.9-157.3] | 99.2 [99.1-99.3] | 173.1 [172.4-174.0] |
| CPU idle, animation on | 43.3% [41.0-44.1] | 8.4% [7.4-8.4] | 32.9% [29.2-34.2] | 12.3% [12.0-12.5] |
| CPU idle, animation off | 0.0% | 0.0% | 0.0% | 0.0% |

"Cold" means the app's own files were dropped from the page cache first; system libraries stayed cached, because dropping them
needs root.

## Linux X11: scroll, type, resize

Hook metrics: `fps` = presents per second, `slot_fps` = 60 Hz refreshes that got a new frame, `missed` = refreshes skipped.

| Workload | | Gpx | Avalonia |
|---|---|---|---|
| Scroll, 60 s | fps / missed | 59.7 / 15 | 59.7 / 16 |
| | p95 / p99 frame interval, ms | 17.1 / 18.0 | 17.1 / 21.4 |
| | CPU | 43.2% | 48.9% |
| | allocated, MB | 1,964 | 337 |
| Type, 20 s | fps / missed | 54.6 / 97 | 18.5 / 894 |
| | p95 frame interval, ms | 27.3 | 150.7 |
| | CPU | 42.6% | 91.1% |
| Resize, 20 s, after the fix | slot_fps / missed | 54.5 [52.5-55.4] / 110 | 53.8 [52.9-55.2] / 107 |
| | p95 frame interval, ms | 26.5 | 26.2 |

Scroll and type are from `main`, resize from `resize-fix` (see Fixes). In the type workload the Avalonia app hands its DataGrid
a new item list on every filter change, and the frames that follow take up to 150 ms. Gpx allocates 6x as much while scrolling
(mostly style and interactivity objects created per element per frame), and its RSS stays lower anyway.

**Scroll driver, changed after these runs.** The Gpx app's scroll driver used to call `Notify()` on the grid view after setting
the scroll offset. It now only sets `ScrollHandle.Offset`, as a wheel event does. That alone asks for a paint-only frame, but in
this workload every frame is a full frame anyway: the animation runs, the driver itself runs from `OnNextFrame`, and the plain
grid view renders with its parent. Rerun with both drivers on the same tree (`scroll-driver/`, 5 interleaved runs each):

| Scroll, 60 s | X11, with Notify | X11, without | Wayland, with Notify | Wayland, without |
|---|---|---|---|---|
| CPU | 40.2% [38.7-40.8] | 40.8% [39.3-41.2] | 39.1% [37.3-39.6] | 39.4% [38.5-40.0] |
| CPU per frame, ms | 6.75 | 6.85 | 6.57 | 6.60 |
| allocated, MB | 1,962 | 1,961 | 1,957 | 1,965 |
| allocated per frame, KB | 562.7 | 562.4 | 562.2 | 562.2 |

The Notify cost nothing measurable, so the scroll numbers in this report stand. It only defeated the cached-grid variant
(`CMP_GPX_CACHED=1`), whose grid view rendered again on every scrolled frame.

## Linux Wayland: scroll and resize, frame rate and latency

Gpx's Wayland backend starts a frame when the compositor's `wl_callback.done` for the previous frame arrives. On Mutter 50 that
event comes 5-11 ms after vblank. With one frame in flight, a frame whose CPU and GPU work does not fit in what is left of the
refresh misses the next latch. The GPU needs about 7 ms per frame for this window at 350 MHz, so at the default CPU clocks
(1.1-1.6 GHz) scrolling showed 45 frames per second. Three policies were measured:

- **(a)** one frame in flight (Gpx before this change);
- **(b)** always two frames in flight: the next frame is built while the previous one waits for the latch;
- **(c)** adaptive, the shipped behaviour: one frame in flight, two after sustained missed latches, one again when frames fit
  (docs/WAYLAND-BACKEND.md section 7.3).

Latency here is sample-to-photon: the compositor's presentation time of a frame minus the time the app sampled the scroll
position or window size that the frame shows. Both apps are measured the same way (`tools/latency.sh`). "Default clocks" is the
governor's normal behaviour. "High clocks" keeps one core busy so every core runs near 3.8 GHz; Avalonia's Wayland backend
does that by itself, because its `RequestAnimationFrame` loop runs about every 0.25 ms and uses more than one core.

**Scroll, default clocks**

| | displayed fps | empty vblanks per 20 s | latency p50 / p95, ms | CPU | CPU clock |
|---|---|---|---|---|---|
| Avalonia | 59.6 [59.4-59.6] | 9 | 22.9 / 24.9 | 115% | 3.8 GHz |
| Gpx (a) one in flight | 45.6 [44.2-45.9] | 288 | 33.6 / 42.8 | 32% | 1.4 GHz |
| Gpx (b) two in flight | 59.6 [59.4-59.7] | 9 | 42.8 / 44.5 | 39% | 1.6 GHz |
| Gpx (c) adaptive | 59.5 [59.5-59.9] | 10 | 42.6 / 44.1 | 40% | 1.6 GHz |

**Scroll, high clocks**

| | displayed fps | empty vblanks per 20 s | latency p50 / p95, ms | CPU | CPU clock |
|---|---|---|---|---|---|
| Avalonia | 59.1 [59.0-59.4] | 18 | 23.5 / 25.7 | 114% | 3.8 GHz |
| Gpx (a) one in flight | 58.6 [58.0-58.8] | 29 | 22.9 / 24.7 | 17.5% | 3.8 GHz |
| Gpx (b) two in flight | 59.3 [58.8-59.5] | 15 | 39.4 / 42.8 | 17.6% | 3.8 GHz |
| Gpx (c) adaptive | 58.7 [57.8-59.3] | 26 | 22.3 / 26.4 | 17.6% | 3.8 GHz |

**Resize, default clocks**

| | displayed fps | empty vblanks per 20 s | latency p50 / p95, ms | CPU | CPU clock |
|---|---|---|---|---|---|
| Avalonia | 59.2 [59.1-59.3] | 16 | 22.6 / 25.4 | 111% | 3.7 GHz |
| Gpx (a) one in flight | 40.4 [39.4-42.3] | 392 | 33.9 / 50.4 | 42% | 1.6 GHz |
| Gpx (b) two in flight | 53.2 [51.3-55.9] | 137 | 47.5 / 60.8 | 46% | 2.1 GHz |
| Gpx (c) adaptive | 51.9 [51.6-53.6] | 162 | 44.5 / 60.7 | 48% | 2.0 GHz |

**Resize, high clocks**

| | displayed fps | empty vblanks per 20 s | latency p50 / p95, ms | CPU | CPU clock |
|---|---|---|---|---|---|
| Avalonia | 58.4 [57.2-58.9] | 33 | 23.7 / 30.7 | 110% | 3.7 GHz |
| Gpx (a) one in flight | 55.0 [54.0-55.6] | 101 | 25.3 / 41.7 | 30% | 3.7 GHz |
| Gpx (b) two in flight | 58.8 [58.4-59.0] | 24 | 56.4 / 61.2 | 32% | 3.7 GHz |
| Gpx (c) adaptive | 57.0 [56.3-58.8] | 60 | 54.9 / 59.8 | 31% | 3.7 GHz |

Rows (a) and (b) are from `latency/round1-*`; Avalonia and (c) are from `latency/round2-*`, where (c) is the shipped
controller. Round 1 also ran Avalonia (pairing with the newest sample), and its latencies (22.5-23.0 ms) are within 0.9 ms of
round 2's. Avalonia's sample is
that of the newest composition batch its render thread took in before the frame's commit. Pairing with the newest sample of any
kind instead gives 0.2-0.3 ms less, and recording the batches changed Avalonia's frame rate and CPU by at most 0.3 fps and 0.6
points.

What the tables say:

- **At high clocks, (c) stays at one frame in flight on scroll.** Its latency is 1.2 ms lower than Avalonia's (22.3 vs 23.5 ms)
  at 58.7 displayed fps, with 17.6% CPU against Avalonia's 114%. It shows 8 more empty vblanks per 20 s (26 vs 18).
- **At the default clocks, (c) runs at two frames in flight on scroll.** It reaches Avalonia's frame rate with 19.7 ms more
  latency (42.6 vs 22.9 ms) at 40% CPU against 115%. That is more than half a frame, and the cause is the clock regime: at the
  3.8 GHz that Avalonia's spin holds, Gpx with one frame in flight has Avalonia's latency. Power was not measured (the RAPL
  counters need root), so CPU time and clock are the only proxies here: the mean clock during Gpx's runs was 1.4-1.6 GHz,
  while Avalonia kept more than one core busy.
- **Resize on Wayland is a loss at both clock regimes.** Each size step reconfigures the Vulkan swapchain: the acquire after a
  size change takes 3.95 ms (p50) and the renderer's CPU time 7.8 ms, so frames do not fit at one in flight. (c) moves to two
  in flight and gets closer to Avalonia's frame rate (57.0 vs 58.4 at high clocks), at about 31 ms more latency.
- (b) and (c) give about the same frame rate; (c) adds the refresh of latency only while frames do not fit.

The shipped build against Avalonia with the hook-based frame metrics, all Wayland workloads (`wayland-postfix`):

| Workload | | Gpx | Avalonia |
|---|---|---|---|
| Idle, animation on | CPU | 39.3% [37.7-40.1] | 11.7% [11.3-11.7] |
| | RSS, MB | 97.0 | 151.6 |
| Scroll, 60 s | presents per s / p95 interval, ms | 59.4 / 22.0 | 59.5 / 17.6 |
| | CPU | 39.1% | 115.5% |
| | RSS, MB / allocated, MB | 102.2 / 1,956 | 174.0 / 15,350 |
| Type, 20 s | presents per s / p95 interval, ms | 59.2 / 25.8 | 18.7 / 155.9 |
| | CPU | 40.6% | 94.0% |
| Resize, 20 s | presents per s / p95 interval, ms | 52.6 / 30.0 | 54.2 / 26.2 |
| | CPU | 47.2% | 69.6% |

On Wayland the hook sees `wl_surface.attach` calls, not what the compositor showed, so use the displayed-fps tables above for
frame rate. Gpx's idle CPU with the animation rose from 32.9% (`main`, one frame in flight) to 39.3% because the animation now
draws about 60 frames per second instead of 43 (1,784 vs 1,290 presents in 30 s).

## Windows

From `results/windows-vm/2026-12-11/main`, built at 1490670d. The VM's desktop composites at about 15.6 Hz, so frame rates and
frame times from it are not valid and are not reported.

| | Gpx (DX12) | Avalonia (ANGLE on D3D11) |
|---|---|---|
| Startup warm, ms | 843 [756-917] | 301 [295-419] |
| Working set idle, MB | 343.3 [343.1-343.3] | 87.5 [87.3-87.5] |
| Working set after 60 s of scroll, MB | 358.1 [354.9-359.2] | 106.2 [105.6-106.8] |
| CPU idle, animation on | 67.6% [66.9-68.3] | 9.4% [8.6-10.1] |
| CPU idle, animation off | 0.0% | 0.0% |
| CPU during scroll | 68.3% [67.4-69.6] | 19.7% [19.2-20.2] |
| Allocated during scroll, MB | 350.7 | 96.7 |

The scroll driver change (see Linux X11) was rerun here too (`scroll-driver/`): CPU 68.2% [67.2-68.5] with the Notify and
67.8% [67.6-68.4] without, allocation 351.6 and 351.1 MB, 380.8 KB per frame both.

Single diagnostic runs (`diag.txt`) point at the GPU driver, not at Gpx's UI work:

- Startup: the DX12 context is ready after 200-312 ms, then the first frame takes 430-470 ms of CPU, likely pipeline and shader
  compilation on the first draw through the Intel shader compiler. Gpx's software renderer reaches its first frame in 124 ms.
- Memory: the Intel user-mode driver accounts for most of the DX12 working set (igc64.dll alone is 82.7 MB). The Vulkan backend
  uses 256 MB, WARP 65-79 MB, the software renderer 37 MB.
- CPU: Gpx's own frame work is 0.84 ms per frame, and caching the grid view changes nothing (65.6%), so the time goes to the
  present and driver path on this virtual GPU. Judging it needs a real Windows GPU.

## Fixes made during the comparison

| Fix | Before | After | Data | Test |
|---|---|---|---|---|
| X11: no GPU wait after resized presents (1490670d) | resize slot_fps 47.1 [46.1-49.2], 230 missed | 54.5 [52.5-55.4], 110 missed (Avalonia 53.8, 107) | `resize-fix` | Gpx.Linux.Tests `wgpu/X11 resize presents matching swapchain pixels at three sizes` |
| Wayland: adaptive frames in flight | scroll 45.6 fps / 33.6 ms at default clocks, 58.6 fps / 22.9 ms at high clocks | 59.5 fps / 42.6 ms at default clocks, 58.7 fps / 22.3 ms at high clocks | `latency/`, `wayland-depth`, `wayland-postfix` | `wayland-pacing` properties, the `wayland-renderer` frames-in-flight test, the `wayland-window` frame-loop tests |

The Wayland change was also checked by mutation: 14 deliberate breaks of the controller, the frame loop and the window wiring
each made at least one test fail. They were going ahead on one miss, never going ahead, never returning, no hold, no backoff, a
streak instead of a share, ignoring frame cost, counting stalls, counting breaks, a fixed 60 Hz refresh, unbounded frames in
flight, ignoring the controller, keeping callbacks on close, and starting a frame while one is waiting. The X11 resize wait was
also measured on Wayland, where removing it changed nothing (`resize-wait-ab`), so Wayland, macOS and Windows keep it.

## Performance lane: steps 1-4

Four changes after the runs above (text leaves measured without a per-frame delegate, rarely set style and text style fields
kept in lazily created objects, and partial redraw in the wgpu renderer), measured against main in the same sessions
(`perf-steps/`, 5 interleaved runs, medians). Per frame means per present on Linux and per frame the driver asked for on
Windows, so a frame rate change cannot hide in the totals. Frame rates did not change except Wayland idle-anim (below).

| | Gpx main | Gpx + steps 1-4 | Avalonia |
|---|---|---|---|
| X11 idle-anim: CPU / CPU ms per frame | 38.3% / 6.43 | 38.4% / 6.46 | 7.7% / 1.55 |
| X11 idle-anim: allocated per 30 s / per frame | 926 MB / 531.9 KB | 785 MB / 450.2 KB | 9.4 MB / 6.5 KB |
| X11 scroll: allocated per 60 s / per frame | 1,961 MB / 562.5 KB | 1,667 MB / 477.8 KB | 336 MB / 96.3 KB |
| X11 type: allocated per 20 s / per frame | 627 MB / 583.3 KB | 541 MB / 501.0 KB | 2,729 MB / 7,986 KB |
| Wayland idle-anim: CPU / CPU ms per frame | 38.2% / 6.41 | 38.8% / 6.54 | 11.7% / 2.37 |
| Wayland idle-anim: allocated per frame | 531.9 KB | 449.8 KB | 8.6 KB |
| Wayland scroll: CPU / allocated per frame | 39.4% / 562.2 KB | 39.7% / 477.6 KB | 115.6% / 4,445 KB |
| Wayland type: allocated per frame | 580.3 KB | 498.3 KB | 7,304 KB |
| Wayland scroll latency p50, default clocks | 42.8 ms | 42.4 ms | 22.8 ms |
| Wayland type latency p50, default clocks | 42.6 ms | 41.5 ms | not rerun |
| Wayland idle-anim: displayed fps / commit to presented p50 | 59.7 / 35.6 ms (step 2) | 58.7 / 15.2 ms (step 3) | not rerun |
| Windows idle-anim: CPU / allocated per 30 s | 67.4% / 148.6 MB | 67.4% / 127.0 MB | 9.4% (main run) |
| Windows scroll: allocated per frame | 380.8 KB | 333.4 KB | not rerun |

X11 rows are from main 392c6fb4, Wayland and Windows rows from the main with adaptive pacing. Allocation per frame fell 14-15% on
Linux and 10-15% on Windows. CPU did not move: the allocation saved is short-lived, and the per-frame CPU goes to rebuilding and
re-laying out the whole element tree, which these steps do not avoid. Partial redraw cut the GPU time of an idle-anim frame from
6.55 to 0.73 ms on X11 (GPU timestamps, one run each; the GPU clock dropped to its 350 MHz floor), but scroll frames change
everywhere and are still drawn in full, so scroll latency did not change. On Wayland the cheaper frames change the adaptive
pacing: with partial redraw idle-anim stays at one frame in flight, so a frame reaches the screen 15.2 ms after its commit
instead of 35.6 ms, and about one refresh per second shows no new frame (59.7 -> 58.7 displayed fps; the same build with
`GPX_WGPU_PARTIAL=0` shows 59.7 / 35.8 ms). The pacing's miss threshold (6 in 60) decides that trade
(`perf-steps/feedback-idle/`, `perf-steps/latency-type/`).

## Performance lane: R15

Measured on 2026-12-13 on the same Linux machine, X11 and Wayland, Native AOT, 5 interleaved runs, medians
(`results/linux-uhd630/2026-12-13/`, binaries in its `ENV.md`). Allocation is per present (1 KB = 1024 bytes); CPU per
present is CPU% x 30 s / presents. "Before" is the component memo build with the memo off (`GPX_COMPONENT_MEMO=0`), the same
code as main before the memo.

| | Gpx before | Gpx + memo (02cc107f) | Gpx main 88d6102b | Avalonia |
|---|---|---|---|---|
| X11 idle-anim: allocated per present | 49.4 KB | 41.1 KB | 6.1 KB | 6.5 KB |
| X11 idle-anim: CPU / CPU ms per present | 20.3% / 3.40 | 20.3% / 3.40 | 16.8% / 2.82 | 7.7% / 1.56 |
| X11 scroll: allocated per present | 421.8 KB | 412.8 KB | 89.5 KB | 96.3 KB |
| X11 type: allocated per present | 240.9 KB | 232.7 KB | 221.0 KB | 8,055 KB |
| Wayland idle-anim: allocated per present | 49.5 KB | 41.1 KB | 6.2 KB | 8.6 KB |
| Wayland idle-anim: CPU / CPU ms per present | 20.6% / 3.46 | 20.3% / 3.41 | 17.9% / 3.01 | 11.8% / 2.40 |
| Wayland scroll: allocated per present | 421.8 KB | 412.8 KB | 89.3 KB | 4,314 KB |
| Wayland type: allocated per present | 229.6 KB | 222.7 KB | 210.8 KB | 7,540 KB |

Gpx now allocates less per present than Avalonia in all three workloads on both protocols. Three changes did it:

- The component memo (02cc107f): a component inside a kept view keeps its last render while nothing that render read changed,
  and replays the render's side effects. Kit's DataGrid opts in. It saves about 8 KB per present.
- Paint-only animation frames: `Window.RequestAnimationPaint()`, called from paint, schedules a frame on which only the views
  whose paint asked repaint; every other view replays its recorded paint. Kit's indeterminate ProgressBar uses it, and the
  bench app now shows Kit.ProgressBar instead of its own WithAnimation bar (`CMP_GPX_BAR=anim` restores the old bar). With the
  old bar the root view renders every frame: 25.7 KB per present and 3.18 ms CPU on X11 (`final1-x11/`, `gpx-anim`), so the
  idle-anim result depends on that switch.
- Kept list rows: a UniformList built by a kept component (DataGrid) keeps each visible row while nothing its build read
  changed, so a one-row scroll builds one row instead of all of them.

Idle CPU per present dropped 17% on X11 (3.40 to 2.82 ms) and 13% on Wayland, and Gpx still uses more than Avalonia: 1.8x per
present on X11 and 1.25x on Wayland, at 60 presents a second against Avalonia's 49. Thread-time samples of the UI thread on
idle-anim (JIT build, wall clock, blocked time included) put element work (prepaint, paint, replay) under 3% of the thread.
The rest of the gap was not broken down: these samples cannot separate CPU in the renderer and driver from waiting in
acquire and present.

## Wins and losses

Gpx ahead:
- size: 2.4x smaller on Linux, 2.9x on Windows;
- Linux startup: 39-47% less time to the first frame, cold and warm, X11 and Wayland;
- Linux memory: 40% less at idle, 34-43% less after scrolling;
- typing into the filter: 3x the frame rate, a ninth of the missed refreshes (X11);
- Wayland scroll at high clocks: about the same frame rate, 1.2 ms less latency, a sixth of the CPU;
- CPU while scrolling: slightly lower on X11, about a third of Avalonia's on Wayland;
- allocation per present on Linux, after the R15 performance lane: below Avalonia in idle-anim, scroll and type on X11 and
  Wayland.

Even:
- X11 scroll and X11 resize (after the fix).

Gpx behind:
- CPU at idle with the animation running: 5x Avalonia on X11, 2.7x on Wayland, 7x on Windows in the December 11 runs. Gpx
  rebuilt and redrew the whole window every frame for a 64 px progress bar. After the R15 performance lane (paint-only
  animation frames) it is 2.2x Avalonia's CPU on X11 and 1.5x on Wayland, 1.8x and 1.25x per present; Windows was not rerun.
- Wayland latency at default clocks: one refresh more than Avalonia while frames do not fit (above).
- Wayland resize: fewer displayed frames at one in flight, more latency at two.
- Windows (VM, Intel UHD virtual function): 2.8x the startup time, 4x the working set and 7x the idle animation CPU, all traced
  to the DX12 driver path.

## Not measured

- **macOS.** No Mac was available for a full run, and partial data is not reported. To reproduce on Apple silicon from the
  repository root, with the .NET 11 SDK installed:

  ```sh
  native/wgpu/fetch.sh osx-arm64
  dotnet publish bench/compare/gpx/CompareGpx.csproj -c Release -r osx-arm64 -o out/gpx
  dotnet publish bench/compare/avalonia/CompareAvalonia.csproj -c Release -r osx-arm64 -o out/avalonia
  python3 bench/compare/tools/run_bench.py --out mac-run --reps 5 \
    --app gpx=mac:out/gpx/CompareGpx --app avalonia=mac:out/avalonia/CompareAvalonia
  python3 bench/compare/tools/analyze.py mac-run
  ```

  Run it from the logged-in console session with the windows in front. Windows opened over SSH while someone else uses the Mac
  stay inactive, and Gpx throttles inactive windows to 30 Hz by design.
- **Windows frame rates, frame times, cold startup, typing and resize.** The VM composites at 15.6 Hz, and a cold start needs a
  file cache flush that the Windows runner does not do.
- **Latency on X11, Windows and macOS.** The method needs Wayland's presentation feedback.
- **Input latency from a real device.** The workloads sample time, not input events.
- **Power.** The RAPL energy counters need root on this machine.
- **Other GPUs.** Every Linux number is from one UHD 630 at a 350 MHz GPU clock.
