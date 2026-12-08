# Quickstart: macOS on Apple silicon

This gets a clean checkout from nothing to a running example, the test suites and the example self-tests.
`scripts/dev.sh` wraps the commands below; it calls only `dotnet`, Xcode's command-line tools and
`native/wgpu/fetch.sh`, installs nothing and changes no global settings. Everything it builds stays inside the checkout
(`artifacts/`, `out/`, `.tools/`).

Sections 1 through 8 use the Apple silicon helper `scripts/dev.sh` and macOS-only desktop apps such as `Counter` and `Showcase`. On Linux, skip to [Linux x64 launch](#linux-x64-launch) for WorkbenchLinux and KitGalleryLinux on X11 or native Wayland. On Windows, use `gx.cmd`, `examples/WorkbenchWin` and `examples/KitGalleryWin`. See the [Windows developer commands](docs/DEV-LOOP-WINDOWS.md).

The checkout also includes the macOS `./gx` wrapper and the cross-platform developer commands in `dotnet run --file scripts/gx.cs -- <command>`. On Windows, `gx.cmd` runs the same C# entry point.

## 1. Prerequisites

| What | Version | Notes |
|---|---|---|
| macOS on Apple silicon | 14 or newer | the native shim targets macOS 14.0; checked on macOS 26 only |
| Xcode | with its command-line tools selected (`xcode-select -p`) | builds the Objective-C shim with `clang` |
| Metal Toolchain | the Xcode component | compiles the Metal shaders; install it in Xcode (Settings > Components) or with `xcodebuild -downloadComponent MetalToolchain` |
| .NET SDK | exactly 11.0.100 | pinned in `global.json` with roll-forward disabled; install it from https://dotnet.microsoft.com/download/dotnet/11.0. If it is not the `dotnet` on your `PATH`, set `DOTNET=/path/to/dotnet` for `scripts/dev.sh` |
| Network | first build only | restore downloads NuGet packages from nuget.org (`nuget.config` lists only that source), including the Native AOT compiler package; the optional wgpu step downloads from GitHub |

Check everything without changing anything:

```sh
scripts/dev.sh doctor
```

## 2. Optional: the wgpu renderer

```sh
scripts/dev.sh fetch-wgpu        # same as: native/wgpu/fetch.sh osx-arm64
```

This downloads the official `wgpu-macos-aarch64-release.zip` asset of wgpu-native `v29.0.1.1` from the project's GitHub
releases, checks its SHA-256 against the value pinned in `native/wgpu/fetch.sh` (it refuses on a mismatch), and unpacks it
into `.tools/wgpu-native/v29.0.1.1/osx-arm64/`. Running it again does nothing once that copy is verified. The script
refuses to run with less than 30 GiB free on the volume.

- **With wgpu fetched:** examples render with wgpu (through Metal) by default; `GPX_RENDERER=metal` selects the built-in
  Metal renderer at run time, `GPX_RENDERER=wgpu` asks for wgpu explicitly.
- **Without it:** every build is Metal-only and prints a one-line note saying how to enable wgpu. To force a Metal-only build
  even when wgpu is fetched, pass `-p:GpxWgpu=false` to `dotnet`, or `--no-wgpu` to `scripts/dev.sh publish`.

A Native AOT build with wgpu links `libwgpu_native.a` into the executable. If you distribute such a binary, include the
notices listed in [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md).

## 3. Build and run the tests

```sh
scripts/dev.sh build             # dotnet build Gpx.slnx (Debug)
scripts/dev.sh test              # the seven suites in this helper
scripts/dev.sh test Gpx.Core.Tests --list              # one suite: list its tests
scripts/dev.sh test Gpx.Core.Tests --filter layout     # run the tests whose names contain "layout"
```

The suites are plain executables built on a small runner in `tests/Gpx.TestKit` (no test framework). Most run on the
headless platform in `src/Gpx.Platform.Headless`. `Gpx.Render.Tests` opens real AppKit windows and renders with Metal and
CoreGraphics; `scripts/dev.sh test` sets `GPX_NO_ACTIVATE=1` so those windows do not take focus, and points clipboard use
at a private named pasteboard.

## 4. Run an example

```sh
scripts/dev.sh run Workbench     # Debug build, JIT: dotnet run --project examples/Workbench
```

Workbench is the largest example: a sidebar, a 100,000-row data grid, a command palette and a panel the app draws itself.
Its key bindings: `cmd-k` command palette, `cmd-1` orders grid, `cmd-2` live surface panel, `cmd-b` toggle the sidebar,
`cmd-[` / `cmd-]` narrow or widen it, `cmd-f` focus the filter field.

Other examples: `Counter` (the smallest), `Showcase`, `KitGallery`, `ActionsTodo`, `Board`, `Canvas`,
`CustomElementList`, `Lists`, `Motion`, `StyleGallery`, `Text` (see `examples/`).

For a Native AOT build (one executable, no .NET runtime needed to run it):

```sh
scripts/dev.sh publish Workbench             # -> out/Workbench/Workbench
./out/Workbench/Workbench
GPX_RENDERER=metal ./out/Workbench/Workbench
scripts/dev.sh publish Counter --no-wgpu     # Metal-only build
```

## 5. Self-tests

Each macOS example app has a built-in self-test that drives the app with synthesized AppKit events inside its own process, checks
state and pixels, writes `selftest.json` and PNG captures, and exits 0 when every step passed:

```sh
scripts/dev.sh selftest Workbench                       # default renderer
scripts/dev.sh selftest Workbench --renderer metal
scripts/dev.sh selftest Workbench --background          # do not activate the app (GPX_NO_ACTIVATE=1)
```

Evidence goes to `out/selftest/<Example>-<renderer>/`. Clipboard steps use a private named pasteboard, never the general
one. The same mode works on a JIT build: `GPX_SELFTEST=1 scripts/dev.sh run Workbench` (evidence in
`artifacts/selftest/Workbench/`; set `GPX_PASTEBOARD_NAME=<any name>` there too, otherwise the clipboard steps are skipped).

## 6. Input record/replay

`Window.StartRecording(...)` (`src/Gpx/Input/Recording.cs`) records the input that reaches one window's own dispatch:
pointer, scroll, key and text events with the element each pointer event hit. Typed text is stored as lengths unless
`IncludeText` is set, and recording a real (non-headless) window requires `AllowRealInput = true`. The headless
`TestAppContext.Replay(...)` plays a recording back.

Two committed recordings in `tests/fixtures/input/` are the evidence for this: a dialog that must return focus to the
button that opened it, once with core elements and once with the Kit dialog. The replay tests record the same session again,
require the result to equal the committed file, replay the file headlessly and check that the final focus matches:

```sh
scripts/dev.sh test Gpx.Input.Tests --filter replay
scripts/dev.sh test Gpx.Kit.Tests --filter replay
```

`Gpx.DevTools.Tests` adds three checks on the same fixture and one real window: input the inspector consumes (its hotkey,
pick clicks, Escape) never reaches a running recording, and on a real Mac window `StartRecording` without
`AllowRealInput` is refused with a message saying how to opt in, while with it a synthesized click is recorded with its
element path and typed keys stay redacted:

```sh
scripts/dev.sh test Gpx.DevTools.Tests --filter replay
scripts/dev.sh test Gpx.DevTools.Tests --filter mac-recording   # opens one background window
```

Use `./gx record <fixture>` only when a behavior change is intended. It passes `--record-fixture` to the owning test,
which validates the replay before replacing the fixture. Review the diff.

## 7. Dev inspector (opt-in, Debug by default)

`src/Gpx.DevTools` is an element inspector: it highlights the element under the pointer, selects one on click and shows
its bounds, styles, focus and input state in a panel. No example enables it. To try it in an example, add the import to its
`.csproj`:

```xml
<Import Project="$(GpxRoot)src/Gpx.DevTools/build/Gpx.DevTools.targets" />
```

and install it on the window when it opens, e.g. in `examples/Counter/Program.cs`:

```csharp
(window, cx) =>
{
#if GPX_DEVTOOLS
    Gpx.DevTools.Inspector.Install(window);
#endif
    return cx.New<Counter>(cx => new Counter(window, cx));
}
```

The import adds the reference and `GPX_DEVTOOLS` symbol to ordinary Debug builds and `dotnet run`, even if the project
sets `PublishAot=true`. Release builds and `dotnet publish` with Native AOT exclude the inspector unless you pass
`-p:GpxDevTools=true`. `cmd-alt-i` turns the inspector on in pick mode, then stops picking, then turns it off. `Escape`
leaves pick mode, then, while an element is selected, turns the inspector off; with nothing picked or selected, `Escape`
goes to the app. Every key or click the inspector handles is consumed whole (down and up), so the app never sees half of it.
In pick mode the pointer highlights elements and a click selects one instead of reaching
the app. `Gpx.DevTools.Tests` checks the hotkey, picking, selection and the overlay on the headless platform; on a real
window only the install shown above was checked (the Counter self-test still passes with it).

## 8. Hot reload

```sh
scripts/dev.sh watch Counter         # dotnet watch --project examples/Counter (Debug, JIT)
```

Save a C# change and `dotnet watch` applies it to the running app; Gpx then redraws every window. Some edits are applied
but cannot show in the running app because existing objects keep their old state: a view or entity type gains instance
fields, a constructor or field initializer changes, or `Main`/the `Application.Run` setup changes. For those, Debug builds
print one `GPX_HOT_RELOAD_HINT` line on stderr naming the type and the reason; press `Ctrl+R` in the `dotnet watch`
terminal to restart. Each applied update also prints a `GPX_HOT_RELOAD {...}` line with the updated types. Changes under
`native/` (Objective-C, Metal shaders) are not hot-reloaded; restart to rebuild them. Release and Native AOT builds contain
none of this code.

If `dotnet watch` fails with "is of an invalid length for use with domain sockets", your `TMPDIR` path is too long for a
Unix socket; use the default macOS temporary folder.

## macOS clean-checkout verification

The commands below ran on an Apple silicon Mac (macOS 26, Xcode with the Metal Toolchain) from a clean checkout
of public revision `0b2f999`, with `DOTNET` pointing at an official .NET SDK 11.0.100, an empty environment except a stock `PATH`
(`/usr/bin:/bin:/usr/sbin:/sbin`), empty NuGet and home folders, and the system `/bin/bash` (3.2):

| Step | Result |
|---|---|
| `doctor` | reports ready; with `DOTNET` pointing at a missing file it reports the SDK as FAIL and exits 1 |
| `publish Counter` before `fetch-wgpu` | restores from nuget.org, prints the Metal-only note, 0 trim/AOT warnings; `selftest Counter --background` 7/7 on Metal |
| `fetch-wgpu` | downloads and verifies the pinned asset; a second run reports it already present |
| `build` | 0 warnings, 0 errors |
| `test` | all 7 suites pass: Core 215, Input 89, Style 149, Kit 50, DevTools 16, Render 124, CounterTests 7 |
| `test ... --filter replay` on Gpx.Input.Tests / Gpx.Kit.Tests / Gpx.DevTools.Tests, and `--filter mac-recording` | 5/5, 1/1, 3/3 and 1/1; committed fixtures unchanged |
| `publish Workbench`, `selftest Workbench --background`, `selftest Workbench --renderer metal --background` | 0 trim/AOT warnings; 40/40 on wgpu, 40/40 on Metal |
| `GPX_SELFTEST=1 scripts/dev.sh run Workbench` (JIT) | 40/40 |
| `watch Counter`, then a string edit in `examples/Counter/Counter.cs`, then a new field in the view | the first edit was applied (`GPX_HOT_RELOAD` line naming the view type); the second printed `GPX_HOT_RELOAD_HINT ... gained field(s)` |
| inspector opt-in above, applied to Counter | Debug: the build includes `Gpx.DevTools` and the self-test passes 7/7; Release Native AOT: no `Gpx.DevTools` code in the executable |

## Linux x64 launch

From the checkout root, use the .NET SDK **11.0.100** pinned in `global.json`. Build Native AOT on Linux x64 with `clang` and `lld`.

For examples that do not need a compositor, run `dotnet run --project examples/Gpx.Testing.Sample` or `dotnet run --project examples/CounterTests`. Both run on Linux without a display or a GPU.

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

Workbench's evidence command checks for a hardware Vulkan adapter, records the backend, adapter and frame checks in `out/wb/workbench-evidence.json`, and exits. The default `GPX_LINUX_BACKEND=auto` prefers Wayland when `WAYLAND_DISPLAY` is set and the client library loads. Set `GPX_LINUX_BACKEND=x11` to use X11.

The Vulkan JIT examples previously built Linux x64 executables from a clean source export of public commit `fc21994` on Apple silicon with SDK 11.0.100. The build used cached NuGet packages and a cached wgpu archive verified by `native/wgpu/fetch.sh linux-x64`. Desktop execution and Linux Native AOT validation used private snapshots. Both JIT and Native AOT ran on XWayland and native Wayland. The Wayland runs used GNOME Mutter 50.5 on Intel UHD 630 Vulkan with `DISPLAY` unset.
