# Getting started with GPUI.NET

## Run examples from a clone

Run these commands from the checkout root with .NET SDK 11.0.100 on PATH. The same names work on
[Linux x64](#workbench-on-linux-x64), [Windows x64](#workbench-on-windows-x64) and
[Apple silicon](#workbench-on-macos). A desktop example needs a session. On macOS, install Xcode and its
Metal Toolchain to build the native shim. To try the tests without a window, run the last command.

```sh
dotnet run --file scripts/gx.cs -- run                    # list examples
dotnet run --file scripts/gx.cs -- run Workbench          # editable grid and live surface
dotnet run --file scripts/gx.cs -- run KitGallery         # controls and themes
dotnet run --file scripts/gx.cs -- run Notes              # notes editor and settings
dotnet run --file scripts/gx.cs -- run Inbox              # messages, images and menus
dotnet run --file scripts/gx.cs -- run Counter            # clicks and keyboard shortcuts
dotnet run --file scripts/gx.cs -- run ActionsTodo        # shared state across windows
dotnet run --file scripts/gx.cs -- run Canvas             # drawing and hit testing
dotnet run --file scripts/gx.cs -- run StyleGallery       # layout and typography
dotnet run --file scripts/gx.cs -- run Gpx.Testing.Sample # headless sign-up tests
```

Short forms: `./gx run Notes` on Linux or on macOS after `./gx bootstrap --no-run --no-wgpu`,
and `.\gx.cmd run Notes` in Windows PowerShell. Omit the name to list examples. Names ignore case.
Pass example arguments after `--`, for example `./gx run Workbench -- --evidence out/wb` on Linux.

The runner builds for the current host and uses the pinned wgpu library if staged. Without it, you can still
open a window using the platform renderer. To request wgpu, set `GPX_RENDERER=wgpu` before running the command.
If the library is missing, the runner calls [native/wgpu/fetch.sh](../native/wgpu/fetch.sh) to build it.
That first build needs network access, 30 GiB free by default, rustup, Cargo, clang and libclang. Windows
also needs Git Bash and MSVC. Linux wgpu needs a Vulkan driver. Unset the variable to skip the native wgpu build.

## Create an app from the template

The `gpx-app` template makes a solution with one desktop app for Windows, macOS and Linux and an xUnit project that
clicks through its UI headless. It needs no checkout of this repository.

| You need | Windows x64 | macOS on Apple silicon | Linux x64 |
|---|---|---|---|
| To build, test and run | .NET 10 or 11 SDK | .NET 10 or 11 SDK | .NET 10 or 11 SDK; a Wayland or X11 session with `libxkbcommon`, `fontconfig` and `freetype` for the window |
| For a Native AOT publish | Visual Studio Build Tools with "Desktop development with C++" | Xcode command-line tools | `clang` and the zlib headers (`zlib1g-dev`, `zlib-devel`) |

Install the preview template from nuget.org and create a project. The packages are named `Gpx.*`. The `GPUI.NET` package on
nuget.org belongs to [a different project](https://github.com/akeit0/gpui-dotnet).

```sh
dotnet new install Gpx.Templates@0.1.0-preview.3
dotnet new gpx-app -n Hello
cd Hello
dotnet test                       # 3 UI tests, no window or GPU needed
dotnet run --project Hello        # opens the window
```

The same commands work in PowerShell. Before 1.0 every release is a prerelease, so include the version (`@0.1.0-preview.3`);
for future stable releases, `dotnet new install Gpx.Templates` works without a version suffix.

From `0.1.0-preview.4`, `dotnet new gpx-app -lang "F#" -n Hello` creates the app in F#. See
[Using Gpx from F#](FSHARP.md).

To test packages from a local folder instead (for example `.nupkg` files downloaded from a
[GitHub Release](https://github.com/jvz-devx/GPUI.NET/releases) or built locally below), install the template from that
folder and pass `--feed` to `dotnet new`. The template then writes a `nuget.config` that takes `Gpx.*` from the folder
and everything else from nuget.org:

```sh
dotnet new install ~/gpx-feed/Gpx.Templates.0.1.0-preview.3.nupkg
dotnet new gpx-app -n Hello --feed ~/gpx-feed
```

`--feed` must be an absolute path. The template references the Gpx version it was packed with; `--gpx-version` picks
another one.

What you get:

| Path | Contents |
|---|---|
| `Hello/Program.cs` | `DesktopApp.Run` opens the window with the backend for the OS the app starts on. `--smoke` draws three frames and exits. |
| `Hello/MainView.cs` | The view: a counter and a dark-mode switch built from [Kit components](KIT.md). |
| `Hello.Tests/MainViewTests.cs` | xUnit v3 tests that find controls by role and name, click them and check the result ([Testing](TESTING.md)). |
| `global.json` | Selects the Microsoft.Testing.Platform runner for `dotnet test`. It does not pin an SDK. |
| `.agents/skills/gpx-app/` | [Gpx app skill](../src/Gpx.Templates/content/gpx-app/.agents/skills/gpx-app/SKILL.md) for Codex and other coding agents. `CLAUDE.md` points Claude Code to the same files. |

For an existing app, copy the `gpx-app` skill directory to `.agents/skills/` or `.claude/skills/` in the
solution root. Ask the agent to use `gpx-app` to add a control and test it by role and accessible name.

Every Gpx package brings the Gpx [analyzers](ANALYZERS.md), so `dotnet build -warnaserror` reports Gpx mistakes as
errors.

### Publish one native executable

`Hello.csproj` sets `PublishAot`. Publish on the OS you target:

```sh
dotnet publish Hello -r linux-x64      # or win-x64, osx-arm64
```

The output in `Hello/bin/Release/net10.0/<rid>/publish/` is the executable, its debug symbols and, on Windows and Linux,
the wgpu library. Native AOT keeps only that OS's backend: a Linux executable has no Win32 or AppKit code. On macOS the
AppKit/Metal native shim is linked in (wgpu is omitted by default; pass `-p:GpxWgpu=true` to link it too), so there is no library to ship next to the executable. A Windows build that uses wgpu needs the Visual C++
2015-2022 runtime on the machine it runs on.

The template omits managed stack traces in Native AOT Release publishes. Add `-p:StackTraceSupport=true` to
keep exception stacks. For a smaller executable, try `-p:OptimizationPreference=Size` and measure your workload.
See the [size measurements](../bench/compare/REPORT.md#size) for the startup and CPU tradeoff.

### Add components

`Gpx.Kit` comes as a package. To change a component's code, copy it into your app from a checkout with `./gx add` on
macOS or `scripts/gx/add.sh` on Linux (bash scripts; there is no Windows command yet). The copy goes into `Controls/`
under your app's namespace ([Source ownership](KIT.md#source-ownership)).

### Time it yourself

[`packaging/first-hour.cs`](../packaging/first-hour.cs) runs these steps in a fresh directory with an empty NuGet cache
and times each one: template install, `dotnet new`, `build -warnaserror`, `test`, the window smoke run, and with `--aot`
a Native AOT publish that must contain only this OS's backend and natives. Linux CI runs it under Xvfb on every push.

```sh
dotnet run --file packaging/first-hour.cs -- --feed ~/gpx-feed --aot --work /tmp/first-hour
dotnet run --file packaging/first-hour.cs -- --pack --aot --work /tmp/first-hour    # Linux or Windows checkout: build the feed first
```

`--pack` builds the packages the template uses (not `Gpx.DevTools`) without the macOS native shim, so its feed
(`<work>/feed`) serves Windows and Linux. On macOS, build the feed with `packaging/pack.sh`
([Packaging](PACKAGING.md#build-the-packages)).

## Under the hood

`Gpx.Desktop` is a small package that references the three desktop backends and the wgpu renderer. `DesktopApp.Run` does
what a hand-written launcher does:

```csharp
Renderers.Register(new WgpuRendererFactory());          // GPU first (Metal on macOS, Direct3D 11 on Windows, wgpu on Linux/fallback); CPU is the fallback
IPlatform platform = OperatingSystem.IsWindows() ? new WindowsPlatform()
    : OperatingSystem.IsMacOS() ? new MacPlatform()     // arm64 only
    : new LinuxPlatform();                              // Wayland, else X11
Application.New(platform).Run(onFinishLaunching);
```

To ship for one OS only, or without wgpu, reference the packages you need instead of `Gpx.Desktop`:
`Gpx.Platform.Windows`, `Gpx.Platform.Mac` or `Gpx.Platform.Linux`, plus `Gpx.Renderer.Wgpu` if you want it, and create
the platform yourself as above. `GPX_RENDERER=software` forces the CPU renderer at run time. The sections below build an
app by hand from this checkout, without the template.

## Your first counter

This builds a Linux app by hand from project references. Start in the GPUI.NET checkout with .NET SDK 11.0.100 on `PATH` (`dotnet --version` prints `11.0.100`). With Nix flakes,
`nix develop` at the checkout root provides it; otherwise install 11.0.100 from the .NET download page (`global.json`
pins it with roll-forward off, so another SDK refuses to build). These commands create two sibling console projects in
an empty directory outside the checkout; the test references the app project to reuse its `Counter` view without running
the launcher. No display, Vulkan or wgpu download is needed.

```sh
GPX_SOURCE=$(pwd -P)
cd "$(mktemp -d)"
cp "$GPX_SOURCE/global.json" .
dotnet new console -n CounterApp --no-restore
dotnet new console -n CounterCheck --no-restore
dotnet add CounterApp reference "$GPX_SOURCE/src/Gpx.Platform.Linux/Gpx.Platform.Linux.csproj"
dotnet add CounterCheck reference CounterApp/CounterApp.csproj "$GPX_SOURCE/src/Gpx.Testing/Gpx.Testing.csproj"
```

The button and label get stable element IDs. `.TabIndex(0)` puts the button in the tab order and lets Space activate
it; `.FocusVisible(...)` draws a border while it has keyboard focus. The test reads `Layout.Text` to check what the view
laid out, because `ToHaveText` checks the accessible name or value and could pass while the label shows the old number.

The test finds the button by role and accessible name. To use `ui.GetByTestId("increment")` instead, set both
`.Id("increment")` (the Gpx element identity, required for the accessibility tree) and `.AccessibilityId("increment")`.

```sh
cat > CounterApp/Counter.cs <<'CS'
using Gpx;

public sealed class Counter : IRender<Counter>
{
    int count;
    StyledText label = new("");
    public string DisplayedCount => label.Layout.Text;

    public IIntoElement Render(Window window, Context<Counter> cx)
    {
        label = new StyledText(count.ToString());
        return Ui.Div().SizeFull().Flex().FlexCol().ItemsCenter().JustifyCenter()
            .Child(Ui.Div().Id("count").Role(AccessibilityRole.StaticText).AriaLabel(label.Text).Child(label))
            .Child(Ui.Div().Id("increment").Role(AccessibilityRole.Button).AriaLabel("+")
                .TabIndex(0).FocusVisible(style => style.Border(2).BorderColor(Colors.Rgb(0x2563eb)))
                .Px4().Py2().Child("+")
                .OnClick(cx.Listener<ClickEvent>((view, _, _, context) =>
                {
                    view.count++;
                    context.Notify();
                })));
    }
}
CS
cat > CounterApp/Program.cs <<'CS'
using Gpx;
using Gpx.Platform.Linux;

if (!OperatingSystem.IsLinux()) throw new PlatformNotSupportedException("Run CounterApp on Linux.");
using var platform = new LinuxPlatform();
Application.New(platform).Run(app =>
{
    app.OpenWindow(new WindowOptions { Title = "Counter", Bounds = new Bounds(100, 100, 360, 240) },
        (_, app) => app.New(() => new Counter()));
    app.Activate(true);
});
CS
```

Compile the launcher, then run only the headless check. Each input path (a mouse click; Tab to focus the button, then
Space) starts at zero in a fresh session and must change the laid-out label to `1`.

```sh
cat > CounterCheck/Program.cs <<'CS'
using Gpx;
using Gpx.Testing;

CheckIncrement("clicking +", (_, button) => button.Click());
CheckIncrement("pressing Tab then Space", (ui, button) =>
{
    ui.Keyboard.Press("tab");
    ui.Expect(button).ToBeFocused();
    ui.Keyboard.Press("space");
});

static void CheckIncrement(string input, Action<UiSession, Locator> activate)
{
    using var ui = UiSession.OpenHeadless<Counter>((_, _) => new Counter(), out var view);
    string before = view.Read(ui.App).DisplayedCount;
    activate(ui, ui.GetByRole(AccessibilityRole.Button, "+"));
    string after = view.Read(ui.App).DisplayedCount;
    if (before != "0" || after != "1")
        throw new InvalidOperationException($"After {input}, expected 0 then 1; got '{before}' then '{after}'.");
    Console.WriteLine($"PASS: {input} changed the label from 0 to 1");
}
CS
dotnet build CounterApp
dotnet run --project CounterCheck
```

The check prints two `PASS:` lines and exits 0; a failure throws and exits nonzero. To see the window, run
`dotnet run --project CounterApp` in a Linux desktop session (Wayland or X11, with the
[Linux libraries listed below](#workbench-on-linux-x64)). It renders on the CPU, so it needs no Vulkan driver or wgpu.

## Workbench on Linux x64

Build [WorkbenchLinux](../examples/WorkbenchLinux) or [KitGalleryLinux](../examples/KitGalleryLinux) from the checkout root. Only launching needs a desktop session.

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

`native/wgpu/fetch.sh` builds [pinned wgpu-native sources](WGPU.md#2-pin-and-provenance) with rustup, Cargo, clang and libclang (30 GiB free by default;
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

### Cross-publish from macOS

To cross-publish from an Apple silicon Mac, stage the [Linux build](PACKAGING.md#feed-portability-pack-on-macos-verify-anywhere) first:

```sh
./gx bootstrap --no-run
native/wgpu/fetch.sh --verify linux-x64
./gx dotnet publish examples/WorkbenchLinux -c Release -r linux-x64 --self-contained -p:PublishAot=false -o out/linux-jit
```

Copy `out/linux-jit` to the Linux machine and run `./Workbench` (or `./Workbench --evidence out/wb`, which checks the
hardware Vulkan adapter and records frames without sending input) in that directory. Tested desktops:
[Platforms](PLATFORMS.md#linux). See also the [Wayland backend](WAYLAND-BACKEND.md) and [X11 backend](LINUX-BACKEND.md).

## Workbench on Windows x64

Install the SDK pinned in `global.json` and the Visual C++ 2015–2022 runtime; Native AOT also needs the MSVC build
tools. Building wgpu needs Git Bash, MSVC, LLVM and rustup. For Direct3D 12, run `bash native/wgpu/fetch.sh win-x64` from the checkout root. Then, in PowerShell:

```powershell
dotnet publish examples/WorkbenchWin -c Release -r win-x64 --self-contained -p:PublishAot=false -o out/win-jit
.\out\win-jit\Workbench.exe
```

For Native AOT, publish with `-p:PublishAot=true -o out/win-aot`. `run.cmd` in either publish directory runs the
unattended self-test, writes `workbench-diag.json` there and exits nonzero if a check fails.
[Windows launcher](../examples/WorkbenchWin) · [Win32 backend](WINDOWS-BACKEND.md) ·
[Windows developer commands](DEV-LOOP.md#windows-commands).

## Workbench on macOS

| What | Version | Notes |
|---|---|---|
| macOS on Apple silicon | 14 or newer | The native shim targets macOS 14.0. Tested on macOS 26. |
| Xcode | with its command-line tools selected (`xcode-select -p`) | Builds the Objective-C shim with `clang`. |
| Metal Toolchain | the Xcode component | Compiles the Metal shaders. Install it in Xcode (Settings > Components) or with `xcodebuild -downloadComponent MetalToolchain`. |
| .NET SDK | exactly 11.0.100 | Pinned in `global.json` with roll-forward disabled. `./gx bootstrap` downloads it into `.tools/`. |
| Disk and network | 30 GiB free; network on the first build | Restore downloads NuGet packages from nuget.org (the only source in `nuget.config`), including the Native AOT compiler. The wgpu build uses rustup, Cargo, libclang, GitHub and crates.io. |

From the checkout root, build and launch Workbench with AppKit and wgpu on Metal (bootstrap downloads the pinned SDK and
builds wgpu into `.tools/`):

```sh
./gx bootstrap --example Workbench
```

After closing it, run the JIT app on the built-in Metal renderer (default) or wgpu, or package the Native AOT app and run its smoke test
(self-test report and frames):

```sh
./gx run Workbench
GPX_RENDERER=wgpu ./gx run Workbench
./gx smoke Workbench
```

wgpu is optional on macOS. `native/wgpu/fetch.sh osx-arm64` builds the [pinned source](WGPU.md#2-pin-and-provenance)
with rustup and Xcode or verifies a previously staged build. Built-in Metal is the default; with wgpu fetched,
`GPX_RENDERER=wgpu` selects wgpu on Metal in JIT runs, and `-p:GpxWgpu=true` links `libwgpu_native.a` into a Native AOT publish
(by default macOS Native AOT publishes omit `libwgpu_native.a` for a smaller Metal-only binary). If you publish with `-p:GpxWgpu=true`,
include the notices in [THIRD_PARTY_NOTICES.md](../THIRD_PARTY_NOTICES.md) when you distribute it.
[macOS launcher](../examples/Workbench) · [Developer commands](DEV-LOOP.md).

| Feature | Code |
|---|---|
| One `WorkbenchState` entity observed by the root view and the surface panel; every change emits a `WorkbenchEvent` | `WorkbenchState.cs` |
| Resizable split view (drag, cmd-[ / cmd-], cmd-b hides the sidebar), `Kit.Tabs` (cmd-1 / cmd-2), `Kit.CommandPalette` (cmd-k) | `WorkbenchView.cs` |
| `Kit.DataGrid` over 100,000 orders: scrolling, range selection, cmd-c copies TSV, inline edits; fields that drive the header and filter the rows; a `Kit.Dialog` that restores focus | `WorkbenchView.cs` |
| An app-drawn `SurfaceSource` fed by a background thread, with pointer input, pause and speed controls | `SurfacePanel.cs` |
| The same picture drawn by a WGSL (wgpu) or MSL (Metal) shader into the renderer's own texture through `TryCreateNativeTarget` and `PresentNative` | `GpuSurfaceRenderer.cs`, `MetalShaderRenderer.cs`, `WebGpuBinding.cs` |

`GPX_SELFTEST=1` (or `--self-test`) runs `WorkbenchSelfTest.cs`: synthetic NSEvents, state and focus assertions and
frame readback on both renderers. Steps a renderer cannot support are recorded as BLOCKED, never passed, and
`complete` in `selftest.json` is then false. Copy is checked only when `GPX_PASTEBOARD_NAME` names a private pasteboard.

## How the Counter view works

[`examples/Counter/Counter.cs`](../examples/Counter/Counter.cs) is the whole UI. The app uses the desktop backend for
the current OS. [`CounterTests`](../examples/CounterTests) exercises the same view headless.
The parts you will use in every app:

```csharp
using Gpx;

public sealed record Increment : IAction;                       // an action (GPUI: actions!(counter, [Increment]))

public sealed class Counter : IRender<Counter>                  // a view: state + Render
{
    readonly FocusHandle _focus;
    public int Count { get; private set; }

    public Counter(Window window, Context<Counter> cx)
    {
        _focus = cx.FocusHandle();
        window.Focus(_focus);                                   // give the view initial keyboard focus
    }

    public IIntoElement Render(Window window, Context<Counter> cx) =>
        Ui.Div()
            .KeyContext("Counter").TrackFocus(_focus)
            .OnAction(cx.Listener<Increment>((self, _, _, cx) => { self.Count++; cx.Notify(); }))
            .Flex().FlexCol().Gap4().SizeFull().JustifyCenter().ItemsCenter()
            .Child(Count.ToString())
            .Child(Ui.Div().Id("increment").Role(AccessibilityRole.Button).AriaLabel("+").TabIndex(0)
                .Px4().Py2().RoundedMd().Bg(Colors.Rgb(0x313244))
                .Hover(s => s.Bg(Colors.Rgb(0x45475a)))
                .OnClick(cx.Listener<ClickEvent>((self, _, _, cx) => { self.Count++; cx.Notify(); }))
                .Child("+"));
}
```

The launcher creates the platform, registers key bindings and opens a window; the view is shared.
[Windows launcher](../examples/WorkbenchWin/Program.cs) · [Linux launcher](../examples/WorkbenchLinux/Program.cs) ·
[macOS launcher](../examples/Counter/Program.cs).

## Repo-internal Counter probes

For your own app, use the [first counter test above](#your-first-counter) or the
[standalone testing sample](TESTING.md#quick-start-headless). The repository's [`CounterTests`](../examples/CounterTests)
uses `TestAppContext`, the internal `tests/Gpx.TestKit` runner and the shared `Probe.cs` and `KeyHints.cs` example files,
none of which a consumer test needs.

`Probe` is example code, not Gpx. It records an element's bounds while it paints, so a test can click it by name. The
button row in [`examples/Counter/Counter.cs`](../examples/Counter/Counter.cs) wraps both buttons in
`Probe.Wrap("decrement", ...)` and `Probe.Wrap("increment", ...)`; without the wrapper `Probe.CenterOf("increment")`
throws "probe 'increment' was not painted". The `counter` group in
[`examples/CounterTests/Program.cs`](../examples/CounterTests/Program.cs) uses those bounds:

```csharp
t.Test("clicking + twice counts 2", () =>
{
    using var cx = TestAppContext.New(new Size(360, 240));
    var window = cx.OpenWindow((w, app) => app.New<Counter>(c => new Counter(w, c)));
    cx.Draw();                                            // one frame, so hitboxes exist
    cx.SimulateClick(Probe.CenterOf("increment"));        // Probe records an element's bounds while it paints
    cx.SimulateClick(Probe.CenterOf("increment"));
    Assert.Equal(2, window.Read(cx.App).Count);
});
```

```sh
dotnet run --project examples/CounterTests
```

<details>
<summary>Write and package a macOS example</summary>

## Write a macOS app

Create a folder under `examples/` with a project file and a `Program.cs`. Projects there get the shared settings from
[`examples/Directory.Build.props`](../examples/Directory.Build.props) / `.targets` (net11.0, osx-arm64, Native AOT, the
Gpx references and the native shim), so the project file stays small.

`examples/Hello/Hello.csproj`:
```xml
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <AssemblyName>Hello</AssemblyName>
  </PropertyGroup>
  <ItemGroup>
    <ProjectReference Include="$(GpxRoot)src/Gpx.Kit/Gpx.Kit.csproj" />
  </ItemGroup>
</Project>
```

`examples/Hello/Program.cs`:
```csharp
using Gpx;
using Gpx.ComponentKit;
using Gpx.Platform.Mac;
using Gpx.Renderer.Wgpu;

Renderers.Register(new WgpuRendererFactory());   // built-in Metal is the default; GPX_RENDERER=wgpu picks wgpu
Application.New(new MacPlatform()).Run(cx =>
{
    cx.OpenWindow(new WindowOptions { Title = "Hello", Bounds = new Bounds(200, 200, 420, 200) },
        (window, cx) => cx.New<Hello>(cx => new Hello()));
    cx.Activate(true);
});

sealed class Hello : IRender<Hello>
{
    int _clicks;

    public IIntoElement Render(Window window, Context<Hello> cx) =>
        Ui.Div().SizeFull().Flex().FlexCol().Gap3().P6().Bg(Colors.Rgb(0xffffff))
            .Child(Ui.Div().TextXl().Child($"Hello from Gpx — clicked {_clicks} times"))
            .Child(Kit.Button("Click me")
                .OnClick(cx.Listener<ClickEvent>((self, _, _, cx) => { self._clicks++; cx.Notify(); })));
}
```

Run it, or iterate with hot reload:
```sh
./gx dotnet run --project examples/Hello
./gx dev Hello
```

Edits inside `Render`, handlers and helpers apply in place, usually within a quarter of a second. New fields and code
that already ran (`Main`, the `Run(cx => ...)` setup, `BindKeys`, constructors of existing views) need a restart, and so
do `native/` and shader changes. Press **Ctrl+R** in the `./gx dev` terminal to restart. Details:
[Hot reload](DEV-LOOP.md#hot-reload-gx-dev).

## Package the macOS example

```sh
./gx publish Hello     # Native AOT; fails on any trim/AOT warning
./gx package Hello     # Hello.app + DMG in artifacts/gx/package/
```

The executable is a single arm64 Mach-O with no .NET runtime or JIT inside; [DEV-LOOP.md](DEV-LOOP.md) lists the checks
`publish` and `package` run.

</details>

## Next

- [API-GUIDE.md](API-GUIDE.md): "to do X, write Y" for entities, views, elements, styling, actions, focus, lists, custom
  elements and tests.
- [STYLING.md](STYLING.md): the styling methods.
- On Linux, run [Gpx.Testing.Sample](../examples/Gpx.Testing.Sample) or [CounterTests](../examples/CounterTests)
  headless, or the desktop examples [WorkbenchLinux](../examples/WorkbenchLinux) (data grid),
  [KitGalleryLinux](../examples/KitGalleryLinux) (component gallery), [NotesLinux](../examples/NotesLinux) (a notes
  app: 10,000 notes, an editor, a settings window, file dialogs; [NotesUiTests](../examples/NotesUiTests) drives it headless) and
  [InboxLinux](../examples/InboxLinux) (a mail-style app to profile: images, SVG icons, a long list of mixed rows, dialogs and
  menus; [InboxUiTests](../examples/InboxUiTests) drives it headless).
- [ActionsTodo](../examples/ActionsTodo) (shared state across windows) and [Canvas](../examples/Canvas) (paths, a
  hand-written custom element) also run on all three desktops.
