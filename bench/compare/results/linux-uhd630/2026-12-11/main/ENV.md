# linux-uhd630, 2026-12-11, main run

- Machine: Intel Core i5-8400 (6 cores), Intel UHD 630 (CFL GT2), 16 GB. intel_pstate powersave governor, EPP
  balance_performance (not changed). One 1920x1080 output at 60 Hz, scale 1.
- OS: NixOS, kernel 6.18.59, GNOME Shell 50 / Mutter 50 live Wayland session, XWayland 24.1 for the X11 runs, Mesa 26.2.5
  (anv Vulkan, iris GL).
- Session idle (no user input for days), screen unlocked, output on. Other agents' builds and git traffic ran on the machine at
  times (load average 0.7-1.6 at the start); runs were interleaved so both frameworks saw the same background.
- Builds (local, `nix develop`, .NET SDK 11.0.100, Native AOT, linux-x64, Release):
  - CompareGpx at 36bbceca (the grid rendered inline in CompareView, before the GridPane split; same element tree), sha256
    f7ed17838644ac32..., wgpu-native 29.0.1.1 (be0d8270dd9d78e1...).
  - CompareAvalonia, Avalonia 12.2.1 + Avalonia.Controls.DataGrid 12.1.2, X11 build 798418788a05a959..., Wayland build
    (`-p:CmpWayland=true`) 3568861533254c41...; libSkiaSharp.so 66c856eaf1a47a00..., libHarfBuzzSharp.so 1d5c3afef13545bf...
- Renderers seen in every run: Gpx `GPX_DIAG renderer=wgpu backend=vulkan software=false` (Fifo present mode); Avalonia X11 GLX
  (PresentPixmap via Mesa DRI3), Avalonia Wayland EGL. Gpx X11 frame clock: RandR 16.677 ms.
- Runner: tools/run_linux.py, the hook-only predecessor of tools/run_bench.py (same measurement code), 5 repetitions,
  140 runs, all rc=0. `runs/*.json.gz` hold every run (markers, presents, /proc and frequency samples); `summary.md` is
  `tools/analyze.py` output.
