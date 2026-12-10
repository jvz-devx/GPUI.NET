# Support policy

GPUI.NET targets .NET 11 desktop applications under JIT and Native AOT. It is released under the [MIT License](../LICENSE). The packages are pre-1.0: `0.1.0-preview.N` versions are public prereleases and `-local` versions are local test builds. The project has published no maintenance window, LTS branch or security response deadline.

## Desktop targets

| Target | Runtime prerequisites | Verification limits |
|---|---|---|
| `osx-arm64` | Apple silicon. The native shim uses Cocoa/AppKit, Foundation, CoreText, CoreGraphics, QuartzCore, Metal, ImageIO, UniformTypeIdentifiers and Carbon. The built-in Metal and CoreGraphics renderers work without the optional wgpu library. | Mac JIT and AOT evidence covers the revisions and suites listed in the platform report. Real VoiceOver use and fullscreen Space transitions still need a person. |
| `win-x64` | Win32, DirectWrite and UI Automation. The optional Direct3D 12 renderer uses the pinned `wgpu_native.dll`, which imports `VCRUNTIME140.dll` from the x64 Visual C++ runtime. A software GDI renderer is available. | The private C2 Windows 11 acceptance run had failures under JIT and Native AOT. See the [platform report](PLATFORMS.md#windows) for later runs and their limits. |
| `linux-x64` | A Wayland compositor and `libwayland-client`, or an X server and Xlib. Both backends need Fontconfig, FreeType and installed fonts. The wgpu renderer needs Vulkan. | The [platform report](PLATFORMS.md#linux) describes which JIT and Native AOT samples ran on Wayland or XWayland. It does not establish support for all compositors, GPUs or assistive technology. |

For framework-dependent JIT applications install the matching .NET runtime. Self-contained JIT applications carry their runtime. Native AOT applications carry the compiled runtime and still use the host libraries listed above. Linux text shaping falls back to simple shaping without HarfBuzz. Missing librsvg/Cairo or WebP libraries leave the affected image operation unavailable. Without ICU4C, the AT-SPI bridge uses simpler word and sentence boundaries. FriBidi is optional for the test suite only. [Third-party notices](../THIRD_PARTY_NOTICES.md).

Web, iOS and Android are unsupported. An X11 client running through XWayland exercises the X11 backend, not the native Wayland backend. Each host result applies to its recorded snapshot, test selection and renderer.

## Library packages and standalone apps

Use one matching version of the `Gpx.*` package set. Public API changes require review against the checked-in assembly baselines. Consumers of `0.x` prereleases have no compatibility guarantee, and a preview receives fixes only through the next preview.

After a first stable release, the version policy calls for a major change for a break, a minor change for compatible additions, and a patch for compatible fixes. The first stable package will supply the SDK validation baseline. Deprecations should span at least one minor release before removal in the next major. [Versioning and API compatibility](VERSIONING.md).

Standalone app distribution has its own gates for the executable, installer, notices, updates and signing. Local package checks and example smoke tests apply only to the artifacts they exercised. The maintainer still needs to choose the distribution channel and formats, macOS Developer ID and notarization policy, Windows Authenticode policy and Linux signature policy.

## Reporting and maintenance decisions

Report vulnerabilities privately through GitHub Security Advisories as described in [SECURITY.md](../SECURITY.md). It lists the supported versions and what a report should contain. Omit credentials and personal information. [Security and rights](SECURITY-AND-RIGHTS.md).

The project licence (MIT) and package author metadata (`jvz-devx`) are set. The maintainer still needs to set a support duration for `1.x`, decide whether to offer LTS or backports and set response expectations. App signing is a separate decision.
