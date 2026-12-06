# Gpx.Platform.Mac

macOS platform for Gpx: AppKit windows and input (keyboard, IME, mouse, trackpad), CoreText text system, Metal renderer with a CoreGraphics fallback, menus, dialogs, accessibility, all through a small Objective-C shim (`gpx_native`).

**Status:** local prerelease (`-local` version) built from the GPUI.NET source tree. It is not published and not a 1.0. No licence has been chosen for GPUI.NET yet, so this package carries no licence grant.

Target framework: `net11.0`. Trimming and Native AOT compatible. Full package matrix and per-RID claims: `docs/PACKAGING.md` in the source tree.

## Native assets

| Path in package | Used for |
|---|---|
| `runtimes/osx-arm64/native/libgpx_native.dylib` | `dotnet build` / `dotnet run` (JIT) |
| `staticlib/osx-arm64/libgpx_native.a` | Native AOT: linked into the executable |
| `buildTransitive/Gpx.Platform.Mac.targets` | adds the static library and system frameworks to Native AOT links; keeps the dylib out of AOT publish output |

Only **osx-arm64** (Apple silicon, macOS 14+) is shipped. Native AOT for `osx-x64` stops with an error.

```sh
dotnet publish -c Release -r osx-arm64 -p:PublishAot=true   # one executable; links only system libraries
```

Set `GPX_NO_ACTIVATE=1` to open windows without activating the app (useful for tests on a machine in use).
