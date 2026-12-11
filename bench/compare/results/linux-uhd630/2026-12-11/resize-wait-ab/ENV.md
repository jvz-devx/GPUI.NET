# resize-wait-ab: does the post-present GPU wait cost resize frames? (2026-12-11)

Experimental build (sha256 prefix bce271cba0e7833b) with a temporary switch `GPX_EXP_NO_RESIZE_WAIT=1` that skipped
`_ctx.PollWait()` after a resized present; the switch was never committed. `wait-*` runs keep the wait, `nowait-*` skip it, on
X11 (XWayland) and Wayland, resize workload, 5 interleaved repetitions. X11 gained (slot_fps 46.5 -> 52.4). Wayland did not
(41.5 -> 38.5, inside the spread, CPU held near 1.5 GHz), so the committed change covers Xlib surfaces only.
