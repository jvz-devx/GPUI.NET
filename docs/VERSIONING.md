# Versioning and API compatibility

This covers how the GPUI.NET NuGet packages are versioned, what counts as a breaking change, and the
checks that guard the public API before and after the first stable release. **No stable version exists.** Local builds are
`0.1.0-local`; public prereleases use labels such as `0.1.0-preview.1`. No `0.x` package makes a compatibility promise, so there is
nothing yet to be compatible *with*; the baseline files described below are the guard until there is.

Related: [Packaging](PACKAGING.md) for the package set and scripts, and [support policy](PLATFORMS.md#support-policy) for distribution and target limits.

## Version scheme

- [Semantic Versioning 2.0](https://semver.org/): `MAJOR.MINOR.PATCH[-prerelease]`.
- **Lockstep:** every `Gpx.*` package of one build has the same version, and they depend on each other at that version. The packages
  share internal contracts (`InternalsVisibleTo` between Gpx and the platform packages, the native shim inside Gpx.Platform.Mac), so
  mixing versions is not supported. Inter-package dependencies use an exact range such as `[0.1.0-local]`.
  A direct reference to a newer `Gpx` can still restore with only NuGet warning `NU1608`.
- **Version strings** ([`packaging/version.sh`](../packaging/version.sh); `verify-consumer.cs` applies the same rules): SemVer 2.0
  `MAJOR.MINOR.PATCH[-PRERELEASE]`, no leading zeros, lower-case prerelease identifiers, no `+build` metadata (NuGet drops it from file
  names). Three kinds:

  | Kind | Examples | Packed with | Published |
  |---|---|---|---|
  | local | `0.1.0-local` (default), `0.1.0-local.2` | `packaging/pack.sh [--version X.Y.Z-local[.N]]` | never |
  | prerelease | `0.1.0-preview.1`, `0.1.0-rc.1` | `packaging/pack.sh --release --version 0.1.0-preview.1` | by the release workflow |
  | stable | `1.0.0` | `packaging/pack.sh --release --version 1.0.0` | by the release workflow |

  `pack.sh` refuses a public version without `--release`, and `--release` refuses any version containing `local`, `--no-api-check`
  and `--without-testing`, so a release is always the full API-checked set. `verify-packages.sh --release --version V` and
  `verify-consumer.cs --release --version V` check a release feed the same way. The default `0.1.0-local` comes from `<Version>` in
  `Directory.Build.props`.
- **Public prereleases:** `-preview.N` while the API still moves, `-rc.N` for a candidate of the next stable version. Numbers only
  go up, and a published version is never rebuilt with other content. The release tag is `v` + the version (`v0.1.0-preview.1`).
- **0.x:** SemVer gives 0.x no compatibility promise. The API baseline check still fails on every change so that each break is a
  visible, reviewed choice rather than an accident.
- **After the first stable release (N.0.0):** MAJOR for any breaking change, MINOR for compatible additions, PATCH for compatible fixes
  without API additions. Deprecate with `[Obsolete]` for at least one MINOR release before removing in the next MAJOR.

## What counts as breaking

Breaking for a consumer compiled against the previous version (binary) or recompiled against the new one (source):

| Change | Binary | Source | Caught by api-check |
|---|---|---|---|
| Remove or rename a public/protected type, member or package | yes | yes | yes (removed line / orphan baseline) |
| Change a member signature: parameter or return type, ref kind (`ref`/`in`/`out`/`ref readonly`), static-ness, generic arity | yes | yes | yes (removed + added line) |
| Add a parameter, even an optional one | yes | no | yes (removed + added) |
| Rename a parameter | no | yes (named arguments) | yes |
| Change a default parameter value or a `const` / enum member value (callers compiled the old value in) | behaviour | behaviour | yes |
| Add an abstract member to an unsealed public class, or a non-default member to a public interface | yes | yes | yes (flagged as breaking addition) |
| Seal a class, make a class abstract/static, struct ↔ class, change the base type, remove an interface | yes | yes | yes (changed `decl`) |
| Make a virtual member non-virtual, or a member abstract | yes | yes | yes (modifier change) |
| Narrow accessibility (public → protected/internal) | yes | yes | yes |
| Tighten a generic constraint | yes | yes | yes (`where` clause) |
| Add `required` to a member, add `[Obsolete]` as error, add `[RequiresUnreferencedCode]`/`[RequiresDynamicCode]` | no | yes / warnings | yes (listed attributes) |
| Move a type to another assembly/package without a type forwarder | yes | maybe | yes (removed from one baseline) |
| Drop a target framework, a RID's native assets, raise the minimum OS | yes | yes | no: package validation + PACKAGING.md per-RID table |
| Change behaviour (layout results, event order, defaults, threading) | n/a | n/a | no: tests and release notes |
| Change nullable annotations | no | warnings | no (not tracked, see limits) |

Compatible: new types; new non-abstract members on classes; new interface members with a default body or `static`; new enum members
(review: exhaustive `switch`es in consumer code); loosening constraints; widening accessibility. New overloads are compatible in binary
but can make existing calls ambiguous (`null` arguments, lambdas): they are listed as additions and need a look in review.

## Migration: lifecycle callbacks

`App.OnQuit`, `App.OnWindowClosed`, and `Context<T>.OnAppQuit` now return `Subscription` instead of `void`.
Rebuild consumers against the new assembly. Calls that ignore the return value still work. If you use one of these
methods as a `void` delegate, wrap the call in a lambda that discards the result. Keep the returned subscription if
you want to cancel the callback before shutdown, and dispose it on the UI thread. Registrations made through an entity
context are also cancelled when that entity is released.

If you construct a subscription with `new Subscription(onDispose)`, call `Dispose` on the thread that created it.
If cleanup starts on another thread, marshal the call back to the creating thread.

## The pre-stable guard: `api/<Assembly>.txt` + `packaging/api-check.sh`

`api/` holds one checked-in text file per packaged assembly (Gpx, Gpx.Components, Gpx.Kit, Gpx.Platform.Headless, Gpx.Platform.Mac,
Gpx.Platform.Windows, Gpx.Platform.Linux, Gpx.Renderer.Wgpu, Gpx.DevTools, Gpx.Testing): the public and protected surface, generated
from the compiled Release assembly by `packaging/api-tool` (System.Reflection.Metadata; it reads metadata only, never loads or runs the
code). Format: a type's full display name, then indented lines:

```
Gpx.Testing.UiDriver
  decl public abstract class : System.IDisposable
  ctor protected UiDriver()
  method public virtual void Dispose()
  property public abstract Gpx.App App { get; }
  property public abstract Gpx.Testing.UiTestMode Mode { get; }
  property public abstract Gpx.Window Window { get; }
```

`UiDriver`'s input, clock, clipboard and capture members are internal, so they are not listed and only the drivers in Gpx.Testing
implement them.

What is listed: public types and public / protected / protected internal nested types of those; their public, protected and protected
internal members (protected members of sealed types are skipped: nobody can reach them); type kind and modifiers (`static`, `abstract`,
`sealed`, `readonly`/`ref` struct), base type, visible interfaces (sorted; an interface another assembly declares internal is left out), generic parameters with variance and constraints; members
with modifiers (`static`, `abstract`, `virtual`, `override`, `sealed override`, `readonly`), fully qualified parameter and return types,
ref kinds, `params`, `this` (extension methods), parameter names, default values, property accessors (`get`/`set`/`init`, narrower
accessor visibility), indexers, `required`, events, `const` and enum values, and the attributes `[Obsolete]`, `[Experimental]`, `[Flags]`,
`[SetsRequiredMembers]`, `[RequiresUnreferencedCode]`, `[RequiresDynamicCode]`. Everything is sorted ordinally and formatted
invariantly, so the same assembly always gives byte-identical text.

Not tracked (limits): nullable reference annotations, other attributes, XML docs, behaviour, the internal C ABI between
Gpx.Platform.Mac and its bundled native shim (always shipped together at the same version), `InternalsVisibleTo` surfaces.

### Commands

```sh
packaging/api-check.sh                 # compare the packages in artifacts/packages with api/*.txt (exit 1 on any difference)
packaging/api-check.sh --build         # same, from a fresh Release build of src/ (no pack needed)
packaging/api-check.sh --update        # rebuild in Release, then rewrite api/*.txt; review with git diff -- api/
```

On Linux, use the SDK pinned in `global.json` or enter `nix develop` first. The update does not require the macOS SDK layout or a
package feed. On Windows, run `dotnet run --file scripts/gx.cs -- api-check --update` with the pinned SDK, or `gx.cmd api-check --update`
after bootstrap. To update from existing packages, pass `--feed DIR --update` explicitly.

The report (`results/<GPX_AGENT>/api-check-<stamp>/report.txt`) lists, per assembly, **BREAKING OR CHANGED** lines (removed types and
members, changed declarations, a changed signature shown as the old line and its replacement, new abstract members) apart from
**ADDITIONS**. A baseline without a matching assembly (a package that disappeared) is reported as breaking too. `summary.json` has the
counts; `<Assembly>.current.txt` the full current listing.

`packaging/pack.sh` runs `api-check.sh --feed` on the packages it just built and **fails the pack on any difference**, so a package with
an unreviewed API change never reaches the feed as a good build (`--no-api-check` exists for experiments and is recorded in
`record.json`).

### Workflow for a public API change (now)

1. Change the code. `pack.sh` (or `api-check.sh --build`) fails and prints the diff.
2. Decide whether the change is intended. Removals and changes are allowed before the first stable release, but they must be
   deliberate.
3. `packaging/api-check.sh --update`, then read `git diff -- api/` and keep it in the same change as the code. That diff is the API
   review record.

Verified behaviour of the check (2026-12-06): two runs on the same feed and a separate Release build gave byte-identical
listings for all 10 assemblies; a mutated baseline produced the expected classes (removed member, removed type, changed `decl`, new
abstract member flagged breaking, plain addition) and exit 1; an orphan baseline was reported as breaking:
`results/N2/apicheck-selftest-20261206T094521Z/`.

## What the version promise does not cover

### Backend SPI: internal

The contracts between Gpx and its platform and renderer packages are internal: `IPlatformBackend`, `IPlatformWindow`,
`IPlatformDispatcher`, `IPlatformAccessibility`, `IPlatformInputHandler`, `IRendererFactoryBackend`, `IRenderer` and the surface-host
types. The Gpx packages reach them through `InternalsVisibleTo`, so they can change in any release without notice. The public handles
`IPlatform` and `IRendererFactory` expose only `Name`. `Application.New` accepts only platforms from a Gpx platform package, and
`Renderers.Register` accepts only factories from a Gpx renderer package. Apps use `Window` (`RendererInfo`, `CaptureFrame()`,
`ScaleFactor`, `ViewportSize`) and the platform `Testing` helpers (`MacWindowSimulation`, `WindowsWindowSimulation`,
`LinuxWindowSimulation`, `HeadlessWindow.Simulate*`) instead of the platform window.

### `[Experimental("GPXRENDER")]`: the render data plane

`Scene`, `PrimitiveList<T>`, `PrimitiveBatch`, `PrimitiveKind`, the primitive structs, the atlas and glyph types (`AtlasKey`,
`AtlasTile`, `AtlasTextureId`, `AtlasTextureKind`, `RenderGlyphParams`), the shaping types (`FontRun`, `LineLayout`, `ShapedRun`,
`ShapedGlyph`), `IPlatformTextSystem`, `IPlatformAtlas` and the low-level `TextSystem` members are public so renderers, tests and
tools can read frames, but they are outside SemVer. They can change shape in any release. Code that names one gets diagnostic
`GPXRENDER`. Suppress it with `<NoWarn>$(NoWarn);GPXRENDER</NoWarn>` once you accept that.

The diagnostic works like `[Obsolete]`: the compiler reports it only where code names a tagged type or member (a declaration, a base
list, `new`, a tagged `TextSystem` member). Code that reaches the same types through `var`, a lambda parameter or an untagged member
(`window.Scene.Quads`, `PathBuilder.Vertices`) gets no warning, and is just as exposed to changes. No diagnostic means the build did not
name a tagged type. It does not mean the code avoids the render data plane.

## Round 4 API cleanup (record)

Round 4 removed the following from the public surface before the first stable release. The removal lines are in the `api/` history.

- Platform and renderer SPI (listed above): 16 Gpx types became internal, `SurfaceKind` among them, and so did `WgpuRenderer`.
  `IPlatform` and `IRendererFactory` lost every member except `Name`. The platform classes implement the backend contracts explicitly, so
  their SPI members (`Dispatcher`, `Windows`, `LastOpenedPlatformWindow`, `OpenWindow`, clipboard, menus) are gone from their public
  surface. Replacements: `Window.CaptureFrame()`, `Window.RendererInfo`, `App.IsMainThread`, the `Testing` helpers taking
  `Gpx.Window` (with `WindowsWindowSimulation.GetHwnd`, `LinuxWindowSimulation.IsWayland` / `GetX11Display`,
  `GetRendererFallbackReason` on both) and `HeadlessWindow.SimulateTextInsertion`.
- `Interactivity` state is read-only from outside Gpx (`{ get; internal set; }`). `AriaProperties` and `ActiveDrag` are internal,
  and element state styles share one `StyleRefinement` through `.Hover(style)`, `.Active(style)`, `.Focus(style)`,
  `.InFocus(style)` and `.FocusVisible(style)`.
- `Style` members are auto-properties instead of fields. The render data plane is tagged `GPXRENDER` (above), and `PrimitiveList<T>`
  is read-only.
- Gpx.Components nests the text actions in `TextInputActions` (action names `input::X`), renames `GridKeys` to `GridActions` and
  drops its clipboard adapter. Gpx.Kit lost its global statics. `MacWindow`, `WindowsWindow`, the DevTools inspector internals,
  the UiDriver protocol, the Wgpu renderer internals and the headless raster types (`SoftwareRaster`) are internal.

## SDK package validation

`packaging/nuget/Gpx.Packaging.props` sets `EnablePackageValidation=true` for every packed project. Without a baseline version the SDK
validates the package against itself: all compatible target frameworks and RID-specific assets must expose compatible APIs. With one
`net11.0` library per package this is a small check today; it starts to matter if a package ever gains a second TFM or
`runtimes/<rid>/lib/` assemblies. Its warnings fail `pack.sh` like any other warning. Evidence that it runs:
`results/N2/package-validation-check/pack-detailed.log` (target `RunPackageValidation`).

### `PackageValidationBaselineVersion`: only against the first stable release

`PackageValidationBaselineVersion` makes the SDK download a previously **released** package and fail on API breaks against it. It is
**deliberately unset**, and must stay unset until a stable release exists:

- Never set it to a `-local` build or any other prerelease (`0.1.0-local` is not a release, and prereleases promise nothing). The props
  refuse this: with a prerelease value, baseline validation is switched off at evaluation (so NuGet never goes looking for the package)
  and a guard target stops the pack with an explanation. Tested: `-p:PackageValidationBaselineVersion=0.1.0-local` fails with
  "PackageValidationBaselineVersion=0.1.0-local is a prerelease..." and no restore lookup
  (`results/N2/package-validation-check/pack-guard-2.log`).
- Never set it to a stable version that has not been released: the restore fails (the SDK adds a `PackageDownload` for it), and, worse,
  it queries every configured feed for that package ID.

The road from here:

1. **Now (0.x, `-local` and `-preview.N`):** `api/*.txt` + `api-check.sh` are the guard. Package validation runs without a baseline.
   Prereleases are never a baseline.
2. **First stable release (version and date: the maintainer's decision):** release from a pack whose `api-check` passed; keep the released
   `.nupkg` files (exact bytes) and the `api/*.txt` they were built with. Breaking changes up to this point are allowed; from here on
   they cost a MAJOR version.
3. **Every later revision:** set `<PackageValidationBaselineVersion>FIRST-STABLE</PackageValidationBaselineVersion>` in the packaging
   props (`packaging/nuget/Gpx.Packaging.props`) for all packages that shipped in that release (a package added later gets its own
   first stable version as its baseline). Move the baseline forward to the latest released stable version of the same MAJOR as
   releases happen. Consider `EnableStrictModeForBaselineValidation` and `ApiCompatEnableRuleCannotChangeParameterName` (parameter
   renames are source breaks; `api-check` already flags them). The baseline package is restored from the feed the release was
   published to. For an offline or private check, point `PackageValidationBaselinePath` at the archived released `.nupkg` instead.
4. **Intentional breaks in a new MAJOR:** reset the baseline to the previous MAJOR's last release, generate the suppression file with
   `-p:ApiCompatGenerateSuppressionFile=true`, review `CompatibilitySuppressions.xml` like code, and keep `api/*.txt` updated.

`api/*.txt` stays useful after stable releases: package validation only reports breaks, while the baseline diff also shows every
addition for review.
