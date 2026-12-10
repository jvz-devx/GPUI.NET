# Getting started with GPUI.NET

## Your first counter

Start in the GPUI.NET checkout with .NET SDK 11.0.100 on `PATH`. These commands create two sibling console projects in an empty directory outside the checkout. The test references the app project to use the same `Counter` view without running its launcher. You do not need a display, Vulkan or a wgpu download.

```sh
GPX_SOURCE=$(pwd -P)
cd "$(mktemp -d)"
cp "$GPX_SOURCE/global.json" .
dotnet new console -n CounterApp --no-restore
dotnet new console -n CounterCheck --no-restore
dotnet add CounterApp reference "$GPX_SOURCE/src/Gpx.Platform.Linux/Gpx.Platform.Linux.csproj"
dotnet add CounterCheck reference CounterApp/CounterApp.csproj "$GPX_SOURCE/src/Gpx.Testing/Gpx.Testing.csproj"
```

Give the button and label stable element IDs. `.TabIndex(0)` adds the button to the tab order and lets Space activate it. `.FocusVisible(...)` draws a border when it has keyboard focus. The test reads `Layout.Text` to check what the view laid out for display. `ToHaveText` checks the accessible name or value and could pass even if the label still laid out the old number.

This test finds the button by role and accessible name. To find an element with `ui.GetByTestId("increment")` instead, set both `.Id("increment")` (required so the element appears in the accessibility tree) and `.AccessibilityId("increment")` on it. `.Id("increment")` sets the element's identity for Gpx, not its accessibility identifier.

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

Compile the launcher, then run only the headless check. It starts at zero in a fresh session for each input path: mouse click, then Tab to focus the button and Space to activate it. Both must change the laid-out label to `1`.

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

## Workbench on Linux x64

