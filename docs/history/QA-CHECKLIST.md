# GPUI.NET 1.0 QA checklist

> Historical record from December 6, 2026. Not maintained; see [verification](../VERIFICATION.md) for current checks.

The acceptance checklist a GPUI.NET (namespaces `Gpx.*`) build must pass, per platform, before anyone may call it 1.0.
Nothing has been released and nothing here claims 1.0. Owner: lane Q (reliability, acceptance, QA). Repeatable scripts:
[scripts/qa/](../../scripts/qa/). Results at the time, with flake tables: [RELIABILITY.md](../RELIABILITY.md).

## Rules

- **Status values**: `pass` (run, criterion met, raw output linked), `fail` (run, criterion not met, raw output linked),
  `partial` (part of the item ran; the row says which part), `not-run` (with the reason), `blocked` (needs a decision or access
  only Jens can give), `n/a` (does not apply to that host, reason given).
- An item is `pass` only when the person filling it in ran it or read its raw output. A lane's "done" in coord/status is not
  evidence. Every status names the raw result path.
- Evidence paths are relative to the checkout root. `results/`, `artifacts/` and `work/` are machine-local and git-excluded; a
  release run must archive them with the release candidate.
- Every row is re-run on the **release-candidate tree** (frozen, one commit, no edits during the run). Rows marked pass below were
  measured on development snapshots (named in each row) and only show the check works.
- Heavy work goes through the shared lock (`./gx` or `scripts/locked.sh`, `GPX_AGENT=<lane>`). On a shared Mac: windows open
  without activation (`GPX_NO_ACTIVATE=1`), private pasteboards, no permission prompts.

## Hosts

| Id | Host | Renderers to cover | Where it runs today |
|---|---|---|---|
| MAC | macOS 14+ on Apple silicon (arm64) | Metal (built-in), wgpu on its Metal backend (default lane of the examples) | Jens's M5 Pro Mac (shared; numbers carry load caveats) |
| WIN | Windows 11 x64 | wgpu DX12 (hardware adapter), `software-gdi` fallback; WARP counts as software | Windows test a Windows test VM (640x480, Intel UHD Graphics VF); counted run EW2/EWB2/EWC2 by lane WV2 on snapshot GO-2 (pre-C1), docs/evidence/WINDOWS-HOST-20261206T110440Z.md (WIN cells updated by lane P3); EW1/EWB1 is history |
| X11 | Linux x64, X11 session with a real window manager | wgpu Vulkan on a hardware GPU, wgpu on lavapipe, `software-x11` fallback | a Linux desktop host (bare metal, Intel UHD 630 Vulkan; X11 client on XWayland under GNOME); counted run ELX2 by lane LX2 on candidate C1, docs/evidence/LINUX-HOST-20261206T114705Z.md (X11 cells updated by lane P3); EX1/EXB1/ELX1 and a Linux headless host (Xvfb, lavapipe) are history |
| WL | Linux x64, Wayland compositor | wgpu Vulkan | none: the Wayland backend is not implemented (docs/LINUX-BACKEND.md §3.9) |

"wgpu on each" means each item that renders is checked once per renderer listed in the host's row.

## Snapshots measured by lane Q on MAC (2026-12-06)

- **S1** = working tree of 2026-12-06T08:48Z exported to `work/qa-src-20261206T084835Z` (provenance: its `QA-SNAPSHOT.txt`, also
  copied to `results/Q/repeat-20261206T084835Z/jit/QA-SNAPSHOT.txt`; build logs in `results/Q/snapshot1-logs/`), plus lane Q's `tests/Gpx.Reliability`. Lane M's
  native-tabs fix is not in S1.
- **S2** = working tree of 2026-12-06T09:33Z exported to `work/qa-src-20261206T093333Z` (diff_sha256 957544df…, tree_sha256 3185ee7d…;
  `QA-SNAPSHOT.txt` there and in `results/Q/repeat-20261206T093333Z/jit/`). Includes lane M's native-tabs fix and lane T's `tests/Gpx.Testing.Tests` and
  `examples/WorkbenchUiTests`.

---

## A. Builds

