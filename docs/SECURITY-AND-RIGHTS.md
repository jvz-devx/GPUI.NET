# Security and rights

This page covers build inputs, dependencies, licensing, the upstream provenance scan and the security limits of runtime features. The
review was static (source, build declarations, cached native archives and package manifests, checked in December 2026). No
third-party penetration test or fuzzing was part of it.

## Build inputs and provenance

The checkout pins SDK `11.0.100`, disables roll-forward and disallows prerelease SDKs. The macOS bootstrap verifies the Microsoft SDK archive with SHA-512 before extraction; at the review, the local provenance record showed a matching hash and Microsoft team identifier `UBF8T346G9`, which the installed executable also reported. Windows bootstrap checks the SHA-512 of a newly downloaded x64 SDK and selects existing installations by version. The shell bootstrap can reuse a local SDK without a hash receipt. None of these entry points validates a publisher signature on each run. [SDK selection](../global.json) · [Mac SDK pin](../scripts/sdk-pin.env) · [Windows bootstrap](../gx.ps1).

[The native build](../native/wgpu/fetch.sh) checks SHA-256 pins on the wgpu-native and webgpu-headers source archives before extraction. It uses the upstream Cargo lockfile and records the resulting library and header hashes for reuse. Trust staged builds only from a trusted host or the same CI run. Local receipts are not signatures.

## Dependencies and rights

`Gpx.FSharp` depends on Microsoft's `FSharp.Core` (MIT), which NuGet restores from nuget.org. No Gpx package contains a copy, and no other Gpx package depends on it. The only other NuGet `PackageReference` items of the shipped projects are the Roslyn compiler packages (`Microsoft.CodeAnalysis.CSharp`, `.Workspaces` and `Microsoft.CodeAnalysis.Analyzers`, MIT) that the [analyzer projects](ANALYZERS.md#writing-a-rule) and their tests build against. They are build-time references (`PrivateAssets=all`), so no package depends on them and no package ships them. The Windows ABI checker has one tool-only `PackageDownload` for Microsoft's Win32 metadata, pinned to `71.0.45-preview`. Restore can still need Microsoft's SDK, targeting, runtime and AOT packs. The ten package manifests inspected in the review named only sibling Gpx packages as dependencies. The review was before `Gpx.FSharp` was added. Two packages carry native code: the Mac platform shim, and the wgpu renderer, which ships builds of the pinned wgpu sources. No inspected package contained a copy of the optional OS libraries listed in the notices. [Packaging declarations](../packaging/nuget/Gpx.Packaging.props) · [Package contents](PACKAGING.md).

The wgpu C headers come from the SHA-256-pinned source archives that `native/wgpu/fetch.sh` extracts; the checkout keeps no copies. The audit found the expected BSD-3-Clause headers and third-party licence texts. It found no vendored GPUI or AccessKit implementation tree, no unexpected upstream copyright header in implementation files, and no copied implementation identified by a GPL, LGPL or MPL marker. A filename and text scan cannot establish authorship of unmarked code. The upstream GPUI revision used for behavioral reference is `7c643f4538453dab53a963456a0eed06f12fc8c2`. [Third-party notices](../THIRD_PARTY_NOTICES.md).

The project is licensed under the [MIT License](../LICENSE), Copyright (c) 2026 jvz-devx. Every packed `Gpx.*` package declares the `MIT` licence expression, carries the licence text as `LICENSE.txt` and the repository's [third-party notices](../THIRD_PARTY_NOTICES.md) as `THIRD_PARTY_NOTICES.md`, and names the public repository. `packaging/verify-packages.sh` checks each of these and that `LICENSE.txt` matches the root file. Packages with native code also keep their per-package `THIRD-PARTY-NOTICES.md`. [Packaging](PACKAGING.md).

