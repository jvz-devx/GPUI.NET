# Gpx.Platform.Windows

Windows platform for Gpx: Win32 windows/input/IME, DirectWrite text, UI Automation, file dialogs, drag and drop; rendering through Gpx.Renderer.Wgpu (DX12) with a labelled GDI software fallback. Managed only (system DLLs).

The software fallback uses `Gpx`. If your project also uses `Gpx.Headless` types, reference `Gpx.Platform.Headless` directly.

**Status:** pre-1.0. Versions ending in `-local` are local test builds that were never published; `-preview.N` and `-rc.N` versions are public prereleases. The API can change between 0.x releases (`docs/VERSIONING.md` in the source tree).

**License:** MIT, Copyright (c) 2026 jvz-devx. The licence text is `LICENSE.txt` in this package and third-party notices are in `THIRD_PARTY_NOTICES.md`.

Target framework: `net11.0`. Trimming and Native AOT compatible. Full package matrix and per-RID claims: `docs/PACKAGING.md` in the source tree.

**Not verified from this package.** It was packed on macOS. Run `packaging/verify-consumer.cs` on a Windows host before relying on it.
