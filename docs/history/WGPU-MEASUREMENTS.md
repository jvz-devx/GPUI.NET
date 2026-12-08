# wgpu measurements on December 6, 2026

These are historical results from Apple M5 Pro on macOS 26. See the [renderer guide](../WGPU.md) for current commands and limitations.

| Check | Result |
|---|---|
| Context startup | 21–65 ms for the first context in a process and 1.2–2.0 ms to recreate it in the same process |
| Warm context, two renderers and first offscreen frame | 4.1–4.6 ms |
| Frame with 10,000 quads | 0.43–0.52 ms CPU encode and submit; 3.2–3.5 ms render and readback |
| Counter Native AOT executable | 8,939,048 bytes with wgpu; 3,357,112 without |
| Showcase Native AOT executable | 9,321,688 bytes with wgpu; 3,739,736 without |
| Offscreen comparison with Metal | Max channel difference 0 for quads, shadows, underlines, text, composite UI at 1× and 2×, and surfaces |
| Cleanup | Registry counts stayed constant over 20 renderer cycles, 60 surface cycles and 5 renderer disposals with live surfaces |

The table below compares three runs of the packaged Native AOT apps, each with 600 measured frames. The windows were visible but not activated.
The wgpu GPU time is the timestamped render pass; Metal reports command-buffer GPU time. wgpu's gap counts come from submit intervals,
not presentation feedback. They do not establish how many frames missed a vsync.

| Benchmark | GPU median ms | GPU p95 ms | CPU median ms | Gaps counted |
|---|---|---|---|---|
| Showcase scroll, wgpu | 0.536 / 0.483 / 0.483 | 1.153 / 1.055 / 1.049 | 2.94 / 2.99 / 2.94 | 3 / 1 / 1 |
| Showcase scroll, Metal | 0.768 / 0.530 / 0.578 | 1.254 / 1.093 / 1.117 | 3.08 / 3.04 / 3.12 | 2 / 0 / 0 |
| KitGallery data grid, wgpu | 0.881 / 0.876 / 0.883 | 1.470 / 1.435 / 1.468 | 3.40 / 3.41 / 3.41 | 14 / 10 / 14 |
| KitGallery data grid, Metal | 0.880 / 0.956 / 0.988 | 1.446 / 1.541 / 1.557 | 3.54 / 3.59 / 3.55 | 0 / 1 / 1 |

After a fresh publish, the wgpu smoke tests passed all 36 Showcase steps and 7 Counter steps. First presents took 569 ms and 547 ms,
respectively. The Metal baselines and focus-steal checks also passed. The wgpu suite at that revision passed all 91 cases in each
of ten JIT runs and in Native AOT. The AOT build reported no trim or AOT warnings.
