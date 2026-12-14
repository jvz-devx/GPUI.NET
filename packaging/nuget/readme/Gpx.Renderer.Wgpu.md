# Gpx.Renderer.Wgpu

wgpu renderer for Gpx over wgpu-native's C API: Metal on macOS, DX12 on Windows, Vulkan/GL on Linux. Register it before opening windows; `GPX_RENDERER=wgpu|metal` picks the renderer at run time.

```csharp
Renderers.Register(new WgpuRendererFactory());
```

Use the same version of all Gpx packages. Local builds are unpublished. The API can change during 0.x and prereleases. Starting with 1.0, breaking changes to the supported API require a new major version. See `docs/VERSIONING.md` for exclusions.

**License:** MIT, Copyright (c) 2026 jvz-devx. The licence text is `LICENSE.txt` in this package and third-party notices are in `THIRD_PARTY_NOTICES.md`. The notices for the bundled wgpu-native libraries are in `THIRD-PARTY-NOTICES.md` and `licenses/`.

Target framework: `net10.0` (compatible with .NET 10 and .NET 11+). Trimming and Native AOT compatible. Full package matrix and per-RID claims: `docs/PACKAGING.md` in the source tree.

## Native assets (built from wgpu-native b83eb64, unmodified)

| Path in package | RID | Status |
|---|---|---|
| `runtimes/osx-arm64/native/libwgpu_native.dylib` | osx-arm64 | JIT; verified by a clean consumer on macOS |
| `staticlib/osx-arm64/libwgpu_native.a` | osx-arm64 | Opt-in Native AOT static link (`-p:GpxWgpu=true`); verified by a clean consumer on macOS |
| `runtimes/win-x64/native/wgpu_native.dll` | win-x64 | JIT and Native AOT, loaded at runtime |
| `runtimes/linux-x64/native/libwgpu_native.so` | linux-x64 | JIT and Native AOT, loaded at runtime |

On macOS (`osx-arm64`), built-in Metal is the default renderer and Native AOT publishes default to `GpxWgpu=false` (leaving `libwgpu_native.a` out of the executable); pass `-p:GpxWgpu=true` to statically link wgpu-native into a macOS Native AOT binary. On other RIDs, `-p:GpxWgpu=false` leaves wgpu-native out of a Native AOT publish.

wgpu-native and the Rust crates it is built from are under permissive licences (MIT/Apache-2.0 and others). If you distribute a binary that contains them, include `THIRD-PARTY-NOTICES.md` and the files under `licenses/` from this package.
