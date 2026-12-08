# Release tracks: NuGet libraries vs desktop apps

> Historical record from December 6, 2026. Not maintained; see the [support policy](../SUPPORT-POLICY.md).

Owner: lane N2 (packaging). **Nothing is released and nothing here says GPUI.NET is ready for a release.** This page separates the two
ways GPUI.NET could ever be distributed, lists what each needs first, and marks which items are **decisions for Jens** and which are
**engineering gates** that work can close. The status column only reports local evidence from this checkout.

The two tracks are independent. Code signing and notarization of desktop apps are distribution decisions for the app track; they are
**not** prerequisites for building, checking or locally consuming the NuGet packages (including Native AOT consumer tests).

| | NuGet library track | Desktop app track |
|---|---|---|
| What ships | `Gpx`, `Gpx.Components`, `Gpx.Kit`, `Gpx.Platform.*`, `Gpx.Renderer.Wgpu`, `Gpx.DevTools` (Debug-only), `Gpx.Testing` (test-only) as `.nupkg` | finished programs: Workbench (or another example) as `.app`/DMG, `.exe`/installer, Linux binary/archive |
| Who runs the code | developers, inside their own apps; they build, sign and ship those apps themselves | end users, directly |
| Artifact signing | optional NuGet author signing (see below) | Apple Developer ID + notarization (macOS), Authenticode (Windows) are what OS trust prompts look at |
| Local today | 10 packages `0.1.0-local` in `artifacts/packages`, verified on osx-arm64 (PACKAGING.md) | `./gx package` makes an ad-hoc-signed `.app` + DMG on macOS (DEV-LOOP.md); no Windows/Linux app packaging |

## NuGet library track

### Facts that shape it

