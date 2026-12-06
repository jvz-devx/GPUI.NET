# Linux backend (Gpx.Platform.Linux) — design, status, evidence

Owner: agent L. Clean-room: behavior was read from upstream `crates/gpui_linux` (zed main @ 7c643f45, sparse checkout in
`.reference/zed`); no upstream code, comments or tests were copied. Files that mirror a behavior name the upstream file in a comment.

**Status in one paragraph.** An X11 backend runs a real Gpx app (entity state, Render, layout, text, click + keybinding →
state change → redraw) in an X11 window on a Linux headless host's **Xvfb** display, rendered either by agent W's **wgpu** renderer on
**Vulkan / Mesa lavapipe (a CPU rasterizer)** through an Xlib window surface, or by a labelled CPU fallback (SoftwareRaster +
XPutImage). Both pass the same suite (44 passed + 1 HarfBuzz group skipped) as **JIT** and as **Native AOT** (built on the host
with the RC SDK, test-only). There is **no hardware GPU** on the host, so nothing here says anything about GPU performance.
**Wayland is not implemented** (no compositor on the host). **IME** (XIM and IBus, lane L3, 3.11) is implemented but **not yet run on
Linux** (no input method on the test host; portable protocol tests only). Text
shaping uses **HarfBuzz when libharfbuzz loads** (ligatures, Arabic joining, emoji ZWJ/flags verified, 47/47) and falls back to
**simple** shaping otherwise; libharfbuzz is not in lab-run's library path, so the default suites run the simple engine and the
`*-harfbuzz` suites point `GPX_HARFBUZZ_LIB` at an existing store copy. Bidi reordering is not done. Linux is not at parity with
macOS; see "Gaps" below.

## 1. Test environment (measured, not assumed)
Full record: `results/linux/vm-environment.json` (machine-local; [evidence/INDEX.md](evidence/INDEX.md) `EL/vps01-env`).
- a Linux headless host: NixOS 26.11, kernel 6.18.59, x86_64, 8 vCPU, 31 GiB. Display adapter QEMU/Bochs stdvga (PCI 1234:1111), `/dev/dri/card0`
  only, no render node → no GPU acceleration of any kind.
- X11: Xvfb via `xvfb-run -a -s "-screen 0 1280x1024x24 -nolisten tcp"` (our own private server per run; no TCP listener).
  No window manager runs on it. Wayland: libraries present, compositor absent.
- Vulkan: loader 1.4.363; the only usable device is `llvmpipe (LLVM 21.1.8, 256 bits)`, type CPU (Mesa 26.2.5 lavapipe).
- Native libraries are reached through `lab-run` (prepends the nix-ld library dir to LD_LIBRARY_PATH): libX11, libX11-xcb,
  xkbcommon(-x11), fontconfig 2.18.3, FreeType 2.14.3 (with libpng → CBDT color emoji), libvulkan. **No libharfbuzz in that path, no libXtst,
  no XIM/IBus/fcitx.** A libharfbuzz 14.5.1 exists in the Nix store (dependency of pango/gtk, rooted by the system profile); the
  HarfBuzz test lane loads it by absolute path (read-only use, nothing installed).
- .NET: only SDK 11.0.100-rc.1.26425.128. The repo pins 11.0.100 GA; the workspace on a Linux headless host gets a local `global.json` override
  (`allowPrerelease: true`) and an offline `nuget.config` that reads the host's pre-populated NuGet cache as a local feed
  (it already holds the RC linux-x64 runtime + ILCompiler packages). **Everything the RC SDK builds is labelled "RC SDK, test-only,
  not for distribution" and stays on a Linux headless host** (only text/JSON results come back).

## 2. Architecture

```
Gpx core (B/C)  ── IPlatform / IPlatformWindow / IPlatformTextSystem / IRendererFactory (src/Gpx/Platform/*.cs, unchanged)
src/Gpx.Platform.Linux (L)
  LinuxPlatform      IPlatform: XOpenDisplay, poll() loop over the X fd + an eventfd, frame pacing, cursors, menus (stored)
  LinuxDispatcher    IPlatformDispatcher: ConcurrentQueue + eventfd wakeup; DispatchAfter via System.Threading.Timer
  X11Window          IPlatformWindow: XCreateWindow, WM_DELETE_WINDOW, events → PlatformInput, Surface = (XlibWindow, Display*, Window)
  X11Keyboard        xkbcommon-x11 keymap/state (fallback: XLookupString) → Keystroke
  X11Clipboard       CLIPBOARD and PRIMARY selection owner/requestor (UTF8_STRING/STRING/TEXT/TARGETS)
  X11Cursors         Xcursor theme/size resolution, theme directory search, names per CursorStyle, core-font fallback (L1)
  LinuxPlatform.Desktop  portal file dialogs + appearance over the session bus (L1, see 3.10)
  DBus/*             dependency-free D-Bus client: wire format, SASL EXTERNAL, calls, signals/match rules, exported objects;
                     xdg-desktop-portal FileChooser + Settings clients (L1; pure managed, tested on macOS against a fake bus)
  Text/LinuxTextSystem  fontconfig match + fallback, FreeType metrics/advances/kerning/raster (A8 + BGRA emoji)
  Rendering/X11SoftwareRenderer  labelled CPU fallback: SoftwareRaster (B) + XPutImage
  Input/X11InputMapping  pure keysym/modifier/button/scale rules (unit-tested on macOS too)
  Interop/*          LibraryImport bindings; XEvent/FreeType struct offsets checked against the real headers
src/Gpx.Renderer.Wgpu (W)  WgpuRendererFactory: CreateForSurface(XlibWindow) → Vulkan surface; CreateOffscreen
```

