# Platform support and evidence

The public source at `0b2f999` contains the shared core, headless test platform and macOS desktop backend. Windows and Linux results below come from the private checkout. Candidate C4b combines the latest targeted runs with earlier full suites. [Public source](https://github.com/jvz-devx/GPUI.NET/tree/0b2f9993c5cd4da3a8c1f48104921344b62d93d4), [candidate ledger](parity/BLOCKERS-C4b.md).

| Platform | Public desktop backend at the pin | Private JIT and Native AOT evidence |
|---|---|---|
| macOS arm64 | AppKit, CoreText and Metal, with optional wgpu on Metal. Seven suites passed under JIT and Native AOT. | C4b passed eleven JIT suites. PM2 verified five C4 Native AOT suites, two packs, two consumers and Workbench on both renderers. PM1 on C3 passed eleven AOT suites and 24 example launches across both renderers and runtimes. |
| Windows x64 | None | a Windows test VM ran Win32, DirectWrite and wgpu on hardware DX12. WV5 passed KitGalleryWin and native movability under JIT and AOT. WV6 passed the C3c developer commands in Debug JIT. |
| Linux x64 | None | a Linux desktop host ran the X11 backend under XWayland on Intel UHD 630 Vulkan in JIT and AOT. a Linux headless host supplied the scratch SDK, headless AOT and package consumer checks. Native Wayland passed on the same GPU with DISPLAY unset. The private Xvfb ran software Native AOT on a Linux headless host. |

## macOS

C4b `./gx test` on Apple silicon recorded 1,198 passes, zero failures and 182 skips across eleven suites. The broader PM1 run on C3 passed 68 automated gates. Its eleven Native AOT suites recorded 1,166 passes, zero failures and 161 skips. Render passed 172/172 in three launches. Six desktop examples passed in both JIT and AOT on Metal and wgpu. Two builds produced the same ten packages and two fresh package consumers passed. Intel Macs, physical titlebar dragging, minimize, actual Space animation and Dock/menu-bar changes remain unverified. [PM1 report](evidence/MAC-HOST-20261206T143427Z.md), [EC4B raw evidence index](evidence/INDEX.md).

## Windows

On a Windows test VM, eight Windows configurations and sixteen portable suite runs finished without failures on C3. WorkbenchWin passed 26/26 under JIT and Native AOT and both clean package consumers passed 44/44. WV5 on C3b verified KitGalleryWin 25/25 in both modes on a 640×480 display with a 644×461 DX12 client. Its hidden-window test verified that Windows posts a caption drag only for a movable HWND, 1/1 in each mode. [C3 Windows report](evidence/WINDOWS-HOST-20261206T143425Z.md), [WV5 report](evidence/WINDOWS-HOST-20261206T153831Z.md).

WV5 exposed a Windows CRLF mismatch in the Debug JIT hot-reload hints test. WV6 on C3c ran `gx.cmd` in session 0 under default Restricted PowerShell. Doctor, twelve clean builds with zero warnings and errors, and the exact Core actionable-errors and DevTools hot-reload tests passed. The staged offline build used `DisableTransitiveFrameworkReferenceDownloads=true`. [WV6 report](evidence/WINDOWS-HOST-20261206T161534Z.md).

## Linux

| Private host and runtime | Result |
|---|---|
| a Linux desktop host, native Wayland | C4b explicit JIT/AOT and auto-selection passed on GNOME Mutter 50.5 with DISPLAY unset. Each grouped live run recorded 6/0/1. Wgpu AOT recorded 72/0/22 on Intel UHD 630 Vulkan, Workbench 14/14 and KitGallery 23/23 executed steps. The C4 packages-only AOT consumer passed 7 headless and 4 window checks. |
| a Linux headless host, private Xvfb | C3b software Native AOT with xdotool covered input, XDND, CLIPBOARD/PRIMARY, WM requests and RandR. Eighteen of 23 IDs exercised their intended assertions. Three skipped and two reported pass after finding no live input-method daemon. |
| a Linux headless host, native Wayland protocol | C4b passed 12/12 Native AOT socketpairs individually and together, with no libX11 mapping. |
| a Linux desktop host, C4b X11 regression | Ten Native AOT cases and all 18 Workbench checks passed on Intel UHD 630 Vulkan. |
| a Linux desktop host, XWayland JIT | LX4 on C3 reached 193 passes and two skips individually and grouped after six focus-fixture retries. Its eight portable suites recorded 786/0/26. WorkbenchLinux passed 18/18. KitGalleryLinux passed 23 steps with two omissions. LX5 on C3b added both X11 icon checks, including independent readback of `_NET_WM_ICON`. |
| a Linux desktop host, XWayland Native AOT | LXAOT2 on C3b ran the Linux suite and all eight portable suites. Linux recorded 195/0/2 individually and grouped, with 17 IDs excluded. The portable suites recorded 786/0/26. WorkbenchLinux passed 18/18, KitGalleryLinux passed 23 steps with two omissions at 1120×820, and the packages-only consumer passed 7/7 headless and 3/3 window checks on Intel UHD 630 Vulkan. |
| a Linux headless host, headless | LXAOT1 on C3b published eleven targets with scratch SDK 11.0.100 and zero IL/AOT warnings. With the display unset and the software renderer selected, seven headless AOT runs recorded 624/0/1. D7 passed doctor, twelve clean builds and both exact Debug JIT cases. The stock package verifier's clean PATH hid NixOS clang and gcc. With the installed tools exposed under its scratch SDK path, two fresh N3 consumers each passed 37 checks and skipped four desktop checks. |

LX4 and LXAOT2 loaded existing Nix store versions of librsvg, libwebp, HarfBuzz, FriBidi and ICU 78 through process-local overrides. Neither run installed software on the workstation. The gallery omitted desktop clipboard and native accessibility export in both runtimes. XVFB1 later ran all 17 excluded IDs. The X11 header ABI probe, real WM transitions, live IME, interactive FileChooser and real AT-SPI registry embedding remain unverified. The C4b Wayland cursor check skipped for lack of pointer-enter. Raw records are in `results/XVFB1/summary.json` and `results/WLV2/summary.json`. [C4b Wayland report](evidence/LINUX-WAYLAND-C4B-20261206T182259Z.md). [LX4 JIT](evidence/LINUX-HOST-20261206T143430Z.md), [LX5 icon](evidence/LINUX-HOST-20261206T153849Z.md), [VPS SDK and consumers](evidence/LINUX-VPS-AOT-20261206T154830Z.md), [workstation Native AOT](evidence/LINUX-HOST-AOT-20261206T160224Z.md).

## Manual checks

VoiceOver, Narrator and Orca sessions, live IME and candidate selection, real open/save panels, physical keyboard and mouse input, and alternate physical display scale or DPI remain unverified. [Feature acceptance](parity/ACCEPTANCE.md), [remaining blockers](parity/BLOCKERS-C4b.md).
