# Native AOT sizes on osx-arm64 (2026-12-13)

Measured on commit `30881097d08623ce5951654b5939bf374140d33f` with .NET SDK `11.0.100`, Xcode `26.6`, Apple clang `21.0.0`, and pinned `wgpu-native` `b83eb645` (`29.184.62.182`).
All totals are exact file lengths in bytes (`os.path.getsize`), excluding `.dSYM` symbol bundles (equivalent to excluding `.dbg`/`.pdb` on Linux and Windows). Decimal MB (`10^6` bytes) matches `bench/compare/REPORT.md`.

## Comparison apps (`OptimizationPreference=Speed`, `PublishAot=true`, `InvariantGlobalization=true`)

| App | Executable (bytes) | Executable (MB) | Shipped folder (bytes) | Shipped folder (MB) | Shipped files |
|---|---:|---:|---:|---:|---|
| CompareGpx (default, wgpu + Metal) | 11,435,704 | 11.44 | 11,435,704 | 11.44 | `CompareGpx` |
| CompareGpx (`-p:GpxWgpu=false`, Metal only) | 5,953,464 | 5.95 | 5,953,464 | 5.95 | `CompareGpx` |
| CompareAvalonia (Avalonia 12.2.1 + DataGrid 12.1.2) | 20,535,392 | 20.54 | 40,753,376 | 40.75 | `CompareAvalonia` (20,535,392), `libAvaloniaNative.dylib` (2,093,728), `libHarfBuzzSharp.dylib` (2,922,800), `libSkiaSharp.dylib` (15,201,456) |

## Template (`HelloGpx`) and `KitGallery`

`HelloGpx` was generated from the local `gpx-app` template package (`0.1.0-local`, packed with `libgpx_native.a` and `libwgpu_native.a`) via `dotnet run --file packaging/first-hour.cs -- --feed <feed> --aot --window off --work /private/tmp/gpx-size-walk` (blended optimization, `StackTraceSupport=false`). Variants were republished from `HelloGpx.csproj` with `-t:Rebuild -c Release -r osx-arm64` into fresh output folders. `KitGallery` was published directly from `examples/KitGallery/KitGallery.csproj` (`-c Release -r osx-arm64`, `OptimizationPreference=Speed`, `StackTraceSupport=false`, `IlcDehydrate=true`).

| Target | App and switches | Executable (bytes) | Executable (MB) | Shipped folder (bytes) | Shipped folder (MB) | Smoke / self-test |
|---|---|---:|---:|---:|---:|---|
| osx-arm64 | HelloGpx (default, wgpu + Metal) | 10,110,456 | 10.11 | 10,110,456 | 10.11 | `3/3 frames drawn by wgpu` |
| osx-arm64 | HelloGpx (`-p:GpxWgpu=false`, Metal only) | 4,611,672 | 4.61 | 4,611,672 | 4.61 | `3/3 frames drawn by metal` |
| osx-arm64 | HelloGpx (`-p:StackTraceSupport=true`) | 10,458,152 | 10.46 | 10,458,152 | 10.46 | not run |
| osx-arm64 | HelloGpx (`-p:OptimizationPreference=Size`) | 10,027,592 | 10.03 | 10,027,592 | 10.03 | not run |
| osx-arm64 | HelloGpx (`Size` + `-p:GpxWgpu=false`) | 4,528,776 | 4.53 | 4,528,776 | 4.53 | not run |
| osx-arm64 | KitGallery (default, wgpu + Metal) | 11,718,088 | 11.72 | 11,718,088 | 11.72 | `GPX_SELFTEST=1`: 21/21 steps passed |
| osx-arm64 | KitGallery (`-p:GpxWgpu=false`, Metal only) | 6,219,304 | 6.22 | 6,219,304 | 6.22 | `GPX_SELFTEST=1`: 21/21 steps passed |

## Static linking verification (`otool -L`)

On `osx-arm64` Native AOT, `Gpx.Platform.Mac.targets` links `libgpx_native.a` statically and `Gpx.Renderer.Wgpu.targets` links `libwgpu_native.a` statically (via `DirectPInvoke`), removing both `.dylib` files from the publish folder. Neither `libwgpu_native.dylib` nor `libgpx_native.dylib` ships in the publish folder or appears in `otool -L` output for `CompareGpx`, `HelloGpx`, or `KitGallery`; all linked dynamic libraries are macOS system libraries (`/usr/lib/libSystem.B.dylib`, `/usr/lib/libobjc.A.dylib`, `/usr/lib/swift/libswiftCore.dylib`, `/usr/lib/swift/libswiftFoundation.dylib`, `/usr/lib/libicucore.A.dylib`) and Apple system frameworks (`AppKit`, `Metal`, `QuartzCore`, `CoreText`, `CoreGraphics`, `ImageIO`, `UniformTypeIdentifiers`, `Carbon`, `Foundation`, `CoreFoundation`, `IOSurface` when wgpu is linked, `CryptoKit`, `Network`, `Security`, `GSS`).

Static `libwgpu_native.a` adds `5,498,784` bytes (`5.50 MB`) to `HelloGpx` and `KitGallery`, and `5,482,240` bytes (`5.48 MB`) to `CompareGpx`. Passing `-p:GpxWgpu=false` omits `libwgpu_native.a` (leaving the managed renderer code) so the binary uses Gpx's built-in Metal renderer directly.
