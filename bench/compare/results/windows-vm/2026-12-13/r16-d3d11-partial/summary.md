# Summary of r16-d3d11-partial

Median [min-max] n=repetitions. Definitions: bench/compare/tools/analyze.py.

## idle-anim

| app | cpu_pct | rss_mb | presents | alloc_bytes_per_present | cpu_mhz | failed |
|---|---|---|---|---|---|---|
| d3d11-full | 7.7 [7.4-8.3] n=5 | 103.5 [103.4-103.5] n=5 | 0 [0-0] n=5 | - | - | - |
| d3d11-partial | 8.4 [8.3-8.7] n=5 | 96.0 [95.9-96.1] n=5 | 0 [0-0] n=5 | - | - | - |

## startup-warmup

| app | first_frame_ms | startup_ms | marker_ms | rss_mb | failed |
|---|---|---|---|---|---|
| d3d11-full | 229.0 [229.0-229.0] n=1 | - | 229.0 [229.0-229.0] n=1 | 76.9 [76.9-76.9] n=1 | - |
| d3d11-partial | 596.4 [596.4-596.4] n=1 | - | 596.4 [596.4-596.4] n=1 | 68.4 [68.4-68.4] n=1 | - |
