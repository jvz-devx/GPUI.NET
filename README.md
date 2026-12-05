# GPUI.NET

GPUI.NET is an independent, unofficial clean-room reimplementation of the programming model of
[GPUI](https://www.gpui.rs/), the UI framework of the [Zed](https://github.com/zed-industries/zed) editor, in C# for
.NET 11 with [Native AOT](https://learn.microsoft.com/dotnet/core/deploying/native-aot/). The toolkit's working name is Gpx.

It is not affiliated with or endorsed by Zed Industries. No GPUI source code, shaders, comments, tests or assets are
copied. The implementation is written from GPUI's public API shape and observable behavior.

## Status

Early, active development. **No source code is published in this repository yet.** Source will be pushed here as
reviewed snapshots once the project reaches a stable, verified milestone. Each snapshot will say what was tested at that
exact revision. Until then, nothing in this repository is verified to build or run.

| Area | State |
|---|---|
| macOS on Apple silicon, Metal renderer, AppKit windows, CoreText text | in development, not yet verified end to end |
| Core model (entities, views, elements, flexbox layout), input, focus and actions | in development |
| wgpu renderer | planned |
| Windows backend | planned |
| Linux backend | planned |
| Accessibility (screen readers) | planned |

This is not GPUI feature parity. Expect missing APIs and breaking changes.

## Upstream references

- GPUI website: https://www.gpui.rs/
- GPUI source (crates/gpui in the Zed repository): https://github.com/zed-industries/zed/tree/main/crates/gpui
- .NET Native AOT deployment: https://learn.microsoft.com/dotnet/core/deploying/native-aot/

## License

No license has been published in this repository yet. Until one is added, no rights to reuse the contents are granted.
