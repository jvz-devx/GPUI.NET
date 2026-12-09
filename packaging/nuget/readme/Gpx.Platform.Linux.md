# Gpx.Platform.Linux

Linux platform for Gpx: X11 windows and input (Xlib + xkbcommon), fontconfig + FreeType text; rendering through Gpx.Renderer.Wgpu (Vulkan) with a labelled CPU fallback. Managed only; system libraries are loaded by soname at run time.

The software fallback uses `Gpx`. If your project also uses `Gpx.Headless` types, reference `Gpx.Platform.Headless` directly.

**Status:** local prerelease (`-local` version) built from the GPUI.NET source tree. It is not published and not a 1.0. No licence has been chosen for GPUI.NET yet, so this package carries no licence grant.

Target framework: `net11.0`. Trimming and Native AOT compatible. Full package matrix and per-RID claims: `docs/PACKAGING.md` in the source tree.

**Not verified from this package.** It was packed on macOS. Run `packaging/verify-consumer.cs` on a Linux host before relying on it.
