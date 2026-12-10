# Gpx.Platform.Linux

Linux platform for Gpx: X11 windows and input (Xlib + xkbcommon), fontconfig + FreeType text; rendering through Gpx.Renderer.Wgpu (Vulkan) with a labelled CPU fallback. Managed only; system libraries are loaded by soname at run time.

The software fallback uses `Gpx`. If your project also uses `Gpx.Headless` types, reference `Gpx.Platform.Headless` directly.

**Status:** pre-1.0. Versions ending in `-local` are local test builds that were never published; `-preview.N` and `-rc.N` versions are public prereleases. The API can change between 0.x releases (`docs/VERSIONING.md` in the source tree).

**License:** MIT, Copyright (c) 2026 jvz-devx. The licence text is `LICENSE.txt` in this package and third-party notices are in `THIRD_PARTY_NOTICES.md`.

Target framework: `net11.0`. Trimming and Native AOT compatible. Full package matrix and per-RID claims: `docs/PACKAGING.md` in the source tree.

**Not verified from this package.** It was packed on macOS. Run `packaging/verify-consumer.cs` on a Linux host before relying on it.
