# Dev loop, tests and packaging

## Before a pull request (Linux, macOS, Windows)

From the checkout root with the pinned SDK:

```sh
dotnet build scripts/gx/managed.slnx -c Release --no-incremental -warnaserror -p:GpxMacNative=false
packaging/api-check.sh --build
dotnet run --file scripts/gx.cs -- pr-check
dotnet run --file scripts/gx.cs -- test --group portable
python3 scripts/qa/doc-links.py
```

The managed build compiles every library, including the Mac C# projects, without the native shim. `api-check.sh --build`
compares the ten public assemblies with `api/*.txt` and should report that all ten matched.

`pr-check` rebuilds the managed libraries in Release with `-warnaserror` and the AOT and trim analyzers enabled. It compares ten public assemblies against `api/*.txt`, then builds and runs the required suites for the host and checks their exact case IDs. On Linux the required suites cover Linux, Windows and wgpu code without a display. The command does not update baselines or build native shims. Read `artifacts/pr-check/report.txt` for API differences (`GPX_ARTIFACTS_PATH` overrides `artifacts`). Packaging separately checks the assemblies in the finished NuGet packages.

Test builds also fail on warnings. GitHub Actions runs `pr-check` and the portable suites on Ubuntu for pull requests and uploads the check logs and test JSON as `headless-checks`. The [CI workflow](PACKAGING.md#ci-and-release-workflow) also builds and tests on macOS and Windows.

These checks run without a display. They do not cover native desktop behavior, assistive technology or GPU hardware; see [Platforms](PLATFORMS.md) for desktop testing.

## Tests and pr-check

The test projects are console executables with their own runner. `dotnet test` does not discover or execute their assertions. A successful `dotnet test` is not a passing suite.

From the checkout root with the pinned SDK:

```sh
dotnet run --file scripts/gx.cs -- test --group portable --list-suites
dotnet run --file scripts/gx.cs -- test --group portable
dotnet run --file scripts/gx.cs -- test --suite CounterTests --list
```

Portable tests need the pinned SDK and NuGet packages, but no GPU, display server, session bus or Mac shim. On macOS use `./gx test --group portable`; on Windows use `gx.cmd test --group portable`; on Linux use the command above. The direct driver also requires 30 GiB of free space by default.

`portable` runs Core, Input, Kit, Testing, Testing.Validation, CounterTests and the managed Style and DevTools suites. `desktop` runs the full Style and DevTools suites, renderer suites and the host's desktop backend. Use a configured desktop with the platform libraries and pinned wgpu-native. On macOS, desktop builds also need Xcode with the Metal Toolchain. With no group or suite, `test` runs both groups, so the managed Style and DevTools checks run twice.

`--group soak` runs the reliability suite on the host RID. `QA_SCALE` controls its cycle counts. Preview a host without building or running tests with `test --list-suites --group desktop --host windows` or `--host macos`.

The driver writes a build log, runner log and JSON results per suite plus `summary.json` in `results/tests/<stamp>/`. For `gx.cs` and Windows `gx.cmd test`, `--results DIR` selects an empty evidence directory. `GPX_ARTIFACTS_PATH` redirects MSBuild output.

On Linux, `pr-check` runs the full Linux, Windows, Style and wgpu test suites without a display or accessible system or
session bus and with wgpu-native disabled. The `scripts/gx/pr-*.only` files list the tests expected to pass in that environment. A required test that
skips or disappears fails the gate, as does a newly passing test missing from its list. Review any change to the expected IDs
against the suite JSON in `artifacts/pr-check/tests/`. On a Linux host with `power-profiles-daemon`, run
`dotnet run --file scripts/gx.cs -- test --suite Gpx.Linux.Tests --filter 'real system bus'` for the live system bus check.

`pr-check` also checks the suite catalog, builds the negative-compile cases, and checks relative documentation links.
It needs Python 3 for `scripts/qa/doc-links.py`. Negative-compile cases use the `.cs.txt` suffix in
`tests/Gpx.Core.Tests/NegativeCompile/` so normal builds leave them alone. Run
`dotnet run --file scripts/gx.cs -- negative-compile` to build each case independently and check for CS0619 and the
callback guidance. Each build log is under `artifacts/pr-check/negative-compile/`.

### Adding a suite or example

Put a new suite under `tests/<name>/<name>.csproj` and add it to `Suite.Catalog` in `scripts/gx.cs`. Choose `portable`,
`desktop`, or `soak` and restrict it to a host only if it cannot build or run elsewhere. Add non-soak suites to
`Gpx.slnx` and to `scripts/gx/linux.slnf` if they belong in the Linux solution filter. Leave soak suites out of both.
`gx catalog-check` and `scripts/gx/catalog-check.sh` use the same catalog to catch uncataloged projects under `tests/`
and `examples/*Tests*/`. For CI on Linux, put a required suite in the portable group or give it an exact-ID contract if
it has expected skips. Examples under `examples/` are built automatically by `scripts/gx/examples-check.sh`.

On macOS, `scripts/dev.sh test CounterTests --results counter.json` writes the runner's JSON file and returns its exit code. All arguments after the suite name belong to that runner, so `scripts/dev.sh test Gpx.Testing.Validation --real-window --list` lists the real-window checks without opening a window. `./gx test` uses the same catalog. In the shell wrappers, use `--results-dir DIR` for aggregate evidence; `--results FILE` goes to each selected runner. Choose one suite to keep that file from being overwritten by the next. `GPX_MAXCPU` limits build workers (default 4). `GPX_TEST_TIMEOUT` limits each suite's run in seconds (default 600), not its build.

A `--filter` may match tests in just one suite. The summary marks the other suites `no_matches`. The command fails if the filter matches nothing across all selected suites (including with `--list`), or if any build or test fails.

When `./gx test` writes `summary.json`, its top-level `status` and `ok` describe the whole run:

| Exit code | `status` | `ok` | Meaning |
| --- | --- | --- | --- |
| `0` | `pass` | `true` | At least one test passed and no suite failed. |
| `0` | `listed` | `true` | `--list` succeeded; no tests ran. |
| `1` | `fail` | `false` | A build or runner failed, a suite timed out, or nothing matched. |
| `2` | `fail` | `false` | A runner rejected its arguments, such as an unresolved `--only` list. The affected suite has status `invalid`. |
| `4` | `skipped` | `false` | Every selected test skipped; none passed or failed. |

Argument parsing errors exit `2` before a summary is written. An existing, non-empty `--results` directory is rejected with
exit `1` before the run starts. These are wrapper exit codes, not the codes of the individual test executables.

When run directly, the repository's test executables use exit `3` for an empty selection and exit `4` when every selected test skips.

For the macOS app isolation check, run `./gx publish Workbench` and inspect the published binary with `strings -a artifacts/gx/publish/Workbench/Workbench | grep -c Gpx.Testing`. Expect zero matches.


## Linux commands

The default minimum is 30 GiB free. Set `GPX_MIN_FREE_GIB=10` for small CI VMs, as the headless workflow does.

Run these from the checkout root with the SDK pinned in `global.json` on `PATH`. No `.tools` bootstrap, display or wgpu download is needed. The `./gx` shell wrapper is macOS-only; on Linux, call `dotnet` directly.

| Command | What it does |
|---|---|
| `dotnet run --file scripts/gx.cs -- doctor` | Report the SDK and environment |
| `dotnet build scripts/gx/linux.slnf` | Build the Linux solution filter (Debug, JIT) |
| `dotnet run --file scripts/gx.cs -- pr-check` | Check managed API baselines, build and run the required test suites, and check their exact case IDs |
| `dotnet run --file scripts/gx.cs -- test --group portable --list-suites` | List the headless suites available on Linux |
| `dotnet run --file scripts/gx.cs -- test --group portable` | Run all portable suites |
| `dotnet run --file scripts/gx.cs -- test --suite CounterTests --list` | List cases in the CounterTests suite |
| `dotnet run --project examples/CounterTests` | Build and run the in-repository headless counter tests |

For Linux desktop launch commands, see [Run on Linux x64](../README.md#run-on-linux-x64).

## Windows commands

From the repository root in an x64 Windows checkout, run:

```powershell
.\gx.cmd bootstrap
.\gx.cmd doctor
.\gx.cmd build
.\gx.cmd test
```

`gx.cmd` starts PowerShell with `-ExecutionPolicy Bypass` for that process only. You can also run `.\gx.ps1` directly when the active policy permits local scripts. Both run the file-based .NET app in `scripts/gx.cs`.

The checkout volume needs 30 GiB free by default. On a smaller test VM, set `$env:GPX_MIN_FREE_GIB = '10'` before running the commands. The minimum is 10 GiB. Smaller values and non-integers produce an error.

`bootstrap` looks for the exact SDK in `global.json`, first under `.tools` and then on PATH. If both are missing, it downloads the Microsoft win-x64 SDK ZIP, verifies its SHA-512 and extracts it under `.tools`. It also fetches the repository's pinned wgpu-native Windows release, verifies its SHA-256, restores KitGalleryWin and builds it. This command ends after the build. Use `bootstrap --no-wgpu` to skip fetching the renderer. The launcher keeps NuGet and CLI caches under `.cache`. With the pinned SDK on PATH and the renderer already staged, you can start at `doctor`. Offline builds and tests also need their NuGet packages in the cache or a local feed, and `-p:DisableTransitiveFrameworkReferenceDownloads=true` so restore does not try to download framework reference packs.

`doctor` reports the SDK, checkout disk space, renderer request, wgpu DLL and Windows SDK x64 import libraries. The MSVC line shows whether a Visual Studio developer shell is selected. A successful Native AOT publish on Windows checks that the compiler, linker and SDK work together.

`build` builds the portable and Windows desktop test projects, WorkbenchWin and KitGalleryWin for the host RID. The Render suite uses AppKit and runs on macOS. Add `--no-incremental` for a rebuild.

`test` runs the portable and desktop groups. `test --list-suites` lists their suites. Use `--group portable` for headless checks or `--group soak` for the reliability suite. The driver builds each suite and writes one JSON file per suite and a summary under `results/tests/<stamp>/`. It exits nonzero on a build error, crash, timeout or failing assertion. Use an empty results directory to keep the reports for a particular run:

```powershell
.\gx.cmd test --suite Gpx.Core.Tests --list --results results\core-list
.\gx.cmd test --suite Gpx.Core.Tests --only path\to\allowlist.txt --results results\core-run
```

The list file contains the runner's exact test names and its closing summary. An allowlist contains only the chosen names, one per line. Each file applies to one suite. The runner rejects missing or duplicate names. A full desktop suite can open windows and exercise input. Use an approved exact allowlist on a shared desktop.

### Run KitGallery on Windows

Start the GUI with the same SDK used by bootstrap. If bootstrap installed the SDK under `.tools`, use that executable:

```powershell
$dotnet = '.\.tools\dotnet-sdk-11.0.100\dotnet.exe'
& $dotnet run --project examples/KitGalleryWin
& $dotnet watch --project examples/KitGalleryWin
```

The Windows gallery uses wgpu with DX12 when available. `GPX_RENDERER=software` selects the Windows software renderer. The self-test clicks the gallery through Win32 window messages, types into the palette, walks the window's UI Automation tree and writes renderer readbacks to its output directory. Set `GPX_PASTEBOARD_NAME` for the process-private clipboard check. KitGalleryLinux selects its Wayland or X11 window driver through `GPX_LINUX_BACKEND` (`auto`, `wayland` or `x11`). Its self-test sends synthetic input to the window's Gpx callback and checks the Gpx accessibility tree. It skips clipboard copy on the desktop.

Both launchers support `--list`, `--only FILE`, `--out DIR` and `--results FILE`. Each registers one gallery scenario because its steps share the same running window. The scenario ids are `KitGalleryWin/self-test` and `KitGalleryLinux/self-test`. The detailed checks, actual renderer, skipped checks and PNG names appear in `DIR/selftest.json`.

On macOS, `dotnet run --file scripts/gx.cs -- <command>` runs the same driver; it builds the Mac KitGallery during bootstrap and the full solution during build.

## From a clean checkout on macOS arm64

`./gx` builds, signs and packages the macOS app and DMG. For performance checks see the [HeadlessBench README](../bench/Gpx.HeadlessBench/README.md).

```sh
./gx bootstrap          # pinned .NET SDK -> .tools/, restore, build examples/Counter, open its window
./gx doctor             # what is installed and which renderer actually runs
./gx dev Counter        # hot-reload loop
```

`./gx bootstrap` downloads the official Microsoft build of .NET SDK 11.0.100 for osx-arm64 from the URL in
[`scripts/sdk-pin.env`](../scripts/sdk-pin.env), checks its SHA-512 against the pinned value (the value Microsoft publishes in
`release-metadata/11.0/releases.json`), extracts it into `.tools/`, restores NuGet packages into `.cache/`, builds Counter and opens
its window. Everything stays inside the checkout: no global SDK, no PATH changes, no `~/.dotnet`, no Homebrew.

- Needs: macOS on Apple silicon, Xcode with the Metal Toolchain component (`xcrun metal` builds the shaders), network access to
  `builds.dotnet.microsoft.com` and `api.nuget.org`, and at least 30 GiB free (bootstrap refuses to start below that).
- `--no-run` stops after the build; `--exit-after-first-frame` opens the window, waits for the first presented frame, prints the
  time and closes it (for scripted checks). Transcript, SHA check and timings: `results/dx/bootstrap-<stamp>/`.
- A tarball you already have is used only if you say so: `GPX_SDK_TARBALL=/path/dotnet-sdk-11.0.100-osx-arm64.tar.gz ./gx bootstrap`
  (it is SHA-512-checked like a download).
- Re-running bootstrap reuses the extracted SDK if `dotnet --version` matches the pin.

To start from a copy without build output, tools or caches: `./gx export <dir>` (copies everything except `artifacts/ .tools/ .cache/
.reference/ .locks/ results/ .dx-trial/ milestones/` and `bin/ obj/`). In a copy on a machine where other work shares the lock,
add `GPX_LOCK_FILE=<main checkout>/.locks/heavy.lock`.

## macOS-only wrapper commands

| Command | What it does | Output |
|---|---|---|
| `./gx build` | build the full solution (Debug, JIT) | `artifacts/bin/<Project>/` |
| `./gx run [Example]` | build + run `examples/<Example>` under the JIT (default Workbench) | a window |
| `./gx dev [Example]` | `dotnet watch` hot-reload loop (below) | a window that updates on save |
| `./gx dev --no-hot-reload [Example]` | watch without hot reload: rebuild + restart on every change, including `native/` | a restarted window after each save |
| `./gx test` | runs portable and desktop suites; choose `--group portable` for headless tests or `--group soak` for the reliability suite | `results/tests/<stamp>/<Suite>.json`, `summary.json`; see [test exit codes](#tests-and-pr-check) |
| `./gx publish [Example]` | Native AOT, Release, osx-arm64; **fails on any IL2xxx/IL3xxx (trim/AOT) warning** or if the output is not one arm64 Mach-O executable | `artifacts/gx/publish/<Example>/<Example>`, `results/publish/*.json` |
| `./gx package [Example]` | publish + `<Example>.app` + UDZO DMG, with checks | `artifacts/gx/package/`, `results/package/*.json` |
| `./gx smoke [Example] [--renderer metal\|wgpu]` | package, then launch the .app in the background in self-test mode and check its evidence | `results/smoke/<stamp>/` |
| `./gx replay <fixture>` / `./gx record <fixture>` | replay or re-record an input fixture through its owning tests (DX11) | `results/replay/` |
| `./gx add <component...>` | copy Gpx.Kit component source into your app (K6) | files in your app |
| `./gx doctor` | environment report (SDK + SHA record, NuGet, Xcode/clang/Metal toolchain, GPU, native shim state, disk, lock, renderer probe) | `results/doctor/` |
| `./gx clean [--dry-run]` | deletes `artifacts/` and stray `bin/ obj/` only (never `results/ .tools/ .cache/`) | |

Heavy commands (build, test, publish, package, smoke, dev) run under a shared lock (`scripts/locked.sh`, one at a
time, `-m:4`), because this Mac is shared. `GPX_AGENT=<name>` labels your lock requests.

### Renderer variants (Metal baseline, wgpu)
`--wgpu on|off` on publish/package builds with or without the wgpu-native static library (MSBuild property `GpxWgpu`, name
overridable with `GPX_WGPU_MSBUILD_PROP`; output dirs `-wgpu` / `-nowgpu`). At run time `GPX_RENDERER=metal|wgpu` (and `cg`
for the CoreGraphics fallback) picks the renderer; `./gx doctor` and `./gx smoke` record what actually ran (`GPX_DIAG` line).
wgpu is the default renderer when wgpu-native is present (`native/wgpu/fetch.sh`); without it the build is Metal-only.

## macOS helper (`scripts/dev.sh`)

`scripts/dev.sh` is a smaller macOS helper that uses the `dotnet` on `PATH` instead of a bootstrapped SDK. Set
`DOTNET=/path/to/dotnet` if the pinned SDK is somewhere else. It calls only `dotnet`, Xcode's command-line tools and
`native/wgpu/fetch.sh`, installs nothing, and keeps its output in `artifacts/`, `out/` and `.tools/`. It needs Xcode with the
Metal Toolchain component (Xcode Settings > Components, or `xcodebuild -downloadComponent MetalToolchain`).

```sh
scripts/dev.sh doctor                                   # check macOS, Xcode, the Metal Toolchain, the SDK and wgpu; changes nothing
scripts/dev.sh fetch-wgpu                               # same as native/wgpu/fetch.sh osx-arm64
scripts/dev.sh build                                    # dotnet build Gpx.slnx (Debug)
scripts/dev.sh test Gpx.Core.Tests --filter layout      # one suite, tests whose names contain "layout"
scripts/dev.sh run Workbench                            # Debug, JIT
scripts/dev.sh watch Counter                            # dotnet watch with hot reload
scripts/dev.sh publish Workbench                        # Native AOT into out/Workbench/
scripts/dev.sh publish Counter --no-wgpu                # Metal-only Native AOT build
scripts/dev.sh selftest Workbench --renderer metal --background
```

`scripts/dev.sh test` sets `GPX_NO_ACTIVATE=1` so the AppKit windows that `Gpx.Render.Tests` opens do not take focus, and points
clipboard use at a private named pasteboard. Without a suite it takes the same `--group`, `--list-suites` and `--results-dir`
options as `./gx test`.

Each macOS example has a built-in self-test. It drives the app with synthesized AppKit events in its own process, checks state
and pixels, writes `selftest.json` and PNG captures, and exits 0 when every step passed. `selftest` runs it on the published app
and writes to `out/selftest/<Example>-<renderer>/`; `--background` keeps the app from activating. On a JIT build, run
`GPX_SELFTEST=1 scripts/dev.sh run Workbench` and find the output in `artifacts/selftest/Workbench/`. Set
`GPX_PASTEBOARD_NAME=<any name>` there too, or the clipboard steps are skipped. The general clipboard is never used.

Workbench key bindings: `cmd-k` command palette, `cmd-1` orders grid, `cmd-2` live surface panel, `cmd-b` toggle the sidebar,
`cmd-[` / `cmd-]` narrow or widen it, `cmd-f` focus the filter field.

## Hot reload (`./gx dev`)

`./gx dev Counter` runs `dotnet watch` on the JIT (Debug) build. What happens on save with this .NET 11 SDK:

- **Applied in place** (no restart, window state kept): changes inside method bodies: `Render` bodies (element tree, styles, text,
  colors, layout), event-handler and action-handler bodies, helper methods. Gpx's `MetadataUpdateHandler` (`src/Gpx/App/HotReload.cs`)
  re-renders every open window, so the change shows on the next frame (0.2–0.5 s after save). Each applied update prints a
  `GPX_HOT_RELOAD {...}` line on stderr that names the updated types.
- **Applied, but you won't see it until a restart**:
  - New fields on a view or entity. They are added to the live instances, but initializers do not run there, so existing views see
    the default value (`int _extra = 7;` shows 0). New instances get the initializer.
  - Code that already ran: `Main`, the `Application.Run(cx => …)` setup lambda (OpenWindow, BindKeys), constructors of existing views.
    The new code only runs at the next start.

  Gpx says so: in Debug builds the hot-reload handler compares each updated type with what it looked like before the update and
  prints one `GPX_HOT_RELOAD_HINT` line on stderr (it shows up in the `./gx dev` terminal) when an edit was applied but cannot show.
  For the three cases the lines look like this (type names illustrative):
  ```
  GPX_HOT_RELOAD_HINT CounterExample.Counter gained field(s) _extra; existing instances keep default values (field initializers and constructors do not re-run); press Ctrl+R in the dotnet watch terminal to restart
  GPX_HOT_RELOAD_HINT CounterExample.Counter: constructor or field initializer changed; existing instances were built with the old code (only new instances use it); press Ctrl+R in the dotnet watch terminal to restart
  GPX_HOT_RELOAD_HINT CounterExample.Program: Main / Application.Run setup changed; that code already ran and does not run again (windows, key bindings, startup state stay as they were); press Ctrl+R in the dotnet watch terminal to restart
  ```
  Each of these edits is applied in place (no restart) and prints exactly one line; a method-body edit prints no hint. The hints cover types in the app's assemblies loaded at
  startup (baselined only under `dotnet watch`, so normal runs pay nothing); they do not check whether instances of the type are
  alive, and they are not in Release or Native AOT builds (`src/Gpx/App/HotReload.cs` compiles them only into Debug builds of Gpx).
- **Rude edits → automatic rebuild + restart** (`DOTNET_WATCH_RESTART_ON_RUDE_EDIT=1`; app state is lost): edits hot reload rejects,
  such as changing a type's kind or modifiers (`static class` → `sealed class` restarted the app in 2.97 s), its base type or
  generic signatures. `dotnet watch` prints "Restart is needed" when this happens.
- **`native/` (Objective-C shim, Metal shaders)**: with hot reload, `dotnet watch` notices the change (A's `<Watch>` items) but only
  prints "No managed code changes to apply": no rebuild, no restart (results/dx/native-watch-20261206T010109Z/). For native work use
  `./gx dev --no-hot-reload <Example>`: classic watch mode rebuilds and restarts on every watched change, C# or native. Measured
  02:22: a comment line in native/src/gpx_app.m → app restarted and drew its first frame 1.59 s after the save
  (results/dx/native-watch-20261206T012207Z/; the build runs native/build.sh first, watch does not print its output).
- **Never hot reloaded**: Native AOT release builds (`./gx publish/package`). AOT compiles everything ahead of time, has no JIT and no
  metadata-update support; to see a change in the .app you republish.

If `dotnet watch` fails with "is of an invalid length for use with domain sockets", your `TMPDIR` path is too long for a Unix
socket. Use the default macOS temporary folder.

To restart by hand: press Ctrl+R in the `./gx dev` terminal (`dotnet watch` prints "Press Ctrl+R to restart"). When it is not running in an
interactive terminal, quit it and run `./gx dev` again.

`./gx dev` holds the shared lock while it runs
(it rebuilds on every save); quit it with Ctrl-C.

## Packaging details

`./gx package Workbench` produces `artifacts/gx/package/Workbench.app`:

- `Contents/MacOS/Workbench`: the single Native AOT executable (no .dll, no `libcoreclr`/`libclrjit`, no bundled dylib; the native shim
  is statically linked). Only `/usr/lib` and `/System/Library` dylibs may be linked (checked with `otool -L`).
- `Contents/Info.plist` from [`packaging/Info.plist.in`](../packaging/Info.plist.in): bundle id `dev.scratch.gpx.<example>`,
  version from `Directory.Build.props`, `NSHighResolutionCapable`, `LSMinimumSystemVersion` read from the executable's
  `LC_BUILD_VERSION` (`minos`).
- Signature: the bundle is re-signed ad-hoc (`codesign --force --sign - --timestamp=none`, lead decision 2026-12-06) so Info.plist
  is sealed and `codesign -v --strict <App>.app` passes; that check is a package gate. `--no-seal` / `GPX_PACKAGE_SEAL=0` keeps only
  the linker's ad-hoc signature (`adhoc,linker-signed`; `codesign -v` of the bundle then fails). No signing identity, keychain,
  timestamp server or notarization, no Gatekeeper/TCC changes. A downloaded copy of this DMG would be quarantined and blocked by Gatekeeper; it is meant
  for local use.
- `Workbench-<version>-osx-arm64.dmg`: `hdiutil create -format UDZO` with the .app and an `/Applications` link, then
  `hdiutil verify` (if that image fails verification, as hdiutil on macOS 26.5 does for some bundles, the script builds a UDRW
  image and converts it to UDZO; `dmg_method` in the package JSON says which path ran), then mounted read-only (`-nobrowse`) to compare the executable byte for byte.

## Smoke test

`./gx smoke` launches `Workbench.app/Contents/MacOS/Workbench` directly (to get its exit code) with `GPX_SELFTEST=1`,
`GPX_SELFTEST_OUT=results/smoke/<stamp>`, a private `GPX_PASTEBOARD_NAME` (the general clipboard is never touched) and
`GPX_NO_ACTIVATE=1 GPX_BACKGROUND=0`: the window is on screen (`orderFrontRegardless`) but the app is not activated, so focus
and the frontmost app do not change. wgpu needs this: it gets no drawable for a covered (`GPX_BACKGROUND=1`, `orderBack`) window. It waits up to `GPX_SMOKE_TIMEOUT` (90 s), kills the app if needed, and checks:
exit code 0, a `GPX_FIRST_PRESENT` line, the renderer (the `GPX_DIAG` renderer must be a GPU adapter, match `--renderer` when
given, and be the one that presented and the one in `selftest.json`), `selftest.json` with all steps ok, the PNG captures (decoded:
size, more than one colour), the frontmost app unchanged, and no leftover process. Result: `results/smoke/<stamp>/smoke.json`.
Without `--renderer` it runs two passes: the app's default lane (wgpu when linked) and a `GPX_RENDERER=metal` baseline; it
passes only if both pass. `./gx doctor`'s renderer probe and `./gx bootstrap --exit-after-first-frame` launch the same way.

## Input recordings (`./gx replay`, `./gx record`)

Fixtures in `tests/fixtures/input/<name>.json` are recordings made with C's recorder (`Window.StartRecording`, format
`gpx-input-recording`). Each one belongs to a test that sets up its scene. `./gx replay <name>` finds the test suites whose
sources name the fixture, builds them and runs only those tests; they replay it headless and compare the final focus and the
re-recorded JSON. `./gx record <name>` passes `--record-fixture` to the owning test. It validates the new replay before
replacing the fixture, then prints the diff against the backup in `results/replay/<stamp>-record-<name>/`. Recording a real window needs
`RecordingOptions.AllowRealInput` in the app; no app wires that to a command yet. Without it `StartRecording` throws
`InvalidOperationException` ("Recording a real window's input needs explicit dev-only consent: StartRecording(new RecordingOptions
{ AllowRealInput = true }) …"); with it, events delivered to that window are recorded (checked on a background Mac window with
`MacWindowSimulation.Simulate*`, `tests/Gpx.DevTools.Tests` `mac-recording/*`). `./gx replay dialog-focus-restore` also runs the inspector +
replay tests in Gpx.DevTools.Tests. To run the replay tests directly:

```sh
scripts/dev.sh test Gpx.Input.Tests --filter replay
scripts/dev.sh test Gpx.Kit.Tests --filter replay
scripts/dev.sh test Gpx.DevTools.Tests --filter replay
scripts/dev.sh test Gpx.DevTools.Tests --filter mac-recording   # opens one background window
```

## Copying Kit components (`./gx add`)

`./gx add button dialog --to src/MyApp/Ui` copies Gpx.Kit component sources into your app so you own and can restyle them.
Agent K wrote the script (`scripts/gx/add.sh`) and its registry (`src/Gpx.Kit/registry.json`). It reads local files only and adds a
provenance header (version, source path, sha256, date). It refuses to overwrite a file unless you pass `--force`. `./gx add --list`
lists the components and `--dry-run` shows what it would write.

## Element inspector (DX10, dev builds only)

`src/Gpx.DevTools` is a dev-only package. Add the import after your app's `<PropertyGroup>` elements. For a project outside the repository, use the path to the checkout relative to the `.csproj` file. For example, if the project directory and the `GPUI.NET` checkout are siblings:

```xml
<Import Project="../GPUI.NET/src/Gpx.DevTools/build/Gpx.DevTools.targets" />
```

Inside the GPUI.NET repository only, `Directory.Build.props` sets `GpxRoot` with a trailing slash, so you can use the short form:

```xml
<Import Project="$(GpxRoot)src/Gpx.DevTools/build/Gpx.DevTools.targets" />
```

Ordinary Debug builds and `dotnet run` reference Gpx.DevTools and define `GPX_DEVTOOLS`, even with `PublishAot=true` in
the project. Release builds and `dotnet publish` with Native AOT exclude both unless you pass `-p:GpxDevTools=true`.
Install it per window inside `#if GPX_DEVTOOLS`:

```csharp
#if GPX_DEVTOOLS
Gpx.DevTools.Inspector.Install(handle.Window);   // inactive: only an input interceptor, no per-frame cost
#endif
```

| Key / call | Effect |
|---|---|
| cmd-alt-i | off → on + pick mode; picking → stop picking; on → off |
| move / click in pick mode | highlight / select the innermost element under the pointer (the app gets no pointer input meanwhile) |
| Escape | leave pick mode; with a selection shown, turn the inspector off. With nothing picked or selected, Escape goes to the app |
| `Activate()`, `SelectById("row-5")`, `Rows(cx)` | the same from code (tests, self-tests) |

The selection gets a 2 px magenta outline (`#ff00ff`) and an orange dashed outline for its clip when the clip cuts it. The panel places
itself so it does not cover the node and shows these sections:
- **element**: type, element id, view, path;
- **frame**: frame number, why it ran (B's InvalidationReason), layout/paint/platform ms, scene counts, text cache;
- **layout**: bounds, clip, clipped, available space for layout roots, size/min/max, flex, padding, margin, gap, overflow;
- **paint**: background, border, text color, opacity, the scene primitives it added;
- **state**: C's hovered/active/focus/tab/key context/listeners/actions/scroll, and `disabled` (yes/no for elements styled with
  `.Disabled(true)`, S's StateStyles);
- **focus**: focused handle, dispatch path, modality, focus path;
- **tokens**: S's StyleProvenance: for each value, the theme token(s), the preset that set it (`via ThemeStyles.CardHover`) and the
  state layer (`[base]`, `[hover]`, …). The inspector turns provenance on when it activates, so preset names appear for presets that
  run during render after that; start with `GPX_STYLE_PROVENANCE=1` to cover presets created earlier.

Nothing is uploaded or written to disk.

**With input recording (DX11).** Everything the inspector consumes (the hotkey, Escape, pick-mode moves and clicks, and the key-up or
mouse-up that belongs to a consumed key-down or mouse-down) is consumed before the window's recorder sees it, so it never appears in a
recording, and recordings stay redacted by default while the inspector is on. Checked headless and on a real Mac window
(`tests/Gpx.DevTools.Tests`: `replay+inspector/*`, `mac-recording/*`): a dialog session with inspector use between the steps records
byte for byte the committed fixture `dialog-focus-restore.json`, and that fixture replays twice with the inspector active to the same
final focus and the same inspector model. One thing the inspector cannot hide: the OS counts a pick click like any click, so an app
click on the same spot right after a pick click arrives (and is recorded) as a double click.

Inspector verification:
- `tests/Gpx.DevTools.Tests`: headless; checks model rows, pick and selection, the hotkey, the overlay pixels and panel placement.
