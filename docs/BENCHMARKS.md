# Benchmarks

Numbers measured on one shared machine, with the raw JSON named next to every figure (`<suite>-<stamp>`). The JSON files are
machine-local (git-excluded `results/bench/`); [evidence/INDEX.md](evidence/INDEX.md) lists each one (`BENCH/<suite>-<stamp>`) with its location, sha256 and date. They describe **this** Gpx v0.1 build on macOS
arm64 and are not estimates for GPUI or Zed. Owner: agent E. Driver: [`bench/Gpx.BenchRunner`](../bench/Gpx.BenchRunner),
run with `./gx bench <suite>` (under the shared lock, at normal priority: `GPX_LOCK_NICE=0`).

## Machine and method

- Mac17,8, Apple M5 Pro (18 CPUs, 20-core GPU, Metal 4), 48 GiB, macOS 26.5.2 (25F84); .NET SDK 11.0.100 / runtime 11.0.0.
- **Shared machine**: other apps run (T3 Code, WindowServer, other agents' builds and Roslyn servers). Every result file records the
  load average and the top-8 CPU processes before and after (`interference_before/after`); read numbers together with that.
- Clock: `clock_gettime_nsec_np(CLOCK_UPTIME_RAW)` in the driver and in the apps (`Stopwatch.GetTimestamp()` in .NET reads the same
  clock on macOS; the driver checks the skew at startup: ~1 µs).
- Launches: the bundle executable is spawned directly (to get its exit code) with `GPX_NO_ACTIVATE=1` and, since 01:12,
  `GPX_BACKGROUND=0` (window on screen, app not activated, no focus steal; `--background` = covered window, Metal only), a private pasteboard, and trace flags. Each startup run is a fresh process, killed after its first frame.
- Frame throttling: since lane C1 an inactive window is capped at 30 fps (upstream `inactive_frame_interval`). Benchmark windows are never active, so `./gx bench` exports `GPX_FRAME_THROTTLE=0` to measure the renderer; set `GPX_FRAME_THROTTLE=1` to measure the throttled case. Numbers recorded before 2026-12-06 10:00 were taken without any throttle.
- Statistics: nearest-rank percentiles over the runs listed in each file; `n` is always stated.

## Endpoints and units

| Metric | Start | End | Unit |
|---|---|---|---|
| Startup | driver clock right before `Process.Start` of `<App>.app/Contents/MacOS/<App>` | app's `GPX_FIRST_PRESENT.uptime_ns`: right after `[commandBuffer commit]` of the first frame with `presentDrawable:`; also `presented_ns` (CAMetalDrawable `presentedTime`) when macOS reports one | ms |
| Idle memory | 5 s after the first frame, no input | `phys_footprint` from `footprint(1)`; RSS from `ps` | MiB |
| Idle CPU | next 10 s | process CPU time delta (`ps time`, 10 ms resolution) / wall time | % of one core |
| Idle frames | same 10 s | `GPX_FRAME` present lines (expected 0: nothing dirty, no display link) | count |
| Scroll workload | Showcase `GPX_BENCH=scroll`: 10,000-row `uniform_list` scrolled every frame | per-frame CPU (Window.Draw + encode) and GPU (command buffer GPU time) from the app; present intervals and dropped frames (> 1.5x display interval) from `GPX_FRAME` | ms, count |
| Size | | executable bytes; sum of all files in the .app; allocated size (`du -sk`); DMG bytes | bytes |
| Dev loop | edit saved / build started | first frame (or the frame rendering the edited label) | s / ms |

"Cold-ish" startup = first launch of a fresh copy of the bundle at a new path. File pages are probably still in the OS cache, so this
is not a cold start after reboot or `purge` (which needs root and was not done).

## Baselines (reference floors on the same machine)

`./gx bench baseline --runs 5` -> `baseline-20261205T221653Z`
(load average 4.40 before, 4.66 after; top CPU: VBCSCompiler of another agent's build at ~197 %, WindowServer ~45 %, T3 Code ~41 %).

| Baseline | What | Executable | Startup to first frame/ready, median (min-max), n=5 | Idle footprint | Idle CPU |
|---|---|---|---|---|---|
| gpx-hello | Native AOT .NET 11 console app, prints a timestamp | 1,218,384 B | 3.4 ms (2.8-5.0) to `GPX_READY` | 2.11 MiB | 0 % |
| metal-objc | Objective-C AppKit window + CAMetalLayer clear, no .NET ([bench/baseline-native/main.m](../bench/baseline-native/main.m)) | 57,968 B | 187.9 ms (171.8-210.7) to first frame commit | 29.6 MiB | 0 % |

In the metal-objc runs macOS reported `presentedTime = 0` for the first drawable (the window was ordered front without activating
the app); so only the commit endpoint is available for that baseline.

## Final round before the freeze (2026-12-06 05:30 CET, same method, bundle packaged 04:33 after the last src/ change at 03:07)

Showcase, Native AOT Release .app (exe 9,767,184 B), window on screen and not activated. Same suites as the 01:22 round; scroll is one run
of 600 frames per renderer here, so treat its percentiles as one sample.

| Metric | wgpu | metal | Files |
|---|---|---|---|
| Startup warm, first present, median (p90), 10 runs | 170.9 (182.8) ms | 163.5 (166.6) ms | startup-20261206T043018Z / -043027Z |
| Startup cold-ish, median of 3 | 401.7 ms (one run 734 ms) | 366.6 ms | same |
| Idle phys_footprint, median of 3 | 54.88 MiB | 72.55 MiB | idle-20261206T043036Z / -043123Z |
| Idle CPU over 10 s / frames in 10 s | 0 % / 0 | 0.1 % / 0 | same |
| Scroll CPU frame p50 / p95 | 3.12 / 3.80 ms | 3.11 / 3.74 ms | scroll-20261206T043209Z / -043228Z |
| Scroll GPU p50 / p95 (GPX_FRAME gpu_ms) | 0.50 / 0.96 ms | 0.48 / 0.57 ms | same |
| Scroll dropped / missed vsyncs (8.33 ms nominal) | 0 / 0 (commit-side) | 0 / 0 (presented_ns) | same |

Compared with the 01:22 round, the numbers are within run-to-run noise: idle footprint is unchanged and warm startup is a few ms lower
on both renderers. The wgpu present intervals are still commit-side timestamps (no presented_ns on wgpu), so "0 dropped" there means
no late commit, not a measured display time.

## Gpx results, both renderers (2026-12-06 01:22–01:36 CET, Native AOT Release .app, window on screen, app not activated)

Since A's change at 01:12, `./gx bench` launches with `GPX_NO_ACTIVATE=1 GPX_BACKGROUND=0`: the window is ordered front with
`orderFrontRegardless`, the app is not activated, and the frontmost app does not change (checked in every startup run). wgpu needs
this mode, because wgpu-native gets no drawable for a covered window. The Metal rows below were measured the same way so the two lanes
compare. Every result file records `window_mode` and RendererInfo (GPX_DIAG): Apple M5 Pro, integrated GPU, software false; wgpu =
wgpu-native 29.0.1.1 on its Metal backend. Load average 5.2–9.3 during these runs (other agents' builds; see each file).

| Metric (Showcase unless noted) | wgpu (default) | metal (`--renderer metal`) | Files |
|---|---|---|---|
| Startup warm, spawn → first frame commit, median (min–max), n=10 | 173.8 ms (166.3–181.6) | 174.0 ms (159.4–187.8) | wgpu `startup-20261206T002304Z`, metal `startup-20261206T002335Z` |
| Startup cold-ish (fresh bundle copy), median of 3 | 377.9 ms (376.9–579.5) | 353.5 ms (349.6–366.9) | same |
| Idle phys_footprint 5 s after the first frame, median of 3 | 54.84 MiB (54.80–55.08) | 72.69 MiB (55.63–72.74) | wgpu `idle-20261206T002355Z`, metal `idle-20261206T002449Z` |
| Idle CPU over 10 s / frames presented while idle | 0.0 % / 0 | 0.0 % (max 0.1 %) / 0 | same |
| Scroll 10,000-row uniform_list, CPU per frame p50 / p95 / p99, 3 runs × 600 frames | 3.02–3.14 / 3.61–3.69 / 3.74–3.83 ms | 3.09–3.28 / 3.73–3.98 / 3.86–4.12 ms | wgpu `scroll-20261206T003450Z`, metal `scroll-20261206T003516Z` |
| Scroll GPU per frame p50 / p95 | not in the app JSON (see the trace-side rerun below) | 0.42–0.55 / 0.81–1.11 ms | same |
| Scroll presents: dropped frames (> 1.5 × 8.33 ms) | 0, 0, 0 (commit-side timestamps, p99 interval 10.5–10.7 ms) | 0, 0, 0 (`presentedTime` for 601–602 of 604–605 frames, every interval 8.333 ms) | same |
| DX12 DataGrid (KitGallery, 100,000 rows, 24 px/frame), CPU p50 / p95 / p99 | 2.74–2.93 / 3.44–3.79 / 5.60–6.14 ms | 2.87–2.89 / 3.61–3.74 / 5.75–5.89 ms | `datagrid-20261206T003546Z` |
| DataGrid GPU p50 / p95 | not in the app JSON (see below) | 0.73–0.79 / 1.07–1.21 ms | same |
| DataGrid layout nodes per frame (whole window) / dropped frames per run | 258–267 / 0, 1, 0 | 258–267 / 1, 0, 1 | same |

How to read this:
- Idle footprint, lanes compared: `footprint` category breakdowns (02:48, 5 + 3 + 3 launches, 6 s after start,
  results/bench/raw/footprint-breakdown-20261206T014943Z/) explain the gap. On screen, the Metal lane holds **two** drawable-sized IOSurfaces
  (25 MB, total 73 MB in all 5 launches). Covered, it holds one (13 MB, total 57 MB), and so does the wgpu lane on screen (12 MB, total
  55 MB). The difference is one extra 2200×1440 RGBA drawable (12.7 MB) in the Metal lane's CAMetalLayer pool, not app memory. The
  single 55.63 MiB Metal idle run was probably a launch where the second drawable had not been allocated; that was not checked.
- Frame times are about half of the 00:51 covered-window round (scroll CPU p95 6.4–8.1 ms then). Load was similar (5–7), so the
  window mode or the code changes in between may explain it; the two rounds should not be compared directly.
- The wgpu lane has no presentation-time callback (RendererInfo: `presented_ns: unavailable`), so its intervals are commit-side
  and include CPU scheduling jitter; the metal intervals come from `presentedTime` and are vsync-quantized. Dropped-frame counts
  are comparable; the interval percentiles are not.
- The apps take GPU time from A's Metal command-buffer stats, so the app JSON has none for wgpu. The rerun below reads GPU time
  from the `GPX_FRAME` trace lines, which both renderers print (W2's proposal, coord/issues/W2-E-bench-gpu-from-trace.md).

### Rerun with GPU and renderer CPU time from the trace lines (01:43–01:45 CET)

Since 01:41 the driver adds `gpu_frame_ms_trace` (GPX_FRAME `gpu_ms`: Metal command buffer GPU time; wgpu TIMESTAMP_QUERY render
pass timestamps) and `renderer_cpu_ms_trace` (GPX_FRAME `cpu_ms`: Metal = encode only; wgpu = Draw start to submit, including upload
and drawable acquire, so a wider scope) to every scroll/datagrid run. KitGallery was re-packaged first: the 01:35 wgpu datagrid runs
used a stale KitGallery build without the current wgpu timing code (W2). Load average 4.9–6.6.

| Metric, p50 / p95 / p99 per run (3 runs each) | wgpu | metal | Files |
|---|---|---|---|
| Scroll: app CPU per frame | 2.79–2.83 / 3.16–3.22 / 3.27–3.35 ms | 2.87–3.15 / 3.41–8.03 / 3.54–8.13 ms (run 0 is an outlier) | wgpu `scroll-20261206T004440Z`, metal `scroll-20261206T004520Z` |
| Scroll: GPU per frame (trace, 604–605 samples per run, 0 null) | 0.44–0.49 / 1.09–1.15 / 1.18–1.24 ms | 0.49–0.55 / 1.23–1.29 / 1.30–1.33 ms | same |
| Scroll: dropped frames per run | 2, 0, 0 (commit-side) | 1, 0, 0 (presentedTime) | same |
| DataGrid: app CPU per frame | 3.38–3.39 / 6.02–6.12 / 6.34–6.40 ms | 3.42–7.52 / 6.24–7.65 / 6.47–7.70 ms (run 0 is an outlier) | `datagrid-20261206T004331Z` |
| DataGrid: GPU per frame (trace) | 0.69–0.71 / 1.17–1.20 / 1.60–2.03 ms | 0.64–0.76 / 1.04–1.26 / 1.30–1.59 ms | same |
| DataGrid: layout nodes per frame / dropped frames per run | 314–323 / 20, 18, 14 (commit-side, p99 interval 12.7 ms) | 314–323 / 2, 0, 0 | same |

The re-packaged KitGallery has more layout nodes (314–323, was 258–267) and a higher CPU p95 (6.0–6.3 ms, was 3.4–3.8 ms) than the
01:35 build; KitGallery changed in between, so compare lanes within one file only. The wgpu datagrid "dropped" counts use commit-side
timestamps (wgpu-native reports no presentation time), so they include main-thread scheduling gaps and are not proven missed vsyncs;
they are still 14–20 per run against 0–2 for Metal in the same file, which I have not explained.

## DX13 surface frame pacing (bench/Gpx.SurfaceBench, 02:08 CET)

`./gx bench surface --runs 2` → `surface-20261206T010829Z`: 16/16 runs ok
(2 renderers × 2 paths × 2 producer rates × 2 runs). A background producer thread feeds a 640×360 pt surface (1280×720 device px):
- **cpu**: fills a `SurfaceFrame` and calls `Submit` (2 frames in flight);
- **gpu**: clears the renderer-owned native target texture with one render pass on the renderer's queue (Metal: A's
  `MetalSurfaceTarget.DebugClear`; wgpu: a clear pass through webgpu.h on W's `WgpuSurfaceTarget` device/queue/view), then calls
  `SurfaceSource.PresentNative`.

The producer runs at 60 Hz or as fast as it can ("max"). After every window frame (B's `IWindowInspector.OnFrame`, i.e. after the
frame was handed to the platform), the app records which generation was shown. Display: 120 Hz. Load average 5.1–6.7.

| Renderer / path / producer | Updates drawn (rate) | Update interval p50 / p99 | Latency p50 (run 1; run 2) | Generations never drawn | Window frames |
|---|---|---|---|---|---|
| metal / cpu / 60 Hz | 600–601 (60.0 Hz) | 16.67 / 16.84–17.10 ms | 2.74; 4.71 ms | 0 | 600–601 |
| metal / gpu / 60 Hz | 600 (59.9–60.0 Hz) | 16.67 / 16.71 ms | 1.22; 8.04 ms | 0 | 600 |
| wgpu / cpu / 60 Hz | 600 (60.0 Hz) | 16.67 / 16.86–16.90 ms | 8.46; 7.30 ms | 0 | 600 |
| wgpu / gpu / 60 Hz | 600 (60.0 Hz) | 16.67 / 16.74–16.78 ms | 0.95; 2.91 ms | 0 | 600 |
| metal / cpu / max (46,549–47,649 produced) | 601–602 (119.9–120.0 Hz) | 8.33 / 8.55–8.56 ms | 0.94; 0.97 ms | 45,877–46,920 | 601–602 |
| metal / gpu / max (240,585–254,429 presented) | 601–602 (119.6–119.7 Hz) | 8.33 / 8.50–8.66 ms | see note | 239,732–253,704 | 602–603 |
| wgpu / cpu / max (46,089–47,002 produced) | 601–602 (119.9–120.0 Hz) | 8.33 / 8.49–8.52 ms | 0.68; 0.69 ms | 45,387–46,331 | 601–602 |
| wgpu / gpu / max (85,008–86,775 presented) | 600–601 (119.9–120.0 Hz) | 8.33 / 8.52–8.56 ms | see note | 84,263–85,972 | 600–601 |

How to read this:
- At 60 Hz every generation was drawn, on both renderers and both paths, and the window drew only when a new frame arrived (window
  frames = updates). The interval p99 stays within 0.5 ms of 16.67 ms.
- In "max" mode both renderers drew at the full 120 Hz on both paths. Intervals longer than 1.5 × 8.33 ms per 600: metal cpu 0, 0;
  metal gpu 3, 2; wgpu cpu 1, 0; wgpu gpu 1, 1 (counted from the raw samples in results/bench/raw/surface-20261206T010829Z/).
- Latency definitions differ by path. **cpu**: from just before `Submit` to the end of the window frame that painted that generation.
  Exact, because `PresentedGeneration` is set by the paint. **gpu**: from just before `PresentNative` to the end of the first window
  frame at which that generation was the newest presented one. Core exposes no per-frame record of which native generation a frame
  drew, so this is an upper bound on "drawn" when the producer is slow, and meaningless in "max" mode, where something is presented
  every few µs (median 0.02 ms there, not shown). At 60 Hz the latency is constant within a run and depends on the phase between the
  producer timer and the display refresh, so the run-to-run spread (0.9–8.5 ms) is phase, not renderer cost.
- Producer cost per frame (p50): CPU fill 0.08–0.10 ms; GPU clear + commit 0.01–0.04 ms (Metal), 0.02–0.08 ms (wgpu). "max" mode
  busy-loops a core (and on the gpu path submits 17,000–50,000 command buffers per second). It is a stress case, not a usage pattern.
- An earlier CPU-path-only run (`surface-20261206T004122Z`, 01:41, 8/8 ok) gave
  the same picture.

## Earlier round: size (both variants) and Metal in a covered window (2026-12-06 00:43–00:53 CET, `GPX_BACKGROUND=1`)

Background launch (window ordered behind, never shown). Only Metal presents in this mode: with wgpu, startup got no first frame within
30 s (`startup-20261205T234318Z`, 0/2 ok) and datagrid traced only 10 presents per
600 frames (`datagrid-20261205T234850Z`, 3/3 FAIL). `./gx bench … --background`
still selects this mode.

### Size (Showcase)

`size-20261205T235239Z`; `./gx bench size --variants` packages both with `-p:GpxWgpu=true|false`.

| Variant | Executable | .app (sum of files) | DMG (UDZO) | __TEXT |
|---|---|---|---|---|
| with wgpu-native static lib (`GpxWgpu=true`, default) | 9,389,112 B | 9,390,383 B | 4,326,280 B | 8.7 MB |
| without (`GpxWgpu=false`, Metal only) | 3,790,584 B | 3,791,855 B | 1,839,103 B | 3.4 MB |
| wgpu-native cost | +5,598,528 B | | +2,487,177 B | |

Every bundle holds 3 files: the executable, Info.plist and PkgInfo. The executable links only /usr/lib and /System/Library. Publishing
gave 0 IL/AOT warnings.

### Startup, idle, scroll (Showcase, metal, covered window)

| Metric | Result | n | File |
|---|---|---|---|
| Startup warm, spawn → first frame commit | median 166.7 ms (147.1–172.1), p90 171.9 | 10 | `startup-20261205T235026Z` |
| Startup cold-ish (fresh bundle copy) | median 366.9 ms (340.4–476.7) | 3 | same |
| Idle phys_footprint 5 s after the first frame | 54.55 MiB (54.47–54.59); peak during startup 144.9 MiB; RSS 109.1 MiB | 3 | `idle-20261205T235038Z` |
| Idle CPU over 10 s | 0.0 % (max 0.1 %); 0 frames presented while idle | 3 | same |
| Scroll 10,000-row uniform_list, 600 frames at 1100×720 @2x, CPU per frame (Draw + native encode) | p50 5.98 / 7.16 / 7.36 ms, p95 6.40 / 7.63 / 8.11 ms, p99 6.45 / 7.71 / 8.15 ms | 3 runs × 600 | `scroll-20261205T235149Z` |
| Scroll GPU per frame (command buffer GPU time) | p50 0.48–0.61 ms, p95 0.92–1.27 ms | same | same |
| Scroll present interval (nominal 8.33 ms, 120 Hz) | 0 dropped frames, 0 missed vsyncs in each run; p99 interval 9.07–9.34 ms | same | same |

### DX12 DataGrid scroll (KitGallery, metal, covered window)

`./gx bench datagrid --runs 3` → `datagrid-20261205T234735Z`. The Gpx.Kit
DataGrid holds 100,000 rows and is scrolled 24 px per frame for 600 frames (K's `GPX_BENCH=datagrid-scroll`).

| Metric | Result (3 runs) |
|---|---|
| CPU per frame | p50 6.01–6.10 ms, p95 6.42–6.48 ms, p99 6.61–6.63 ms |
| GPU per frame | p50 0.88–0.93 ms, p95 1.33–1.39 ms |
| Layout nodes per frame, whole window (rendered node count) | 257–266, the same at every scroll offset: rows are virtualized |
| Presents | 664 traced per run, 0 dropped at 8.33 ms nominal |

### Signing cost (ad-hoc bundle seal, default since 2026-12-06 01:02)

The ad-hoc re-sign replaces the linker's signature. Its effect on the executable size depends on the binary:
| Executable | Linker-signed | Sealed (`codesign --force --sign -`) | Delta |
|---|---|---|---|
| Gpx.BaselineHello (23:36) | 1,218,384 B | 1,229,440 B | +11,056 B |
| Showcase (01:01, wgpu) | 9,405,896 B (publish output) | 9,369,360 B (package JSON `Showcase-20261206T000136Z`, evidence/INDEX.md `PKG/showcase-0001`) | −36,536 B |
The size table above was measured before the switch (linker-signed bundles).

### Dev loop (bench/Gpx.DevLoopApp: header + edited label + 40 rows; Debug JIT unless noted; metal)

| Path | Result | File |
|---|---|---|
| Fresh export copy: clean build → first frame | 3.54 s build + 0.91 s (4.45 s); with SDK + restore see ./gx bootstrap (H's DX runs) | `devloop-edits-20261205T235852Z` |
| No-op build → first frame | 1.16 / 1.17 s (build 0.96 s) | same |
| UI edit (app code) → build → first frame | 1.28 / 1.51 s | same |
| Core edit (src/Gpx, comment line) → build → first frame | 2.85 / 2.90 s | same |
| Host edit (src/Gpx.Platform.Mac C#) → first frame | 1.31 s | same |
| Native edit (native/src/*.m → shim rebuild) → first frame | 1.55 s | same |
| JIT warm edit → label visible (driver, includes launch) | median 1.59 s (1.46–1.70), build median 1.24 s, n=3 | `devloop-20261205T235357Z` |
| Hot reload (`dotnet watch`): start → first frame | 2.56 s / 4.41 s | `devloop-20261205T235443Z`, `devloop-20261206T000257Z` |
| Hot reload: method-body edit → presented frame | 279 / 50 / 48 ms and 279 / 60 / 57 ms (first edit of a session is slower); applied in place, no restart | same |
| Rude edit (`static class` → `sealed class`): automatic rebuild + restart → new label's first frame | 2.97 s (restart confirmed: "Restart is needed", app exited and relaunched) | `devloop-20261206T000257Z` |
| Native AOT publish after an edit (ILC runs every time) | clean 4.52 s, warm 4.33 s; exe 2.49 MB starts in 0.42 s with the edit visible | `devloop-20261205T235723Z` |

Interference: load average 5.1–7.4 during these runs, from other agents' builds (each result file lists the top processes). Repeat
on a quiet machine before comparing small differences.
