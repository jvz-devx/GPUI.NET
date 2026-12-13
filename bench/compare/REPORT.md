# Gpx vs Avalonia: December 11 baseline

These are historical results, not a performance sign-off for the current checkout. The main measurements
predate default view reuse, the new Wayland scheduling policy, Windows adapter selection and the low-memory
wgpu-native build. The Windows section was rerun on 2026-12-13 on main 7c9d128b after the VM's display setup changed; the
December 11 Windows numbers are kept there as history.
Do not extrapolate the memory savings from a patched DLL to a packaged build without measuring it.

For a new comparison, record the actual backend, binary hashes and refresh rate. Repeat the interleaved runs
in [the benchmark guide](README.md) with the same workloads on both sides. On Windows check both DX12 and
Vulkan on a normal-refresh display. On Wayland report time from input sample to presentation separately from
time from commit to presentation. Compare allocations per present as well as total CPU time.

The same data-grid app (SPEC.md) built on Gpx and on Avalonia 12.2.1, measured on real desktops on 2026-12-11. Every number
below is the median over 5 interleaved runs with the [min-max] range where it is given. Raw data and the exact builds are under
`results/`; each folder's `ENV.md` names the binaries and conditions. Anything not in a table here was not measured.

## Summary

Gpx wins on size, Linux startup and memory, CPU while scrolling and typing, and typing frame rate. On Windows (rerun on
2026-12-13) it uses less CPU and memory than Avalonia and is about 55 ms slower to the first frame. It loses on idle CPU with
the animation running on Linux, and on Wayland resize. On macOS (2026-12-13) built-in Metal beats Avalonia on every
workload measured; the wgpu renderer uses more idle CPU with the animation running than Avalonia. On Wayland scroll it matches Avalonia's frame rate,
and beats its latency only when the CPU runs at high clocks. At the default clocks Gpx pays about one refresh of latency for the
frame rate, while Avalonia keeps its latency with a frame loop that spins and holds the CPU at 3.8 GHz.

| | Linux (UHD 630) | Windows VM (2026-12-13, 7c9d128b; updated below for D3D11 + R16-IDLECPU) | macOS (M5 Pro, 120 Hz, 2026-12-13, 30881097) |
|---|---|---|---|
| Size, publish folder | Gpx 17.0 MB, Avalonia 40.8 MB | Gpx 14.6 MB, Avalonia 42.6 MB (December 11) | Gpx 11.4 MB (6.0 MB Metal only), Avalonia 40.8 MB |
| Startup, warm, to first frame | Gpx 181 ms, Avalonia 338 ms (X11) | Gpx 522.6 ms, Avalonia 467.3 ms (Gpx 217–231 ms with Direct3D 11 default) | Gpx 186 ms (Metal 194 ms), Avalonia 242 ms |
| Memory, idle | Gpx 88.8 MB, Avalonia 148.5 MB (X11) | Gpx 120.9 MB, Avalonia 141.4 MB (Gpx 80.5 MB idle-anim with D3D11 partial redraw) | Gpx Metal 121.6 MB, Avalonia 166.4 MB |
| CPU, idle with the animation | Gpx 43.3%, Avalonia 8.4% (X11) | Gpx 10.6%, Avalonia 18.3% (Gpx 5.0% / 0.835 ms/present after R16-IDLECPU + R16-D3D11-CPU) | Gpx Metal 5.5% (wgpu 9.1%), Avalonia 7.3% |
| Scroll | even on X11 (59.7 fps each); Wayland below | CPU Gpx 25.1%, Avalonia 44.7% (Gpx 18.5%, 60.0 fps, 0 missed with D3D11) | 120 fps each; CPU Gpx Metal 16.5%, Avalonia 21.8% |
| Typing into the filter | Gpx 54.6 fps, Avalonia 18.5 fps (X11) | not run | Gpx Metal 119.9 fps / 15.3% CPU, Avalonia 87.6 fps / 46.4% CPU |
| Resize | even on X11 after the fix; Gpx behind on Wayland | not run | Gpx Metal 120 fps / 39.3% CPU, Avalonia 116.5 slot fps / 58.1% CPU |

