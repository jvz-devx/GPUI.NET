# Gpx DX report (new-user run, agent H)

> Historical record from December 6, 2026. Not maintained; the raw results were not included in the repository.

Agent H, Opus 5.5 (`claude-opus-5-5`). Machine: Mac17,8, Apple M5 Pro (18 CPU, 48 GiB), macOS 26.5.2, **shared**: 10+ other agents
built and tested on it at the same time (load average 3.7–11 during my runs; see Interference).
**Current state: round 3, 2026-12-06 02:05 CET** (round 1 was 00:45; what changed is listed per row). Raw data: `results/dx/`, machine-local
(`summary.json` has round 1 at the top level, then `round2` and `round3`; `protocol.md`; `run-*/` per trial). Tools: `results/dx/tools/*.sh`.

## How I tested
- A fresh copy each time via the documented `./gx export <dir>` (DEV-LOOP.md) into `.dx-trial/<stamp>/`, then only documented commands
  in a clean shell: `env -i HOME=$HOME PATH=/usr/bin:/bin:/usr/sbin:/sbin TERM=xterm-256color LANG=en_US.UTF-8 bash --noprofile --norc`,
  plus `GPX_AGENT=H`. Apps I launched also got `GPX_NO_ACTIVATE=1 GPX_BACKGROUND=0` (window on screen, app not activated, focus
  unchanged), `GPX_TRACE_STARTUP=1` (timing endpoint) and a private `GPX_PASTEBOARD_NAME`.
- Every heavy step took the main project's lock (`scripts/locked.sh`), one step at a time after the lead's 00:30 request. Lock wait is
  excluded from all timings.
- My apps were written from README, QUICKSTART, API-GUIDE and the examples they point to: `examples/Hello` (QUICKSTART §3 verbatim, plus
  one stderr log line in Render as the timing endpoint) and `.dx-trial/_src/` (Ladder2 multi-window, Ladder3 custom Element, LadderTests,
  MistakeCompile). I read framework source only to diagnose problems, never to make my apps compile.

| Trial (`.dx-trial/…`) | Purpose | Outcome |
|---|---|---|
| 20261205T225232Z | round 1, documented bootstrap | FAIL: wgpu-native not fetched |
| 20261205T225401Z | round 1 with `GpxWgpu=false` (labelled deviation): dev loop, tests | data used for round 1 |
| 20261205T233355Z | round 1b, documented bootstrap after the first fix; ladders, mistakes | bootstrap FAIL (wgpu never presented in a covered window); ladders OK |
| 20261206T001108Z | round 2 attempt | **invalid**: the export caught `Gpx.Renderer.Wgpu` mid-edit (CS1739); stopped |
| 20261206T002129Z | **round 2**, no deviations | bootstrap PASS (wgpu); most rows below |
| 20261206T005314Z | **round 3** after A's 01:52 fixes: bootstrap, native watch, XML docs, `./gx test` | bootstrap PASS (17.79 s, wgpu); `./gx test` all green |

