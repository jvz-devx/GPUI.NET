# windows-vm, 2026-12-11, performance lane steps 1-4

Same VM as `../main/ENV.md`; frame rates are not valid there, CPU and memory are.

- `gpx-m1`: CompareGpx at e596590e (main) with the scroll driver fix. `gpx-s4`: the same with steps 1-4. Built on the VM
  (Native AOT, win-x64).
- Runner: tools/run_win.ps1 in the interactive session, idle-anim, scroll and type, 5 interleaved repetitions, in the same
  session as `../scroll-driver/`.