| Upstream (gpui_linux) | Gpx | Notes |
|---|---|---|
| `linux/platform.rs` LinuxPlatform, `x11/client.rs` X11Client event loop | `LinuxPlatform` | upstream uses calloop + x11rb (XCB); we use Xlib + poll(). Same observable model: one UI thread, frames only when requested |
| `linux/dispatcher.rs` | `LinuxDispatcher` | wakeup fd instead of a calloop channel; X2 real-thread tests (3.12) |
| `linux/platform.rs` open_with_system | `IPlatform.OpenWithSystem` → `XdgOpen` | same: `xdg-open <path>` off the UI thread, failure logged (3.12) |
| `linux/platform.rs` on_displays_changed | `IPlatform.OnDisplaysChanged` | **Gpx also selects RandR change events on X11**; upstream X11 reports only on a connection switch (3.12) |
| `linux/power.rs` monitor_power_mode, `platform.rs` power_mode | `IPlatform.PowerMode/OnPowerModeChange` → `DBus/PowerProfilesMonitor` | same names, order, rules; own D-Bus client instead of zbus (3.12) |
| `x11/window.rs` X11Window | `X11Window` | same close protocol, resize/expose/focus semantics |
| `linux/platform.rs` keystroke_from_xkb | `X11Keyboard` + `X11InputMapping` | **one deliberate difference**, see 3.2 |
| `x11/clipboard.rs` | `X11Clipboard` | plain text only; CLIPBOARD and PRIMARY (L1); no INCR, no clipboard-manager handover |
| `linux/platform.rs` prompt_for_paths / prompt_for_new_path (ashpd FileChooser) | `LinuxPlatform.PromptForPaths/PromptForNewPath` → `DBus/XdgFileChooser` | own D-Bus client instead of ashpd/zbus; same options, titles, cancel → null, missing portal → error (3.10) |
| `linux/xdg_desktop_portal.rs` (ashpd Settings color-scheme) | `LinuxPlatform.Appearance/OnAppearanceChange` → `DBus/XdgSettings` | color-scheme only (upstream also reads cursor theme/size, button layout, text scale there) |
| `linux/platform.rs` cursor_style_to_icon_names, `x11/client.rs` get_cursor_icon | `X11Cursors` (`XcursorTheme`, `X11CursorCache`) | same names in the same order; fallback differs (3.10) |
| `x11/xim_handler.rs` (XIM) | — | **not implemented** (no IM on the test host) |
| `text_system.rs` → gpui_wgpu CosmicTextSystem (rustybuzz + swash) | `LinuxTextSystem` (fontconfig + FreeType) | HarfBuzz shaping when libharfbuzz loads, else **simple**; see 3.6 |
| gpui_wgpu WgpuRenderer on a raw X11 window | W's `WgpuRenderer` via `IRendererFactory` + `PlatformSurface(XlibWindow)` | |
| `wayland/*` | — | **not implemented** (design notes in 3.9) |
| `headless.rs` | `Gpx.Platform.Headless` (B) | Gpx already has a headless platform; Linux does not duplicate it |

All Linux code is `[SupportedOSPlatform("linux")]` and the project compiles on macOS (it is in `Gpx.slnx`; nothing runs there).
Native libraries are loaded by soname at first call (`LibraryImport`, `DisableRuntimeMarshalling`, no reflection, no delegates;
the X error handler is an `UnmanagedCallersOnly` function pointer that records errors instead of exiting).

## 3. Behavior

### 3.1 Event loop and frames
`Run` polls the X connection fd and the dispatcher's eventfd. Each turn: drain X events → run queued main-thread work → drain X
events → deliver frames. A window that called `RequestFrame()` gets `OnRequestFrame` on a 60 Hz timer (`GPX_FRAME_HZ` overrides);
Xvfb has no vblank, and upstream also paces X11 frames with a timer. Map/Expose/resize deliver a frame with `ForceRender = true`
on the same turn. **Idle windows get no frames** (tested: 0 draws in 500 ms idle, and exactly one frame per RequestFrame).

