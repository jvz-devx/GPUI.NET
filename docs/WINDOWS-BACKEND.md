# Windows backend (Gpx.Platform.Windows) — design, status, test lanes

Owner: agent G. Unofficial clean-room port of GPUI's Windows platform behavior to C#; not affiliated with Zed Industries.
Upstream reference (read-only): `.reference/zed` @ 7c643f4538453dab53a963456a0eed06f12fc8c2, crates `gpui_windows` and `gpui_d3d11`.
No upstream code, shaders, comments or tests were copied; files cite the upstream file whose *behavior* they mirror.

**Status in one line:** the Win32 platform, DirectWrite text system and input/IME bridge are written and compile on macOS
(AOT analyzers on, 0 warnings); their interop is machine-checked against Microsoft's Win32 metadata. **Nothing has run on Windows
yet**: the VM lane is parked on an SSH host-key decision (coord/issues/G-vm-hostkey.md). No Windows feature is claimed as working
until a result file in `results/windows/` shows it ran on the VM.

## 1. Direction (2026-12-05)
- Rendering on Windows is **wgpu (DX12 backend) via agent W's binding** (`src/Gpx.Renderer.Wgpu`), attached to the window through
  `IPlatformWindow.Surface = (SurfaceKind.Win32Hwnd, HWND, HINSTANCE)` (src/Gpx/Platform/Renderer.cs). G does **not** ship a separate
  D3D11 renderer (one was started before this direction and removed).
- The app is a native Windows app, not a wrapper around OS widgets: custom-rendered UI (wgpu), idiomatic C#, but real OS behavior
  (per-monitor DPI, Win32 keyboard/IME, clipboard, menus, cursors, accessibility through UI Automation — see the parity plan, §7).
- The Linux lane (agent L) consumes the same wgpu binding through `PlatformSurface`; G keeps the platform shape parallel
  (Platform / Window / Dispatcher / TextSystem / input mapping) and shares findings via coord/issues.

## 2. Architecture

```
App code (Entities, IRender views, actions)           — unchanged across platforms
Gpx core (B/C): Window frame loop, layout, Scene, dispatch, focus, keymap
──── IPlatform / IPlatformWindow / IPlatformTextSystem / IRenderer seam ────
Gpx.Platform.Windows (G)
  WindowsPlatform     UI thread: GetMessage/TranslateMessage/DispatchMessage; message-only window for cross-thread wakeups;
                      hidden top-level broadcast window (WM_DISPLAYCHANGE; lane W4);
                      VsyncThread (DwmFlush-paced, runs only while a frame is requested); menus (HMENU per window); clipboard
                      (typed: text + metadata, images, file paths; or the in-process private clipboard when GPX_PASTEBOARD_NAME is
                      set); cursors (LoadCursor/SetCursor)
  WindowsDispatcher   ConcurrentQueue + PostMessage(WM_APP+1); DispatchAfter via timers
  WindowsWindow       HWND (WS_OVERLAPPEDWINDOW / WS_POPUP), per-monitor-v2 DPI (WM_DPICHANGED → suggested rect, scale = dpi/96),
                      mouse/wheel/keys/IMM32 IME → PlatformInput, Surface = (Win32Hwnd, hwnd, hinstance), IRenderer selection
  DirectWriteTextSystem  IDWriteFactory/Factory2: font resolution, metrics, IDWriteTextLayout shaping + fallback + bidi read through a
                      hand-built IDWriteTextRenderer, IDWriteGlyphRunAnalysis grayscale raster with 4 sub-pixel variants, color
                      glyph layers (TranslateColorGlyphRun) composited to premultiplied BGRA for emoji
  Rendering/SoftwareGdiRenderer  labelled CPU fallback: B's SoftwareRaster + GDI StretchDIBits (only when no wgpu renderer)
Gpx.Renderer.Wgpu (W)  wgpu-native: DX12 swap chain on the HWND, atlas textures, instanced WGSL pipelines
```

Renderer selection per window (`WindowsWindow.CreateRenderer` → `Rendering/RendererSelection.cs`): `GPX_RENDERER` env, else
`WindowOptions.Renderer`; `auto`/`wgpu` → `Renderers.Find("wgpu")` with `Supports(Win32Hwnd)` → **swap-chain preflight** (section 6a)
→ `CreateForSurface`. If no factory is registered, the preflight fails or the factory throws, the window uses `software-gdi` and
records why in `RendererFallbackReason` and `RendererInfo.Driver`; `RendererInfo.IsSoftware` is then true.

### What runs where (GPU vs compositor vs CPU)
| Stage | Where | Notes |
|---|---|---|
| Layout, Scene building, input dispatch | CPU (UI thread) | Gpx core, identical on all platforms |
| Text shaping, fallback, bidi | CPU (DirectWrite) | IDWriteTextLayout |
| Glyph rasterization | CPU (DirectWrite rasterizer) | A8 coverage / BGRA emoji, uploaded once into the renderer's atlas |
| Scene drawing | **GPU** when wgpu picks a hardware DX12 adapter; **CPU** when the adapter is WARP ("Microsoft Basic Render Driver") or when the window uses `software-gdi` | reported via `RendererInfo` (Backend, Adapter, DeviceType, IsSoftware) |
| Presentation | DXGI flip-model swap chain (wgpu) → DWM compositor; `software-gdi` blits with GDI into the redirection surface → DWM | DWM composition is the OS's, not ours |

## 3. AOT-safe interop
- `[assembly: DisableRuntimeMarshalling]`, `LibraryImport` for flat Win32 APIs, and **raw vtable calls through unmanaged function
  pointers** for COM (DirectWrite). No built-in COM marshalling, no RCWs, no `ComWrappers` needed: we only *consume* Microsoft COM
  objects, and the one callback interface (`IDWriteTextRenderer`) is a vtable of `[UnmanagedCallersOnly]` methods in native memory.
  `[GeneratedComInterface]` would also be AOT-safe; hand-written slots were chosen because they can be checked mechanically (next point)
  and keep the generated code size zero.
- **ABI check against official metadata** (`scripts/windows/abi-check.sh` → `results/windows/abi-check.json`): reads every vtable
  slot constant (Interop/Vtbl.cs), every `V(p)[Vt.I.M]` call signature (parameter count + return kind) and every IID, and the size of
  every interop struct, and compares them with `Windows.Win32.winmd` from the official `Microsoft.Windows.SDK.Win32Metadata` NuGet
  package (71.0.45-preview), using x64 layout rules. This is how slot/struct mistakes are caught without a Windows machine.
