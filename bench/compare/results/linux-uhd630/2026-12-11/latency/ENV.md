# linux-uhd630, 2026-12-11, Wayland sample-to-photon latency

Same machine and session as `../main/ENV.md` (i5-8400, UHD 630, GNOME Shell / Mutter 50, Mesa 26.2.5, one 60 Hz output).

- Tool: `tools/latency.sh <dir> 5 <scroll|resize> presenthook.so ...` (README "Latency on Wayland"), 20 s per run, apps
  interleaved with the order reversed on odd repetitions. `high-*` runs kept one core busy with a shell loop for the whole
  run, which holds every core near 3.8 GHz on this CPU; `default-*` ran at the governor's normal clocks. `cpu_mhz` in each
  summary is the median all-core mean.
- `round1-*`: `avalonia` = the `-p:CmpWayland=true` build with CMP_TRACE_SAMPLES (newest-sample pairing only);
  `a-depth1` and `b-depth2` = one experimental CompareGpx build with a temporary switch fixing the frames in flight at 1 or 2
  (never committed); `c-adaptive` = the first adaptive controller (3 misses of 30, 60 fitting frames in a row).
- `round2-*`: `avalonia` = the same Avalonia build plus CMP_BATCHES (batch pairing, the number to use);
  `avalonia-untraced-batches` = the round-1 Avalonia binary, to show that recording batches did not change Avalonia's frame
  rate or CPU; `c-adaptive` = the shipped controller (6 misses of 60, stall frames excluded, 80% of 60 frames fit).
- Each directory: `summary.md` (median [min-max] over 5 runs), `runs.jsonl` (one line per run), `frames/*.json.gz`
  (per presented frame: commit, MSC, presentation time, the paired sample and the newest sample, all CLOCK_MONOTONIC ns; the
  CPU MHz samples; the app's markers). The raw `.err` logs (up to 70 MB per Avalonia resize run) are not kept.
