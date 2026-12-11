# Summary of windows-vm main

Median [min-max] n=repetitions. Definitions: bench/compare/tools/analyze.py.

## idle-anim

| app | cpu_pct | rss_mb | presents | cpu_mhz | failed |
|---|---|---|---|---|---|
| avalonia | 9.4 [8.6-10.1] n=5 | 100.1 [99.9-100.3] n=5 | 0 [0-0] n=5 | - | - |
| gpx | 67.6 [66.9-68.3] n=5 | 361.6 [358.7-361.9] n=5 | 0 [0-0] n=5 | - | - |

## idle-static

| app | cpu_pct | rss_mb | presents | cpu_mhz | failed |
|---|---|---|---|---|---|
| avalonia | 0.0 [0.0-0.0] n=5 | 87.5 [87.3-87.5] n=5 | 0 [0-0] n=5 | - | - |
| gpx | 0.0 [0.0-0.0] n=5 | 343.3 [343.1-343.3] n=5 | 0 [0-0] n=5 | - | - |

## scroll

| app | fps | slot_fps | p50 | p95 | p99 | max | over_budget | missed | cpu_pct | rss_mb | alloc_mb | gc0 | cpu_mhz | first_visible_row | failed |
|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|
| avalonia | 0.0 [0.0-0.0] n=5 | - | - | - | - | - | - | - | 19.7 [19.2-20.2] n=5 | 106.2 [105.6-106.8] n=5 | 96.7 [96.6-96.7] n=5 | 14 [14-14] n=5 | - | 1985 [1984-1986] n=5 | - |
| gpx | 0.0 [0.0-0.0] n=5 | - | - | - | - | - | - | - | 68.3 [67.4-69.6] n=5 | 358.1 [354.9-359.2] n=5 | 350.7 [350.2-351.2] n=5 | 45 [45-45] n=5 | - | 2057 [2057-2059] n=5 | - |

## startup-warm

| app | first_frame_ms | startup_ms | marker_ms | rss_mb | failed |
|---|---|---|---|---|---|
| avalonia | 301.3 [295.4-418.6] n=5 | - | 301.3 [295.4-418.6] n=5 | 77.2 [71.6-87.6] n=5 | - |
| gpx | 843.2 [755.8-916.5] n=5 | - | 843.2 [755.8-916.5] n=5 | 338.2 [337.5-339.7] n=5 | - |
