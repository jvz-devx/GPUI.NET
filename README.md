# Native GPU UI for .NET

GPUI.NET is an independent, unofficial clean-room reimplementation of the programming model of
[GPUI](https://www.gpui.rs/), the UI framework of the [Zed](https://github.com/zed-industries/zed) editor, in C# for
.NET 11 with [Native AOT](https://learn.microsoft.com/dotnet/core/deploying/native-aot/). The toolkit's working name is Gpx.

It is not affiliated with or endorsed by Zed Industries. No GPUI source code, shaders, comments, tests or assets are
copied. The implementation is written from GPUI's public API shape and observable behavior; some comments name the
upstream API or file they mirror.

## Platform status

GPUI.NET is under development. The public source implements part of GPUI's API, and the project has made no release.

| Platform | Desktop backend in public source | Private validation of unreleased source |
|---|---|---|
| Windows | No Windows backend | Win32 with wgpu on Direct3D 12. On a Windows 11 VM, all 132 tests in `Gpx.Windows.Tests` passed in the interactive console session under both JIT and Native AOT. This run used an older snapshot and does not cover subsequent changes. |
| Linux | No Linux backend | An X11 client ran through XWayland on a bare-metal Linux workstation with GNOME and an Intel UHD 630. Workbench passed all 18 checks with wgpu on Vulkan under JIT and, on an unreleased C3b snapshot, under Linux x64 Native AOT. A fresh Native AOT app using the local packages also passed its headless and Vulkan window checks. There is no native Wayland backend. |
| macOS | AppKit with Metal or wgpu on Metal. Seven suites passed under JIT and Native AOT on Apple silicon. | The full JIT suite passed on Apple silicon. Earlier snapshots passed the Native AOT suites and smoke tests for six examples with both renderers. |

Screen readers, real input methods (IMEs), physical keyboard and mouse input, and changes in display scale or DPI remain unvalidated on all three platforms.

## Repository layout

| Path | What it is |
|---|---|
| `src/Gpx` | core: app and entity model, views and elements, flexbox layout, styling, text, input dispatch, focus, actions, key bindings |
| `src/Gpx.Platform.Mac` | macOS platform: AppKit windows and input, CoreText text, Metal renderer, via the Objective-C shim in `native/` |
| `src/Gpx.Renderer.Wgpu` | optional renderer on [wgpu-native](https://github.com/gfx-rs/wgpu-native); on macOS it draws through Metal |
| `src/Gpx.Components` | basic controls, a text input, keyboard grid navigation and selection |
| `src/Gpx.Platform.Headless` | a headless platform for tests: deterministic text system, software rasterizer, simulated input, scene capture |
| `src/Gpx.DevTools` | a dev-only inspector (element tree, bounds, styles, focus and input state); apps opt in for Debug builds through `src/Gpx.DevTools/build/Gpx.DevTools.targets`, and no example uses it |
| `src/Gpx.Kit` | a starter component kit on top of the core: button, checkbox, switch, text field, tabs, menus, select, dialog, command palette, virtualized data grid, tree, light/dark theme |
| `native/` | Objective-C shim and Metal shaders (built by the Mac project with Xcode's `clang` and `metal`); `native/wgpu/fetch.sh` downloads the pinned wgpu-native release |
| `examples/Counter` | the smallest app: state in a view, buttons, key bindings in a key context |
| `examples/Showcase` | a larger demo: controls and shortcuts driving shared state across views, a 10,000-row list, text input, focus, resize |
| `examples/KitGallery` | every Kit component in light and dark |
| `examples/ActionsTodo`, `Board`, `Canvas`, `CustomElementList`, `Lists`, `Motion`, `StyleGallery`, `Text` | smaller examples: shared state across several windows, drag and drop with a keyboard alternative, paths, images and SVG, a hand-written element, a variable-height list and a tree, animation, the style system, text wrapping, truncation and clickable ranges |
| `examples/CounterTests` | Counter's view tested on the headless platform |
| `tests/` | test suites (a small built-in runner, no test framework): core, input and focus (including record/replay fixtures in `tests/fixtures/input`), styling, the Kit, the inspector, and Mac rendering (Metal and CoreGraphics, CoreText, AppKit windows) |
| `Gpx.slnx` | solution with every project above |
| `scripts/dev.sh`, `QUICKSTART.md` | a small helper for checking prerequisites, building, testing, running, publishing and self-testing, and the guide that uses it |
| `examples/Workbench` | a larger app built on the Kit: resizable split view, tabs, command palette, a 100,000-row data grid with range selection, inline edit and copy, a dialog, and a panel whose pixels the app draws itself (on the CPU, or with its own shader on the GPU) |

### Verification of the public macOS source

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

The self-tests drive the app with synthesized AppKit events inside the process. Every command in QUICKSTART.md was also run
from a fresh clone of that source revision with an empty environment and empty NuGet cache. The quickstart records those results in its last section. Only these
checks were run on that revision; nothing else in this repository is claimed to work.

### Not verified or not included

| Area | State |
|---|---|
| wgpu ABI and renderer test suite, packaging (`.app`/DMG), benchmarks, the `gx` tool | not included in this snapshot (the wgpu tests need the upstream C headers in the repository) |
| App-drawn GPU panels | the app's shader renders into a texture the renderer owns, on the same device. Importing external textures, sharing across processes, zero-copy video and media decoding are not implemented |
| Accessibility | early; only the in-process checks above, not tested with a screen reader |
| Example apps under JIT `dotnet run` | Workbench and Counter self-tests only (QUICKSTART.md) |
| Newer macOS window-chrome work (title, document path, titlebar actions, native tabs) | held back from this snapshot: one of its window tests did not pass reproducibly on the verification machine |
| Intel Macs, macOS versions other than 26 | not verified at this commit |

## Build

**Start with [QUICKSTART.md](QUICKSTART.md)**: prerequisites, `scripts/dev.sh` (doctor, build, test, run, publish,
self-test), the optional wgpu download, Workbench, record/replay fixtures and the dev inspector.

Requires macOS on Apple silicon, the .NET SDK 11.0.100 (pinned in `global.json`) and Xcode with the Metal toolchain.

```sh
native/wgpu/fetch.sh osx-arm64     # optional: downloads wgpu-native (SHA-256 checked) into .tools/
dotnet publish examples/Counter/Counter.csproj -c Release -r osx-arm64 -o out
./out/Counter                                                # opens the Counter window
GPX_SELFTEST=1 GPX_SELFTEST_OUT=out/selftest ./out/Counter   # self-test; exit code 0 = all steps passed
```

Without the fetch step the build is Metal-only. With wgpu available, windows use it by default; `GPX_RENDERER=metal` or
`GPX_RENDERER=wgpu` picks one explicitly. Replace `Counter` with `Showcase`, `KitGallery` or `Workbench` for the larger demos
(Workbench's GPU panel uses a WGSL shader on wgpu and an MSL shader on Metal).

Tests run as plain executables; exit code 0 means every test passed:

```sh
dotnet run --project tests/Gpx.Core.Tests      # also Gpx.Input.Tests, Gpx.Style.Tests, Gpx.Kit.Tests, Gpx.DevTools.Tests
dotnet run --project tests/Gpx.Render.Tests    # opens real AppKit windows and renders with Metal
dotnet run --project tests/Gpx.Core.Tests -- --list   # list test names; --filter <text> runs a subset
```

## Upstream references

- GPUI website: https://www.gpui.rs/
- GPUI source (crates/gpui in the Zed repository): https://github.com/zed-industries/zed/tree/main/crates/gpui
- .NET Native AOT deployment: https://learn.microsoft.com/dotnet/core/deploying/native-aot/

## Third-party code

See [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md). No third-party binaries or headers are included in this repository.
No binaries are published here.

## License

No license has been published for this project's own files yet. Until one is added, no rights to reuse them are granted.
Third-party material keeps its own license (see above).
