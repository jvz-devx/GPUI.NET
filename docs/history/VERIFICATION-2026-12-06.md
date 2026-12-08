# Gpx independent verification report (agent F)

> Historical record from December 6, 2026. Not maintained; see [current verification](../VERIFICATION.md).

Verifier: agent F, model claude-opus-5-5 (Opus 5.5). Independent of the implementers: F writes no product code; every check below
was run by F with the commands shown, through the shared lock (`scripts/locked.sh`, `GPX_AGENT=F`). Raw outputs are under
`tests/Gpx.Verification/results/<run>/` (`summary.txt` = one `CHECK <id> PASS|FAIL|SKIP <detail>` line per check, plus logs/PNGs).
Parity per upstream API: docs/API-MAPPING.md. Machine: Apple M5 Pro, macOS 26.5 (arm64), shared with other work (timings are
indicative, not benchmarks).

Verdicts: **PASS** (check ran and met the criterion), **FAIL** (ran, criterion not met), **NOT VERIFIED** (could not run yet, reason given).

Status: DRAFT (2026-12-05T23:57:17.182Z): Gates 1 (Counter) and M1 Showcase verified as below. Sections fill in as gates are reached.

## How the checker itself was validated
| What | Command | Raw outcome | Verdict |
|---|---|---|---|
| AOT warning gate is not blind | `tests/Gpx.Verification/verify.sh aot tests/Gpx.Verification/negative-control/NegativeControl.csproj negative-control` (deliberate `Type.GetType(string)` + `MakeGenericType`) | `CHECK aot/negative-control FAIL IL/AOT warnings=2` (IL2057, IL3050) — results/20261205-232153-negative-control | PASS (gate detects warnings) |
| Gate refuses to certify when ILC did not run | logic in verify.sh `cmd_aot` (fresh `--artifacts-path`, requires "Generating native code" in log) | output dir deleted before each publish, so incremental builds cannot hide ILC warnings | by construction |
| PNG reader used for pixel checks is F's own | `verify.sh tool selfcheck` with `GPX_VERIFY_SYS_PNG` = a PNG encoded by macOS `sips` | roundtrip 37x23 exact; OS PNG 1024x1024 decodes | PASS |

