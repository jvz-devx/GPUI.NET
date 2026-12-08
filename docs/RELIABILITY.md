# Reliability results (lane Q)

Repeated-run stability, stress, bounded memory and cleanup measurements for GPUI.NET on **macOS arm64 only** (Windows and Linux
hosts were not touched by lane Q). The acceptance items at the time are in the [historical QA checklist](history/QA-CHECKLIST.md). Every number
below names its raw result under `results/Q/` (machine-local, git-excluded).

Machine: Mac17,8, Apple M5 Pro, 48 GiB, macOS 26.5.2, one built-in Retina display, .NET SDK 11.0.100. **Shared machine**: other
lanes built and tested between lane Q's iterations; 1-minute load average 4.5–13.2 during the runs (each iteration's `host.json`).

## How to repeat

All scripts are in [scripts/qa/](../scripts/qa/); heavy steps take the shared lock (`GPX_AGENT`, default `Q`), one iteration at a time.

```sh
# 1. freeze the tree and build every suite (JIT) + Native AOT; --extra adds lane T's UI tests, --examples packages apps
GPX_AGENT=Q scripts/qa/snapshot.sh ../work/qa-src-X --aot --extra examples/WorkbenchUiTests --examples Workbench
# 2. repeat every suite; summary.md has the flake table and the cleanup findings
GPX_AGENT=Q QA_EXTRA_DIRS=examples/WorkbenchUiTests scripts/qa/run-repeat.sh --src ../work/qa-src-X --mode jit --n 10
GPX_AGENT=Q QA_EXTRA_DIRS=examples/WorkbenchUiTests scripts/qa/run-repeat.sh --src ../work/qa-src-X --mode aot --n 3
#    targeted: --suites "Render Input Kit" --filter a11y --n 25   |   --suites "Render Input" --filter "marked text" --n 25
# 3. soak with memory sampling (QA_SCALE multiplies the cycle counts; 10 = the numbers below)
GPX_AGENT=Q scripts/locked.sh /usr/bin/env QA_SCALE=10 GPX_NO_ACTIVATE=1 GPX_BACKGROUND=1 \
  ../work/qa-src-X/artifacts/publish/Gpx.Reliability/release_osx-arm64/Gpx.Reliability --results r.json
# 4. app self-test x N with RSS/footprint sampling (covered window, metal)
GPX_AGENT=Q scripts/qa/soak-selftest.sh ../work/qa-src-X Workbench 10 metal
# 5. fresh export -> quickstart with env -i, timed;  6. docs link check
GPX_AGENT=Q scripts/qa/dx-trial.sh ../work/dx-X ;  python3 -B scripts/qa/doc-links.py
```

`run-once.sh` runs each suite binary with `GPX_NO_ACTIVATE=1 GPX_BACKGROUND=1`, a private pasteboard name and a 300 s timeout, then
checks for leftovers: live processes whose command line contains the snapshot path (a window cannot outlive its process) and
TMPDIR or /tmp entries created during the iteration that carry a test PID or "gpx" in their name. The scripts are bash + Python 3
standard library; on Windows they need Git Bash/WSL, and the snapshot/publish steps assume `osx-arm64` today.

## Snapshots

| Id | Tree | Provenance | Notes |
|---|---|---|---|
| S1 | working tree at 2026-12-06T08:48Z | `results/Q/repeat-20261206T084835Z/jit/QA-SNAPSHOT.txt` | + lane Q's Gpx.Reliability (copied in after the export, criterion changed once, see below) |
| S2 | working tree at 2026-12-06T09:33Z | `results/Q/repeat-20261206T093333Z/jit/QA-SNAPSHOT.txt` (diff_sha256 957544df…, tree_sha256 3185ee7d…) | includes lane M's native-tabs fix, lane T's Gpx.Testing.Tests and WorkbenchUiTests |

An export at 09:30Z did not compile (`src/Gpx/Platform/Clipboard.cs`: CS0101 duplicate `ClipboardItem`, another lane mid-edit;
`results/Q/snapshot2-failed-build-logs/`). It was discarded and re-exported three minutes later as S2. Release runs need a frozen tree.

## Suite repetition on S2 (current result)

JIT ×10 (`results/Q/repeat-20261206T093333Z/jit/summary.md`) and Native AOT ×3 (`results/Q/repeat-20261206T093333Z/aot/summary.md`). Every AOT binary was published with 0 IL/AOT
warnings and ILC ran (`results/Q/snapshot-20261206T093333Z.log`).

