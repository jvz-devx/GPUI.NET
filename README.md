# ![GPUI.NET · Native desktop UI for C#. A glass ribbon twists through a six-second shader loop.](docs/media/prism.gif)

**GPUI.NET** is a GPU-accelerated desktop UI framework for C# (.NET 10 and .NET 11). Build a view in C#, run it on Windows, macOS or Linux, and test it without opening a window. You can publish the same app with Native AOT.

[Quick start](#quick-start) · [Getting started](docs/GETTING-STARTED.md) · [API guide](docs/API-GUIDE.md) · [Component kit](docs/KIT.md) · [Watch Prism in 1080p](docs/media/prism.mp4) · [Shader source](docs/media/prism.wgsl)

The libraries use the name **Gpx** ([NuGet](https://www.nuget.org/packages?q=owner%3Ajvz-devx+Gpx) · [Releases](https://github.com/jvz-devx/GPUI.NET/releases)). The project is pre-1.0, so public APIs can still change.

This project is separate from [akeit0/gpui-dotnet](https://github.com/akeit0/gpui-dotnet), which has the same name and runs Rust GPUI behind a C# API. This one is written in C# and does not use Rust GPUI. The `GPUI.NET` package on nuget.org belongs to that project. To use this one, install the `Gpx.*` packages.

## Why GPUI.NET

C# has plenty of desktop frameworks, but I find all of them hard to work with. WPF, MAUI and Avalonia build the frontend in XAML, a second language next to your C#. WinForms is old. WinUI only runs on Windows. I wanted to write the UI in plain C#, run it on Windows, macOS and Linux, have it start fast, ship it as one Native AOT binary and test it without opening a window.

[GPUI](https://www.gpui.rs/), the UI framework behind [Zed](https://github.com/zed-industries/zed), showed a way to do that in Rust: every frame is drawn on the GPU, and views are plain code that own their state. GPUI.NET brings that model to C#.

It is an opinionated take on GPUI, not a straight port. It keeps GPUI's core ideas: entities, views and `Render`, elements, the styling API, actions and focus, and an accessibility tree. It changes or adds what I think .NET developers need.

**Changed from GPUI**
- **Views are reused by default.** Only the view that called `Notify()`, and views that read what it changed, render again. Everything else replays its last frame. In GPUI, a child view renders again each frame unless you mark it as cached.
- **Animations repaint only what moves.** A spinning progress bar does not rebuild the window.
- **Scrolling containers have a scrollbar you can drag and click.** GPUI's base element draws none.

**Added on top of GPUI**
- **A component kit** in the box: buttons, inputs, menus, dialogs, a 100,000-row data grid and theming.
- **Headless UI tests** that find elements by role and accessible name, like Playwright.
- **Roslyn analyzers** that catch common mistakes at compile time.
- **Frame profiling** that reports what a slow frame spent its time on, plus an inspector, input replay and hot reload.

**How it compares**

Against Avalonia on the same Linux machine, a Gpx app is 2.4x smaller on disk, reaches its first frame 39-47% sooner, uses about 40% less memory and allocates less per frame. It still uses more CPU while an animation runs. The numbers, including where Gpx loses, are in the [benchmark report](bench/compare/REPORT.md).

## Kit Gallery

Press `Ctrl+K` or `⌘K` and search for `theme`. The new theme spreads from the switch in a circular reveal. Open **Customize** to change the accent color, adjust the corner radius or turn motion off.

![Kit Gallery reveals the light theme in an expanding circle, changes accent color and corner radius, then returns to dark mode.](docs/media/kit.gif)

[Browse the gallery view](examples/KitGallery/GalleryView.cs) · [Customize a component](docs/KIT.md) · [Browse the component source](src/Gpx.Kit/Components)

## Workbench

Filter 100,000 generated orders, select a range with the keyboard and edit individual cells. The grid renders the visible rows. In this recording, typing `studio 42` narrows the table to 166 matches.

![The Workbench grid filtering 100,000 orders to 166 and extending a selection across rows and columns.](docs/media/orders.gif)

[Explore the grid](examples/Workbench/WorkbenchView.cs) · [Inspect the data model](examples/Workbench/WorkbenchState.cs)

### Live GPU surfaces

The **Prism** animation at the top uses an [original WGSL shader](docs/media/prism.wgsl) rendered offscreen with Gpx and wgpu on Intel UHD 630. The title was added after capture. Workbench ships a different shader: open **Live surface** and enable **Render on the GPU** to see a chart drawn directly into a Gpx texture.

[Surface integration](examples/Workbench/SurfacePanel.cs) · [WebGPU pipeline](examples/Workbench/GpuSurfaceRenderer.cs) · [Metal pipeline](examples/Workbench/MetalShaderRenderer.cs)

## Quick start

Install the .NET 10 or .NET 11 SDK and create an app from the preview template on nuget.org (no clone needed):

```sh
dotnet new install Gpx.Templates@0.1.0-preview.3
dotnet new gpx-app -n Hello
cd Hello
dotnet test                       # 3 headless UI tests, no window or GPU needed
dotnet run --project Hello        # opens the window on Windows, macOS or Linux
```

Publish a single Native AOT executable with `dotnet publish Hello -r win-x64` (or `osx-arm64`, `linux-x64`). The template includes a [coding-agent skill for Gpx apps](src/Gpx.Templates/content/gpx-app/.agents/skills/gpx-app/SKILL.md) with examples for views, input and headless tests. See [Getting started](docs/GETTING-STARTED.md#create-an-app-from-the-template) for platform prerequisites and offline feeds. The F# template and helper package need `0.1.0-preview.4` or later.

## Try it from source

Install [.NET SDK 11.0.100](global.json). Run any example from the checkout root on Linux x64, Windows x64 or Apple silicon. macOS also needs Xcode with the Metal Toolchain. See [running examples](docs/GETTING-STARTED.md#run-examples-from-a-clone) for shorter commands and optional wgpu setup.

```sh
git clone https://github.com/jvz-devx/GPUI.NET.git
cd GPUI.NET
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

For a desktop window, follow the Workbench instructions for your platform.

| Run Workbench | Window system | Rendering options |
| --- | --- | --- |
| [Windows x64](docs/GETTING-STARTED.md#workbench-on-windows-x64) | Win32 | Direct3D 11 by default, Direct3D 12 or Vulkan via wgpu, software GDI |
| [macOS on Apple silicon](docs/GETTING-STARTED.md#workbench-on-macos) | AppKit | Metal by default, Metal via wgpu, CoreGraphics fallback |
| [Linux x64](docs/GETTING-STARTED.md#workbench-on-linux-x64) | Wayland or X11 | Vulkan via wgpu, software rendering |

## Build a view

A view owns its state. Here the button keeps the same identity as its label changes. Calling `Notify()` tells Gpx which view needs to render again.

```csharp
using Gpx;
using Gpx.ComponentKit;

public sealed class Counter : IRender<Counter>
{
    int count;

    void Increment(Context<Counter> cx)
    {
        count++;
        cx.Notify();
    }

    public IIntoElement Render(Window window, Context<Counter> cx)
    {
        var button = Kit.Button($"Clicks: {count}")
            .Id("counter")
            .OnClick(cx.Listener<ClickEvent>((self, _, _, cx) => self.Increment(cx)));

        return Kit.Root(Ui.Div()
            .SizeFull().Flex().ItemsCenter().JustifyCenter()
            .Child(button));
    }
}
```

With [Gpx.Testing](docs/TESTING.md), you can exercise the same view by role and accessible name:

```csharp
using Gpx;
using Gpx.Testing;

using var ui = UiSession.OpenHeadless<Counter>((_, _) => new Counter(), out _);
ui.GetByRole(AccessibilityRole.Button, "Clicks: 0").Click();
ui.Expect(ui.GetByRole(AccessibilityRole.Button, "Clicks: 1")).ToBeVisible();
```

[Build the full counter app](docs/GETTING-STARTED.md#your-first-counter) · [Explore the desktop template](src/Gpx.Templates/content/gpx-app)

## Live previews

Mark a static method with `[Preview]` and run `gx preview` on its file. A native window shows the result and updates when you save. Build errors appear in the terminal, and the preview recovers once you fix them.

```csharp
[Preview] static IIntoElement SaveButton() => Kit.Button("Save");
```

```sh
dotnet run --file scripts/gx.cs -- preview examples/KitGallery/GalleryView.cs
```

There is also a [VS Code extension](editors/vscode/README.md) that adds a **Preview** link above each `[Preview]` method. I don't use VS Code myself, but the extension works: it has been tested on macOS with hot reload and error recovery. If something doesn't work or you have feedback, please [open an issue](https://github.com/jvz-devx/GPUI.NET/issues).

## Documentation

| Topic | Guides |
| --- | --- |
| Writing apps | [State and views](docs/API-GUIDE.md) · [Coming from WPF](docs/COMING-FROM-WPF.md) · [Layout and styling](docs/STYLING.md) · [Input and focus](docs/API-INPUT.md) · [Accessibility](docs/ACCESSIBILITY.md) |
| F# | [Using Gpx from F#](docs/FSHARP.md) |
| Testing and debugging | [UI tests](docs/TESTING.md) · [Analyzers](docs/ANALYZERS.md) · [Inspector, replay and hot reload](docs/DEV-LOOP.md) |
| Platform support | [Tested systems and limits](docs/PLATFORMS.md) · [Windows](docs/WINDOWS-BACKEND.md) · [Linux](docs/LINUX-BACKEND.md) · [Wayland](docs/WAYLAND-BACKEND.md) · [macOS](docs/WINDOW-CHROME.md) |
| Contributing | [Before a pull request](docs/DEV-LOOP.md#before-a-pull-request-linux-macos-windows) · [Benchmarks](bench/Gpx.HeadlessBench/README.md) · [Packaging](docs/PACKAGING.md) · [Versioning](docs/VERSIONING.md) |
| Rendering | [wgpu](docs/WGPU.md) · [Metal](docs/RENDERING.md) · [Frame performance](docs/PERFORMANCE.md) |

## License and provenance

AI coding tools were used extensively to build this project, including code, tests and documentation.

[MIT](LICENSE) © 2026 jvz-devx. Third-party material retains its [original licenses](THIRD_PARTY_NOTICES.md).

GPUI.NET is not affiliated with or endorsed by Zed Industries. GPUI source at commit `7c643f45` was consulted for API shape and behavior. See [security and rights](docs/SECURITY-AND-RIGHTS.md) for provenance and [SECURITY.md](SECURITY.md) to report a vulnerability privately.
