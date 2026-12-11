# linux-uhd630, 2026-12-11, scroll driver before and after

Same machine and session as `../main/ENV.md` (i5-8400, UHD 630, GNOME Shell / Mutter 50, Mesa 26.2.5, 60 Hz).

- `gpx-m0`: CompareGpx at 7d4c8cc3 (main with the adaptive Wayland pacing), whose scroll driver sets the grid's scroll offset and
  then calls `Notify()` on the grid view (sha256 prefix 78c60108eabb92a7).
  `gpx-m1`: the same tree with the driver setting only `ScrollHandle.Offset`, as a wheel event does (55e0c3ba9e4538a6).
  Both built on a remote Linux builder (.NET SDK 11.0.100, Native AOT, linux-x64, Release), wgpu-native 29.0.1.1.
- Runner: tools/run_bench.py with the present hook, scroll only, 5 interleaved repetitions, all rc=0. `x11/` and `wayland/` are
  separate sessions. Each session also ran other builds (step builds of the performance lane and Avalonia); their runs are not
  in these folders, but they were interleaved with these, so all builds saw the same background.
