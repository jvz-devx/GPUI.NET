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

See [Platforms and support policy](docs/PLATFORMS.md) for what was tested on each desktop and the known limitations.

## Documentation

New to GPUI.NET? Read these in order:

1. This README, for what the project is and how to run it.
2. [Getting started](docs/GETTING-STARTED.md): write and test a counter app, then run Workbench on Linux, Windows or macOS.
3. [API guide](docs/API-GUIDE.md): "to do X, write Y" for entities, views, elements, actions, focus and lists.
4. As you need them: [input, focus and key bindings](docs/API-INPUT.md), [styling](docs/STYLING.md) and
   [Kit components](docs/KIT.md).
5. [Testing your UI](docs/TESTING.md) with `Gpx.Testing`, and [accessibility](docs/ACCESSIBILITY.md).
6. [Platforms and support policy](docs/PLATFORMS.md): what runs where, and what does not work yet.

Contributing, or want to know how it works inside:

| Topic | Read |
|---|---|
| Build, test, `pr-check`, hot reload, the inspector, input replay | [Dev loop](docs/DEV-LOOP.md) |
| NuGet packages, CI and releases | [Packaging](docs/PACKAGING.md) |
| API baselines and compatibility rules | [Versioning](docs/VERSIONING.md) |
| Renderers | [Rendering on macOS](docs/RENDERING.md), [wgpu](docs/WGPU.md) |
| Platform backends | [Windows](docs/WINDOWS-BACKEND.md), [Linux and X11](docs/LINUX-BACKEND.md), [Wayland](docs/WAYLAND-BACKEND.md), [macOS window chrome](docs/WINDOW-CHROME.md) |
| Performance checks | [HeadlessBench](bench/Gpx.HeadlessBench/README.md) |
| Provenance, dependencies and licence | [Security and rights](docs/SECURITY-AND-RIGHTS.md) |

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

Fetch the SHA-256-checked wgpu-native v29.0.1.1 archive before publishing these variants. The script needs 30 GiB free by default; `GPX_MIN_FREE_GIB` lowers that to as little as 10. Run the last two commands from a Linux Wayland session with a Vulkan-capable GPU and driver.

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

On Apple silicon, use Xcode with the Metal Toolchain and run `scripts/dev.sh doctor` before building. On Windows x64, start with `.\gx.cmd bootstrap` and `.\gx.cmd doctor`. [Workbench on macOS](docs/GETTING-STARTED.md#workbench-on-macos), [Windows developer commands](docs/DEV-LOOP.md#windows-commands).

## Verification

[Before a pull request](docs/DEV-LOOP.md#before-a-pull-request-linux-macos-windows) lists the headless checks every change must pass. [Platforms](docs/PLATFORMS.md) records what was tested on macOS, Windows and Linux desktops and the known limitations. GitHub Actions builds Release with `-warnaserror` and runs the portable suites on Linux x64, macOS arm64 and Windows x64; tags `v*` run the [release workflow](docs/PACKAGING.md#release-workflow).

## Packages and releases

The `Gpx.*` NuGet packages are released together at one version. Public prereleases use versions such as
`0.1.0-preview.1` and make no compatibility promise before 1.0. Builds ending in `-local` are local test builds that are never
published. [Packaging](docs/PACKAGING.md) ·
[Versioning](docs/VERSIONING.md) · [Support policy](docs/PLATFORMS.md#support-policy).

## Security

Report vulnerabilities privately as described in [SECURITY.md](SECURITY.md). Do not open public issues for them.

## Third-party components

[Third-party notices](THIRD_PARTY_NOTICES.md).

## License

GPUI.NET is licensed under the [MIT License](LICENSE), Copyright (c) 2026 jvz-devx. Third-party material keeps its own
license; see the notices above.
