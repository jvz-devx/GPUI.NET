# Gpx.Platform.Windows

Windows platform for Gpx: Win32 windows/input/IME, DirectWrite text, UI Automation, file dialogs, drag and drop; built-in Direct3D 11 rendering on feature level 11_0 hardware by default, with Gpx.Renderer.Wgpu (DX12) and a labelled GDI software fallback. Managed only (system DLLs).

The software fallback uses `Gpx`. If your project also uses `Gpx.Headless` types, reference `Gpx.Platform.Headless` directly.

Use the same version of all Gpx packages. Local builds are unpublished. The API can change during 0.x and prereleases. Starting with 1.0, breaking changes to the supported API require a new major version. See `docs/VERSIONING.md` for exclusions.

**License:** MIT, Copyright (c) 2026 jvz-devx. The licence text is `LICENSE.txt` in this package and third-party notices are in `THIRD_PARTY_NOTICES.md`.

Target framework: `net10.0` (compatible with .NET 10 and .NET 11+). Trimming and Native AOT compatible. Full package matrix and per-RID claims: `docs/PACKAGING.md` in the source tree.

Built-in Direct3D 11 is the default on feature level 11_0 hardware; set `GPX_RENDERER=wgpu` to request wgpu or `GPX_RENDERER=software` for GDI.
