# linux-uhd630, 2026-12-11, Wayland after the adaptive pacing change

Same machine and session as `../main/ENV.md` (i5-8400, UHD 630, GNOME Shell / Mutter 50, Mesa 26.2.5, 60 Hz).

- `gpx-wayland`: CompareGpx with the shipped adaptive frames-in-flight controller (sha256 prefix 3eae349e3caa0da2).
  `avalonia-wayland`: the `-p:CmpWayland=true` build from `../main` (3568861533254c41).
- Runner: tools/run_bench.py, Wayland only, 5 interleaved repetitions of idle-anim, scroll, type and resize, all rc=0.
  Startup, idle-static and size are unchanged by the pacing change and come from `../main`.
- The hook's present times on Wayland are `wl_surface.attach` calls. `slot_fps` and `missed` here count attaches per 60 Hz
  slot, not what the compositor showed; `../latency/` has the compositor's own presentation feedback.
