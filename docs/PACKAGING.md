# Packaging: NuGet packages and the clean-consumer check

The NuGet packages built from this tree, how they are checked, and what each runtime identifier (RID) can claim today.
Local builds are `0.x-local` prereleases in a local folder feed and are never published. Public prereleases
(`0.1.0-preview.N`) are packed and checked the same way with `--release` ([Versions](#versions)). The packages are
MIT-licensed ([LICENSE](../LICENSE)). Versioning and API compatibility: [VERSIONING.md](VERSIONING.md). Distribution
limits: [support policy](PLATFORMS.md#support-policy).

## Package set

| Package | Contents | Depends on | Use |
|---|---|---|---|
| `Gpx` | core: entities, views, elements, layout, styling, frame loop, input dispatch, scene, shared CPU rasterizer | none | every app |
| `Gpx.Components` | TextInput, grid primitives | Gpx | apps, Gpx.Kit |
| `Gpx.Kit` | component kit (namespace `Gpx.ComponentKit`) | Gpx, Gpx.Components | apps |
| `Gpx.Platform.Mac` | AppKit/CoreText/Metal platform + native shim for **osx-arm64** (dylib for JIT, static lib for Native AOT) + `buildTransitive` targets | Gpx | macOS apps |
| `Gpx.Renderer.Wgpu` | wgpu renderer + wgpu-native b83eb64 builds for osx-arm64 (dylib + static lib), win-x64 (dll), linux-x64 (so) + notices/licences + `buildTransitive` targets | Gpx | apps that want the wgpu renderer |
| `Gpx.Platform.Windows` | Win32/DirectWrite/UIA platform, managed only | Gpx | Windows apps (verified from the package on win-x64, see [Per-RID claims](#per-rid-claims)) |
| `Gpx.Platform.Linux` | X11/Wayland/fontconfig/FreeType platform, managed only | Gpx | Linux apps (verified from the package on linux-x64 without a desktop only, see [Per-RID claims](#per-rid-claims)) |
| `Gpx.Desktop` | `DesktopApp.Run`: picks the Windows, macOS or Linux backend at startup and registers wgpu; no assets of its own | Gpx, Gpx.Platform.Windows, Gpx.Platform.Mac, Gpx.Platform.Linux, Gpx.Renderer.Wgpu | apps for all three desktops from one project |
| `Gpx.FSharp` | F# helpers for calls F# cannot infer or resolve against the C# API ([F# guide](FSHARP.md)) | Gpx, FSharp.Core (10.0.100 or later) | F# apps |
| `Gpx.Platform.Headless` | headless platform: scene capture and input simulation | Gpx | tests and CI |
| `Gpx.DevTools` | inspector, record/replay | Gpx | **Debug builds only** |
| `Gpx.Testing` | UI testing library ([TESTING.md](TESTING.md)) | Gpx, Gpx.Platform.Headless | **test projects only**; never referenced by an app (checked below). `Gpx.Testing.Mac` is not packed |
| `Gpx.Templates` | the `gpx-app` template for `dotnet new`, in C# and F# (package type `Template`, no assemblies) | none | `dotnet new install Gpx.Templates` |

Migration: the Windows and Linux packages no longer bring in `Gpx.Platform.Headless`. The desktop software fallback
works without it. Projects that use `Gpx.Headless` types through a desktop reference must add a direct
`Gpx.Platform.Headless` reference at the same version. The Headless backend SPI members and helper types are internal;
see [breaking changes before the first stable release](VERSIONING.md#breaking-changes-before-the-first-stable-release).

Every package has `lib/net10.0/<Id>.dll` (compatible with .NET 10 and .NET 11+) with an embedded PDB (paths mapped to `/_/`), `lib/net10.0/<Id>.xml`, a
`README.md`, `LICENSE.txt` (the root [LICENSE](../LICENSE)), [`THIRD_PARTY_NOTICES.md`](../THIRD_PARTY_NOTICES.md), and
dependencies on the other Gpx packages at the same version. The one dependency on a third-party package is `FSharp.Core`
(MIT) in `Gpx.FSharp`. NuGet restores it from nuget.org; no Gpx package contains a copy. Its minimum version is the one
the first .NET 10 SDK references, because a higher minimum can fail restore with `NU1605` on a .NET 10 SDK. Packages with
native code also carry a per-package `THIRD-PARTY-NOTICES.md` (and `licenses/` for wgpu-native). `Gpx.Templates` is
the exception: it holds only the templates under `content/`, and each `template.json` gets the package version at pack
time, so `dotnet new gpx-app` references the Gpx packages it was packed with.

`Gpx.Desktop` depends on all three platform packages and on `Gpx.Renderer.Wgpu` without excluding their `build`
assets, so their `buildTransitive` targets reach the app. Those targets act only for their own RIDs: a `win-x64` or
`linux-x64` Native AOT publish gets no Mac shim, and its output holds only that RID's wgpu library. Native AOT also trims
the backends the app cannot reach on that OS, which `packaging/first-hour.cs --aot` checks in the binary.

For `win-x64` Release Native AOT, `buildTransitive/Gpx.targets` enables `IlcDehydrate`: the runtime expands compact
data at startup. Set `-p:IlcDehydrate=false` to opt out. The package does not change application stack traces.
The template and examples omit managed stack traces on Native AOT Release publishes unless you set
`-p:StackTraceSupport=true`. Linux CI checks the size of the installed template's executable in
`first-hour.cs --aot`: at most 6,000,000 bytes for the C# template and 6,550,000 bytes for the F# one. See
[measurements and reproduction](../bench/compare/REPORT.md#size).

`Gpx` also carries the [analyzers](ANALYZERS.md): `analyzers/dotnet/cs/Gpx.Analyzers.dll` and
`Gpx.Analyzers.CodeFixes.dll`. NuGet runs them in every project that references `Gpx`, directly or through another Gpx package,
so Gpx-to-Gpx dependencies are packed without the default `Analyzers` exclude. The analyzer projects are not packages of
their own and have no `api/*.txt` baseline.

Metadata, from `Directory.Build.props` and `packaging/nuget/Gpx.Packaging.props`:

| nuspec field | Value |
|---|---|
| `license` | `MIT` (expression; NuGet also writes the matching `licenseUrl` for old clients) |
| `authors` | `jvz-devx` |
| `copyright` | `Copyright (c) 2026 jvz-devx` |
| `projectUrl` | `https://github.com/jvz-devx/GPUI.NET` |
| `repository` | `type="git"`, `url="https://github.com/jvz-devx/GPUI.NET.git"`, no commit (packs do not read git state) |
| `readme` | `README.md` (per package, from `packaging/nuget/readme/`) |

Native layout:

| Path | Package | Used by |
|---|---|---|
| `runtimes/osx-arm64/native/libgpx_native.dylib` | Gpx.Platform.Mac | JIT (`dotnet build`/`run`; deps.json probing, or copied next to the app with `-r osx-arm64`) |
| `staticlib/osx-arm64/libgpx_native.a` | Gpx.Platform.Mac | Native AOT: linked by `buildTransitive/Gpx.Platform.Mac.targets` (DirectPInvoke + system frameworks) |
| `runtimes/osx-arm64/native/libwgpu_native.dylib` | Gpx.Renderer.Wgpu | JIT on macOS |
| `staticlib/osx-arm64/libwgpu_native.a` | Gpx.Renderer.Wgpu | Opt-in Native AOT on macOS (static link, `-p:GpxWgpu=true`) |
| `runtimes/win-x64/native/wgpu_native.dll` | Gpx.Renderer.Wgpu | JIT and Native AOT on Windows x64 (next to the exe) |
| `runtimes/linux-x64/native/libwgpu_native.so` | Gpx.Renderer.Wgpu | JIT and Native AOT on Linux x64 (next to the exe) |

`staticlib/` is deliberately not a NuGet asset folder, so NuGet never copies those files; only the `buildTransitive`
targets use them. For an osx-arm64 Native AOT publish both targets drop the dylibs, so the result is one
executable; because built-in Metal is the macOS default, `GpxWgpu` defaults to `false` on osx-arm64 Native AOT publishes
(omitting `libwgpu_native.a` unless you pass `-p:GpxWgpu=true`). On other RIDs, `-p:GpxWgpu=false` leaves wgpu-native out of a Native AOT publish. Native AOT for `osx-x64` with
Gpx.Platform.Mac stops with an error (no x64 shim ships).

## Per-RID claims

| RID | Shipped | Verified from the packages |
|---|---|---|
| **osx-arm64** | managed + Mac shim (dylib + static) + wgpu-native (dylib + static) | **Yes**: JIT and Native AOT, headless self-test, real background window with Metal and wgpu, input + pixel checks, 0 coded warnings, system libraries only, no checkout paths; twice from scratch |
| osx-x64 | managed only; Mac shim **not** shipped | No. Native AOT with Gpx.Platform.Mac fails on purpose |
| win-x64 | managed (Gpx.Platform.Windows) + `wgpu_native.dll` | **Yes**, on the Windows 11 test VM: both clean consumers passed all checks |
| linux-x64 | managed (Gpx.Platform.Linux) + `libwgpu_native.so` | **Yes** on Ubuntu 24.04 under Xvfb. The clean consumer ran headless and opened wgpu and software X11 windows under JIT and Native AOT. The [first-hour walkthrough](#first-hour-walkthrough) drew three wgpu frames in each runtime. These checks do not measure display timing. |
| win-arm64, linux-arm64 | managed only, no wgpu-native | No |

"Verified" means the clean-consumer check below passed on that host. Re-run `packaging/verify-consumer.cs` on each host
after a change that affects its RID.

## Build the packages

```sh
packaging/pack.sh                      # 0.1.0-local -> artifacts/packages (folder feed) + SHA256SUMS; record in results/<label>/pack-<stamp>/ ($GPX_AGENT, default N2)
packaging/pack.sh --version 0.1.0-local.2 --out /some/feed   # another local build
packaging/pack.sh --release --version 0.1.0-preview.1         # a public version (prerelease or stable), full set, API-checked
packaging/pack.sh --without-testing    # leave out Gpx.Testing (packed by default; refused with --release)
packaging/pack.sh --no-api-check       # experiments only; recorded as "api_check": "skipped" in record.json; refused with --release
packaging/pack.sh --help
```

### Versions

Without `--version`, `pack.sh` uses `<Version>` from `Directory.Build.props` plus `-local` (`0.1.0-local`). Version
kinds, rules ([`packaging/version.sh`](../packaging/version.sh)) and what `--release` refuses are in
[VERSIONING.md](VERSIONING.md#version-scheme). `pack.sh` validates the command line before taking the lock; a bad
combination or invalid string exits 2. Every package gets the same version and must be named `<Id>.<version>.nupkg`.
`record.json` records `version` and `release`. Descriptions end with the version's status: "Local test build; not a
released package." for `-local`, "Prerelease: the API can change before 1.0." for other prereleases, nothing for stable.

`pack.sh` takes the heavy-work lock (`scripts/locked.sh`) and refuses with less than 30 GiB free (`--min-free-gib N` or
`GPX_MIN_FREE_GIB` lowers it for CI). Steps:

1. Builds the native shim into `artifacts/packbuild/native` from `native/Makefile` with
   `-ffile-prefix-map=<checkout>/=/_/gpx/`, the shader by relative path, `ZERO_AR_DATE=1` and `strip -S` on the dylib.
   `artifacts/native` is untouched.
2. Builds wgpu-native for macOS unless `--no-fetch` is set and checks the receipts of all three staged builds.
3. Runs `dotnet pack` on the src/ libraries with `-p:GpxPack=true` and its own MSBuild artifacts dir
   (`artifacts/packbuild/msbuild`). Only `GpxPack=true` imports
   [`packaging/nuget/Gpx.Packaging.props`](../packaging/nuget/Gpx.Packaging.props), so normal `./gx` builds keep their
   versions, PDBs and binaries. The props set version, metadata, README, licence and notices, native items, an embedded
   PDB and `PathMap`. No SourceLink or commit id, so git state never changes the bytes. SDK package validation
   (`EnablePackageValidation`, against the preceding stable packages for 1.x updates) runs here; a prerelease baseline is refused before
   restore ([VERSIONING.md](VERSIONING.md#sdk-package-validation)). Any compiler, NuGet or validation warning fails it.
4. Re-zips every `.nupkg` with sorted entries and a fixed timestamp, because SDK 11.0.100's pack writes file mtimes and
   the current time. Content is unchanged.
5. Runs [`packaging/api-check.sh`](../packaging/api-check.sh) `--feed` on the new packages: every public API must match
   its baseline in [`api/`](../api). Any difference fails the pack.

**Determinism:** two packs of the same sources give byte-identical `.nupkg` files for all 13 packages. Run
`packaging/source-hash.sh` before and after to confirm the inputs did not change in between.

## Check the packages

```sh
packaging/verify-packages.sh [FEED]    # report: results/<label>/verify-packages-<stamp>/report.txt + summary.json ($GPX_AGENT, default N2)
packaging/verify-packages.sh FEED --release --version 0.1.0-preview.1   # a release feed: exactly that version, nothing local
```

`--managed-desktop` checks a feed with only `Gpx`, `Gpx.Platform.Linux` and `Gpx.Platform.Windows`, without native
packages; both modes reject a Headless dependency or bundled assembly in the Linux and Windows packages. Exit 0 only if
every check passes. The script header lists the checks: per package the nuspec metadata above, one shared valid version
(with `--version` exactly that one, with `--release` not local), the `lib/`, README, `LICENSE.txt` (byte-identical to
`LICENSE`), notices and native files, and a binary-safe scan of every file for this machine's checkout path, home, temp
roots and host name; across the feed exactly the 13 packages, no package depending on or bundling Gpx.Testing or
Gpx.DevTools, Gpx.Testing depending on exactly Gpx + Gpx.Platform.Headless, Gpx.FSharp depending on exactly
Gpx + FSharp.Core and no other package on anything outside the set, Gpx.Desktop depending on the three platforms and wgpu
with their build assets, Gpx.Templates being a template package with a stamped version in both languages and no
`bin/` or `obj/`, and an `api/<Id>.txt` per package except Gpx.Templates; `Gpx`
carries both analyzer DLLs and no Gpx dependency excludes `Analyzers`. When
`.tools/wgpu-native/<commit>/` holds the staged files, packed wgpu-native libraries must be byte-identical to
them. Matching a staged binary never exempts it from the path scan. Each build host checks its own paths before
upload. macOS also checks that the dylib's install name is `@rpath/libwgpu_native.dylib`.

## Clean-consumer check

[`packaging/verify-consumer.cs`](../packaging/verify-consumer.cs) needs only the .NET SDK (a .NET 11 file-based app)
and runs on macOS, Windows and Linux. Each run writes `result.json`, `summary.txt` and `summary.json`.

```sh
# in the checkout: take the shared heavy-work lock (or set GPX_NO_LOCK=1)
# without --version it takes the feed's version and accepts only a -local build; name a public one with --version (--release refuses local)
scripts/locked.sh dotnet run --file packaging/verify-consumer.cs -- [--feed DIR] [--sdk DIR] [--work DIR] [--rid RID] [--runs N] \
  [--version V] [--release] [--forbid PATH]... [--window auto|on|off | --no-window] [--no-uitests] [--min-free-gib N] [--app-timeout S] [--clean-work]
# compare two result directories: exit 0 only when every verdict key and value matches
dotnet run --file packaging/verify-consumer.cs -- --compare <results A> <results B> [--out FILE]
```

Each run works in `<work>/consumer-<stamp>-r<N>/` (default `<checkout>/../work`, outside the tree) with a private feed,
a `nuget.config` mapping `Gpx*` to that feed and the rest to nuget.org, a `global.json` pinning SDK 11.0.100, and a
private SDK copy: always on macOS (an APFS clone, so no extra disk), elsewhere only when the SDK sits under a forbidden
path. Every command runs in a cleared environment that holds only HOME and TMPDIR in the run directory, a PATH of the SDK
and the system directories, `DOTNET_*` and `NUGET_*` settings (private `NUGET_PACKAGES` and HTTP cache), and
`LANG`/`LC_ALL=C`. On Windows it also keeps the system variables the SDK, MSBuild and the Native AOT linker lookup need
(SystemRoot, ComSpec, PATHEXT, ProgramFiles*, ProgramData and the like), with USERPROFILE, APPDATA, LOCALAPPDATA, TEMP and
TMP inside the run directory. The NuGet configs restore read go to
`nuget-config-paths.txt` (`dotnet nuget config paths`); `fallbackPackageFolders` is cleared. The script header
describes the steps:

- `dotnet new console` + `dotnet add package` for the six app packages, with
  [`packaging/consumer/app`](../packaging/consumer/app) (Kit Button/Switch/Checkbox, a headless and a real-window
  self-test).
- JIT build and self-tests: headless, then a window per renderer with `GPX_NO_ACTIVATE=1` (`GPX_RENDERER=metal` and
  `wgpu` on macOS, `wgpu` and `software` on Windows and Linux; the app checks the requested renderer drew and reports
  `renderer:wgpu` / `renderer:software`). Without a desktop (Windows session 0, Linux without `DISPLAY`) window tests
  are **recorded as skipped with the reason**. `--window on` forces them, `--no-window` skips them.
  On an interactive Windows host with hardware Direct3D 11, set `GPX_TEST_D3D11=1` and use `--window on`
  to require that path too. The window checks require all three frame callbacks, inspect the background and
  button fill in a renderer capture and exercise Button, Switch and Checkbox with synthetic input.
- Compile checks of the other two OS branches, then a Native AOT publish for the RID with the same self-tests (each run
  must report the expected `nativeAot` value).
- Checks: 0 coded warnings (CS/IL/AOT/NU/MSB); the publish output is the executable (with its `.dSYM`, `.pdb` or
  `.dbg`) and, on win-x64 and linux-x64, the wgpu-native library, which is required there; system-only native dependencies (`otool -L`, PE
  imports in System32 or api-sets, `ldd`), also for the shipped wgpu-native; no forbidden path in `obj/` (incl.
  `project.assets.json`), `bin/` or `publish/` (also `/`, JSON-escaped and UTF-16 forms); restore sources and resolved
  versions; no Gpx.Testing or Gpx.DevTools (or `UiSession`, `LocatorAssertions`, `ActionabilityTimeoutException`) in the AOT binary or the app's
  restore graph (`restore-graph-app.txt`, `restore-graph-uitests.txt`).
- [`packaging/consumer/uitests`](../packaging/consumer/uitests): a second project with `Gpx.Testing` and a reference to
  the app runs headless (`GetByRole(Button, "Click me").Click()`, `Expect(GetByTestId("count")).ToHaveText(...)`,
  `ToBeChecked`, a strict-mode timeout) and must report 3 passed, 0 failed with Gpx.Testing at the feed version.
  `--no-uitests` skips it and the F# project below.
- [`packaging/consumer/fsharp`](../packaging/consumer/fsharp): an F# console project with `Gpx.FSharp`, `Gpx.Kit` and
  `Gpx.Testing` builds, clicks a `cx.Listen` button headless and must report 1 passed, 0 failed. It runs under JIT only.

With `--runs` ≥ 2 it compares package hashes, resolved versions, publish file lists and warnings across runs; the app
restore graph and the AOT executable hash (which differs per work directory) are info only. Before the first run it
writes `feed-inventory.txt`. Exit codes: 0 all passed, 1 a step or check failed, 2 usage/setup error (also a feed without
the RID's native assets), 3 disk gate (default 30 GiB free, `--min-free-gib`). A feed without Gpx.Testing fails. A
`--negative-app-package Gpx.Testing` app fails the restore-graph check even though trimming keeps its AOT binary clean,
which is why that check exists. `dsymutil`'s uncoded "skipping debug map object with duplicate name" warning about
Microsoft's NativeAOT runtime archive is reported, not failed. Path matching is case-insensitive on Windows.

### Paths with spaces

- **Windows:** supported (ProcessStartInfo.ArgumentList, quoted nuget.config values); the Windows run uses a work path
  with a space on purpose.
- **macOS/Linux:** ILCompiler 11.0.0 cannot build Native AOT from a path with whitespace: its Unix targets pass
  `NativeLibrary` items and the runtime's `.a` archives to clang unquoted, and MSBuild Exec probes (`command -v clang`)
  break with such a TMPDIR. This is .NET behaviour; the verifier refuses such a `--work` with exit 2.

### Feed portability: pack on macOS, verify anywhere

`packaging/pack.sh` runs on macOS only, because it builds the Mac shim with `xcrun clang` and the Metal shader. The
[native workflow](../.github/workflows/wgpu.yml) builds each RID on its own OS. To assemble the feed manually, run
`native/wgpu/fetch.sh` on each host with the [native prerequisites](WGPU.md#2-pin-and-provenance). Copy each entire
`.tools/wgpu-native/<commit>/<rid>/` directory, including `.verified`, into the same path on the Mac before packing.
`native/wgpu/fetch.sh --verify osx-arm64 win-x64 linux-x64` checks the staged files. The feed covers osx-arm64, win-x64 and
linux-x64 (contents in the [native layout](#package-set) table and each run's `feed-inventory.txt`). osx-x64, win-arm64
and linux-arm64 have no natives; the verifier stops with exit 2 for them.

The consumer app references Gpx.Platform.Mac on every OS; its `buildTransitive` targets act only for osx RIDs, so it
restores and compiles on Windows and Linux. The MSVC `wgpu_native.dll` imports `VCRUNTIME140.dll`, so a win-x64 app
using wgpu needs the Visual C++ 2015-2022 runtime; the Windows run checks it ("wgpu-native DLL imports resolve on this
host").

### Running it on Windows or Linux

Copy the feed (`artifacts/packages/*.nupkg`), `packaging/verify-consumer.cs` and `packaging/consumer/` (next to
`verify-consumer.cs`). The host needs the .NET 11.0.100 SDK (Windows: plus MSVC build tools; Linux: clang + zlib dev, for
Native AOT) and access to nuget.org. Outside a checkout `--feed` and `--work` are required; the SDK defaults to the one
running the verifier, and forbidden paths default to the verifier's folder and the feed.

```bat
"C:\Program Files\dotnet\dotnet.exe" run --file "C:\Users\testuser\gpx n3\verifier\verify-consumer.cs" --artifacts-path "C:\Users\testuser\gpx n3\vbuild" -- --feed "C:\Users\testuser\gpx n3\feed" --work "C:\Users\testuser\gpx n3\work" --results "C:\Users\testuser\gpx n3\results" --runs 2 --min-free-gib 15 --clean-work
```

```sh
dotnet run --file ~/gpx-n3/verifier/verify-consumer.cs --artifacts-path ~/gpx-n3/vbuild -- --feed ~/gpx-n3/feed --work ~/gpx-n3/work --results ~/gpx-n3/results --runs 2
```

Over SSH the window self-tests are skipped; run from the logged-on desktop session to get them. `dotnet run` returns the
verifier's exit code. `--artifacts-path` keeps the verifier's build output next to the copy (default: temp folder).
`--clean-work` deletes each run directory after copying its results (about 1.3 GB per run on macOS).

## First-hour walkthrough

[`packaging/first-hour.cs`](../packaging/first-hour.cs) is what a new user does, timed. In a fresh directory with an
empty NuGet cache it installs `Gpx.Templates` from the feed, runs `dotnet new gpx-app --feed`, `dotnet build
-warnaserror` (0 coded warnings), `dotnet test` (all passed) and `dotnet run -- --smoke` (3 frames drawn in a real
window). With `--aot` it also publishes Native AOT for this machine's RID, checks that the output holds no other OS's
native files and that the binary names only this OS's backend type, and runs the published app's smoke test. It writes
`first-hour.txt`, `first-hour.json` and one log per step into `--work`.

```sh
dotnet run --file packaging/first-hour.cs -- --feed artifacts/packages --aot --work /tmp/first-hour
dotnet run --file packaging/first-hour.cs -- --pack --aot --work /tmp/first-hour     # Linux or Windows: pack the feed first
dotnet run --file packaging/first-hour.cs -- --lang 'F#' --feed artifacts/packages --aot --work /tmp/first-hour-fsharp     # the F# template
```

`--pack` builds the packages from the checkout without the macOS shim, so it is refused on macOS; use `pack.sh` there.
`--window off` skips the window steps; `auto` (the default) skips them without a desktop session: Windows session 0,
Linux without `DISPLAY` or `WAYLAND_DISPLAY`, macOS when this user is not logged in at the console (over SSH with the
user logged in, the window opens). `--warm-cache` reuses your NuGet HTTP cache, so the timings leave out the download.

## `./gx add` check

[`scripts/gx/kit-add-check.sh`](../scripts/gx/kit-add-check.sh) proves copied Kit components compile outside the
repository. It creates console apps named `KitAddCheck` in a fresh directory outside the checkout (empty
`Directory.Build.props`/`.targets` shut out the repo's settings) and checks that no `InternalsVisibleTo` in `src/` names
them. It runs `./gx add` for each component in `src/Gpx.Kit/registry.json` into its own app, and once more with every
component into one more app. Each copy set gets its own app, as a user adds a component once: two copies of a component
in one app declare the same action names, which GPX8003 rejects. All apps build in one `dotnet build -c Release
-warnaserror`, which must report 0 warnings and 0 errors.

```sh
scripts/gx/kit-add-check.sh                                  # ProjectReference to src/Gpx.Kit (no Gpx analyzers on the copies)
scripts/gx/kit-add-check.sh --feed artifacts/packages        # PackageReference to Gpx.Kit from the feed (private NuGet cache)
scripts/gx/kit-add-check.sh --pack                           # packs Gpx, Gpx.Components and Gpx.Kit first, then as --feed
```

`--pack` needs no native shim, so it runs on Linux: the Linux CI job and the queue gate (`scripts/gx/examples-check.sh`)
use it, so a new analyzer that rejects Kit copies fails there too, not only in the macOS package steps. The registry is
read with `plutil` on macOS and `jq` elsewhere ([`scripts/gx/registry.sh`](../scripts/gx/registry.sh)).

Results: `results/<label>/kit-add-check-<stamp>/` (`$GPX_AGENT`, default `dx`): `summary.txt`, `files.txt`, `add.log`,
`build.log`, and `pack.log` with `--pack`.

## CI and release workflow

[`.github/workflows/ci.yml`](../.github/workflows/ci.yml) runs on pushes to `main` and on pull requests, next to the
Linux pr-check in [`headless.yml`](../.github/workflows/headless.yml):

| Job | Checks |
|---|---|
| Linux x64 (`ubuntu-latest` or `boat-large`) | wgpu ABI probe and offscreen draw; `scripts/gx/linux.slnf` Release `-warnaserror`; `gx.cs api-check` (builds `managed.slnx` Release `-warnaserror`); `tools/stylegen/test_generate.py`; portable suites; `kit-add-check.sh --pack`; `first-hour.cs --pack --aot --window on` under Xvfb, then the same for the F# template with `--lang F#` on that feed; doc links |
| macOS arm64 (`macos-15`) | verify staged wgpu-native builds; `Gpx.slnx` Release `-warnaserror`; `api-check`; portable suites; `Gpx.Render.Tests`; `kit-add-check.sh` (project); `pack.sh` (`0.1.0-local`); `verify-packages.sh`; `kit-add-check.sh --feed` |
| Windows x64 (`windows-latest`) | `Gpx.Windows.Tests`, `Gpx.Core.Tests`, `Gpx.Kit.Tests`, `Gpx.Input.Tests` Release `-warnaserror` for `win-x64` without wgpu; portable suites; desktop and wgpu suites; `first-hour.cs --pack --aot --window on`, then the same with `--lang F#` on that feed |

The macOS jobs use `actions/setup-dotnet` with `global.json` and link that SDK to `.tools/dotnet-sdk-11.0.100`, where
`scripts/env.sh` expects it. They pass `--min-free-gib 10` to `pack.sh` and set `GPX_MIN_FREE_GIB=10` for `fetch.sh`.

### Boat Linux runners

The GitHub-hosted runners are the default. To opt in, first verify with `boat ci repos` that
[Boat CI](https://docs.boat.dev/ci) accepts this repository and that the account can run `boat-large`.
Public repository access is an account-wide setting. Restrict it to the owner's GitHub login.
Then set the repository Actions variable `GPX_BOAT_CI` to `true`. Remove it to use GitHub-hosted
runners again. A refused Boat job does not automatically move to another runner.

Only runs started and triggered by the repository owner are eligible. Pull requests always stay on
GitHub-hosted runners. The Linux build, headless checks, Dafny proofs and Linux release consumer use
fresh Boat runners. The native Linux wgpu build stays on Ubuntu 22.04 to preserve its system library
baseline. Windows, macOS and the write-enabled publication job remain on GitHub-hosted runners.

### Release workflow

[`.github/workflows/release.yml`](../.github/workflows/release.yml) publishes a version:

1. Push a tag `v<version>` (`git tag v0.1.0-preview.1 && git push origin v0.1.0-preview.1`), or start the workflow by
   hand with `version` and `dry_run` (default: dry run). With `dry_run` off it tags the selected commit and refuses an
   existing tag. Stable versions require `docs/releases/<version>.md`. A dry run may use the
   [draft for 1.0.0](releases/1.0.0.md). Before tagging, the maintainer must finalize the support policy in
   SECURITY.md and PLATFORMS.md, review migrations and mark the notes with `<!-- gpx-release: approved -->`.
2. Both CI and the headless checks must pass on the selected commit, including for manual runs and tags.
   The release reuses CI's three native builds. On `macos-15` it validates the version
   (`packaging/version.sh`: releasable, not local), checks the staged wgpu-native builds, and runs
   `pack.sh --release --version <version>`, `verify-packages.sh --release --version <version>` and `kit-add-check.sh --feed`.
3. The Mac job uploads one artifact with the packages, SHA-256 manifest and release notes. The Windows, Linux and
   macOS jobs download that exact artifact by ID, verify the checksums, then run the C# and F# template walkthroughs
   (headless tests and a Native AOT publish), a clean headless C# consumer under JIT and Native AOT, and an F# consumer
   under JIT. Only Linux also starts the template apps in a window and runs the wgpu and software window checks, under Xvfb. None of the consumer jobs repacks the sources.
4. A dry run ends before publication. Otherwise a separate job verifies the same artifact and tested commit.
   An existing release, a manual tag collision or any package version already on NuGet stops publication.
5. The publish job runs in the GitHub environment `release`; its required reviewers approve each publication before
   anything is created. After creating the GitHub Release, the job pushes to nuget.org with
   [trusted publishing](https://learn.microsoft.com/nuget/nuget-org/trusted-publishing): `NuGet/login` exchanges the
   job's GitHub OIDC token for a one-hour API key, so no long-lived key is stored. It pushes only when the repository
   variable `NUGET_USER` (the nuget.org profile name) is set. The nuget.org policy allows owner `jvz-devx`, repository
   `GPUI.NET`, workflow `release.yml`, environment `release`, and the packages `Gpx` and `Gpx.*`.
   Never retry a partial publication with newly built packages. Verify the original tag, the release manifest
   and all asset checksums before manually recovering any missing packages from those exact assets.

## Using the packages in an app

`dotnet new gpx-app` ([Getting started](GETTING-STARTED.md#create-an-app-from-the-template)) references `Gpx.Desktop` and
`Gpx.Kit` in the app (and `Gpx.FSharp` in the F# one) and `Gpx.Testing` in the test project. By hand, for a macOS-only app:

```xml
<ItemGroup>
  <PackageReference Include="Gpx.Platform.Mac" Version="0.1.0-local" />
  <PackageReference Include="Gpx.Renderer.Wgpu" Version="0.1.0-local" />
  <PackageReference Include="Gpx.Kit" Version="0.1.0-local" />
</ItemGroup>
<ItemGroup Condition="'$(Configuration)' == 'Debug'">
  <PackageReference Include="Gpx.DevTools" Version="0.1.0-local" />
</ItemGroup>
```

`dotnet publish -c Release -r osx-arm64 -p:PublishAot=true` then gives one executable that links only system libraries.
A `.app` bundle and DMG from packages are not covered (`./gx package` does that for the in-tree examples).

## Open decisions

Open distribution decisions are in the [support policy](PLATFORMS.md#support-policy). Nothing on this page needs NuGet
author signing, Apple Developer ID / notarization or Windows Authenticode. Licence and author are decided: MIT
([LICENSE](../LICENSE)), author `jvz-devx`, `Copyright (c) 2026 jvz-devx` in every package and assembly. Security
reports: [SECURITY.md](../SECURITY.md). NuGet author signing is not set up; nuget.org repository-signs what it accepts.

## Files

[`packaging/pack.sh`](../packaging/pack.sh), [`packaging/verify-packages.sh`](../packaging/verify-packages.sh) and the
scripts linked above, plus [`packaging/api-tool/`](../packaging/api-tool) (public API listing + compare),
[`packaging/source-hash.sh`](../packaging/source-hash.sh) (package input hashes), `packaging/nuget/build/*.targets` (the
`buildTransitive` targets in Gpx.Platform.Mac and Gpx.Renderer.Wgpu), and `packaging/nuget/readme/*.md` /
`packaging/nuget/notices/*.md` (per-package README and third-party notices).
