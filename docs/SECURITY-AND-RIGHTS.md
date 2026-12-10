# Security and rights

This review covers the local source, build declarations, cached native archives and existing package manifests as inspected on 6 December 2026. It used static checks and earlier project test results. No third-party penetration test or fuzzing campaign was part of the review.

## Build inputs and provenance

The checkout pins SDK `11.0.100`, disables roll-forward and disallows prerelease SDKs. The macOS bootstrap verifies the Microsoft SDK archive with SHA-512 before extraction. The local provenance record reports a matching hash and the Microsoft team identifier `UBF8T346G9`. The current executable reports that identifier too. The original SDK archive was deleted after extraction. Windows bootstrap also checks the SHA-512 of a newly downloaded x64 SDK. Existing installations are selected by version. The shell bootstrap can reuse a local SDK without a hash receipt. None of these entry points independently validates a publisher signature each time it runs. [SDK selection](../global.json) · [Mac SDK pin](../scripts/sdk-pin.env) · [Windows bootstrap](../gx.ps1).

The wgpu fetchers check a newly downloaded release ZIP against a pinned SHA-256 before extraction. All three locally cached archives for `v29.0.1.1` matched their pins for `osx-arm64`, `win-x64` and `linux-x64`. Their extracted files matched the corresponding archive contents. On reuse, the shell fetcher trusts its receipt. The Windows fetcher also checks for the DLL. Neither routinely rehashes the extracted libraries. Archive checks depend on the integrity of the checkout pins. [Shell fetcher](../native/wgpu/fetch.sh) · [Cross-platform driver](../scripts/gx.cs).

## Dependencies and rights

The 53 project files contained zero explicit NuGet `PackageReference` items. The Windows ABI checker has one tool-only `PackageDownload` for Microsoft's Win32 metadata, pinned to `71.0.45-preview`. Restore can still need Microsoft's SDK, targeting, runtime and AOT packs. The ten inspected local package manifests named only sibling Gpx packages as dependencies. Two packages carry native code: the Mac platform shim and the wgpu renderer. The latter packages official wgpu libraries. No inspected package contained a separate copy of the optional OS libraries listed in the notices. [Packaging declarations](../packaging/nuget/Gpx.Packaging.props) · [Package contents](PACKAGING.md).

At the time of the audit, the working checkout contained copies of two upstream C headers and one WebGPU schema. They matched all three pinned archives after normalizing CRLF. Those copies have since been removed. The headers now come from the SHA-256-pinned wgpu-native release archive that `native/wgpu/fetch.sh` extracts. The audit found the expected BSD-3-Clause headers and third-party licence texts. It found no vendored GPUI or AccessKit implementation tree, unexpected upstream copyright header in project implementation files, or copied implementation identified by a GPL, LGPL or MPL marker. A filename and text scan cannot establish authorship of unmarked code. The upstream GPUI revision used for behavioral reference was `7c643f4538453dab53a963456a0eed06f12fc8c2`. [Third-party notices](../THIRD_PARTY_NOTICES.md).

The project is licensed under the [MIT License](../LICENSE), Copyright (c) 2026 jvz-devx. Every packed `Gpx.*` package declares the `MIT` licence expression, carries the licence text as `LICENSE.txt` and the repository's [third-party notices](../THIRD_PARTY_NOTICES.md) as `THIRD_PARTY_NOTICES.md`, and names the public repository. `packaging/verify-packages.sh` checks each of these and that `LICENSE.txt` matches the root file. Packages with native code also keep their per-package `THIRD-PARTY-NOTICES.md`. [Packaging](PACKAGING.md).

An earlier audit found that the macOS app bundle template and six local app bundles carried an MIT label before a licence had been chosen. That label was removed and the six stale bundles under `artifacts/gx/package/` were deleted. The [bundle template](../packaging/Info.plist.in) now states the chosen licence and copyright, and any [packaging script](../scripts/gx/package.sh) app build picks it up.

