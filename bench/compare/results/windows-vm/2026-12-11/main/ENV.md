# windows-vm, 2026-12-11, main run

- Machine: a Windows 11 Enterprise Evaluation (build 26200) VM on an Intel N100 host, 2 vCPUs, 4 GB, with an Intel UHD Graphics
  virtual function (driver 32.0.101.7088). The runs ran as an interactive scheduled task in session 1 with a 640x480 desktop, so
  both apps' windows were clamped to 644x461.
- The VM's desktop composites at about 15.6 Hz, so every frame-time, fps and missed-frame number from it is invalid and not
  reported. Startup, memory, CPU and size are reported; CPU is per process and includes driver threads.
- Builds on the VM (.NET SDK 11.0.100, Native AOT, win-x64, Release) from 1490670d: CompareGpx (wgpu-native 29.0.1.1, DX12
  backend chosen by default) and CompareAvalonia (Avalonia 12.2.1 + DataGrid 12.1.2, ANGLE on D3D11, its default).
- Runner: tools/run_win.ps1, 5 repetitions of startup-warm, idle-anim, idle-static and scroll, interleaved, all rc=0.
  Cold startup (needs a file cache flush) and type/resize were not run. `runs/*.json.gz` hold every run; `summary.md` is
  `tools/analyze.py` output (its fps columns are empty because Windows has no present hook).
- `diag.txt`: single diagnostic runs (first-frame cost per backend, loaded driver DLL sizes, CPU per frame).
