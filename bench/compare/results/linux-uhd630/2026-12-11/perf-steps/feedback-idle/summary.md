# idle-anim, Wayland presentation feedback

tools/latency.sh with workload `idle` (animation on, no workload samples), 20 s x 5 interleaved repetitions, default clocks.
From the `wl_presented` lines inside the workload window (CMP_WORKLOAD_START to CMP_DONE): `displayed_fps` = distinct MSCs
per second, `empty_vblanks` = vblanks between them with no new frame, `commit_to_presented_p50` in ms. `gpx-s3off` is
`gpx-s3` run with GPX_WGPU_PARTIAL=0. Median [min-max].

| app | n | displayed_fps | empty_vblanks | commit_to_presented_p50 | cpu_pct |
|---|---|---|---|---|---|
| gpx-s2 | 5 | 59.7 [59.5-59.9] | 6 [2-10] | 35.6 [34.8-35.9] | 39.0 [37.8-39.9] |
| gpx-s3 | 5 | 58.7 [58.5-59.2] | 26 [17-31] | 15.2 [15.2-16.1] | 40.1 [39.1-40.5] |
| gpx-s3off | 5 | 59.7 [59.4-59.9] | 7 [3-13] | 35.8 [34.2-36.3] | 38.2 [37.2-41.9] |