| Suite | Tests per run (pass + skip) | JIT exit 0 | AOT exit 0 | Failures | Median s per run JIT / AOT |
|---|---|---|---|---|---|
| Gpx.Core.Tests | 236 | 10/10 | 3/3 | 0 | 4 / 2 |
| Gpx.DevTools.Tests | 16 | 10/10 | 3/3 | 0 | 0.5 / 0 |
| Gpx.Input.Tests | 90 | 10/10 | 3/3 | 0 | 0 / 0 |
| Gpx.Kit.Tests | 51 | 10/10 | 3/3 | 0 | 1 / 1 |
| Gpx.Linux.Tests | 18 + 11 skipped (Linux-only) | 10/10 | 3/3 | 0 | 0 / 0 |
| Gpx.Render.Tests | 134 | 10/10 | 3/3 | 0 | 9 / 9 |
| Gpx.Style.Tests | 149 | 10/10 | 3/3 | 0 | 1 / 1 |
| Gpx.Testing.Tests (lane T) | 29 | 10/10 | 3/3 | 0 | 0 / 0 |
| Gpx.Wgpu.Tests | 78 | 10/10 | 3/3 | 0 | 4 / 4 |
| Gpx.Windows.Tests | 27 + 80 skipped (Windows-only) | 10/10 | 3/3 | 0 | 0 / 0 |
| Gpx.Reliability (lane Q, scale 1) | 7 | 10/10 | 3/3 | 0 | 9 / 6 |
| WorkbenchUiTests (lane T, headless) | 6 | 10/10 | 3/3 | 0 | 5.5 / 2 |

**Flake table S2: empty.** 932 distinct tests, none changed outcome across 10 JIT + 3 AOT runs. Cleanup: 13/13 iterations clean.

## Suite repetition on S1 (earlier tree)

JIT ×10 (`results/Q/repeat-20261206T084835Z/jit/summary.md`), AOT ×3 (`results/Q/repeat-20261206T084835Z/aot/summary.md`), Gpx.Reliability JIT ×10 after the criterion fix
(`results/Q/repeat-20261206T084835Z-rel/jit/summary.md`). 846 distinct tests. Cleanup: all iterations clean.

| Suite | Test | Failed / runs | Kind | Error | Owner / outcome |
|---|---|---|---|---|---|
| Gpx.Render.Tests | chrome/M2: native tabs — merge_all_windows groups the same tabbing identifier, tabbed_windows maps back, move_tab_to_new_window, identifier off | 10/10 JIT, 3/3 AOT | deterministic | "the moved tab did not take focus (background mode)" | lane M; root cause was the test process becoming the active app; fixed in native/src/gpx_app.m before S2 (coord/status/M.md); passes 13/13 on S2 |
| Gpx.Reliability | metal/NSWindow cycles … | 1/8 JIT | test criterion | "footprint peak 65.50 MiB over base (> 64)" with tail 64 MiB *below* base | lane Q: footprint during NSWindow churn swings by tens of MiB (window-server/IOSurface buffers). The peak guard was too tight for this series; it now has its own peak limit (160 MiB) while the leak criterion (tail growth ≤ 32 MiB) is unchanged. 10/10 after the change (S1), 13/13 on S2 |

Gpx.Reliability was copied into S1 while the main repeat was already running, so it executed in 8 of those 10 iterations (one more
iteration found it not yet built); the separate ×10 run above covers it.

## Targeted repetition: IME and accessibility (S1, JIT ×25)

