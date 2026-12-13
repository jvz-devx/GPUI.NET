# linux-uhd630, 2026-12-13, R16-SCROLLGPU: quad occlusion culling and border-only quads

Same machine and session as `../ENV.md` (i5-8400, UHD 630, GNOME Shell / Mutter 50 Wayland, Mesa 26.2.5, 60 Hz,
default clocks). Wayland scroll workload, 5 interleaved repetitions, all rc=0.

Binaries (CompareGpx, Native AOT, sha256 prefix; the libwgpu_native.so of `../ENV.md`):
- `gpx-main`: main 815a116a, 6b09356cd3a6d1cf.
- `gpx-scrollgpu`: 815a116a plus the R16-SCROLLGPU change, 393559fcd5aaef9a. Quads that a later opaque quad covers are
  not drawn, each quad is clipped to its content mask, and a quad with a transparent fill draws only its border bands.
  The lane was then rebased onto 8123fe4b (R16-RESIZE, which changes live resize only) and the D3D11 shaders were added;
  neither changes this Linux scroll path.
- `avalonia`: the Wayland build e62521f988618007 of `../ENV.md`.

Runners: tools/run_bench.py (r16-scrollgpu-wayland; on Wayland the hook counts wl_surface.attach calls) and
tools/latency.sh (r16-scrollgpu-latency; the compositor's presentation feedback).

Result: latency p50 40.2 [38.8-42.3] -> 21.4 [21.0-22.4] ms (Avalonia 22.8): frames fit with one in flight again. GPU time
per scroll frame 7.2 -> 2.9 ms (GPX_WGPU_TIMESTAMPS, single runs, not in these folders). Missed refreshes 58 -> 49
(Avalonia 33); p99 frame time unchanged (26.9 vs 27.3 ms): the rest is UI-thread CPU (row layout).
