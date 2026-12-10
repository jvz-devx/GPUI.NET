# Gpx.Renderer.Wgpu

wgpu renderer for Gpx over wgpu-native's C API: Metal on macOS, DX12 on Windows, Vulkan/GL on Linux. Register it before opening windows; `GPX_RENDERER=wgpu|metal` picks the renderer at run time.

```csharp
Renderers.Register(new WgpuRendererFactory());
```

**Status:** pre-1.0. Versions ending in `-local` are local test builds that were never published; `-preview.N` and `-rc.N` versions are public prereleases. The API can change between 0.x releases (`docs/VERSIONING.md` in the source tree).

**License:** MIT, Copyright (c) 2026 jvz-devx. The licence text is `LICENSE.txt` in this package and third-party notices are in `THIRD_PARTY_NOTICES.md`. The notices for the bundled wgpu-native libraries are in `THIRD-PARTY-NOTICES.md` and `licenses/`.

Target framework: `net11.0`. Trimming and Native AOT compatible. Full package matrix and per-RID claims: `docs/PACKAGING.md` in the source tree.

## Native assets (official wgpu-native v29.0.1.1 release, unmodified)

| Path in package | RID | Status |
|---|---|---|
| `runtimes/osx-arm64/native/libwgpu_native.dylib` | osx-arm64 | JIT; verified by a clean consumer on macOS |
| `staticlib/osx-arm64/libwgpu_native.a` | osx-arm64 | Native AOT static link; verified by a clean consumer on macOS |
| `runtimes/win-x64/native/wgpu_native.dll` | win-x64 | shipped, **not verified** from this package |
| `runtimes/linux-x64/native/libwgpu_native.so` | linux-x64 | shipped, **not verified** from this package |

`-p:GpxWgpu=false` leaves wgpu-native out of a Native AOT publish (the platform then uses its built-in renderer).

wgpu-native and the Rust crates it is built from are under permissive licences (MIT/Apache-2.0 and others). If you distribute a binary that contains them, include `THIRD-PARTY-NOTICES.md` and the files under `licenses/` from this package.