| Id | Item | Command / procedure | Pass criterion | MAC | WIN | X11 | WL |
|---|---|---|---|---|---|---|---|
| A1 | Clean JIT build, whole solution | `./gx clean && ./gx build --no-incremental` | exit 0, `0 Warning(s)`, `0 Error(s)` | partial: per-project JIT builds of the 12 test executables on S2: 0 warnings (`work/qa-src-20261206T093333Z/qa-build-logs/*.build.log`). Earlier mid-edit trees: S1 had 3 × CS1570 in src/Gpx.Platform.Mac/MacPlatform.cs:207-208 (`results/Q/snapshot1-logs/qa-build-logs/`), a 09:30 export did not compile (CS0101 `ClipboardItem`, `results/Q/snapshot2-failed-build-logs/`). Whole-solution `--no-incremental` build not run by Q: re-run on the frozen RC | partial: Gpx.Windows.Tests + Workbench JIT self-contained publish built on a Windows test VM from snapshot 20261206T095721Z, 0 warnings (`results/WV1/vm-20261206T095952Z/publish-result-jit.json`, evidence/INDEX.md EW1/publish-jit); whole solution not built on Windows | partial: Gpx.Linux.Tests + WorkbenchLinux linux-x64 JIT built on the Mac (cross), 0 warnings, run on a Linux desktop host (evidence/INDEX.md EX1); not built on a Linux host | n/a: no backend |
| A2 | Native AOT publish of every test suite, 0 IL2xxx/IL3xxx/AOT warnings, ILC ran | `scripts/qa/snapshot.sh <dir> --aot` (or `tests/Gpx.Verification/verify.sh tests-aot`) | every suite: publish exit 0, il_warnings=0, "Generating native code" present | pass on S1 (10/10) and S2: 12/12 (11 suites + WorkbenchUiTests) il_warnings=0, ILC ran (`results/Q/snapshot-20261206T093333Z.log`, `results/Q/snapshot-20261206T084835Z.log`) | partial: Gpx.Windows.Tests Native AOT published on a Windows test VM, 0 IL/AOT warnings, no coreclr.dll (`results/WV1/vm-20261206T095952Z/publish-result-aot.json`, EW1/publish-aot); other suites not published on Windows | not-run: needs a Linux host with clang/lld | n/a |
| A3 | Native AOT publish + package of every example | `./gx package <Example>` for Counter, Showcase, KitGallery, Workbench; `verify.sh aot` for the rest | publish log "0 IL/AOT warnings, ILC ran: yes"; `.app` + DMG created; `codesign --verify --strict --deep` | partial: Workbench (S1) 0 IL/AOT warnings, package OK (`results/Q/snapshot1-logs/qa-build-logs/package-Workbench.log`); Showcase packaged by `./gx bench size` (S1). Others not-run by Q | partial: Workbench Native AOT exe on a Windows test VM, 0 IL/AOT warnings (`results/WV1/vm-20261206T095952Z/publish-result-aot.json`); no installer/package format for Windows yet | not-run | n/a |
| A4 | Reproducible build | `./gx milestone freeze <name>` then `./gx milestone verify <name>` | normalized Mach-O hashes equal, same test/smoke outcomes | not-run | not-run | not-run | n/a |
| A5 | Builds from a fresh export with the pinned SDK only | `scripts/qa/dx-trial.sh <dir>` (see K1) | bootstrap exit 0 with SHA-512 verified SDK | pass (`results/Q/dx-20261206T091817Z/`) | not-run | not-run | n/a |

## B. Functional suites