- Package signing: nuget.org accepts an unsigned package from an account that has not registered an author signing certificate and
  where no required signer is configured. Registering a certificate makes signed uploads mandatory for that account's packages from
  then on ([Microsoft: what happens when you register a certificate](https://learn.microsoft.com/en-us/nuget/nuget-org/package-signing-certificates#what-happens-when-you-register-a-certificate)).
  nuget.org adds its own repository signature to every package it accepts.
- [Trusted Publishing](https://learn.microsoft.com/en-us/nuget/nuget-org/trusted-publishing) is a way to authenticate the **upload**
  from CI without a long-lived API key. It does not sign the package.
- The native libraries inside the packages (the Mac shim dylib/static lib, the official wgpu-native libraries) end up inside the
  consumer's app, which the consumer signs when they distribute it. A Native AOT publish on macOS links both statically into one
  executable (PACKAGING.md).
- This lane assumes no package ownership, no reserved ID prefix and no certificate. Nothing is uploaded or registered.

### Decisions for Jens (none taken)

| # | Decision | Why it blocks a public release |
|---|---|---|
| L1 | Licence for GPUI.NET's own code (SPDX expression + LICENSE file) | packages currently carry no licence and grant nobody any rights |
| L2 | Copyright / authors metadata (today: "Copyright (c) 2026 Jens van Zutphen", authors "Gpx contributors") | lands in every nuspec and assembly |
| L3 | Package IDs (`Gpx.*` may collide with existing IDs on a public feed), optional ID prefix reservation | IDs cannot be renamed after publishing |
| L4 | Where to publish (nuget.org or a private feed) and which account owns the packages | upload target, ownership |
| L5 | Upload authentication: API key or Trusted Publishing | needs an account and CI decision |
| L6 | Author signing: none (allowed, see above) or a registered certificate | registering one makes signing mandatory for all future uploads |
| L7 | Version plan: public prerelease label, first stable version, support window | VERSIONING.md workflow starts at the first stable |
| L8 | Supported OS/RID matrix to claim (osx-arm64 only verified today) | claims in README/nuspec |
| L9 | Public source repository (enables SourceLink and repository metadata) | packages deliberately carry neither today |

### Engineering gates

| # | Gate | Status (local evidence) |
|---|---|---|
| E1 | Deterministic pack, 0 warnings, all expected packages | done for the current tree: 10/10, byte-identical across two packs (PACKAGING.md, `results/N2/`) |
| E2 | Package content + leak check (`verify-packages.sh`) incl. dev/test-only isolation | done: 0 failures (`results/N2/verify-packages-*`) |
| E3 | Public API baseline guard (`api/*.txt`, `api-check.sh`, run by `pack.sh`) | done; review discipline needed on every API change (VERSIONING.md) |
| E4 | SDK package validation (`EnablePackageValidation`) | on, without a baseline version |
| E5 | `PackageValidationBaselineVersion` = first stable release | open: only possible after a stable release exists (L7) |
| E6 | Clean-consumer check per claimed RID (JIT + Native AOT, from the packages, twice from scratch) | osx-arm64 done; **win-x64 and linux-x64 not run** (needs a host run scheduled by root); osx-x64/arm64 Linux/Windows not shipped |
| E7 | Third-party notices complete for every package that carries native code; root THIRD_PARTY_NOTICES.md reviewed | present for Gpx.Platform.Mac and Gpx.Renderer.Wgpu (incl. wgpu crate inventory); needs a review once L1 is decided |
| E8 | Licence metadata in nuspec + LICENSE in packages; `verify-packages.sh` flipped from "no licence" to "expected licence" | blocked on L1 |
| E9 | A release mode for `pack.sh` (today it refuses any version without `-local` on purpose) | open; to be added only after L4/L7 |
| E10 | Symbols policy (embedded PDB today, no `.snupkg`) and SourceLink | open; SourceLink needs L9 |
| E11 | README per package with honest status and per-RID claims; parity statements backed by docs/API-MAPPING.md evidence | READMEs say "local prerelease, not a 1.0"; to be rewritten for a release |

## Desktop app track

### Decisions for Jens (none taken)

| # | Decision | Notes |
|---|---|---|
| A1 | Whether to distribute any app binaries at all (Workbench, examples), and under which licence (L1) | separate from publishing libraries |
| A2 | macOS: Apple Developer Program membership, a Developer ID Application certificate, notarization + stapling | without them, a downloaded app is blocked by Gatekeeper; today's bundles are ad-hoc signed only |
| A3 | Windows: Authenticode signing (certificate or signing service; OV vs EV affects SmartScreen reputation) | today: no Windows app packaging at all |
| A4 | Linux: distribution format (tarball, AppImage, Flatpak, distro packages) and checksums/GPG signatures | today: none |
| A5 | Installer / container formats per OS (DMG exists; MSI/MSIX/installer EXE; Linux formats) | |
| A6 | Update policy: no updates, manual download, or an auto-updater (and how updates are signed) | none exists |
| A7 | Distribution channel (website, GitHub releases, stores) and support matrix (OS versions; Linux is X11 only, Wayland not implemented) | |
| A8 | Crash reporting / telemetry policy (today: none) | |

### Engineering gates

| # | Gate | Status (local evidence) |
|---|---|---|
| G1 | Release builds contain no dev/test-only code (DevTools, Gpx.Testing) | checked for the clean-consumer AOT binary (N2) and Workbench (lane T, `results/T/aot-checks.txt`) |
| G2 | One native executable, system libraries only, per OS | macOS: done for packaged examples (`./gx package`, consumer `otool -L`); Windows/Linux: not done |
| G3 | Hardened runtime + entitlements reviewed (macOS), notarization dry run | open; needs A2 for the real run |
| G4 | Smoke test of the packaged artifact on each OS (`./gx smoke` on macOS) | macOS only |
| G5 | Notices bundled inside the app (wgpu-native and its crates when wgpu is linked) | open: the `.app` does not carry a notices file yet |
| G6 | Windows app packaging script (exe + notices, optional installer) and Linux packaging script | open |
| G7 | Reproducibility of app artifacts (content hash with signature/UUID normalised) | macOS: `./gx milestone verify` compares normalised hashes (DEV-LOOP.md) |

## How the tracks share work

Both tracks need the licence (L1/A1), the notices review (E7/G5) and honest parity evidence. Neither needs the other's signing: a
NuGet release does not need Developer ID, notarization or Authenticode, and an app release does not need NuGet author signing. The
local checks (`pack.sh`, `verify-packages.sh`, `verify-consumer.sh`, `api-check.sh`) need no account, certificate or network access
beyond nuget.org restores for Microsoft's runtime packs.
