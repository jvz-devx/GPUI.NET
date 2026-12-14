# Gpx.Platform.Mac

macOS platform for Gpx: AppKit windows and input (keyboard, IME, mouse, trackpad), CoreText text system, Metal renderer with a CoreGraphics fallback, menus, dialogs, accessibility, all through a small Objective-C shim (`gpx_native`).

Use the same version of all Gpx packages. Local builds are unpublished. The API can change during 0.x and prereleases. Starting with 1.0, breaking changes to the supported API require a new major version. See `docs/VERSIONING.md` for exclusions.

**License:** MIT, Copyright (c) 2026 jvz-devx. The licence text is `LICENSE.txt` in this package and third-party notices are in `THIRD_PARTY_NOTICES.md`. The notices for the bundled native shim are in `THIRD-PARTY-NOTICES.md`.

Target framework: `net10.0` (compatible with .NET 10 and .NET 11+). Trimming and Native AOT compatible. Full package matrix and per-RID claims: `docs/PACKAGING.md` in the source tree.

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