## Verdicts (PARITY-PLAN DX1–DX8), rounds 2–3
| Row | Verdict | Evidence |
|---|---|---|
| DX1 idiomatic API, one path | **PASS** (with friction) | I wrote a two-window shared-state app and a custom `Element<,>` from API-GUIDE alone; both ran in the real app (round 1 and round 2). No XAML or designer files. Overlap: three ways to make a button (`Gpx.Components.Button`, `Gpx.Kit`, `Div().Id().OnClick()`). F owns the reflection check. |
| DX2 XML docs + diagnostics that state the fix | **FAIL** (narrowed to Gpx.Renderer.Wgpu XML docs + the repo-wide suppression) | All 5 runtime mistakes I tried now throw a typed exception that states the fix; the wrong-thread check was added by B after round 1 (table below). XML docs: `Gpx`, `Gpx.Platform.Headless`, `Gpx.Components` and `Gpx.Kit` build with CS1591 enabled (F: 0 missing). `Gpx.Platform.Mac` passes since A's 01:52 change: I checked it in the round-3 fresh copy (`GenerateDocumentationFile=true`, `NoWarn=`, 0 warnings). `Gpx.Renderer.Wgpu` fails: **737** CS1591 in the same check, and QUICKSTART's Hello calls `Renderers.Register(new WgpuRendererFactory())` on its first line (`H-W-wgpu-xmldoc.md`). Windows/Linux have gaps too, per F (89/67). Directory.Build.props:20 still suppresses CS1591 for every project that doesn't opt back in. |
| DX3 examples ladder | **PASS** | In the round-2 fresh copy: ActionsTodo self-test 18/18, CustomElementList 9/9, Showcase 36/36, CounterTests 7/7. My own ladder (Hello → Ladder2 → Ladder3) built and ran; LadderTests 11/11. |
| DX4 bootstrap from a clean checkout | **PASS** (rounds 2 and 3) | Documented `./gx bootstrap --exit-after-first-frame`, no env deviations: **17.37 s** (round 2) and **17.79 s** (round 3) from clean shell to first frame (wgpu). SDK SHA-512 and wgpu-native SHA-256 both verified and recorded. Two rounds of fixes were needed (E/D/W/A, 00:22–01:38). |
| DX5 one-command dev/test/package/smoke + doctor | **PASS** for doctor, test, publish (round 3); package/smoke not run by me | `./gx test` in the round-3 fresh copy (01:57, export 01:53): **overall PASS**, 9 suites, 699 passed, 0 failed (Core 195, DevTools 11, Input 84, Kit 51, Linux 18, Render 109, Style 149, Wgpu 73, Windows 9; Linux/Windows skip their OS-only tests), 33.5 s. In round 2 it had failed (Render 99/100, Wgpu 61/65, both owners' work in progress at 01:34). `./gx doctor` (round 2): every row OK, including wgpu-native and a renderer probe (renderer=wgpu). `./gx publish Hello` (round 2): 8,574,808-byte single executable, 0 IL/AOT warnings, launches and presents on wgpu. |
| DX6 fast dev loop, honest fallback | **PASS** (round 2, 01:52) | Render-body edits apply in **0.58 s cold, 0.19–0.53 s warm** (wgpu). A rude edit (field type change) makes `dotnet watch` restart the app by itself: **2.74 s** from save to new frame. The manual restart fallback (`./gx run`) takes **~2.4 s warm, 6.5 s cold**. Field edits apply in place with default values (`Hello H5 0`), setup edits apply but stay invisible, native/ edits are not applied. QUICKSTART §3 (D, 01:12) and DEV-LOOP.md (E, 01:50) now both say exactly this, including how to restart (Ctrl+R). Remaining gap: native/ edits still need a manual restart. Since A's 01:52 `<Watch>`, `dotnet watch` notices them ("No managed code changes to apply") but does not rebuild or restart (round 3, 120 s). The docs tell you to restart yourself. No AOT hot reload is claimed anywhere. |
| DX7 testability API | **PASS** | QUICKSTART §4 + CounterTests pattern: headless two-window test (click in window A, assert window B's event + new frame) and custom-element hover test pass. QUICKSTART §4 now shows `Probe.Wrap`. |
| DX8 other platforms | **NOT VERIFIED** | Not my lane (G/L). |

## Timings (this Mac, shared; seconds)
| Measurement | Endpoints | Round 1 (Metal) | Rounds 2–3 (wgpu where it applies) | Load avg 1 min |
|---|---|---|---|---|
| Time to first window, fresh copy | clean-shell start → `GPX_FIRST_PRESENT` (CLOCK_UPTIME_RAW) | 17.45 (needed `GpxWgpu=false`) | **17.37** (download 1.84, SHA-512 0.36, extract 1.42, wgpu fetch 0.99, restore+build 9.71, launch→frame 1.85); round 3: **17.79** (1.87 / 0.35 / 1.40 / 1.30 / 9.67 / 1.75) | 7.7–8.5 / 5.5–5.6 / 6.7–6.8 |
| No-op `./gx build` (whole solution) | wall clock, clean shell → exit | 1.64 (1.61 / 1.64 / 1.66) | not repeated | ~7.1 |
| No-op build of one app | same | 1.09 (1.08 / 1.09 / 1.16) | 1.08 | ~7 |
| `./gx dev Hello` start → first frame (already built) | uptime ns | 3.94 | 4.06 | 4–7 |
| Hot reload, Render-body edit, **cold** | file write → Render ran with the new text | 0.53 | **0.58** | 5.1–7.8 |
| Hot reload, Render-body edits, **warm** | same | 0.19 / 0.22 / 0.24 / 0.25 | **0.19 / 0.22 / 0.22 / 0.48** | 3.7–7.5 |
| Rude edit under `./gx dev` → automatic restart | file write → `GPX_FIRST_PRESENT` of the restarted app | not measured | **2.74** | 6.6 |
| Restart fallback, UI edit, warm (`./gx run`) | file write → `GPX_FIRST_PRESENT` of the relaunched app | 1.83 / 2.04 / 2.32 | **2.12 / 2.38 / 3.44** | 4.5–10.9 |
| Restart fallback, entity field edit | same | 1.83 | 1.87 | |
| Restart fallback, native shim edit (comment) | same | 2.13 | 2.09 | |
| Restart fallback, **cold** (after `./gx clean`) | same | 5.47 | **6.52** | ~5–9 |
| `./gx publish Hello` (Native AOT, incremental) | wall | — | 7.30 | ~5.9 |
| `./gx test` in a fresh copy | wall | 22.3 (FAIL) | 32.5 (FAIL); round 3: **33.5 (PASS)** | 5.9–10.2 / 4.0–5.0 |

Interference: the busiest processes in every run were WindowServer and the T3 Code helper processes and, during builds, my own
`dotnet`/`VBCSCompiler`/`MSBuild`. The lock kept other agents' builds out of my steps, but not their light work. Steps ran at nice 0.
Inside a trial copy, `./gx`'s own lock adds nice 10, which is what a newcomer gets.
"Visible" for hot reload means the app's Render ran with the new value. Gpx draws that frame in the same `Window.Draw`. I had no
screen-recording permission, so no pixels were captured from the screen. The restart endpoint is the real first-present line.
Discarded data: round 1's first restart attempt ran with a leftover `dotnet watch` (my driver's bug; kept in batch1/devloop-contaminated/).

## What the edits did vs what the docs say (`./gx dev Hello`, JIT Debug; same in both rounds)
| Edit | QUICKSTART §3 (now) | DEV-LOOP.md (E, 01:50) | Happened |
|---|---|---|---|
| text/color literal in Render | applied | applied | applied, 0.19–0.58 s ✔ |
| add `int _extra = 7;` and show it | applied, existing views keep the default | same | applied in place, label `0`, no restart ✔ |
| a line in the `Application.Run` setup lambda | applied, no effect until restart | same | applied, nothing visible ✔ |
| comment in `native/src/gpx_debug.m` | not watched, restart yourself | same | round 2: no reaction in 45 s ✔. Round 3, with A's `<Watch>`: "File updated … No managed code changes to apply", no restart in 120 s; you still restart yourself ✔ |
| change a field's type (`int` → `long`) | — | rude edit → automatic rebuild + restart | "Restart is needed", app restarted by itself, new frame 2.74 s after save, initializer ran ✔ |
| any edit under Native AOT | — | never hot reloaded | consistent ✔ |

## Deliberate mistakes: messages a newcomer gets (verbatim, round 2)
| Mistake | Result | States the fix? |
|---|---|---|
| `Ui.Div().OnClick(..)` without `.Id` | InvalidOperationException: ".OnClick keeps state between frames, so the element needs an id. Add .Id("some-name") to it (unique among its siblings), or for scrolling pass your own handle with .TrackScroll(handle) and for focus .TrackFocus(handle)." | yes |
| `e.Update` inside `e.Update` | EntityAlreadyBorrowedException: "cannot update Tally#1 while it is already being updated (re-entrant Update). Fix: use the state and Context<T> passed to the outer Update callback, or schedule the nested change with cx.Defer(...)." | yes |
| `Read`/`Update` after `Release` | EntityReleasedException: "Tally#1 was released (Release was called, or its owner entity/window was released, or the app quit). Fix: keep a WeakEntity and check Upgrade() != null before using it, or keep the owner alive." | yes |
| `WindowHandle.Read` after the window closed | the same EntityReleasedException (BarsView#1) | yes |
| `Update` from `Task.Run` (wrong thread) | round 1: **silent**. Round 2: InvalidOperationException "Update of Tally was called from thread 4, not the main (UI) thread. Fix: run only pure work off the main thread (cx.Background.Run(...)) and apply its result on the main thread, e.g. await it inside cx.Spawn(async (weak, cx) => ...), whose continuations run on the main thread." | yes (round 2) |
| `KeyContext` without `TrackFocus` (root view, nothing focused) | the binding still fired (dispatch from the root, as in GPUI); `TrackFocus` XML docs now explain when bindings fire | n/a |
| `cx.New(c => new V())` without a type argument | CS0411, the compiler's own message; API-GUIDE pitfall 3 | yes (compiler + docs) |
| `Render(..) => "just text"` | CS0029 "Cannot implicitly convert type 'string' to 'Gpx.IIntoElement'"; API-GUIDE pitfall 8 now explains it | via docs only (no analyzer) |

## Friction and issues (owner, file, state at 02:05)
1. **DX4 bootstrap**: `coord/issues/H-E-bootstrap-wgpu.md` (D default + E fetch, fixed and re-verified) and `H-W-wgpu-no-first-frame.md`
   (wgpu gets no drawable for a covered window: W's deferred present plus A/E's `GPX_BACKGROUND=0` launch mode; fixed and re-verified in round 2).
2. **Hot-reload docs**: `H-E-devloop-hot-reload-docs.md`. QUICKSTART fixed by D (01:12) and DEV-LOOP.md by E (01:50); both re-verified, including the rude-edit restart. **Open, optional (E):** native/ edits. The `<Watch>` A added at 01:52 makes `dotnet watch` notice them, but it doesn't restart (round 3). A confirmed this at 01:59 and moved the real fix to `./gx dev` (scripts/gx/dev.sh, E). The docs are honest about it.
3. **Gpx.Wgpu.Tests in a fresh copy**: `H-W-wgpu-tests-fresh-copy.md`. Closed: builds in round 2, 73/73 pass in round 3.
4. **DX2**: `H-B-dx2-diagnostics.md`. Wrong-thread check (B), core XML docs (B/C) and Gpx.Platform.Mac XML docs (A, checked in round 3) are done. **Open:** `H-W-wgpu-xmldoc.md`
   (W2: 737 missing in Gpx.Renderer.Wgpu; lead: the repo-wide CS1591 suppression). Windows/Linux gaps: F's numbers.
5. **QUICKSTART friction**: `H-D-quickstart-friction.md`. All 4 items done by D and checked by me in the round-2 export (Probe.Wrap shown,
   github.com listed, §3 edit list, pitfall 8).
6. Minor, not filed: bootstrap/`./gx run` print bash "Terminated: 15" job notices when they close the app (looks like an error to a
   newcomer, E). `./gx export` copies `coord/` (internal agent notes) into a user's checkout. A fresh export can catch another agent
   mid-edit (round-2 attempt 1). That is a property of tonight's live shared tree, not of the product.

## Docs claim vs observed (round 2)
- "No environment variables are needed unless a step says so" (QUICKSTART): **true** in round 2. The documented commands worked in an `env -i` shell.
- "Nothing global; SDK and caches inside the checkout": true for `./gx` commands. My own driver once broke this by calling the trial's `dotnet` directly,
  without env.sh: three empty `~/.dotnet/11.0.100.*` sentinel files, removed, disclosed in results/dx/self-caused-side-effects.md.
- "SHA-512 checked" (SDK) / "SHA-256 checked" (wgpu-native): verified in the transcripts, recorded in bootstrap.json and shown by doctor.
- QUICKSTART §3 and DEV-LOOP.md hot-reload lists: both match observed behaviour (DEV-LOOP.md since E's 01:50 change).
- QUICKSTART §5 "single arm64 Mach-O, no .NET runtime/JIT inside": publish reported 1 executable + 0 IL/AOT warnings and the exe ran on wgpu.
  I did not re-run F's no-JIT check.
- AOT hot reload: never claimed. OK.

## Limitations of this run
- Single samples or n=3–4 on a busy shared Mac. These are not benchmarks; E's BENCHMARKS.md has the controlled numbers.
- wgpu was measured only in visible-but-not-activated windows (`GPX_BACKGROUND=0`). A fully covered window does not present on wgpu, by design.
- Package, smoke and the DMG were not run by me. DX8 was not run.
- Round 3 re-ran only what A's fixes and the open DX5 needed (bootstrap, Hello, native watch, XML docs, `./gx test`). The ladder, mistakes, dev-loop timings, publish and self-tests are from round 2 (export 01:21).
