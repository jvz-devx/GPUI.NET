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
native/wgpu/fetch.sh <rid>       # wgpu-native next to the Gpx executable (needs unzip; rid: linux-x64, win-x64, osx-arm64)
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

## Windows and macOS

`tools/run_win.ps1` and `tools/run_bench.py` (mode `mac`, no hook) run the same matrix with the apps' in-app markers (no external present hook exists
there; SPEC.md explains why the markers are equivalent). See REPORT.md for what is valid on each machine.
