# Native GPU UI for .NET

GPUI.NET is an independent, unofficial reimplementation of the programming model of [GPUI](https://www.gpui.rs/), the UI
framework of the [Zed](https://github.com/zed-industries/zed) editor, in C# for .NET 11 with
[Native AOT](https://learn.microsoft.com/dotnet/core/deploying/native-aot/). The toolkit's working name is Gpx.

It is not affiliated with or endorsed by Zed Industries. GPUI's source (Apache-2.0) at commit 7c643f45 was read as a
reference for API shape and behavior; the implementation is original code, and some comments name the upstream API or
file they mirror. [Security and rights](docs/SECURITY-AND-RIGHTS.md) records the provenance scan and its limits.

## Platform status

GPUI.NET is under development and implements part of GPUI's API.

| Platform | Desktop backend |
|---|---|
| Linux x64 | Native Wayland or X11, with wgpu on Vulkan or CPU rendering |
| macOS arm64 | AppKit, CoreText and Metal, with optional wgpu on Metal |
| Windows x64 | Win32, DirectWrite, wgpu on Direct3D 12, [opt-in Direct3D 11](docs/WINDOWS-BACKEND.md#direct3d-11) and GDI fallback |

[Platforms and support policy](docs/PLATFORMS.md) lists what was tested on each desktop and the known limitations.

## Create an app

With the .NET 11 SDK on Windows, macOS or Linux:

```sh
dotnet new install Gpx.Templates
dotnet new gpx-app -n Hello
cd Hello
dotnet test
dotnet run --project Hello
```

That is one app project for all three desktops and a headless UI test project. Name the version for a prerelease
(`Gpx.Templates::0.1.0-preview.1`). Until the packages are on nuget.org,
install the template from a folder of Gpx packages and pass `--feed <folder>`;
[Getting started](docs/GETTING-STARTED.md#create-an-app-from-the-template) has the details and the Native AOT publish.

## Documentation

Read in this order: this README; [Getting started](docs/GETTING-STARTED.md) (create an app from the template, then
build one by hand and run Workbench on Linux, Windows or macOS); the [API guide](docs/API-GUIDE.md) ("to do X, write Y"). Then, as needed:
[input, focus and key bindings](docs/API-INPUT.md), [styling](docs/STYLING.md), [Kit components](docs/KIT.md),
[testing your UI](docs/TESTING.md) with `Gpx.Testing`, [accessibility](docs/ACCESSIBILITY.md) and
[platforms](docs/PLATFORMS.md).

For contributors:

| Topic | Read |
|---|---|
| Build, test, `pr-check`, hot reload, the inspector, input replay | [Dev loop](docs/DEV-LOOP.md) |
| NuGet packages, CI and releases | [Packaging](docs/PACKAGING.md) |
| API baselines and compatibility rules | [Versioning](docs/VERSIONING.md) |
| Compile-time checks (GPX rules), suppressing them, writing a rule | [Analyzers](docs/ANALYZERS.md) |
| Renderers | [Rendering on macOS](docs/RENDERING.md), [wgpu](docs/WGPU.md) |
| Platform backends | [Windows](docs/WINDOWS-BACKEND.md), [Linux and X11](docs/LINUX-BACKEND.md), [Wayland](docs/WAYLAND-BACKEND.md), [macOS window chrome](docs/WINDOW-CHROME.md) |
| Performance checks | [HeadlessBench](bench/Gpx.HeadlessBench/README.md) |
| Provenance, dependencies and licence | [Security and rights](docs/SECURITY-AND-RIGHTS.md) |

## Repository layout

| Path | Contents |
|---|---|
| `src/Gpx`, `src/Gpx.Components`, `src/Gpx.Kit` | App state, layout, input and controls |
| `src/Gpx.Platform.Mac`, `src/Gpx.Platform.Windows`, `src/Gpx.Platform.Linux` | AppKit, Win32, and Linux X11 and native Wayland backends |
| `src/Gpx.Renderer.Wgpu`, `native/` | wgpu renderer, pinned source build, macOS shim and Metal shaders |
| `src/Gpx.Platform.Headless`, `src/Gpx.Testing`, `src/Gpx.DevTools` | Headless rendering, UI test drivers and the opt-in inspector |
| `src/Gpx.Desktop`, `src/Gpx.Templates` | One reference for all three desktops, and the `gpx-app` template |
| `examples/Workbench`, `examples/WorkbenchWin`, `examples/WorkbenchLinux` | The same editable data grid, command palette and GPU panel on three desktops |
| `examples/KitGallery`, `examples/KitGalleryWin`, `examples/KitGalleryLinux` | Component gallery for each desktop |
| `examples/Counter`, `examples/CounterTests`, `tests/` | macOS counter app, portable headless example tests and test suites |
| `gx`, `gx.cmd`, `scripts/gx.cs`, `scripts/dev.sh` | Developer commands and the macOS example helper |
| `Gpx.slnx`, `packaging/`, `docs/` | Solution, local package scripts and developer guides |

## Run on Linux x64

For your own app, start from the [template](#create-an-app). From this checkout, run [WorkbenchLinux](examples/WorkbenchLinux)
and [KitGalleryLinux](examples/KitGalleryLinux) on a desktop, or [Gpx.Testing.Sample](examples/Gpx.Testing.Sample) and
[CounterTests](examples/CounterTests) headless. `Counter`, `ActionsTodo`, `Canvas`, `StyleGallery`, `KitGallery` and
`Workbench` target `osx-arm64` and run only on macOS.

Use the .NET SDK **11.0.100** pinned in `global.json`; Native AOT on Linux x64 needs `clang` and `lld`. With Nix flakes,
`nix develop` at the checkout root supplies the SDK, `clang`, `lld` and the native libraries below, without a GPU
renderer. `dotnet build scripts/gx/linux.slnf` builds the Linux launchers, test projects and their libraries;
`dotnet run --file scripts/gx.cs -- test --group portable` runs the headless tests (no GPU, compositor or session bus).
The full `Gpx.slnx` also builds AppKit apps and needs a Mac.

| For | Libraries and environment |
|---|---|
| Native Wayland | A compositor session with `WAYLAND_DISPLAY`, `libwayland-client.so.0` and `libwayland-cursor.so.0` |
| X11 or XWayland | An X server with `DISPLAY`, `libX11.so.6`, `libXi.so.6` and `libXrandr.so.2` |
| Keyboard and text | `libxkbcommon.so.0`, `libfontconfig.so.1`, `libfreetype.so.6` and fonts. `libharfbuzz.so.0` enables complex shaping. The bidirectional text comparison tests use `libfribidi.so.0`. |
| Optional graphics libraries | A Vulkan loader and driver for wgpu rendering, `librsvg-2` and `libcairo` for SVG, and `libwebp` and `libwebpdemux` for WebP. |

### CPU rendering without wgpu

These self-contained JIT builds need no display; run the last two commands in a Linux desktop session.

```sh
dotnet publish examples/WorkbenchLinux/WorkbenchLinux.csproj -c Release -r linux-x64 --self-contained -p:PublishAot=false -p:GpxWgpu=false -o out/WorkbenchLinux-cpu
dotnet publish examples/KitGalleryLinux/KitGalleryLinux.csproj -c Release -r linux-x64 --self-contained -p:PublishAot=false -p:GpxWgpu=false -o out/KitGalleryLinux-cpu
GPX_RENDERER=software ./out/WorkbenchLinux-cpu/Workbench
GPX_RENDERER=software ./out/KitGalleryLinux-cpu/KitGalleryLinux
```

### Optional Vulkan rendering with wgpu

`native/wgpu/fetch.sh` builds [pinned wgpu-native sources](docs/WGPU.md#2-pin-and-provenance) with rustup, Cargo, clang and libclang (30 GiB free by default;
`GPX_MIN_FREE_GIB` lowers it to as little as 10). Run the last two commands in a Wayland session with a Vulkan-capable
GPU and driver.

```sh
native/wgpu/fetch.sh linux-x64
dotnet publish examples/WorkbenchLinux/WorkbenchLinux.csproj -c Release -r linux-x64 --self-contained -p:PublishAot=false -p:GpxWgpu=true -o out/WorkbenchLinux
dotnet publish examples/KitGalleryLinux/KitGalleryLinux.csproj -c Release -r linux-x64 --self-contained -p:PublishAot=false -p:GpxWgpu=true -o out/KitGalleryLinux
GPX_RENDERER=wgpu GPX_LINUX_BACKEND=wayland ./out/WorkbenchLinux/Workbench --evidence out/wb
GPX_RENDERER=wgpu ./out/KitGalleryLinux/KitGalleryLinux
```

For Native AOT, use `-p:PublishAot=true` and a separate output directory. Workbench's `--evidence` checks for a hardware
Vulkan adapter, records the backend, adapter and frame checks in `out/wb/workbench-evidence.json`, and exits. The
default `GPX_LINUX_BACKEND=auto` prefers Wayland when there is a display name or socket and a loadable client library;
`GPX_LINUX_BACKEND=x11` forces X11.

## Run on macOS or Windows

For your own app, start from the [template](#create-an-app); it needs only the .NET SDK (and the platform's C++
toolchain for Native AOT). To build this checkout on Apple silicon, install Xcode with the Metal Toolchain and run
`scripts/dev.sh doctor` before building. On Windows x64,
start with `.\gx.cmd bootstrap` and `.\gx.cmd doctor`. See [Workbench on macOS](docs/GETTING-STARTED.md#workbench-on-macos)
and the [Windows developer commands](docs/DEV-LOOP.md#windows-commands).

## Verification

[Before a pull request](docs/DEV-LOOP.md#before-a-pull-request-linux-macos-windows) lists the headless checks every
change must pass. GitHub Actions builds Release with `-warnaserror` and runs the portable suites on Linux x64, macOS
arm64 and Windows x64; `v*` tags run the [release workflow](docs/PACKAGING.md#release-workflow).

## Packages and releases

The `Gpx.*` NuGet packages are released together at one version. Public prereleases such as `0.1.0-preview.1` make no
compatibility promise before 1.0; `-local` builds are local test builds and never published.
[Packaging](docs/PACKAGING.md) · [Versioning](docs/VERSIONING.md) · [Support policy](docs/PLATFORMS.md#support-policy).

## Security

Report vulnerabilities privately as described in [SECURITY.md](SECURITY.md), not in public issues.

## License

GPUI.NET is licensed under the [MIT License](LICENSE), Copyright (c) 2026 jvz-devx. Third-party material keeps its own
license; see the [third-party notices](THIRD_PARTY_NOTICES.md).
