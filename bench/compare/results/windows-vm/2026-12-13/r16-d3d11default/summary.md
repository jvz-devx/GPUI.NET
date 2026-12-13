# Summary of r16-d3d11default

Median [min-max] n=repetitions. Definitions: bench/compare/tools/analyze.py.

## idle-anim

| app | cpu_pct | rss_mb | presents | alloc_bytes_per_present | cpu_mhz | failed |
|---|---|---|---|---|---|---|
| auto | 8.6 [8.1-9.2] n=5 | 103.0 [101.1-109.2] n=5 | 0 [0-0] n=5 | - | - | - |
| wgpu | 11.1 [10.0-12.2] n=5 | 125.8 [125.5-125.9] n=5 | 0 [0-0] n=5 | - | - | - |

## scroll

| app | fps | slot_fps | p50 | p95 | p99 | max | over_budget | missed | cpu_pct | rss_mb | alloc_mb | alloc_bytes_per_present | gc0 | cpu_mhz | first_visible_row | failed |
|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|
| auto | - | - | - | - | - | - | - | - | 22.8 [21.7-23.2] n=5 | 107.5 [107.4-113.7] n=5 | 313.4 [313.3-313.5] n=5 | - | 39 [39-39] n=5 | - | 2057 [2057-2057] n=5 | - |
| wgpu | - | - | - | - | - | - | - | - | 25.2 [24.2-28.2] n=5 | 131.1 [130.5-131.2] n=5 | 313.6 [313.4-313.7] n=5 | - | 39 [39-39] n=5 | - | 2057 [2057-2057] n=5 | - |

## startup-warm

| app | first_frame_ms | startup_ms | marker_ms | rss_mb | failed |
|---|---|---|---|---|---|
| auto | 217.2 [195.5-291.0] n=5 | - | 217.2 [195.5-291.0] n=5 | 77.5 [55.1-77.7] n=5 | - |
| wgpu | 480.2 [473.3-735.5] n=5 | - | 480.2 [473.3-735.5] n=5 | 119.2 [118.9-119.8] n=5 | - |

## startup-warmup

| app | first_frame_ms | startup_ms | marker_ms | rss_mb | failed |
|---|---|---|---|---|---|
| auto | 451.2 [451.2-451.2] n=1 | - | 451.2 [451.2-451.2] n=1 | 56.2 [56.2-56.2] n=1 | - |
| wgpu | 562.9 [562.9-562.9] n=1 | - | 562.9 [562.9-562.9] n=1 | 119.5 [119.5-119.5] n=1 | - |
