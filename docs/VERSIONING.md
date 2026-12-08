# Versioning and API compatibility

This covers how the GPUI.NET NuGet packages are versioned, what counts as a breaking change, and the
checks that guard the public API before and after the first stable release. **Nothing is released.** Every package built today is a
`0.x` prerelease with a `-local` suffix (`0.1.0-local`), lives in a local folder feed, and makes no compatibility promise. No stable
version exists, so there is nothing yet to be compatible *with*; the baseline files described below are the guard until there is.

Related: [Packaging](PACKAGING.md) for the package set and scripts, and [Support policy](SUPPORT-POLICY.md) for distribution and target limits.

## Version scheme

- [Semantic Versioning 2.0](https://semver.org/): `MAJOR.MINOR.PATCH[-prerelease]`.
- **Lockstep:** every `Gpx.*` package of one build has the same version, and they depend on each other at that version. The packages
  share internal contracts (`InternalsVisibleTo` between Gpx and the platform packages, the native shim inside Gpx.Platform.Mac), so
  mixing versions is not supported. Inter-package dependencies use an exact range such as `[0.1.0-local]`.
  A direct reference to a newer `Gpx` can still restore with only NuGet warning `NU1608`.
- **Local builds:** `packaging/pack.sh` refuses any version without `-local` (`0.1.0-local`, `0.1.0-local.2`, ...).
  `verify-consumer.sh` refuses them too. A public prerelease label (for example `-preview.1`) and the first stable version number are
  release decisions, not something these scripts pick.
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
  decl public abstract class
  ctor protected UiDriver()
  method public abstract Gpx.RgbaImage Capture()
  property public abstract Gpx.App App { get; }
```

What is listed: public types and public / protected / protected internal nested types of those; their public, protected and protected
internal members (protected members of sealed types are skipped: nobody can reach them); type kind and modifiers (`static`, `abstract`,
`sealed`, `readonly`/`ref` struct), base type, visible interfaces (sorted), generic parameters with variance and constraints; members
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

1. **Now (0.x, `-local`):** `api/*.txt` + `api-check.sh` are the guard. Package validation runs without a baseline.
2. **First stable release (version and date: Jens's decision):** release from a pack whose `api-check` passed; keep the released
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

## R6 Platform Migration

- To select the CPU renderer in `WindowOptions`, use `RendererPreference.Software`. The existing `GPX_RENDERER` and named-renderer aliases still work.
- Import `Gpx.Platform.Mac.Testing` or `Gpx.Platform.Windows.Testing` for the window `Simulate*` extension methods. On Windows, replace writes to `SimulatedModifiers` before a key event with `SimulateVirtualKey(..., modifiers: value)`. The override applies only to that simulated key event.
- Use `PumpEvents()` on Linux, macOS, and Windows to process pending events. It replaces the Windows `PumpMessages(...)` method; there is no public count or batch-limit parameter. The macOS `PumpEvents(double seconds)` timed overload remains available.
- The Linux DBus and desktop portal implementation types are no longer public. Use the platform clipboard and file picker APIs for those operations, or a separate DBus client for raw messages and portal calls.
- `WgpuContext.Acquire`, `Release`, `References`, and `Current` are internal. Use renderer and render target APIs to own GPU resources rather than managing the shared context directly.
- Catch `Gpx.Platform.Linux.PortalNotFoundException` instead of `Gpx.Platform.Linux.DBus.PortalNotFoundException` when a Linux file picker is unavailable.
- Replace `MacDiagnostics.Post*` with `MacWindowSimulation.Post*` from `Gpx.Platform.Mac.Testing`. The arguments are unchanged.

## R7 Async Migration

- Await `BackgroundExecutor.Run(async () => { ... })` once for work with no result. The new `Run(Func<Task>)` overload waits for the async delegate to finish instead of returning a nested task.
- Keep UI listeners and observers synchronous. Start async work with `cx.Spawn` and apply its result in a separate synchronous `Update`. Cast throw-only lambdas to the matching `Action<...>` if the compiler selects a guard overload.
- Use `cx.Spawn(async (weak, app) => ...)` for entity-scoped work, or explicitly call `((App)cx).Spawn(async app => ...)` for app-scoped work. Typed window updates receive `(view, window, cx)`; cast to `AnyWindowHandle` to update without a typed view.
- Headless tests throw the first Spawn fault at the next pump. Set `TestAppContext.FailOnSpawnFault = false` before starting work whose fault the test explicitly handles or inspects.
- On entity release or app quit, pending Gpx timer and `BackgroundExecutor.Run` awaits throw `OperationCanceledException` inside the Spawn so `finally` and `using` cleanup can run. In retry loops, check `SpawnToken` before retrying instead of swallowing cancellation in a catch-all handler.

## R7 Platform Migration

- On Linux, replace `OpenX11Window` and `LastOpenedWindow` with `OpenWindow` and `LastOpenedPlatformWindow`. Use `Displays` instead of `DisplayInfos`, and `InputMethod` for IME diagnostics. The X11 input, cursor, drag-and-drop, bidi and renderer helpers are internal. For native renderer interop, read `IPlatformWindow.Surface`; its Xlib variant carries the display and window handles.
- The Windows GDI renderer, present gate and input counters are internal. Use `RendererPreference.Software` to select software rendering and `RendererInfo` to inspect the result. Raw `SendMessage` and `MakeLParam` are internal. For synthetic keys or pointer input, use `WindowsWindowSimulation` from `Gpx.Platform.Windows.Testing`.
- Catch `Gpx.Platform.Windows.WindowsApiException` instead of `Gpx.Platform.Windows.Interop.WindowsApiException`. `Operation` and `HResult32` are unchanged.
- `MacWindow.SendPromptKey` and `SendSystemWindowTabAction` are internal. Use `MacWindowSimulation` from `Gpx.Platform.Mac.Testing` for synthetic keys or pointer input, and the normal platform menu and prompt APIs for app behavior.
- `CommitComposition` has a default implementation on `IPlatformInputHandler`, `IElementInputHandler` and `IEntityInputHandler<T>`. Existing handlers still compile and fall back to `ReplaceTextInRange`. With that fallback, a `TextEditModel`-backed handler on Wayland adds an extra undo step when an ASCII commit ends a composition (and may merge with following typing). To preserve single-step undo, forward `CommitComposition` on the handler interface your app implements (and call your change notification if your view notifies after `ReplaceTextInRange`):
  - `IEntityInputHandler<TSelf>` view: `public void CommitComposition(Utf16Range? replacementRange, string text, bool followsPreeditRemoval, Window window, Context<MyView> cx) => Model.CommitComposition(replacementRange, text, followsPreeditRemoval);`
  - `IElementInputHandler`: `public void CommitComposition(Utf16Range? replacementRange, string text, bool followsPreeditRemoval, Window window, App cx) => Model.CommitComposition(replacementRange, text, followsPreeditRemoval);`
  - `IPlatformInputHandler` (custom platform handler): `public void CommitComposition(Utf16Range? replacementRange, string text, bool followsPreeditRemoval = false) => Model.CommitComposition(replacementRange, text, followsPreeditRemoval);`

## R7 Package Versions

Update `Gpx` and any `Gpx.*` packages in your app together. The core assembly's friend grants are listed in `src/Gpx/Gpx.csproj`.

## R8 Platform & API Migration

- Read `IPlatformWindow.FallbackReason` for renderer fallback details on X11, Wayland, Windows, and macOS. This replaces the per-backend `RendererFallbackReason` and fallback text in `RendererInfo.Driver`. An explicit software choice, via `RendererPreference.Software` or a software environment override, leaves the reason `null` because the window uses the requested renderer.
- Use `LastOpenedPlatformWindow` on `LinuxPlatform`, `WindowsPlatform`, and `MacPlatform`. It returns `IPlatformWindow?`; on Windows this replaces `LastOpenedWindow`. Cast a non-null result to `(WindowsWindow)` only if you need Windows-specific members. Read `IPlatformWindow.Surface` for native handles rather than casting to `X11Window`, which is now internal.
- Replace `LinuxWindowDiagnostics` with `Gpx.Platform.Linux.Testing.LinuxWindowSimulation` for synthetic input and frame metrics. `CaptureFromServer` can read back X11 pixels; it returns null on Wayland.
- On macOS, frame statistics getters now return `FrameStatistics` instead of `Native.FrameStats`. `NativeCounters`, `MacPlatform.DebugCounters`, and `MacDiagnostics.Counters` are gone. Tests can use `Gpx.Platform.Mac.Testing.MacTestDiagnostics.Counters()`, which returns a read-only `MacCounterSnapshot`.
- macOS test hooks `DescribeChrome`, `DescribePrompt`, `ClickPromptButton`, `PerformTitlebarAction`, `AccessibilityElementHandle`, `CharacterPaletteHandler`, `DescribeCursor`, `DescribeFocus`, `DescribeMenus`, `DescribePathPrompt`, and `PerformMenuItem` are now internal. Use `DecodeImage` and `RasterizeSvg` on the platform instance instead of the static `MacPlatform.Decode` and `MacPlatform.Svg` aliases.
- Rename `IPlatform.OnDisplaysChanged` to `IPlatform.OnDisplaysChange` in implementations and call sites. Register through `IPlatform` on macOS, for example `((IPlatform)mac).OnDisplaysChange(callback)`.
- Replace writes to `ControlTheme.Current` with `cx.SetControlTheme(theme)` on each app that needs an override. Read effective control colors with `ControlTheme.For(cx)`.
