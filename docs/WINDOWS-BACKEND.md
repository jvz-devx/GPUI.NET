# Windows backend (Gpx.Platform.Windows): design and status

Unofficial C# port of GPUI's Windows platform behavior; not affiliated with Zed Industries. Upstream reference: `zed-industries/zed`
@ 7c643f4538453dab53a963456a0eed06f12fc8c2, crates `gpui_windows` and `gpui_d3d11`. Upstream source was read for behavior only; the
code here is original, and files cite the upstream file whose *behavior* they mirror. [Platforms](PLATFORMS.md#windows) lists what
has been tested on a Windows desktop and what remains open.

## 1. Direction
- Auto uses the built-in [Direct3D 11](#direct3d-11) renderer on a hardware device, and wgpu (DX12) through the HWND surface when
  there is none. Either can be requested explicitly.
- Custom-rendered UI, not a wrapper around OS widgets, with real OS behavior: per-monitor DPI, Win32 keyboard/IME, clipboard, menus,
  cursors and UI Automation (section 7). Linux uses the same wgpu binding through `PlatformSurface` and the same module structure
  (Platform / Window / Dispatcher / TextSystem / input mapping).

## 2. Architecture

```
App code (Entities, IRender views, actions)           — unchanged across platforms
Gpx core: Window frame loop, layout, Scene, dispatch, focus, keymap
──── IPlatform / IPlatformWindow / IPlatformTextSystem / IRenderer seam ────
Gpx.Platform.Windows
  WindowsPlatform     UI thread: GetMessage/TranslateMessage/DispatchMessage; message-only window for cross-thread wakeups;
                      hidden top-level broadcast window (WM_DISPLAYCHANGE); VsyncThread (DwmFlush-paced, runs only while a
                      frame is requested); menus (HMENU per window); clipboard (typed: text + metadata, images, file paths; or
                      in-process when GPX_PASTEBOARD_NAME is set); cursors (LoadCursor/SetCursor)
  WindowsDispatcher   ConcurrentQueue + PostMessage(WM_APP+1); DispatchAfter via timers
  WindowsWindow       HWND (WS_OVERLAPPEDWINDOW / WS_POPUP), per-monitor-v2 DPI (WM_DPICHANGED → suggested rect, scale = dpi/96),
                      mouse/wheel/keys/IMM32 IME → PlatformInput, Surface = (Win32Hwnd, hwnd, hinstance), IRenderer selection
  DirectWriteTextSystem  IDWriteFactory/Factory2: fonts, metrics, IDWriteTextLayout shaping + fallback + bidi via a hand-built
                      IDWriteTextRenderer, IDWriteGlyphRunAnalysis grayscale raster with 4 sub-pixel variants, color glyph
                      layers (TranslateColorGlyphRun) composited to premultiplied BGRA for emoji
  Rendering/D3D11     Built-in Direct3D 11 renderer, embedded Shader Model 5 bytecode and a flip-model swap chain
  Rendering/SoftwareGdiRenderer  labelled CPU fallback: SoftwareRaster + GDI StretchDIBits
Gpx.Renderer.Wgpu      wgpu-native: DX12 swap chain on the HWND, atlas textures, instanced WGSL pipelines
```

Renderer selection per window (`WindowsWindow.CreateRenderer` → `Rendering/RendererSelection.cs`): `GPX_RENDERER` env, else
`WindowOptions.Renderer`. `auto` runs the **swap-chain preflight** (section 6a) once, then creates the Direct3D 11 renderer; if
that fails (no hardware FL11_0 device, for example only the Microsoft Basic Render Driver), it uses `Renderers.Find("wgpu")` with
`Supports(Win32Hwnd)` → `CreateForSurface`, as `wgpu` does (`wgpu` runs the same preflight). `d3d11` uses only Direct3D 11. If
the preflight fails, no factory is registered or every GPU renderer fails to start, the window uses `software-gdi`
(`RendererInfo.IsSoftware` true) and records why in `IPlatformWindow.FallbackReason` (public:
`WindowsWindowSimulation.GetRendererFallbackReason(window)`); for `auto` the reason names the Direct3D 11 failure and the wgpu
one. `GPX_RENDERER=software` selects it without a fallback.

Where work runs: layout, Scene building and input dispatch on the CPU (UI thread, same on all platforms); text shaping, bidi and glyph
rasterization on the CPU (DirectWrite; A8 / BGRA emoji uploaded once into the atlas). Scene drawing runs on the **GPU** with a hardware
DX12, Vulkan or D3D11 adapter and on the **CPU** with WARP ("Microsoft Basic Render Driver") or `software-gdi`; `RendererInfo` reports Backend, Adapter,
DeviceType and IsSoftware. wgpu presents through a DXGI flip-model swap chain, `software-gdi` blits into the redirection surface; DWM
composites both.

### Direct3D 11

Auto uses it when a hardware D3D11 device at feature level 11_0 exists. `WindowOptions.Renderer =
RendererPreference.Direct3D11` or `GPX_RENDERER=d3d11` requests it alone; `RendererPreference.Wgpu` or `GPX_RENDERER=wgpu`
keeps wgpu. This is not a `GPX_WGPU_BACKEND` setting, and it does not load wgpu-native. Check `Window.RendererInfo` for
`d3d11`, `Dx11` and `IsSoftware=false`. If the desktop preflight or device setup fails, `d3d11` uses GDI and reports the
reason, and `auto` tries wgpu first. A switch after device loss retries the same choice (for `auto`: Direct3D 11, then wgpu).

Its shaders are compiled ahead of time, so the first frame does not compile pipelines. On the R16 Windows VM (Intel UHD
virtual function, same build, 5 runs) it reached the first frame in 217 ms against 480 ms for wgpu on DX12, with 8.6% against
11.1% CPU at idle with the animation and 103 MB against 126 MB working set (`bench/compare/REPORT.md`, Windows).

All hardware Direct3D 11 windows in a process share one ref-counted `D3D11Context` (device, immediate context, DirectComposition
device, compiled shader/state pipelines and glyph/image atlas). Device loss detaches the shared context and notifies every open
window so all windows fall back to `software-gdi` and recover together onto a fresh shared device once the present gate stays open.

Direct3D 11 implements `INativeSurfaceHost` via `Gpx.Platform.Windows.D3D11SurfaceTarget` (`Backend = "d3d11"`,
`DXGI_FORMAT_R8G8B8A8_UNORM`, premultiplied alpha). GPU producers render into `RenderTargetView` on `Context` (UI thread) and
call `Present(generation)` (or `SurfaceSource.PresentNative`); the renderer restores its immediate-context state before sampling
the texture in subsequent frames. Workbench's "Render on the GPU" chart renders with HLSL (`D3D11ShaderRenderer`) under the
Direct3D 11 default without loading wgpu-native.

Direct3D 11 presents through a DirectComposition visual (`CreateSwapChainForComposition`) so live resizes clip instead of
stretching. Startup allocates the exact client size; on resize the swap chain and target grow in 256 × 192 pixel steps and shrink
when more than two steps of spare room remain, with margins cleared to the scene clear color. When DirectComposition is
unavailable, or `GPX_D3D11_PRESENTATION=hwnd` is set, it falls back to an exact-size HWND flip-model swap chain.

Partial redraw (`D3D11DamageTracker`, default on, `GPX_D3D11_PARTIAL=0` turns it off) diffs each primitive list against the
previous frame (with early full-damage bailout past 60% viewport area), skips `AtlasFrame.Update` and glyph uploads when
`Scene.GlyphVersion` is unchanged, reuses batch metadata and spatial `Scene.DamageBatches` on animation frames, uploads only
changed byte ranges, clears only the damage rectangle on the retained target with `ID3D11DeviceContext1.ClearView`, skips
non-overlapping batches, and copies only the previous and current dirty rectangles into the `FLIP_SEQUENTIAL` swap chain before
presenting with `IDXGISwapChain1.Present1` dirty rects.

The renderer batches the same scene as wgpu, including glyph and image atlases, RGBA surface uploads, native GPU
surface targets, and four-sample path coverage. Capture reads back the last offscreen render target, not the desktop.
The trace measures CPU encoding separately from the copy and DXGI Present call. It does not measure GPU execution or
physical scan-out.

To run the hardware tests from the project root:

```powershell
$env:GPX_TEST_D3D11 = '1'
.\gx.cmd test --suite Gpx.Windows.Tests --filter 'd3d11/'
```

Run in an interactive session for the window test. The offscreen tests also work over SSH. The environment
flag requires hardware. Without it, if DXGI lists only software adapters, the tests check that the window
falls back to GDI and run the same pixel and swap-chain checks on an explicitly created WARP device.
This does not enable WARP for application windows. The same flag with
`packaging/verify-consumer.cs --window on` adds a hardware D3D11 window to the JIT and Native AOT checks.
The installed app checks the selected renderer, reads pixels back and drives three Kit controls.

The checked-in `Rendering/D3D11/gpx.dxbc` is generated from `src/Gpx.Renderer.Wgpu/Shaders/gpx.wgsl`.
After changing WGSL, run `bash scripts/windows/d3d11-shaders.sh <empty-directory>` with Naga CLI 30.0.1,
spirv-val and SPIRV-Cross 1.4.363.0. On Windows run
`scripts/windows/d3d11-compile.ps1 -InputDir <that-directory> -OutputFile src/Gpx.Platform.Windows/Rendering/D3D11/gpx.dxbc`.
The ABI suite checks the source hash. The 18 shader blobs follow it in vertex/pixel pairs, ordered by
`PrimitiveKind` with the path coverage pass last. There is no shader compiler dependency at runtime.

## 3. AOT-safe interop
- `[assembly: DisableRuntimeMarshalling]`, `LibraryImport` for flat Win32 APIs, and **raw vtable calls through unmanaged function
  pointers** for COM. No built-in COM marshalling, RCWs or `ComWrappers`: Gpx only *consumes* Microsoft COM objects, and its callback
  interfaces (e.g. `IDWriteTextRenderer`) are vtables of `[UnmanagedCallersOnly]` methods in native memory. Hand-written slots were
  chosen over `[GeneratedComInterface]` (also AOT-safe) because they can be checked mechanically and generate no code.
- **ABI check** (`scripts/windows/abi-check.sh`): compares every vtable slot constant (Interop/Vtbl.cs), every `V(p)[Vt.I.M]` call
  signature (parameter count + return kind), every IID and every interop struct size (x64 rules) with `Windows.Win32.winmd` from the
  `Microsoft.Windows.SDK.Win32Metadata` NuGet package (71.0.45-preview). This catches slot and struct mistakes without Windows.
- Windows-only code is `[SupportedOSPlatform("windows")]`; the library compiles on macOS/Linux and `new WindowsPlatform()` throws
  `PlatformNotSupportedException` there.

## 4. Upstream behavior mirrored (file → file)
| gpui_windows | Gpx.Platform.Windows | Behavior |
|---|---|---|
| platform.rs, vsync.rs | WindowsPlatform.cs (VsyncThread) | per-monitor-v2 DPI awareness, UI-thread loop, quit/menus/clipboard/cursor; compositor-paced frames, no idle wakeups |
| dispatcher.rs | WindowsDispatcher.cs | queue + one posted wake message per batch; DispatchAfter never early (§6c) |
| window.rs | WindowsWindow.cs | HWND creation, DPI-scaled sizing, WM_DPICHANGED suggested rect, close veto |
| events.rs, keyboard.rs | WindowsWindow.Input.cs, Input/Win32InputMapping.cs | wheel lines × SPI_GETWHEELSCROLLLINES, hwheel inverted, keydown → WM_CHAR order, IME; VK → key names, OEM keys via the layout's unshifted char |
| direct_write.rs | Text/DirectWriteTextSystem.cs | Segoe UI as system font, fallback, grayscale raster with sub-pixel variants, color glyph layers |
| clipboard.rs | WindowsPlatform.Clipboard.cs, ClipboardCodec.cs | CF_UNICODETEXT (CRLF) + metadata, PNG/GIF/JFIF/SVG + PNG copy, CF_DIB as BMP, CF_HDROP as paths (§6c) |
| platform.rs (open_with_system, on_displays_changed) | ShellOpen.cs, WindowsPlatform.Displays.cs | ShellExecuteW "open" off the UI thread; display-change reports (§6c) |
| util.rs (cursor style → IDC_*) | WindowsPlatform.cs (CursorId) | every CursorStyle; Open/ClosedHand keep hand/size-all (upstream: arrow) |
| (gpui: image crate + resvg) | Imaging/WicImageDecoder.cs, Imaging/D2DSvgRasterizer.cs | native codecs instead, as the Mac backend uses ImageIO/NSImage (§6) |
| display.rs, platform.rs (open_url, reveal_path, keyboard_layout, appearance), events.rs (WM_SETTINGCHANGE, WM_INPUTLANGCHANGE), window.rs (toggle_fullscreen, dark title bar) | WindowsPlatform.System.cs, WindowsWindow.System.cs | displays, appearance, keyboard layout, shell, screen position, fullscreen |

## 5. Test environments
The interactive console and session 0 exercise different Win32 behavior, so every result names its environment.

| Environment | How | Can show | Cannot show |
|---|---|---|---|
| **mac-portable** | `./gx test` on macOS | input mapping logic, compile/AOT-analyzer cleanliness, ABI check | anything Windows actually does |
| **vm-ssh-offscreen/synthetic** | test executable in session 0 | DirectWrite on real fonts; HWND + message translation via in-process `SendMessage`; dispatcher/vsync; CPU fallback readback; wgpu offscreen render + adapter report | real keyboard/mouse/IME, anything a user sees, DWM output (the SSH window station is not visible) |
| **vm-interactive-console** | GUI launched in the interactive console | on-screen wgpu swap chain, real display DPI, focus/activation, real IME candidate UI, Narrator | physical input, CJK candidate UI and spoken output need separate observations |

### Native AOT on Windows
- Not possible from macOS: `dotnet publish -r win-x64 -p:PublishAot=true` fails with `error : Cross-OS native compilation is not
  supported.`. It needs a Windows host with the .NET SDK, the MSVC linker and the Windows SDK libraries.
- Without that toolchain, `scripts/windows/publish-tests.sh` makes a self-contained **JIT** win-x64 build on the Mac. Its results carry
  `"mode": "jit"` (from `RuntimeFeature.IsDynamicCodeSupported`) and are never presented as Native AOT.

### Portable suites that reference Gpx.Platform.Mac
Gpx.Style.Tests, Gpx.DevTools.Tests, Gpx.Testing.Tests, Gpx.Testing.Validation and Gpx.Wgpu.Tests reference Gpx.Platform.Mac (directly
or through Gpx.Testing.Mac). Handing `native/build.sh` to cmd.exe hung the Windows Native AOT publish, so:
- `native/build.sh` runs only on a macOS host for a macOS target (property `GpxMacNative`, default true only there). A win-/linux- RID
  build on the Mac passes `GpxMacNative=false` to every project reference (src/Gpx.Platform.Mac/build/Gpx.Platform.Mac.targets). Each
  skip prints `Gpx.Platform.Mac: native/build.sh skipped (GpxMacNative=false; …)`. The managed Gpx.Platform.Mac.dll still compiles,
  its P/Invokes bind lazily and the Mac-only tests skip off macOS.
- libgpx_native (static library + frameworks for Native AOT, dylib for JIT) is linked/copied only when the app targets macOS.
- The five suites default to the host RID off macOS (win-x64, linux-x64, …) instead of osx-arm64; `-r` still overrides.
- Targeting macOS from Windows/Linux fails at once unless a prebuilt artifacts/native/libgpx_native.{a,dylib} is present.

Publish their Native AOT builds on the target OS, e.g. on Windows (Linux: `-r linux-x64`; same for the other four suites):
`dotnet publish tests\Gpx.Style.Tests\Gpx.Style.Tests.csproj -c Release -r win-x64 --self-contained true -p:PublishAot=true -o <out>`.
On the Mac, `dotnet build … -c Release -r win-x64` (or linux-x64) compiles them with the trim/AOT analyzers, without `native/build.sh`.

## 6. Implementation notes
- Window: Win32 lifecycle, per-monitor-v2 DPI, logical/device conversion, min size, resize, close veto, idempotent Dispose.
- Input: mouse (move/leave/down/up incl. X buttons, click counting, capture), wheel/hwheel (lines), keys (named/letters/digits/F-keys/
  OEM via layout, modifiers-changed events, repeat flag, Win key = `Platform` modifier), WM_CHAR text (surrogate pairs, control chars
  dropped, suppressed when the keystroke was handled), IMM32 composition → marked text, commit, candidate window placement.
- Menus: HMENU with accelerator text; key equivalents are dispatched by the core keymap, not the menu. WM_INITMENUPOPUP greys out items
  whose action `OnValidateMenuAction` reports unhandled (`window/menus/validation…`).
- DirectWrite implements every IPlatformTextSystem member. AddFonts: IDWriteFactory5 in-memory loader → IDWriteFontSetBuilder1 →
  IDWriteFactory3 collection, searched before system families. `FontFeatures` → IDWriteTypography per run; `FontFallbacks` →
  IDWriteFontFallbackBuilder per base family ahead of the system fallback. Fonts with features/fallbacks get their own FontId (tests
  `text/fonts/AddFonts…`, `features…`, `fallbacks…`; AddFonts not yet confirmed on a Windows host).
- Synthetic input: `Gpx.Platform.Windows.Testing.WindowsWindowSimulation`, SendMessage-based extensions on `Gpx.Window` (no OS
  permissions): SimulateClick, SimulateVirtualKey (modifiers for that key only), SimulateText, SimulateImeComposition/Commit (our bridge,
  not a real IME), `GetFrameMetrics` (draw count, device pixels), `GetHwnd` (for in-process UIA clients), `GetRendererFallbackReason`.
  `WindowsWindow` itself is internal.
- UI Automation over the core AccessibilityTree (`Accessibility/`): WM_GETOBJECT(UiaRootObjectId) → fragment root (host = the HWND),
  one fragment per node with stable runtime ids; Navigate, BoundingRectangle (screen px), ElementProviderFromPoint, GetFocus; properties
  from role, name, automation id, help text, enabled, focus, offscreen, toggle, value, level, position/size of set, IsDialog, range,
  expand and selected state. Invoke/Toggle/Value; RangeValue (SetValue steps Increment/Decrement toward the target); ExpandCollapse
  (Expand/Collapse actions, else Click); SelectionItem (Select = Click; container = nearest List/TabList/Grid/Table/Menu/ComboBox;
  RemoveFromSelection on a selected item is UIA_E_NOTSUPPORTED, Gpx has no deselect); Selection (single, required for tab lists); Grid
  (counts from AriaGridSize or the highest cell index; GetItem null for unpainted rows), Table/TableItem, GridItem; TextPattern on
  TextInput (Accessibility/UiaTextRange.cs: text and selection snapshotted from the input handler after every frame; document/selection/
  visible ranges, Character (grapheme)/Word/Line/Document units, Move/MoveEndpoint/Expand/Compare/FindText/GetText, caret and range
  bounds, RangeFromPoint, TextSelectionChanged/TextChanged). Actions run through `Window.PerformAccessibilityAction` on the UI thread;
  focus/property/structure/invoked/element-selected events are raised while a client listens. abi-check covers every slot, IID, struct,
  P/Invoke and UIA constant. The first WM_GETOBJECT turns tree collection on; core hands each window's tree to
  `IWindowAccessibility.Accessibility` on the first frame. Guards, lifecycle and role mapping: [ACCESSIBILITY.md](ACCESSIBILITY.md).
- System services: `Displays` (EnumDisplayMonitors, GetMonitorInfoW, GetDpiForMonitor, EnumDisplaySettingsW refresh; logical bounds per
  monitor scale); `Appearance` + `OnAppearanceChange` (AppsUseLightTheme, WM_SETTINGCHANGE "ImmersiveColorSet"; the DWM title bar
  follows); `KeyboardLayout` (KLID + HKLM "Layout Text") + `OnKeyboardLayoutChange` (WM_INPUTLANGCHANGE); `ShouldAutoHideScrollbars` /
  `ScrollbarSettings` + `OnScrollbarSettingsChange` (DynamicScrollbars, RegNotifyChangeKeyValue + WM_SETTINGCHANGE). Upstream reads these via WinRT UISettings; Gpx reads the registry values behind them (read-only).
  `OpenUrl`/`RevealPath` (ShellExecuteW; explorer /select) are not run by tests. Tests `system/*` not yet confirmed on a Windows host.
- Window services: `ScreenBounds`/`SetScreenPosition` (client origin), `IsMinimized`/`IsMaximized`, `DisplayId`, `ToggleFullscreen`
  (borderless popup over the monitor; style and frame restored), `StartWindowMove` (HTCAPTION loop), `SetEdited` (stored only), `OnMoved`
  (WM_MOVE when the size is unchanged). WindowOptions: StartState Maximized/Fullscreen with Bounds as restore rectangle (a hidden
  Maximized window maximizes when first shown); DisplayId centers in that monitor's work area; Minimizable=false drops WS_MINIMIZEBOX;
  AppId becomes the AppUserModelID (shell property store, cleared at WM_DESTROY); TabbingIdentifier/Decorations ignored
  (`system/window options…`).
- File dialogs (`PromptForPaths`/`PromptForNewPath`): IFileOpenDialog/IFileSaveDialog on their own STA thread, owned by the active
  window; files/folders/multi-select, start folder, suggested name, overwrite prompt; result on the UI thread. Test `system/file
  dialogs…` configures both without showing them.
- File drops → core FileDropEvent: OLE IDropTarget per window plus IDropTargetHelper (Explorer's drag image) when OleInitialize succeeded
  (STA UI thread, section 6a); CF_HDROP paths; Entered/Pending/Submit/Exited. Otherwise DragAcceptFiles/WM_DROPFILES, drop only.
  `DesktopFacts()` `drag_drop_mode` says which. Tests `window/dragdrop/…` drive the real IDropTarget with a shell IDataObject.
- Images: `DecodeImage` uses WIC (PNG, JPEG, GIF, BMP, TIFF, ICO, JPEG XR, any installed codec such as WebP/HEIF) → straight-alpha
  RGBA. Animated GIFs give composited frames (offset, disposal 2/3, delay; 0–1 cs → 100 ms like browsers); other multi-frame files
  return their largest frame: every page's size is read first and only that page's pixels are decoded. The limits of every
  backend apply (`ImageLimits`, upstream's 512 MiB allocation cap): a frame over 32,768 pixels a side or 512 MiB of RGBA, a GIF
  logical screen over the same, a GIF over 4,096 frames or 512 MiB of kept frames, or a file of more than 4,096 pages decodes to
  null before the pixels are allocated; `RasterizeSvg` refuses the same sizes. `RasterizeSvg` uses Direct2D's SVG renderer (ID2D1DeviceContext5, Windows 10
  1703+) on a software WIC bitmap, root `<svg>` stretched to the viewport (preserveAspectRatio="none", like the Mac backend);
  the transformed overload uses the transform as world transform (no bitmap resampling). Pixel checks of `imaging/…`, `svg/…` not yet confirmed on a Windows host.
- `Prompt`: a comctl32 v6 task dialog owned by the window on its own STA thread: title = window title, icon by level, Ok → IDOK,
  Cancel → IDCANCEL, other answers → negative ids; Escape/close answer only when a Cancel button exists; a new Prompt or WM_DESTROY
  closes it and cancels its Task. TaskDialogIndirect comes from the process's comctl32 with a Common-Controls 6 manifest, else from an
  activation context built from shell32.dll's comctl32 v6 manifest (resource 124); if neither works `Prompt` returns null and the core
  draws its in-window prompt (`WindowsWindow.PromptSupport`). Test `system/prompt …` clicks with TDM_CLICK_BUTTON.
- `RestoreBounds`: pre-fullscreen bounds, or the placement's normal rectangle (workspace → screen, frame removed) while
  maximized/minimized. `PlaySystemBell` = MessageBeep(MB_OK). `WindowsWindow.SurfaceHost` is the renderer when it implements ISurfaceHost
  (WgpuRenderer, also INativeSurfaceHost); null on software-gdi (SurfaceStatus.Unsupported).
- Cursors: Crosshair → IDC_CROSS, edge/column/row resizes → SIZEWE/SIZENS, diagonals → SIZENWSE/SIZENESW, vertical IBeam → IBEAM,
  DragLink → HAND; DragCopy and ContextualMenu use the arrow, as upstream.

Gaps (not implemented):
- TSF: only IMM32. Microsoft IMEs serve IMM32 apps through the TSF↔IMM bridge; TSF-only features (reconversion, some third-party
  IMEs) are missing.
- UIA: TextPattern is read-only (Select/AddToSelection → UIA_E_NOTSUPPORTED; no "set selection" in the input handler); range bounds
  only on the UI thread (UIA threads get the selection/caret rectangle); text attributes: only IsReadOnly; no row headers, Scroll or
  MultipleView patterns, no LiveRegion/notification events.
- Prompt: the shell32 resource-124 activation context is a common technique, not a documented contract, unverified on a live desktop.
- SVG: static SVG 1.1 subset only (no <text>, filters, masks, animation) and no supersampling, so abutting shapes can show faint
  seams. Images: no APNG frames, no progressive decoding.
- Precise touchpad scrolling (upstream: DirectManipulation), WM_POINTER pen/touch, OLE drag source, jump lists (SetDockMenu no-op),
  notifications, Mica/acrylic and DirectComposition transparency (SetBackgroundAppearance no-op), ShowCharacterPalette.
- Shortcuts: `Modifiers.Platform` is the Win key, so a keymap that binds only `cmd-…` does not fire on Windows. Components.TextInput
  picks Windows/Linux bindings off macOS; app keymaps must bind `ctrl-…` themselves (no `secondary-` modifier yet).

## 6a. App lifecycle, swap-chain preflight, UI-thread apartment
Checked by portable tests and the macOS build; **not yet confirmed on a Windows host**.

**Quit when the last window closes.** `QuitMode.Default` matches upstream (app.rs: `Default => cfg!(not(target_os = "macos"))`): on
Windows and Linux the app quits when its last window closes, on macOS it keeps running. Gpx decides at run time (`QuitPolicy.KindOf`,
src/Gpx/App/AppCore.cs). Headless keeps running under Default; LastWindowClosed still quits there. on_window_closed observers run
before the quit check, so an observer that opens a window keeps the app alive. WM_CLOSE → OnShouldClose → DestroyWindow → WM_DESTROY →
App.Quit → PostQuitMessage → `Run` returns. Test hosts sharing one App must set `QuitMode.Explicit` (tests/Gpx.Windows.Tests/Shared.cs).

**Swap-chain preflight.** A failing `wgpuSurfaceConfigure` is a Rust panic in an `extern "C"` function and aborts the process (DXGI
0x887A0022 in session 0). `WindowsWindow` predicts it before wgpu sees the HWND (`Rendering/SwapChainPreflight.cs`,
`RendererSelection.Decide`):
1. `GPX_WINDOWS_FORCE_SURFACE_FAILURE` (`1` = 0x887A0022, or a hex HRESULT) forces a failure, for tests.
2. A window station that is not visible (OpenSSH, services, session 0) fails with 0x887A0022, no probe.
3. Outside the interactive console session (RDP, other sessions), or with `GPX_WINDOWS_SURFACE_PROBE=1`, a one-time DXGI probe creates a
   hardware D3D11 device and flip-model swap chain on a hidden 8x8 popup. Only DXGI_ERROR_NOT_CURRENTLY_AVAILABLE is a failure; other
   results are inconclusive and wgpu is tried. `GPX_WINDOWS_SURFACE_PROBE=0` skips it; the console skips it by default.

A failed preflight gives `software-gdi` with `FallbackReason` = "swap-chain preflight failed: … (HRESULT 0x887A0022); wgpu was not
started because a failing wgpuSurfaceConfigure aborts the process". **Later reconfigures** are gated by `WindowsPresentGate.Check`
(Rendering/PresentGate.cs: window alive, window station visible, Remote Desktop connect state, `GPX_WINDOWS_FORCE_PRESENT_BLOCK=1`; one
DXGI probe before reopening); while closed, frames are skipped. A block over 3 s (`GPX_WGPU_FALLBACK_AFTER_MS`) or a lost device
switches to software-gdi (`RendererSwitches`, `FallbackReason` "wgpu presenting stayed blocked: …"). Remaining risk: a driver that
refuses the swap chain with no visible session change still aborts. Details: docs/WGPU.md section 5a.

**Switching back to wgpu.** After a fallback the window polls the gate every 250 ms on a Win32 timer (WM_TIMER, never inside Draw;
Rendering/RendererSwitcher.cs). Once it stays open for 2 s (`GPX_WINDOWS_SWITCH_BACK_AFTER_MS`; `off` = one-way) it reruns the
preflight and creates wgpu again; `RendererSwitches` counts both directions and `FallbackReason` is cleared. A fallback within 60 s of a
switch-back, or a failed creation, doubles the open time (2, 4, 8 s, capped at 60 s); after three failures in a row or 10 switch-backs
the window stays on software-gdi and logs why. Stderr: "[gpx-windows] renderer switched back to wgpu: the present gate stayed open for
… ms". Tests `portable/switch-back/*` (fake facts and clock), `wgpu/switch-back/*` (Windows desktop).

**UI thread apartment (OLE drag and drop).** A .NET `Main` is MTA unless marked `[STAThread]`; then OleInitialize returns
RPC_E_CHANGED_MODE (0x80010106) and Gpx falls back to WM_DROPFILES (drop only, no hover). Gpx keeps upstream's model (the platform runs
on the caller's thread) because a hidden STA thread would change which thread owns the App and every UI callback. Apps must:
- put `[STAThread]` on `Main` (console and Native AOT apps; top-level statements cannot carry it, so write `static int Main`). Native
  AOT applies it (still to confirm on Windows: test `sta/the test host's Main is [STAThread]…`);
- or, when creating the UI thread themselves, call `thread.SetApartmentState(ApartmentState.STA)` before `Start()`.

When wrong, `DesktopFacts()` `drag_drop_mode` reads "wm-dropfiles (OleInitialize 0x80010106: the UI thread is not STA; mark Main
[STAThread] …)", `ole_initialize` holds the HRESULT, and one "[gpx-windows] warning: …" line goes to stderr. Gpx.Windows.Tests has
`[STAThread]` on Main. UIA providers are ServerSideProvider without UseComThreading, so UIA calls them on its own threads either way.

**Menu shortcut text** uses Windows words (`Input/WindowsKeyDisplay.cs`: "cmd-shift-p" → "Win+Shift+P", "ctrl-k ctrl-s" → "Ctrl+K,
Ctrl+S"). ⌘ labels come from Gpx.Kit `KeyDisplay.Format` and hard-coded Workbench strings, not this backend.
**Anchored popups:** `WindowsPlatform.OpenWindow` throws `PopupNotSupportedException` for `WindowKind.AnchoredPopup`, as upstream;
callers fall back to an in-window `Ui.Anchored` overlay.

In an interactive Windows 11 x64 console, the JIT test host passed all ten `lifecycle/`, `sta/` and
`window/dragdrop/` checks, including OLE with a real shell data object. This does not cover physical dragging,
the same filters under Native AOT or a full OpenSSH session run.

## 6b. COM guards, UIA elements, window size, fullscreen and power mode

**COM out-parameters.** Under Native AOT a hardware fault inside a catch funclet is fatal (0xC0000409). In every hand-built vtable
(`UiaCom`, `UiaTextRange`, `DropTarget`, `TextRendererShim`) **a pointer is never written from a catch handler; after a fault it is
written again only if an earlier write through it succeeded.** Besides UIA ([ACCESSIBILITY.md](ACCESSIBILITY.md)), the `IDropTarget`
methods (Drag*/Drop, QI, AddRef, Release; `DropTarget.Guard`), the task-dialog callback (`WindowsWindow.Prompt` `CallbackCore`) and
`WindowsPlatform.CollectMonitor` are guarded. Tests `a11y/boundary/an invalid non-null out-pointer…`, `a11y/boundary/IDropTarget
guard…`. A wild pointer outside the null page still crashes, as in any native COM server. UIA elements are created only for nodes
whose event-relevant properties changed (`WindowsAccessibility.RaisesPropertyChange`).

**Forced CPU renderer.** With `GPX_RENDERER=software` the override wins before the preflight: `wgpu/HWND surface`, `wgpu/gate/*` and
`wgpu/switch-back/*` skip with "GPX_RENDERER=… forces a non-wgpu renderer" (`Shared.NonWgpuRendererForced`); `wgpu/fallback: a forced
preflight failure…` clears the override for its duration (`Shared.WithoutRendererOverride`).

**Default window size follows the work area (as upstream).** Upstream sizes a window without bounds 1536x1095 clipped to the display
and never clamps explicit bounds. Gpx's default 1024x700 client shrinks so client + frame (`AdjustWindowRectExForDpi`) fit the target
monitor's work area (`WindowsWindow.DefaultClientSize` / `FitDefault`); explicit `Bounds` stay as asked (test `system/window larger
than the work area…`). `ptMaxTrackSize` stays at the system default (SM_CXMAXTRACK/SM_CYMAXTRACK), so on a display without a taskbar a
taller frame loses a few px of client height (758 asked, 749 received); the test expects that cap.

**Fullscreen and the menu bar.** Fullscreen detaches the menu bar and restores it on exit (upstream has no native menu bar);
`SetMenus([])` removes the bar from every window. Test `system/fullscreen with a menu bar…`.

**Power mode (as upstream).** `IPlatformBackend.PowerMode` reads `GetSystemPowerStatus` `SystemStatusFlag` (1 = Battery Saver on →
`LowPower`, else `HighPower`). The first `OnPowerModeChange` registers for `GUID_POWER_SAVING_STATUS` via
`PowerSettingRegisterNotification` + `DEVICE_NOTIFY_CALLBACK` (upstream: `RegisterPowerSettingNotification` on a window; Gpx's
message-only window gets no `WM_POWERBROADCAST`). The guarded callback parses the 4-byte payload and posts to the UI thread;
callbacks run only on a change; unregistered at shutdown. Thermal state is `Nominal`, as upstream. Tests `system/power…` never
toggle the real Battery Saver.

**examples/WorkbenchWin.** Windows launcher of the Workbench sample (wgpu with software fallback, `[STAThread]` Main), compiling
examples/Workbench sources; `GPX_WORKBENCH_NOT_MACOS` leaves out the Metal arm (also used by examples/WorkbenchLinux). Self-test:
`Workbench.exe --self-test` or `GPX_SELFTEST=1` (run.cmd sets up a private pasteboard and temp folder) writes workbench-diag.json next
to the exe and exits 0 only when every non-informational check passed. Resize and surface checks scale to the work area.

## 6c. open_with_system, display changes, clipboard images, dispatcher
Verified on macOS only; the Win32 cases still need a Windows host run.

**open_with_system.** `IPlatformBackend.OpenWithSystem(path)` ignores an empty path, else runs `ShellExecuteW(0, "open", path, null,
null, SW_SHOWDEFAULT)` on a short-lived STA thread (ShellExecute may load shell extensions). A return value <= 32 goes to stderr and
`DesktopFacts()` `last_shell_error`, never thrown. Tests replace the launcher seam (`WindowsPlatform.ShellLauncher`, default
`ShellOpen.Execute`) and check arguments, thread and apartment; no test calls the real ShellExecuteW.

**Display changes.** Only top-level windows get `WM_DISPLAYCHANGE`, so the platform creates a hidden top-level window
(`WS_EX_TOOLWINDOW`, style 0, never shown) on the UI thread. The message posts to the dispatcher; `OnDisplaysChange` callbacks then run
on the UI thread and the core re-reads `Displays`, diffs by id (bounds, refresh rate) and raises `App.ObserveDisplays`. Work-area-only
changes (`SPI_SETWORKAREA`) are not reported, as upstream. Tests send the message and swap the list in-process (`DisplaysForTest`);
real delivery by Windows is unproven.

**Clipboard.** `IPlatformBackend.ReadFromClipboard`/`WriteToClipboard` carry typed items.
- Write: `EmptyClipboard`, then in item order the strings once as `ClipboardItem.CombinedString` (CF_UNICODETEXT with CRLF, NUL →
  space; with metadata also "Gpx internal text hash" + "Gpx internal metadata") and each image in its registered format ("PNG",
  "GIF", "JFIF", "image/svg+xml") plus a PNG copy (`ClipboardCodec.EncodePng`) except for PNG and SVG. File paths are not
  written (as upstream).
- Read in placement order: first text (CRLF → LF; metadata only when the stored hash matches), first image (registered formats, or
  CF_DIB returned as BMP), first CF_HDROP as paths.
- Differences: Gpx format names and FNV-1a hash (GPUI and Gpx metadata never mix); several strings are combined (upstream: last wins);
  BI_BITFIELDS masks count toward the BMP pixel offset only for a 40-byte header.
- With `GPX_PASTEBOARD_NAME` the item stays in-process (`ClipboardCodec.PrivateRoundTrip`: strings combined, first image, no paths).
- Test `clipboard/isolated window station…` uses the real clipboard inside its own window station (`GpxClipboardTest-<pid>`), so
  the user's clipboard is untouched. Two guards back that: the parent asserts that its own window station's clipboard
  sequence number did not change, and a child whose isolation step fails exits (codes 10-15) before any clipboard call.
  Not covered: other apps' formats (e.g. "HTML Format") and CF_DIBV5 (read as synthesized CF_DIB).

**Dispatcher.** One `WM_GPX_DISPATCH` per batch; each drain runs only what was queued before it and re-posts for the rest.
`DispatchAfter` re-arms a .NET timer that fires before its Stopwatch due time (.NET timers follow the ~15.6 ms tick and can fire
early). Background work runs on the .NET thread pool (`BackgroundExecutor`), not Win32 thread-pool priorities. Tests
`portable/dispatcher/*` (Mac) and `dispatcher/X2: …` (Windows only).

## 7. Acceptance checks

`Gpx.Windows.Tests` covers each area with synthetic tests in a non-interactive session; the last column needs an interactive desktop.
[Platforms](PLATFORMS.md#windows) records which were observed on a desktop.

| Area | Synthetic check (test group) | Needs an interactive desktop |
|---|---|---|
| Per-monitor DPI | `WM_DPICHANGED` sets `ScaleFactor = dpi/96`, takes the suggested rect, fires `OnResize`, maps clicks to logical px (`window/dpi/…`) | moving the window between monitors |
| Resize and hit testing | size within 1 px, a synchronous frame at the new size, clicks routed correctly before and after resize and DPI change (`window/resize/…`, `app/hit/…`) | |
| Tab focus | Tab/Shift-Tab move between two `TextInput`s, `WM_CHAR` lands in the focused one, Tab not inserted (`app/focus/…`) | |
| Keyboard shortcuts | an app `ctrl-k` binding fires in a focused `TextInput` without inserting text; the Windows `TextInput` keymap works through `WM_KEYDOWN` (`app/shortcuts/…`, `window/keys/…`) | Alt+F4 and the system menu with real keys |
| DirectWrite text | Segoe UI, weights and italic, CJK fallback, color emoji, RTL, combining marks, A8 subpixel variants (`text/*`, `app/text/…`) | |
| IME | composition, caret, single commit without a duplicate `WM_CHAR`, candidate window under the caret (`window/ime/…`, `app/ime/…`) | Japanese or Chinese IME editing |
| UI Automation | name, role, state, value, Invoke/Toggle/Value and focus events read by the real UIA client (`a11y/*`) | Narrator speech |
| wgpu on Direct3D 12 | backend Dx12, adapter report, offscreen pixels, HWND surface draw with readback (`wgpu/*`) | visible presentation |
| Native AOT | `win-x64` publish with zero IL warnings | |

## 8. Commands

On Windows, from the checkout root (see [Windows commands](DEV-LOOP.md#windows-commands)):

```powershell
.\gx.cmd build
.\gx.cmd test --suite Gpx.Windows.Tests
$env:GPX_RENDERER = 'software'; .\gx.cmd test --suite Gpx.Windows.Tests   # wgpu window tests skip and say why (section 6b)
```

On macOS:

```sh
scripts/windows/abi-check.sh       # interop signatures, IIDs and struct sizes against Windows.Win32.winmd
scripts/windows/publish-tests.sh   # self-contained JIT win-x64 test build in artifacts/windows/tests-win-x64/
dotnet build examples/WorkbenchWin/WorkbenchWin.csproj -c Release -r win-x64   # compile with the trim/AOT analyzers
```

Run `Gpx.Windows.Tests.exe --env-json env.json --results tests.json` from a copied test build. On Windows, publish WorkbenchWin
with `-r win-x64 -p:PublishAot=true` and run `run.cmd` or `Workbench.exe --self-test`.
