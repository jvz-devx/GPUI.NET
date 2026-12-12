# Third-party notices: Gpx.Renderer.Wgpu

## wgpu-native (bundled native libraries)

- Project: https://github.com/gfx-rs/wgpu-native, commit `b83eb6454f908f179a06e149ba212d57a1468ad0`.
- Bundled builds from unmodified upstream sources, pinned by SHA-256 in `native/wgpu/fetch.sh`:
  - `runtimes/osx-arm64/native/libwgpu_native.dylib`, `staticlib/osx-arm64/libwgpu_native.a`
  - `runtimes/win-x64/native/wgpu_native.dll`
  - `runtimes/linux-x64/native/libwgpu_native.so`
- License: MIT OR Apache-2.0, Copyright (c) 2021 The gfx-rs developers. Texts: `licenses/wgpu-native/LICENSE.MIT`,
  `licenses/wgpu-native/LICENSE.APACHE`.
- The libraries contain the Rust crates wgpu-native is built from. A per-crate licence list taken from that commit's `Cargo.lock`
  is in `licenses/wgpu-native/CRATES-INVENTORY.md` (a superset of what each platform library links; all permissive). If you
  distribute a binary that contains wgpu-native, include these notices.

## webgpu-headers

- Project: https://github.com/webgpu-native/webgpu-headers, commit `673658bc2bd70ec39fc55ebe6bb0173cf6d0a603`.
- License: BSD-3-Clause, Copyright (c) 2019, "WebGPU native" developers. Text: `licenses/webgpu-headers/LICENSE.webgpu-headers`.
- The C# binding in `Gpx.Renderer.Wgpu.dll` is hand-written and mirrors declarations of `webgpu.h` / `wgpu.h`; the headers are not included.

## Oklab

The WGSL shader embedded in `Gpx.Renderer.Wgpu.dll` uses the published Oklab conversion matrices by Björn Ottosson
(https://bottosson.github.io/posts/oklab/). Only the numeric constants are used.