| Id | Item | Command / procedure | Pass criterion | MAC | WIN | X11 | WL |
|---|---|---|---|---|---|---|---|
| B1 | All test suites, JIT | `./gx test` (Mac); on WIN `Gpx.Windows.Tests.exe --results …` once per renderer (docs/WINDOWS-BACKEND.md §8); on Linux `Gpx.Linux.Tests` (docs/LINUX-BACKEND.md §4) | every suite exit 0; skips only for other platforms, each with its reason | pass on S2: 12 executables, 932 tests, every suite exit 0 in 10/10 runs (Core 236, DevTools 16, Input 90, Kit 51, Linux 18 + 11 skip, Render 134, Style 149, Testing 29, Wgpu 78, Windows 27 + 80 skip, Reliability 7, WorkbenchUiTests 6) (`results/Q/repeat-20261206T093333Z/jit/summary.md`). S1 had the native-tabs failure in 10/10 (`results/Q/repeat-20261206T084835Z/jit/summary.md`), fixed by lane M before S2 | partial on snapshot GO-2 (pre-C1): Gpx.Windows.Tests JIT 132 tests: console 132/0/0, session 0 124/1/7 (window larger than the work area; test changed by lane B1 after C1) (`results/WV2/runs/con-jit/out/full/tests-default.json`, `results/WV2/runs/s0-jit/full/tests-default.json`; EW2). Core 267/0/0 and Testing 44/0/1 on Windows; Input, Style, Kit, DevTools, Wgpu, Validation failed on pre-TX1 test portability (EW2 tests-aux). C1 not run on Windows. History: EW1 | partial on C1: Gpx.Linux.Tests one process per test on a Linux desktop host (X11 client on XWayland) 159 run, 154 pass, 1 fail (`wm/state`, intermittent under mutter), 4 skip, 17 not run by scope; group pass 162/0/4 (`results/LX2/host-20261206T114705Z/tests`, `…/groups`; ELX2). 8 portable suites, no display: 781/0/25 (`results/LX2/host-20261206T114705Z/suite-*.json`). History: EX1, ELX1, EL | n/a |
| B2 | All test suites, Native AOT binaries | `scripts/qa/run-repeat.sh --src <snapshot> --mode aot --n 3` | same counts as JIT, exit 0 | pass on S2: same counts as JIT in 3/3 (`results/Q/repeat-20261206T093333Z/aot/summary.md`); S1: native-tabs failure in 3/3 (`results/Q/repeat-20261206T084835Z/aot/summary.md`) | partial on snapshot GO-2 (pre-C1): Gpx.Windows.Tests Native AOT full suite in one process: console 132/0/0, session 0 124/1/7 (`results/WV2/runs/con-aot/out/full/tests-default.json`, `results/WV2/runs/s0-aot/full/tests-default.json`; EW2); Core AOT 267/0/0; the 5 suites that reference Gpx.Platform.Mac cannot be AOT-published on Windows on C1 (ACCEPTANCE PW3). History: EW1 | not-run: no Native AOT on a Linux host (no .NET SDK / clang on a Linux desktop host); a Linux headless host Native AOT 71/2 skip is history (EL/vps01-aot) | n/a |
| B3 | Example self-tests through the real platform event path | `./gx smoke <Example>` (both renderers), `scripts/qa/soak-selftest.sh <snapshot> Workbench 10 metal` | exit 0, every self-test step ok, PNG checks, no focus steal, no leftover process | partial: Workbench (AOT, metal, covered window) 10/10 runs, 17/17 smoke checks, 40/40 steps each (`results/Q/soak-Workbench-metal-20261206T092246Z/`). wgpu lane not run by Q: wgpu needs an on-screen window and lane Q runs background windows only | partial on snapshot GO-2 (pre-C1): WorkbenchWin JIT and AOT self-test in the console session, exit 0, 24 pass + 1 info on the 640x480 desktop (`results/WV2/runs/con-wb-jit/out/selftest-default-workbench-diag.json`, `results/WV2/runs/con-wb-aot/out/selftest-default-workbench-diag.json`; EWB2); Live surface not laid out at that size. Other examples have no Windows launcher (ACCEPTANCE K2) | partial on C1: WorkbenchLinux JIT --evidence 18/18 on a Linux desktop host XWayland incl. Live surface CPU + GPU (`results/LX2/host-20261206T114705Z/workbench/workbench-evidence.json`; ELX2). Other examples have no Linux launcher | n/a |
| B4 | Lane T's Gpx.Testing suites (`tests/Gpx.Testing.Tests`, `examples/WorkbenchUiTests` headless and `--real-window`) | `QA_EXTRA_DIRS=examples/WorkbenchUiTests scripts/qa/run-repeat.sh …` | all pass, artifacts byte-identical across headless runs (except timestamps) | pass on S2: see section R (R1–R4, R6–R8) | not-run | not-run | n/a |
| B5 | Parity matrix rows re-verified | docs/API-MAPPING.md: every Implemented row's named test re-run on the RC | every cited test passes; no Pending rows left | not-run | not-run | not-run | n/a |

## C. Repeated-run stability

| Id | Item | Command / procedure | Pass criterion | MAC | WIN | X11 | WL |
|---|---|---|---|---|---|---|---|
| C1 | Every suite ≥10× JIT | `scripts/qa/run-repeat.sh --src <snapshot> --mode jit --n 10` | no test changes outcome between runs (flake rate 0); deterministic failures listed and owned | pass on S2: 932 tests × 10, 0 failures, no test changed outcome (`results/Q/repeat-20261206T093333Z/jit/summary.md`). S1: 846 tests × 10, one deterministic failure (B1), one Gpx.Reliability criterion failure fixed in the test (RELIABILITY.md) (`results/Q/repeat-20261206T084835Z/jit/summary.md`, `results/Q/repeat-20261206T084835Z-rel/jit/summary.md`) | not-run | not-run | n/a |
| C2 | Every suite ≥3× Native AOT | `… --mode aot --n 3` | as C1 | pass on S2: 932 tests × 3, 0 failures (`results/Q/repeat-20261206T093333Z/aot/summary.md`); S1 `results/Q/repeat-20261206T084835Z/aot/summary.md` | not-run | not-run | n/a |
| C3 | IME and accessibility tests ≥25× | `… --suites "Render Input Kit" --filter a11y --n 25`, `… --suites "Render Input" --filter "marked text" --n 25` | 0 failures | pass on S1: a11y 29 tests × 25, marked text 3 tests × 25 (`results/Q/repeat-20261206T084835Z-a11y/jit/summary.md`, `results/Q/repeat-20261206T084835Z-ime/jit/summary.md`) | partial on snapshot GO-2 (pre-C1): the 20 `a11y/*` ids ×5 in the console session, Native AOT, one process per id: 100/100, every exit 0 (`results/WV2/runs/con-aot/out/a11y-repeat`; EW2/a11y-x5); IME tests not repeated | not-run | n/a |

## D. Stress and soak