The macOS [bundle template](../packaging/Info.plist.in) states the MIT licence and copyright, and every app the [packaging script](../scripts/gx/package.sh) builds uses it. Assemblies and packages carry the author `jvz-devx` and the copyright line above. Source files have no per-file licence headers; the root licence covers them, and adding such headers remains a maintainer decision. See the [support policy](PLATFORMS.md#support-policy).

## Upstream provenance scan

The project ran a text-similarity scan against GPUI at commit `7c643f4538453dab53a963456a0eed06f12fc8c2` itself and reviewed each hit by hand, so it is not an independent review.

The scan compared 770 local `.cs`, `.m`, `.h`, `.c`, `.metal` and `.wgsl` files with 411 `.rs`, `.metal`, `.wgsl` and `.hlsl` files from 15 upstream crates: `gpui`, the `gpui_*` platform, renderer and helper crates, and `ui`. It skipped build output and the vendored wgpu headers. It ran two checks:

| Check | Before cleanup | After cleanup |
|---|---|---|
| Comments: runs of 8 consecutive words also found in an upstream comment | 37 runs in 9 files | 0 |
| String literals of 25 or more characters that occur verbatim upstream | 21 | 11, all D-Bus names and object paths |

The 11 remaining strings are `org.freedesktop.DBus.Properties`, `org.freedesktop.UPower.PowerProfiles`, `/org/freedesktop/UPower/PowerProfiles`, `/net/hadess/PowerProfiles` and `org.gnome.desktop.interface`, repeated across the power-profile client, the AT-SPI bridge and the Linux tests. They name external interfaces and have to match. MIME types, cursor names and font names are interface facts in the same way and were left alone.

The matching comments were rewritten from what the local code does. Error messages that matched upstream text (key-context predicates, clipboard read errors, unsupported popups, the missing file-chooser portal) were replaced, with the tests and docs that quoted them. Test inputs that matched upstream tests were replaced too: keymap contexts and predicates in `Gpx.Input.Tests` and the foreign-clipboard text in `MacClipboardTests`. Those inputs are under 25 characters, so the string check cannot see them; they were found by reading the tests, and each replacement was checked with a fixed-string count against the upstream tree. The UAX #9 bidi code was written from the Unicode specification.

A separate line comparison covered the shaders, which were not changed:

- `native/shaders/gpx.metal` has 5 of its 260 lines of 20 or more characters in common with upstream `shaders.metal`: the include, `using namespace metal;` and three `float4 position [[position]];` declarations.
- `src/Gpx.Renderer.Wgpu/Shaders/gpx.wgsl` has 4 of 290 in common with upstream `shaders.wgsl`: two `@builtin(position)` declarations and two rows of the Oklab matrix.
- The Metal file shares entry-point names such as `quad_fragment` and `shadow_fragment`, and the WGSL file `vs_quad`, `fs_quad` and the other `vs_`/`fs_` names. Both share `srgb_to_linear` and `linear_to_srgb`, and the WGSL file shares `srgb_to_oklab` and `oklab_to_srgb` with upstream's HLSL.
- Their shared numeric constants are the published Oklab matrices and the standard sRGB transfer and luma coefficients (see [Third-party notices](../THIRD_PARTY_NOTICES.md)).

What the scan cannot show:

- It compares text, not structure. A close Rust-to-C# translation keeps the control flow and changes every token, leaving no comment or string match. For example, `KeyContext.cs` parses binding predicates by precedence climbing and says it follows `context.rs`; the scan cannot tell an independent design from a line-by-line translation there, or in any file that names the upstream function it mirrors.
- A comment paraphrased with a few words changed in each 8-word run goes unnoticed.
- Strings under 25 characters or with escape sequences, strings built at run time, and Markdown docs are not compared.
- Only the 15 crates above at one commit were compared. GPUI Kit, shadcn/ui, AccessKit and the at-spi2 sources were not scanned.

## Runtime behavior

| Area | Behavior and limits |
|---|---|
| Secure fields | Mark a custom field with `AriaSecure()` and identify its focused input handler as secure where applicable. The accessibility tree stores the grapheme count and omits the value. The built-in secure text field masks its display and disables copy and cut. The window recorder redacts text-producing keystrokes and committed or composing text even with `IncludeText`; shortcuts can remain visible. Replaying redacted secure input requires an explicit `ReplayOptions.SecureTextPlaceholder`, repeated by recorded UTF-16 length. Applications still hold the original input in their own model. [Recorder](../src/Gpx/Input/Recording.cs) · [Replay](../src/Gpx.Platform.Headless/TestAppContext.Input.cs). |
| Platform accessibility | The Mac bridge exposes a secure AX text field. The key window requests Carbon secure event input while a secure handler has focus and releases it on blur, resign, close or disposal. UIA reports `IsPassword` and masks text and value reads. AT-SPI exposes the password-text role with bullets and omits EditableText for secure fields. Screen-reader behavior still needs human validation. [Accessibility](ACCESSIBILITY.md) · [Mac focus handling](../src/Gpx.Platform.Mac/MacWindow.SecureInput.cs). |
| Image decoding (Linux, Windows, macOS) | The Linux PNG, JPEG, GIF, WebP and SVG paths, on Windows the WIC decode of every frame, the GIF canvas and the Direct2D SVG raster, and on macOS the ImageIO frames and the SVG raster, check dimensions before allocating the output: each dimension is capped at 32,768 and one frame at 512 MiB of RGBA (134,217,728 pixels; upstream's image crate allocation cap), and Linux JPEG coefficient storage at the same 512 MiB. Animations keep at most 4,096 frames and 512 MiB of full-frame RGBA (GIF on Linux and Windows, animated WebP, every macOS frame); a Windows multi-page file (TIFF, ICO) decodes only its largest page, chosen from the page headers, and has at most 4,096 pages. These limits cover the checked buffers; native codec internals and total process memory have no equivalent bound established by this review. [Image limits](../src/Gpx/Platform/ImageLimits.cs) · [WebP decoder](../src/Gpx.Platform.Linux/Imaging/WebPDecoder.cs). |
| Native calls | The Windows UIA provider and OLE drop-target guards translate handled failures to HRESULTs, validate common invalid arguments and protect out-parameter writes. Native callers must still supply valid pointers. Before presentation, the wgpu renderer checks device status, platform preconditions and supported surface configuration; Windows checks window and session state and can fall back to software GDI. A session or driver can change after a check. [UIA boundary](../src/Gpx.Platform.Windows/Accessibility/UiaBoundary.cs) · [wgpu presentation](WGPU.md). |
| Opening files | `App.OpenWithSystem(path)` rejects an empty path. macOS passes `--` and the path as separate arguments to `/usr/bin/open`. Linux passes one argument to `xdg-open` with shell execution off and no option terminator. Windows passes the file separately to `ShellExecuteW` with the open verb and null parameters. The OS or opener chooses the application; this API enforces no allowlist of files or URI schemes. [Mac launcher](../src/Gpx.Platform.Mac/MacPlatform.OpenWithSystem.cs) · [Linux launcher](../src/Gpx.Platform.Linux/XdgOpen.cs) · [Windows launcher](../src/Gpx.Platform.Windows/ShellOpen.cs). |
| Desktop tests | The test driver sets `GPX_NO_ACTIVATE=1` and a private pasteboard name. Mac tests use named pasteboards for general and Find contents, Windows uses a process-private store, and the Linux AT-SPI edit tests use a fake bus and in-memory clipboard. A real X11 selection or an external file opener can affect the desktop; the private clipboard setup covers only the configured test path. [Test driver](../scripts/gx.cs) · [Mac window tests](WINDOW-CHROME.md). |

## Audit limits and documentation checks

The hygiene scan reported no matches for the tested credential formats, quoted credential assignments or credentials embedded in HTTP URLs. It found private host names, addresses and home paths in development notes and run output, and at the time in examples in the packaging documentation. Review such files before public distribution. A pattern scan does not establish that the tree contains no secrets.

All 11 project files under `src/` enable XML documentation generation. Seven explicitly remove CS1591 from `NoWarn`, two (Gpx.Kit and Gpx.Components) elevate it to an error, and no C# source pragma disables it; the shared props suppress it outside `src/`. These counts describe compiler settings, not the accuracy of individual XML comments. [Shared build settings](../Directory.Build.props) · [API guide](API-GUIDE.md).

Report vulnerabilities privately as described in [SECURITY.md](../SECURITY.md). Outstanding support decisions are listed in the [support policy](PLATFORMS.md#support-policy).