- Windows-only code is `[SupportedOSPlatform("windows")]`; the library compiles on macOS/Linux and `new WindowsPlatform()` throws
  `PlatformNotSupportedException` elsewhere.

## 4. Upstream behavior mirrored (file → file)
| gpui_windows | Gpx.Platform.Windows | Behavior |
|---|---|---|
| platform.rs | WindowsPlatform.cs | per-monitor-v2 DPI awareness, UI-thread message loop, quit/menus/clipboard/cursor |
| dispatcher.rs | WindowsDispatcher.cs | queue + one posted wake message per batch; DispatchAfter never early (§6c) |
| vsync.rs | WindowsPlatform.cs (VsyncThread) | compositor-paced frame callbacks; no wakeups while idle |
| window.rs | WindowsWindow.cs | HWND creation, DPI-scaled sizing, WM_DPICHANGED suggested rect, close veto |
| events.rs | WindowsWindow.Input.cs | mouse/wheel units and signs (wheel lines × SPI_GETWHEELSCROLLLINES, hwheel inverted), keydown → WM_CHAR ordering, IME composition |
| keyboard.rs | Input/Win32InputMapping.cs | VK → key names, OEM keys via the layout's unshifted char |
| direct_write.rs | Text/DirectWriteTextSystem.cs | Segoe UI as system font, fallback, grayscale raster with sub-pixel variants, color glyph layers |
| clipboard.rs | WindowsPlatform.Clipboard.cs, ClipboardCodec.cs | CF_UNICODETEXT (CRLF) + metadata formats, PNG/GIF/JFIF/SVG images + PNG copy, CF_DIB read as BMP, CF_HDROP read as paths (§6c) |
| platform.rs (open_with_system, on_displays_changed + its WM_DISPLAYCHANGE window) | ShellOpen.cs, WindowsPlatform.Displays.cs | ShellExecuteW "open" off the UI thread; display-change reports (§6c) |
| util.rs (cursor style → IDC_*) | WindowsPlatform.cs (CursorId) | system cursors for the PARITY 2.5 styles; Open/ClosedHand keep hand/size-all here (upstream: arrow) |
| (gpui: image crate + resvg) | Imaging/WicImageDecoder.cs, Imaging/D2DSvgRasterizer.cs | native codecs instead, as the Mac backend uses ImageIO/NSImage (see §6) |
| display.rs, platform.rs (open_url, reveal_path, keyboard_layout, appearance), events.rs (WM_SETTINGCHANGE, WM_INPUTLANGCHANGE), window.rs (toggle_fullscreen, dark title bar) | WindowsPlatform.System.cs, WindowsWindow.System.cs | displays, appearance, keyboard layout, shell, screen position, fullscreen |

## 5. The test VM and what can be measured there
VM: Windows 11 test VM, Intel GPU virtual function, auto-logon console session.
Environment discovery (`results/windows/vm-environment.json`): **not done** — parked before login (host key not pinned for this
address; same ed25519 fingerprint is pinned for <private-ip>, see coord/issues/G-vm-hostkey.md).

Planned discovery (read-only): OS edition/build, CPU arch, `Get-CimInstance Win32_VideoController` (adapter + driver), session facts
(`query session`), whether `dotnet` / .NET 11 SDK / VS Build Tools (`vswhere`, `link.exe`) / Windows SDK exist.

Test lanes (every result says which lane produced it):
| Lane | How | Can show | Cannot show |
|---|---|---|---|
| **mac-portable** | `./gx test` on macOS | input mapping logic, compile/AOT-analyzer cleanliness, ABI check | anything Windows actually does |
| **vm-ssh-offscreen/synthetic** | test exe over SSH in `C:\Users\testuser\gpx-scratch\<stamp>` | DirectWrite shaping/raster on real Windows fonts; HWND creation + message translation driven by `SendMessage` (synthetic, in-process); dispatcher/vsync; CPU fallback readback; wgpu offscreen render + adapter report | real keyboard/mouse/IME, anything a user sees, DWM-composed output (the SSH window station is not visible) |
| **vm-interactive-console** | GUI launched in testuser's console session via a one-shot `schtasks /IT` task | on-screen wgpu swap chain, real DPI of the display, focus/activation, real IME candidate UI, Narrator | — needs Jens's permission (guest config change); **PARKED** |

### Native AOT on Windows
- From macOS: impossible. `dotnet publish -r win-x64 -p:PublishAot=true` fails with
  `error : Cross-OS native compilation is not supported.` (results/windows/aot-cross-publish-attempt.txt). Native AOT for win-x64 needs
  a Windows host with the .NET SDK, the MSVC linker and the Windows SDK libraries.
- On the VM: only if those already exist there (discovery pending); installing them is forbidden by the brief → otherwise PARKED.
- Fallback used for the VM lane: `scripts/windows/publish-tests.sh` → self-contained **JIT** win-x64 build made on the Mac
  (PE32+ x86-64 console exe, 206 files, 84 MB, verified 2026-12-05 23:31). Results from it carry `"mode": "jit"` (from
  `RuntimeFeature.IsDynamicCodeSupported`) and are never presented as Native AOT.

### Portable suites that reference Gpx.Platform.Mac (lane B1, 2026-12-06)
Gpx.Style.Tests, Gpx.DevTools.Tests, Gpx.Testing.Tests, Gpx.Testing.Validation and Gpx.Wgpu.Tests reference Gpx.Platform.Mac (directly,
or through Gpx.Testing.Mac). Until B1, Gpx.Platform.Mac's `GpxBuildNative` target ran `native/build.sh` on every host: on a Windows test VM cmd.exe
was handed the .sh file and the Native AOT publish hung for 50 minutes (docs/evidence/WINDOWS-HOST-20261206T110440Z.md). Now:
- `native/build.sh` runs only on a macOS host for a macOS target (property `GpxMacNative`, default true only there). On Windows and
  Linux it is skipped; a build for a win-/linux- RID on the Mac passes `GpxMacNative=false` to every project reference
  (src/Gpx.Platform.Mac/build/Gpx.Platform.Mac.targets), so it is skipped there too. Each skip prints
  `Gpx.Platform.Mac: native/build.sh skipped (GpxMacNative=false; …)`. The managed Gpx.Platform.Mac.dll still compiles; its
  P/Invokes bind lazily and the Mac-only tests skip off macOS.
