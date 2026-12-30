# Platforms and support policy

GPUI.NET is under development. Its libraries target `net10.0` (compatible with .NET 10 and .NET 11+ desktop apps under JIT and Native AOT on three desktops). The packages are
pre-1.0: `0.1.0-preview.N` versions are public prereleases and `-local` versions are local test builds. The project is released
under the [MIT License](../LICENSE).

## Platform matrix

| Platform | Backend | Renderers | Runtime prerequisites | Tested on |
|---|---|---|---|---|
| macOS arm64 (`osx-arm64`) | AppKit, CoreText | Metal by default (built in), wgpu on Metal (optional), CoreGraphics software fallback | Apple silicon, macOS 14 or newer. The native shim uses Cocoa/AppKit, Foundation, CoreText, CoreGraphics, QuartzCore, Metal, ImageIO, UniformTypeIdentifiers and Carbon. | Apple silicon, macOS 26 |
| Windows x64 (`win-x64`) | Win32, DirectWrite, UI Automation | Direct3D 11 by default, wgpu on Direct3D 12 or Vulkan, GDI software renderer | For wgpu, the pinned `wgpu_native.dll`, which imports `VCRUNTIME140.dll` from the x64 Visual C++ runtime. For D3D11, a hardware device at feature level 11_0 or higher. | Windows 11 x64 VM with Direct3D 12; x64 JIT on Windows 11 ARM64 with VMware SVGA 3D |
| Linux x64 (`linux-x64`) | Native Wayland or X11 | wgpu on Vulkan, software renderer | A Wayland compositor and `libwayland-client`, or an X server and Xlib. Both need Fontconfig, FreeType and installed fonts. wgpu needs a Vulkan driver. | GNOME Mutter 50.5 (native Wayland and XWayland) on Intel UHD 630 Vulkan, headless Sway 1.12, Xvfb |

Each platform was tested under both JIT and Native AOT. A result applies to the configuration it ran on; it does not establish
support for every OS version, compositor, GPU or assistive technology. Web, iOS and Android are not supported. An X11 client running
through XWayland exercises the X11 backend, not the native Wayland backend.