For a larger example, build [WorkbenchLinux](../examples/WorkbenchLinux) or [KitGalleryLinux](../examples/KitGalleryLinux) on Linux.
Follow the [Linux launch instructions](../README.md#run-on-linux-x64) to publish with CPU rendering or Vulkan. You only need a
desktop session to launch the published app. The commands below are for cross-publishing Workbench from an Apple silicon Mac instead.

```sh
./gx bootstrap --no-run
native/wgpu/fetch.sh linux-x64
./gx dotnet publish examples/WorkbenchLinux -c Release -r linux-x64 --self-contained -p:PublishAot=false -o out/linux-jit
```

Copy the contents of `out/linux-jit` to the Linux machine. Run the following in that directory from a native Wayland session with libwayland-client and libwayland-cursor, or from an X11 or XWayland session with libX11. Both paths use xkbcommon, fontconfig and FreeType. The GPU path needs a Vulkan driver.

```sh
./Workbench
./Workbench --evidence out/wb
```

The evidence command checks the hardware Vulkan adapter and records frames without sending input. Set `GPX_LINUX_BACKEND=wayland` or `x11` to select the backend explicitly. [Platforms](PLATFORMS.md#linux) lists the desktops Workbench was tested on. [Linux launcher](../examples/WorkbenchLinux), [Wayland backend](WAYLAND-BACKEND.md), [X11 backend](LINUX-BACKEND.md).

## Workbench on Windows x64

Install the SDK pinned in `global.json` and the Visual C++ 2015–2022 runtime. Native AOT also needs MSVC build tools. For wgpu on Direct3D 12, fetch the pinned library with `bash native/wgpu/fetch.sh win-x64` from the checkout root.

From PowerShell on Windows, publish and launch Workbench:

```powershell
dotnet publish examples/WorkbenchWin -c Release -r win-x64 --self-contained -p:PublishAot=false -o out/win-jit
.\out\win-jit\Workbench.exe
```

For Native AOT, publish with `-p:PublishAot=true -o out/win-aot`. Run `run.cmd` from either publish directory for the unattended self-test. It writes `workbench-diag.json` there and returns a nonzero exit code if a check fails. [Windows launcher](../examples/WorkbenchWin) · [Win32 backend](WINDOWS-BACKEND.md).

## Workbench on macOS

| What | Version | Notes |
|---|---|---|
| macOS on Apple silicon | 14 or newer | The native shim targets macOS 14.0. Tested on macOS 26. |
| Xcode | with its command-line tools selected (`xcode-select -p`) | Builds the Objective-C shim with `clang`. |
| Metal Toolchain | the Xcode component | Compiles the Metal shaders. Install it in Xcode (Settings > Components) or with `xcodebuild -downloadComponent MetalToolchain`. |
| .NET SDK | exactly 11.0.100 | Pinned in `global.json` with roll-forward disabled. `./gx bootstrap` downloads it into `.tools/`. |
| Disk and network | 30 GiB free; network on the first build | Restore downloads NuGet packages from nuget.org (the only source in `nuget.config`), including the Native AOT compiler. The wgpu step downloads from GitHub. |

From the checkout root, build and launch Workbench with AppKit and wgpu on Metal.

```sh
./gx bootstrap --example Workbench
```

Bootstrap downloads the pinned SDK and wgpu into `.tools/`. After closing Workbench, use the commands below to run the JIT app on the built-in Metal renderer or exercise the packaged Native AOT app.

```sh
GPX_RENDERER=metal ./gx run Workbench
./gx smoke Workbench
```

wgpu is optional on macOS. `native/wgpu/fetch.sh osx-arm64` downloads the official `wgpu-macos-aarch64-release.zip` asset of
wgpu-native `v29.0.1.1` from the project's GitHub releases, checks its SHA-256 against the value pinned in the script and unpacks
it into `.tools/wgpu-native/v29.0.1.1/osx-arm64/`. A second run does nothing once that copy is verified. With wgpu fetched,
examples render with wgpu on Metal by default and `GPX_RENDERER=metal` selects the built-in Metal renderer. Without it, every build
is Metal-only and prints a one-line note saying how to enable wgpu. Pass `-p:GpxWgpu=false` to force a Metal-only build. A Native
AOT build with wgpu links `libwgpu_native.a` into the executable, so include the notices in
[THIRD_PARTY_NOTICES.md](../THIRD_PARTY_NOTICES.md) when you distribute it.

The smoke test checks the app's self-test report and frames. [macOS launcher](../examples/Workbench) · [Developer commands](DEV-LOOP.md).

What the sample shows, and where:

| Feature | Code |
|---|---|
| One `WorkbenchState` entity observed by the root view and the surface panel; every change emits a `WorkbenchEvent` | `WorkbenchState.cs` |
| Resizable split view (drag, cmd-[ / cmd-], cmd-b hides the sidebar), `Kit.Tabs` (cmd-1 / cmd-2), `Kit.CommandPalette` (cmd-k) | `WorkbenchView.cs` |
| `Kit.DataGrid` over 100,000 orders: scrolling, range selection, cmd-c copies TSV, inline edits; fields that drive the header and filter the rows; a `Kit.Dialog` that restores focus | `WorkbenchView.cs` |
| An app-drawn `SurfaceSource` fed by a background thread, with pointer input, pause and speed controls | `SurfacePanel.cs` |
| The same picture drawn by a WGSL (wgpu) or MSL (Metal) shader into the renderer's own texture through `TryCreateNativeTarget` and `PresentNative` | `GpuSurfaceRenderer.cs`, `MetalShaderRenderer.cs`, `WebGpuBinding.cs` |

`GPX_SELFTEST=1` (or `--self-test`) runs `WorkbenchSelfTest.cs`: synthetic NSEvents, state and focus assertions and frame readback on
both renderers. Steps a renderer cannot support are recorded as BLOCKED, never as passed, and `complete` in `selftest.json` is then
false. Copy is checked only when `GPX_PASTEBOARD_NAME` names a private pasteboard.

## How the Counter view works

[`examples/Counter/Counter.cs`](../examples/Counter/Counter.cs) is the whole UI. The `examples/Counter` app uses AppKit, targets `osx-arm64` by default and only runs on macOS, but the view builds headlessly on Linux in [`CounterTests`](../examples/CounterTests). The parts you will use in every app:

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

The launcher creates the platform, registers key bindings and opens a window. The view and its `cx.Notify()` calls are shared. [Windows launcher](../examples/WorkbenchWin/Program.cs) · [Linux launcher](../examples/WorkbenchLinux/Program.cs) · [macOS launcher](../examples/Counter/Program.cs).

## Repo-internal Counter probes

For your own app, use the [first counter test above](#your-first-counter) or the [standalone testing sample](TESTING.md#quick-start-headless).
The repository's [`CounterTests`](../examples/CounterTests) uses `TestAppContext`, the internal `tests/Gpx.TestKit` runner,
and the shared `Probe.cs` and `KeyHints.cs` example files. You do not need those files for a consumer test.

`Probe` is example code, not part of Gpx. It records an element's bounds while it paints, so a test can click it by name.
The button row in [`examples/Counter/Counter.cs`](../examples/Counter/Counter.cs) wraps both buttons:
```csharp
.Child(Ui.Div().Flex().Gap2()
    .Child(Probe.Wrap("decrement", Button("decrement", "−", cx.Listener<ClickEvent>((self, _, _, cx) => self.Add(-1, cx)))))
    .Child(Probe.Wrap("increment", Button("increment", "+", cx.Listener<ClickEvent>((self, _, _, cx) => self.Add(+1, cx))))))
```
Without the wrapper, `Probe.CenterOf("increment")` throws "probe 'increment' was not painted". The `counter` group in
[`examples/CounterTests/Program.cs`](../examples/CounterTests/Program.cs) uses those bounds in this test:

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

Create a folder under `examples/` with a project file and a `Program.cs`. Projects under `examples/` get the shared settings
from [`examples/Directory.Build.props`](../examples/Directory.Build.props) / `.targets` (net11.0, osx-arm64, Native AOT, the Gpx
references and the native shim), so the project file stays tiny.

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

Renderers.Register(new WgpuRendererFactory());   // wgpu is the default renderer; GPX_RENDERER=metal picks the built-in Metal one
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

Run it:
```sh
./gx run Hello
```

Iterate with hot reload:
```sh
./gx dev Hello
```
What applies on save (measured with this SDK on macOS):
- Changes inside `Render`, handlers and helper methods: applied in place, usually within a quarter of a second.
- New fields: applied, but views that already exist keep the default value (their initializers do not run). Restart to see them.
- Code that already ran (`Main`, the `Run(cx => ...)` setup, `BindKeys`, constructors of existing views): applied but has no effect until you restart.
- `native/` and shaders: not watched. Restart yourself.

To restart: press **Ctrl+R** in the `./gx dev` terminal (dotnet watch prints the hint), or quit and run it again.

## Package the macOS example

```sh
./gx publish Hello     # Native AOT; fails on any trim/AOT warning
./gx package Hello     # Hello.app + DMG in artifacts/gx/package/
```

The published executable is a single arm64 Mach-O with no .NET runtime or JIT inside; see [DEV-LOOP.md](DEV-LOOP.md) for the
checks `publish`/`package` run.

</details>

## Next
- [API-GUIDE.md](API-GUIDE.md): "to do X, write Y" for entities, views, elements, styling, actions, focus, lists, custom elements and tests.
- [STYLING.md](STYLING.md): the styling methods.
- On Linux, run [Gpx.Testing.Sample](../examples/Gpx.Testing.Sample) or [CounterTests](../examples/CounterTests) headlessly. For a desktop example, use [WorkbenchLinux](../examples/WorkbenchLinux) for the data grid or [KitGalleryLinux](../examples/KitGalleryLinux) for the component gallery.
- [ActionsTodo](../examples/ActionsTodo) and [Canvas](../examples/Canvas) are macOS-only apps. Read their source on Linux for examples of shared state across windows, paths and a hand-written custom element.