Assemblies and packages carry the author `jvz-devx` and the copyright line above. Source files have no per-file licence headers; the root licence covers them. Whether to add such headers remains a maintainer decision. See the [support policy](PLATFORMS.md#support-policy).

## Upstream provenance scan (QA item P2)

On 9 December 2026 the project ran a text-similarity scan against GPUI at commit `7c643f4538453dab53a963456a0eed06f12fc8c2`, reviewed each hit by hand and cleaned up what it found. That completes item P2 of the QA checklist (similarity scan, then manual review of hits) with one gap: the project ran it itself, so it is not the independent review the item asked for.

The scan compared 770 local `.cs`, `.m`, `.h`, `.c`, `.metal` and `.wgsl` files with 411 `.rs`, `.metal`, `.wgsl` and `.hlsl` files from 15 upstream crates: `gpui`, the `gpui_*` platform, renderer and helper crates, and `ui`. It skipped build output and the vendored wgpu headers. It ran two checks:

| Check | Before cleanup | After cleanup |
|---|---|---|
| Comments: runs of 8 consecutive words also found in an upstream comment | 37 runs in 9 files | 0 |
| String literals of 25 or more characters that occur verbatim upstream | 21 | 11, all D-Bus names and object paths |

The 11 remaining strings are `org.freedesktop.DBus.Properties`, `org.freedesktop.UPower.PowerProfiles`, `/org/freedesktop/UPower/PowerProfiles`, `/net/hadess/PowerProfiles` and `org.gnome.desktop.interface`, repeated across the power-profile client, the AT-SPI bridge and the Linux tests. They name external interfaces and have to match. MIME types, cursor names and font names are interface facts in the same way and were left alone.

The cleanup rewrote the matching comments from what the local code does. It replaced error messages that matched upstream text (key-context predicates, clipboard read errors, unsupported popups, the missing file-chooser portal), updated the tests and docs that quoted them, and renamed one Linux test whose name cited "upstream's message". It also replaced test inputs that matched upstream tests: keymap contexts and predicates in `Gpx.Input.Tests`, and the foreign-clipboard text in `MacClipboardTests`. The string check cannot see those inputs because they are shorter than 25 characters; they were found by reading the tests, and each replacement was checked with a fixed-string count against the upstream tree. The "clean-room" label was dropped from file headers and docs, except for the UAX #9 bidi code, which was written from the Unicode specification.

A separate line comparison covered the shaders, which were not changed:

- `native/shaders/gpx.metal` has 5 of its 260 lines of 20 or more characters in common with upstream `shaders.metal`: the include, `using namespace metal;` and three `float4 position [[position]];` declarations.
- `src/Gpx.Renderer.Wgpu/Shaders/gpx.wgsl` has 4 of 290 in common with upstream `shaders.wgsl`: two `@builtin(position)` declarations and two rows of the Oklab matrix.
- The Metal file shares entry-point names such as `quad_fragment` and `shadow_fragment` with upstream, and the WGSL file shares `vs_quad`, `fs_quad` and the other `vs_`/`fs_` names. Both share the helper names `srgb_to_linear` and `linear_to_srgb`, and the WGSL file shares `srgb_to_oklab` and `oklab_to_srgb` with upstream's HLSL.
- Their shared numeric constants are the published Oklab matrices and the standard sRGB transfer and luma coefficients (see [Third-party notices](../THIRD_PARTY_NOTICES.md)).

What the scan cannot show:

- It compares text, not structure. A close Rust-to-C# translation keeps the control flow and changes every token, so it leaves no comment or string match. For example, `KeyContext.cs` parses binding predicates by precedence climbing and says that it follows `context.rs`. The scan cannot tell an independent design from a line-by-line translation there, and the same holds for every file that names the upstream function it mirrors.
- A comment paraphrased with a few words changed in each 8-word run goes unnoticed.
- Strings under 25 characters or with escape sequences, strings built at run time, and Markdown docs are not compared.
- Only the 15 crates above at one commit were compared. GPUI Kit, shadcn/ui, AccessKit and the at-spi2 sources were not scanned.

## Runtime behavior

| Area | Behavior and limits |
|---|---|
| Secure fields | Mark a custom field with `AriaSecure()` and identify its focused input handler as secure where applicable. The accessibility tree stores the grapheme count and omits the value. The built-in secure text field masks its display and disables copy and cut. The window recorder redacts text-producing keystrokes and committed or composing text even with `IncludeText`. Shortcuts can remain visible. Replay of redacted secure input requires an explicit `ReplayOptions.SecureTextPlaceholder`, repeated by recorded UTF-16 length. Applications still hold the original input in their own model. [Recorder](../src/Gpx/Input/Recording.cs) · [Replay](../src/Gpx.Platform.Headless/TestAppContext.Input.cs). |
| Platform accessibility | The Mac bridge exposes a secure AX text field. The key window requests Carbon secure event input while a secure handler has focus and releases it on blur, resign, close or disposal. UIA reports `IsPassword` and masks text and value reads. AT-SPI exposes the password-text role with bullets and omits EditableText for secure fields. Screen-reader behavior still needs human validation. [Accessibility](ACCESSIBILITY.md) · [Mac focus handling](../src/Gpx.Platform.Mac/MacWindow.SecureInput.cs). |
| Linux image decoding | The PNG, JPEG, GIF, WebP and SVG paths check dimensions before allocating the output. Each dimension is capped at 32,768 and the image at 33,554,432 pixels. GIF and animated WebP also cap decoded frames at 4,096 and their cumulative full-frame bytes at 256 MiB. These limits cover the checked buffers. Native codec internals and total process memory have no equivalent bound established by this review. [Image limits](../src/Gpx.Platform.Linux/Imaging/PngDecoder.cs) · [WebP decoder](../src/Gpx.Platform.Linux/Imaging/WebPDecoder.cs). |
| Native calls | The Windows UIA provider and OLE drop-target guards translate handled failures to HRESULTs. They validate common invalid arguments and protect out-parameter writes. Native callers still must supply valid pointers. Before presentation, the wgpu renderer checks device status, platform preconditions and supported surface configuration. Windows checks window and session state and can fall back to software GDI. A session or driver can change after a check. [UIA boundary](../src/Gpx.Platform.Windows/Accessibility/UiaBoundary.cs) · [wgpu presentation](WGPU.md). |
| Opening files | `App.OpenWithSystem(path)` rejects an empty path. macOS passes `--` and the path as separate arguments to `/usr/bin/open`. Linux supplies one argument to `xdg-open` with shell execution off, without an option terminator. Windows passes the file separately to `ShellExecuteW` with the open verb and null parameters. The OS or opener chooses the application. This API does not enforce an allowlist of files or URI schemes. [Mac launcher](../src/Gpx.Platform.Mac/MacPlatform.OpenWithSystem.cs) · [Linux launcher](../src/Gpx.Platform.Linux/XdgOpen.cs) · [Windows launcher](../src/Gpx.Platform.Windows/ShellOpen.cs). |
| Desktop tests | The test driver sets `GPX_NO_ACTIVATE=1` and a private pasteboard name. Mac tests use named pasteboards for general and Find contents, Windows uses a process-private store, and the Linux AT-SPI edit tests use a fake bus and in-memory clipboard. A real X11 selection or an external file opener can affect the desktop. Private clipboard evidence covers only the configured test path. [Test driver](../scripts/gx.cs) · [Mac window tests](WINDOW-CHROME.md). |

## Audit limits and documentation checks

The hygiene scan reported no matches for the tested credential formats, quoted credential assignments or credentials embedded in HTTP URLs. It found private infrastructure names, addresses and home paths in the development overlay, including host evidence and examples in the packaging documentation. Those files need review before public distribution. A pattern scan does not establish that the tree contains no secrets.

All 11 project files under `src/` enable XML documentation generation. Seven explicitly remove CS1591 from `NoWarn`, one elevates it to an error, and zero C# source pragmas explicitly disable that warning. The shared props suppress it outside `src/`. The prior clean solution build reported zero warnings and errors. These counts describe compiler settings and the recorded build. They do not measure the accuracy of individual XML comments. [Shared build settings](../Directory.Build.props) · [API guide](API-GUIDE.md).

Report vulnerabilities privately as described in [SECURITY.md](../SECURITY.md). Outstanding support decisions are listed in the [support policy](PLATFORMS.md#support-policy).