For later Linux idle CPU and allocation measurements, see [R15](#performance-lane-r15) and
[R16 animation CPU](#r16-animation-cpu).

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
| windows-vm | VM on an Intel N100 host: 2 vCPUs, 4 GB, Intel UHD virtual function (driver 32.0.101.7088); 640x480 session at 15.6 Hz on 2026-12-11, 1920x1080 at 60 Hz on the Intel output on 2026-12-13 | Windows 11 Enterprise Evaluation, build 26200 | `results/windows-vm/2026-12-11/`, `results/windows-vm/2026-12-13/` |
| macos-m5 | Apple MacBook Pro (Mac17,8), Apple M5 Pro (18 CPU cores, 20-core GPU), 48 GB, built-in display at 120 Hz ProMotion, 2x backing scale, on AC power | macOS 26.5.2, Xcode 26.6 | `results/macos-m5/2026-12-13/` |

## Size

Publish folder without `.dbg`/`.pdb` files, in MB (10^6 bytes).

| | Gpx exe | Gpx folder | Avalonia exe | Avalonia folder |
|---|---|---|---|---|
| linux-x64 | 7.7 | 17.0 (exe, libwgpu_native.so) | 26.9 | 40.8 (exe, libSkiaSharp, libHarfBuzzSharp) |
| linux-x64, Avalonia's Wayland build | | | 27.8 | 41.8 |
| win-x64 | 5.5 | 14.6 (exe, wgpu_native.dll) | 23.8 | 42.6 (exe, libSkiaSharp, libHarfBuzzSharp, av_libglesv2) |
| osx-arm64 (2026-12-13) | 11.4 (6.0 with `-p:GpxWgpu=false`) | 11.4 (single binary, wgpu linked statically) | 20.5 | 40.8 (exe, libAvaloniaNative, libHarfBuzzSharp, libSkiaSharp) |

Linux sizes are from the final builds. Windows sizes are from the build at 1490670d that produced the Windows results.

### Template and KitGallery, 2026-12-13

These are separate builds, not the DataGrid benchmark above. Gpx numbers are bytes on disk, before and after the
R16-SIZE changes on `653c2cbd`. The folder includes the executable and the one native library, without the separate
`.dbg` or `.pdb` file. [MewUI's deployment table](https://mewui.aprillz.net/#deployment-size) reports the main
executable in MB. The figures below are theirs, not reruns. They don't specify decimal or binary MB.

| Target | Gpx app | Exe before | Exe after | Folder before | Folder after | MewUI exe |
|---|---|---:|---:|---:|---:|---:|
| linux-x64 | HelloGpx | 7,004,928 | 5,682,720 | 16,331,464 | 15,009,256 | 4.82 MB |
| linux-x64 | KitGalleryLinux | 9,399,800 | 7,982,520 | 18,726,336 | 17,309,056 | 10.02 MB |
| win-x64 | HelloGpx | 4,732,416 | 3,895,296 | 13,455,360 | 12,618,240 | 3.65 MB |
| win-x64 | KitGalleryWin | 7,619,584 | 6,323,712 | 16,342,528 | 15,046,656 | 8.83 MB |
| osx-arm64 | HelloGpx | n/a | 10,110,456 | n/a | 10,110,456 | 3.44 MB |
| osx-arm64 | HelloGpx, `-p:GpxWgpu=false` | n/a | 4,611,672 | n/a | 4,611,672 | 3.44 MB |
| osx-arm64 | KitGallery | n/a | 11,718,088 | n/a | 11,718,088 | 8.02 MB |
| osx-arm64 | KitGallery, `-p:GpxWgpu=false` | n/a | 6,219,304 | n/a | 6,219,304 | 8.02 MB |

HelloGpx is the installed `gpx-app` template, including the click counter, two Kit buttons, theme switch and smoke test.
KitGallery includes its test driver and capture code. MewUI has different controls and workloads. Its Linux backend is
X11 with MewVG, Windows is Direct2D here, and macOS is MewVG on Metal. Gpx on Linux includes both Wayland and X11,
wgpu and a software fallback. The macOS rows were measured on 2026-12-13 at 30881097 (no Mac baseline before R16-SIZE exists).
On osx-arm64 Native AOT, Gpx's native shim and wgpu-native link statically, so the executable is the whole folder
(`otool -L` shows only system libraries). wgpu accounts for 5,498,784 bytes; `-p:GpxWgpu=false` drops it and runs on
Gpx's built-in Metal renderer. Both builds of HelloGpx drew 3/3 frames and KitGallery passed 21/21 self-test steps.
`-p:OptimizationPreference=Size` gives 10,027,592 bytes (4,528,776 without wgpu).

Linux ships `libwgpu_native.so` (9,326,536 bytes). The template drew 3/3 frames on X11 with hardware Vulkan.
The gallery passed 22/22 self-test steps there. Private clipboard and native accessibility export weren't checked.

Windows ships `wgpu_native.dll` (8,722,944 bytes). Both Windows measurements use the same renderer configuration,
before the separate D3D11 default change. They measure publish output on the Windows VM, not window startup.
When using built-in D3D11 without wgpu fallback, publish with `-p:GpxWgpu=false`. Verified after the size changes:
the folders then contain only the executable and symbols, so the shipping totals are 3,895,296 and 6,323,712 bytes.
The switch removes the DLL, not managed renderer code.

#### What changed

The Linux ILC dependency graph traced the legacy code-page provider to X11 input and `Process.Start` to an eagerly
initialized `xdg-open` delegate. XIM now uses glibc's converters. Apps that never open a file externally no longer
keep that launcher. ILC's map shows embedded resources falling from 636,045 to 23,281 bytes and
`System.Diagnostics.Process` method code from 34,150 to zero. Kit itself contributed only 31,937 bytes of method code
to the original template. Changing `UseSystemResourceKeys` saved zero bytes. Invariant globalization was already on.

The template and examples omit managed stack traces on Native AOT Release publishes. This removes the method map
(129,225 to 4 bytes on Linux), trims metadata and lets ILC fold identical methods. Pass `-p:StackTraceSupport=true`
for crash reports with managed frames. The Gpx package leaves that choice to the app. It enables compact runtime
data on win-x64 Release AOT (`-p:IlcDehydrate=false` to opt out).

On Linux, keeping managed stack traces takes HelloGpx back to 6,088,400 bytes. Choosing
`-p:OptimizationPreference=Size` with traces off brings it to 5,581,168 bytes on Linux and 3,828,224 on Windows.
The latter rounds to 3.65 MiB, not 3.65 decimal MB. Neither build establishes a win over MewUI Hello World.
Both default galleries are below MewUI's figures. These comparisons exclude native dependencies on both sides.

#### Reproduce

Use SDK 11.0.100 on each target OS, with the [pinned wgpu build](../../docs/WGPU.md#2-pin-and-provenance) staged.
Use fresh output directories for each revision. The walkthrough's work directory must be outside the checkout.

```sh
dotnet run --file packaging/first-hour.cs -- --pack --aot --window off --work ../size-walk
dotnet publish examples/KitGalleryLinux -c Release -r linux-x64 -o out/size-linux
dotnet publish examples/KitGalleryWin -c Release -r win-x64 -o out/size-win
```

Run only the matching gallery command. Read file lengths in `../size-walk/publish` and the gallery output, not allocated blocks.
For other template settings, republish `../size-walk/HelloGpx/HelloGpx` with `-t:Rebuild`, the target RID and a fresh output directory.
Linux CI runs the same walkthrough with a window and fails above 6,000,000 executable bytes. Using the original
feed with `--feed` instead of `--pack` failed at 7,004,928. Restoring traces alone on the new feed failed at 6,088,400.
To inspect the template, set the MSBuild environment
properties `IlcGenerateMapFile`, `IlcGenerateMstatFile` and `IlcGenerateDgmlFile` to `true` before the walkthrough.
Look in `../size-walk/HelloGpx/HelloGpx/obj/Release/net11.0/<rid>/native` for the map, MSTAT and scan graph.

#### Size versus speed

On Linux X11, publishing CompareGpx at `653c2cbd` with `-p:OptimizationPreference=Size` instead of `Speed` reduced
the executable from 8,048,288 to 7,530,432 bytes. Five interleaved runs on the UHD 630, medians [min, max]:

| Metric | Speed | Size |
|---|---:|---:|
| Cold startup, ms | 201.3 [189.2, 235.4] | 188.1 [172.8, 196.3] |
| Warm startup, ms | 142.6 [122.0, 169.9] | 164.2 [124.4, 187.7] |
| Animated idle CPU, % of one core | 14.5 [11.3, 14.8] | 14.8 [13.0, 15.6] |

The ranges overlap. The warm-start median was worse, so Size stays opt-in. The template uses the SDK's blended
default and the examples retain Speed. [Summary and raw runs](results/linux-uhd630/2026-12-13/r16-size/summary.md).
Use the [A/B recipe](README.md#quick-ab-of-one-scenario) with separate build trees, `--only startup,idle-anim`
and an absolute `--out` path so the present hook can write its logs.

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

## macOS

From [`results/macos-m5/2026-12-13/`](results/macos-m5/2026-12-13/), commit `30881097`, 5 interleaved runs per app (conditions in `ENV.md` there). Every window ran frontmost in the logged-in console session on the built-in Liquid Retina XDR display (`120 Hz` ProMotion, `2x` backing scale, so the `1280x820` logical window draws `2560x1640` pixels).

Because `CompareGpx` calls `Renderers.Register(new WgpuRendererFactory())`, running `CompareGpx` with no environment override selects wgpu over Metal (`GPX_DIAG` `renderer="wgpu"`, `backend="metal"`, `software=false` on all 30/30 runs). Setting `GPX_RENDERER=metal` selects Gpx's built-in native Metal renderer (`GPX_DIAG` `renderer="metal"`, `backend="metal"`, `software=false` on all 30/30 runs; built-in Metal is the default when `WgpuRendererFactory` is not registered). Avalonia ran on its native Metal backend (`native-metal`, Software fallback removed) on all 30/30 runs.

### macOS: startup, memory, idle CPU

| | Gpx Metal (`GPX_RENDERER=metal`) | Gpx wgpu (default) | Avalonia (Metal) |
|---|---|---|---|
| Startup warm, ms | 193.9 [181.5-203.5] | 186.1 [175.3-199.8] | 241.6 [213.8-288.2] |
| RSS idle, animation off, MB | 121.6 [121.5-121.9] | 128.0 [127.9-128.2] | 166.4 [166.3-166.6] |
| RSS idle, animation on, MB | 122.8 [122.7-123.2] | 130.0 [129.8-130.2] | 180.0 [179.5-180.1] |
| RSS after 60 s of scroll, MB | 150.5 [148.8-151.1] | 152.1 [133.0-157.4] | 185.8 [185.1-185.8] |
| CPU idle, animation on | 5.5% [5.2-5.7] | 9.1% [8.5-9.3] | 7.3% [6.9-7.5] |
| CPU idle, animation off | 0.0% [0.0-0.0] | 0.0% [0.0-0.0] | 0.0% [0.0-0.0] |
| Allocated during 30 s idle-anim, MB | 0.3 [0.3-0.3] | 0.4 [0.3-0.5] | 19.6 [19.6-19.8] |

RSS is external `ps` resident set size in MiB (matching in-app `Environment.WorkingSet` within `0.3` MiB on all workloads). On `startup-warm`, `ps` only captures one sample right after spawn (`4-6` MiB before library load completes), so startup RSS is omitted; in-app first-frame working set medians were `118.5` MiB (Gpx Metal), `125.2` MiB (Gpx wgpu), and `144.2` MiB (Avalonia).

### macOS: scroll, type, resize (120 Hz ProMotion)

macOS has no external present hook. Frame metrics come from in-app timestamps: `GPX_FRAME` `present_call_ns` (Gpx wgpu), `GPX_FRAME` `uptime_ns` commit time (Gpx Metal), and `CompositionBatch.Rendered` (Avalonia). Budget and missed-refresh counts use the display's `120 Hz` refresh grid (`8.333 ms`, over budget `> 12.5 ms`).

| Workload | | Gpx Metal (`GPX_RENDERER=metal`) | Gpx wgpu (default) | Avalonia (Metal) |
|---|---|---|---|---|
| Scroll, 60 s | fps / missed (of ~7,200) | 120.0 [119.9-120.0] / 2 [0-6] | 119.9 [119.8-120.0] / 5 [3-12] | 120.0 [119.9-120.0] / 8 [6-13] |
| | p50 / p95 / p99 interval, ms | 8.3 / 8.7 / 8.9 | 8.3 / 8.7 / 8.9 | 8.3 / 8.9 / 9.2 |
| | CPU | 16.5% [14.7-17.2] | 20.0% [18.0-20.7] | 21.8% [20.4-22.4] |
| | RSS, MB | 150.5 [148.8-151.1] | 152.1 [133.0-157.4] | 185.8 [185.1-185.8] |
| | allocated, MB (KB / present) | 467.6 (66.5 KB) | 486.8 (69.3 KB) | 609.6 (86.7 KB) |
| Type, 20 s | fps / missed (of ~2,400) | 119.9 [119.9-120.0] / 4 [1-5] | 120.0 [119.8-120.0] / 7 [5-9] | 87.6 [87.4-88.0] / 727 [719-736] |
| | p50 / p95 / p99 interval, ms | 8.3 / 8.9 / 10.4 | 8.3 / 8.8 / 10.3 | 8.3 / 46.0 / 70.4 |
| | CPU | 15.3% [13.4-15.5] | 17.1% [16.3-18.1] | 46.4% [45.9-46.9] |
| | RSS, MB | 142.0 [123.3-142.9] | 158.1 [157.3-158.7] | 230.1 [229.0-230.4] |
| | allocated, MB (KB / present) | 268.9 (114.7 KB) | 275.2 (117.5 KB) | 2,699.5 (1,580.5 KB) |
| Resize, 20 s | fps / slot_fps / missed | 120.0 / 119.6 / 1 [0-3] | 119.3 / 119.3 / 15 [6-40] | 132.6 / 116.5 / 6 [1-126] |
| | p50 / p95 / p99 interval, ms | 8.3 / 9.0 / 9.8 | 8.3 / 10.5 / 11.3 | 8.1 / 9.5 / 10.9 |
| | CPU | 39.3% [38.9-40.0] | 42.6% [42.0-43.6] | 58.1% [52.3-68.2] |
| | RSS, MB | 146.2 [146.1-147.5] | 152.9 [152.4-153.1] | 182.4 [181.7-186.1] |
| | allocated, MB (KB / present) | 865.6 (369.6 KB) | 865.9 (372.3 KB) | 690.3 (260.5 KB) |

What the macOS tables show:

- **Built-in Metal beats Avalonia across every measured workload except resize allocation.** On `idle-anim` at 120 Hz, Gpx Metal uses 5.5% CPU (25% less than Avalonia's 7.3%), 122.8 MB RSS (32% less), and 0.3 MB allocated over 30 s (vs 19.6 MB). On `scroll`, both hold 120.0 fps while Gpx Metal uses 24% less CPU, 19% less RSS, and 23% less allocation. On `type`, Gpx Metal holds 119.9 fps (4 missed refreshes, 15.3% CPU, 268.9 MB allocated) while Avalonia drops to 87.6 fps (727 missed refreshes, p99 70.4 ms, 46.4% CPU, 2,699.5 MB allocated). On `resize`, Gpx Metal holds 120.0 fps with 1 missed refresh at 39.3% CPU vs Avalonia's 58.1% CPU (Avalonia allocates 20% less during resize: 690.3 vs 865.6 MB, and commits multiple composition batches per refresh at 132.6 presents/s).
- **Gpx wgpu beats Avalonia on startup, memory, scroll, type, and resize CPU, and trails Avalonia on idle-anim CPU (9.1% vs 7.3%).** Compared with Gpx Metal, wgpu is slightly faster on warm startup (186.1 vs 193.9 ms), but uses more CPU on idle-anim (9.1% vs 5.5%), scroll (20.0% vs 16.5%), type (17.1% vs 15.3%), and resize (42.6% vs 39.3%), and misses more frames on resize (15 vs 1).

### macOS: caveats

- macOS has no external present hook, so frame counts come from in-app timestamps (see above), and the idle workloads
  run untraced: frame tracing alone adds about 1 percentage point of CPU.
- Absolute numbers aren't comparable with Linux and Windows: this Mac runs at 120 Hz and draws 2x the pixels.
- `slot_fps` can read 93-112 on a few 120 Hz runs while `fps` is 120.0 and `p99` stays under 10.4 ms: sub-millisecond
  jitter moves frames across 8.333 ms bin edges. Read it with `fps`, `p95`/`p99` and `missed`.
- One run (`013-gpx-metal-type`) was redone because the Metal renderer's stderr frame line interleaved with `CMP_DONE`
  and cut it; the discarded run had finished normally at 120 Hz. No run lost focus or dropped to the 30 Hz background
  rate (`retried.log`). `run_bench.py` now skips a corrupted marker line instead of crashing, checks the frontmost app
  on macOS and retries an unfocused or cut run; `analyze.py` accepts hardware Metal and takes `--refresh-hz`
  (the macOS summary uses `--refresh-hz 120`).
- Not measured on macOS: cold startup (no unprivileged page-cache eviction), photon latency, real-device input latency
  and power.

## Windows

From `results/windows-vm/2026-12-13/r16-main`, main 7c9d128b, 5 interleaved runs (binaries and conditions in
`results/windows-vm/2026-12-13/ENV.md`). The VM now shows its desktop at 1920x1080 and 60 Hz on the Intel output, so Gpx runs on DX12 on the Intel adapter
with DirectComposition, Avalonia's ANGLE runs on the Intel D3D11 driver, and both draw about 60 frames a second. Windows has
no present hook, so frame rates and frame times are not reported.

| | Gpx (DX12) | Gpx (Vulkan, `GPX_WGPU_BACKEND=vulkan`) | Avalonia (ANGLE on D3D11) |
|---|---|---|---|
| Startup warm, ms | 522.6 [518.3-629.9] | 268.4 [264.7-297.9] | 467.3 [456.0-552.8] |
| Working set idle, MB | 120.9 [120.9-122.1] | 132.9 [132.8-133.1] | 141.4 [139.1-142.1] |
| Working set idle with the animation, MB | 125.2 [125.2-126.4] | 152.5 [152.3-152.9] | 163.9 [163.4-173.0] |
| Working set after 60 s of scroll, MB | 130.6 [130.5-130.8] | 158.4 [157.9-158.5] | 170.3 [170.1-175.1] |
| CPU idle, animation on | 10.6% [9.7-11.0] | 13.3% [11.5-16.6] | 18.3% [16.0-19.3] |
| CPU idle, animation off | 0.0% | 0.1% | 0.0% |
| CPU during scroll | 25.1% [24.9-26.9] | 32.3% [31.5-32.6] | 44.7% [43.4-45.3] |
| Allocated during scroll, MB | 313.3 | 313.6 | 337.3 |

Single switches on the same build (`r16-arms`, startup warm and idle with the animation, 5 runs each):

| Arm | Startup warm, ms | CPU idle, animation on | Working set, MB |
|---|---|---|---|
| main (instrumented build) | 522.5 [510.8-545.3] | 10.1% [9.2-11.4] | 125.2 [125.2-125.6] |
| memory hint off | 541.6 [538.2-686.2] | 11.0% [9.7-11.3] | 293.3 [289.5-293.6] |
| old busy bar (`CMP_GPX_BAR=anim`) | 522.1 [510.2-640.7] | 11.9% [10.7-12.6] | 118.4 [118.3-118.7] |
| partial redraw off (`GPX_WGPU_PARTIAL=0`) | 518.8 [514.7-708.6] | 8.8% [7.9-9.5] | 124.6 [124.6-124.8] |
| D3D11 renderer (`GPX_RENDERER=d3d11`) | 192.6 [181.1-204.4] | 8.4% [7.9-8.6] | 109.3 [109.2-109.4] |

The memory hint (wgpu-native's MemoryUsage, set since a44e7f3b) is what keeps the working set at 125 MB instead of 293 MB.
The D3D11 row is computed from the runs, since `tools/analyze.py` only summarizes wgpu runs.

Startup (single diagnostic runs, `diag.txt`): the DX12 context is ready after about 150 ms (adapter 69 ms, device 52 ms), then
the first frame compiled its pipelines one after another with FXC on the UI thread: quad 118 ms, shadow 60 ms, monochrome
sprites 21 ms. Vulkan creates a pipeline in about 2 ms. Creating every pipeline on a background thread from the moment the
surface format is known (R16-PREWARM, cc3d1042) measured, in `r16-prewarm` (5 runs each):

| | main 7c9d128b | with the change |
|---|---|---|
| Startup warm, ms | 514.3 [512.6-598.2] | 475.5 [464.9-487.1] |
| Startup warm with an image in the first frame, ms | 549.1 [543.9-601.8] | 506.3 [496.8-520.9] |
| CPU idle, animation on | 10.5% [9.5-11.9] | 11.1% [10.6-11.3] |
| Working set idle with the animation, MB | 125.5 [125.5-126.8] | 126.0 [125.7-127.2] |

An image shown 300 ms after the first frame reached the screen on the next frame in both builds (16.7 and 16.9 ms after the
request). On Linux the change left startup, idle-anim and scroll unchanged (`results/linux-uhd630/2026-12-13/r16-prewarm-*`).

Memory (VMMap at the end of idle-anim, `diag.txt`): Gpx on DX12 holds 123 MB, of which 60 MB private data, 42 MB images
(mostly the Intel driver) and 20 MB heap; the D3D11 renderer holds 101 MB.

### Direct3D 11 as the default

Since R16-D3D11DEFAULT, Auto uses the built-in Direct3D 11 renderer on a hardware device and wgpu only when there is none
(docs/WINDOWS-BACKEND.md). Same build, 5 interleaved runs, `results/windows-vm/2026-12-13/r16-d3d11default`:

| | Auto (Direct3D 11) | `GPX_RENDERER=wgpu` (DX12) |
|---|---|---|
| Startup warm, ms | 217.2 [195.5-291.0] | 480.2 [473.3-735.5] |
| CPU idle, animation on | 8.6% [8.1-9.2] | 11.1% [10.0-12.2] |
| Working set idle with the animation, MB | 103.0 [101.1-109.2] | 125.8 [125.5-125.9] |
| CPU during scroll | 22.8% [21.7-23.2] | 25.2% [24.2-28.2] |
| Working set after 60 s of scroll, MB | 107.5 [107.4-113.7] | 131.1 [130.5-131.2] |
| Allocated during scroll, MB | 313.4 | 313.6 |

The tables above were measured before this change, with wgpu on DX12.

### Direct3D 11 partial redraw and R16-IDLECPU

After R16-IDLECPU (retained animation scene ranges, pure-canvas animation patching) and R16-D3D11-CPU (D3D11 `GlyphVersion`
skip, batch reuse, spatial `DamageBatches`, `ClearView` partial clears, early full-damage bailout, and active-console
`WindowsPresentGate` fast-path), 5 interleaved Native AOT runs on the same 1920x1080 60 Hz Windows VM
([builds and raw data](results/windows-vm/2026-12-13/r16-d3d11-cpu/ENV.md); in-app `GPX_FRAME` timestamps for presents, missed
frames, and `tools/check_idle_cpu.py --allow-in-app`):

| Metric | D3D11 partial (default) | D3D11 full (`GPX_D3D11_PARTIAL=0`) | wgpu (DX12) | Avalonia (`r16-main`, same VM) |
|---|---|---|---|---|
| Startup warm, ms | 230.6 [219.5-231.6] | 226.4 [206.4-329.0] | 532.9 [522.4-541.7] | 467.3 [456.0-552.8] |
| Idle-anim: CPU | 5.0% [4.8-5.3] | 6.4% [5.5-7.0] | 7.1% [6.6-7.2] | 18.3% [16.0-19.3] |
| Idle-anim: ms/present (`check_idle_cpu.py`) | 0.835 [0.805-0.887] | 1.071 [0.909-1.175] | 1.182 [1.102-1.200] | - |
| Idle-anim: D3D11 draw encode (`f_cpu`), ms | 0.155 [0.140-0.170] | 0.253 [0.249-0.296] | - | - |
| Idle-anim: Working set, MB | 80.5 [78.2-81.3] | 88.2 [88.2-88.3] | 118.7 [118.4-120.0] | 163.9 [163.4-173.0] |
| Idle-anim: Presents / missed (30 s) | 1,801 / 0 [0-7] | 1,801 / 0 [0-0] | 1,802 / 0 [0-0] | - |
| Scroll: CPU (60 s) | 18.5% [17.5-18.7] | 18.0% [17.5-18.4] | 19.3% [19.1-21.3] | 44.7% [43.4-45.3] |
| Scroll: D3D11 draw encode (`f_cpu`), ms | 0.439 [0.435-0.443] | 0.420 [0.414-0.426] | - | - |
| Scroll: Working set, MB | 108.0 [108.0-108.1] | 107.7 [107.7-108.2] | 131.2 [129.9-131.7] | 170.3 [170.1-175.1] |
| Scroll: Presents / missed (60 s) | 3,600 / 0 [0-0] | 3,599 / 0 [0-55] | 3,600 / 0 [0-102] | - |
| Scroll: Allocated, MB | 283.6 | 283.4 | 291.5 | 337.3 |

Partial redraw on D3D11 now beats full redraw on idle-anim in both CPU (5.0% vs 6.4%, non-overlapping; 0.835 vs 1.071 ms/present)
and working set (80.5 vs 88.2 MB, -7.7 MB), and beats Avalonia by 3.7x on idle-anim CPU, 2.4x on scroll CPU, and 2.0x on
startup. Compared against `origin/main` `0797bbfa` (`results/windows-vm/2026-12-13/r16-d3d11-cpu/base` and paired `ab`),
R16-D3D11-CPU cut D3D11 draw encode time (`f_cpu`) by 38.6% on idle-anim (`0.228 [0.225-0.239] -> 0.140 [0.140-0.172]` ms
paired) and 11.0% on scroll (`0.493 [0.491-0.510] -> 0.439 [0.435-0.443]` ms, reducing the scroll partial-vs-full draw penalty
from +0.068 ms to +0.019 ms). Total process idle-anim CPU in the paired A/B stayed at the ~0.83–0.91 ms/present (~5.0–5.5%)
floor (`0.904 [0.870-0.928]` vs `0.910 [0.857-0.963]` ms/present), because stack sampling shows Gpx core (`0.057 ms`) plus
D3D11 draw encode (`0.140 ms`) are now ~22% of process CPU, while ~78% sits in the Intel D3D11On12 driver, DXGI `Present1`,
and `VsyncThread`'s 60 Hz `DwmFlush()` loop.

### December 11 (history)

From `results/windows-vm/2026-12-11/main`, built at 1490670d. The VM's display setup was different then: a 640x480 session
composited at about 15.6 Hz, with Gpx drawing on DX12 and presenting across adapters, and windows clamped to 644x461. These
numbers are not comparable with the ones above. Frame rates and frame times from that setup are not valid and are not reported.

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

## R16 animation CPU

The same Linux workstation and Kit.ProgressBar workload, 2026-12-13. Each result is the median of five
30-second Native AOT trials. We divide process CPU time by actual presents in each workload interval,
then take the median. See [builds and raw data](results/linux-uhd630/2026-12-13/r16-idlecpu-frame/ENV.md).

| Protocol | 88d6102b, R15 ms/present | R16-IDLECPU-FRAME, ms/present | R16-IDLECPU-ANIMPATCH, ms/present | CPU | Presents | Alloc/present | CPU MHz |
|---|---:|---:|---:|---:|---:|---:|---:|
| X11 | 2.82 | 1.532 [1.458-1.582] | 1.269 [1.257-1.286] | 7.6% | 1791 | 230 B | 1093 |
| Wayland | 3.01 | 1.453 [1.421-1.480] | 1.196 [1.185-1.212] | 7.1% | 1791 | 484 B | 1096 |

The first series (`r16-idlecpu-frame`) interleaved the previous and new builds while other local work raised CPU clocks up to
3,400 MHz; the R16-IDLECPU-FRAME column uses the quieter repeat (`r16-idlecpu-rebase`, 1100 MHz), and R16-IDLECPU-ANIMPATCH
uses the quiet five-repetition run (`r16-idlecpu-animpatch`, 1093–1096 MHz, X11 and Wayland interleaved).
The R15 column is historical (Avalonia in R15: 1.56 ms/present on X11, 2.40 ms/present on Wayland). We did not rerun Avalonia.

The local 1.5 ms budget now passes on both X11 (1.269 ms/present) and Wayland (1.196 ms/present). The
[work-counter and animation-patch tests](../../tests/Gpx.Core.Tests/AnimationPaintTests.cs) do not depend on clock speed:
with 30 or 240 unchanged rows, a warm animation frame patches one quad, coalesces nothing and copies
no recorded scene ranges or line keys; when every `RequestAnimationPaint` call comes from pure-paint `Canvas` elements,
consecutive animation frames repaint only those canvases into their recorded scene slots while keeping the input frame,
element states, text ownership and accessibility tree in place (falling back immediately on input, invalidation, `State<T>`
changes or primitive-count changes). Run [the local CPU check](README.md#local-idle-animation-cpu-budget) to catch changes
in costs outside those counters.

An unchanged view can now keep its scene ranges, line-cache entries and element state. Animation frames
reuse the batch order when the changed pixel footprints preserve the overlap graph and search budget, and pure-paint
animated canvases bypass walking unchanged root elements and rebuilding unchanged input/dispatch trees.
Linux polls one timerfd per dispatcher. The wgpu renderer clips batches to the damaged region, updates only changed
instance spans in its previous-frame mirror, reuses unchanged batch metadata and keeps the same glyph, uniform and clear buffers.

In the [AOT profiles](results/linux-uhd630/2026-12-13/r16-idlecpu-frame/PROFILES.md) before the animation-patch step, coalescing fell from
20% to 2% of X11 user samples and text finishing from 6.6% to 0.3%, while prepaint and paint still accounted
for 22% (which the pure-canvas animation patch eliminates on steady animation frames). Intel Vulkan, libc and wgpu remain the floor:
the driver still initializes command buffers for submission and the renderer blits the retained target to the swapchain each frame.

## Wins and losses

Gpx ahead:
- size: 2.4x smaller on Linux, 2.9x on Windows;
- Linux startup: 39-47% less time to the first frame, cold and warm, X11 and Wayland;
- Linux memory: 40% less at idle, 34-43% less after scrolling;
- typing into the filter: 3x the frame rate, a ninth of the missed refreshes (X11);
- Wayland scroll at high clocks: about the same frame rate, 1.2 ms less latency, a sixth of the CPU;
- CPU while scrolling: slightly lower on X11, about a third of Avalonia's on Wayland;
- allocation per present on Linux, after the R15 performance lane: below Avalonia in idle-anim, scroll and type on X11 and
  Wayland;
- Windows (VM, 2026-12-13): 42% less CPU at idle with the animation, 44% less while scrolling, 14-24% less working set.

Even:
- X11 scroll and X11 resize (after the fix).

Gpx behind:
- CPU at idle with the animation running on Linux: 5x Avalonia on X11 and 2.7x on Wayland in the December 11 runs. Gpx
  rebuilt and redrew the whole window every frame for a 64 px progress bar. After the R15 performance lane (paint-only
  animation frames) it was 2.2x Avalonia's CPU on X11 and 1.5x on Wayland, 1.8x and 1.25x per present.
  [R16](#r16-animation-cpu) reduced Gpx's per-present cost again. The last paired Avalonia measurement is R15.
- Wayland latency at default clocks: one refresh more than Avalonia while frames do not fit (above).
- Wayland resize: fewer displayed frames at one in flight, more latency at two.
- Windows startup (VM, 2026-12-13): 522.6 ms to Avalonia's 467.3 ms on DX12, mostly FXC pipeline compiles on the first
  frame; 475.5 ms with background pipeline creation (cc3d1042). Direct3D 11, the default since R16-D3D11DEFAULT, reaches
  it in 217.2 ms.

## Not measured

- **macOS cold startup, latency and power, and other Macs.** The macOS numbers above come from one M5 Pro at 120 Hz.
  To rerun from the repository root with the .NET 11 SDK and Xcode's Metal toolchain:

  ```sh
  native/wgpu/fetch.sh osx-arm64
  dotnet publish bench/compare/gpx/CompareGpx.csproj -c Release -r osx-arm64 -o out/gpx
  dotnet publish bench/compare/avalonia/CompareAvalonia.csproj -c Release -r osx-arm64 -o out/avalonia
  python3 bench/compare/tools/run_bench.py --out mac-run --reps 5 --app gpx-wgpu=mac:out/gpx/CompareGpx \
    --app gpx-metal=mac:out/gpx/CompareGpx:GPX_RENDERER=metal --app avalonia=mac:out/avalonia/CompareAvalonia
  python3 bench/compare/tools/analyze.py mac-run --refresh-hz 120
  ```

  Run it from the logged-in console session with the windows in front. Windows opened over SSH while someone else uses the Mac
  stay inactive, and Gpx throttles inactive windows to 30 Hz by design.
- **Windows frame rates, frame times, cold startup, typing and resize.** The VM composites at 15.6 Hz, and a cold start needs a
  file cache flush that the Windows runner does not do.
- **Latency on X11, Windows and macOS.** The method needs Wayland's presentation feedback.
- **Input latency from a real device.** The workloads sample time, not input events.
- **Power.** The RAPL energy counters need root on this machine.
- **Other GPUs.** Every Linux number is from one UHD 630 at a 350 MHz GPU clock.
