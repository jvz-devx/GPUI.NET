# Summary of ab

Median [min-max] n=repetitions. Definitions: bench/compare/tools/analyze.py.

## idle-anim

| app | cpu_pct | rss_mb | presents | alloc_bytes_per_present | cpu_mhz | failed |
|---|---|---|---|---|---|---|
| size | 14.8 [13.0-15.6] n=5 | 106.4 [106.3-106.6] n=5 | 1782 [1774-1792] n=5 | 6551.1 [6329.6-6664.4] n=5 | 1138 [1100-2400] n=5 | - |
| speed | 14.5 [11.3-14.8] n=5 | 106.9 [106.8-107.0] n=5 | 1789 [1777-1789] n=5 | 6483.0 [6235.1-6761.7] n=5 | 1108 [1100-3400] n=5 | - |

## startup-cold

| app | first_frame_ms | startup_ms | marker_ms | rss_mb | failed |
|---|---|---|---|---|---|
| size | 188.1 [172.8-196.3] n=5 | 188.1 [172.8-196.3] n=5 | 188.4 [173.1-196.6] n=5 | 0.4 [0.4-87.9] n=5 | - |
| speed | 201.3 [189.2-235.4] n=5 | 201.3 [189.2-235.4] n=5 | 201.6 [189.5-235.7] n=5 | 85.7 [0.4-88.3] n=5 | - |

## startup-warm

| app | first_frame_ms | startup_ms | marker_ms | rss_mb | failed |
|---|---|---|---|---|---|
| size | 164.2 [124.4-187.7] n=5 | 164.2 [124.4-187.7] n=5 | 164.0 [124.7-188.0] n=5 | 0.8 [0.7-0.8] n=5 | - |
| speed | 142.6 [122.0-169.9] n=5 | 142.6 [122.0-169.9] n=5 | 142.9 [122.3-170.2] n=5 | 0.8 [0.8-88.5] n=5 | - |
