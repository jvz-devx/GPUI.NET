# linux-uhd630, 2026-12-11, performance lane steps 1-4

Same machine and session as `../main/ENV.md` (i5-8400, UHD 630, GNOME Shell / Mutter 50, Mesa 26.2.5, 60 Hz). All builds Native
AOT, linux-x64, Release, .NET SDK 11.0.100, wgpu-native 29.0.1.1, built on a remote Linux builder. sha256 prefixes below.

- `x11/`: main 392c6fb4 (`gpx-base`, 0ecb0a35ca9a64d1) and steps 1-4 on top of it (`gpx-s1` c6bb2ed48324f1a0, `gpx-s2`
  058c20cb60558486, `gpx-s3` 609c254dad026778, `gpx-s4` d03595cdee05d7fa), Avalonia (`avalonia`, e5c9a6acbf8e7ece). The scroll
  driver still called `Notify()` in these builds (it made no difference, `../scroll-driver/`). idle-anim, scroll and type.
- `wayland-scroll/`, `wayland/`: main 7d4c8cc3 with the scroll driver fix (`gpx-m1`, 55e0c3ba9e4538a6) and steps 1-4 on top
  (`gpx-s1` 36b3e56153f8edae, `gpx-s2` b9f06477b784c424, `gpx-s3` 974ad5e366e32212, `gpx-s4` 54a94b9d2054e875), Avalonia's
  Wayland build (`avalonia-wayland`, 51d25f16b42835f1). Scroll in one session, idle-anim and type in the next.
- Runner: tools/run_bench.py with the present hook, 5 interleaved repetitions, all rc=0.
- `latency-scroll/`: tools/latency.sh, scroll, 20 s x 5 interleaved repetitions, default clocks (no core kept busy), the same
  Wayland builds `gpx-m1`, `gpx-s2`, `gpx-s4` and `avalonia-wayland`.
- `latency-type/`: tools/latency.sh, type, 20 s x 5, default clocks: `gpx-m1`, `gpx-s2`, `gpx-s3`, `gpx-s4` and `gpx-s3off` (the
  `gpx-s3` binary with GPX_WGPU_PARTIAL=0).
- `feedback-idle/`: tools/latency.sh with workload `idle` (animation on), 20 s x 5, `gpx-s2`, `gpx-s3`, `gpx-s3off`. The idle
  workload records no samples, so latency.py reports nothing; `summary.md` and `runs.jsonl` are computed from the raw
  `present/` logs as described there.
