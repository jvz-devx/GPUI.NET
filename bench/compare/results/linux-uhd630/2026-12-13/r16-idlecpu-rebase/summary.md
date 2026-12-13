# Summary of r16-idlecpu-rebase

Median [min-max] n=repetitions. Definitions: bench/compare/tools/analyze.py.

## idle-anim

| app | cpu_pct | rss_mb | presents | alloc_bytes_per_present | cpu_mhz | failed |
|---|---|---|---|---|---|---|
| gpx-wayland | 8.7 [8.5-8.8] n=5 | 94.8 [92.0-95.2] n=5 | 1791 [1789-1793] n=5 | 1256.2 [1243.1-1611.8] n=5 | 1100 [1100-1126] n=5 | - |
| gpx-x11 | 9.1 [8.7-9.5] n=5 | 98.3 [97.6-100.1] n=5 | 1791 [1790-1795] n=5 | 1119.4 [999.7-1218.7] n=5 | 1100 [1097-1100] n=5 | - |
