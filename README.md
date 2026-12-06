# Native GPU UI for .NET

GPUI.NET is an independent, unofficial clean-room reimplementation of the programming model of
[GPUI](https://www.gpui.rs/), the UI framework of the [Zed](https://github.com/zed-industries/zed) editor, in C# for
.NET 11 with [Native AOT](https://learn.microsoft.com/dotnet/core/deploying/native-aot/). The toolkit's working name is Gpx.

It is not affiliated with or endorsed by Zed Industries. No GPUI source code, shaders, comments, tests or assets are
copied. The implementation is written from GPUI's public API shape and observable behavior; some comments name the
upstream API or file they mirror.

## Platform status

GPUI.NET is under development. The public source implements part of GPUI's API, and the project has made no release.

| Platform | Desktop backend in the public checkout at `e728e6ba` | Private validation of unreleased snapshots |
|---|---|---|
| macOS arm64 | AppKit, CoreText and Metal, with optional wgpu on Metal | Apple silicon ran JIT and Native AOT suites. Six examples ran with both renderers in both modes. |
| Windows x64 | Win32, DirectWrite and wgpu on Direct3D 12 | On a Windows 11 VM with Intel graphics, Workbench passed 26/26 and KitGallery passed 25/25 in both JIT and Native AOT. |
| Linux x64, X11 | X11 with wgpu on Vulkan or CPU rendering | Workbench passed 18/18 in JIT and Native AOT under XWayland on Intel UHD 630 Vulkan. Separate Xvfb tests exercised software rendering. |
| Linux x64, native Wayland | Wayland with wgpu on Vulkan or shared-memory CPU rendering | On bare-metal GNOME Shell 50.4 / Mutter 50.5 with Intel UHD 630 Vulkan and `DISPLAY` unset, both JIT and Native AOT presented frames. Native AOT Workbench passed 14/14 and the gallery passed all 23 executed steps. |

The C4f review of the private C4e snapshot verifies 90 of 95 required feature rows. On C4c, asynchronously decoded images and tinted SVGs produced the expected window pixels on native Wayland and X11 in JIT and Native AOT. On Wayland, `DISPLAY` was unset and the window used no X11 connection. For SVG, the distro's librsvg loaded libcairo, whose `DT_NEEDED` entry mapped `libX11.so.6`. The separate zero-libX11 check failed in all four Wayland processes rendering SVG. Five required rows remain open for window behavior, input method checks and macOS file panels.

Windows verified Open and Save acceptance and cancellation in JIT and Native AOT. The console exposed one 640×480 mode. A larger desktop and Windows CJK input remain untested. On macOS, eleven C4e JIT suites recorded 1,201 passes, no failures and 183 skips.

In private headless sessions, X11/Anthy committed 日本 and native Wayland/Fcitx5 committed 你好. Both kept the committed text after a second composition was cancelled. On headless Sway, Orca inspected the application, frame, button and text entry. The X11 desktop had already passed its scoped Orca check. Sway also exchanged both clipboard selections with independent clients. On Xvfb, the C4e activation request carried the X server's press time. The earlier unsolicited restore on Mutter failed with exit 5.

On bare-metal Mutter, physical input verified the Wayland cursor in JIT and Native AOT, clipboard exchange with GTK4, a Nautilus file drop, X11 pointer and keyboard delivery, and Open and Save on both backends. Both targets restored after a sibling click and Overview selection. Alt+Tab alone left them hidden. In a headless native Wayland session, the URI-list round trip passed alone and with the socketpair drop test in both JIT and Native AOT. All four processes ran with `DISPLAY` unset and mapped zero libX11 libraries. Visible CJK candidate placement and screen-reader speech remain open. The five active-Mac checks cover window behavior, candidate placement, file panels, VoiceOver and mixed-DPI displays. [Platform evidence and limits](docs/PLATFORMS.md).

## Repository layout

| Path | Contents |
|---|---|
| `src/Gpx`, `src/Gpx.Components`, `src/Gpx.Kit` | App state, layout, input and controls |
| `src/Gpx.Platform.Mac`, `src/Gpx.Platform.Windows`, `src/Gpx.Platform.Linux` | AppKit, Win32, and Linux X11 and native Wayland backends |
| `src/Gpx.Renderer.Wgpu`, `native/` | wgpu renderer, pinned download, macOS shim and Metal shaders |
| `src/Gpx.Platform.Headless`, `src/Gpx.Testing`, `src/Gpx.DevTools` | Headless rendering, UI test drivers and the opt-in inspector |
| `examples/Workbench`, `examples/WorkbenchWin`, `examples/WorkbenchLinux` | The same editable data grid, command palette and GPU panel on three desktops |
| `examples/KitGallery`, `examples/KitGalleryWin`, `examples/KitGalleryLinux` | Component gallery for each desktop |
| `examples/Counter`, `examples/CounterTests`, `tests/` | First example, headless example tests and test suites |
| `gx`, `gx.cmd`, `scripts/gx.cs`, `scripts/dev.sh` | Developer commands and the macOS example helper |
| `Gpx.slnx`, `packaging/`, `docs/` | Solution, local package scripts and developer guides |

## Run on Linux x64

From the checkout root, use the .NET SDK **11.0.100** pinned in `global.json`. Build Native AOT on Linux x64 with `clang` and `lld`.

| For | Libraries and environment |
|---|---|
| Native Wayland | A compositor session with `WAYLAND_DISPLAY`, `libwayland-client.so.0` and `libwayland-cursor.so.0` |
| X11 or XWayland | An X server with `DISPLAY`, `libX11.so.6`, `libXi.so.6` and `libXrandr.so.2` |
| Keyboard and text | `libxkbcommon.so.0`, `libfontconfig.so.1`, `libfreetype.so.6` and fonts. `libharfbuzz.so.0` enables complex shaping. The bidirectional text comparison tests use `libfribidi.so.0`. |
| Rendering | A Vulkan loader and driver for GPU rendering. Optional image support uses `librsvg-2` and `libcairo` for SVG, `libwebp` and `libwebpdemux` for WebP. |

Fetch the SHA-256-checked wgpu-native v29.0.1.1 archive (30 GiB free required) and publish the self-contained JIT examples.

```sh
native/wgpu/fetch.sh linux-x64
dotnet publish examples/WorkbenchLinux/WorkbenchLinux.csproj -c Release -r linux-x64 --self-contained -p:PublishAot=false -o out/WorkbenchLinux
dotnet publish examples/KitGalleryLinux/KitGalleryLinux.csproj -c Release -r linux-x64 --self-contained -p:PublishAot=false -o out/KitGalleryLinux
```

For Native AOT, change `-p:PublishAot=false` to `-p:PublishAot=true`. From a Linux Wayland session, run the GPU check or open the gallery.

```sh
GPX_LINUX_BACKEND=wayland ./out/WorkbenchLinux/Workbench --evidence out/wb
./out/KitGalleryLinux/KitGalleryLinux
```

Workbench records the backend, adapter and frame checks in `out/wb/workbench-evidence.json` and exits. The default `GPX_LINUX_BACKEND=auto` prefers Wayland when `WAYLAND_DISPLAY` is set and the client library loads. Set `GPX_LINUX_BACKEND=x11` to use X11. For an interactive run without Vulkan, use `GPX_RENDERER=software ./out/WorkbenchLinux/Workbench`. The evidence command checks for a hardware Vulkan adapter.

## Run on macOS or Windows

On Apple silicon, use Xcode with the Metal Toolchain and run `scripts/dev.sh doctor` before building. On Windows x64, start with `.\gx.cmd bootstrap` and `.\gx.cmd doctor`. [macOS quickstart](QUICKSTART.md), [Windows developer commands](docs/DEV-LOOP-WINDOWS.md).

## Public checkout verification

The two JIT publish commands above built Linux x64 executables from a clean source export of public commit `fc21994` on Apple silicon with SDK 11.0.100. The build used cached NuGet packages and a cached wgpu archive verified by `native/wgpu/fetch.sh linux-x64`. Desktop execution and Linux Native AOT validation used private snapshots.

On an Apple silicon Mac with .NET SDK 11.0.100 and Xcode, from a clean copy of the public source at `0b2f999`, with wgpu-native fetched
by `native/wgpu/fetch.sh`:

| Check | Result |
|---|---|
| `dotnet build Gpx.slnx` (Debug) | succeeds with 0 warnings |
| Test suites (`dotnet run --project tests/<suite>`, Debug, JIT) | Gpx.Core.Tests 215/215, Gpx.Input.Tests 89/89, Gpx.Style.Tests 149/149, Gpx.Kit.Tests 50/50, Gpx.DevTools.Tests 16/16, Gpx.Render.Tests 124/124, CounterTests 7/7 |
| The same 7 suites published with Native AOT (Release) | 0 trim/AOT warnings; the same counts, all passing |
| Hot reload (`dotnet watch` on Counter) | an edit to a string in the view was applied to the running app; adding a field printed the restart hint |
| Native AOT publish (`osx-arm64`) of all 12 example apps, and of Counter without wgpu (`-p:GpxWgpu=false`) | all succeed with 0 trim/AOT warnings; each executable links only libraries and frameworks that ship with macOS |
| Counter self-test (clicks, key bindings, pixel probes on a captured frame) | 7/7 steps on wgpu, 7/7 on Metal, 7/7 on Metal in the build without wgpu |
| Showcase self-test (shared state, keyboard, text input incl. IME marked text, private-pasteboard copy/paste, Tab focus, 10,000-row list, scrolling, resize, opening and closing windows, in-process accessibility queries) | 36/36 steps on wgpu, 36/36 on Metal |
| KitGallery self-test (dialog focus trap and restore, menu and palette by keyboard, grid range selection, copy and sort, theme switch, in-process accessibility queries) | 22/22 steps on wgpu, 22/22 on Metal |
| ActionsTodo 18, Board 8, Canvas 14, CustomElementList 9, Lists 19, Motion 11, StyleGallery 17, Text 8 self-test steps | all pass on wgpu and on Metal |
| Workbench self-test (100,000-row grid: scrolling, jump to last row, range selection, copy, inline edit commit and cancel; filter and name fields; dialog focus restore; split view resize; command palette; dark theme; app-drawn panel: pixels change, pointer input reaches the app, pause; GPU mode with a WGSL shader on wgpu or an MSL shader on Metal, checked by pixel probes, including after a resize) | 40/40 steps on wgpu, 40/40 on Metal |

These macOS self-tests sent synthetic AppKit events within the process. The macOS quickstart records the clean environment and command results for `0b2f999`.

## Third-party components

[Third-party notices](THIRD_PARTY_NOTICES.md).

## License

No license has been published for this project's own files yet. Until one is added, no rights to reuse them are granted. Third-party material keeps its own license.
