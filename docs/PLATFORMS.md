# Platform support and evidence

The public source at `0b2f999` contains the shared core, headless test platform and macOS desktop backend. Its seven macOS suites passed on Apple silicon under JIT and Native AOT. The Windows and Linux backends exist in the private development checkout. Each result below belongs to the revision that ran it. [Public source and verification record](https://github.com/jvz-devx/GPUI.NET/tree/0b2f9993c5cd4da3a8c1f48104921344b62d93d4).

| Platform | Public desktop backend | Private backend and renderer | Private test host and scope |
|---|---|---|---|
| Windows | None | Win32, DirectWrite and wgpu on Direct3D 12 | Windows 11 VM. Full Windows suite under JIT and Native AOT on GO-2, an older snapshot. |
| Linux | None | X11, fontconfig/FreeType and wgpu on Vulkan | Bare-metal workstation with GNOME, XWayland and Intel UHD 630. Selected Linux tests, portable suites and Workbench under JIT on C1 and C2. |
| macOS | AppKit, CoreText and Metal, with optional wgpu on Metal | AppKit and the same two renderers | Apple silicon Mac. Full JIT suite on C1 and C2. Native AOT suites and example smoke tests on earlier snapshots. |

## Windows

On GO-2, the Win32 backend used the VM's hardware Direct3D 12 adapter. The interactive console session had a single 640 × 480 display. The Windows results below predate C1 and C2. [Windows host report](evidence/WINDOWS-HOST-20261206T110440Z.md).

| Check on GO-2 | JIT | Native AOT |
|---|---|---|
| `Gpx.Windows.Tests`, interactive console, default renderer | 132 passed | 132 passed |
| Same suite, service session 0 | 124 passed, 1 failed, 7 skipped | 124 passed, 1 failed, 7 skipped |
| Workbench self-test in the console | 24 passed, 1 informational | 24 passed, 1 informational |

The session 0 failure concerned a window larger than the available work area. The Workbench self-test used synthetic messages and a private clipboard. The run did not exercise a second display, a different GPU or a person using Narrator. [Win32 backend](WINDOWS-BACKEND.md).

## Linux

Workbench ran as an X11 client under GNOME's XWayland on an Intel UHD 630 with the Mesa Vulkan driver. Both snapshots used self-contained JIT binaries published on macOS. [C1 host report](evidence/LINUX-HOST-20261206T114705Z.md) · [C2 host report](evidence/LINUX-HOST-20261206T125420Z.md).

| Check | C1 | C2 |
|---|---|---|
| Linux suite, one process per selected test | 154 passed, 1 intermittent failure, 4 skipped | 155 passed, 4 skipped |
| Eight portable suites without a display | 781 passed, 25 skipped | 782 passed, 26 skipped |
| Workbench renderer and frame checks | 18 passed | 18 passed |

The per-test runs omitted 17 tests. C1's intermittent failure simulated a window-manager state change. On C2 that test returned before opening a window because the real window manager owned the state. The passing result leaves that behavior unverified. Linux Native AOT, real clipboard ownership, drag and drop, real portal dialogs and Orca remain unvalidated. There is no native Wayland backend. [X11 backend](LINUX-BACKEND.md).

## macOS

The Apple silicon Mac ran AppKit windows with CoreText and both the built-in Metal and wgpu-on-Metal renderers. The public verification record includes seven suites under JIT and Native AOT, Native AOT builds of 12 example apps, and example self-tests with synthetic AppKit input. [Public verification record](https://github.com/jvz-devx/GPUI.NET/blob/0b2f9993c5cd4da3a8c1f48104921344b62d93d4/README.md).

| Private check | Revision | Result |
|---|---|---|
| Full JIT suite, `./gx test` | C1 and C2 | No suite failed. Windows and Linux suites ran their portable cases and skipped host-specific tests. |
| Full Native AOT suites | Before C1 | Three runs passed, with 12 AOT publishes and zero IL warnings. |
| Counter, Showcase, KitGallery, Workbench, Board and StyleGallery | Before C1 | All six passed JIT self-tests and packaged Native AOT smoke tests with both renderers. |

The evidence index records the C1 JIT run (`EC1/gx-test`), repeated Native AOT suites (`EQ/aot-x3`) and smoke tests (`EK1/aot-smoke`). Native AOT and the full smoke sweep have no single run on C1 or C2 here. Intel Macs and VoiceOver remain unvalidated. [Evidence index](evidence/INDEX.md) · [C1 blocker analysis](parity/BLOCKERS-C1.md).

## Limits shared by all three platforms

No run validated a screen reader, a real input method (IME), physical keyboard or mouse use, or a change in display scale or DPI. The project has made no release and implements only part of GPUI. [Feature coverage](parity/ACCEPTANCE.md) · [Quickstart](QUICKSTART.md).
