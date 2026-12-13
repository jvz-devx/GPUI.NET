# linux-uhd630, 2026-12-13, performance lane R15

Same machine as `../2026-12-11/main/ENV.md` (i5-8400, UHD 630, GNOME Shell / Mutter 50, Mesa 26.2.5, NixOS kernel 6.18.59,
one 1920x1080 output at 60 Hz). Every build is Native AOT, linux-x64, Release, .NET SDK 11.0.100 (global.json), built on a
remote Linux builder. Every Gpx build ships the same libwgpu_native.so (b7fcd9fdd3bf48cd), wgpu-native 29.184.62.182 built
from source by native/wgpu/fetch.sh at revision b83eb645. Every Gpx run reports `renderer: wgpu (Vulkan, Intel(R) UHD Graphics
630 (CFL GT2), IntegratedGpu)`. sha256 prefixes below.

- `memo-x11/`, `memo-wayland/`: the component memo change (54b5847a, merged as 02cc107f), `gpx` (8767e12358599df4) and
  the same binary with `GPX_COMPONENT_MEMO=0` (`gpx-nomemo`). The bench app still drew its busy bar with WithAnimation.
- `final1-x11/`, `final1-wayland/`: the paint-only animation and kept-rows change before it was rebased and merged
  (bca3bbfc44848979). `gpx` shows Kit.ProgressBar; `gpx-anim` is the same binary with `CMP_GPX_BAR=anim` (the WithAnimation
  bar, so every animation frame renders the root view again).
- `main-88d6102b-x11/`, `main-88d6102b-wayland/`: main 88d6102b, where that change landed (`gpx`, 4e9c1ddf1b34ee3e).
- Avalonia in every folder: CompareAvalonia, Avalonia 12.2.1 + Avalonia.Controls.DataGrid 12.1.2, X11 build
  2a2e3494ff6b603b, Wayland build (`-p:CmpWayland=true`, `avalonia-wayland`) e62521f988618007.
- Runner: tools/run_bench.py with the present hook, 5 interleaved repetitions of idle-anim, scroll and type, X11 (XWayland)
  first, then Wayland, in one session each. Every run returned rc=0 (45 per folder for `memo-*` and `final1-*`, 30 for
  `main-88d6102b-*`). `*.log` next to each folder is the runner output; `summary.md` is tools/analyze.py output;
  `runs/*.json.gz` hold every run (markers, presents, /proc and frequency samples). Gunzip `runs/` before running
  analyze.py again.
- Other agents' builds ran on remote builders during these runs; local runs held the machine's benchmark lock, so no other
  benchmark or local build overlapped them.
- `r16-prewarm-wayland/`, `r16-prewarm-x11/` (lane R16): `main` is main 7c9d128b (CompareGpx 4e9c1ddf1b34ee3e, the same bytes
  as the 88d6102b build above), `prewarm` is the R16-PREWARM change on it (f0a028fedd52361e); same libwgpu_native.so.
  tools/run_bench.py with the present hook, 5 interleaved repetitions of startup (cold and warm), idle-anim and scroll,
  Wayland first, then X11; all 40 runs per folder rc=0. No Avalonia runs (Gpx before/after only).