| Id | Item | Command / procedure | Pass criterion | MAC | WIN | X11 | WL |
|---|---|---|---|---|---|---|---|
| D1 | Gpx.Reliability soak ×10 scale | `QA_SCALE=10 artifacts/bin/Gpx.Reliability/…/Gpx.Reliability` (through the lock) | 7/7: 100k-row DataGrid 40,000 scroll/key/selection steps with ≤ 300 layout nodes; 4,000 headless window cycles back to baseline entities; 60,000 Metal surface uploads; 2,000 offscreen renderer cycles; 1,200 NSWindow cycles with native counters back to start; 1,500 wgpu renderer cycles; 30,000 wgpu surface uploads; memory bounded (D/E) | pass on S1, JIT and AOT (`results/Q/reliability-soak-{jit,aot}-20261206T084835Z/r.log`) | not-run: the suite is macOS-only today (headless parts are portable; port the platform parts to WIN/X11) | not-run | n/a |
| D2 | NSWindow churn ×30 scale | `QA_SCALE=30 … Gpx.Reliability --filter NSWindow` | 3,600 cycles, counters back to start, footprint tail ≤ base + 32 MiB | pass on S1 AOT (`results/Q/reliability-nswindow-x30-aot/r.log`) | not-run (window churn on WIN) | not-run | n/a |
| D3 | Long-running app soak (≥ 1 h) | Workbench with a scripted loop of its self-test steps for ≥ 1 h, footprint sampled every 10 s | footprint after warm-up flat (≤ 5 % drift per hour), no crash | not-run: the self-test is one 4 s pass; no loop mode exists (coord/issues/Q-root-workbench-soak-mode.md) | not-run | not-run | n/a |

## E. Bounded memory

| Id | Item | Command / procedure | Pass criterion | MAC | WIN | X11 | WL |
|---|---|---|---|---|---|---|---|
| E1 | In-process series (Gpx.Reliability) | QA-BOUND lines in the D1 logs | per series: median of the last quarter of samples ≤ median of the second quarter + limit (16 MiB headless, 24 Metal, 32 window/wgpu); managed heap ≤ +4 MiB; peak ≤ base + peak limit | pass on S1 (D1 logs; table in RELIABILITY.md) | not-run | not-run | n/a |
| E2 | App footprint per self-test run stays in a band | `scripts/qa/soak-selftest.sh` | spread of per-run peak footprint ≤ 15 % of the median | pass on S1: Workbench peak 416–473 MiB over 10 runs (spread 57 MiB, 13 %) (`results/Q/soak-Workbench-metal-20261206T092246Z/runs.tsv`) | not-run | not-run | n/a |
| E3 | Idle footprint budget | `./gx bench idle` | ≤ 80 MiB phys_footprint 5 s after the first frame (Showcase) | pass on S1, metal, covered window: 57.34 MiB median of 3 (`results/Q/bench-20261206T084835Z/idle-20261206T091609Z.json`); wgpu on-screen not run by Q | not-run | not-run | n/a |

## F. Cleanup and leaks

| Id | Item | Command / procedure | Pass criterion | MAC | WIN | X11 | WL |
|---|---|---|---|---|---|---|---|
| F1 | No leftover processes or windows after suites | `run-once.sh` cleanup probe (processes whose command line contains the snapshot path; a window cannot outlive its process) | `cleanup.txt` empty in every iteration | pass: S1 10/10 JIT, 3/3 AOT, 25/25 a11y, 25/25 IME; S2 10/10 JIT, 3/3 AOT iterations clean (summaries in C1–C3) | pass for the EW1 runs: after every run 0 *Gpx* tasks, 0 processes from the scratch, 0 Gpx/Workbench processes (`results/WV1/vm-20261206T095952Z/*/vm-check-after.json`) | not-run | n/a |
| F2 | No leftover temp files | same probe: TMPDIR and /tmp entries newer than the iteration start that name a test PID or contain "gpx" | none | pass on S1 and S2 (same summaries) | not-run | not-run | n/a |
| F3 | No leftover processes after app self-tests | `soak-selftest.sh` (pgrep of the app exe, temp files) | none after each run | pass on S1 (10/10, `runs.tsv` leftovers=none) | pass for Workbench JIT/AOT: 0 leftover processes (`results/WV1/vm-20261206T095952Z/console-workbench-{jit,aot}/vm-check-after.json`) | not-run | n/a |
| F4 | Native objects released | Render "window/open/close cycles release native windows", Wgpu "lifecycle/*", Gpx.Reliability counters (windows, views, CAMetalLayers, GCHandles, surfaces, wgpu context references) | back to start values | pass on S1 (C1 + D1) | not-run (WIN equivalents: HWND/GDI/USER object counts) | not-run (X11 resources) | n/a |
| F5 | Build tools leave nothing running | after `./gx build`/`run`/`dotnet run`: `ps` for VBCSCompiler / MSBuild `/nodemode:8` from the checkout's SDK | none, or documented | fail: the QUICKSTART step `./gx dotnet run --project examples/CounterTests` left the MSBuild server and VBCSCompiler running from the DX export (shut down with `dotnet build-server shutdown`, results/Q/cleanup.log); coord/issues/Q-root-build-servers.md | not-run | not-run | n/a |
| F6 | Out-of-process leak check | `leaks --atExit -- <AOT test exe>` on a developer machine (may need a debuggable binary) | 0 leaks reported for Gpx allocations | not-run: not attempted on the shared Mac | not-run (UMDH / Application Verifier) | not-run (valgrind/ASan on the native parts) | n/a |

