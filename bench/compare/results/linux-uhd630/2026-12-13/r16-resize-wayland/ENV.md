# linux-uhd630, 2026-12-13, R16-RESIZE: Wayland oversized swapchain during live resize

Same machine and session as `../ENV.md` (i5-8400, UHD 630, GNOME Shell / Mutter 50 Wayland, Mesa 26.2.5, 60 Hz,
default clocks). Wayland resize workload, 5 interleaved repetitions, all rc=0.

Binaries (CompareGpx, Native AOT, sha256 prefix; the libwgpu_native.so of `../ENV.md`):
- `gpx-main`: main 7c9d128b, 4e9c1ddf1b34ee3e (identical to the 88d6102b binary).
- `gpx-oversize`: 7c9d128b plus the R16-RESIZE change, 4908b4f6. The swapchain is rounded up and kept through a live resize
  (like the DirectComposition path) and the compositor shows its client part through wp_viewport.set_source.
- `avalonia` (r16-resize-latency only): the Wayland build e62521f988618007 of `../ENV.md`.

Runners: tools/run_bench.py (r16-resize-wayland; on Wayland the hook counts wl_surface.attach calls) and tools/latency.sh
(r16-resize-latency; the compositor's presentation feedback).

Result: displayed fps 39.1 [37.8-46.7] -> 59.0 [58.8-59.3] (Avalonia 59.1), missed refreshes 252 -> 39, CPU 44.8% -> 38.7%.
Latency p50 stays one refresh above Avalonia (41.2 vs 23.0 ms): live resize still runs two frames in flight.
