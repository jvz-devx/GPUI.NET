# Linux animation CPU, 2026-12-13

All four directories use the same workstation and library as R15 (see ../ENV.md). Native AOT, Release,
.NET SDK 11.0.100, Speed, wgpu-native 29.184.62.182 (SHA-256 prefix b7fcd9fdd3bf48cd). Every trial reports
hardware Vulkan on the UHD 630. The app and its Kit.ProgressBar are unchanged. Each trial used two seconds
of settling, 30 seconds of idle-anim, run_bench.py, and the Linux present hook. Five repetitions, reversing
order on alternate repetitions. All completed trials are included.

- r16-idlecpu-frame: 10ff463745b1094b on 21239a4e, then the original 88d6102b binary 4e9c1ddf1b34ee3e,
  each on X11 and Wayland. The runner was interrupted during trial 017. It resumed with the three outstanding
  trials in order. Other work raised CPU clocks during this series. Do not compare the two builds as if they ran
  at the same clock. PROFILES.md covers separate diagnostic runs.
- r16-idlecpu-rebase: 627a752e58c4dfe0 after rebasing onto dcdbc828, X11 and Wayland only. No baseline process.
- r16-idlecpu-input: ef282d0edc0bd60d, same as the rebase with input registration ranges copied in bulk.
  At 1.541 ms X11 / 1.434 ms Wayland, this did not close the X11 gap. The code change was discarded.
- r16-idlecpu-animpatch: 88181b0a334bfa1b with the pure-paint animated canvas fast path (`Window.AnimPatch.cs`) and
  incremental wgpu previous-buffer/batch reuse on top of `R16-IDLECPU-FRAME` (`d03e33d1` + `9a23fea8`).
  Quiet five-repetition run (1093-1096 MHz, 1791 presents each): 1.269 ms X11 / 1.196 ms Wayland (both PASS <= 1.5 ms).

Run tools/check_idle_cpu.py on a directory to check the median per-trial CPU milliseconds per present.
Use --app base-x11 --app base-wayland to check the old build in the first directory. The CPU fraction is
measured externally over the /proc sample interval. The denominator counts only hook timestamps between
CMP_WORKLOAD_START and CMP_DONE. The analyzer's CPU %, MHz and present counts are separate medians.
To regenerate summary.md, decompress runs/*.json.gz first, then run tools/analyze.py.