## G. Mixed DPI and display changes

| Id | Item | Command / procedure | Pass criterion | MAC | WIN | X11 | WL |
|---|---|---|---|---|---|---|---|
| G1 | Scale 1 vs 2 rendering (automated) | Core "layout/scale factor 2 rounds to device pixels", "frames/resize redraws at new viewport; scale factor change scales scene", "layout-reuse/… scale 1 and 2"; Style "scene/HiDPI"; Render "metal/HiDPI scale 2 renders device pixels"; Wgpu "pixels/HiDPI scale 2", "parity/composite UI scene @2x" | pass in every run | pass on S1 (part of C1/C2) | partial: synthetic WM_DPICHANGED updates scale, size and hit coordinates; click hit after WM_DPICHANGED (EW1, `window/dpi/*`, `app/hit/*`); one 96-DPI display, no real scale-2 rendering | not-run | n/a |
| G2 | Window moved between displays with different scale | manual: a 2× built-in display + a 1× external display; drag a Workbench window across, then back; also start it on the 1× display | text and borders crisp at each scale, window keeps its logical size, no blurry frame after the move, `ScaleFactor` observers fire once per change | not-run: this Mac has one display (built-in Retina 3456×2234, `system_profiler SPDisplaysDataType`) | not-run: per-monitor DPI v2 (100 % + 150 %) | not-run: Xft.dpi / RandR scale | not-run: fractional scale (wp_fractional_scale_v1) |
| G3 | Display added/removed/resolution changed while running | manual: disconnect the display a window is on, reconnect; change resolution in System Settings | window moves to a remaining display, keeps rendering, display list updated (Render "window/screen geometry, positioning and displays") | not-run (needs a second display and a human) | not-run | not-run | not-run |

## H. Input: keyboard layouts, dead keys, IME

| Id | Item | Command / procedure | Pass criterion | MAC | WIN | X11 | WL |
|---|---|---|---|---|---|---|---|
| H1 | IME composition (automated) | Input "textmodel/ime/marked text …", "textinput/ime/marked text is underlined …"; Render "window/NSTextInputClient marked text round trip"; Showcase self-test steps `ime:marked text`, `ime:commit replaces marked` | pass | pass on S1 (C3, 25 runs) | pass (synthetic IMM32 bridge only) on snapshot GO-2 (pre-C1): `app/ime/composition…` and `window/ime/marked text then commit…` pass in all EW2 lanes (`results/WV2/runs/con-jit/out/full/tests-default.json`); no IME installed | partial on C1 (fake peers only): `Linux::ime/*` XIM and IBus tests against fake peers pass on a Linux desktop host (`results/LX2/host-20261206T114705Z/tests`; ELX2); `ime/live/*` and a real IBus/Fcitx5 session not run | n/a |
| H2 | Real IME with candidate window | manual: Japanese (Romaji), Chinese (Pinyin), Korean (2-Set) input sources; type into a Workbench text field; pick a candidate with arrows + Enter; Escape cancels | marked text underlined, candidate window next to the caret (not at 0,0), commit inserts once, cancel restores | not-run: needs a human and input-source changes on the user's Mac | not-run: no IME installed on a Windows test VM | not-run: XIM/IBus implemented (lane L3), no real IBus/Fcitx5 session yet | not-run |
| H3 | Dead keys | manual: ABC Extended / US International; ⌥e then e → é, ´ then space → ´ | composed character inserted once, no stray accent | not-run (human) | not-run | not-run | not-run |
| H4 | Non-US layouts and shortcuts | manual: German QWERTZ, French AZERTY, Dvorak; type text; use cmd-z/cmd-a/cmd-k bindings; check the Core/Render "keyboard layout observer" tests | typed characters follow the layout; shortcuts follow the documented rule (layout character vs physical key) consistently | partial: layout observer tests pass (C1); manual part not-run | not-run | not-run | not-run |
| H5 | Emoji picker / character palette | manual: ctrl-cmd-space in a text field, pick an emoji | inserted at the caret; Render "a11y/show_character_palette is routed" passes | partial: routing test pass (C3); picker not-run | not-run (win-.) | not-run | not-run |

## I. Screen readers

