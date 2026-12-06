# GPUI.NET

GPUI.NET is an independent, unofficial clean-room reimplementation of the programming model of
[GPUI](https://www.gpui.rs/), the UI framework of the [Zed](https://github.com/zed-industries/zed) editor, in C# for
.NET 11 with [Native AOT](https://learn.microsoft.com/dotnet/core/deploying/native-aot/). The toolkit's working name is Gpx.

It is not affiliated with or endorsed by Zed Industries. No GPUI source code, shaders, comments, tests or assets are
copied. The implementation is written from GPUI's public API shape and observable behavior; some comments name the
upstream API or file they mirror.

## Status

Early, active development. This is a work-in-progress snapshot, not a release. It is not GPUI feature parity: expect
missing APIs and breaking changes.

| Path | What it is |
|---|---|
| `src/Gpx` | core: app and entity model, views and elements, flexbox layout, styling, text, input dispatch, focus, actions, key bindings |
| `src/Gpx.Platform.Mac` | macOS platform: AppKit windows and input, CoreText text, Metal renderer, via the Objective-C shim in `native/` |
| `src/Gpx.Renderer.Wgpu` | optional renderer on [wgpu-native](https://github.com/gfx-rs/wgpu-native); on macOS it draws through Metal |
| `src/Gpx.Components` | basic controls, a text input, keyboard grid navigation and selection |
| `src/Gpx.Kit` | a starter component kit on top of the core: button, checkbox, switch, text field, tabs, menus, select, dialog, command palette, virtualized data grid, tree, light/dark theme |
| `native/` | Objective-C shim and Metal shaders (built by the Mac project with Xcode's `clang` and `metal`); `native/wgpu/fetch.sh` downloads the pinned wgpu-native release |
| `examples/Counter` | the smallest app: state in a view, buttons, key bindings in a key context |
| `examples/Showcase` | a larger demo: controls and shortcuts driving shared state across views, a 10,000-row list, text input, focus, resize |
| `examples/KitGallery` | every Kit component in light and dark |
| `examples/Workbench` | a larger app built on the Kit: resizable split view, tabs, command palette, a 100,000-row data grid with range selection, inline edit and copy, a dialog, and a panel whose pixels the app draws itself (on the CPU, or with its own shader on the GPU) |

### Verified at this commit

On an Apple silicon Mac with .NET SDK 11.0.100 and Xcode, from a clean copy of exactly this tree, with wgpu-native fetched
by `native/wgpu/fetch.sh`:

| Check | Result |
|---|---|
| Native AOT publish (`osx-arm64`) of Counter (with wgpu and without, `-p:GpxWgpu=false`), Showcase, KitGallery and Workbench | all succeed with 0 trim/AOT warnings; each executable links only libraries and frameworks that ship with macOS |
| Counter self-test (clicks, key bindings, pixel probes on a captured frame) | 7/7 steps on wgpu, 7/7 on Metal, 7/7 on Metal in the build without wgpu |
| Showcase self-test (shared state, keyboard, text input incl. IME marked text, private-pasteboard copy/paste, Tab focus, 10,000-row list, scrolling, resize, opening and closing windows, in-process accessibility queries) | 36/36 steps on wgpu, 36/36 on Metal |
| KitGallery self-test (dialog focus trap and restore, menu and palette by keyboard, grid range selection, copy and sort, theme switch, in-process accessibility queries) | 22/22 steps on wgpu, 22/22 on Metal |
| Workbench self-test (100,000-row grid: scrolling, jump to last row, range selection, copy, inline edit commit and cancel; filter and name fields; dialog focus restore; split view resize; command palette; dark theme; app-drawn panel: pixels change, pointer input reaches the app, pause; GPU mode with a WGSL shader on wgpu or an MSL shader on Metal, checked by pixel probes, including after a resize) | 40/40 steps on wgpu, 40/40 on Metal |

The self-tests drive the app with synthesized AppKit events inside the process. Only these checks were run on this commit;
nothing else in this repository is claimed to work.

### Not verified or not included

| Area | State |
|---|---|
| Other examples, test suites, packaging (`.app`/DMG), benchmarks, the `gx` tool, the dev inspector | not included in this snapshot |
| App-drawn GPU panels | the app's shader renders into a texture the renderer owns, on the same device. Importing external textures, sharing across processes, zero-copy video and media decoding are not implemented |
| Windows and Linux backends | in development, not included; nothing is claimed for them |
| Accessibility | early; only the in-process checks above, not tested with a screen reader |
| JIT `dotnet run`, Intel Macs, other macOS versions | not verified at this commit |

## Build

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
