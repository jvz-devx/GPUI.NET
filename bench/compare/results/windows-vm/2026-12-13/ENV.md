# windows-vm, 2026-12-13, R16 Windows lane

- Machine: the same Windows 11 VM as `../2026-12-11` (build 26200, Intel N100 host, 2 vCPUs, 4 GB, Intel UHD Graphics virtual
  function, driver 32.0.101.7088). Runs ran as an interactive scheduled task in session 1.
- The display setup is not the one of 2026-12-11. As found (and left unchanged): DXGI adapter 0 is the Intel UHD (8086:46D1)
  with one output, adapter 1 is the Microsoft Basic Render Driver with none; the desktop is 1920x1080 at 60 Hz on the Intel
  output, DWM composites at 60 Hz (DwmFlush p50 16.66 ms), and the virtual display driver device reports an error. So Gpx
  picks DX12 on the Intel adapter with DirectComposition, windows open at 1280x820, Avalonia's ANGLE runs on the Intel D3D11
  driver (not WARP), and both apps draw about 60 frames per second. Numbers from 2026-12-11 (15.6 Hz desktop, 644x461 windows)
  are not comparable.
- Builds on the VM (.NET SDK 11.0.100, Native AOT, win-x64, Release); sha256 prefixes:
  - `gpx`: main 7c9d128b, CompareGpx 66e2c352fad5512d.
  - `instr`: 7c9d128b plus scratch instrumentation (per-phase and per-pipeline timings, R16W_* switches; never committed),
    fcb8056ced9fb165. Arms in `r16-arms` use it with one switch each: `nohint` skips the MemoryUsage hint, `baranim` is
    `CMP_GPX_BAR=anim`, `nopartial` is `GPX_WGPU_PARTIAL=0`, `d3d11` is `GPX_RENDERER=d3d11`.
  - `mainimg`: 7c9d128b plus a scratch bench switch R16W_IMAGE (`first`: a 32 px image in the header from the first frame;
    `after:<ms>`: shown that long after the first frame, marked CMP_IMAGE_ON), be3c6c9ae0d6a76a.
  - `prewarm`: the same bench switch on the R16-PREWARM change, 6e979da0a33e54bd.
  - wgpu_native.dll 93e3f297dd0d42b8 in every Gpx build (wgpu-native b83eb645, CI artifact of run 49074015627).
  - CompareAvalonia 28c4ebf2837bc3ed (Avalonia 12.2.1 + DataGrid 12.1.2).
- Runner: a copy of tools/run_win.ps1 with per-arm environment and one discarded warm-up startup per arm (`*-warmup` runs),
  then 5 interleaved repetitions. `r16-main`: startup-warm, idle-anim, idle-static, scroll; `r16-arms` and `r16-prewarm`:
  startup-warm and idle-anim. Every run rc=0. `summary.md` is tools/analyze.py output; analyze.py rejects the `d3d11` arm
  (not wgpu), its numbers are in the R16 report. Windows has no present hook, so fps columns are empty.
- `r16-prewarm` `*-after` arms add `GPX_TRACE_FRAMES=1`, and their runs keep every GPX_FRAME marker.
- `diag.txt`: single diagnostic runs (startup phases per backend and compiler, per-thread CPU, VMMap, sampled stacks). The
  `dwm_cpu_pct` field there is invalid (no access to dwm.exe from the task).
- `r16-d3d11default`: the R16-D3D11DEFAULT change on main (CompareGpx 241389338250705a, same wgpu_native.dll). `auto` is the
  default (Direct3D 11 on the Intel adapter, `GPX_DIAG` renderer d3d11), `wgpu` the same binary with `GPX_RENDERER=wgpu`
  (DX12). Startup-warm, idle-anim and scroll, one discarded warm-up startup per arm, then 5 interleaved repetitions, all rc=0.