| Id | Item | Command / procedure | Pass criterion | MAC | WIN | X11 | WL |
|---|---|---|---|---|---|---|---|
| I1 | Accessibility tree, in-process (automated) | Render "a11y/*", "a11y-core/*"; Input "a11y/*"; Kit "a11y/*" | pass | pass on S1 (C3, 29 tests × 25) | partial on snapshot GO-2 (pre-C1): `a11y/*` 20/20 in the console session JIT and AOT incl. the real CUIAutomation client, ×5 100/100 (`results/WV2/runs/con-aot/out/full/tests-default.json`, `results/WV2/runs/con-aot/out/a11y-repeat`; EW2); out-of-process UIA reads 98 Workbench nodes (EWB2). Narrator not run (I3) | partial on C1: the 17 `Linux::atspi/*` tests pass on a Linux desktop host incl. a read-only real-bus org.a11y.Status read (`results/LX2/host-20261206T114705Z/tests`; ELX2); registry embedding and Orca not run | n/a |
| I2 | VoiceOver | manual, macOS: grant VoiceOver; open Workbench; VO-right through every control; VO-space on a button; edit a text field; move through the 100k DataGrid; open the command palette and dialog | every control announced with role + label (+ value/state); actions work; grid announces row/column position of 100,000; focus follows the dialog and returns | not-run: needs the Accessibility permission and a human (docs/ACCESSIBILITY.md) | n/a | n/a | n/a |
| I3 | Narrator and NVDA | manual, Windows: same script as I2 | same | n/a | not-run: console-session runs exist (EW1) but Narrator/NVDA were not started | n/a | n/a |
| I4 | Orca | manual, Linux: same script | same | n/a | n/a | not-run: AT-SPI2 bridge implemented (lane L2), Orca not run | not-run |

## J. Packaging and consumer installs per RID

