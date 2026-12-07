# Packaging: local NuGet packages and the clean-consumer check

Owner: lane N (round 1); round 2 (API baselines, Gpx.Testing package, release tracks): lane N2. This covers the local NuGet packages built from this source tree, how they are checked, and what each runtime
identifier (RID) can and cannot claim today. **Nothing here is published.** Versions are `0.x` prereleases with a `-local` suffix,
the packages live in a local folder feed, and no licence has been chosen (see [Open decisions](#open-decisions)). Versioning and API compatibility:
[VERSIONING.md](VERSIONING.md). Library vs desktop-app release tracks and who decides what: [RELEASE-TRACKS.md](RELEASE-TRACKS.md).

## Package set

| Package | Contents | Depends on | Use |
|---|---|---|---|
| `Gpx` | core: entities, views, elements, layout, styling, frame loop, input dispatch, scene, shared CPU rasterizer | none | every app |
| `Gpx.Components` | TextInput, buttons, checkbox/switch, grid primitives | Gpx | apps, Gpx.Kit |
| `Gpx.Kit` | component kit (namespace `Gpx.ComponentKit`) | Gpx, Gpx.Components | apps |
| `Gpx.Platform.Mac` | AppKit/CoreText/Metal platform + native shim for **osx-arm64** (dylib for JIT, static lib for Native AOT) + `buildTransitive` targets | Gpx | macOS apps |
| `Gpx.Renderer.Wgpu` | wgpu renderer + official wgpu-native v29.0.1.1 libraries for osx-arm64 (dylib + static lib), win-x64 (dll), linux-x64 (so) + notices/licences + `buildTransitive` targets | Gpx | apps that want the wgpu renderer |
| `Gpx.Platform.Windows` | Win32/DirectWrite/UIA platform, managed only | Gpx | Windows apps (**unverified from the package**) |
| `Gpx.Platform.Linux` | X11/Wayland/fontconfig/FreeType platform, managed only | Gpx | Linux apps (**unverified from the package**) |
| `Gpx.Platform.Headless` | headless platform: scene capture and input simulation | Gpx | tests and CI |
| `Gpx.DevTools` | inspector, record/replay | Gpx | **Debug builds only** |
| `Gpx.Testing` | lane T's UI testing library (locators, actions, assertions on the headless platform; docs/TESTING.md) | Gpx, Gpx.Platform.Headless | **test projects only**; never referenced by an app (checked, see below). `Gpx.Testing.Mac` (real-window driver) is not packed |

Migration: Windows and Linux packages no longer install `Gpx.Platform.Headless` transitively. The desktop software fallback still works without it. Projects that use `Gpx.Headless` types through a desktop reference must add a direct `Gpx.Platform.Headless` reference at the same version. The Headless public API is unchanged, and there is no new package.

Every package has `lib/net11.0/<Id>.dll` with its PDB embedded and paths mapped to `/_/`, the XML docs
(`lib/net11.0/<Id>.xml`), a `README.md`, and dependencies on the other Gpx packages at the same version. Packages with native code also
carry `THIRD-PARTY-NOTICES.md` (and `licenses/` for wgpu-native). There is no `Gpx` meta-package and no `dotnet new` template yet.

Native layout inside the packages:

| Path | Package | Used by |
|---|---|---|
| `runtimes/osx-arm64/native/libgpx_native.dylib` | Gpx.Platform.Mac | JIT (`dotnet build`/`run`; deps.json probing or copied next to the app with `-r osx-arm64`) |
| `staticlib/osx-arm64/libgpx_native.a` | Gpx.Platform.Mac | Native AOT: linked into the executable by `buildTransitive/Gpx.Platform.Mac.targets` (DirectPInvoke + system frameworks) |
| `runtimes/osx-arm64/native/libwgpu_native.dylib` | Gpx.Renderer.Wgpu | JIT on macOS |
| `staticlib/osx-arm64/libwgpu_native.a` | Gpx.Renderer.Wgpu | Native AOT on macOS (static link) |
| `runtimes/win-x64/native/wgpu_native.dll` | Gpx.Renderer.Wgpu | JIT and Native AOT on Windows x64 (next to the exe) |
| `runtimes/linux-x64/native/libwgpu_native.so` | Gpx.Renderer.Wgpu | JIT and Native AOT on Linux x64 (next to the exe) |

`staticlib/` is not a NuGet asset folder on purpose: NuGet never copies those files anywhere; only the `buildTransitive` targets
reference them. For an osx-arm64 Native AOT publish both targets also drop the dylibs from the publish output, so the result is one
executable. `-p:GpxWgpu=false` leaves wgpu-native out of a Native AOT publish. Native AOT for `osx-x64` with Gpx.Platform.Mac stops
with an error (no x64 shim is shipped).

## Per-RID claims

| RID | Shipped | Verified from the packages | Evidence |
|---|---|---|---|
| **osx-arm64** | managed + Mac shim (dylib + static) + wgpu-native (dylib + static) | **Yes**: JIT and Native AOT, headless self-test, real background window with the Metal and the wgpu renderer, input + pixel checks, 0 coded warnings, system libraries only, no checkout paths; twice from scratch | `results/N/consumer-20261206T090443Z/` |
| osx-x64 | managed only; Mac shim **not** shipped | No. Native AOT with Gpx.Platform.Mac fails on purpose | n/a |
| win-x64 | managed (Gpx.Platform.Windows) + `wgpu_native.dll` | **No, UNVERIFIED.** Packed on macOS; the consumer's Windows code branch only compiles against the packages | compile check in `results/N/consumer-*/r*/build-compilecheck-windows.log` |
| linux-x64 | managed (Gpx.Platform.Linux) + `libwgpu_native.so` | **No, UNVERIFIED.** Packed on macOS; the consumer's Linux code branch only compiles against the packages | `results/N/consumer-*/r*/build-compilecheck-linux.log` |
| win-arm64, linux-arm64 | managed only, no wgpu-native | No | n/a |

"Verified" means the clean-consumer check below passed on that host. win-x64 and linux-x64 need `packaging/verify-consumer.cs` (the
.NET-only verifier) run on a Windows and a Linux host before anything is claimed for them.

## Build the packages

```sh
packaging/pack.sh                      # -> artifacts/packages (folder feed) + SHA256SUMS; record in results/<GPX_AGENT>/pack-<stamp>/
packaging/pack.sh --version 0.1.0-local.2 --out /some/feed   # version must contain -local
packaging/pack.sh --without-testing    # leave out Gpx.Testing (packed by default)
packaging/pack.sh --no-api-check       # experiments only; recorded as "api_check": "skipped" in record.json
```

`pack.sh` takes the shared heavy-work lock (`scripts/locked.sh`) and refuses with less than 30 GiB free. Steps:

1. Builds the native shim for packing into `artifacts/packbuild/native` from `native/Makefile` with `-ffile-prefix-map=<checkout>/=/_/gpx/`,
   the shader passed by a relative path, `ZERO_AR_DATE=1`, and `strip -S` on the dylib. The normal `artifacts/native` output is not touched.
2. Fetches the official wgpu-native release assets for osx-arm64, win-x64 and linux-x64 with `native/wgpu/fetch.sh` (SHA-256 pinned;
   `--no-fetch` skips this when they are already in `.tools/wgpu-native/`).
3. Runs `dotnet pack` on the src/ libraries with `-p:GpxPack=true` and a separate MSBuild artifacts dir (`artifacts/packbuild/msbuild`).
   `GpxPack=true` is what imports [`packaging/nuget/Gpx.Packaging.props`](../packaging/nuget/Gpx.Packaging.props) (via the marked
   "lane N packaging" section of `Directory.Build.props`); normal `./gx` builds never import it, so their versions, PDBs and binaries
   are unchanged. The props set the version, package metadata, README, native items, no SourceLink/repository data, an embedded PDB
   and `PathMap`.
4. Re-zips every `.nupkg` with sorted entries and a fixed timestamp. The pack task in SDK 11.0.100 writes file mtimes and the current time
   into the zip, so identical content gave different bytes; the content is not changed.

5. Runs [`packaging/api-check.sh`](../packaging/api-check.sh) `--feed` on the packages it just built: every assembly's public API must
   match its reviewed baseline in [`api/`](../api) (VERSIONING.md). Any difference fails the pack.

SDK package validation (`EnablePackageValidation`, no baseline version) runs inside step 3. A prerelease
`PackageValidationBaselineVersion` is refused before restore (VERSIONING.md). The build fails on any compiler/NuGet/package-validation
warning.

**Determinism (round 2, final tree, 10 packages incl. Gpx.Testing):** two packs gave byte-identical `.nupkg` files and the package
inputs were unchanged during both (`packaging/source-hash.sh` before and after): `results/N2/determinism-final-20261206T095840Z/summary.txt`.
An earlier attempt differed only in Gpx.Platform.Linux because another lane edited its sources between the two packs; that is why the
source hashes are recorded now. Round 1: two independent packs 61 s apart gave byte-identical `.nupkg` files (all 9 SHA-256 equal), and the feed built after
them has the same hashes: `results/N/determinism-*.txt`. This holds for identical sources; the working tree is shared with other lanes,
so a later pack of a changed tree gives different packages.

## Check the packages

```sh
packaging/verify-packages.sh [FEED]    # report: results/N/verify-packages-<stamp>/report.txt + summary.json
```

Use `--managed-desktop` to check a feed containing only `Gpx`, `Gpx.Platform.Linux`, and `Gpx.Platform.Windows` without building native packages. Both modes reject a Headless dependency or bundled assembly in the Linux and Windows packages.

For each package: file name = id + version, `0.x-…-local` version, **no** licence element, `<readme>`, description, no repository
url/commit, a `net11.0` dependency group, `lib/net11.0/<Id>.dll` + `.xml`, `README.md`, the native assets / `buildTransitive` targets /
notices that package must carry, and a binary-safe leak scan of every file for this machine's checkout path, home directory, temp roots
and host name. Third-party build paths inside the official wgpu-native binaries (`/Users/runner/…` from upstream CI) are reported as
info, not failures. Round 2 adds: the full expected package set (10) and nothing else; dev/test-only isolation (no package depends on or
bundles Gpx.Testing or Gpx.DevTools; Gpx.Testing depends on exactly Gpx + Gpx.Platform.Headless and its metadata names no test
framework, platform backend or DevTools); an `api/<Id>.txt` baseline per package. Latest: 173 checks, 0 failures
(`results/N2/verify-packages-20261206T095924Z/`). Negative test (a Gpx.Kit nuspec made to depend on Gpx.Testing and bundle its DLL,
Gpx.DevTools removed): 3 failures as expected (`results/N2/verify-packages-negative/report/`).

## Clean-consumer check

Two implementations of the same check, with the same check names and the same `result.json` / `summary.txt` / `summary.json`
layout, so their results can be diffed:

| Script | Needs | Hosts |
|---|---|---|
| [`packaging/verify-consumer.cs`](../packaging/verify-consumer.cs) (lane N3) | the .NET SDK only (a .NET 11 file-based app, `dotnet run --file`) | **macOS, Windows, Linux**. The one to use on Windows and Linux |
| [`packaging/verify-consumer.sh`](../packaging/verify-consumer.sh) (lanes N, N2) | bash + perl + coreutils | macOS (its Linux/Windows branches were never run and are superseded by the .NET verifier) |

```sh
# in the checkout (both take the shared heavy-work lock; --net runs the .NET verifier through the same wrapper)
packaging/verify-consumer.sh [--feed DIR] [--sdk DIR] [--work DIR] [--rid RID] [--runs N] [--forbid PATH]... [--no-window] [--no-uitests]
packaging/verify-consumer.sh --net [the same options] [--window auto|on|off] [--min-free-gib N] [--app-timeout S] [--clean-work]
# compare two result directories (either implementation): exit 0 only when every verdict key and value matches
dotnet run --file packaging/verify-consumer.cs -- --compare <results A> <results B> [--out FILE]
```

Per run, in `<work>/consumer-<stamp>-r<N>/` (default `<checkout>/../work`, i.e. outside the source tree):

- copies the `.nupkg` files into a private `feed/`, writes a `nuget.config` that lists only that feed and nuget.org (with
  package-source mapping: `Gpx*` from the local feed only; the .NET verifier also clears `fallbackPackageFolders`), a `global.json`
  pinning SDK 11.0.100, and uses a private copy of the SDK when it sits under a forbidden path (always an APFS clone on macOS, so no extra
  disk) so nothing can point back into the checkout;
- runs every command with a cleared environment holding only HOME/TMP, PATH, DOTNET_*/NUGET_* (isolated `NUGET_PACKAGES`); on Windows
  also the system variables the SDK and the Native AOT linker lookup need (SystemRoot, ComSpec, ProgramFiles*, ProgramData, …), with
  USERPROFILE/APPDATA/LOCALAPPDATA/TEMP pointing into the run directory. The NuGet config files restore actually read are recorded
  (`nuget-config-paths.txt`, from `dotnet nuget config paths`);
- `dotnet new console`, `dotnet add package` Gpx.Kit, Gpx.Renderer.Wgpu, Gpx.Platform.Headless, Gpx.Platform.Mac, Gpx.Platform.Windows,
  Gpx.Platform.Linux, then copies [`packaging/consumer/app`](../packaging/consumer/app) in (a window with Kit Button/Switch/Checkbox, a
  headless self-test and a real-window self-test);
- JIT build, then self-tests: headless; real window per renderer with `GPX_NO_ACTIVATE=1`: `GPX_RENDERER=metal` and `=wgpu` (macOS,
  background window), `=wgpu` and `=software` (Windows, Linux; the app checks that the requested renderer really drew the window,
  `renderer:wgpu` / `renderer:software`). Without a desktop the window self-tests are **recorded as skipped with the reason**, not
  failed: Windows session 0 (SSH/service), Linux without `DISPLAY`. `--window on` forces them, `--no-window` skips them;
- compile check of the app's other OS branches against the packages (the two OSes that are not the host);
- Native AOT publish for the RID, the same self-tests on the AOT executable (each run must report `nativeAot` true/false as expected);
- checks: 0 coded warnings (CS/IL/AOT/NU/MSB) across build, compile checks, publish and the uitests build; the publish output is the
  executable (+ dSYM/.pdb/.dbg) and on win-x64/linux-x64 also wgpu-native (required there); native dependencies: `otool -L` shows only
  `/usr/lib` and `/System/Library` (macOS), the PE import table names only DLLs in System32 or api-sets (Windows), `ldd` resolves
  everything (Linux), plus the same for the shipped wgpu-native library on Windows/Linux; no forbidden path anywhere in `obj/` (incl.
  `project.assets.json`), `bin/` or `publish/` (binaries included; the .NET verifier also matches `/` and JSON-escaped forms and
  UTF-16, case-insensitive on Windows); restore sources are exactly the copied feed + nuget.org; all Gpx packages resolve to the feed
  version; the AOT binary contains no `Gpx.DevTools` / `Gpx.Testing` (also no `UiSession` / `LocatorAssertions` /
  `ActionabilityTimeoutException`), and the app's restore graph has neither package. The restore graph (every library, version, type
  and sha512) is recorded per project (`restore-graph-app.txt`, `restore-graph-uitests.txt`);
- Gpx.Testing as a consumer uses it: a second project made with `dotnet new console` + `dotnet add package Gpx.Testing` +
  `dotnet add reference` to the app runs [`packaging/consumer/uitests`](../packaging/consumer/uitests) on the headless platform
  (`GetByRole(Button, "Click me").Click()`, `Expect(GetByTestId("count")).ToHaveText(...)`, switch/checkbox `ToBeChecked`, a strict-mode
  timeout) and must report 3 passed, 0 failed; Gpx.Testing must resolve to the feed version (`--no-uitests` skips this).

After all runs it compares the restored package hashes, resolved versions, publish file list and warnings across runs (verdicts), and
the app restore graph and AOT executable hash (info). Before the first run the .NET verifier writes `feed-inventory.txt` (every native
asset and `buildTransitive` file per package, package hashes) and stops with exit 2 when a package in the feed lacks the RID's native
assets. Exit codes: 0 all passed, 1 a step or check failed, 2 usage/setup error, 3 disk gate (default 30 GiB free, `--min-free-gib`).

**Equivalence and negative controls (lane N3, macOS arm64, feed = pack `results/N3/pack-20261206T103727Z`, snapshot hashes
`results/N3/feed-snapshot-sha256.txt`):** `verify-consumer.sh --runs 2` and `verify-consumer.cs --runs 2` on the same feed: both OK,
**89/89 verdict keys identical** (`results/N3/gate-compare.txt`; runs `results/N3/gate-bash`, `results/N3/gate-net`). A feed without
Gpx.Testing fails in both (6 failures, 43/43 identical verdicts: `results/N3/neg-noTesting-compare.txt`). An app that references
Gpx.Testing (`--negative-app-package Gpx.Testing`) fails "app restore graph … has no Gpx.DevTools / Gpx.Testing"
(`results/N3/neg-appRefsTesting-net`); its AOT binary is still clean because the unused package is trimmed, which is why the restore
graph check exists.

Latest bash result before that (round 2, N2): `results/N2/consumer-20261206T095952Z/summary.txt`. Known noise, listed and not failed:
`dsymutil` prints one uncoded "skipping debug map object with duplicate name" warning about an object inside Microsoft's NativeAOT runtime
archive. The AOT executable itself is not byte-identical across runs (each run has a different work directory); reported as info.

### Paths with spaces

- **Windows:** supported by design (ProcessStartInfo.ArgumentList, quoted nuget.config values); the first VM run uses a work path with a
  space on purpose.
- **macOS/Linux:** Native AOT cannot build from a path containing whitespace with ILCompiler 11.0.0: its Unix targets pass the
  `NativeLibrary` items and the runtime's own `.a` archives to clang unquoted, and MSBuild Exec probes (`command -v clang`) break with a
  TMPDIR containing spaces. This is .NET behaviour, not Gpx; the .NET verifier refuses such a `--work` with exit 2.
  Evidence: `results/N3/spaces-probe/README.txt`, `results/N3/smoke-net-1/`.

### Feed portability: pack on macOS, verify anywhere

`packaging/pack.sh` runs on macOS only: it builds the Gpx.Platform.Mac native shim with `xcrun clang` and the Metal shader. The feed it
writes is the one every host uses; the other natives are official prebuilt wgpu-native assets fetched for all three RIDs. What the feed
carries per RID (`feed-inventory.txt` of every .NET verifier run):

| RID | Natives in the feed | Packed where |
|---|---|---|
| osx-arm64 | Gpx.Platform.Mac: `libgpx_native.dylib` + `.a`; Gpx.Renderer.Wgpu: `libwgpu_native.dylib` + `.a` | macOS (shim built by pack.sh) |
| win-x64 | Gpx.Renderer.Wgpu: `runtimes/win-x64/native/wgpu_native.dll` (Gpx.Platform.Windows is managed only) | macOS feed is complete for win-x64 |
| linux-x64 | Gpx.Renderer.Wgpu: `runtimes/linux-x64/native/libwgpu_native.so` (Gpx.Platform.Linux is managed only) | macOS feed is complete for linux-x64 |
| osx-x64, win-arm64, linux-arm64 | none | not shipped; the verifier stops with exit 2 |

The Gpx.Platform.Mac package is referenced by the consumer app on every OS (one project for all three); its `buildTransitive` targets act
only for osx RIDs, so it restores and compiles on Windows/Linux. The official `wgpu_native.dll` imports `VCRUNTIME140.dll` (Visual C++
2015-2022 runtime), so a win-x64 app that uses the wgpu renderer needs that runtime on the machine; the Windows run checks it
("wgpu-native DLL imports resolve on this host").

### Running it on Windows or Linux

Copy three things, nothing else: the feed (`artifacts/packages/*.nupkg`), `packaging/verify-consumer.cs` and `packaging/consumer/` (keep
`consumer/` next to `verify-consumer.cs`). The host needs only the .NET 11.0.100 SDK (Windows: plus the MSVC build tools Native AOT
needs; Linux: clang + zlib dev for Native AOT) and access to nuget.org (runtime packs and ILCompiler). Outside a checkout `--feed` and
`--work` are required; the SDK defaults to the one running the verifier; forbidden paths default to the verifier's folder and the feed.

```bat
"C:\Program Files\dotnet\dotnet.exe" run --file "C:\Users\testuser\gpx n3\verifier\verify-consumer.cs" --artifacts-path "C:\Users\testuser\gpx n3\vbuild" -- --feed "C:\Users\testuser\gpx n3\feed" --work "C:\Users\testuser\gpx n3\work" --results "C:\Users\testuser\gpx n3\results" --runs 2 --min-free-gib 15 --clean-work
```

```sh
dotnet run --file ~/gpx-n3/verifier/verify-consumer.cs --artifacts-path ~/gpx-n3/vbuild -- --feed ~/gpx-n3/feed --work ~/gpx-n3/work --results ~/gpx-n3/results --runs 2
```

From SSH (Windows session 0, Linux without DISPLAY) the window self-tests are recorded as skipped; run it from the logged-on console /
desktop session to get them. `dotnet run` returns the verifier's exit code. `--artifacts-path` keeps the verifier's own build output next to
the copy (otherwise it goes to the temp folder). `--clean-work` deletes each run directory after its results are copied (about 1.3 GB per run on macOS).

## Using the packages in an app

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

`dotnet publish -c Release -r osx-arm64 -p:PublishAot=true` then gives one executable that links only system libraries. A `.app`
bundle and DMG from packages are not covered here (`./gx package` does that for the in-tree examples).

## Open decisions

Full list, split into Jens's decisions and engineering gates for the library and the desktop-app track: [RELEASE-TRACKS.md](RELEASE-TRACKS.md).
NuGet author signing, Apple Developer ID / notarization and Windows Authenticode are **not** needed for anything on this page.


- **Licence (Jens):** the packages carry no licence expression and no licence file, because no licence has been chosen. Until then they
  grant nobody any rights and should not leave this machine.
- **Copyright metadata (Jens/root):** `Directory.Build.props` sets `Copyright (c) 2026 Jens van Zutphen`, which every package's
  `<copyright>` and every assembly carries. The leak scan does not treat it as a leak, since it is set on purpose; confirm it is wanted
  in package metadata.

## Files

- [`packaging/pack.sh`](../packaging/pack.sh), [`packaging/verify-packages.sh`](../packaging/verify-packages.sh),
  [`packaging/verify-consumer.sh`](../packaging/verify-consumer.sh), [`packaging/verify-consumer.cs`](../packaging/verify-consumer.cs) (.NET-only twin, lane N3)
- [`packaging/api-check.sh`](../packaging/api-check.sh), [`packaging/api-tool/`](../packaging/api-tool) (public API listing + compare),
  [`api/`](../api) (reviewed baselines), [`packaging/source-hash.sh`](../packaging/source-hash.sh) (package input hashes)
- [`packaging/nuget/Gpx.Packaging.props`](../packaging/nuget/Gpx.Packaging.props): pack settings incl. package validation (imported only with `GpxPack=true`)
- `packaging/nuget/build/*.targets`: the `buildTransitive` targets shipped in Gpx.Platform.Mac and Gpx.Renderer.Wgpu
- `packaging/nuget/readme/*.md`, `packaging/nuget/notices/*.md`: per-package README and third-party notices
- [`packaging/consumer/app`](../packaging/consumer/app): the clean-consumer app sources; [`packaging/consumer/uitests`](../packaging/consumer/uitests): its Gpx.Testing tests