[F# support](FSHARP.md) is a preview. It was tested on macOS arm64 and Linux x64, headless and in a window, under JIT and Native AOT. The
Linux windows ran under Xvfb with the software renderer. F# apps were not run on Windows, on Wayland or with a GPU on Linux.

## macOS

Tested: the full test suites under JIT and Native AOT, the desktop examples on Metal and wgpu in both runtimes, two package builds with
identical output, and fresh projects that consume the packages. A separate AX client read the password mask,
changed a checkbox and invoked a button. The Mac had one physical 2× display.

Known limitations:

- Intel Macs are not tested.
- Physical titlebar dragging, minimize, Space animations, fullscreen Space transitions and Dock or menu-bar changes need a person at
  the machine and have not been verified.
- VoiceOver speech, CJK input with a physical keyboard, file panels driven by a person and a physical mixed-DPI round trip have not
  been verified.

## Windows

Tested on the Windows 11 VM under JIT and Native AOT: the Windows and portable test suites, WorkbenchWin, KitGalleryWin (including
caption dragging) and fresh package consumers. The `gx.cmd` developer commands ran in a non-interactive session under the default
Restricted PowerShell policy. On the interactive desktop, Open and Save dialogs returned the selected path or null on cancel, a live
US IMM32 input context detached and restored, and the UI Automation tree answered requests while Narrator ran.

On Windows 11 x64 with a passed-through Intel N100 GPU and an HDMI display emulator at 1920×1080, 60 Hz,
Auto selected hardware DX12. Workbench and KitGallery passed their self-tests. Vulkan and Direct3D 11 also
rendered the scroll and resize workloads on that GPU. The measurements cover application frame submission,
not the time a frame became visible on a monitor. A separate UI Automation client read masked values, edited text
and moved focus. Synthetic `WM_DPICHANGED` tests checked hit coordinates and resize callbacks under DX12 and GDI.
A clean package consumer on Intel UHD read back the background and button colours and exercised three controls
under JIT and Native AOT with DX12, D3D11 and software GDI.

Known limitations:

- The items that [Windows backend](WINDOWS-BACKEND.md) marks "not yet confirmed on a Windows host" have no recorded Windows
  run. CI on `windows-latest` runs the Windows desktop suite with software rendering and wgpu offscreen tests.
  Neither measures hardware presentation or pacing.
- The [Direct3D 11](WINDOWS-BACKEND.md#direct3d-11) checks included a real HWND, resizing and both galleries on a
  200% scale VMware desktop. These results do not validate physical display pacing or Windows ARM64 packages.
- CJK IME editing is covered by synthetic tests only; the test VM had no CJK input packages.
- Narrator speech has not been verified.
- Physical keyboard and mouse input and live DPI changes have not been verified.

## Linux

Tested under JIT and Native AOT on Mutter with Intel UHD 630 Vulkan, on native Wayland with `DISPLAY` unset and on X11 through
XWayland: the Linux and portable test suites, WorkbenchLinux, KitGalleryLinux and a package consumer. Also checked:

- software rendering on both backends, under Xvfb and headless Sway;
- IME composition with IBus/Anthy on X11 and Fcitx5 on native Wayland, including candidate placement that follows the caret;
- AT-SPI export inspected by Orca, plus a separate libatspi client checking password masking and, under headless
  Sway, bounds notifications and hit testing at 1×, 1.5× and 2×;
- CLIPBOARD and PRIMARY exchanged with independent clients in both directions;
- portal file dialogs and file drops from Nautilus;
- `WM_CLASS` and Motif decoration hints read back by a second X11 client; fullscreen and maximize honored by Mutter on both backends,
  and minimize on X11;
- server-side and client-side decorations on Sway, and window activation after a click or an Overview selection on Mutter.

Known limitations:

- CJK candidate placement directly under GNOME Mutter has not been verified; it was verified on XWayland and in nested Sway.
- Orca was verified over a separate AT-SPI bus, not the default desktop bus on Mutter. Audible speech has not been verified.
- Mutter does not offer server-side decorations, so windows there always draw their own.
- On Mutter, Alt+Tab alone or an unsolicited activation request does not restore a minimized window, on either backend.
- On native Wayland, rendering SVG maps `libX11.so.6`, because the distribution's librsvg loads libcairo, which links it. The window
  still uses no X11 connection.
- The two API-tool checks need the managed assemblies in `testdata/api-tool/` alongside the Native AOT test executable.
  With those fixtures and wgpu disabled, all 997 Core tests passed on Linux x64, including the six checks for window state,
  accessibility actions, cached labels and replay buffer retention. None were skipped.
- The live Wayland cursor test skips unless a person moves the pointer into its window. See the
  [operator check](WAYLAND-BACKEND.md#operator-check-for-the-live-wayland-cursor).
- On Sway, a standalone Floating window stays tiled; a Floating child of a Normal window stays above its parent.
- Mesa maps `libX11-xcb.so.1` while discovering the Vulkan driver, even on native Wayland.
- The KitGalleryLinux self-test skips desktop clipboard and native accessibility export.
- The live IBus and XIM checks skip when their input service is absent. They test a key round trip, not composition in an editor.
- Under XWayland, the Linux suite passed only after retries of its focus fixture.
- The stock package verifier runs with a clean `PATH`, which hides NixOS clang and gcc. Native AOT consumer checks on NixOS need the
  installed tools exposed under the verifier's scratch SDK path.
- The example self-tests send synthetic input to their own window; they do not exercise the compositor, the X server or a system
  input method.

Without HarfBuzz, Linux text shaping falls back to simple shaping. Without librsvg/Cairo or the WebP libraries, those image formats are
unavailable. Without ICU4C, the AT-SPI bridge uses simpler word and sentence boundaries. Only the test suite needs FriBidi.

## Support policy

### Runtimes

Framework-dependent JIT apps need the matching .NET runtime installed. Self-contained JIT apps carry their runtime. Native AOT apps
carry a compiled runtime and still load the host libraries listed in the matrix. [Third-party notices](../THIRD_PARTY_NOTICES.md).

### Packages

Use one matching version of the whole `Gpx.*` package set. Public API changes are reviewed against the checked-in assembly baselines.
`0.x` prereleases carry no compatibility guarantee, and a preview receives fixes only through the next preview.

After the first stable release, a breaking change bumps the major version, compatible additions the minor version and compatible fixes
the patch version. The first stable package becomes the SDK validation baseline. Deprecations should last at least one minor release
before removal in the next major. [Versioning and API compatibility](VERSIONING.md).

### Standalone apps

Standalone app distribution has its own checks for the executable, installer, notices, updates and signing. Local package checks and
example smoke tests cover only the artifacts they ran on. The distribution channel and formats, macOS Developer ID and notarization,
Windows Authenticode and Linux signatures are open maintainer decisions.

### Security reports and maintenance

Report vulnerabilities privately through GitHub Security Advisories as described in [SECURITY.md](../SECURITY.md), which lists the
supported versions and what a report should contain. Leave out credentials and personal information.
[Security and rights](SECURITY-AND-RIGHTS.md).

The licence (MIT) and package author metadata (`jvz-devx`) are set. The project has no published maintenance window, LTS branch or
response deadline. The maintainer still has to set a support duration for `1.x`, decide on LTS or backports and set response
expectations. App signing is a separate decision.
