# Platform support and evidence

The public checkpoint at `fb127774` includes the AppKit, Win32, X11 and native Wayland backends. A clean export of `fc21994` cross-published WorkbenchLinux and KitGalleryLinux for self-contained JIT on macOS. The desktop runs and Linux Native AOT results below used private snapshots. The feature ledgers and raw evidence are kept in the development checkout. [Public checkpoint](https://github.com/jvz-devx/GPUI.NET/tree/fb12777496e46c5f25e09a5c35a6a4dec03dc617).

| Platform | Public desktop backend at `fb127774` | Private JIT and Native AOT evidence |
|---|---|---|
| macOS arm64 | AppKit, CoreText and Metal, with optional wgpu on Metal. Seven suites passed in a clean checkout of the earlier public pin `0b2f999` under JIT and Native AOT. | C4b passed eleven JIT suites. PM2 verified five C4 Native AOT suites, two packs, two consumers and Workbench on both renderers. PM1 on C3 passed eleven AOT suites and 24 example launches across both renderers and runtimes. |
| Windows x64 | Win32, DirectWrite and wgpu on Direct3D 12. | The Windows test VM ran Win32, DirectWrite and wgpu on hardware DX12. WV5 passed KitGalleryWin and native movability under JIT and AOT. WV6 passed the C3c developer commands in Debug JIT. |
| Linux x64 | Native Wayland and X11, with Vulkan or software rendering. | The Linux workstation ran the X11 backend under XWayland on Intel UHD 630 Vulkan in JIT and AOT. The headless Linux host supplied the scratch SDK, headless AOT and package consumer checks. Native Wayland passed on the same GPU with DISPLAY unset. The private Xvfb ran software Native AOT on the headless Linux host. |

## macOS

C4b `./gx test` on Apple silicon recorded 1,198 passes, zero failures and 182 skips across eleven suites. The broader PM1 run on C3 passed 68 automated gates. Its eleven Native AOT suites recorded 1,166 passes, zero failures and 161 skips. Render passed 172/172 in three launches. Six desktop examples passed in both JIT and AOT on Metal and wgpu. Two builds produced the same ten packages and two fresh package consumers passed. Intel Macs, physical titlebar dragging, minimize, actual Space animation and Dock/menu-bar changes remain unverified.

## Windows

On the Windows test VM, eight Windows configurations and sixteen portable suite runs finished without failures on C3. WorkbenchWin passed 26/26 under JIT and Native AOT and both clean package consumers passed 44/44. WV5 on C3b verified KitGalleryWin 25/25 in both modes on a 640×480 display with a 644×461 DX12 client. Its hidden-window test verified that Windows posts a caption drag only for a movable HWND, 1/1 in each mode.

WV5 exposed a Windows CRLF mismatch in the Debug JIT hot-reload hints test. WV6 on C3c ran `gx.cmd` in session 0 under default Restricted PowerShell. Doctor, twelve clean builds with zero warnings and errors, and the exact Core actionable-errors and DevTools hot-reload tests passed. The staged offline build used `DisableTransitiveFrameworkReferenceDownloads=true`.

On the private C4c Windows desktop, Open and Save each returned the selected path on acceptance and null on cancellation in JIT and Native AOT. With Narrator running, the JIT probe recorded 29 UIA root requests and 159 button accesses during property callbacks. Caller identity, individual property values and speech remain unverified. A live US IMM32 context detached and restored successfully. CJK composition still needs an installed input method.

## Linux

| Private host and runtime | Result |
|---|---|
| The Linux workstation, native Wayland | C4b explicit JIT/AOT and auto-selection passed on GNOME Mutter 50.5 with DISPLAY unset. Each grouped live run recorded 6/0/1. Wgpu AOT recorded 72/0/22 on Intel UHD 630 Vulkan, Workbench 14/14 and KitGallery 23/23 executed steps. The C4 packages-only AOT consumer passed 7 headless and 4 window checks. |
| C4c native Wayland and X11, software rendering | Each backend passed both window-pixel tests (async image and tinted SVG) in JIT and Native AOT, individually and together. On Wayland, `DISPLAY` was unset and the window used no X11 connection. The image-only runs had no libX11 mapping. Distro librsvg loaded libcairo, whose `DT_NEEDED` entry for `libX11.so.6` caused all four Wayland processes rendering SVG to fail the separate loader check. |
| The headless Linux host, private Xvfb | C3b software Native AOT with xdotool covered input, XDND, CLIPBOARD/PRIMARY, WM requests and RandR. Eighteen of 23 IDs exercised their intended assertions. Three skipped and two reported pass after finding no live input-method daemon. |
| The headless Linux host, native Wayland protocol | C4b passed 12/12 Native AOT socketpairs individually and together, with no libX11 mapping. |
| The Linux workstation, C4b X11 regression | Ten Native AOT cases and all 18 Workbench checks passed on Intel UHD 630 Vulkan. |
| The Linux workstation, XWayland JIT | LX4 on C3 reached 193 passes and two skips individually and grouped after six focus-fixture retries. Its eight portable suites recorded 786/0/26. WorkbenchLinux passed 18/18. KitGalleryLinux passed 23 steps with two omissions. LX5 on C3b added both X11 icon checks, including independent readback of `_NET_WM_ICON`. |
| The Linux workstation, XWayland Native AOT | LXAOT2 on C3b ran the Linux suite and all eight portable suites. Linux recorded 195/0/2 individually and grouped, with 17 IDs excluded. The portable suites recorded 786/0/26. WorkbenchLinux passed 18/18, KitGalleryLinux passed 23 steps with two omissions at 1120×820, and the packages-only consumer passed 7/7 headless and 3/3 window checks on Intel UHD 630 Vulkan. |
| Headless Linux SDK | LXAOT1 on C3b published eleven targets with scratch SDK 11.0.100 and zero IL/AOT warnings. With the display unset and the software renderer selected, seven headless AOT runs recorded 624/0/1. D7 passed doctor, twelve clean builds and both exact Debug JIT cases. The stock package verifier's clean PATH hid NixOS clang and gcc. With the installed tools exposed under its scratch SDK path, two fresh N3 consumers each passed 37 checks and skipped four desktop checks. |

LX4 and LXAOT2 loaded existing Nix store versions of librsvg, libwebp, HarfBuzz, FriBidi and ICU 78 through process-local overrides. Neither run installed software on the workstation. The gallery omitted desktop clipboard and native accessibility export in both runtimes. XVFB1 later ran all 17 excluded IDs. The live Wayland cursor check skipped in JIT and AOT without a pointer-enter. [Wayland backend and operator check](WAYLAND-BACKEND.md), [X11 backend](LINUX-BACKEND.md).

On C4d, a second X11 client verified `WM_CLASS` and `_MOTIF_WM_HINTS` in JIT and Native AOT. On C4c, Mutter entered and left fullscreen and maximize on X11 and native Wayland. Only X11 confirmed minimize. On C4d, the minimized X11 window remained iconified for six seconds after unsolicited activation. Native Wayland minimize and restore remain unconfirmed.

An independent AT-SPI client read the app, frame, button and text field on both Linux backends. Orca inspected the X11 app, frame and button. Wayland Orca traversal and audible output remain open. On X11, IBus answered a programmatic key and XIM completed a handshake. The available IBus engines were all XKB. A C probe compiled with X11, XI2, RandR and FreeType headers printed 224 ABI values. JIT and Native AOT each checked 168. Independent comparisons matched 54 more. Two C-only sizes lack managed assertions.

## Manual checks

Operator checks remain for physical Linux input, Wayland clipboard and PRIMARY exchange, file-manager drops, Linux portal and macOS file panels, live CJK candidate selection, screen-reader speech, mixed-DPI displays and macOS Space, Dock and titlebar interactions.
