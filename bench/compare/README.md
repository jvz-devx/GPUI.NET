# Gpx vs Avalonia comparison

Evidence tools, not part of `Gpx.slnx`, the gate or `pr-check`. SPEC.md defines the app and every measurement; REPORT.md has the
results; raw data lives in `results/<machine>/<date>/`.

```
bench/compare/
  SPEC.md, REPORT.md
  Directory.Build.props   shared build settings (Native AOT, Speed, self-contained) for both apps
  shared/CompareCore.cs   data, filter, workloads, CMP_* markers; compiled into both apps
  gpx/                    the app on Gpx + Gpx.Kit
  avalonia/               the app on Avalonia 12.2.1 + Avalonia.Controls.DataGrid 12.1.2
  tools/                  present hook, runners and analysis
  results/                raw runs and summaries per machine and date
```

## Build

Run from the repository root, inside `nix develop` on Linux (it provides the .NET 11 SDK and clang for Native AOT). Native AOT does
not cross-compile between operating systems, so build each OS's binaries on that OS.

```sh
native/wgpu/fetch.sh <rid>       # build on the target host: linux-x64, win-x64 or osx-arm64
dotnet publish bench/compare/gpx/CompareGpx.csproj -c Release -r <rid> -o out/gpx
dotnet publish bench/compare/avalonia/CompareAvalonia.csproj -c Release -r <rid> -o out/avalonia
# Linux only, Avalonia's opt-in Wayland backend (separate binary so the default build's size stays Avalonia's default):
dotnet publish bench/compare/avalonia/CompareAvalonia.csproj -c Release -r linux-x64 -p:CmpWayland=true -o out/avalonia-wayland
```

Add `-p:PublishAot=false` for a JIT self-contained build.

## Run by hand

Without `CMP_WORKLOAD` both apps are normal interactive apps. Scripted runs:

```sh
CMP_WORKLOAD=scroll CMP_SECONDS=10 out/gpx/CompareGpx       # idle | scroll | type | resize; CMP_ANIM=0 stops the animation
CMP_EXIT_AFTER_FIRST_FRAME=1 out/avalonia/CompareAvalonia    # startup: quits after the first frame
```

Each app writes `CMP_*` lines to stderr (`CMP_FIRST_FRAME`, `CMP_WORKLOAD_START`, `CMP_DONE` with CPU time, working set and GC
counts). Gpx needs `GPX_DIAG=1` to log its renderer; `GPX_LINUX_BACKEND=x11|wayland` picks the Linux backend. Avalonia uses X11
unless built with `-p:CmpWayland=true` and run with `CMP_AVALONIA_WAYLAND=1`.

## Linux measurements

```sh
cc -O2 -shared -fPIC -o presenthook.so bench/compare/tools/presenthook.c -I<libxcb dev>/include -ldl
python3 bench/compare/tools/run_bench.py --out <dir> --hook presenthook.so \
  --app gpx-x11=x11:out/gpx/CompareGpx --app avalonia-x11=x11:out/avalonia/CompareAvalonia \
  --app gpx-wayland=wayland:out/gpx/CompareGpx --app avalonia-wayland=wayland:out/avalonia-wayland/CompareAvalonia --reps 5
python3 bench/compare/tools/analyze.py <dir>
```

`tools/linux-env.sh <x11|wayland>` builds the library path and display variables for the session (NixOS: libraries from nixpkgs plus
`/run/opengl-driver/lib`). Hold the desktop for the whole run: the runner opens real windows that must stay unoccluded.