## M1 acceptance (docs/PHASE1.md §7)
| # | Item | Verdict | Evidence |
|---|---|---|---|
| 1.a | Native AOT publish, zero IL2xxx/IL3xxx | PASS | fresh `--artifacts-path` publishes, ILC ran, 0 IL/AOT warnings, 0 other warnings: Counter (tests/Gpx.Verification/results/20261205-233638-gate1), Showcase (tests/Gpx.Verification/results/20261206-005428-showcase), every test suite that compiled (tests/Gpx.Verification/results/20261206-003557-suites). Gate detail (02:12): dsymutil notes (runtime-pack static libs, clang module-cache .pcm files the OS removed from /var/folders) are not ILC warnings; F excludes exactly those two patterns from the codeless-warning count and lists them in publish-<name>.dsymutil-notes.txt; anything else codeless still fails the gate. Final snapshot 20261206-063033-snapshot: Counter/Showcase/KitGallery/Workbench packages 0 IL/AOT warnings with native code generated; AOT gate PASS for 9 suites + 8 examples + DevLoopApp ×2 |
| 1.b | No JIT/runtime dependency in the .app | PASS | Counter.app + Showcase.app: no .dll/.json/.dylib, one arm64 Mach-O (Showcase 9,321,688 B), linked libs all /usr/lib or /System (20), no LC_RPATH, no JIT/hostfxr symbols; at runtime 1102 dyld images, all system, AGXMetalG17X loaded (tests/Gpx.Verification/results/20261206-005428-showcase). Since 01:02 the packages are sealed: `codesign -v --strict` PASS on both (tests/Gpx.Verification/results/20261206-010254-sealed); before that it failed (coord/issues/F-codesign-bundle.md, fixed by E); re-checked on the 01:31 re-package: codesign PASS for Showcase.app and KitGallery.app, 1102 runtime images all system, AGX loaded (tests/Gpx.Verification/results/20261206-013116-native). Final snapshot 20261206-063033-snapshot: bundle gate PASS on all four packaged apps, incl. `codesign --verify --strict --deep`; Showcase runtime 1102 images, all system |
| 1.c | Packaged Showcase self-test: exit code, JSON, PNG pixels, renderer, input through AppKit | PASS (AppKit routing from app-reported shim counters) | tests/Gpx.Verification/results/20261206-013116-native (01:31–01:41, Native AOT .app re-packaged and sealed): three runs (default lane = wgpu, GPX_RENDERER=metal, GPX_RENDERER=wgpu), each exit 0, 36/36 steps (clicks, keys, tab/shift-tab, ASCII + non-ASCII insertText, IME marked/commit, private-pasteboard copy/paste, wheel scroll, 10k-row list end, resize, 3-window lifecycle, a11y), captures decoded by F's codec with probes matching. Input through AppKit: A's native shim counters (incremented inside the NSView / NSTextInputClient handlers, written by D's runner) show keyDown 22, mouseDown 8, scrollWheel 1, insertText 5, setMarkedText 1 for 62 synthesized events on every lane; F's check `evidence/native-input` requires them non-zero. The counters are reported by the app itself; F has no out-of-process view of AppKit (no TCC). Earlier run without counters: tests/Gpx.Verification/results/20261206-005428-showcase. Final snapshot 20261206-063033-snapshot: Showcase 36/36 on metal, wgpu and the default lane; evidence/native-input + native-lifecycle PASS |
| 1.d | All test suites green (JIT + Native AOT) | PASS (final snapshot in the freeze, 06:30–06:36; first green 02:20–02:25) | tests/Gpx.Verification/results/20261206-021909-rehearsal: JIT 9/9 suites green (Core 200, DevTools 11, Input 86, Kit 51, Linux 18 + 11 skipped, Render 123, Style 149, Wgpu 78, Windows 9 + 60 skipped on macOS); Native AOT 9/9 fresh publishes with ILC run and 0 IL2xxx/IL3xxx warnings, all green (Core 201, DevTools 11, Input 86, Kit 51, Linux 18, Render 123, Style 149, Wgpu 78, Windows 9). Skips are platform tests (Linux/Windows backends on macOS). Before that, 01:48–02:15 runs each had one suite mid-edit (…/20261206-014807, …/20261206-021459). Final snapshot 20261206-063033-snapshot (06:30–06:36, frozen tree): JIT and Native AOT both green, identical counts: Core 215, DevTools 11, Input 89, Kit 51, Linux 18 (+11 skipped), Render 124, Style 149, Wgpu 78, Windows 13 (+68 skipped) |
| 1.e | Offscreen Metal readback, F-built scenes | PASS (Metal + CG offscreen) | results/20261205-232109: 35/35 `CHECK scene/*` PASS; Native AOT build of the checker: 35/35 PASS (results/20261205-232124-aot-tool). Final snapshot 20261206-063033-snapshot: scene 114/114 PASS |
| 1.f | Lifecycle (close/quit/release/native disposal) | PASS (app-reported native + app counters, cross-checked by F) | tests/Gpx.Verification/results/20261206-013116-native: Showcase on metal, wgpu and the default lane: native windows created 4, destroyed 3, live 1; native views 1, CAMetalLayers 1, GPU contexts 1, surfaces 0 at the end; app entities 6 → 6, subscriptions 6 → 6, pending effects 0. F's `evidence/native-lifecycle` checks created − destroyed = live, views = windows, layers ≤ windows, app windows = native windows, and Showcase entities/subscriptions back to their start values. Workbench (both renderers) consistent too. Headless: F probe GC vs Release PASS; W lifecycle tests (20 cycles) PASS. Not done: an out-of-process leak check (Instruments/leaks). Final snapshot 20261206-063033-snapshot: native-lifecycle PASS on all 13 app smokes |
| 1.g | No writes to the general pasteboard | PASS | general changeCount 1069 → 1069 across every self-test run (Counter + 3 Showcase runs incl. a clipboard roundtrip on the private pasteboard). Final snapshot 20261206-063033-snapshot: general-pasteboard-untouched PASS on all 13 smokes (private pasteboard per run) |
| 1.h | Idle CPU ≈ 0 | PASS | Counter.app and Showcase.app (default renderer): 0.00 % of one core over 10 s after 4 s settle (cputime unchanged, tests/Gpx.Verification/results/20261206-005428-showcase/idle-Showcase.app.txt); re-checked 01:43 on the re-packaged Showcase.app: 0.00 % (tests/Gpx.Verification/results/20261206-013116-native). Final snapshot 20261206-063033-snapshot: Counter 0.10 %, Showcase 0.00 % of one core over 10 s |

## Lanes and must-haves (summary; row-level evidence in docs/API-MAPPING.md)
| Area | Verdict | Basis |
|---|---|---|
| wgpu (W.1–W.10, target lane) | PARTIAL | F's own scenes rendered by WgpuRenderer.CreateOffscreen with validation on: all PASS, 0 validation errors, bit-identical to Metal on this Mac (wgpu runs on its Metal backend here, same GPU and same shader math, so this says nothing about Vulkan/DX12). Default lane of every packaged app is wgpu; Showcase/Workbench/KitGallery self-tests PASS on it. Wgpu.Tests 78/78 JIT and AOT. Linux: wgpu on llvmpipe (software) only |
| Linux (4.L, agent L, a Linux headless host) | PARTIAL | L's final run results/linux/run-20261206-013204-all: 79/79 F checks PASS (provenance a Linux headless host, RC SDK labelled test-only, JIT + Native AOT variants, software renderers, no JIT runtime mapped in AOT, X11/XInput2 events, ELF publish). Not tested: Wayland, IME, any GPU (no performance claims) |
| Windows (G) | NOT VERIFIED | Nothing has executed on Windows. G's VM lane is parked on a host-key decision only Jens can make (coord/issues/G-vm-hostkey.md). results/windows/abi-check.json is a metadata check run on macOS and is rejected as execution evidence |
| Style (S.0–S.15) | PARTIAL | 4 F probes (w1_2+p4, p8+mneg4, rounded_md = 6 px, shadow_sm = 2 layers) PASS; other rows cite Style.Tests that pass in F's re-runs (149/149) |
| Kit (K1–K6) | PARTIAL | KitGallery Native AOT .app self-test on metal + wgpu PASS, codesign valid; Kit.Tests 51/51 JIT and AOT; DataGrid rows F-probed (DX12) |
| DX1–DX11 (H + F) | PARTIAL | F checks: no reflection/dynamic/Expression in src (PASS), docs↔code identifiers, DX10 inspector absent from the release AOT binary with a positive control (PASS), DX11 redaction + deterministic replay probes (PASS). DX2.a FAIL: Gpx.Renderer.Wgpu has 737 public members without XML docs (H), and CS1591 is suppressed repo-wide. DX4/DX6 from H's raw logs (bootstrap 17.8 s with SHA-512 verified; hot reload 0.19–0.59 s); DX8 Windows not verified |
| DX12 DataGrid | PASS (DX12.e: F ran the 100k-row bench itself, `tests/Gpx.Verification/dx12-bench.sh` → results/20261206-044040-dx12bench; GPU/interval percentiles computed by F from the per-frame trace; the app's CPU-frame percentiles stay app-reported, no raw samples) | F probes: 100k rows with bounded primitives, selection keyed by row identity across a re-sort, edit commit/cancel invariants, TSV with Excel quoting through F's own adapter with the platform clipboard untouched; Workbench Native AOT grid steps on metal + wgpu |
| DX13 surfaces | PARTIAL (no zero-copy/FFmpeg claim: PASS) | Surface tests pass on wgpu and Metal lanes (Core/Input/Render/Wgpu); Workbench surface steps on both renderers (app-reported). GPU producers (native target) on wgpu, headless and Metal (A2): Render `surface/GPU target: …` ×4 + `surface-core/GPU producer … Metal window` PASS JIT + AOT (checkpoint 20261206-043103-checkpoint); CoreGraphics lane CPU only; no zero-copy claim for external sources |

## Final snapshot (code freeze 06:30–07:15)
Command: `tests/Gpx.Verification/snapshot.sh` (all steps through the shared lock, GPX_AGENT=F). Rehearsal: tests/Gpx.Verification/results/20261206-021909-rehearsal (02:19–02:32, every step exit 0).
Checkpoints before the freeze (same script): 04:31 tests/Gpx.Verification/results/20261206-043103-checkpoint and 05:40 tests/Gpx.Verification/results/20261206-054001-checkpoint2 (05:40–05:46): every step exit 0, summary 523 PASS / 0 FAIL / 28 SKIP (SKIPs: stripped-symbol NativeAOT marker, steps-coverage list only applied to Showcase, captures without declared probes, tool build skipped for linux-evidence). Suites JIT = AOT: Core 215, DevTools 11, Input 89, Kit 51, Linux 18 (+11 skipped off-Linux), Render 124, Style 149, Wgpu 78, Windows 13 (+68 skipped off-Windows).
Result (06:30:33–06:36:40, tests/Gpx.Verification/results/20261206-063033-snapshot, F alone on the lock, tree frozen): **all 42 steps exit 0; summary 527 PASS / 0 FAIL / 28 SKIP** (SKIP reasons as in the checkpoints).
- Suites, JIT and Native AOT, identical counts: Core 215, DevTools 11, Input 89, Kit 51, Linux 18 (+11 skipped off-Linux), Render 124, Style 149, Wgpu 78, Windows 13 (+68 skipped off-Windows). AOT gate (0 IL2xxx/IL3xxx/AOT warnings, ILC ran) PASS for all 9 test suites, 8 other examples (ActionsTodo, Board, Canvas, CustomElementList, Lists, Motion, StyleGallery, Text) and DevLoopApp release + devtools-on.
- Packages (`./gx package`, fresh in the freeze): Counter, Showcase, KitGallery, Workbench: publish logs report 0 IL/AOT warnings with "Generating native code"; bundle gate PASS incl. system libs only, no rpath, no JIT symbols, codesign on the executable and `codesign --verify --strict --deep` on the .app.
- Smokes (self-test, private pasteboard, general pasteboard changeCount unchanged, F-decoded captures + probes, native-input + native-lifecycle evidence): Counter 7/7, Showcase 36/36, KitGallery 22/22, Workbench 40/40, each on metal and on wgpu; Showcase default lane 36/36; ActionsTodo 18/18, CustomElementList 9/9, Lists 19/19, Motion 11/11 (F's own AOT publishes).
- Runtime images (Showcase): 1102 loaded, all system, AGX driver loaded. Idle: Counter 0.10 %, Showcase 0.00 % of one core over 10 s.
- F scenes 114/114, F probes 26/26 (incl. DX12 ×4 and text ×3), Linux evidence 79/79 (L's run-20261206-013204-all), dx-reflection, dx-docs-consistency, suppressions, dx10 (release build has 0 DevTools names; positive control sees 3), dx-xmldoc (0 CS1591 in all 9 src projects) PASS.
- Mac DevTools self-test (E's script, run by F): 9/9 (results/dx/devtools-selftest-20261206T053442Z); F looked at devtools-selected.png: every "row N xxx" label on one line, no wrap (F-mac-text-wraps-in-flex-rows fix holds); B's Core regression test `layout-reuse/content-sized text in flex rows keeps one line…` PASS JIT + AOT.
- DX12 bench (F's script): 100k rows, 600 frames per renderer, exit 0. GPU p50/p95 from the trace: metal 0.662/1.314 ms, wgpu 0.75/1.352 ms; app-reported CPU frame p50/p95: metal 3.4184/6.2726 ms, wgpu 3.4012/6.1432 ms; layout nodes ≤ 323, ≤ 9 visible rows.
Not covered by the snapshot: Windows (no VM results), Linux re-run (L's 01:32 run is the evidence, not re-executed in the freeze), Wayland, IME on Linux.

## Open issues filed by F
Status at 06:40, after the final snapshot:
- coord/issues/F-codesign-bundle.md: FIXED (E). All four packaged apps pass `codesign -v` on the executable in both checkpoints; from 05:47 the bundle gate also runs `codesign --verify --strict --deep` on the .app (negative control: a copy with a modified Info.plist FAILs both checks, tests/Gpx.Verification/results/20261206-054749-codesign-negative).
- coord/issues/F-dx-evidence.md: OPEN, partly answered (H's raw runs under results/dx/run-*, bootstrap-*). DX2.b and DX8 have no evidence (DX8 needs G's Windows lane).
- coord/issues/F-dx-findings.md: items 1–5 resolved; one optional wording fix left for A (docs/RENDERING.md:110 still calls GPU producers "phase 2").
- coord/issues/F-linux-evidence.md: SATISFIED for X11 (L's run-20261206-013204-all, 79/79 F checks PASS). Wayland and IME not run.
- coord/issues/F-mac-text-wraps-in-flex-rows.md: CLOSED. Fixed by B (Text.Prepaint slack + Core regression test); in the final snapshot the test passes JIT + AOT and the Mac DevTools capture shows no wrapped rows.
- coord/issues/F-selftest-evidence.md: verified (native-input and native-lifecycle checks PASS on every packaged app); counters are app-reported.
- coord/issues/F-wgpu-aot-tests.md: CLOSED (Wgpu.Tests 78/78 JIT and AOT).
- coord/issues/F-windows-evidence.md: OPEN. No VM results; Windows is NOT VERIFIED.
- coord/issues/F-workbench-dark-theme.md: CLOSED.

## F-authored headless probes
`verify.sh probes`: 13/13 PASS (tests/Gpx.Verification/results/20261205-233252): flex column justify-between/gap/margins/absolute insets/grow clamped by max-h at hand-computed
bounds; no frames over 60 s of virtual idle; model Notify → exactly one frame re-rendering the reading view; GC does not release a live
entity, Release → Upgrade null + EntityReleasedException; uniform_list of 10,000 rows builds 17; click hit-test inside/outside; tab order
wraps; multi-stroke cmd-k cmd-t. Headless platform only.

## Mistakes in F's own harness (found and fixed)
- `loadedlibs` launched the packaged app without self-test mode and held the shared lock 11 min (reported by A,
  coord/issues/A-F-verify-holds-heavy-lock.md). Fixed: GPX_SELFTEST=1 + a 30 s alarm. The process was killed.
- `echo | grep -q` under `pipefail` reported "no AGX driver" although AGXMetalG17X was loaded (SIGPIPE). Fixed with here-strings;
  the two `gpu-driver FAIL` lines in tests/Gpx.Verification/results/20261205-233638-gate1/summary.txt are this bug, not a product fault.
- `tests` stopped at the first suite without a summary line (`grep` exit under `set -e`). Fixed.
- `probe/dx12/bounded-primitives-100k` failed from 01:04 to 01:18. That was F's probe, not the DataGrid: it clicked the grid's center, and
  since K's 01:03 change rows span the full grid width (`MinW(Length.Full)`), so the center hit empty row space and set no cursor.
  The probe now clicks inside the first column and passes (tests/Gpx.Verification/results/20261206-011834, 23 PASS / 0 FAIL). No issue was filed.
  Remaining observation, not filed as a bug: cmd-down with no cursor moves to row 0 and scrolls to the top.

- `input-through-appkit` / `ime-through-appkit` (02:20 rehearsal) required key and text counters from every app, so Counter, Lists, CustomElementList and Motion "failed" though their
  self-tests type nothing. Replaced by `evidence/native-input`, which derives the required AppKit handlers from each app's step names (click/drag → mouseDown,
  keys/typing → keyDown, typed text/IME → insertText or setMarkedText, wheel → scrollWheel; Showcase needs all; no named kind → at least one handler).
- `linux-evidence` re-judged L's superseded runs (failures since fixed by L); the snapshot now checks only L's final run (run-20261206-013204-all), all runs remain checkable.

- F's headless text probe (probe/text/headless-flex-rows-same-under-overflow-pressure) did not catch the 03:00 Mac text-wrap defect: headless glyph advances land on the
  pixel grid, so the rounding that caused it never happens there. B's regression test uses a 13.3 px font at scale 1 and 2. Lesson: headless text checks need a
  non-grid font size. Added 03:04: probe/text/layout-reuse-keeps-lines-13.3px-scale{1,2} (first frame vs reused-layout frame) PASS on the fixed tree; F cannot
  show it fails without the fix (reverting B's code is not F's to do), so it is a control, not a proven detector. B's own test is shown to fail without the fix (B).

- `dx-xmldoc` (04:36 checkpoint) reported 0 missing docs after an up-to-date build that never ran the compiler, which is a false PASS. Fixed: `--no-incremental`,
  normal verbosity, and a FAIL when the log shows no compiler run. The 04:37 re-run with the compiler confirmed 0 (csc command line has /doc and no CS1591 in /nowarn).

## Residual risks (running list)
- The Metal device is the machine's only GPU (Apple M5 Pro); no discrete/other-vendor GPU or Intel Mac was tested.
- Metal shaders: the embedded metallib falls back to runtime source compilation if it fails to load (native/src/gpx_metal.m:38). That is Metal's
  shader compiler, not a .NET JIT; F checks the device name string for the fallback suffix in each run.

## Host runs on shared desktops: exact allowlists

Every test executable built on the shared runner (tests/Gpx.TestKit) accepts `--only <file>`: a list of exact test ids, one per line
(blank lines and `#` comments ignored). The runner then runs exactly those ids and fails closed — exit code 2 and nothing run — when an
id is not registered, is registered more than once, is listed twice, when the list is empty, or when `--only` is combined with
`--filter`. A group prefix such as `wm/` is not an id. Self-tests: `Gpx.Testing.Tests` group `testkit/--only allowlist…`.

On a shared Linux or Windows desktop (a user's XWayland session, a VM console, session 0) every run and every rerun uses an allowlist
resolved from `--list` output beforehand and saved with its sha256 next to the results. Substring `--filter` is for local development
only. Tests that were not run there (other apps' screenshots, real input, the real clipboard, screen readers, IME, manual checks) are
reported as unverified.

`--list` writes the ids as UTF-8 whatever the console code page is (ids contain characters such as "→"), so an allowlist built from it
matches on Windows too. Its output also has header lines (`env: …`, `renderer override …`, a group line such as `open-with-system: …`
only when it is a registered id) and a closing `== <suite>: …` line: keep only lines that are registered ids; `--only` rejects anything else.
