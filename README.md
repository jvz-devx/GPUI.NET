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

This snapshot contains the core library, the macOS platform layer, basic components and the Counter example:

| Path | What it is |
|---|---|
| `src/Gpx` | core: app and entity model, views and elements, flexbox layout, styling, text, input dispatch, focus, actions, key bindings |
| `src/Gpx.Platform.Mac` | macOS platform: AppKit windows and input, CoreText text, Metal renderer, via the Objective-C shim in `native/` |
| `src/Gpx.Components` | basic controls and a text input |
| `native/` | Objective-C shim and Metal shaders, built by the Mac project with Xcode's `clang` and `metal` |
| `examples/Counter` | the smallest app: state in a view, buttons, key bindings in a key context |

### Verified at this commit

On an Apple silicon Mac with .NET SDK 11.0.100 and Xcode:

- `examples/Counter` publishes as a Native AOT `osx-arm64` executable (3,157,928 bytes) with 0 trim/AOT warnings.
  It links only libraries and frameworks that ship with macOS.
- Its self-test passes 7 of 7 steps on the Metal renderer: layout, mouse clicks and key bindings change the count
  through synthesized AppKit events, and pixel probes check a captured frame.

Only these two checks were run on this commit. Nothing else in this repository is claimed to work.

### Not verified or not included

| Area | State |
|---|---|
| Other examples, test suites, packaging (`.app`/DMG), benchmarks | not included in this snapshot |
| wgpu renderer | in development, not included |
| Windows backend | in development, not included |
| Linux backend | in development, not included |
| Accessibility (screen readers) | not implemented |
| JIT `dotnet run`, other Macs and macOS versions | not verified at this commit |

## Build

Requires macOS on Apple silicon, the .NET SDK 11.0.100 (pinned in `global.json`) and Xcode with the Metal toolchain.

```sh
dotnet publish examples/Counter/Counter.csproj -c Release -r osx-arm64 -o out
./out/Counter                                  # opens the Counter window
GPX_SELFTEST=1 GPX_SELFTEST_OUT=out/selftest ./out/Counter   # self-test; exit code 0 = all steps passed
```

## Upstream references

- GPUI website: https://www.gpui.rs/
- GPUI source (crates/gpui in the Zed repository): https://github.com/zed-industries/zed/tree/main/crates/gpui
- .NET Native AOT deployment: https://learn.microsoft.com/dotnet/core/deploying/native-aot/

## Third-party code

The source in this repository contains no third-party code. GPUI was read as a reference only. A Native AOT build links
the .NET runtime (MIT, .NET Foundation and Contributors) into the executable; if you distribute a binary you build, include
the [.NET runtime notices](https://github.com/dotnet/runtime/blob/main/THIRD-PARTY-NOTICES.TXT). No binaries are published here.

## License

No license has been published in this repository yet. Until one is added, no rights to reuse the contents are granted.
