# Gpx.Platform.Windows

Windows platform for Gpx: Win32 windows/input/IME, DirectWrite text, UI Automation, file dialogs, drag and drop; rendering through Gpx.Renderer.Wgpu (DX12) with a labelled GDI software fallback. Managed only (system DLLs).

The software fallback uses `Gpx`. If your project also uses `Gpx.Headless` types, reference `Gpx.Platform.Headless` directly.

**Status:** local prerelease (`-local` version) built from the GPUI.NET source tree. It is not published and not a 1.0. No licence has been chosen for GPUI.NET yet, so this package carries no licence grant.

Target framework: `net11.0`. Trimming and Native AOT compatible. Full package matrix and per-RID claims: `docs/PACKAGING.md` in the source tree.

**Not verified from this package.** It was packed on macOS. Run `packaging/verify-consumer.sh` on a Windows host before relying on it.
