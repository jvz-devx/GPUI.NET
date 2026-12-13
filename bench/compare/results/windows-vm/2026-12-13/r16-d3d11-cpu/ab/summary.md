# Summary of res-ab

Median [min-max] n=repetitions. Definitions: bench/compare/tools/analyze.py.

## idle-anim

| app | cpu_pct | rss_mb | presents | alloc_bytes_per_present | cpu_mhz | failed |
|---|---|---|---|---|---|---|
| base-d3d11-partial | 5.4 [5.2-5.6] n=5 | 81.4 [79.2-81.4] n=5 | 1801 [1801-1801] n=5 | 502.7 [502.7-502.7] n=5 | - | - |
| opt-d3d11-partial | 5.5 [5.1-5.8] n=5 | 80.5 [80.4-80.5] n=5 | 1801 [1801-1801] n=5 | 507.0 [502.5-507.2] n=5 | - | - |

## startup-warmup

| app | first_frame_ms | startup_ms | marker_ms | rss_mb | failed |
|---|---|---|---|---|---|
| base-d3d11-partial | 658.8 [658.8-658.8] n=1 | - | 658.8 [658.8-658.8] n=1 | 78.5 [78.5-78.5] n=1 | - |
| opt-d3d11-partial | 257.8 [257.8-257.8] n=1 | - | 257.8 [257.8-257.8] n=1 | 77.8 [77.8-77.8] n=1 | - |
