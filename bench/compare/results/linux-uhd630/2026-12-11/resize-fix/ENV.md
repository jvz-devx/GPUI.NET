# resize-fix: X11 resize before/after (2026-12-11)

Same machine and session as `../main/ENV.md` (UHD 630, 60 Hz, GNOME/Mutter, X11 through XWayland). Resize workload only, 5
interleaved repetitions, present hook on, tools/run_bench.py.

| app | binary | sha256 prefix |
|---|---|---|
| gpx-before-x11 | CompareGpx from 891f7d69 (renderer as on main) | ff07a60f710df33d |
| gpx-after-x11 | the same tree with `WgpuRenderer.SyncResizePresent` off for Xlib surfaces | 981c6800a4bc25b5 |
| avalonia-x11 | CompareAvalonia from `../main` | 798418788a05a959 |

`slot_fps` (analyze.py) counts 60 Hz slots that got a new present, so presents faster than the display do not inflate it.
