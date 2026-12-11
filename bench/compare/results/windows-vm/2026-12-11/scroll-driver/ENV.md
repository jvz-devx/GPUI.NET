# windows-vm, 2026-12-11, scroll driver before and after

Same VM as `../main/ENV.md` (N100 host, 2 vCPUs, Intel UHD virtual function, DX12, 640x480 session composited at about
15.6 Hz). Frame rates and frame times from it are not valid and are not reported; CPU and memory are.

- `gpx-m0`: CompareGpx at e596590e (main), whose scroll driver calls `Notify()` on the grid view after setting the offset.
  `gpx-m1`: the same tree with the driver setting only `ScrollHandle.Offset`. Both built on the VM (Native AOT, win-x64).
- Runner: tools/run_win.ps1 in the interactive session, idle-anim, scroll and type, 5 interleaved repetitions. The session
  also ran a third build (the performance lane's steps), interleaved with these; its runs are not in this folder.