- libgpx_native (static library + frameworks for Native AOT, dylib for JIT) is linked/copied only when the app targets macOS.
- The five suites default to the host RID off macOS (win-x64, linux-x64, …) instead of osx-arm64; `-r` still overrides.
- Targeting macOS from Windows/Linux fails at once unless a prebuilt artifacts/native/libgpx_native.{a,dylib} is present.

Native AOT of these suites must be published on the target OS (cross-OS native compilation is unsupported), for example on Windows:
`dotnet publish tests\Gpx.Style.Tests\Gpx.Style.Tests.csproj -c Release -r win-x64 --self-contained true -p:PublishAot=true -o <out>`
(same for the other four; Linux: `-r linux-x64`). On the Mac, `dotnet build … -c Release -r win-x64` (or linux-x64) compiles them with
the trim/AOT analyzers on and without running `native/build.sh`.

## 6. Implemented vs not (honest list)
Implemented (compiled; Windows execution pending the VM):
- Win32 window lifecycle, per-monitor-v2 DPI, logical/device conversion, min size, resize, close veto, idempotent Dispose.
- Mouse (move/leave/down/up incl. X buttons, click counting, capture), wheel/hwheel (lines), keys (named/letters/digits/F-keys/OEM
  via layout, modifiers-changed events, key repeat flag, Win key = `Platform` modifier), WM_CHAR text (surrogate pairs, control chars
  dropped, suppressed when the keystroke was handled), IMM32 composition → marked text, commit, candidate window placement.
- Menus (HMENU, accelerator text shown; key equivalents are dispatched by the core keymap, not by the menu), clipboard (system or
  private), cursors, frame pacing, dispatcher.
- DirectWrite text system (all IPlatformTextSystem members). AddFonts: IDWriteFactory5 in-memory font file loader →
  IDWriteFontSetBuilder1 → IDWriteFactory3 custom collection; custom families are searched before system ones and layouts set the
  per-run collection (test `text/fonts/AddFonts…`; Windows run pending the VM). Font features (B's FontFeatures) → IDWriteTypography per
  run; font fallbacks (FontFallbacks) → IDWriteFontFallbackBuilder mapping per base family in front of the system fallback, set with
  IDWriteTextLayout2.SetFontFallback; fonts with features/fallbacks get their own FontId (tests `text/fonts/features…`,
  `text/fonts/fallbacks…`; coord/issues/G-B-font-features.md).
- Synthetic-input API on WindowsWindow (SendMessage-based, no OS permissions): SimulateClick, SimulateVirtualKey (+ SimulatedModifiers
  for ctrl/shift/alt without touching the system keyboard state), SimulateText, SimulateImeComposition/Commit (drives our bridge,
  not a real IME), DrawNow (one synchronous frame).
- UI Automation provider over C's AccessibilityTree (`Accessibility/`): WM_GETOBJECT(UiaRootObjectId) → fragment root (host =
  the HWND), one fragment per node with stable runtime ids, Navigate/BoundingRectangle (screen px)/ElementProviderFromPoint/GetFocus,
  properties (control type from role, name, automation id, help text, enabled, focus, offscreen, toggle state, value, level,
  position/size of set, IsDialog, range value/min/max/step, expand state, selected), Invoke/Toggle/Value patterns, RangeValue
  (SetValue steps with the node's Increment/Decrement actions toward the target), ExpandCollapse (Expand/Collapse actions, else Click),
  SelectionItem (Select = Click; the container is the nearest List/TabList/Grid/Table/Menu/ComboBox ancestor; RemoveFromSelection of a
  selected item is UIA_E_NOTSUPPORTED because Gpx has no deselect action), Selection on containers with selectable items (GetSelection,
  single selection, required for tab lists), Grid on Grid/Table nodes (row/column counts from AriaGridSize or the highest cell index;
  GetItem returns null for declared-but-unpainted rows), Table/TableItem on grids with ColumnHeader nodes (column headers; no row
  headers: the tree has no row-header role), GridItem on cells (column from the cell, row from the cell or its Row) and
  TextPattern on TextInput nodes (Accessibility/UiaTextRange.cs: the focused field's text and selection are snapshotted from the window's
  input handler after every frame; document/selection/visible ranges, Character (grapheme)/Word/Line/Document units, Move/MoveEndpoint/
  Expand/Compare/FindText/GetText, caret and range bounds, RangeFromPoint, TextSelectionChanged/TextChanged events), all routed to `Window.PerformAccessibilityAction` on the UI thread,
  focus/property (incl. range value, expand state, selection)/structure/invoked/element-selected events while a client listens, disconnect of removed nodes. Hand-built COM objects (AOT-safe);
  every slot, IID, struct, P/Invoke and UIA constant is checked by abi-check. The first WM_GETOBJECT turns tree collection on.
- System integration (agent A's PARITY 3.x members): `Displays` (EnumDisplayMonitors + GetMonitorInfoW + GetDpiForMonitor +
  EnumDisplaySettingsW refresh rate; logical bounds per monitor scale), `Appearance` + `OnAppearanceChange` (AppsUseLightTheme,
  WM_SETTINGCHANGE "ImmersiveColorSet"; the DWM title bar follows light/dark), `KeyboardLayout` (KLID + HKLM "Layout Text") +
  `OnKeyboardLayoutChange` (WM_INPUTLANGCHANGE), `ShouldAutoHideScrollbars` (DynamicScrollbars), `OpenUrl`/`RevealPath`
  (ShellExecuteW; explorer /select), window `ScreenBounds`/`SetScreenPosition` (client origin), `IsMinimized`/`IsMaximized`,
  `DisplayId`, `ToggleFullscreen` (borderless popup over the monitor, style + frame restored), `StartWindowMove` (HTCAPTION move
  loop), `SetEdited` (stored only: Windows has no edited indicator), file dialogs (`PromptForPaths`/`PromptForNewPath`: IFileOpenDialog/IFileSaveDialog on their own
  STA thread, owned by the active window, files/folders/multi-select, start folder, suggested name, overwrite prompt, result
  delivered on the UI thread; test `system/file dialogs…` creates and configures both dialogs without showing them — showing one
  needs the interactive console), `OnMoved` (B's 01:46 contract: WM_MOVE when the frame kept its size), WindowOptions PARITY 2.1.6 (StartState Maximized/Fullscreen
  with Bounds as the restore rectangle — a hidden Maximized window maximizes when first shown; DisplayId centers the frame in that monitor's
  work area; Minimizable=false drops WS_MINIMIZEBOX; AppId becomes the window's AppUserModelID (shell property store, cleared at WM_DESTROY);
  TabbingIdentifier/Decorations ignored; test `system/window options…`), OS file drag & drop → C's FileDropEvent
  (OLE IDropTarget registered per window, plus the shell's IDropTargetHelper so Explorer's drag image draws over the window, when the platform's OleInitialize succeeded — that needs an STA UI thread, see section 6a; CF_HDROP paths; Entered/Pending/Submit/Exited, the drop is accepted when a target took the files — otherwise
  DragAcceptFiles/WM_DROPFILES, drop only; `WindowsPlatform.DragDropMode` says which; tests `window/dragdrop/…` drive the real
  IDropTarget with a shell IDataObject for %WINDIR%\win.ini and a hand-built HDROP), menu validation (WM_INITMENUPOPUP greys out items whose action
  `OnValidateMenuAction` reports unhandled; test `window/menus/validation…`). Upstream reads appearance/auto-hide via WinRT UISettings; Gpx
  reads the registry values behind them (read-only). Tests `system/*` (5, Windows run pending the VM); OpenUrl/RevealPath are not
  run by tests (they would launch a browser/Explorer).
- Images (PARITY 2.13): `DecodeImage` uses Windows Imaging Component: PNG, JPEG, GIF, BMP, TIFF, ICO, JPEG XR and any installed codec
  (WebP/HEIF when present), converted to straight-alpha RGBA. Animated GIFs come back as full composited frames (frame offset,
  disposal 2/3, delay; 0–1 cs → 100 ms like browsers); other multi-frame files (ICO sizes, TIFF pages) return their largest frame.
  `RasterizeSvg` uses Direct2D's SVG renderer (ID2D1DeviceContext5, Windows 10 1703+) on a software WIC bitmap target: the root
  `<svg>` is sized to the viewport with preserveAspectRatio="none" (stretched, like the Mac backend), and the transformed overload
  draws the vectors with the transform as Direct2D's world transform (no bitmap resampling). Tests `imaging/…`, `svg/…` (fixture
  and preprocessing checks run on macOS; codec/Direct2D pixel checks pending the VM).