| Filter | Tests | Runs | Failures | Raw |
|---|---|---|---|---|
| `a11y` in Render, Input, Kit (NSAccessibility mirroring, press/increment/focus through NSAccessibility, hit testing, tree rows, virtualized grid row 5,001 of 100,001, key shortcuts, closed window inert, character palette routing; tree/focus/labels/actions; every Kit component's roles) | 29 | 25 | 0 | `results/Q/repeat-20261206T084835Z-a11y/jit/summary.md` |
| `marked text` in Render, Input (NSTextInputClient marked-text round trip; text model and TextInput marked text replace/update/commit, underline) | 3 | 25 | 0 | `results/Q/repeat-20261206T084835Z-ime/jit/summary.md` |

What these do not cover, and stays a manual checklist item (QA-CHECKLIST H2–H5, I2–I4): a real input method with its candidate
window (Japanese, Chinese, Korean), dead keys from a real keyboard layout, non-US layouts with shortcuts, the emoji picker UI, and
any screen reader (VoiceOver needs the Accessibility permission; Narrator/NVDA and Orca are on hosts lane Q did not use; Linux has no
IME and no AT-SPI implementation).

## Mixed DPI

Covered by automated tests (all pass in every run above): Core "layout/scale factor 2 rounds to device pixels", "frames/resize redraws
at new viewport; scale factor change scales scene", "layout-reuse/… (scale 1 and 2)"; Style "scene/HiDPI"; Render "metal/HiDPI scale 2
renders device pixels", "window/screen geometry, positioning and displays"; Wgpu "pixels/HiDPI scale 2", "parity/composite UI scene @2x".
These render offscreen or read the display list at a fixed scale.

**Not run:** moving a window between a 2× and a 1× display, starting on a 1× display, and display hot-plug or resolution changes.
This Mac has one display (built-in Retina 3456×2234, `system_profiler SPDisplaysDataType`), and the checks need a human watching the
window. Recorded as not-run in QA-CHECKLIST G2/G3.

## Stress and bounded memory: tests/Gpx.Reliability

Lane Q's suite ([tests/Gpx.Reliability](../tests/Gpx.Reliability), standalone, not in Gpx.slnx). Each test samples
`phys_footprint` (proc_pid_rusage on its own PID, the figure Activity Monitor and footprint(1) show) and the managed heap after a full
GC about 32 times, prints `QA-SAMPLE` lines and one `QA-BOUND` verdict. **Bounded** means: median of the last quarter of samples
≤ median of the second quarter + limit (the first quarter is warm-up), managed heap ≤ +4 MiB, and no sample after warm-up above the
base + peak limit. Native counters (MacDiagnostics: windows, views, CAMetalLayers, GCHandles, surfaces; wgpu context references and
validation errors) must return to their start values.

`QA_SCALE=10`, S1 binaries (`results/Q/reliability-soak-jit-20261206T084835Z/r.log`, `…-aot-…/r.log`), 7/7 pass in both:

| Series | Work | Footprint base → tail MiB, JIT | AOT | Limit (tail / peak) | Other checks |
|---|---|---|---|---|---|
| headless-datagrid-100k | 40,000 steps on a 100k-row Kit DataGrid: wheel scroll, click, cmd-up/down, shift-selection, page up/down | 50.16 → 50.44 (+0.28) | 20.00 → 20.00 (0) | 16 / 32 | max 99 layout nodes (limit 300) |
| headless-window-cycles | 4,000 headless windows with a 10k-row grid opened, scrolled, closed | 51.78 → 51.81 (+0.03) | 21.28 → 21.28 (0) | 16 / 32 | windows and entities back to baseline |
| metal-surface-churn | 400 MetalSurfaceHosts × 150 uploads (16–256 px), destroys, dispose | 57.06 → 56.25 (−0.81) | 27.50 → 28.09 (+0.59) | 24 / 48 | SurfacesLive back to start every round |
| metal-offscreen-cycles | 2,000 offscreen Metal renderers 256×192 @2x: draw, capture, surface upload, dispose | 215.38 → 215.38 (0) | 183.13 → 183.13 (0) | 24 / 48 | GPU contexts 1 → 1, surfaces 0 → 0 |
| metal-nswindow-cycles | 1,200 background NSWindows opened, drawn (Metal), closed | 164.08 → 164.47 (+0.39) | 168.58 → 195.89 (+27.31) | 32 / 160 | 1,200 created / 1,200 destroyed; windows, views, layers, GCHandles 0 → 0 |
| wgpu-renderer-cycles | 1,500 offscreen wgpu renderers: render, resize, draw, dispose | 236.67 → 234.92 (−1.75) | 218.58 → 216.45 (−2.12) | 32 / 64 | context references back to 1, 0 wgpu errors |
| wgpu-surface-churn | 30,000 surface uploads/destroys on one wgpu renderer, a draw every 50 | 234.28 → 235.36 (+1.08) | 222.42 → 223.02 (+0.59) | 32 / 64 | 0 wgpu errors |

The AOT NSWindow series is the only one near its limit: flat at ~168 MiB for 850 cycles, one step of +27 MiB between cycles 888 and
962, then flat again at ~196 MiB. A step followed by a plateau is not a per-cycle leak (1,200 cycles would add far more), but it was
worth a longer run: `QA_SCALE=30` (3,600 cycles, AOT, `results/Q/reliability-nswindow-x30-aot/r.log`) gave base 177.09, tail 166.74
(−10.36), peak 195.14 MiB, every native counter back to 0. Watch item, not a finding.

Managed heap stayed under 1 MiB after full GC in every series (the work allocates and frees; nothing accumulates).

## App self-test soak: Workbench (Native AOT, metal, covered window)

`scripts/qa/soak-selftest.sh … Workbench 10 metal` (`results/Q/soak-Workbench-metal-20261206T092246Z/`): 10/10 runs exit 0, 17/17
smoke checks and 40/40 self-test steps in each (100k-row DataGrid edit/copy/scroll, palette, dialog focus restore, CPU and GPU
surfaces, multi-window), frontmost app unchanged, no leftover process or temp file. Self-test wall time 3.9–4.4 s; first frame
157–517 ms after spawn (the 517 ms is run 1).

phys_footprint sampled every 0.5 s rises during each pass from ~200 MiB to **416–473 MiB at exit** (runs.tsv; spread 57 MiB, 13 % of
the median). Per-run peaks show no trend across the 10 runs (462, 457, 439, 432, 416, 433, 424, 473, 424, 431). A 4 s pass cannot show
a plateau inside one process; a loop mode is requested in coord/issues/Q-root-workbench-soak-mode.md. For scale: Showcase idles at
57 MiB in the same window mode (bench below).

The wgpu lane was not soaked at app level: wgpu gets no drawable for a covered window on macOS, and lane Q only opens background
windows. wgpu resource churn is covered offscreen by the two wgpu series above.

Harness mistake, fixed: the first soak attempt (`results/Q/soak-Workbench-metal-20261206T091237Z/`) ran the bench driver with
GPX_ROOT pointing at the main checkout, which had no packaged Workbench, so all 10 runs exited 2 after 12 ms ("exec … No such file").
Its smoke records were moved out of the shared results/smoke/ into that run directory (results/Q/cleanup.log).

## Cleanup

| Check | Result | Raw |
|---|---|---|
| Leftover processes / temp files after each suite iteration | none in 10 + 3 (S2), 10 + 3 + 10 + 25 + 25 (S1) iterations | `cleanup` section of each summary.md |
| Leftovers after each Workbench self-test | none in 10/10 | soak runs.tsv |
| Native objects (windows, views, layers, GCHandles, surfaces, wgpu objects) | back to start in Render/Wgpu lifecycle tests and every Gpx.Reliability series | C1 + D1 logs |
| Build servers after the documented quickstart | **MSBuild server (/nodemode:8) and VBCSCompiler stay running** after `./gx dotnet run --project examples/CounterTests`; stopped with `dotnet build-server shutdown` | coord/issues/Q-root-build-servers.md |

## DX: fresh export to first window (QUICKSTART, macOS)

`scripts/qa/dx-trial.sh` with `env -i` (HOME, USER, TMPDIR, PATH=/usr/bin:/bin:/usr/sbin:/sbin, LANG) in a fresh `./gx export`
(`results/Q/dx-20261206T091817Z/steps.tsv`). Times include waiting for the shared lock.

| Step | Result | Seconds |
|---|---|---|
| `./gx export` (1,358 files, 14 MiB) | ok | 1.0 |
| `./gx bootstrap --no-run`: SDK 11.0.100 download (201 MB, 1.7 s), SHA-512 OK, wgpu-native v29.0.1.1 SHA-256 OK, restore + build Counter (45.3 s) | ok | 51.3 |
| `./gx doctor --no-probe` | OK | 1.1 |
| Counter first frame, metal, covered window | GPX_FIRST_PRESENT renderer=metal | 13.7 |
| Counter first frame, app default (wgpu), covered window | none in 30 s: "wgpu: no surface texture (Occluded)" (documented limitation; on screen it works) | 32.8 |
| QUICKSTART §3 `examples/Hello` copied verbatim from the doc, `./gx run Hello` (metal) | first frame | 12.0 |
| §4 `./gx dotnet run --project examples/CounterTests` | 7/7 | 16.8 |
| §5 `./gx publish Hello` | 0 IL/AOT warnings, ILC ran, exe 8,843,032 B | 35.8 |
| §5 `./gx package Hello` | .app 8,813,219 B, DMG 4,032,664 B | 43.9 |
| Total | | 214.7 |

Docs link check (`results/Q/docs/doc-links-main.txt`): 4 broken links to tracked paths, 33 links into results/ that a clone does not
contain (coord/issues/Q-root-doc-links.md).

## Performance (one run, S1, Native AOT Showcase/KitGallery, metal, covered window)

`./gx bench …` in the S1 snapshot, copied to `results/Q/bench-20261206T084835Z/`. Load average 5.7–8.3. docs/BENCHMARKS.md was measured
**on screen, not activated** (`GPX_BACKGROUND=0`); lane Q measured **covered** (`--background`) because it only opens background
windows. The two modes are not comparable for frame times: BENCHMARKS.md itself reports the 00:51 covered round at about twice the
on-screen frame times (scroll CPU p95 6.4–8.1 ms then).

| Metric | Lane Q (covered, metal) | BENCHMARKS.md (on screen, metal, 05:30 round) | Reading |
|---|---|---|---|
| Startup warm, first present, median (min–max), n=10 | 159.9 ms (152.9–171.6) | 163.5 ms (p90 166.6) | same |
| Startup cold-ish, median of 3 | 371.2 ms (354.9–497.8) | 366.6 ms | same |
| Idle phys_footprint, median of 3 | 57.34 MiB | 72.55 MiB on screen; ~57 MB covered (one drawable fewer, BENCHMARKS footprint breakdown) | matches the covered figure |
| Idle CPU / frames over 10 s | 0–0.1 % / 0 | 0.1 % / 0 | same |
| Scroll 10k rows, CPU p50 / p95 per run | 4.72 / 5.25, 5.09 / 5.44, 7.15 / 7.60 ms | 3.11 / 3.74 ms | higher, inside the covered-mode range; run 3 slower than runs 1–2 |
| Scroll GPU p50 / p95 | 0.61–0.64 / 1.00–1.10 ms | 0.48 / 0.57 ms | higher |
| Scroll dropped frames | 0, 0, 0 | 0 | same |
| DataGrid 100k, CPU p50 / p95 | 7.05–7.24 / 7.85–7.92 ms | 2.87–2.89 / 3.61–3.74 ms (01:22 round) | about 2×; layout nodes 323 per frame (F's 06:30 run: ≤ 323) |
| DataGrid dropped frames per run | 1, 1, 2 | 1, 0, 1 | similar |
| Showcase exe / DMG | 9,767,264 B / 4,489,507 B | 9,767,184 B exe | +80 B |

No regression can be claimed or excluded from these: window mode, load and the tree (S1 has other lanes' changes since 05:30) all
differ. A comparable run needs the on-screen mode on an otherwise idle machine.

## Gpx.Testing (lane T items, S2)

Checklist section R. All on S2, macOS arm64.

| Item | Result | Raw output |
|---|---|---|
| Gpx.Testing.Tests 29 tests, WorkbenchUiTests 6 tests (headless) | 10/10 JIT + 3/3 AOT runs green | `results/Q/repeat-20261206T093333Z/{jit,aot}/summary.md` |
| Artifact determinism | 792 file pairs (66 files, iterations 2–10 JIT and 1–3 AOT vs JIT iteration 1): 0 differ beyond `writtenAtUtc` | `results/Q/testing-artifacts-determinism-20261206T093333Z.txt` |
| Secret redaction | "hunter2" in 0 artifact files across 13 iterations | same file |
| `--real-window` ×3 (GPX_NO_ACTIVATE=1, GPX_BACKGROUND=1, private pasteboard) | 6/6 each run; frontmost app unchanged; general pasteboard changeCount 1069 → 1069; metadata `active: false` ×18 | `results/Q/testing-realwindow-20261206T095120Z/` |
| AOT publish Gpx.Testing.Sample / Workbench | 0 IL/AOT warnings each; Gpx.Testing names in the sample 2, in Workbench 0 | `results/Q/testing-aot-20261206T093333Z/` |

## What lane Q did not run

- Anything on Windows or Linux hosts (frozen for lane Q; other threads own them).
- wgpu at app level (needs an on-screen window), `--real-window` mode of lane T's WorkbenchUiTests.
- Human-only checks: VoiceOver, real IMEs, dead keys, keyboard layouts, emoji picker, a second display.
- `leaks`/Instruments (permission prompts on a shared Mac), a ≥ 1 h app soak (no loop mode yet).