### 3.2 Keyboard
xkbcommon-x11 reads the server's keymap; per event the X state field (modifiers + group) updates an xkb_state, which gives the
keysym and the typed UTF-8. Held keys: `XkbSetDetectableAutoRepeat` → repeats arrive as KeyPress without KeyRelease →
`KeyDownEvent.IsHeld = true`. Modifier keys produce `ModifiersChangedEvent` (Ctrl, Alt = Mod1, Shift, **Super = Mod4 = Platform**,
which is GPUI's "platform" key on Linux; so a binding written `cmd-k` fires on Super+K).
**Difference from upstream:** upstream Linux reports the *shifted* symbol as the key (`!` instead of `shift-1`). The Gpx input
contract (src/Gpx/Platform/Input.cs) says punctuation keys use the *unshifted* character, as the macOS and Windows backends do,
so Linux reports `shift-1` with KeyChar `!`. KeyChar is null for non-printing keys and while Ctrl (without Alt) or Super is held.

### 3.3 Text input / IME
Without an input method (GPX_LINUX_IME=off, or none found), unhandled key presses with a KeyChar go to the focused
`IPlatformInputHandler.ReplaceTextInRange(null, text)` (what GPUI's Linux clients do when no input method is active): no dead keys,
compose sequences, marked text or candidate window. With an input method, keys go to it first; see 3.11 (lane L3).

### 3.4 Mouse
Buttons 1/2/3/8/9 → Left/Middle/Right/Navigate; buttons 4–7 → line-based `ScrollWheelEvent` (4 = +y, 5 = −y, 6 = +x, 7 = −x, same
sign convention as macOS/Windows). Click count is computed (X has none): same button within 400 ms and 4 px. `FirstMouse` is set
when the window was inactive. Leave → `MouseExitEvent`.

**XInput 2 (agent L2, `X11XInput2.cs`, `Input/X11ScrollValuators.cs`).** When the server has XInputExtension ≥ 2.2 (libXi.so.6
loads), each window selects XI_ButtonPress/Release, XI_Motion, XI_Enter/Leave for all master devices, and the root selects
HierarchyChanged/DeviceChanged; core pointer events then stop arriving for those windows. `LinuxPlatform.PointerBackend` reports
`xinput2 2.2` or `core` (+ reason). `GPX_X11_XINPUT2=0` forces the core path (buttons 4–7 for wheels), which stays tested.
- Devices: `XIQueryDevice(XIAllDevices)` → `LinuxPlatform.InputDevices` (id, name, master/slave use, valuator count, XI 2.1 scroll axes
  with valuator number, increment and direction). Refreshed on hierarchy/device changes.
- Smooth scroll (behaviour as upstream gpui_linux, not its code): an XI_Motion carrying a scroll valuator of the source device gives
  delta = (previous − current) / increment lines per axis; the first value after enter/leave or a device change only sets the base;
  emulated wheel presses (XIPointerEmulated) are skipped so a smooth-scroll device does not scroll twice. The result is a
  `ScrollWheelEvent` with **fractional lines and `ScrollDelta.Precise = false`**: X11 valuators carry no pixel unit, and upstream
  reports them as `ScrollDelta::Lines` too. Pixel-precise deltas would need libinput's scroll-pixel data, which X11 does not expose.
- What Xvfb allows: its pointers (Virtual core pointer, XTEST pointer, Xvfb mouse) have **no scroll classes**, so the server cannot
  produce smooth-scroll motion. The tests drive clicks, wheel clicks and motion through XTEST (xdotool) on the XI2 path and test the
  valuator path by handing the window XIDeviceEvent memory laid out as Xlib delivers it (offsets checked by `abi/*` against
  XInput2.h), with a scroll device registered in the platform's valuator table. A real touchpad on a real server is untested.

### 3.5 Clipboard, cursors, menus, windows
- Clipboard: CLIPBOARD selection via a hidden owner window; answers TARGETS/UTF8_STRING/STRING/TEXT; reads other owners via
  ConvertSelection with a 1 s timeout. Tested between two X connections on our own Xvfb (never a user session). The PRIMARY
  selection uses the same owner window (L1, 3.10). Not supported: INCR (large data), images, handover to a clipboard manager at exit.
- Cursors: the user's Xcursor theme first (names as upstream), X core cursor font shapes as fallback (L1, 3.10).
- Menus: X11 has no global menu bar. `SetMenus` stores the menus; their actions remain reachable through key bindings.
- Window: title (WM_NAME + _NET_WM_NAME UTF-8), _NET_WM_PID, min-size / non-resizable size hints, `Resize`, `Close` with
  `OnShouldClose` (WM_DELETE_WINDOW), focus at map (`XSetInputFocus`, since Xvfb has no WM), `ScreenBounds` (XTranslateCoordinates
  to the root), `SetScreenPosition` (XMoveWindow), `DisplayId` (display under the window's centre).
- WM requests (agent L2): fullscreen and zoom send `_NET_WM_STATE` add/remove client messages (source indication 1) based on the
  state the WM last wrote, minimize sends ICCCM `WM_CHANGE_STATE` IconicState; `IsFullscreen`/`IsMaximized`/`IsMinimized` follow
  `_NET_WM_STATE` and `WM_STATE` (PropertyNotify), never the request. Tested without a WM: a second X client listening on the root
  sees the three requests with the right atoms; a second client writing the properties (what a WM does) flips the state; size hints and
  the UTF-8 title are read back by another client. Nothing claims that a real WM honours them: that test is an explicit SKIP.
- XDND (agent L2, `X11Dnd.cs`, protocol 5): every window is `XdndAware` and acts as drop target (behaviour as upstream): XdndEnter
  picks `text/uri-list`, the first XdndPosition converts `XdndSelection` once and answers XdndStatus (accept + copy), the paths arrive
  as the core's `FileDropEvent(Entered, pos, ExternalPaths)`, later positions are `Pending`, XdndDrop gives `Submit` + XdndFinished
  (after the data, if it is still in flight), XdndLeave gives `Exited`. The core turns these into an in-app drag of `ExternalPaths`.
  `X11DragSource` (a Gpx addition; upstream has no X11 drag source) owns XdndSelection, finds the XdndAware window under a root point
  or the pointer, sends Enter/Position/Leave/Drop and serves the uri-list. Tested between two windows of one app (pointer moved by
  XTEST) and from a second X connection acting as an external client (enter, leave without drop, enter again, drop). Not done: a
  drag started by a mouse gesture inside a Gpx view (no core API asks the platform to start an OS drag), other MIME types, XDND proxies.

### 3.6 Text (fontconfig + FreeType)
- Resolve: family (`.SystemUIFont`/`system-ui` → fontconfig `sans-serif`), weight (FcWeightFromOpenType), slant → FcFontMatch →
  FreeType face (one FontId per actual file + index). On a Linux headless host the UI font resolves to DejaVu Sans.
- Fallback: per grapheme, if the font lacks the first code point, fontconfig's sorted list for that family is searched by charset;
  emoji presentation (emoji ranges or VS16) prefers the `emoji` family (Noto Color Emoji). CJK falls back to Noto Sans CJK.
- Metrics from the face + OS/2 (cap/x height). Advances from hmtx (`FT_LOAD_NO_SCALE`), legacy `kern` table pairs.
- Clusters: .NET `StringInfo` (UAX #29) — indices are UTF-16 code units of the cluster start, so caret math stays right.
- Raster: grayscale A8 with 4 horizontal subpixel variants (FreeType transform delta of ¼ px), light hinting; color emoji from CBDT
  strikes (BGRA premultiplied, area-resampled to the requested size).
- **Shaping engine** (`LinuxTextSystem.ShapingEngine`, reported as `text.shaping_engine`):
  - **HarfBuzz** (`Text/HarfBuzz.cs`): loaded at runtime with `NativeLibrary` from `GPX_HARFBUZZ_LIB`, else soname
    `libharfbuzz.so.0`; function pointers via `GetExport` (AOT-safe; 0 IL warnings). Text is cut into segments by actual font
    (same fallback as above), each segment is shaped with `hb_shape` (`hb_buffer_add_utf16` with the full line as context,
    `guess_segment_properties` for script/direction), on an `hb_face` made from the font file at upem scale. Clusters come back as
    UTF-16 indices. Verified on a Linux headless host with HarfBuzz 14.5.1: DejaVu Serif "ffi" → 2 glyphs (clusters 0, 2); Arabic "سلام" → 3
    glyphs in RTL visual order with the lam-alef ligature (clusters 3, 1, 0) and contextual forms; 👨‍👩‍👧 and 🇳🇱 → 1 glyph each
    in Noto Color Emoji; "é" as e + U+0301 composes to one glyph.
  - **Simple** (fallback; also `GPX_SHAPING=simple`): one glyph per code point from the cmap, legacy `kern` pairs, combining marks
    at the pen. No GSUB/GPOS, no complex scripts, first emoji of a ZWJ cluster only.
  - Not done by either: font features, synthetic bold/italic. Upstream uses cosmic-text (rustybuzz).
- **Bidi** (agent L2, `Text/Bidi.cs`, `Text/BidiLine.cs`): a clean-room subset of UAX #9 written from the algorithm text (no library
  code): bidi classes from a compact table (UnicodeCategory + explicit R/AL/AN/ET/… ranges), paragraph level P2/P3 (or forced), X9
  removal of BN, W1–W7, N0 bracket pairs (63-deep stack, canonical equivalents of U+2329/232A), N1/N2, I1/I2, L1 (trailing/segment
  whitespace), L2 reordering and L4 mirroring. **Not done**: explicit embeddings, overrides and isolates (LRE…PDI are treated as BN),
  multiple paragraphs per line, line breaking. Lines with no strong RTL/AN character skip it entirely.
  `LayoutLine` cuts the text by font AND level, shapes each piece with HarfBuzz (`hb_buffer_set_direction` RTL/LTR) or the simple
  shaper (RTL pieces reversed, mirrored brackets via the mirror glyph when the font has it, kerning only in LTR), and places the pieces in
  L2 visual order; glyph `Index` stays the logical UTF-16 index. Checked against GNU FriBidi 1.0.17 as a **test-only oracle**
  (`GPX_FRIBIDI_LIB` → the store copy; the backend never loads fribidi): 412/412 strings (12 fixed + 400 random with Arabic, Hebrew,
  digits, separators, brackets, spaces) give identical levels, visual order and paragraph level.
  Caret / hit test: `LinuxTextSystem.GetBidiLine(LineLayout)` returns a `BidiLine` with `XForIndex`, `IndexForX` and `ClosestIndexForX`
  over grapheme clusters (RTL cluster: caret at its right edge; end of text: trailing edge of the last logical cluster). The core
  `ShapedLine` (agent B) still assumes LTR glyph order for carets; coord/issues/L2-bidi-caret-for-B.md asks it to use direction-aware
  mapping. Until then, editors on Linux get correct glyph order but LTR-style caret placement in mixed lines.

### 3.7 Rendering
- Default (`WindowOptions.Renderer = Auto` or `Wgpu`, or `GPX_RENDERER=wgpu`): `Renderers.Find("wgpu")` → `CreateForSurface(
  new PlatformSurface(SurfaceKind.XlibWindow, Display*, Window))` → wgpu-native creates a Vulkan Xlib surface. On a Linux headless host the adapter
  is lavapipe; `RendererInfo` reports `wgpu (Vulkan, llvmpipe (LLVM 21.1.8, 256 bits), Cpu, software, wgpu-native 29.0.1.1 (Mesa
  26.2.5 …))`, i.e. **IsSoftware = true**. Presentation goes through lavapipe's X11 WSI into Xvfb.
- Fallback (no factory registered, factory fails, or `GPX_RENDERER=software`): `X11SoftwareRenderer` = B's SoftwareRaster + XPutImage,
  reported as `software-x11 … software` with the reason. Coarse fidelity (no blur, hard corners); it exists so a window always shows.
- Readback: `CaptureFrame()` returns the renderer's last frame; `X11Window.CaptureFromServer()` reads the window's pixels back from
  the X server with XGetImage, i.e. what the display really shows. The tests assert on the server readback.
- HiDPI: scale = `GPX_X11_SCALE_FACTOR` (a number, or `randr`) → `Xft.dpi`/96 from the X resource database → the primary RandR
  monitor's dpi factor → 1 (upstream's order). The RandR factor is upstream's rule: ppmm = √(w·h / (w_mm·h_mm)),
  scale = max(1, round(ppmm·12·25.4/96)/12), and 1 when it exceeds 20 or the physical size is unknown. Xvfb has no Xft.dpi and its
  monitors are ~96 dpi, so the scale-2 runs use the env variable. One scale per process; per-monitor scale changes are not handled.
- Displays (agent L2, `X11Displays.cs`): `IPlatform.Displays` = RandR ≥ 1.5 monitors (`XRRGetMonitors`) of every X screen, the default
  screen's first, the RandR primary (else the first monitor) as `IsPrimary`; id = screen·256 + index + 1; bounds in logical px; refresh
  from the CRTC mode (dot clock / (htotal·vtotal)), 0 when unknown; `DisplayInfos` adds name, mm size, device bounds, RandR scale and
  source. Without RandR: one display per core screen. On Xvfb: one monitor per `-screen`, `screen` 1280×1024 at 339×271 mm, refresh 0
  (Xvfb reports none); `xrandr --setmonitor`/`--dpi` and Xvfb `-dpi` did not change the monitor list or mm, so multi-monitor on one
  screen and non-96-dpi monitors are untested.
- Native AOT: wgpu-native is loaded as `libwgpu_native.so` next to the executable (dlopen); W's targets copy it. Static linking of
  `libwgpu_native.a` on Linux was not attempted.

### 3.8 Not covered yet (also listed in coord/status/L.md)
Wayland (incl. text-input-v3); IME on a real desktop (3.11 is implemented, not yet run on Linux); xkb compose/dead keys without an
input method; XInput2 touch, tablet/pressure and pixel-precise touchpad deltas (smooth scroll is done, but only tested
synthetically); INCR clipboard; real-WM behaviour of fullscreen/maximize/minimize (requests are sent and observed, not applied);
per-monitor scale changes and refresh-rate pacing; bidi explicit embeddings/isolates and the core caret (issue for B); OS drag
started from a Gpx view; accessibility (AT-SPI; the D-Bus client of 3.10 is its transport). Implemented by L1 but **not yet run on
Linux**: portal file dialogs, portal appearance, PRIMARY selection, Xcursor themes (3.10).

### 3.10 Desktop services: D-Bus, portals, PRIMARY, cursor themes (lane L1, 2026-12-06)
Status: **implemented; the OS-independent parts are verified on macOS; nothing here has run on Linux yet.** The host-run test ids
and expected results are in coord/status/L1.md ("Linux run needed").

- **D-Bus client** (`DBus/`, pure managed, AOT/trim-safe, no dependency): wire format for every type in both byte orders (values are
  plain CLR objects, see `DBusReader`), message framing with header validation, address parsing (`unix:path=`, `unix:abstract=`,
  %-escapes; session bus from `DBUS_SESSION_BUS_ADDRESS`, else `$XDG_RUNTIME_DIR/bus`), SASL EXTERNAL (uid from /proc/self/status),
  Hello, method calls with timeouts (default 25 s) and concurrent replies, signals routed by match rules (AddMatch is confirmed before
  `Subscribe` returns; RemoveMatch on dispose), exported objects (method-call handlers; Peer.Ping answered) for later AT-SPI/IBus use,
  a background reader thread whose handlers run on the UI thread through the platform dispatcher. A closed connection fails every
  pending call (no hang). Not done: unix fd passing, TCP transports, other auth mechanisms.
- **File dialogs** (`PromptForPaths`, `PromptForNewPath`): org.freedesktop.portal.FileChooser OpenFile/SaveFile as upstream does it
  through ashpd: titles "Open File"/"Open Folder"/"Save File", `modal`, `multiple`, `directory` (folder mode when directories are
  requested; the portal cannot mix files and folders), `accept_label` = Prompt, `current_folder` (NUL-terminated bytes),
  `current_name`; parent window `x11:<xid hex>` of the keyboard-focused window (none when no Gpx window has focus). The client
  subscribes to the predicted Request path's Response before calling (no race with fast backends) and follows a different returned
  handle (old portals). Response 0 → paths from file:// uris; 1 (cancel) and 2 (other) → null, as upstream. No session bus, no portal,
  or no FileChooser backend → the task fails with `PortalNotFoundException` starting with upstream's text "Couldn't open file picker
  due to missing xdg-desktop-portal implementation." The portal leaving the bus (NameOwnerChanged) or the bus closing while a dialog is
  open also fails the task; there is no timeout on the user's answer itself. `ClosePortalDialogs` sends Request.Close and completes
  open prompts with null. Tasks complete on the UI thread. Gpx addition: `current_folder` for OpenFile when `PathPromptOptions.Directory`
  is set (upstream sends none).
- **Appearance** (`Appearance`, `OnAppearanceChange`, also `X11Window.Appearance`): Settings.ReadOne("org.freedesktop.appearance",
  "color-scheme"), falling back to the deprecated Read; 1 → Dark, 0/2/other → Light (as upstream); SettingChanged for that key fires
  the callbacks on the UI thread. The first read runs in the background; the getter waits at most 250 ms, then reports Light until the
  value arrives (a late Dark fires the change callback). Without a bus or portal it stays Light and `AppearanceSource` says why.
  XSETTINGS (Net/ThemeName) is not read; upstream's X11 client does not read it either.
- **PRIMARY** (`ReadPrimaryText`/`WritePrimaryText`, the names lane M2 adds to IPlatform with `ReadFromPrimary`/`WriteToPrimary`
  defaults): the CLIPBOARD owner window also owns/converts the PRIMARY atom; same targets, same 1 s read timeout, independent text.
- **Cursor themes**: theme = `XCURSOR_THEME`, else resource `Xcursor.theme`, else "default"; size = `XCURSOR_SIZE`, else
  `Xcursor.size`, else Xft.dpi × 16 / 72, else min(screen w, h) / 48 (libXcursor's rules). Files are searched in `XCURSOR_PATH` or
  `$XDG_DATA_HOME/icons:~/.icons:/usr/share/icons:/usr/share/pixmaps`, following `Inherits=` of index.theme. For each style the
  upstream name list is tried in order: a theme file is loaded with `XcursorFilenameLoadCursor` at the resolved size, else
  `XcursorLibraryLoadCursor(name)`; when no name resolves (or libXcursor.so.1 is missing) the X core font shape for the style is used
  (upstream falls back to the theme's left_ptr instead). `CursorSource(style)` reports which path was taken. Upstream's
  portal-provided cursor theme/size (GNOME settings) is Wayland-only there and not read here.
- **Verified on macOS** (`Gpx.Linux.Tests` groups `dbus/*` and `cursor-theme/*`, see coord/status/L1.md for the run and result
  path): byte vectors computed by hand from the specification (basic types, containers, a full signal message, big-endian decode),
  malformed-input rejection, EXTERNAL auth lines, and the client + both portal clients end to end against an in-process fake bus over a
  socketpair (fast and slow backends, cancel, legacy handle, missing portal, portal exit, bus close, Close, color-scheme read/fallback/
  change). **Not verified**: a real dbus-daemon/dbus-broker, a real xdg-desktop-portal (GNOME/KDE/GTK backends), PRIMARY between real
  clients, real cursor themes; all are `desktop/*` tests in the same suite that skip off Linux.

### 3.11 Input methods: XIM and IBus (lane L3, IME5, 2026-12-06)
Status: **implemented; the protocol and state-machine parts are verified on macOS against fake peers; nothing here has run on Linux
or against a real input method yet.** Host-run test ids and expected results: coord/status/L3.md ("Linux run needed").

**Choice.** Upstream gpui_linux talks XIM on X11 (the xim crate, on-the-spot = PreeditCallbacks, spot location from the input
handler, a new IC per focus-in) and text-input-v3 on Wayland. IBus (ibus-x11) and Fcitx5 both serve XIM, selected by
`XMODIFIERS=@im=ibus|fcitx`, so XIM is the default here too. IBus over D-Bus is the fallback and an explicit choice: it is the
protocol GTK/Qt modules use today, carries UTF-8 instead of COMPOUND_TEXT, and Fcitx5's ibus frontend serves the same interface.
`GPX_LINUX_IME` selects: `auto` (default: XIM if an XIM server runs, else IBus if reachable, else none), `xim`, `ibus`, `off`.
`LinuxPlatform.InputMethod` reports the path and its state (e.g. "xim @server=ibus: ready (style 0x402, COMPOUND_TEXT)" or
"none: xim: no XIM server registered …; ibus: …").

**Flow (both engines; `Input/Ime/ImeController.cs`).** Every key press/release of a focused window goes to the input method first
(`X11Window.HandleKey` → `X11ImeManager.OfferKey`). Keys the IM does not consume come back (XIM_FORWARD_EVENT / ProcessKeyEvent
→ false / IBus ForwardKeyEvent) and take the normal path (`HandleKeyCore`: KeyDownEvent, then text to the input handler if the
keystroke propagated). Preedit → `ReplaceAndMarkTextInRange(null, text, caret)` with the IM's caret (code points → UTF-16); empty
preedit / PREEDIT_DONE / HidePreeditText → marked text removed; commit → `ReplaceTextInRange(null, text)` (replaces the marked text
once). Focus loss mid-composition: IM reset, marked text deleted (upstream FocusOut: reset_ime + handle_ime_delete), then focus-out;
IBus preedit mode COMMIT commits instead. Mouse press mid-composition: IM reset, text kept and unmarked (upstream reset_ime +
handle_ime_unmark). Candidate window: the caret rectangle (start of the marked text while composing, else the right edge of the
selection bounds like upstream's spot location) from `BoundsForRange`, in device px; sent when it changes (checked after each frame,
on key presses and after preedit/commit): XIM SET_IC_VALUES preeditAttributes{spotLocation(x, bottom)} (window-relative), IBus
SetCursorLocation(x, y, 0, h) in root coordinates. Keys are handled locally while the context is not ready, the window has no
FocusIn, or the IM server went away (no lost keys at startup; keys in flight when a server dies are lost, as upstream).

**XIM client** (`XimProtocol.cs`, `XimClient.cs`, `CompoundText.cs`, transport in `X11Ime.cs`; written from the X11 Input Method
Protocol spec): server from root property XIM_SERVERS + the selection owner of `@server=<name>` (first listed server when XMODIFIERS
names none); X transport 0.2 (`_XIM_XCONNECT` with a private InputOnly comm window; ≤ 20-byte messages in `_XIM_PROTOCOL` format-8
ClientMessages, longer ones through a window property; incoming `_XIM_MOREDATA` chunks and properties reassembled); DestroyNotify of
the server window marks the engine dead. Handshake CONNECT (little-endian, 1.0, no auth) → OPEN("C", as upstream) →
ENCODING_NEGOTIATION(COMPOUND_TEXT) → GET_IM_VALUES(queryInputStyle) → style PreeditCallbacks|StatusNothing when offered (then over-
and root-window styles). Per window CREATE_IC(inputStyle, clientWindow, focusWindow, preeditAttributes{spotLocation}); SET/UNSET_IC_FOCUS;
FORWARD_EVENT (static event flow; synchronous flag where SET_EVENT_MASK's sync mask asks for it, no blocking); PREEDIT_START (reply −1)
/ DRAW (incremental chg_first/chg_length edits applied to a local buffer) / CARET (answered) / DONE; COMMIT (chars; SYNC_REPLY when
synchronous); SYNC; RESET_IC; DESTROY_IC; DISCONNECT. COMPOUND_TEXT decoding: ASCII/ISO 8859 halves, JIS X 0201, GB 2312, JIS X 0208,
KS C 5601 (through EUC with the in-box code-pages provider), UTF-8 segments and extended segments (iso10646-1, utf-8, big5-0, gbk-0, …).
Not done: XIM authentication, dynamic event flow (REGISTER_TRIGGERKEYS is recorded, keys stay statically forwarded), status callbacks,
string conversion, preedit feedback styles (the marked text gets the core's underline), multi-IM switching while running, reconnecting
after the XIM server restarts (as upstream, the engine is dropped and typing continues without an input method).

**IBus engine** (`IBusEngine.cs`): private IBus bus from `IBUS_ADDRESS` or the address file `$XDG_CONFIG_HOME/ibus/bus/<machine-id>-
<host>-<display>` (stale daemon pid ignored), else `org.freedesktop.portal.IBus` on the session bus (owned or activatable). Per window
CreateInputContext("gpx") → SetCapabilities(PREEDIT_TEXT|FOCUS) + one match rule for the context's signals; FocusIn/FocusOut/Reset/
SetCursorLocation fire-and-forget; ProcessKeyEvent(keysym, X keycode − 8, state | 1<<30 on release) pipelined, each reply delivered
through the UI post function in wire order with the signals (new additive `DBusConnection.CallWithCallback`), so a CommitText the
engine sends before a "not handled" reply lands before the passed-through key; no reply within 3 s → the key passes through. Signals:
CommitText, UpdatePreeditText(+WithMode), Show/HidePreeditText, ForwardKeyEvent; DeleteSurroundingText is ignored (no surrounding-text
capability). Contexts are destroyed (org.freedesktop.IBus.Service.Destroy) with their window.

**Verified on macOS** (`Gpx.Linux.Tests` group `ime/*`, 20 portable tests plus 2 Linux-only live tests; run and result paths in coord/status/L3.md): controller mapping
(marked text + caret incl. surrogate pairs, commit once, cancel, focus loss with delete vs commit mode, mouse press, caret rectangle in
device px and root coordinates sent only on change, not-ready/unfocused keys local); XIM exact message bytes for the handshake,
CREATE_IC, SET_IC_FOCUS, spotLocation, FORWARD_EVENT, PREEDIT_START_REPLY, PREEDIT_CARET_REPLY, SYNC_REPLY, RESET_IC, UNSET_IC_FOCUS;
incremental preedit edits; passthrough of a forwarded key with every field intact; handshake XIM_ERROR and server loss; framing;
COMPOUND_TEXT vectors; IBus against a fake IBus bus over a socketpair (call sequence, ProcessKeyEvent arguments, preedit/commit,
ordering, ForwardKeyEvent, reply timeout, focus loss, cursor location) and address-file discovery.

**Not verified / still owed on a Linux desktop** (no IME is installed in this effort): (1) the X transport against a real XIM server
(ibus-x11 and fcitx5): handshake, property transfer, COMPOUND_TEXT from real servers; (2) a Japanese session (ibus-mozc or
fcitx5-mozc/anthy): romaji → kana preedit with the caret, space → conversion, candidate window next to the caret (also after moving the
window and at scale 2), Enter commits once, Escape cancels, focus switch mid-composition, mouse click mid-composition; (3) the same for
Chinese pinyin (ibus-libpinyin / fcitx5-chinese-addons) incl. punctuation that commits and passes through; (4) Korean (ibus-hangul):
commit + passthrough ordering; (5) both paths (`GPX_LINUX_IME=xim` and `=ibus`) on GNOME (IBus) and KDE (Fcitx5); (6) Native AOT
linux-x64 with the code-pages provider trimmed in; (7) latency of the extra round trip per key. Wayland text-input-v3 is not
implemented (no Wayland backend).

### 3.12 System services: open_with_system, display changes, power mode, X2 dispatcher (lane L4, 2026-12-06)
Status: **implemented; the OS-independent parts are verified on macOS; the X11 and dispatcher tests have not run on Linux yet** (test ids
and commands: coord/status/L4.md, "Host run needed"). All three platform members are explicit `IPlatform` implementations, so the public
API of `LinuxPlatform` is unchanged (packaging/api-check.sh: Gpx.Platform.Linux matches the baseline).

- **OpenWithSystem** (upstream platform.rs open_with_system @7c643f45): `xdg-open` with the path as its only argument (no shell), stdio
  inherited, `DISPLAY` = the X display this platform is connected to, run and waited for on a thread-pool thread; a missing program or a
  non-zero exit is logged to stderr, never thrown (upstream logs "invoking xdg-open"). Upstream does not use the OpenURI portal for this
  call, and neither does Gpx. The launcher is an internal seam (`OpenLauncher`), so tests assert the exact call and nothing is opened.
  Not handled (as upstream): a path that starts with `-` reaches xdg-open as an option.
- **OnDisplaysChanged**: on the first registration Gpx selects RandR screen, CRTC and output change notifications on every screen's root
  (`XRRSelectInput`, mask 7). Every RRScreenChangeNotify / RRNotify marks the displays dirty (a real screen change also runs
  `XRRUpdateConfiguration`); after the batch of X events the callbacks run once on the UI thread, and the core re-reads `Displays` (always
  queried live) and diffs it into `App.ObserveDisplays` events. **Deliberate difference:** upstream's X11 client selects none of these
  events and reports display changes only when the display connection is replaced (platform.rs) and on Wayland from wl_output events, so
  on upstream X11 a monitor plugged in later is not reported. Without RandR nothing is reported. Tests send RandR events to our own
  window (XSendEvent, empty mask: only we receive them) and never change a display setting.
- **PowerMode / OnPowerModeChange** (N1; upstream power.rs @7c643f45): power-profiles-daemon on the **system** bus
  (`DBUS_SYSTEM_BUS_ADDRESS`, else `unix:path=/var/run/dbus/system_bus_socket`), connected in the background on the first
  `OnPowerModeChange` (the core registers one at startup, as upstream's App does). Both names are watched,
  `org.freedesktop.UPower.PowerProfiles` (daemon ≥ 0.20) first, `net.hadess.PowerProfiles` second; match rules are added before the first
  read; every PropertiesChanged on either object and every NameOwnerChanged of either name re-reads `ActiveProfile` with
  Properties.Get (no cache), first answer wins; `power-saver` = LowPower, `balanced` = Balanced, `performance` = HighPower, anything else
  or no daemon = Unknown; the bus connection closing reports Unknown. The platform applies a report on the UI thread and calls the
  callbacks only when the mode changed. No system bus: PowerMode stays Unknown (reason in `DesktopFacts()` `power_mode`). Read-only: only
  AddMatch/RemoveMatch and Properties.Get are sent. Not ported: upstream's login1 PrepareForSleep sleep/wake listener (Gpx has no
  system sleep/wake API yet).
- **X2 dispatcher** (G8; upstream dispatcher.rs): tests in group `x2/`. `dispatcher/*` drive `LinuxDispatcher` directly (Linux, no X
  server): 8 threads × 400 items enqueued at once all run once, on the main thread, FIFO per thread; the eventfd is readable after a
  cross-thread enqueue and cleared by Drain; work queued during a turn runs on the next turn and re-arms the wakeup; DispatchAfter fires
  in order, not early, within 500 ms; Dispose cancels pending timers. `executor/*` run a Gpx App on a live platform (X server), as the
  macOS Render "dispatcher/" tests: 4 background items meet a barrier on 4 distinct non-main threads, awaits resume on the main thread,
  releasing the owning entity cancels the task (token seen by running work, continuation never runs), executor timers use the real clock.
  Difference kept from before: background work runs on the .NET thread pool (`BackgroundExecutor`), not on dedicated worker threads.

### 3.9 Wayland (design only — not implemented, nothing claims it)
Same platform/dispatcher split, a `WaylandClient` over libwayland-client (wl_compositor, xdg_wm_base toplevels, wl_seat pointer/
keyboard with the xkbcommon keymap fd, wl_data_device clipboard, wp_fractional_scale/wl_output scale, cursor-shape protocol),
`SurfaceKind.WaylandSurface` (wl_display*, wl_surface*) for wgpu, frame callbacks instead of a timer. Blocker: the test host has
no compositor (weston/sway/cage absent), and installing one is out of bounds; Xwayland is the path for Wayland desktops until then.

## 4. How to run
On the Mac (heavy local builds go through the lock):
```
GPX_AGENT=L scripts/locked.sh .tools/dotnet-sdk-11.0.100/dotnet build tests/Gpx.Linux.Tests   # compiles on macOS; portable tests run there
native/wgpu/fetch.sh linux-x64                                                                # W's pinned wgpu-native (SHA-256 checked)
scripts/linux/run-remote.sh jit|aot|all     # GPX_LINUX_WS=<stamp> reuses one ~/gpx-scratch/<stamp> workspace on a Linux headless host
```
`run-remote.sh` copies only the needed projects to a Linux headless host, builds there, runs the suite under `lab-run xvfb-run` (once with the
default renderer = wgpu, once with `GPX_RENDERER=software`, once with `GPX_HARFBUZZ_LIB` set when that file is readable), plus two
lanes per build kind added by L2: `*-core-input` (`GPX_X11_XINPUT2=0 --filter x11/input`: the core pointer fallback) and `*-two-screens`
(Xvfb `-screen 0 1280x1024x24 -screen 1 800x600x24`, `GPX_TEST_X_SCREENS=2 GPX_X11_SCALE_FACTOR=randr --filter displays/`). For AOT it
also runs the app test alone 3× per renderer (launch timing) and once at `GPX_X11_SCALE_FACTOR=2`. `GPX_FRIBIDI_LIB` is exported when the
fribidi store copy is readable (bidi test oracle only). Results: `results/linux/run-<stamp>-<mode>/` (logs, per-test JSON, measurement
JSON, env JSON, ABI probe output). `results/linux/summary.json` (machine-local; [evidence/INDEX.md](evidence/INDEX.md) `EL/vps01-summary`) aggregates the latest runs.

Suites (tests/Gpx.Linux.Tests, 75 tests in the HarfBuzz lane): `portable/*` (11, any OS: keys, modifiers, mouse, scale parsing, XI2
valuator math, uri-list, RandR dpi rule), `abi/*` (1 test: C probe vs C# offsets, 201 fields incl. XI2 and RandR structs), `text/*`
(15 + 3 HarfBuzz tests that skip when it is not loaded), `bidi/*` (13: classes, levels, visual order, numbers, brackets, L1, caret
monotonicity and hit-test round trip per shaping engine, mirrored glyphs, the fribidi oracle), `x11/*` (17: map/focus/surface,
server-readback pixels, resize, close protocol, xdotool click/double/right/wheel/motion/leave/keys/text, clipboard, cursors, idle frames,
dispatcher, + `x11/input/xi2/*` backend/devices, XTEST input through XI2, synthetic smooth scroll), `dnd/*` (2), `displays/*` (2),
`wm/*` (4 + 1 explicit SKIP: no WM), `app/*` (1 end-to-end app), `wgpu/*` (5: library, offscreen quad, FreeType glyph through the wgpu
atlas, Xlib Vulkan surface presented + resized, open/close cycles).
Synthetic input uses xdotool (XTEST) aimed at our own window id on our own Xvfb display only; second X clients in the dnd/wm tests
are extra connections of the test process to that same Xvfb.

## 5. Measured results (a Linux headless host, Xvfb, no GPU)
Bare-metal Linux (a Linux desktop host: Intel UHD 630, Vulkan/anv, X11 client on XWayland in a GNOME Wayland session, lane LX1):
[evidence/LINUX-HOST-20261206T103439Z.md](evidence/LINUX-HOST-20261206T103439Z.md) — Gpx.Linux.Tests per test, the Workbench evidence run and a
consumer app built only from the local NuGet packages; it also lists what that run does not prove.

**Latest (agent L2, 01:32 CET):** `GPX_LINUX_WS=20261206-l2 scripts/linux/run-remote.sh all` →
a Linux headless host run `run-20261206-013204-all` (machine-local; [evidence/INDEX.md](evidence/INDEX.md) `EL/vps01-run`), all suites exit 0:

| Suite | JIT | Native AOT |
|---|---|---|
| auto (wgpu) / software | 71 passed + 2 skipped (HarfBuzz group; real-WM test) each | same |
| harfbuzz (HarfBuzz 14.5.1) | 74 passed + 1 skipped (real-WM test) | same |
| core-input (`GPX_X11_XINPUT2=0`, x11/input) | 8/8 | 8/8 |
| two-screens (displays/) | 3/3 | 3/3 |
| launch ×3 per renderer, hidpi2 ×2 | — | 1/1 each |

AOT publish 0 IL warnings, test exe 4,249,608 bytes, libcoreclr/libclrjit not mapped; JIT build 0 warning lines. Launch → first
frame (AOT): wgpu/lavapipe 96.1 / 88.3 / 99.3 ms, software 20.5 / 25.2 / 24.2 ms. Key reports (report-aot-auto.json):
`bidi.oracle` = fribidi 1.0.17: 412/412 identical; `xi2.pointer_backend` = xinput2 2.2, 0 devices with scroll valuators;
`dnd.same_app` phases Entered,Pending,Submit (1 SelectionRequest, XdndFinished accepted); `dnd.external_client` Entered,Exited,Entered,Submit;
`displays.list` (two screens) id=1 1280×1024 339×271 mm primary, id=257 800×600 212×159 mm, both randr_scale 1, refresh 0;
`wm.requests` _NET_WM_STATE add FULLSCREEN, _NET_WM_STATE add MAXIMIZED_VERT+HORZ, WM_CHANGE_STATE 3. Earlier L2 run
run-20261206-012138-all failed only `portable/displays/upstream dpi → scale rule` on a wrong test expectation (my 27"-4K numbers were
really ≈230 dpi → 29/12); the test was fixed, the code was not changed.

Agent L's run, kept for history —
Run: `GPX_LINUX_WS=20261205-233508 scripts/linux/run-remote.sh all` (00:45 CET) → a Linux headless host run `run-20261206-004535-all` (machine-local; [evidence/INDEX.md](evidence/INDEX.md) `EL/vps01-run-0045`),
aggregated in `results/linux/summary.json` (machine-local; [evidence/INDEX.md](evidence/INDEX.md) `EL/vps01-summary`). Earlier green runs: run-20261206-003239-all (before
HarfBuzz), run-20261205-235323-jit, run-20261206-001844-aot. run-20261206-004140-all had one failing HarfBuzz test (my test expected
4 Arabic glyphs; HarfBuzz correctly forms the lam-alef ligature → 3); the test was fixed, the code was not changed.

| What | Value | File in the run dir |
|---|---|---|
| Tests, JIT (RC runtime), default renderer = wgpu / `GPX_RENDERER=software` | 44 passed + 1 skipped (HarfBuzz group), both | tests-jit-auto.json, tests-jit-software.json |
| Tests, Native AOT, wgpu / software | 44 passed + 1 skipped, both | tests-aot-auto.json, tests-aot-software.json |
| Tests with HarfBuzz 14.5.1 (`GPX_HARFBUZZ_LIB`), JIT / AOT, wgpu | 47/47, 47/47 | tests-jit-harfbuzz.json, tests-aot-harfbuzz.json |
| AOT publish | 0 IL warnings; test exe 3,770,152 bytes (+ libwgpu_native.so 9,330,952 bytes next to it, + separate .dbg) | build-aot.txt, aot-size-bytes.txt |
| AOT binary | ELF64 PIE x86-64; NEEDED libm, libpthread, libc, ld-linux only; libcoreclr/libclrjit **not mapped** at runtime (/proc/self/maps) | aot-elf.txt, report-aot-auto.json |
| Launch → first frame (AOT, app alone, 3 runs) | wgpu/lavapipe 89.0 / 88.0 / 100.2 ms; software-x11 20.9 / 23.9 / 19.0 ms | report-aot-launch-*.json |
| of which Application.Run → first frame | wgpu 74.9 / 75.1 / 81.1 ms (wgpu instance/adapter/device + pipelines on lavapipe); software 4.1 / 3.7 / 3.6 ms | same |
| HiDPI `GPX_X11_SCALE_FACTOR=2` | 360×220 window → 720×440 device px; every pixel probe scaled; both renderers pass | report-aot-hidpi2-*.json |
| Idle | 0 draws in 500 ms after the last change | report-aot-auto.json |
| Renderer info | `wgpu (Vulkan, llvmpipe (LLVM 21.1.8, 256 bits), Cpu, software, wgpu-native 29.0.1.1 (Mesa 26.2.5 (LLVM 21.1.8)))` | report-*.json app.renderer |

Launch = process start time (Linux reports it in 10 ms clock ticks) → end of the window's first `Draw`, measured inside the
process; it excludes xvfb-run's server start (a fixed ~3 s sleep in xvfb-run). lavapipe draws on the CPU, so the wgpu numbers
are CPU numbers: **no GPU performance claim.** The software renderer's lower number reflects a much simpler rasterizer, not a
faster pipeline.

## 6. Gaps (Linux is NOT at macOS parity)
Implemented and tested: X11 window lifecycle, frame pacing/idle, keyboard (xkbcommon), mouse/wheel/click count, focus, resize,
close protocol, clipboard text, cursors, HiDPI via env, fontconfig/FreeType text (HarfBuzz shaping when the library loads, else simple), wgpu on a Vulkan Xlib surface,
CPU fallback, Native AOT; since L2 also bidi line reordering (UAX #9 subset), XInput 2 pointer input with smooth-scroll valuators (synthetic
test only), XDND file drops (target + test source), RandR displays and the RandR scale mode, WM requests/state tracking (no WM applies
them on the host); since L1 (not yet run on Linux) portal file dialogs and appearance, PRIMARY selection and Xcursor themes over a
dependency-free D-Bus client (3.10); since L3 (not yet run on Linux) XIM and IBus input methods (3.11); since L4 (portable parts verified
on macOS, X11/dispatcher parts not yet run on Linux) OpenWithSystem via xdg-open, RandR display-change reports, power-profiles-daemon
power mode and the X2 dispatcher tests (3.12). Everything in 3.8 is open; the
biggest: **Wayland, IME on a real desktop, libharfbuzz not on the default library
path, real-WM behaviour, bidi caret in the core, accessibility**. No GPU was available, so GPU-backed Vulkan on Linux
(e.g. Mesa radv/anv or NVIDIA) is untested.
