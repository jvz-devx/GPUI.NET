# Versioning and API compatibility

How the GPUI.NET NuGet packages are versioned, what counts as a breaking change, and the checks that guard the public
API. **No stable version exists.** Local builds are `0.1.0-local`; public prereleases use labels such as
`0.1.0-preview.1`. No `0.x` package makes a compatibility promise; until one does, the baseline files below are the guard.

Related: [Packaging](PACKAGING.md) for the package set and scripts, and [support policy](PLATFORMS.md#support-policy)
for distribution and target limits.

## Version scheme

- [Semantic Versioning 2.0](https://semver.org/): `MAJOR.MINOR.PATCH[-prerelease]`.
- **Lockstep:** every `Gpx.*` package of one build has the same version and depends on the others at exactly that
  version (`[0.1.0-local]`). The packages share internal contracts (`InternalsVisibleTo` between Gpx and the platform
  packages, the native shim in Gpx.Platform.Mac), so mixing versions is not supported. NuGet can restore a direct
  reference outside the exact range with only `NU1608`. The core package's transitive build target rejects mixed
  Gpx library versions with `GPXPKG001`. Do not exclude its build assets.
- **Version strings** ([`packaging/version.sh`](../packaging/version.sh); `verify-consumer.cs` applies the same rules):
  no leading zeros, lower-case prerelease identifiers, no `+build` metadata (NuGet drops it from file names).

  | Kind | Examples | Packed with | Published |
  |---|---|---|---|
  | local | `0.1.0-local` (default), `0.1.0-local.2` | `packaging/pack.sh [--version X.Y.Z-local[.N]]` | never |
  | prerelease | `0.1.0-preview.1`, `0.1.0-rc.1` | `packaging/pack.sh --release --version 0.1.0-preview.1` | by the release workflow |
  | stable | `1.0.0` | `packaging/pack.sh --release --version 1.0.0` | by the release workflow |

  `pack.sh` refuses a public version without `--release`, and `--release` refuses a version containing `local`,
  `--no-api-check` and `--without-testing`, so a release is always the full API-checked set.
  `verify-packages.sh --release --version V` and `verify-consumer.cs --release --version V` check a release feed. The
  default `0.1.0-local` comes from `<Version>` in `Directory.Build.props`.
- **Public prereleases:** `-preview.N` while the API moves, `-rc.N` for a candidate of the next stable version. Numbers
  only go up, and a published version is never rebuilt with other content. The tag is `v` + version (`v0.1.0-preview.1`).
- **0.x:** no compatibility promise, but the API baseline check fails on every change so each break is a reviewed choice.
- **From the first stable release (N.0.0):** MAJOR for any breaking change, MINOR for compatible additions, PATCH for
  compatible fixes without API additions. Deprecate with `[Obsolete]` for at least one MINOR release before removing in
  the next MAJOR.

## What counts as breaking

For a consumer compiled against the previous version (binary) or recompiled against the new one (source):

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
| Change a nullable reference annotation on a parameter, return, property, event or field | no | warnings | yes (including nested arguments and arrays) |

Compatible in general: new types, new non-abstract and non-required members on classes, new interface members with a
default implementation, looser constraints and wider accessibility. A `static abstract` member still breaks implementers.
Review new enum members for exhaustive `switch`es in consumers. New overloads are
binary compatible but can make calls ambiguous (`null` arguments, lambdas), so review them.

## Migration: lifecycle callbacks

`App.OnQuit`, `App.OnWindowClosed` and `Context<T>.OnAppQuit` return `Subscription` instead of `void`. Rebuild
consumers. Calls that ignore the result still work; where one is used as a `void` delegate, wrap it in a lambda that
discards the result. Keep the subscription to cancel the callback before shutdown and dispose it on the UI thread.
Registrations made through an entity context are also cancelled when that entity is released. A subscription built with
`new Subscription(onDispose)` must be disposed on the thread that created it; marshal cleanup back to that thread.

## Migration: cached text results

Rebuild consumers. `TextSystem.ShapeText` now returns `IReadOnlyList<WrappedLine>`. Use `Count` instead of `Length`
and call `ToArray()` if you need to replace paragraphs. `TextLayout.Paragraphs` and `WrappedLine.WrapBoundaries` no
longer expose writable arrays through a cast.

`ShapedLine.Glyphs` and `Decorations` now return `ImmutableArray<T>`. The same applies to the experimental
`LineLayout.Runs` and `ShapedRun.Glyphs` properties and their deconstruction outputs. Indexing and `Length` still work.
Array constructors snapshot their inputs. For a record update use `run with { Glyphs = [.. glyphs] }` or
`layout with { Runs = [.. runs] }`. The cache shares these layouts across calls to `LayoutLine`, `ShapeLine` and `ShapeText`.

## The pre-stable guard: `api/<Assembly>.txt` + `packaging/api-check.sh`

`api/` holds one text file per packaged assembly (Gpx, Gpx.Components, Gpx.Desktop, Gpx.FSharp, Gpx.Kit, Gpx.Platform.Headless,
Gpx.Platform.Mac, Gpx.Platform.Windows, Gpx.Platform.Linux, Gpx.Renderer.Wgpu, Gpx.DevTools, Gpx.Testing) with its public
and protected API, generated from the Release assembly by `packaging/api-tool` (System.Reflection.Metadata; it reads
metadata only and never loads the code). Format: a type's display name, then indented lines:

```
Gpx.Testing.UiDriver
  decl public abstract class : System.IDisposable
  ctor protected UiDriver()
  method public virtual void Dispose()
  property public abstract Gpx.App App { get; }
  property public abstract Gpx.Testing.UiTestMode Mode { get; }
  property public abstract Gpx.Window Window { get; }
```

(`UiDriver`'s input, clock, clipboard and capture members are internal, so they are not listed.)

Listed: public types and their public / protected / protected internal nested types and members (protected members of
sealed types are skipped); type kind and modifiers (`static`, `abstract`, `sealed`, `readonly`/`ref` struct), base type,
visible interfaces (sorted; interfaces another assembly declares internal are left out), generic parameters with
variance and constraints; member modifiers (`static`, `abstract`, `virtual`, `override`, `sealed override`,
`readonly`), fully qualified parameter and return types, ref kinds, `params`, `this` (extension methods), parameter
names, default values, accessors (`get`/`set`/`init`, narrower accessor visibility), indexers, `required`, events,
`const` and enum values, and the attributes `[Obsolete]`, `[Experimental]`, `[Flags]`, `[SetsRequiredMembers]`,
`[RequiresUnreferencedCode]`, `[RequiresDynamicCode]`. Output is sorted ordinally and formatted invariantly, so the same
assembly always gives byte-identical text.

The listing resolves the nearest compiler nullable context. `string?` permits null, `string` does not, and
`string~` has no nullability information. The same applies inside arrays, tuples and callbacks. The listing
distinguishes `class?` and `class` constraints and includes `notnull` on otherwise unconstrained parameters.
Treat new nullable warnings as source compatibility issues for callers that build with warnings as errors.

Not tracked: flow analysis attributes such as `[NotNullWhen]`, nullability on base and implemented interface
lists, other unlisted attributes, XML docs, behaviour, the internal C ABI between Gpx.Platform.Mac
and its bundled shim (always shipped together), `InternalsVisibleTo` surfaces.

### Commands

```sh
packaging/api-check.sh                 # compare the packages in artifacts/packages with api/*.txt (exit 1 on any difference)
packaging/api-check.sh --build         # same, from a fresh Release build of src/ (no pack needed)
packaging/api-check.sh --update        # rebuild in Release, then rewrite api/*.txt; review with git diff -- api/
```

On Linux use the SDK pinned in `global.json` or `nix develop`; the update needs no macOS SDK or package feed. On Windows
run `dotnet run --file scripts/gx.cs -- api-check --update` with the pinned SDK, or `gx.cmd api-check --update` after
bootstrap. To update from existing packages, pass `--feed DIR --update`.

The report (`results/<label>/api-check-<stamp>/report.txt`, `<label>` = `$GPX_AGENT` or `N2`) lists per assembly the
**BREAKING OR CHANGED** lines (removed types and members, changed declarations, a changed signature as old and new line,
new abstract members) apart from **ADDITIONS**. A baseline without a matching assembly is reported as breaking.
`summary.json` has the counts; `<Assembly>.current.txt` the full current listing. `packaging/pack.sh` runs
`api-check.sh --feed` on its packages and **fails the pack on any difference** (`--no-api-check` is for experiments and
recorded in `record.json`).

### Workflow for a public API change (now)

1. Change the code. `pack.sh` (or `api-check.sh --build`) fails and prints the diff.
2. Decide whether the change is intended. Removals and changes are allowed before the first stable release, but must be
   deliberate.
3. Run `packaging/api-check.sh --update`, inspect `git diff -- api/`, and stage the intended baselines.
4. After review, get the staged API tree with `git write-tree --prefix=api/`. Append
   `- <tree> <reviewer> : <consumer impact and migration>` to [API-REVIEWS.md](API-REVIEWS.md).
   Commit the record with the code and baselines. Headless CI checks this exact tree even when both
   code and baselines changed. This records the decision, not an authenticated approval. Independent
   human approval requires the repository's review policy.

## What the version promise does not cover

### Backend SPI: internal

The contracts between Gpx and its platform and renderer packages are internal: `IPlatformBackend`, `IPlatformWindow`,
`IPlatformDispatcher`, `IPlatformAccessibility`, `IPlatformInputHandler`, `IRendererFactoryBackend`, `IRenderer` and
the surface-host types. They can change in any release. The public `IPlatform` and `IRendererFactory` expose only
`Name`. `Application.New` accepts only platforms from a Gpx platform package, and `Renderers.Register` only factories
from a Gpx renderer package. Apps use `Window` (`RendererInfo`, `CaptureFrame()`, `ScaleFactor`, `ViewportSize`) and
the platform `Testing` helpers (`MacWindowSimulation`, `WindowsWindowSimulation`, `LinuxWindowSimulation`,
`HeadlessWindow.Simulate*`) instead of the platform window.

### `[Experimental("GPXRENDER")]`: the render data plane

`Scene`, `PrimitiveList<T>`, `PrimitiveBatch`, `PrimitiveKind`, the primitive structs, the atlas and glyph types
(`AtlasKey`, `AtlasTile`, `AtlasTextureId`, `AtlasTextureKind`, `RenderGlyphParams`), the shaping types (`FontRun`,
`LineLayout`, `ShapedRun`, `ShapedGlyph`), `IPlatformTextSystem`, `IPlatformAtlas` and the low-level `TextSystem` members
are public so renderers, tests and tools can read frames, but they are outside SemVer and can change in any release.
Code that names one gets diagnostic `GPXRENDER`; suppress it with `<NoWarn>$(NoWarn);GPXRENDER</NoWarn>`.

Like `[Obsolete]`, the diagnostic fires only where code names a tagged type or member. Code that reaches the same types
through `var`, a lambda parameter or an untagged member (`window.Scene.Quads`, `PathBuilder.Vertices`) gets no warning
and is just as exposed. No diagnostic does not mean the code avoids the render data plane.

## Breaking changes before the first stable release

Removed from the public API before the first stable release (the removals are in the `api/` history):

- Rebuild apps that used the array overloads of `BindKeys`, `Children`, `Prompt` or `CommandPalette.Commands`.
  The collection overloads now accept `params`; existing arrays and ordinary calls with separate arguments still work.
  Update method groups that specifically require an array overload to use a forwarding lambda.
- Use `Gpx.ComponentKit.Kit.Button`, `Kit.Checkbox` and `Kit.Switch` with explicit ids instead of the former
  Gpx.Components controls. Replace `ControlTheme` and `AppControlTheme` with [Kit themes](KIT.md).
- Treat `GlobalElementId.ToString()` as opaque. A literal such as `"row-7"` now differs from `("row", 7)`.
  Re-record input fixtures that used ambiguous numeric or tuple-like names, slash or tilde. Do not construct
  accessibility action keys by joining display names.
- Platform and renderer SPI (above): 16 Gpx types became internal, `SurfaceKind` among them, and so did `WgpuRenderer`.
  `IPlatform` and `IRendererFactory` lost every member except `Name`. The platform classes implement the backend
  contracts explicitly, so `Dispatcher`, `Windows`, `LastOpenedPlatformWindow`, `OpenWindow`, clipboard and menus are
  gone from them. Replacements: `Window.CaptureFrame()`, `Window.RendererInfo`, `App.IsMainThread`, the `Testing`
  helpers taking `Gpx.Window` (with `WindowsWindowSimulation.GetHwnd`,
  `LinuxWindowSimulation.GetX11Display`, `GetRendererFallbackReason` on both) and `HeadlessWindow.SimulateTextInsertion`.
- `Interactivity` state is read-only outside Gpx (`{ get; internal set; }`). `AriaProperties` and `ActiveDrag` are
  internal. Element state styles share one `StyleRefinement` through `.Hover(style)`, `.Active(style)`, `.Focus(style)`,
  `.InFocus(style)` and `.FocusVisible(style)`.
- `Style` members are auto-properties instead of fields. The render data plane is tagged `GPXRENDER`, and
  `PrimitiveList<T>` is read-only.
- Gpx.Components nests the text actions in `TextInputActions` (action names `input::X`), renames `GridKeys` to
  `GridActions` and drops its clipboard adapter. Gpx.Kit lost its global statics. `MacWindow`, `WindowsWindow`, the
  DevTools inspector internals, the UiDriver protocol, the Wgpu renderer internals and the headless raster types
  (`SoftwareRaster`) are internal.

## SDK package validation

`packaging/nuget/Gpx.Packaging.props` sets `EnablePackageValidation=true` for every packed project. Without a baseline
version the SDK checks the package against itself: all compatible target frameworks and RID-specific assets must expose
compatible APIs. With one `net10.0` library per package this matters only once a package gains a second TFM or
`runtimes/<rid>/lib/` assemblies. Its warnings fail `pack.sh`. A detailed build log shows it as `RunPackageValidation`.

### Validation against shipped packages

`PackageValidationBaselineVersion` makes the SDK download a **released** package and fail on API breaks against it. It
is **deliberately unset** until a stable release exists:

- Never set it to a `-local` build or other prerelease. The props refuse this: baseline validation is switched off at
  evaluation (NuGet never looks for the package) and a guard target stops the pack.
  `-p:PackageValidationBaselineVersion=0.1.0-local` fails with "PackageValidationBaselineVersion=0.1.0-local is a
  prerelease..." and no restore lookup.
- Never set it to an unreleased stable version: restore fails (the SDK adds a `PackageDownload`) after querying every
  configured feed for that package ID.

Local builds, prereleases, 0.x and the first stable version of each major use the reviewed `api/*.txt` files.
Archive the exact packages and tag for each stable release. Starting at 1.0, the assembly version stays at
`MAJOR.0.0.0` within a major. The file and package versions continue to advance.

For later stable releases, `pack.sh --release` also selects the highest preceding stable tag in the same major.
A patch needs a previous tag in its own minor. Use a full checkout with all release tags. The SDK restores
each corresponding library from NuGet and compares the assemblies with parameter-name checks enabled.
Patch releases enable strict validation to reject additions as well as removals. Templates and analyzer
projects are not separate library baselines. Missing history or unavailable packages stop the pack.
The metadata tool also compares the candidate directly with the previous DLLs from the restore cache,
using the same decoder for both. This catches changes such as a return becoming nullable even if the
checked-in API files were regenerated. A patch must match. A minor can add compatible members and mark
old members obsolete with a warning. The direct comparison conservatively rejects other signature changes.
If the predecessor was distributed only as a GitHub Release, provide those exact packages on a trusted
restore source. Do not create a replacement baseline by repacking a tag.

Run `bash packaging/upgrade-test/check.sh` to exercise this policy offline. It compiles a consumer against
a temporary 1.0.0, runs that binary with a 1.0.1 library, and confirms that the SDK rejects both a patch
addition and a minor removal while accepting a minor addition. No packages leave the temporary directory.