The [pinned native build](../../docs/WGPU.md#2-pin-and-provenance) requires rustup, Cargo, a native linker and libclang
on first use. Check the renderer and version in each run's diagnostics before comparing results.
The analyzer excludes failed runs, missing first frames and unconfirmed hardware rendering from the medians.
It still records the run IDs in `failed_runs` and exits nonzero. A missing frame stream on a platform without a
hook leaves frame-rate metrics blank. Allocation per present uses only presents inside the workload interval.

## Quick A/B of one scenario

To compare two Gpx builds (or one build with two settings) on one workload, publish each build to its own folder and give each
an `--app` entry. `run_bench.py` interleaves the apps inside every repetition and reverses their order on odd repetitions (rep 1: a, b;
rep 2: b, a; ...), so slow drift such as thermals hits both sides alike.

```sh
dotnet publish bench/compare/gpx/CompareGpx.csproj -c Release -r linux-x64 -o out/gpx-a     # on the base commit
dotnet publish bench/compare/gpx/CompareGpx.csproj -c Release -r linux-x64 -o out/gpx-b     # on the change
python3 bench/compare/tools/run_bench.py --out ab-idle --hook presenthook.so --reps 5 --only idle-anim \
  --app a=x11:out/gpx-a/CompareGpx --app b=x11:out/gpx-b/CompareGpx
python3 bench/compare/tools/analyze.py ab-idle      # writes ab-idle/summary.md: median [min-max] over the 5 runs
```

- `--app NAME=MODE:BINARY:VAR=v,VAR=v` sets environment variables for that app only, so one binary can be its own A/B:
  `--app plain=x11:out/gpx/CompareGpx --app cached=x11:out/gpx/CompareGpx:CMP_GPX_CACHED=1`.
- `--only` takes any of `startup,idle-anim,idle-static,scroll,type,resize`. Each idle run lasts 30 s, scroll 60 s, type and
  resize 20 s, so 5 reps of idle-anim for two apps take about 6 minutes.
- Read `cpu_mhz` and `gpu_mhz` in the summary next to every result. The runner samples both every 100 ms, and on an iGPU laptop
  the clock regime moves frame times and CPU % more than many code changes do. A compile or another app running at the same
  time raises the clocks and makes the numbers look better than they are, so keep the machine idle.
- `slot_fps` counts the 60 Hz refresh slots per second that received at least one new frame; `fps` counts presents. They differ
  when an app presents twice inside one refresh.

## Local idle-animation CPU budget

On the UHD 630 workstation, run the Native AOT build on both protocols with the present hook. This is a local check, not a CI gate.

```sh
python3 bench/compare/tools/run_bench.py --out idle-check --hook presenthook.so --only idle-anim --reps 5 \
  --app gpx-x11=x11:out/gpx/CompareGpx --app gpx-wayland=wayland:out/gpx/CompareGpx
python3 bench/compare/tools/check_idle_cpu.py idle-check --max-ms 1.5
```

The check uses the analyzer's process CPU fraction times elapsed workload milliseconds divided by hook presents inside
that interval. It fails if either median exceeds the limit, fewer than five trials exist per app, or a trial is invalid.
For an existing run, pass `--app NAME` for each Gpx series to check. It accepts both JSON and gzipped JSON in `runs/`.

## Diagnostic switches

These settings can change timing. Keep diagnostic runs separate from the reported measurements.

| Variable | App | Effect |
|---|---|---|
| `CMP_GPX_CACHED=1` | Gpx | renders the grid pane as `AnyView.Cached`, the documented way to skip rebuilding unchanged views |
| `CMP_GPX_BAR=anim` | Gpx | animates a plain bar with `WithAnimation` (the root view renders every frame), as before 2026-12-13, instead of `Kit.ProgressBar` |
| `CMP_GPX_PHASES=1` | Gpx | attaches an `IWindowInspector` and prints `CMP_PHASES` with summed layout, paint and platform-draw ms. The inspector turns view caching off |
| `CMP_ALLOCTRACE=1` | both | prints `CMP_ALLOC`, the top 30 allocated types from the runtime's allocation-tick events (sampled about every 100 KB) |
| `GPX_TRACE_FRAMES=1` | Gpx | prints one `GPX_FRAME` line per frame with CPU, acquire and present times; add `GPX_WGPU_TIMESTAMPS=1` for GPU time |

## Latency on Wayland

`tools/latency.sh` measures what the compositor actually showed and how old the shown frame's content was. The present hook adds
its own `wp_presentation.feedback` before every commit that follows an attach (`CMP_PRESENT_FEEDBACK=1`), so it gets the vblank
counter (MSC) and presentation time of each frame without touching the app. The apps print, with `CMP_TRACE_SAMPLES=1`, the time
they sampled the workload position. Gpx samples once per frame. Avalonia's Wayland backend runs `RequestAnimationFrame` about
every 0.25 ms with a new composition batch each time, so it also prints when its render thread took in each batch
(`CMP_BATCHES`), and a frame's sample is that of the newest batch taken in before the frame's commit.

```sh
bench/compare/tools/latency.sh lat-scroll 5 scroll presenthook.so \
  gpx=out/gpx/CompareGpx avalonia=out/avalonia-wayland/CompareAvalonia
python3 bench/compare/tools/latency.py lat-scroll   # re-analyse: runs.jsonl and summary.md
```

- `latency_ms_*` is the presentation time minus the frame's sample (sample-to-photon), split into `sample_to_commit` (the app's
  frame work) and `commit_to_presented` (the compositor and the display). `latency_newest_sample_ms_p50` pairs with the newest
  sample before the commit instead; for Avalonia the two differed by 0.3 ms.
- `displayed_fps` counts distinct vblanks that showed a new frame; `empty_vblanks` counts the vblanks between them that showed none.
  These come from the compositor, so prefer them to the hook's present-interval metrics on Wayland.
- Log `cpu_mhz` with every result. To measure at high clocks, keep one core busy (`while :; do :; done`) during the whole run;
  Avalonia's Wayland backend does that by itself.

## Windows and macOS

`tools/run_win.ps1` and `tools/run_bench.py` (mode `mac`, no hook) run the same matrix with the apps' in-app markers (no external present hook exists
there; SPEC.md explains why the markers are equivalent). See REPORT.md for what is valid on each machine.
