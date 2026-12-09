# Native GPU UI for .NET

GPUI.NET is an independent, unofficial reimplementation of the programming model of
[GPUI](https://www.gpui.rs/), the UI framework of the [Zed](https://github.com/zed-industries/zed) editor, in C# for
.NET 11 with [Native AOT](https://learn.microsoft.com/dotnet/core/deploying/native-aot/). The toolkit's working name is Gpx.

It is not affiliated with or endorsed by Zed Industries. GPUI's source (Apache-2.0) at commit 7c643f45 was read as a
reference for API shape and behavior; the implementation is original code. Some comments name the upstream API or file
they mirror. [Security and rights](docs/SECURITY-AND-RIGHTS.md) records the provenance scan and its limits.

## Platform status

GPUI.NET is under development. The public source implements part of GPUI's API.

| Platform | Desktop backend |
|---|---|
| Linux x64 | Native Wayland or X11, with wgpu on Vulkan or CPU rendering |
| macOS arm64 | AppKit, CoreText and Metal, with optional wgpu on Metal |
| Windows x64 | Win32, DirectWrite and wgpu on Direct3D 12 |

See [platform evidence and limits](docs/PLATFORMS.md) for desktop test results and known gaps.

## Repository layout

| Path | Contents |
|---|---|
| `src/Gpx`, `src/Gpx.Components`, `src/Gpx.Kit` | App state, layout, input and controls |
| `src/Gpx.Platform.Mac`, `src/Gpx.Platform.Windows`, `src/Gpx.Platform.Linux` | AppKit, Win32, and Linux X11 and native Wayland backends |
| `src/Gpx.Renderer.Wgpu`, `native/` | wgpu renderer, pinned download, macOS shim and Metal shaders |
| `src/Gpx.Platform.Headless`, `src/Gpx.Testing`, `src/Gpx.DevTools` | Headless rendering, UI test drivers and the opt-in inspector |
| `examples/Workbench`, `examples/WorkbenchWin`, `examples/WorkbenchLinux` | The same editable data grid, command palette and GPU panel on three desktops |
| `examples/KitGallery`, `examples/KitGalleryWin`, `examples/KitGalleryLinux` | Component gallery for each desktop |
| `examples/Counter`, `examples/CounterTests`, `tests/` | macOS counter app, portable headless example tests and test suites |
| `gx`, `gx.cmd`, `scripts/gx.cs`, `scripts/dev.sh` | Developer commands and the macOS example helper |
| `Gpx.slnx`, `packaging/`, `docs/` | Solution, local package scripts and developer guides |

## Run on Linux x64

Start with [Your first counter](docs/GETTING-STARTED.md#your-first-counter) to create a Linux app in an empty directory and test mouse and keyboard input without opening a window or fetching a GPU library.

To run examples from this checkout, use [WorkbenchLinux](examples/WorkbenchLinux) and [KitGalleryLinux](examples/KitGalleryLinux) for desktop apps, or [Gpx.Testing.Sample](examples/Gpx.Testing.Sample) and [CounterTests](examples/CounterTests) for headless tests. The `Counter`, `ActionsTodo`, `Canvas`, `StyleGallery`, `KitGallery` and `Workbench` desktop projects target `osx-arm64` by default and only run on macOS.

On Linux x64 with Nix flakes enabled, run `nix develop` at the checkout root.
It supplies SDK 11.0.100, `clang`, `lld` and the native libraries listed below, without downloading a GPU renderer.

From the checkout root, use the .NET SDK **11.0.100** pinned in `global.json`. Build Native AOT on Linux x64 with `clang` and `lld`.

Build the Linux launchers, test projects and their libraries with `dotnet build scripts/gx/linux.slnf`. Run `dotnet run --file scripts/gx.cs -- test --group portable` for headless tests with no GPU, compositor or session bus. The full `Gpx.slnx` also builds AppKit apps and needs a Mac.

| For | Libraries and environment |
|---|---|
| Native Wayland | A compositor session with `WAYLAND_DISPLAY`, `libwayland-client.so.0` and `libwayland-cursor.so.0` |
| X11 or XWayland | An X server with `DISPLAY`, `libX11.so.6`, `libXi.so.6` and `libXrandr.so.2` |
| Keyboard and text | `libxkbcommon.so.0`, `libfontconfig.so.1`, `libfreetype.so.6` and fonts. `libharfbuzz.so.0` enables complex shaping. The bidirectional text comparison tests use `libfribidi.so.0`. |
| Optional graphics libraries | A Vulkan loader and driver for wgpu rendering, `librsvg-2` and `libcairo` for SVG, and `libwebp` and `libwebpdemux` for WebP. |

### CPU rendering without wgpu

Publish these self-contained JIT examples without wgpu-native. The builds do not need a display. Run the last two commands from a Linux desktop session.

```sh
dotnet publish examples/WorkbenchLinux/WorkbenchLinux.csproj -c Release -r linux-x64 --self-contained -p:PublishAot=false -p:GpxWgpu=false -o out/WorkbenchLinux-cpu
dotnet publish examples/KitGalleryLinux/KitGalleryLinux.csproj -c Release -r linux-x64 --self-contained -p:PublishAot=false -p:GpxWgpu=false -o out/KitGalleryLinux-cpu
GPX_RENDERER=software ./out/WorkbenchLinux-cpu/Workbench
GPX_RENDERER=software ./out/KitGalleryLinux-cpu/KitGalleryLinux
```

### Optional Vulkan rendering with wgpu

Fetch the SHA-256-checked wgpu-native v29.0.1.1 archive (30 GiB free required) before publishing these variants. Run the last two commands from a Linux Wayland session with a Vulkan-capable GPU and driver.

```sh
native/wgpu/fetch.sh linux-x64
dotnet publish examples/WorkbenchLinux/WorkbenchLinux.csproj -c Release -r linux-x64 --self-contained -p:PublishAot=false -p:GpxWgpu=true -o out/WorkbenchLinux
dotnet publish examples/KitGalleryLinux/KitGalleryLinux.csproj -c Release -r linux-x64 --self-contained -p:PublishAot=false -p:GpxWgpu=true -o out/KitGalleryLinux
GPX_RENDERER=wgpu GPX_LINUX_BACKEND=wayland ./out/WorkbenchLinux/Workbench --evidence out/wb
GPX_RENDERER=wgpu ./out/KitGalleryLinux/KitGalleryLinux
```

For Native AOT in either path, change `-p:PublishAot=false` to `-p:PublishAot=true` and use a separate output directory.

Workbench's evidence command checks for a hardware Vulkan adapter, records the backend, adapter and frame checks in `out/wb/workbench-evidence.json`, and exits. The default `GPX_LINUX_BACKEND=auto` prefers Wayland with a display name or socket and a loadable client library. Set `GPX_LINUX_BACKEND=x11` to use X11.

## Run on macOS or Windows

On Apple silicon, use Xcode with the Metal Toolchain and run `scripts/dev.sh doctor` before building. On Windows x64, start with `.\gx.cmd bootstrap` and `.\gx.cmd doctor`. [macOS quickstart](QUICKSTART.md), [Windows developer commands](docs/DEV-LOOP-WINDOWS.md).

## Public checkout verification

The Vulkan JIT examples previously built Linux x64 executables from a clean source export of public commit `fc21994` on Apple silicon with SDK 11.0.100. The build used cached NuGet packages and a cached wgpu archive verified by `native/wgpu/fetch.sh linux-x64`. Desktop execution and Linux Native AOT validation used private snapshots.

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
