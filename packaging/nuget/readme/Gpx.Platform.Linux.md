# Gpx.Platform.Linux

Linux platform for Gpx: Wayland and X11 windows and input, fontconfig and FreeType text, rendering through Gpx.Renderer.Wgpu (Vulkan) with a labelled CPU fallback. System libraries are loaded by soname at run time.

The software fallback uses `Gpx`. If your project also uses `Gpx.Headless` types, reference `Gpx.Platform.Headless` directly.

Use the same version of all Gpx packages. Local builds are unpublished. The API can change during 0.x and prereleases. Starting with 1.0, breaking changes to the supported API require a new major version. See `docs/VERSIONING.md` for exclusions.

**License:** MIT, Copyright (c) 2026 jvz-devx. The licence text is `LICENSE.txt` in this package and third-party notices are in `THIRD_PARTY_NOTICES.md`.

Target framework: `net10.0` (compatible with .NET 10 and .NET 11+). Trimming and Native AOT compatible. Full package matrix and per-RID claims: `docs/PACKAGING.md` in the source tree.

Use `packaging/verify-consumer.cs` from the source tree to test a clean consumer on your target system.
