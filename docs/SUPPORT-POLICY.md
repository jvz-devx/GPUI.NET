# Support policy

GPUI.NET targets .NET 11 desktop applications under JIT and Native AOT. The packages in this checkout are local prereleases. The project has published no maintenance window, LTS branch or security response deadline.

## Desktop targets

| Target | Runtime prerequisites | Verification limits |
|---|---|---|
| `osx-arm64` | Apple silicon. The native shim uses Cocoa/AppKit, Foundation, CoreText, CoreGraphics, QuartzCore, Metal, ImageIO, UniformTypeIdentifiers and Carbon. The built-in Metal and CoreGraphics renderers work without the optional wgpu library. | Mac JIT and AOT evidence covers the revisions and suites listed in the platform report. Real VoiceOver use and fullscreen Space transitions still need a person. |
| `win-x64` | Win32, DirectWrite and UI Automation. The optional Direct3D 12 renderer uses the pinned `wgpu_native.dll`, which imports `VCRUNTIME140.dll` from the x64 Visual C++ runtime. A software GDI renderer is available. | The private C2 Windows 11 acceptance run had failures under JIT and Native AOT. [C2 Windows report](evidence/WINDOWS-HOST-20261206T125851Z.md). Narrator, physical input and DPI changes remain unverified. |
| `linux-x64` | An X server, either X11 or XWayland, plus Xlib, Fontconfig, FreeType and installed fonts. The wgpu renderer needs Vulkan. | The private desktop evidence covers selected JIT runs on XWayland. Linux-host Native AOT and use with Orca remain unverified in the cited report. |

For framework-dependent JIT applications install the matching .NET runtime. Self-contained JIT applications carry their runtime. Native AOT applications carry the compiled runtime and still use the host libraries listed above. Linux text shaping falls back to simple shaping without HarfBuzz. Missing librsvg/Cairo or WebP libraries leave the affected image operation unavailable. Without ICU4C, the AT-SPI bridge uses simpler word and sentence boundaries. FriBidi is optional for the test suite only. [Third-party notices](../THIRD_PARTY_NOTICES.md).

Native Wayland, web, iOS and Android are unsupported. An X11 client running through XWayland exercises the X11 backend. Each host result applies to its recorded snapshot, test selection and renderer. [Platform evidence](PLATFORMS.md).

## Library packages and standalone apps

Use one matching version of the `Gpx.*` package set. The packer accepts local `0.x` builds with a `-local` suffix. Public API changes require review against the checked-in assembly baselines. Consumers of these prereleases have no compatibility guarantee.

After a first stable release, the version policy calls for a major change for a break, a minor change for compatible additions, and a patch for compatible fixes. The first stable package will supply the SDK validation baseline. Deprecations should span at least one minor release before removal in the next major. [Versioning and API compatibility](VERSIONING.md).

Standalone app distribution has its own gates for the executable, installer, notices, updates and signing. Local package checks and example smoke tests apply only to the artifacts they exercised. The maintainer still needs to choose the distribution channel and formats, macOS Developer ID and notarization policy, Windows Authenticode policy and Linux signature policy. [Release tracks](RELEASE-TRACKS.md).

## Reporting and maintenance decisions

A private security reporting contact is pending. Until one is published, ask the maintainer for a private channel before sharing sensitive details. An initial report can identify the package version or source revision, target RID, affected feature and observed impact. Omit credentials and personal information. [Security and rights](SECURITY-AND-RIGHTS.md).

The maintainer still needs to set a support duration, decide whether to offer LTS or backports, set response expectations and choose a project licence and author metadata. Public package publishing and app signing are separate decisions.
