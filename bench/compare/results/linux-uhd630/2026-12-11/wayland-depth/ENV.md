# linux-uhd630, 2026-12-11, Wayland frames-in-flight A/B

Same machine and session as `main/ENV.md` (i5-8400, UHD 630, GNOME Shell / Mutter 50, Mesa 26.2.5, 60 Hz).

- Apps: `gpx-wl-d1` and `gpx-wl-d2` are one experimental CompareGpx build with a temporary switch that fixed the number of
  presented frames allowed to wait for `wl_callback.done` at 1 (the shipped behaviour before the adaptive pacing) or 2. The
  switch was never committed. `avalonia-wayland` is the `-p:CmpWayland=true` build from `main/`.
- Runner: tools/run_bench.py, Wayland only, 5 interleaved repetitions of idle-anim, scroll, type and resize, all rc=0.
- On Wayland the hook's present times are `wl_surface.attach` calls, not what the compositor showed. `../latency/` has the
  compositor's own presentation feedback for the same question.
