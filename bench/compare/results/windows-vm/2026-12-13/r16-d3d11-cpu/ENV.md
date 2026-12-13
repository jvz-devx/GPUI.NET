# windows-vm, 2026-12-13, R16-D3D11-CPU

- Machine and display topology: identical to `../ENV.md` (Windows 11 build 26200, 2 vCPUs, 4 GB, Intel UHD Graphics virtual
  function `8086:46D1`, driver 32.0.101.7088, 1920x1080 at 60 Hz on the Intel output, session 1 via one-shot interactive
  scheduled tasks). Avalonia was not rerun because the display topology and host configuration are unchanged from `../r16-main`.
- Builds (.NET SDK 11.0.100, Native AOT, win-x64, Release, `OptimizationPreference=Speed`), SHA-256 prefixes:
  - `base` (`origin/main` `0797bbfa`, post-R16-IDLECPU): `CompareGpx.exe` `93e5e58af4842025`.
  - `final` (`R16-D3D11-CPU`): `CompareGpx.exe` `020add7523294c22`.
  - `wgpu_native.dll` `69ec4a9ad0dba327` (wgpu-native `b83eb645`, `29.184.62.182`).
- Runner: interleaved 5 repetitions with one discarded `startup-warmup` per arm, flipping arm order each repetition, matching
  `tools/run_win.ps1` semantics plus `GPX_TRACE_FRAMES=1` on `idle-anim` (30 s) and `scroll` (60 s) so in-app `GPX_FRAME`
  timestamps populate `presents` (`present_source: "in-app"`), enabling `presents`, `missed`, `f_cpu`, and
  `tools/check_idle_cpu.py --allow-in-app`. Diagnostic clean-vs-trace checks confirmed `GPX_TRACE_FRAMES=1` adds ~380 B/present
  of formatting allocation on D3D11 with no measurable CPU% overhead.
- Subfolders:
  - `./`: 5 interleaved reps of `final` across `d3d11-partial`, `d3d11-full` (`GPX_D3D11_PARTIAL=0`), and `wgpu` (`GPX_RENDERER=wgpu`) on `startup-warm`, `idle-anim`, and `scroll` (48 runs, all `rc=0`).
  - `base/`: same 48-run matrix on `origin/main` `0797bbfa` (all `rc=0`).
  - `ab/`: direct 5-rep interleaved A/B of `base` vs `final` on `d3d11-partial` `idle-anim` (12 runs, all `rc=0`).
- Verification commands:
  ```sh
  python3 bench/compare/tools/check_idle_cpu.py --allow-in-app bench/compare/results/windows-vm/2026-12-13/r16-d3d11-cpu --app d3d11-partial --app d3d11-full --app wgpu
  python3 bench/compare/tools/check_idle_cpu.py --allow-in-app bench/compare/results/windows-vm/2026-12-13/r16-d3d11-cpu/base --app d3d11-partial --app d3d11-full --app wgpu
  python3 bench/compare/tools/check_idle_cpu.py --allow-in-app bench/compare/results/windows-vm/2026-12-13/r16-d3d11-cpu/ab --app base-d3d11-partial --app opt-d3d11-partial
  ```