| Id | Item | Command / procedure | Pass criterion | MAC | WIN | X11 | WL |
|---|---|---|---|---|---|---|---|
| J1 | App bundle per RID | MAC `./gx package <App>`; WIN/Linux: lane N's packaging scripts | bundle has one native exe, system libraries only, no JIT/runtime files; signed as policy says | partial: `.app` + DMG for Workbench and Hello (A3, K1); no notarization (needs a Developer ID decision by Jens) | not-run | not-run | n/a |
| J2 | NuGet packages consumed from a clean project | lane N: pack to a local feed, `dotnet new` consumer in an empty dir, PackageReference, build JIT + Native AOT, open the first window | consumer builds and runs on each RID; Gpx.Testing absent from the AOT binary | not-run by Q (lane N's consumer checks: `work/consumer-*`, coord/status/N.md) | pass (feed packed 10:37Z, not GO-2 or C1): lane N3's verify-consumer.cs on a Windows test VM console, path with a space, --runs 2: OK, 0 failures (`results/WV2/consumer/results`; EWC2) | partial on C1: consumer built only from the C1 packages, linux-x64 JIT: headless 7/7, real X11 window on XWayland 2/2 (wgpu), Gpx.Testing UI tests 3/3 (`results/LX2/host-20261206T114705Z/consumer-headless.json`, `…/consumer-window.json`, `…/consumer-uitests.log`; ELX2); verify-consumer.cs itself not run on Linux | n/a |
| J3 | Package metadata | inspect every .nupkg: version is 0.x/-local until 1.0, license expression present (after Jens decides), README, repository URL, symbols | all present and correct | blocked: licence not chosen (coord/README.md rule 5) | blocked | blocked | n/a |

## K. Developer experience

| Id | Item | Command / procedure | Pass criterion | MAC | WIN | X11 | WL |
|---|---|---|---|---|---|---|---|
| K1 | Fresh clone to first window, minimal env | `scripts/qa/dx-trial.sh <dir>` (export, `env -i`, bootstrap, doctor, first frame, QUICKSTART §3 Hello copied verbatim, §4 headless tests, §5 publish + package) | every documented step exit 0 without undocumented steps; time recorded | pass: 214.7 s end to end, bootstrap 50.8 s (SDK download 1.7 s + SHA-512 OK, restore+build 45.3 s), Hello first frame 12.0 s incl. build, CounterTests 7/7, Hello publish 0 IL/AOT warnings, package OK (`results/Q/dx-20261206T091817Z/steps.tsv`). wgpu default lane gave no first frame in a covered window within 30 s ("no surface texture (Occluded)"), as documented: needs an on-screen window | not-run (docs/QUICKSTART.md is macOS-only) | not-run | n/a |
| K2 | Docs links | `python3 scripts/qa/doc-links.py` | 0 broken links to tracked paths; links to machine-local results/ listed | fail: 4 broken (README → LICENSE; ACCESSIBILITY, API-GUIDE, WORKBENCH → ../coord/status/D.md) and 33 links into results/ that a clone does not have (`results/Q/docs/doc-links-main.txt`); coord/issues/Q-root-doc-links.md | n/a | n/a | n/a |
| K3 | Hot reload loop | `./gx dev <Example>`, edit Render, measure apply time (`./gx bench devloop`) | edits inside Render apply < 1 s | not-run by Q | not-run | not-run | n/a |

## L. Performance baselines

Budgets for 1.0 are proposed here and need Jens's sign-off; today's values come from docs/BENCHMARKS.md (on-screen window).

| Id | Item | Command | Pass criterion (proposed) | MAC | WIN | X11 | WL |
|---|---|---|---|---|---|---|---|
| L1 | Startup to first frame (warm) | `./gx bench startup --app Showcase --runs 10` (+ `--renderer metal`) | median ≤ 250 ms on the reference Mac | pass on S1, metal, covered window: median 159.9 ms (152.9–171.6), cold-ish 371.2 ms (`results/Q/bench-20261206T084835Z/startup-20261206T091552Z.json`); wgpu not run by Q | not-run | not-run | n/a |
| L2 | Idle CPU / frames | `./gx bench idle` | ≤ 0.5 % of one core, 0 frames in 10 s | pass on S1, metal covered: 0–0.1 %, 0 frames (idle JSON) | not-run | not-run | n/a |
| L3 | Scroll 10k rows | `./gx bench scroll` | CPU p95 ≤ 8.3 ms, 0 dropped frames | pass on S1, metal covered: CPU p95 5.25 / 5.44 / 7.60 ms, 0 dropped (`scroll-20261206T091709Z.json`) | not-run | not-run | n/a |
| L4 | DataGrid 100k rows | `./gx bench datagrid` | CPU p95 ≤ 8.3 ms, ≤ 2 dropped of 600 | pass on S1, metal covered: CPU p95 7.85 / 7.89 / 7.92 ms, dropped 1 / 1 / 2 (`datagrid-20261206T091739Z.json`); about 2× the on-screen numbers in BENCHMARKS.md, see RELIABILITY.md | not-run | not-run | n/a |
| L5 | Binary size | `./gx bench size` | Showcase exe ≤ 12 MB, DMG ≤ 6 MB | pass on S1: exe 9,767,264 B, DMG 4,489,507 B (`size-20261206T091524Z.json`) | not-run | not-run | n/a |

## M. Documentation

| Id | Item | Command / procedure | Pass criterion | All hosts |
|---|---|---|---|---|
| M1 | QUICKSTART works as written | K1 | pass | MAC pass (K1); WIN/Linux quickstarts do not exist yet: not-run |
| M2 | Public API documented | `tests/Gpx.Verification/verify.sh dx-xmldoc` | 0 CS1591 in src/ | not-run by Q (F's 06:30 snapshot reported PASS) |
| M3 | Docs ↔ code identifiers | `verify.sh dx-docs-consistency` | PASS | not-run by Q |
| M4 | Per-platform backend docs state what is and is not implemented | read docs/WINDOWS-BACKEND.md, LINUX-BACKEND.md, ACCESSIBILITY.md, API-MAPPING.md against the RC | no row claims more than its evidence | not-run |
| M5 | Links | K2 | 0 broken | fail (K2) |

## N. Support policy

| Id | Item | Procedure | Pass criterion | Status |
|---|---|---|---|---|
| N1 | Supported OS versions, CPUs, GPUs and renderers per platform written down | a SUPPORT.md (or README section) naming minimum macOS / Windows / distro + session type, required GPU APIs (Metal, DX12 FL, Vulkan 1.x), fallbacks | exists and matches what CI and this checklist cover | not-run: no such document; needs Jens's decision |
| N2 | Support window and security-fix policy | same document | states how long 1.x gets fixes | blocked: Jens |
| N3 | .NET SDK/runtime support | SDK pin (scripts/sdk-pin.env) and the .NET support lifecycle of that version | supported runtime at release time | not-run |

## O. Versioning and API docs

| Id | Item | Procedure | Pass criterion | Status |
|---|---|---|---|---|
| O1 | Versioning policy | SemVer statement; what counts as a breaking change (public API, behavior, renderer defaults) | written | not-run: no policy file |
| O2 | Public API baseline | API compat tool (e.g. package validation `EnablePackageValidation` with a baseline version) on every package | no unintended breaking changes vs the baseline | not-run: no baseline exists before the first release |
| O3 | Changelog | CHANGELOG.md for the release | lists user-visible changes since the last release | not-run |
| O4 | API reference | generated reference from the XML docs (M2) | builds without warnings | not-run |

## P. Security and rights audit

| Id | Item | Procedure | Pass criterion | Status |
|---|---|---|---|---|
| P1 | Licence of the project | Jens chooses the licence; LICENSE file, package metadata, README section | consistent everywhere | blocked: Jens (coord/README.md rule 5) |
| P2 | Clean-room provenance | independent review: no upstream GPUI/Zed code, shaders, comments, tests or assets copied (token-similarity scan of src/, native/, shaders vs the pinned zed tree, then manual review of hits) | no copied code | not-run |
| P3 | Downloads are pinned and verified | SDK SHA-512 (`scripts/sdk-pin.env`), wgpu-native SHA-256 (`native/wgpu/fetch.sh`) | mismatch refuses | pass for the SDK in K1 (`sdk_sha512_ok: true`, bootstrap.json); wgpu `.verified` sha256 matches the pin (doctor output in K1) |
| P4 | No secrets in the repo | secret scan of the tree and history (e.g. gitleaks) | 0 findings | not-run |
| P5 | Dependency vulnerabilities | `dotnet list package --vulnerable --include-transitive` per project | 0 known vulnerabilities | not-run |
| P6 | Native hardening | `verify.sh bundle`: no rpath, system libraries only; hardened runtime / signing per policy | PASS | not-run by Q |
| P7 | Copyright statements | Directory.Build.props `Copyright` and file headers agree with the chosen licence | consistent | blocked: P1 |

## Q. Third-party notices

| Id | Item | Procedure | Pass criterion | Status |
|---|---|---|---|---|
| Q1 | Every redistributed component listed | compare THIRD_PARTY_NOTICES.md with what a Native AOT binary links: .NET runtime, wgpu-native + its Rust crates (native/wgpu/LICENSES-inventory.md), any system libraries (not redistributed) | complete, licence texts included in the bundle/package | not-run |
| Q2 | Notices ship with the app and the packages | inspect `.app/Contents/Resources`, DMG, .nupkg | notices present | not-run |

## R. Gpx.Testing (lane T)

Items from coord/issues/T-Q-checklist.md. Gpx.Testing is a dev/test-only library; R8 checks it never ships in an app.

| Id | Item | Command / procedure | Pass criterion | MAC | WIN | X11 | WL |
|---|---|---|---|---|---|---|---|
| R1 | Library tests | `tests/Gpx.Testing.Tests` (part of `./gx test`; repeated with run-repeat.sh) | 29 passed, 0 failed | pass on S2: 29/29 in 10/10 JIT + 3/3 AOT (`results/Q/repeat-20261206T093333Z/`) | not-run | not-run | n/a |
| R2 | Workbench UI tests, headless | `examples/WorkbenchUiTests` exe (QA_EXTRA_DIRS in run-repeat.sh) | 6 passed, 0 skipped | pass on S2: 6/6 in 10/10 JIT + 3/3 AOT (`results/Q/repeat-20261206T093333Z/`) | not-run | not-run | n/a |
| R3 | Deterministic artifacts | same run twice with different `GPX_TESTING_ARTIFACTS`; compare | every file byte-identical except `writtenAtUtc` in metadata.json | pass on S2: 66 files × 12 iterations compared with iteration 1 (792 pairs), 0 differ (`results/Q/testing-artifacts-determinism-20261206T093333Z.txt`) | not-run | not-run | n/a |
| R4 | Real-window subset, background | `scripts/qa/testing-realwindow.sh <snapshot> 3` (`--real-window`, GPX_NO_ACTIVATE=1, GPX_BACKGROUND=1, private pasteboard) | 6 passed; frontmost app unchanged; metadata mode real-window, active false; general pasteboard changeCount unchanged | pass on S2: 3/3 runs 6/6, frontmost "T3 Code (Nightly)" before and after, changeCount 1069 → 1069, metadata 18 × active false (`results/Q/testing-realwindow-20261206T095120Z/`). Dock icon not checked (would need a screen capture) | not-run | not-run | n/a |
| R5 | Mode boundaries | Gpx.Testing.Tests boundary group (real-window driver refuses without GPX_NO_ACTIVATE=1; headless `ui.RealWindow` throws ModeBoundaryException) | pass | pass on S2 (inside R1) | not-run | not-run | n/a |
| R6 | Secrets redacted | Gpx.Testing.Tests "secure fields" test; grep every artifact for the test secret | "hunter2" in no artifact file | pass on S2: R1 green and 0 files containing it across all 13 iterations' artifacts | not-run | not-run | n/a |
| R7 | AOT-compatible | `./gx publish Gpx.Testing.Sample` | 0 IL/AOT warnings, binary contains Gpx.Testing names | pass on S2: 0 IL/AOT warnings, ILC ran; 2 matching strings (`results/Q/testing-aot-20261206T093333Z/`) | not-run | not-run | n/a |
| R8 | Not shipped in apps | `./gx publish Workbench`; `strings -a …/Workbench \| grep -cE 'Gpx\.Testing\|UiSession\|LocatorAssertions'` | 0 | pass on S2: 0 (`results/Q/testing-aot-20261206T093333Z/strings.txt`) | not-run | not-run | n/a |
| R9 | Docs | docs/TESTING.md covers headless vs real-window guarantees, redaction policy, runner adapters without a runner dependency | present and accurate | not-run by Q (docs/TESTING.md exists in S2; not reviewed) | n/a | n/a | n/a |
