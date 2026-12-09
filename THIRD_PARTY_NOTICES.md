# Third-party notices

This file covers third-party material that this repository refers to or depends on. It does not grant a license to the
project's own files; see the License section of the README.

## wgpu-native (optional renderer dependency)

- Project: https://github.com/gfx-rs/wgpu-native, release `v29.0.1.1` (commit `6aed50955d934ac36049ba8d002034841633ae02`).
- License: MIT OR Apache-2.0, Copyright (c) 2021 The gfx-rs developers. Texts: [native/wgpu/licenses/LICENSE.MIT](native/wgpu/licenses/LICENSE.MIT),
  [native/wgpu/licenses/LICENSE.APACHE](native/wgpu/licenses/LICENSE.APACHE) (identical to the files in that commit).
- The native renderer binaries are fetched build inputs. `native/wgpu/fetch.sh` downloads the official release asset from GitHub and refuses it
  unless its SHA-256 matches the pinned value.
- `src/Gpx.Renderer.Wgpu/Native/WgpuNative.cs` is a hand-written C# binding that mirrors declarations of the C headers `wgpu.h`
  (wgpu-native, license above) and `webgpu.h` (below). `examples/Workbench/WebGpuBinding.cs` is a smaller hand-written binding that
  mirrors declarations of `webgpu.h` for the example's own shader.
- On macOS, a Native AOT build with wgpu enabled links `libwgpu_native.a` statically, including the Rust crates it is built from. If you
  distribute such a binary, include the notices for wgpu-native and those crates. A per-crate license list taken from that
  release's `Cargo.lock` is in [native/wgpu/LICENSES-inventory.md](native/wgpu/LICENSES-inventory.md); it is a superset of what
  the macOS library links.

## webgpu-headers

- Project: https://github.com/webgpu-native/webgpu-headers, commit `673658bc2bd70ec39fc55ebe6bb0173cf6d0a603` (the version
  wgpu-native `v29.0.1.1` uses).
- License: BSD-3-Clause, Copyright (c) 2019, "WebGPU native" developers. Full text:
  [native/wgpu/licenses/LICENSE.webgpu-headers](native/wgpu/licenses/LICENSE.webgpu-headers) (identical to the file in that commit).
- This checkout carries no copy of these files. The pinned wgpu-native release archives, which `native/wgpu/fetch.sh` downloads and checks by SHA-256, contain `include/webgpu/webgpu.h` and the WebGPU schema `wgpu-native-meta/webgpu.yml`, both marked BSD-3-Clause, and the wgpu-native extension header `include/webgpu/wgpu.h` under the wgpu-native terms above. The managed binding mirrors declarations, and the macOS ABI probe compiles against the fetched headers. These three inputs are absent from the inspected NuGet archives.

## .NET runtime

A Native AOT build links the .NET runtime (MIT, Copyright (c) .NET Foundation and Contributors) into the executable. If you
distribute a binary, include the [.NET runtime notices](https://github.com/dotnet/runtime/blob/main/THIRD-PARTY-NOTICES.TXT).

## Oklab

The Oklab gradient interpolation in `native/shaders/gpx.metal` and `src/Gpx.Renderer.Wgpu/Shaders/gpx.wgsl` uses the
published Oklab conversion matrices by Björn Ottosson (https://bottosson.github.io/posts/oklab/). Only the numeric constants
of the color space are used; the shader code is written for this project.

## GPUI and component-kit references (reference only)

GPUI (https://github.com/zed-industries/zed, Apache-2.0) is not a dependency and none of its files are bundled. Its source at
commit `7c643f4538453dab53a963456a0eed06f12fc8c2` was read as a reference for API shape and behavior, including its comments,
shaders and tests; the implementation in this repository is original code. Many files name the upstream type, function or
file they follow. [Security and rights](docs/SECURITY-AND-RIGHTS.md) records a text-similarity scan against that commit and
what such a scan cannot detect. For `src/Gpx.Kit`, the documentation of GPUI Kit and shadcn/ui was read for component
behavior and visual direction only; no source code from them is included.

## Optional OS runtime libraries (dynamically loaded, not bundled)

The Linux X11 backend requires Xlib, Fontconfig and FreeType. Xcursor supplies themed cursors, RandR supplies monitor information, XInput2 supplies extended pointer events through libXi, and libxkbcommon with its X11 companion supplies keyboard mapping and Compose. The backend has fallback paths for missing extensions. These libraries come from the host.

- HarfBuzz provides complex text shaping when available. Without it the Linux backend uses its simple shaper. FriBidi is an optional comparison library for the bidirectional-text tests only.
- SVG rasterization uses librsvg and the Cairo, GLib and GObject libraries it depends on. WebP decoding uses libwebp, and animated WebP also needs libwebpdemux. A missing decoder leaves that operation unavailable.
- The AT-SPI text bridge uses optional ICU4C for word and sentence boundaries. Its portable tests can use Apple's system ICU on macOS. Simpler boundaries are available without ICU.
- The macOS backend links Apple system frameworks including AppKit through Cocoa, CoreText, CoreGraphics, QuartzCore, Metal, ImageIO and Carbon.

None of these OS library files are copied into the source tree or the inspected Gpx packages. The wgpu binaries listed above are packaged separately under their own notices. [Linux backend](docs/LINUX-BACKEND.md) · [Packaging](docs/PACKAGING.md).