- Window prompt, restore bounds, bell (B's PARITY 3.3.4 / 2.1.6 members): `Prompt` shows a comctl32 v6 task dialog owned by the window
  on its own STA thread (upstream window.rs prompt + dialog.rs): title = window title, icon by level, Ok → IDOK, Cancel → IDCANCEL,
  other answers → negative ids; Escape/close answer only when a Cancel button exists; a new Prompt call or WM_DESTROY closes the open
  dialog and cancels its Task (as the Mac sheet and the in-window prompt do). TaskDialogIndirect comes from the process's comctl32 when the exe has a Common-Controls 6
  manifest, else from an activation context built from shell32.dll's comctl32 v6 manifest (resource 124); if neither works
  `Prompt` returns null and the core draws its in-window prompt (`WindowsWindow.PromptSupport` says which). `RestoreBounds`: the
  pre-fullscreen bounds, or the placement's normal rectangle (workspace → screen, frame removed) while maximized/minimized.
  `PlaySystemBell` = MessageBeep(MB_OK). Test `system/prompt …` clicks the dialog's buttons in-process with TDM_CLICK_BUTTON.
- DX13 app surfaces: `WindowsWindow.SurfaceHost` is the renderer when it implements ISurfaceHost (W's WgpuRenderer, also
  INativeSurfaceHost); null on the software-gdi fallback (core reports SurfaceStatus.Unsupported). The wgpu HWND test uploads a CPU
  surface through the window's host and checks the SurfaceSprite's pixels.
- Cursors: all CursorStyle values map to system cursors (CursorId; Crosshair → IDC_CROSS, edge/column/row resizes → SIZEWE/SIZENS,
  diagonals → SIZENWSE/SIZENESW, vertical IBeam → IBEAM, DragLink → HAND; DragCopy and ContextualMenu fall back to the arrow, as upstream).
- Renderer seam: `Renderers.Find("wgpu")` + `Supports(Win32Hwnd)` → agent W's WgpuRenderer on the HWND surface; otherwise the labelled
  CPU fallback (`software-gdi`, RendererInfo.IsSoftware = true, reason in `RendererFallbackReason`). GPX_RENDERER=software forces it.

Gaps (not implemented):
- TSF (Text Services Framework): only IMM32. Microsoft IMEs on Windows 10/11 serve IMM32 apps through the TSF↔IMM bridge, but TSF-only
  features (reconversion, some third-party IMEs) are missing.
- UI Automation: TextPattern is read-only (Select/AddToSelection return UIA_E_NOTSUPPORTED: the input handler contract has no "set
  selection"); bounds of arbitrary ranges are measured only on the UI thread (from UIA worker threads only the selection/caret rectangle
  is known); text attributes: only IsReadOnly (others answer UIA's "not supported" value); no row headers, Scroll or MultipleView patterns, no LiveRegion/notification events. Wiring is automatic: core hands each window's tree to
  `IPlatformWindow.Accessibility` (agent A's contract) on the first frame and `WindowsWindow` builds its provider from it.
- Prompt: the shell32.dll resource-124 activation context is a widely used
  technique, not a documented contract; it is unverified here until the VM run (fallback: null → in-window prompt).
- SVG: Direct2D draws the static SVG 1.1 subset only: no <text>, filters, masks or animation (resvg in upstream draws more); no
  supersampling, so abutting shapes can show faint antialiasing seams where the Mac backend's 4x supersampling hides them. Images: no
  APNG frame handling here (an APNG decodes to whatever single frame WIC's PNG codec returns) and no progressive/streamed decoding.
- Precise touchpad scrolling (upstream uses DirectManipulation), WM_POINTER pen/touch, dragging out of the window (OLE drag source), jump lists (SetDockMenu no-op), notifications, Mica/acrylic backdrop and
  DirectComposition transparency (SetBackgroundAppearance no-op), ShowCharacterPalette.
- Shortcut convention: `Modifiers.Platform` is the Win key. Windows apps bind `ctrl-…`; a keymap that only binds `cmd-…` does not fire
  on Windows. Components.TextInput now picks Windows/Linux bindings off macOS (C, after coord/issues/G-windows-keymap-for-C.md); app
  keymaps still have to bind `ctrl-…` themselves (no `secondary-` modifier yet).

## 6a. App lifecycle, swap-chain preflight, UI-thread apartment (lane W2, 2026-12-06)
Source of the bugs: the a Windows test VM run (scratch 76b58b80, RESULTS-WINDOWS.md, bugs 1, 3, 4, 6). Everything below is **fixed in code and
checked on macOS only (portable tests, build); NOT yet verified on Windows.** The Windows test ids are listed at the end.

**Quit when the last window closes.** `QuitMode.Default` now matches upstream (crates/gpui/src/app.rs, window removal:
`Explicit => false, LastWindowClosed => true, Default => cfg!(not(target_os = "macos"))`): on Windows and Linux the app quits when its
last window closes, on macOS it keeps running. Upstream decides at compile time; Gpx decides at run time from the OS
(`QuitPolicy.KindOf`, src/Gpx/App/AppCore.cs). The headless test platform keeps running under Default, as upstream's test platform
(its `quit()` is a no-op); LastWindowClosed still quits there so tests can observe it. Order as upstream: on_window_closed observers
run first, then the quit check, so an observer that opens a window keeps the app alive. The WM_CLOSE path on Windows: WM_CLOSE →
OnShouldClose → DestroyWindow → WM_DESTROY → Gpx window closed → App.Quit → PostQuitMessage → `Run` returns. Test hosts that share one
App across tests must set `QuitMode.Explicit` (tests/Gpx.Windows.Tests/Shared.cs does; upstream's own platform tests do the same).

**Swap-chain preflight (no more wgpu-native abort).** wgpu-native turns a failing `wgpuSurfaceConfigure` into a Rust panic inside an
`extern "C"` function; it cannot unwind into .NET, so the process aborts (VM: DXGI 0x887A0022 in session 0). Nothing can catch that,
so `WindowsWindow` predicts it before wgpu sees the HWND (`Rendering/SwapChainPreflight.cs`, decision logic in
`RendererSelection.Decide`):
1. `GPX_WINDOWS_FORCE_SURFACE_FAILURE` (`1` = 0x887A0022, or a hex HRESULT) forces a failure, for tests and evidence runs.
2. The process's window station is not visible (OpenSSH, services, session 0) → fail with 0x887A0022, no probe needed.
3. Outside the interactive console session (RDP and other sessions), or when `GPX_WINDOWS_SURFACE_PROBE=1`, a one-time DXGI probe
   creates a hardware D3D11 device and a flip-model swap chain on a hidden 8x8 popup and releases both. Only
   DXGI_ERROR_NOT_CURRENTLY_AVAILABLE counts as a failure; any other result is inconclusive and wgpu is still tried.
   `GPX_WINDOWS_SURFACE_PROBE=0` skips the probe. The interactive console skips it by default (no start-up cost on the normal path).
A failed preflight gives `software-gdi` with `RendererFallbackReason` = "swap-chain preflight failed: … (HRESULT 0x887A0022); wgpu was
not started because a failing wgpuSurfaceConfigure aborts the process". **Later reconfigures (lane WG1).** After creation, every wgpu surface configure and acquire is gated: WindowsWindow hands the renderer
`WindowsPresentGate.Check` (Rendering/PresentGate.cs: window alive, window station visible, Remote Desktop session connect state,
`GPX_WINDOWS_FORCE_PRESENT_BLOCK=1`; one DXGI probe before reopening). While it says no, frames are skipped and the surface is not
configured; when it clears, the renderer reconfigures and presents. A block longer than 3 s (`GPX_WGPU_FALLBACK_AFTER_MS`) or a lost
device switches the window to software-gdi (`RendererSwitches`, `RendererFallbackReason` "wgpu presenting stayed blocked: …").
Remaining risk: a driver that refuses the swap chain with no visible session change (wgpu-native v29 still aborts on any configure
error). Details: docs/WGPU.md section 5a. Verified on macOS only (portable tests + fake surface); Windows run needed (coord/status/WG1.md).

**Switching back to wgpu (lane C2).** After such a fallback the window polls the same present gate every 250 ms on a Win32 timer
(WM_TIMER from the message loop, never inside Draw; Rendering/RendererSwitcher.cs). Once the gate has stayed open for 2 s without a
single closed check (`GPX_WINDOWS_SWITCH_BACK_AFTER_MS`, `off` keeps the old one-way behaviour) it runs the swap-chain preflight and
creates wgpu again, gated as before; `RendererSwitches` counts both directions and `RendererFallbackReason` is cleared. No flapping:
a fallback within 60 s of a switch-back, or a failed creation, doubles the required open time (2, 4, 8 s, capped at 60 s); after three
failures in a row, or 10 switch-backs in the window's life, the window stays on software-gdi and logs why. Stderr lines:
"[gpx-windows] renderer switched back to wgpu: the present gate stayed open for … ms". Portable tests `portable/switch-back/*` drive
the real switcher and the real gate with fake facts and clock; `wgpu/switch-back/*` need a Windows desktop (coord/status/C2.md).

**UI thread apartment (OLE drag and drop).** Upstream calls OleInitialize on the thread that creates the platform and fails if it
cannot; a Rust thread has no COM apartment yet, so that works there. A .NET `Main` is MTA unless it carries `[STAThread]`, so
OleInitialize returns RPC_E_CHANGED_MODE (0x80010106) and Gpx falls back to WM_DROPFILES (drop only, no hover). Gpx keeps upstream's
model (the platform runs on the caller's thread) instead of moving the UI to a hidden STA thread, because a second thread would change
which thread owns the App and every UI callback. What apps must do:
- Console or Native AOT apps: put `[STAThread]` on `Main` (top-level statements cannot carry it: write an explicit `static int Main`).
  Native AOT applies the attribute too (the ILCompiler knows `STAThreadAttribute`; on Windows this is still to be confirmed by test
  `sta/the test host's Main is [STAThread]…` in the AOT run).
- Hosts that create the UI thread themselves: `thread.SetApartmentState(ApartmentState.STA)` before `Start()`, then create the platform
  on that thread.
- When it is wrong, `WindowsPlatform.DragDropMode` reads "wm-dropfiles (OleInitialize 0x80010106: the UI thread is not STA; mark Main
  [STAThread] …)", `OleInitializeResult` has the HRESULT, and one "[gpx-windows] warning: …" line goes to stderr.
- Gpx.Windows.Tests now has `[STAThread]` on Main, so the OLE IDropTarget test runs instead of skipping. Note for UI Automation: the
  providers are registered as ServerSideProvider without UseComThreading, so UIA calls them on its own threads either way; the a11y
  tests must still be re-run on the STA host (coord/issues/W2-W1-sta-ui-thread.md).

**Menu shortcut text.** Native menu items show the accelerator in Windows words (`Input/WindowsKeyDisplay.cs`: "cmd-shift-p" →
"Win+Shift+P", "ctrl-k ctrl-s" → "Ctrl+K, Ctrl+S"; the platform modifier is the Windows key, as upstream's `win-`/⊞). The ⌘ labels seen
on the VM come from Gpx.Kit `KeyDisplay.Format` and hard-coded Workbench strings, not from this backend
(coord/issues/W2-root-shortcut-labels.md).

**Anchored popups.** `WindowsPlatform.OpenWindow` throws `PopupNotSupportedException` for `WindowKind.AnchoredPopup`, as upstream
gpui_windows window.rs does; callers fall back to an in-window `Ui.Anchored` overlay.

Windows test ids for the next authorized Windows run (JIT and Native AOT; interactive console session and the OpenSSH session):
`lifecycle/quit/…` (3), `lifecycle/popup/…`, `sta/…` (2), `wgpu/fallback/…` (2), `wgpu/preflight/…`,
`window/dragdrop/OLE IDropTarget…` (must run, not skip), `portable/renderer/…`, `portable/keys/…`, `portable/ole/…`, and the whole
suite with the default renderer over OpenSSH (session 0), which must finish without a wgpu panic. Expected results are in
coord/status/W2.md ("Windows run needed").

## 6b. Fixes from the first a Windows test VM run (lane W3, 2026-12-06)
Source: the a Windows test VM run (coord/issues/WV1-root-windows-run-findings.md, WV1-W1-aot-uia-out-reset-crash.md,
WV1-W2-WG1-tests-under-forced-software.md). **Fixed in code and checked on macOS only (portable tests, win-x64 build with the AOT/trim
analyzers). NOT yet verified on Windows**; the test ids for the next host run are in coord/status/W3.md.

**COM out-parameters under Native AOT (P1).** The AOT run died with 0xC0000409 in `a11y/regression`. Two things are involved, and they are
separate:
- *Bad test use of the interface.* The regression test deliberately calls an `IRawElementProviderSimple` slot on a Fragment pointer, so
  `GetRuntimeId` gets the pattern id 10007 as its out-pointer. A real UIA client calls by IID and never does that; the test exists only to
  prove the boundary holds. Its expectation stays: `E_FAIL`, exactly one recorded fault, process alive.
- *Native callback robustness.* The first write through 10007 faults (a null-page access becomes a `NullReferenceException`). The guard
  caught it, then wrote through the same pointer again to "reset" it. Under JIT that second fault is just another exception; under
  Native AOT a hardware fault inside a catch funclet is fatal (fail-fast, 0xC0000409). Rule now, in every hand-built vtable
  (`UiaCom`, `UiaTextRange`, `DropTarget`, `TextRendererShim`): **a pointer is never written from a catch handler; after a fault it is
  written again only if an earlier write through it succeeded.** Each guard sets the out-parameter to empty first, remembers that the
  write succeeded, and resets after the catch only in that case. The `IDropTarget` methods (`DragEnter/Over/Leave/Drop`, QI, AddRef,
  Release) and the task-dialog and monitor-enumeration callbacks now have guards too (`DropTarget.Guard`, `WindowsWindow.Prompt`
  `CallbackCore`, `WindowsPlatform.CollectMonitor`). Portable tests drive every out entry point with an invalid non-null pointer
  (`a11y/boundary/an invalid non-null out-pointer faults on its first write…`, `a11y/boundary/IDropTarget guard…`). A wild pointer
  outside the null page is still a crash, as in any native COM server.

**UIA elements only for nodes that change (console-session lifecycle failure).** `a11y/lifecycle/a node removed by a re-render…` failed
5/5 in the console session and passed in session 0. In the console session other UIA clients on the interactive desktop are
listening, so `ApplyTree` raised property-change events and in doing so created and registered an element for every surviving node, even
unchanged ones. The test counted live elements before and after and saw the extra ones. Not a leak (they are freed on removal), but
needless COM objects per frame. Now an element is created only for a node whose event-relevant properties changed
(`WindowsAccessibility.RaisesPropertyChange`), and the test asserts precisely: the removed node's element was registered before and is not
after, and no registered element lies outside the tree (`IsRegistered`, `RegisteredOutsideTree`).

**Tests under a forced CPU renderer.** With `GPX_RENDERER=software` the override wins before the swap-chain preflight, so the wgpu tests
measured the wrong thing. `wgpu/HWND surface`, `wgpu/gate/*` (3) and `wgpu/switch-back/*` (3) now skip with "GPX_RENDERER=… forces a
non-wgpu renderer" (`Shared.NonWgpuRendererForced`); `wgpu/fallback: a forced preflight failure…` clears the override for the length of
the test (`Shared.WithoutRendererOverride`) because it tests the preflight, not the override.

**Default window size follows the work area (as upstream).** Upstream `gpui` gives a window without bounds 1536x1095 clipped to the
display (`default_bounds`), `Bounds::centered` clips to the visible bounds, and explicit bounds are never clamped. Gpx's default is
1024x700 client; it now shrinks so client + frame (`AdjustWindowRectExForDpi`) fit the work area of the target monitor
(`WindowsWindow.DefaultClientSize` / `FitDefault`). On a Windows test VM (640x432 work area) the old default made centering margins negative.
Explicit `Bounds` stay as asked, even when the frame overhangs (test `system/window larger than the work area…`). Like upstream,
Gpx leaves `ptMaxTrackSize` in WM_GETMINMAXINFO at the system default (SM_CXMAXTRACK/SM_CYMAXTRACK, a few px larger than the virtual
screen), so Windows caps the frame there: on a display without a taskbar (the session-0 1024x768 virtual display) a frame taller than
that cap loses a few px of client height (WV2: 758 asked, 749 got). The test expects exactly that cap (lane B1).

**Fullscreen and the menu bar.** `system/fullscreen` failed only in a full JIT run: the `window/menus/*` tests left an HMENU on the shared
platform, and a window with a menu bar has a client area 20 px shorter than the monitor. Two fixes: fullscreen now detaches the menu bar
and restores it on exit (upstream gpui_windows has no native menu bar, so there is nothing to compare), `SetMenus([])` removes the bar
from every window, and the menu tests clear their menus in `finally`. Test `system/fullscreen with a menu bar…`.

**Power mode (as upstream `gpui_windows` platform.rs).** `IPlatform.PowerMode` reads `GetSystemPowerStatus`'s `SystemStatusFlag`
(1 = Battery Saver on → `LowPower`, else `HighPower`) at start-up. The first `OnPowerModeChange` registers for
`GUID_POWER_SAVING_STATUS`. Upstream uses `RegisterPowerSettingNotification` on its window; Gpx's dispatcher window is message-only,
which does not receive `WM_POWERBROADCAST`, so Gpx uses `PowerSettingRegisterNotification` with `DEVICE_NOTIFY_CALLBACK`. The callback
(any thread, guarded) parses the 4-byte payload and posts to the UI thread; callbacks run only when the value changed. Registration is
undone at shutdown. No thermal state: upstream reports `Nominal` on Windows and so does Gpx. Tests `system/power (portable)…` (payload
parsing) and `system/power: Battery Saver…` (registration + a simulated notification from another thread; does not toggle the real
Battery Saver).

**examples/WorkbenchWin.** The Windows launcher of the Workbench sample (WindowsPlatform + wgpu with the software fallback,
`[STAThread]` Main). It compiles the shared sources of examples/Workbench; the shared guard `GPX_WORKBENCH_NOT_MACOS` leaves out the Metal
arm (also used by examples/WorkbenchLinux). Self-test: `Workbench.exe --self-test` or `GPX_SELFTEST=1` (run.cmd sets up a private
pasteboard and temp folder), writes workbench-diag.json next to the exe and exits 0 only when every non-informational check passed.
The resize check targets min(1000, 80 % of the work area) x min(700, 70 %) instead of a fixed size. On small work areas (a Windows test VM
640x480: client 512x302) the sidebar and the 230 px surface controls leave the Live surface no width, so it never laid out ("Pending");
the surface step now hides the sidebar and, if the surface is still under 64 px, maximizes the window, then undoes both. Check
`surface laid out at a non-zero size` (not informational) plus facts `surface_size_on_tab`, `surface_layout`, `surface_size` (lane B1). Its UIA summary uses its own small
UIA client interop, so the product needs no InternalsVisibleTo.

## 6c. open_with_system, display changes, clipboard images, dispatcher X2 (lane W4, 2026-12-06)

Mac-side verification only; every Win32 test below still needs a Windows host run (a Windows test VM was off-limits to this lane).

**open_with_system (upstream platform.rs `open_with_system` → `open_target`).** `IPlatform.OpenWithSystem(path)` (explicit member, no
new public API) does nothing for an empty path, else runs `ShellExecuteW(0, "open", path, null, null, SW_SHOWDEFAULT)` on a short-lived
background thread, as upstream does on its background executor. Difference: the thread is STA, because ShellExecute may load shell
extensions and Microsoft documents that it needs an initialized single-threaded apartment. A return value <= 32 is reported on stderr
and in `LastShellError` (set on the UI thread), never thrown (upstream logs it). The call goes through an internal launcher seam
(`WindowsPlatform.ShellLauncher`, default `ShellOpen.Execute`); tests replace it with a recorder and assert the exact arguments, thread
and apartment. **No test calls the real ShellExecuteW**: on a shared machine it would open an app, and even a missing file can bring up
"How do you want to open this file?". What is proven: the request, threading and error path (portable + Windows); not proven: that the
shell then opens the right application.

**Display changes (upstream platform.rs: a hidden top-level window, because only top-level windows get `WM_DISPLAYCHANGE`).** Gpx's
dispatcher window is message-only, so lane W4 added a second, hidden top-level window (`WS_EX_TOOLWINDOW`, style 0, never shown, no
taskbar button) of the same class, created with the platform on the UI thread. `WM_DISPLAYCHANGE` on it posts to the dispatcher queue and
the `OnDisplaysChanged` callbacks run afterwards on the UI thread (upstream posts `WM_GPUI_DISPLAYS_CHANGED` to itself for the same
reason). The core re-reads `Displays`, diffs by id (bounds, refresh rate) and raises `App.ObserveDisplays`. Work-area-only changes
(`WM_SETTINGCHANGE`/`SPI_SETWORKAREA`) are not reported, as upstream; the core diff ignores `VisibleBounds` anyway. Gpx windows also get
the broadcast but ignore it (upstream's per-window `display_changed` has no Gpx counterpart yet). Tests never change a display setting:
they send `WM_DISPLAYCHANGE` to the broadcast window (also from another thread, as the system does) and rewrite the `Displays` list
in-process (`DisplaysForTest`), so the path Win32 message → platform callback → App diff → observer runs for real. Not proven on a
host yet: that Windows delivers the real broadcast to this window when a monitor changes (the test checks the preconditions:
top-level, owned by the UI thread, listed by `EnumThreadWindows`, not message-only).

**Clipboard (G11; upstream clipboard.rs).** `IPlatform.ReadFromClipboard`/`WriteToClipboard` (explicit members) now carry typed items.
Write: `EmptyClipboard`, then in item order the strings once as `ClipboardItem.CombinedString` (CF_UNICODETEXT with CRLF, NUL → space; with
metadata also "Gpx internal text hash" + "Gpx internal metadata") and each image in its registered format ("PNG", "GIF", "JFIF",
"image/svg+xml") plus a PNG copy for every format except PNG and SVG (WIC decodes, `ClipboardCodec.EncodePng` encodes; upstream uses the
image crate). File paths are not written (as upstream). Read: formats in placement order; the first text (CRLF → LF; metadata only when
the stored hash matches the text), the first image (registered formats, or CF_DIB returned as a BMP file), the first CF_HDROP as paths.
Differences from upstream: Gpx's own format names and FNV-1a hash (so GPUI and Gpx metadata never mix); several strings are combined
(the Gpx contract on every platform; upstream writes each, the last one wins); BI_BITFIELDS masks count toward the BMP pixel offset only
for a 40-byte header. With `GPX_PASTEBOARD_NAME` the item is kept in-process (`ClipboardCodec.PrivateRoundTrip`: strings combined and
normalized, first image, no paths; no PNG conversion).
How it is tested without touching anyone's clipboard: a clipboard belongs to a **window station**, so the test
`clipboard/isolated window station…` starts a child process that creates its own window station (`GpxClipboardTest-<pid>`,
`CWF_CREATE_ONLY`) and desktop, switches to them, checks the station name, and only then writes the real Win32 clipboard: PNG
(byte-identical), BMP (PNG copy only, same pixels), GIF (own format + PNG copy), SVG (own format only), text + metadata + image (CRLF wire
text, metadata kept), stale metadata after another writer replaced the text, CF_DIB → BMP, CF_HDROP → paths, paths-only and empty items.
The parent asserts its own window station's clipboard sequence number did not change. A failed isolation step exits before any
clipboard call. Not covered: interop with other apps' own image formats (e.g. browsers' "HTML Format") and CF_DIBV5 written by others
(read as CF_DIB, which Windows synthesizes).

**Dispatcher X2 (G8; upstream dispatcher.rs).** `WindowsDispatcher`: one `WM_GPX_DISPATCH` per batch (upstream's `wake_posted`), each
drain runs only what was queued before it and re-posts for the rest. `DispatchAfter` now re-arms a .NET timer that fires before its
Stopwatch due time (Windows .NET timers follow the ~15.6 ms system tick and can run up to one tick early); upstream's kernel thread-pool
timers never fire early. Background work is the core `BackgroundExecutor` on the .NET thread pool; upstream uses the Win32 thread pool
with priorities (not ported). Tests: `portable/dispatcher/*` (queue order, one wake per batch, drain turns, exception isolation,
DispatchAfter on the real clock; run on the Mac) and `dispatcher/X2: …` (5, Windows only: concurrent background threads, await
marshalling back to the UI thread, release cancels, timers, one posted wake message per batch), the Windows counterpart of the Mac
Render `dispatcher` group.

## 7. Windows parity plan — acceptance cases
Each case lists the lane that can prove it. "PARKED" = blocked on a decision or access Jens must give; no parity is claimed for it.

| # | Case | Acceptance check | Lane | Status |
|---|---|---|---|---|
| W1 | Per-monitor DPI change | WM_DPICHANGED → ScaleFactor = dpi/96, window takes the suggested rect, OnResize(new logical size, scale) fires, a click at device px (x,y) arrives at logical (x/s, y/s) | vm-ssh-synthetic (test `window/dpi/…`); real monitor move: vm-interactive-console | written; VM run PARKED (host key) |
| W2 | Resize + hit correctness | Resize(logical) → ContentSize matches ±1 px, synchronous frame, captured frame = new device size, a click routes to the Div under the cursor at 1x, after resize and after WM_DPICHANGED | vm-ssh-synthetic (`window/resize/…`, `app/hit/…` — real Gpx App + Div hitboxes on WindowsPlatform) | written; VM run PARKED |
| W3 | Tab focus traversal | Tab/Shift-Tab via WM_KEYDOWN moves focus between two Components.TextInput tab stops; WM_CHAR text lands in the focused one; the tab's WM_CHAR is not inserted | vm-ssh-synthetic (`app/focus/…`) | written; VM run PARKED |
| W4 | Keyboard shortcuts | an app `ctrl-k` binding fires from inside a focused TextInput without inserting text; TextInput's Windows keymap (ctrl-a/c/v/z, ctrl-backspace) works through WM_KEYDOWN with the private clipboard; handled keystrokes suppress WM_CHAR | vm-ssh-synthetic (`app/shortcuts/…`, `window/keys/…`); Alt+F4/system menu with real keys: vm-interactive-console | written; VM run PARKED |
| W5 | DirectWrite text | Segoe UI resolution, weights/italic, CJK fallback, emoji color glyph, RTL order, combining marks, A8 raster with sub-pixel variants; typed text in a TextInput adds glyph ink to the captured frame | vm-ssh-offscreen (`text/*`, `app/text/…`) | written; VM run PARKED |
| W6 | IME composition + commit while editing | WM_IME_COMPOSITION(GCS_COMPSTR) → marked text with cursor, keys go to the IME while composing, GCS_RESULTSTR commits once (no duplicate WM_CHAR), candidate window under the caret | synthetic bridge tests: vm-ssh-synthetic (`window/ime/…` with a test document, `app/ime/…` inside a real TextInput); real IME (Japanese/Chinese): vm-interactive-console | bridge test written; real IME PARKED (needs interactive console + an IME installed — installing one is not allowed) |
| W7 | UI Automation / Narrator | Custom controls (button, check box, TextInput) exposed as UIA elements with name/role/state/value, Invoke/Toggle/Value patterns working, focus events; Narrator reads them | provider vtables + the real UIA client (CUIAutomation from an MTA thread: ElementFromHandle → FindAll → Invoke/Toggle) in-process: vm-ssh-synthetic (`a11y/*`); Narrator speech: vm-interactive-console | provider + tests written (ABI-checked, not yet run on Windows); Narrator PARKED (interactive console) |
| W8 | wgpu DX12 rendering | Offscreen pixel checks + on-screen swap chain; report the adapter wgpu gets (Intel VF hardware vs WARP) from RendererInfo | offscreen + hidden HWND swap chain: vm-ssh-offscreen (`wgpu/*`: backend must be Dx12, adapter/device type/software printed, quad pixels, HWND surface draw + readback); visible on-screen present: vm-interactive-console | written against W's binding (offscreen pixel test passes on macOS/Metal); VM PARKED |
| W9 | Native AOT exe | win-x64 PublishAot with 0 IL warnings, runs on the VM | VM with SDK + MSVC | PARKED (cross-OS unsupported; installs forbidden) |

## 8. Commands
```
GPX_AGENT=G scripts/windows/abi-check.sh          # interop vs Windows.Win32.winmd → results/windows/abi-check.json
GPX_AGENT=G scripts/locked.sh .tools/dotnet-sdk-11.0.100/dotnet build tests/Gpx.Windows.Tests
GPX_AGENT=G scripts/locked.sh artifacts/bin/Gpx.Windows.Tests/debug/Gpx.Windows.Tests   # (source scripts/env.sh first)
GPX_AGENT=G scripts/windows/publish-tests.sh      # win-x64 self-contained JIT → artifacts/windows/tests-win-x64/
# on the VM (when unparked), once per renderer:
#   Gpx.Windows.Tests.exe --env-json env.json --results tests-wgpu.json
#   set GPX_RENDERER=software && Gpx.Windows.Tests.exe --results tests-software.json
#   (wgpu window tests skip under GPX_RENDERER=software and say why; section 6b)
# WorkbenchWin (lane W3): dotnet build examples/WorkbenchWin/WorkbenchWin.csproj -c Release -r win-x64 (Mac: compile + analyzers);
#   on Windows: dotnet publish … -r win-x64 (Native AOT), then run.cmd or Workbench.exe --self-test
```
