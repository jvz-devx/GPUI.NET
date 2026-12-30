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
should report that all twelve public assemblies match `api/*.txt`. These checks need no display. They do not cover native
desktop behavior, assistive technology or GPU hardware; see [Platforms](PLATFORMS.md) for desktop testing.

GitHub Actions runs `pr-check` and the portable suites on Ubuntu for pushes to `main` and pull requests and uploads the logs and test JSON as
`headless-checks`. The parallel wrapper and prerequisite checks upload `headless-wrappers`.
The [CI workflow](PACKAGING.md#ci-and-release-workflow) also builds and tests on macOS and Windows.

## Tests and pr-check

The test projects are console executables with their own runner. `dotnet test` does not discover or run their
assertions, so a successful `dotnet test` is not a passing suite. Run them with `dotnet run --file scripts/gx.cs -- test`
(`--group portable`, `--list-suites`, `--suite CounterTests --list`; see [Linux commands](#linux-commands)). On macOS use
`./gx test --group portable`, on Windows `gx.cmd test --group portable`. Portable tests need the pinned SDK
and NuGet packages, but no GPU, display server, session bus or Mac shim. The driver needs 30 GiB free by default
(`GPX_MIN_FREE_GIB`, see [Linux commands](#linux-commands)).

Groups:
- `portable`: Core, Input, Kit, Testing, Testing.Validation, Analyzers, FSharp, CounterTests, NotesUiTests, InboxUiTests and the managed Style and DevTools suites.
- `desktop`: the full Style and DevTools suites, renderer suites and the host's desktop backend. It needs a configured
  desktop with the platform libraries and pinned wgpu-native; on macOS also Xcode with the Metal Toolchain.
- `soak`: the reliability suite on the host RID. Set `QA_SCALE=5` for 20,000 grid actions, 2,000 headless window cycles
  and 200 cases per thread-race test. With wgpu installed it also checks 15,000 texture updates with periodic
  readbacks and 40,960 occluded draws without a readback until recovery. The latter uses a simulated surface
  and a real GPU queue. Check the skips and `QA-BOUND` lines: memory growth compares the second and last quarters of samples
  after forced collections. These checks do not measure display throughput.
- With no `--group` or `--suite`, `test` runs both `portable` and `desktop`, so the managed Style and DevTools checks run twice.

`test --list-suites --group desktop --host windows` (or `--host macos`) previews another host without building.

The driver writes a build log, runner log and JSON results per suite plus `summary.json` to `results/tests/<stamp>/`.
`--results DIR` (for `gx.cs` and Windows `gx.cmd test`) selects an empty evidence directory. `GPX_ARTIFACTS_PATH`
redirects MSBuild output.

**pr-check.** It rebuilds the managed libraries in Release with `-warnaserror` and the AOT and trim analyzers, compares
twelve public assemblies with `api/*.txt`, then builds and runs the required suites for the host and checks their exact
case IDs. It does not update baselines or build native shims. API differences are in `artifacts/pr-check/report.txt`
(`GPX_ARTIFACTS_PATH` overrides `artifacts`). Packaging checks the assemblies in the finished packages separately. Test
builds also fail on warnings.

On Linux, `pr-check` runs the full Linux, Windows, Style and wgpu suites without a display or accessible system or
session bus, with wgpu-native disabled. `scripts/gx/pr-*.only` lists the tests expected to pass there. A required test
that skips or disappears fails the gate, and so does a newly passing test missing from its list. Review changes to the
expected IDs against the suite JSON in `artifacts/pr-check/tests/`. On a Linux host with `power-profiles-daemon`, run
`dotnet run --file scripts/gx.cs -- test --suite Gpx.Linux.Tests --filter 'real system bus'` for the live bus check.

`pr-check` also checks the suite catalog, builds the negative-compile cases and checks relative doc links (needs
Python 3 for `scripts/qa/doc-links.py`). Negative-compile cases live in `tests/Gpx.Core.Tests/NegativeCompile/` with a
`.cs.txt` suffix so normal builds skip them. `dotnet run --file scripts/gx.cs -- negative-compile` builds each case alone
and checks for CS0619 and the callback guidance; logs go to `artifacts/pr-check/negative-compile/`.

### Adding a suite or example

Put a new suite under `tests/<name>/<name>.csproj` and add it to `Suite.Catalog` in `scripts/gx.cs` with the group
`portable`, `desktop` or `soak`. Restrict it to a host only if it cannot build or run elsewhere. Add non-soak suites to
`Gpx.slnx`, and to `scripts/gx/linux.slnf` if they belong in the Linux filter; leave soak suites out of both.
An F# suite uses `.fsproj`; pass `Extension: "fsproj"` in its catalog entry.
`dotnet run --file scripts/gx.cs -- catalog-check` (part of `pr-check`) catches uncataloged projects under `tests/` and
`examples/*Tests*/`. For Linux CI, put a required suite in `portable` or give it an exact-ID contract if it has expected
skips. Register runnable examples in `Example.Catalog` in `scripts/gx/Policy.cs`. The catalog check verifies all
three host paths and `scripts/gx/examples-check.sh` builds everything under `examples/`.

### Running suites, filters and exit codes

On macOS, `scripts/dev.sh test CounterTests --results counter.json` writes the runner's JSON and returns its exit code.
Arguments after the suite name go to that runner: `scripts/dev.sh test Gpx.Testing.Validation --real-window --list` lists
the real-window checks without opening a window. `./gx test` uses the same catalog. In the shell wrappers,
`--results-dir DIR` holds aggregate evidence and `--results FILE` goes to each selected runner, so pick one suite or the
next overwrites the file. `GPX_MAXCPU` limits build workers (default 4). `GPX_TEST_TIMEOUT` limits each suite's run, not
its build, in seconds (default 600).

A `--filter` may match tests in one suite only; the summary marks the others `no_matches`. The command fails if the
filter matches nothing in any selected suite (also with `--list`), or if a build or test fails.

`summary.json` has a top-level `status` and `ok` for the whole run:

| Exit code | `status` | `ok` | Meaning |
| --- | --- | --- | --- |
| `0` | `pass` | `true` | At least one test passed and no suite failed. |
| `0` | `listed` | `true` | `--list` succeeded; no tests ran. |
| `1` | `fail` | `false` | A build or runner failed, a suite timed out, or nothing matched. |
| `2` | `fail` | `false` | A runner rejected its arguments, such as an unresolved `--only` list. The suite has status `invalid`. |
| `4` | `skipped` | `false` | Every selected test skipped; none passed or failed. |

Argument errors exit `2` before a summary is written. A non-empty `--results` directory is rejected with exit `1` before
the run. These are wrapper codes. Run directly, the test executables exit `3` for an empty selection and `4` when every
selected test skips.

App isolation check on macOS: run `./gx publish Workbench`, then
`strings -a artifacts/gx/publish/Workbench/Workbench | grep -c Gpx.Testing` must print 0.

## Linux commands

Run these from the checkout root with the SDK pinned in `global.json` on `PATH`. No `.tools` bootstrap, display or wgpu
download is needed. On Linux, `./gx run` lists [examples](GETTING-STARTED.md#run-examples-from-a-clone).
For other commands call `dotnet` directly.

| Command | What it does |
|---|---|
| `./gx preview examples/KitGallery/GalleryView.cs` | [Preview a sample](#live-previews) on Linux with the pinned SDK and a desktop session |
| `dotnet run --file scripts/gx.cs -- doctor` | Report the SDK and environment |
| `dotnet build scripts/gx/linux.slnf` | Build the Linux solution filter (Debug, JIT) |
| `dotnet run --file scripts/gx.cs -- pr-check` | API baselines, required suites and their exact case IDs |
| `dotnet run --file scripts/gx.cs -- test --group portable --list-suites` | List the headless suites available on Linux |
| `dotnet run --file scripts/gx.cs -- test --group portable` | Run all portable suites |
| `dotnet run --file scripts/gx.cs -- test --suite CounterTests --list` | List cases in the CounterTests suite |
| `dotnet run --project examples/CounterTests` | Build and run the in-repository headless counter tests |

Free space: the test driver and `native/wgpu/fetch.sh` require 30 GiB free by default. `GPX_MIN_FREE_GIB` lowers
the gate for small CI VMs (the headless workflow sets `10`). The minimum is 10; smaller values and non-integers are errors.

For Linux desktop launch commands, see [Run on Linux x64](GETTING-STARTED.md#workbench-on-linux-x64).

## Windows commands

From the root of an x64 Windows checkout:

```powershell
.\gx.cmd bootstrap
.\gx.cmd doctor
.\gx.cmd build
.\gx.cmd test
```

`gx.cmd` starts PowerShell with `-ExecutionPolicy Bypass` for that process only; `.\gx.ps1` works directly when the
policy allows local scripts. Both run `scripts/gx.cs`. On a small VM, set `$env:GPX_MIN_FREE_GIB = '10'` first.

- `bootstrap` looks for the exact `global.json` SDK under `.tools`, then on PATH. If both are missing it downloads the
  Microsoft win-x64 SDK ZIP, verifies its SHA-512 and extracts it under `.tools`. It builds [pinned wgpu-native](WGPU.md#2-pin-and-provenance)
  with Git Bash, rustup, MSVC and LLVM, then restores and builds KitGalleryWin, and stops. `--no-wgpu` skips the renderer.
  NuGet and CLI caches stay under `.cache`. With the SDK on PATH and the renderer staged you can start at `doctor`.
  Offline builds need their NuGet packages in the cache or a local feed (and
  `-p:DisableTransitiveFrameworkReferenceDownloads=true` on the offline test VM).
- `doctor` reports the SDK, disk space, renderer request, wgpu DLL and Windows SDK x64 import libraries. The MSVC line
  shows whether a Visual Studio developer shell is selected. A Native AOT publish checks that compiler, linker and SDK
  work together.
- `build` builds the portable and Windows desktop test projects, WorkbenchWin and KitGalleryWin for the host RID. The
  Render suite uses AppKit and runs on macOS only. `--no-incremental` forces a rebuild.
- `test` runs the portable and desktop groups (see [Tests and pr-check](#tests-and-pr-check)) and exits nonzero on a
  build error, crash, timeout or failing assertion. Use an empty results directory per run:

```powershell
.\gx.cmd test --suite Gpx.Core.Tests --list --results results\core-list
.\gx.cmd test --suite Gpx.Core.Tests --only path\to\allowlist.txt --results results\core-run
```

The list file holds the runner's exact test names and its closing summary. An allowlist holds only chosen names, one
per line, for one suite; the runner rejects missing or duplicate names. A full desktop suite opens windows and sends
input, so use an approved exact allowlist on a shared desktop.

On macOS, `dotnet run --file scripts/gx.cs -- <command>` runs the same driver; bootstrap builds the Mac KitGallery and
build builds the full solution.

### Run KitGallery on Windows

Use the SDK bootstrap installed:

```powershell
$dotnet = '.\.tools\dotnet-sdk-11.0.100\dotnet.exe'
& $dotnet run --project examples/KitGalleryWin
& $dotnet watch --project examples/KitGalleryWin
```

The Windows gallery uses wgpu with DX12 when available; `GPX_RENDERER=software` selects the software renderer. Its
self-test clicks through Win32 window messages, types into the palette, walks the UI Automation tree and writes renderer
readbacks to its output directory. Set `GPX_PASTEBOARD_NAME` for the process-private clipboard check.

KitGalleryLinux picks its window driver with `GPX_LINUX_BACKEND` (`auto`, `wayland` or `x11`). Its self-test sends
synthetic input to the window's Gpx callback, checks the Gpx accessibility tree and skips clipboard copy.

Both launchers take `--list`, `--only FILE`, `--out DIR` and `--results FILE`, and register one scenario
(`KitGalleryWin/self-test`, `KitGalleryLinux/self-test`) because the steps share one window. Detailed checks, the actual
renderer, skipped checks and PNG names are in `DIR/selftest.json`.

## From a clean checkout on macOS arm64

`./gx` builds, signs and packages the macOS app and DMG. For performance checks see the
[HeadlessBench README](../bench/Gpx.HeadlessBench/README.md).

```sh
./gx bootstrap          # pinned .NET SDK -> .tools/, restore, build examples/Counter, open its window
./gx doctor             # what is installed and which renderer actually runs
./gx dev Counter        # hot-reload loop
```

`./gx bootstrap` downloads the official .NET SDK 11.0.100 for osx-arm64 from the URL in
[`scripts/sdk-pin.env`](../scripts/sdk-pin.env), checks its SHA-512 against the pinned value (from Microsoft's
`release-metadata/11.0/releases.json`), extracts it into `.tools/` and restores NuGet packages into `.cache/`. No global
SDK, PATH change, `~/.dotnet` or Homebrew.

- Needs the [macOS prerequisites](GETTING-STARTED.md#workbench-on-macos) (`xcrun metal` builds the shaders), access to
  `builds.dotnet.microsoft.com` and `api.nuget.org`, and 30 GiB free (bootstrap refuses below that).
- `--no-run` stops after the build. `--exit-after-first-frame` opens the window, prints the time of the first presented
  frame and closes it. Transcript, SHA check and timings: `results/dx/bootstrap-<stamp>/`.
- `GPX_SDK_TARBALL=/path/dotnet-sdk-11.0.100-osx-arm64.tar.gz ./gx bootstrap` uses a tarball you have (SHA-512 checked).
- A re-run reuses the extracted SDK if `dotnet --version` matches the pin.

`./gx export <dir>` makes a copy without build output, tools, caches or results. To share the heavy-command lock with
the original, set `GPX_LOCK_FILE=<original checkout>/.locks/heavy.lock` in the copy.

## macOS-only wrapper commands

| Command | What it does | Output |
|---|---|---|
| `./gx build` | build the full solution (Debug, JIT) | `artifacts/bin/<Project>/` |
| `./gx run [Example]` | list examples or build and run one under the JIT | a window for desktop examples |
| `./gx dev [Example]` | `dotnet watch` hot-reload loop (below) | a window that updates on save |
| `./gx dev --no-hot-reload [Example]` | rebuild + restart on every change, including `native/` | a restarted window |
| `./gx test` | portable and desktop suites; `--group portable` or `--group soak` | `results/tests/<stamp>/`; see [exit codes](#tests-and-pr-check) |
| `./gx publish [Example]` | Native AOT, Release, osx-arm64; **fails on any IL2xxx/IL3xxx warning** or if the output is not one arm64 Mach-O executable | `artifacts/gx/publish/<Example>/<Example>`, `results/publish/*.json` |
| `./gx package [Example]` | publish + `<Example>.app` + UDZO DMG, with checks | `artifacts/gx/package/`, `results/package/*.json` |
| `./gx smoke [Example] [--renderer metal\|wgpu]` | package, launch the .app in the background in self-test mode, check its evidence | `results/smoke/<stamp>/` |
| `./gx perf [Example] --workload <w>` | package, then measure startup, frame pacing, GPU time and memory on a real window ([Performance runs](#performance-runs)) | `results/perf/<stamp>/` |
| `./gx replay <fixture>` / `./gx record <fixture>` | replay or re-record an input fixture through its owning tests | `results/replay/` |
| `./gx add <component...>` | copy Gpx.Kit component source into your app ([KIT.md](KIT.md#source-ownership)) | files in your app |
| `./gx doctor` | SDK + SHA record, NuGet, Xcode/clang/Metal toolchain, GPU, native shim, disk, lock, renderer probe | `results/doctor/` |
| `./gx clean [--dry-run]` | deletes `artifacts/` and stray `bin/ obj/` only (never `results/ .tools/ .cache/`) | |

Heavy commands (build, test, publish, package, smoke, dev) run one at a time under a lock (`scripts/locked.sh`, `-m:4`).
`GPX_AGENT=<name>` sets the label in lock messages and the default `results/<label>/` folder of the packaging scripts.

### Renderer variants (Metal baseline, wgpu)

`--wgpu on|off` on publish/package builds with or without the wgpu-native static library (MSBuild property `GpxWgpu`,
renamable with `GPX_WGPU_MSBUILD_PROP`; output dirs `-wgpu` / `-nowgpu`). At run time `GPX_RENDERER=metal|wgpu` (or `cg`
for the CoreGraphics fallback) picks the renderer; `./gx doctor` and `./gx smoke` record what ran (`GPX_DIAG` line).
Built-in Metal is the default on macOS, and Native AOT publishes omit `libwgpu_native.a` unless you pass `--wgpu on` (`-p:GpxWgpu=true`). In JIT runs, `GPX_RENDERER=wgpu` selects wgpu when wgpu-native is present (`native/wgpu/fetch.sh`). Without it the build is Metal-only.

## macOS helper (`scripts/dev.sh`)

`scripts/dev.sh` uses the `dotnet` on `PATH` instead of a bootstrapped SDK (`DOTNET=/path/to/dotnet` overrides). It
uses `dotnet`, Xcode and, for wgpu, rustup and Cargo. Project outputs go to
`artifacts/`, `out/` and `.tools/`. It needs Xcode with the Metal Toolchain.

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

`scripts/dev.sh test` sets `GPX_NO_ACTIVATE=1` so the AppKit windows of `Gpx.Render.Tests` do not take focus, and uses
a private named pasteboard. Without a suite it takes `./gx test`'s `--group`, `--list-suites` and `--results-dir`.

Each macOS example has a built-in self-test: it drives the app with synthesized AppKit events in its own process, checks
state and pixels, writes `selftest.json` and PNG captures, and exits 0 when every step passed. `selftest` runs it on the
published app into `out/selftest/<Example>-<renderer>/`; `--background` keeps the app from activating. On a JIT build,
`GPX_SELFTEST=1 scripts/dev.sh run Workbench` writes to `artifacts/selftest/Workbench/`. Without
`GPX_PASTEBOARD_NAME=<any name>` the clipboard steps are skipped; the general clipboard is never used.

Workbench keys: `cmd-k` command palette, `cmd-1` orders grid, `cmd-2` live surface panel, `cmd-b` toggle the sidebar,
`cmd-[` / `cmd-]` narrow or widen it, `cmd-f` focus the filter field.

## Live previews

Put a sample next to the view it exercises. Each method gets its own entry in the picker.

```csharp
using Gpx;
using Gpx.ComponentKit;
using Gpx.Styling;

static class Samples
{
    [Preview("Save", Width = 240, Height = 96)]
    static IIntoElement Save() => Ui.Div().P(16).Child(Kit.Button("Save").Primary());

    [Preview("Saving", Width = 240, Height = 96, Theme = ThemeAppearance.Dark)]
    static IIntoElement Saving() => Ui.Div().P(16).Child(Kit.Button("Saving...").Disabled());
}
```

From a checkout with the pinned SDK and [desktop prerequisites](PLATFORMS.md), run:

```sh
./gx preview examples/KitGallery/GalleryView.cs
./gx preview examples/Notes/SettingsView.cs
./gx preview SettingsView --project examples/NotesLinux
```

On Windows use `gx.cmd preview examples\Notes\SettingsView.cs`. On macOS use the bootstrapped SDK or put
the pinned SDK on PATH. KitGallery uses the example launcher for this OS.
The preview host opens a native window without running the project's
entry point or its test runner. For your own project, run the checkout's `gx preview` from its directory or pass
`--project path/to/App.csproj`. Use a project that references the same version of Gpx as the checkout.
Select by source path, type, or `Namespace.Type.Method`. An editor can pass a source path and `--line N`
to select the nearest preceding attribute. Only run samples from projects you trust.

Click the current appearance to switch between light and dark. Click the dimensions to cycle through the declared
size, 320 × 480 and 768 × 512 logical pixels. The [inspector](#element-inspector-dev-builds-only) is installed.
The default size is 480 × 320, with a light theme. The preview is a clipped panel, not a simulated OS window.

Methods must be static and return an `IIntoElement`. They may take `(Window window, App app)` for sample state.
For example, [Notes settings](../examples/Notes/SettingsView.cs) uses `window.UseState` to keep its entities
alive across redraws. Avoid opening files or making network requests in a factory: it runs on every render.
The compiler emits the attribute only with `DEBUG` defined. The preview host runs under the JIT and does not
become a dependency of the app.

Save to [hot reload](#hot-reload-gx-dev). Method edits keep the selected sample and its state. Compiler errors
appear above the last good sample. Fix the error and save again. A throwing factory or child view's `Render`
shows its error inside the panel, so you can select another sample. Edits that require a restart reset state.
Close the preview window or press Ctrl+C in the terminal to stop watching.

## Hot reload (`./gx dev`)

To reload a single view from VS Code, [install the local extension](../editors/vscode/README.md)
and click **Preview** above its `[Preview]` method.

`./gx dev Counter` runs `dotnet watch` on the JIT (Debug) build. On save, with this .NET 11 SDK:

- **Applied in place**, window state kept: changes inside method bodies (`Render`, event and action handlers, helpers).
  Gpx's `MetadataUpdateHandler` (`src/Gpx/App/HotReload.cs`) re-renders every open window, so the change shows 0.2 to
  0.5 s after save. Each update prints a `GPX_HOT_RELOAD {...}` line on stderr naming the updated types.
- **Applied, but invisible until a restart**: new fields on a view or entity (live instances get the default value, so
  `int _extra = 7;` shows 0; new instances run the initializer), and code that already ran: `Main`, the
  `Application.Run(cx => …)` setup lambda (OpenWindow, BindKeys) and constructors of existing views.

  In Debug builds Gpx compares each updated type with its previous shape and prints one `GPX_HOT_RELOAD_HINT` line on
  stderr (in the `./gx dev` terminal) for such an edit. A method-body edit prints none. The three hints (type names
  illustrative):
  ```
  GPX_HOT_RELOAD_HINT CounterExample.Counter gained field(s) _extra; existing instances keep default values (field initializers and constructors do not re-run); press Ctrl+R in the dotnet watch terminal to restart
  GPX_HOT_RELOAD_HINT CounterExample.Counter: constructor or field initializer changed; existing instances were built with the old code (only new instances use it); press Ctrl+R in the dotnet watch terminal to restart
  GPX_HOT_RELOAD_HINT CounterExample.Program: Main / Application.Run setup changed; that code already ran and does not run again (windows, key bindings, startup state stay as they were); press Ctrl+R in the dotnet watch terminal to restart
  ```
  Hints cover types in the app's assemblies loaded at startup, baselined only under `dotnet watch` (normal runs pay
  nothing). They do not check whether instances are alive, and Release and Native AOT builds of Gpx leave them out.
- **Rude edits restart automatically** (`DOTNET_WATCH_RESTART_ON_RUDE_EDIT=1`; app state is lost): changes hot reload
  rejects, such as a type's kind or modifiers (`static class` to `sealed class` restarts in about 3 s), its base type or
  generic signatures. `dotnet watch` prints "Restart is needed".
- **`native/` (Objective-C shim, Metal shaders)**: the native files are `<Watch>` items, but with hot reload watch only
  prints "No managed code changes to apply" (no rebuild, no restart).
  Use `./gx dev --no-hot-reload <Example>`, which rebuilds and restarts on every watched change, C# or native. A comment
  edit in `native/src/gpx_app.m` shows a new first frame about 1.6 s after save (the build runs `native/build.sh`; watch
  hides its output).
- **Never hot reloaded**: Native AOT builds (`./gx publish/package`). Republish to see a change in the .app.

To restart by hand, press Ctrl+R in the `./gx dev` terminal; outside an interactive terminal, quit and rerun `./gx dev`.
`./gx dev` holds the shared lock while it runs; quit it with Ctrl-C. If `dotnet watch` fails with "is of an invalid
length for use with domain sockets", `TMPDIR` is too long for a Unix socket; use the default macOS temp folder.

## Packaging details

`./gx package Workbench` produces `artifacts/gx/package/Workbench.app`:

- `Contents/MacOS/Workbench`: the single Native AOT executable. No .dll, no `libcoreclr`/`libclrjit`, no bundled dylib
  (the native shim is linked statically). `otool -L` must show only `/usr/lib` and `/System/Library` dylibs.
- `Contents/Info.plist` from [`packaging/Info.plist.in`](../packaging/Info.plist.in): bundle id
  `dev.scratch.gpx.<example>`, version from `Directory.Build.props`, `NSHighResolutionCapable`, and
  `LSMinimumSystemVersion` from the executable's `LC_BUILD_VERSION` (`minos`).
- Signature: the bundle is re-signed ad-hoc (`codesign --force --sign - --timestamp=none`) so Info.plist is sealed and
  `codesign -v --strict <App>.app` passes, which is a package gate. `--no-seal` / `GPX_PACKAGE_SEAL=0` keeps only the
  linker's ad-hoc signature (`adhoc,linker-signed`; `codesign -v` then fails). No signing identity, keychain, timestamp
  server, notarization or Gatekeeper/TCC changes. Gatekeeper blocks a downloaded copy of the DMG; it is for local use.
- `Workbench-<version>-osx-arm64.dmg`: `hdiutil create -format UDZO` with the .app and an `/Applications` link, then
  `hdiutil verify`. If verification fails (hdiutil on macOS 26.5 does for some bundles), the script builds a UDRW image
  and converts it; `dmg_method` in the package JSON says which path ran. The image is then mounted read-only
  (`-nobrowse`) and the executable compared byte for byte.

## Smoke test

`./gx smoke` launches `Workbench.app/Contents/MacOS/Workbench` directly (to get its exit code) with `GPX_SELFTEST=1`,
`GPX_SELFTEST_OUT=results/smoke/<stamp>`, a private `GPX_PASTEBOARD_NAME` and `GPX_NO_ACTIVATE=1 GPX_BACKGROUND=0`: the
window is on screen (`orderFrontRegardless`) but not activated, so focus and the frontmost app do not change. wgpu needs
this, because a covered window (`GPX_BACKGROUND=1`, `orderBack`) gets no drawable. It waits up to `GPX_SMOKE_TIMEOUT`
(90 s), kills the app if needed, and checks: exit code 0; a `GPX_FIRST_PRESENT` line; the `GPX_DIAG` renderer is a GPU
adapter, matches `--renderer` when given, and is the one that presented and the one in `selftest.json`; all steps ok in
`selftest.json`; the PNG captures decode with the right size and more than one colour; the frontmost app is unchanged;
no process is left. Result: `results/smoke/<stamp>/smoke.json`. Without `--renderer` it runs the app's default (built-in
Metal). To smoke-test the opt-in wgpu build, package with `--wgpu on` and pass `--no-package --renderer wgpu`. The `./gx doctor` renderer probe and
`./gx bootstrap --exit-after-first-frame` launch the same way.

## Performance runs

`./gx perf [Example] --workload startup|animate|scroll|resize|soak|idle` runs `Gpx.BenchRunner perf` on the packaged app,
launched the same way as the smoke test. On Windows and Linux, publish the launcher with Native AOT and run the driver
directly: `Gpx.BenchRunner perf --exe <app> --workload <w>`. Options: `--renderer metal|wgpu`, `--runs N` (startup),
`--frames N` or `--seconds N` (workloads, after 120 warm-up frames), `--phases` (layout, paint and platform-draw split, in a
separate run because the inspector allocates), `--sample-ms N`, `--sha`, `--label`, `--out DIR`.

- `startup` launches the app `--runs` times (default 6) and times spawn to `GPX_FIRST_PRESENT`. Run 1 is a first launch, not
  a cold-cache start.
- The other workloads set `GPX_PERF`, and `examples/Shared/PerfProbe.cs` runs one Workbench step per display frame: `animate`
  moves the sidebar edge, `scroll` moves the grid 8 px a frame, `resize` sweeps the window between 70% and 100% of its
  starting size, `soak` cycles scrolling with cell edits, filter typing, a second window opening and closing, and the
  animation. `idle` requests no frames.
- `latency` (no animation, `GPX_PERF_SECONDS`, default 20) and `latency-scroll` (the scroll workload) inject ctrl-] / ctrl-[
  into the window's input path at random 40-140 ms gaps and print `GPX_PERF_INJECT` with the send time. The first `GPX_FRAME`
  submitted after an injection is the frame that shows it (input and frames share the UI thread), which gives an in-process
  input-to-frame time. Only launchers that can inject input set `PerfProbe.Injector` (WorkbenchLinux); others print
  `GPX_PERF_INJECT_UNAVAILABLE`. `GPX_PERF_GCTRACE=1` in a JIT build adds `GPX_PERF_GC`: GC starts by generation, reason and
  type, and allocation ticks by type (Native AOT has no runtime EventSource).
- `perf.json` holds CPU and GPU frame times (wgpu timestamp queries are turned on), present-to-present intervals, the
  allocations and GCs of the measured span, the app's memory samples (working set, managed heap, threads) and the driver's
  OS samples: phys_footprint and IOAccelerator/IOSurface bytes on macOS, RSS, file descriptors and the DRM client's GPU
  memory and render busy time (`/proc/<pid>/fdinfo`) on Linux, and private bytes, handles, GDI/USER objects and GPU process
  memory on Windows. Runs over 30 s also get 10 s windows to show drift.
- Present intervals come from Metal's presentedTime when the Metal renderer reports it. wgpu has no presentation feedback, so
  its intervals are present-call times (the hand-off to the compositor), and `perf.json` names the source.
- A non-idle wgpu or Metal workload with no renderer frames fails even if the app completed all its steps.
  The driver keeps the log and memory samples so you can diagnose a covered window separately.

## Input recordings (`./gx replay`, `./gx record`)

Fixtures in `tests/fixtures/input/<name>.json` are window recordings (`Window.StartRecording`, format
`gpx-input-recording`), each owned by a test that sets up its scene. `./gx replay <name>` builds the suites whose sources
name the fixture and runs only those tests, which replay it headless and compare the final focus and the re-recorded
JSON. `./gx replay dialog-focus-restore` also runs the inspector + replay tests in Gpx.DevTools.Tests. `./gx record <name>`
passes `--record-fixture` to the owning test, validates the new replay before replacing the fixture, and prints the diff
against the backup in `results/replay/<stamp>-record-<name>/`.

Recording a real window needs `RecordingOptions.AllowRealInput`; no app wires that to a command yet. Without it
`StartRecording` throws `InvalidOperationException` ("Recording a real window's input needs explicit dev-only consent:
StartRecording(new RecordingOptions { AllowRealInput = true }) …"). With it, events delivered to that window are recorded
(tested on a background Mac window with `MacWindowSimulation.Simulate*`, `tests/Gpx.DevTools.Tests` `mac-recording/*`).
Format details: [TESTING.md](TESTING.md#input-recordings-core-recorder). To run the replay tests directly:

```sh
scripts/dev.sh test Gpx.Input.Tests --filter replay
scripts/dev.sh test Gpx.Kit.Tests --filter replay
scripts/dev.sh test Gpx.DevTools.Tests --filter replay
scripts/dev.sh test Gpx.DevTools.Tests --filter mac-recording   # opens one background window
```

## Element inspector (dev builds only)

`src/Gpx.DevTools` is a dev-only package. Import its targets after your app's `<PropertyGroup>` elements, with a path
relative to the `.csproj`. For a project next to a `GPUI.NET` checkout:

```xml
<Import Project="../GPUI.NET/src/Gpx.DevTools/build/Gpx.DevTools.targets" />
```

Inside the repository, `Directory.Build.props` sets `GpxRoot` (with a trailing slash):

```xml
<Import Project="$(GpxRoot)src/Gpx.DevTools/build/Gpx.DevTools.targets" />
```

Debug builds and `dotnet run` reference Gpx.DevTools and define `GPX_DEVTOOLS`, even with `PublishAot=true`. Release
builds and Native AOT `dotnet publish` leave both out unless you pass `-p:GpxDevTools=true`. Install it per window:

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

The selection gets a 2 px magenta outline (`#ff00ff`), plus an orange dashed outline for its clip when the clip cuts it.
The panel avoids covering the node and has these sections:
- **element**: type, element id, view, path
- **frame**: frame number, `InvalidationReason`, layout/paint/platform ms, scene counts, text cache
- **layout**: bounds, clip, clipped, available space for layout roots, size/min/max, flex, padding, margin, gap, overflow
- **paint**: background, border, text color, opacity, the scene primitives it added
- **state**: hovered/active/focus/tab/key context/listeners/actions/scroll, and `disabled` for elements styled with
  `.Disabled(true)`
- **focus**: focused handle, dispatch path, modality, focus path
- **tokens**: `StyleProvenance` per value: theme token(s), the preset (`via ThemeStyles.CardHover`) and state layer
  (`[base]`, `[hover]`, …). Provenance turns on when the inspector activates, so it names presets that run after that;
  start with `GPX_STYLE_PROVENANCE=1` to cover earlier ones.

Nothing is uploaded or written to disk.

**With input recording.** Everything the inspector consumes (the hotkey, Escape, pick-mode moves and clicks, and the
matching key-up or mouse-up) is consumed before the window's recorder sees it, and recordings stay redacted by default
while the inspector is on (tests: `tests/Gpx.DevTools.Tests` `replay+inspector/*`, `mac-recording/*`). One leak: the
OS counts a pick click like any click, so an app click on the same spot right after it arrives (and is recorded) as a
double click.
