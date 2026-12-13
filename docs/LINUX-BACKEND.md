# Linux desktop backends

`Gpx.Platform.Linux` implements native Wayland and X11. Set `GPX_LINUX_BACKEND=wayland` or `GPX_LINUX_BACKEND=x11`, or use the default `auto` (section 2). Both backends support wgpu on Vulkan and a CPU renderer. See the [Linux launch instructions](GETTING-STARTED.md#workbench-on-linux-x64), [Wayland backend](WAYLAND-BACKEND.md) and [platform support](PLATFORMS.md#linux), which lists the tested desktops and known limitations.

X11 supports XIM and IBus (section 3.11). Both backends use HarfBuzz when available and reorder bidirectional text in the managed text system, checked against FriBidi (section 3.6). The reference is Zed's public behavior at `7c643f45`.

## 2. Linux backend selection

`LinuxPlatform` implements `IPlatform`, creates the dispatcher and shares text and desktop services across the two `ILinuxBackend` implementations. `X11Backend` owns `XOpenDisplay` and polls the X connection and dispatcher wakeup fd. `WaylandBackend` uses `WaylandConnection` to poll display, dispatcher and keyboard-repeat events; its seat uses `text-input-v3` when advertised.

`LinuxBackendSelection` reads `GPX_LINUX_BACKEND`. In `auto`, an explicit X display selects X11; otherwise a valid `WAYLAND_SOCKET` or non-empty `WAYLAND_DISPLAY` selects Wayland if the client library loads, else `DISPLAY` selects X11. A failed connection after selection is reported, not retried on the other backend. The forced `wayland` and `x11` modes require the matching display. Connection details: [Wayland backend](WAYLAND-BACKEND.md#2-backend-selection-and-display-connections).

```
Gpx core            IPlatform / IPlatformWindow / IPlatformTextSystem / IRendererFactory
src/Gpx.Platform.Linux
  LinuxPlatform      IPlatform: shared services and backend selection
  X11Backend         ILinuxBackend: XOpenDisplay, Xlib event pump, display state and X11 window creation
  WaylandBackend     ILinuxBackend: compositor connection, seat and Wayland window creation
  LinuxDispatcher    IPlatformDispatcher: ConcurrentQueue + eventfd wakeup; DispatchAfter via System.Threading.Timer
  X11Window          IPlatformWindow: XCreateWindow, WM_DELETE_WINDOW, events → PlatformInput, Surface = (XlibWindow, Display*, Window)
  X11Keyboard        xkbcommon-x11 keymap/state (fallback: XLookupString) → Keystroke
  X11Clipboard       CLIPBOARD and PRIMARY selection owner/requestor (UTF8_STRING/STRING/TEXT/TARGETS)
  X11Cursors         Xcursor theme/size resolution, theme directory search, names per CursorStyle, core-font fallback
  LinuxPlatform.Desktop  portal file dialogs + appearance over the session bus (see 3.10)
  DBus/*             dependency-free D-Bus client: wire format, SASL EXTERNAL, calls, signals/match rules, exported objects;
                     xdg-desktop-portal FileChooser + Settings clients (pure managed, tested on macOS against a fake bus)
  Text/LinuxTextSystem  fontconfig match + fallback, FreeType metrics/advances/kerning/raster (A8 + BGRA emoji)
  Rendering/X11SoftwareRenderer  labelled CPU fallback: SoftwareRaster + XPutImage
  Input/X11InputMapping  pure keysym/modifier/button/scale rules (unit-tested on macOS too)
  Interop/*          LibraryImport bindings; XEvent/FreeType struct offsets checked against the real headers
src/Gpx.Renderer.Wgpu      WgpuRendererFactory: CreateForSurface(XlibWindow) → Vulkan surface; CreateOffscreen
```

| Upstream (gpui_linux) | Gpx | Notes |
|---|---|---|
| `linux/platform.rs` LinuxPlatform, `x11/client.rs` X11Client event loop | `LinuxPlatform` and `X11Backend` | Upstream uses calloop and x11rb (XCB); Gpx uses Xlib and `poll()` for X11. |
| `linux/dispatcher.rs` | `LinuxDispatcher` | wakeup fd instead of a calloop channel; real-thread tests (3.12) |
| `linux/platform.rs` open_with_system | `IPlatformBackend.OpenWithSystem` → `XdgOpen` | same: `xdg-open <path>` off the UI thread, failure logged (3.12) |
| `linux/platform.rs` on_displays_changed | `IPlatformBackend.OnDisplaysChange` | **Gpx also selects RandR change events on X11**; upstream X11 reports only on a connection switch (3.12) |
| `linux/power.rs` monitor_power_mode, `platform.rs` power_mode | `IPlatformBackend.PowerMode/OnPowerModeChange` → `DBus/PowerProfilesMonitor` | same names, order, rules; own D-Bus client instead of zbus (3.12) |
| `x11/window.rs` X11Window | `X11Window` | same close protocol, resize/expose/focus semantics |
| `linux/platform.rs` keystroke_from_xkb | `X11Keyboard` + `X11InputMapping` | **one deliberate difference**, see 3.2 |
| `x11/clipboard.rs` | `X11Clipboard` | plain text only; CLIPBOARD and PRIMARY; no INCR, no clipboard-manager handover |
| `linux/platform.rs` prompt_for_paths / prompt_for_new_path (ashpd FileChooser) | `LinuxPlatform.PromptForPaths/PromptForNewPath` → `DBus/XdgFileChooser` | own D-Bus client instead of ashpd/zbus; same options, titles, cancel → null, missing portal → error (3.10) |
| `linux/xdg_desktop_portal.rs` (ashpd Settings color-scheme) | `LinuxPlatform.Appearance/OnAppearanceChange` → `DBus/XdgSettings` | color-scheme only (upstream also reads cursor theme/size, button layout, text scale there) |
| `linux/platform.rs` cursor_style_to_icon_names, `x11/client.rs` get_cursor_icon | `X11Cursors` (`XcursorTheme`, `X11CursorCache`) | same names in the same order; fallback differs (3.10) |
| `x11/xim_handler.rs` | `X11ImeManager` | XIM or IBus over D-Bus (3.11) |
| `text_system.rs` → gpui_wgpu CosmicTextSystem (rustybuzz + swash) | `LinuxTextSystem` (fontconfig + FreeType) | HarfBuzz or simple shaping, managed bidi checked against FriBidi (3.6) |
| gpui_wgpu WgpuRenderer on a raw X11 window | `WgpuRenderer` via `IRendererFactory` + `PlatformSurface(XlibWindow)` | |
| `wayland/*` | `WaylandBackend`, `WaylandWindow` | See the [Wayland backend](WAYLAND-BACKEND.md). |
| `headless.rs` | `Gpx.Platform.Headless` | Gpx already has a headless platform; Linux does not duplicate it |

All Linux code is `[SupportedOSPlatform("linux")]`; the project compiles on macOS (it is in `Gpx.slnx`; nothing runs there).
Native libraries load by soname at first call (`LibraryImport`, `DisableRuntimeMarshalling`, no reflection, no delegates; the X
error handler is an `UnmanagedCallersOnly` function pointer that records errors instead of exiting).

## 3. Behavior

### 3.1 Event loop and frames
`Run` polls the X connection fd and the dispatcher's eventfd. Each turn: drain X events → run queued main-thread work → drain X
events → deliver frames. A window that called `RequestFrame()` gets `OnRequestFrame` on a timer, as upstream paces X11 (Xvfb has
no vblank). The interval comes from the mode of the first CRTC in the RandR screen resources, converted as upstream's
`mode_refresh_rate` (16 ms for a mode without timings, 60 Hz without RandR); `GPX_FRAME_HZ` overrides it, and `GPX_DIAG=1` prints
it as `GPX_X11_FRAME_CLOCK`. Consecutive frames stay on a fixed grid: a late wake-up does not push the next tick back, and ticks a
long frame overran are skipped, not caught up (upstream's `while instant < now { instant += refresh_rate }`). Catching up sent
frames back to back and kept the FIFO swapchain full (median acquire waits of 4-10 ms in most runs). The timer is not locked to vblank,
so at a high CPU clock frames still wait in acquire now and then (p95 2-10 ms on the test desktop); Mailbox would avoid that,
upstream uses Fifo. One deviation from upstream: upstream's timer keeps ticking while the window is idle and
serves a new request on its next tick; here a request made after an idle due tick runs at once and restarts the grid, which keeps
the first frame after input 8-10 ms sooner (median). Map/Expose/resize deliver a frame with `ForceRender = true` on the same turn.
**Idle windows get no frames** (tested: 0 draws in 500 ms idle, exactly one frame per RequestFrame).

### 3.2 Keyboard
xkbcommon-x11 reads the server's keymap; per event the X state field (modifiers + group) updates an xkb_state, which gives the keysym
and typed UTF-8. `XkbSetDetectableAutoRepeat`: repeats arrive as KeyPress without KeyRelease → `KeyDownEvent.IsHeld = true`.
Modifier keys produce `ModifiersChangedEvent` (Ctrl, Alt = Mod1, Shift, **Super = Mod4 = Platform**, so `cmd-k` fires on Super+K).
**Difference from upstream:** upstream Linux reports the *shifted* symbol as the key (`!` instead of `shift-1`). The Gpx input
contract (src/Gpx/Platform/Input.cs) uses the *unshifted* character for punctuation keys, as on macOS and Windows, so Linux reports
`shift-1` with KeyChar `!`. KeyChar is null for non-printing keys and while Ctrl (without Alt) or Super is held.

### 3.3 Text input / IME
X11 sends keys to the active XIM or IBus input method first (3.11). Passed-through keys, and keys without an input method, use the
xkbcommon compose state when a compose table exists. The focused text handler receives preedit and committed text.

### 3.4 Mouse
Buttons 1/2/3/8/9 → Left/Middle/Right/Navigate; buttons 4–7 → line-based `ScrollWheelEvent` (4 = +y, 5 = −y, 6 = +x, 7 = −x, same
signs as macOS/Windows). Click count (X has none): same button within 400 ms and 4 px. `FirstMouse` is set when the window was
inactive. Leave → `MouseExitEvent`.

**XInput 2 (`X11XInput2.cs`, `Input/X11ScrollValuators.cs`).** With XInputExtension ≥ 2.2 (libXi.so.6 loads), each window selects
XI_ButtonPress/Release, XI_Motion, XI_Enter/Leave for all master devices and the root selects HierarchyChanged/DeviceChanged; core
pointer events then stop for those windows. `DesktopFacts()` `pointer_backend` reports `xinput2 2.2` or `core` (+ reason).
`GPX_X11_XINPUT2=0` forces the core path (buttons 4–7), which stays tested.
- Devices: `XIQueryDevice(XIAllDevices)` → `LinuxPlatform.InputDevices` (id, name, use, valuator count, XI 2.1 scroll axes with
  valuator number, increment, direction), refreshed on hierarchy/device changes.
- Smooth scroll (upstream's behavior, not its code): an XI_Motion with a scroll valuator gives delta = (previous − current) / increment
  lines per axis; the first value after enter/leave or a device change only sets the base; emulated wheel presses (XIPointerEmulated)
  are skipped so nothing scrolls twice. The event has **fractional lines and `ScrollDelta.Precise = false`**: X11 valuators carry no
  pixel unit (upstream reports `ScrollDelta::Lines` too).
- Xvfb pointers have **no scroll classes**. Tests drive clicks, wheel and motion through XTEST (xdotool) on the XI2 path and feed the
  valuator path XIDeviceEvent memory laid out as Xlib delivers it (offsets checked by `abi/*`). A real touchpad is untested.

### 3.5 Clipboard, cursors, menus, windows
- Clipboard: CLIPBOARD selection via a hidden owner window; answers TARGETS/UTF8_STRING/STRING/TEXT; reads other owners via
  ConvertSelection with a 1 s timeout. The same window owns PRIMARY (3.10). Not supported: INCR (large data), images, handover to a
  clipboard manager at exit.
- Cursors: the user's Xcursor theme first (upstream names), X core cursor font as fallback (3.10).
- Menus: X11 has no global menu bar. `SetMenus` stores the menus; their actions stay reachable through key bindings.
- Window: title (WM_NAME + _NET_WM_NAME UTF-8), _NET_WM_PID, min-size / non-resizable size hints, `Resize`, `Close` with
  `OnShouldClose` (WM_DELETE_WINDOW), focus at map (`XSetInputFocus`, since Xvfb has no WM), `ScreenBounds` (XTranslateCoordinates to
  the root), `SetScreenPosition` (XMoveWindow), `DisplayId` (display under the window's centre).
- WM requests: fullscreen and zoom send `_NET_WM_STATE` add/remove client messages (source indication 1) based on the state the WM last
  wrote; minimize sends ICCCM `WM_CHANGE_STATE` IconicState. `IsFullscreen`/`IsMaximized`/`IsMinimized` follow `_NET_WM_STATE` and
  `WM_STATE` (PropertyNotify), never the request. Tests use a second X client as a stand-in WM.
- Activation: an explicit request sends `_NET_ACTIVE_WINDOW` with the last eligible server press time and the requester's active
  toplevel; `_NET_WM_USER_TIME` holds the same time. On Mutter, a request without a recent press did not restore a minimized window.
- XDND (`X11Dnd.cs`, protocol 5): every window is `XdndAware` and a drop target (as upstream): XdndEnter picks `text/uri-list`, the
  first XdndPosition converts `XdndSelection` once and answers XdndStatus (accept + copy); paths arrive as `FileDropEvent(Entered, pos,
  ExternalPaths)`, later positions are `Pending`, XdndDrop gives `Submit` + XdndFinished (after the data), XdndLeave gives `Exited`.
  `X11DragSource` (a Gpx addition) owns XdndSelection, finds the XdndAware window under a root point or the pointer, sends
  Enter/Position/Leave/Drop and serves the uri-list. Not done: drags started by a gesture in a Gpx view (no core API starts an OS
  drag), other MIME types, XDND proxies.

### 3.6 Text (fontconfig + FreeType)
- Resolve: family (`.SystemUIFont`/`system-ui` → fontconfig `sans-serif`), weight (FcWeightFromOpenType), slant → FcFontMatch →
  FreeType face (one FontId per file + index).
- Fallback per grapheme: if the font lacks the first code point, fontconfig's sorted list is searched by charset; emoji presentation
  (emoji ranges or VS16) prefers the `emoji` family (Noto Color Emoji); CJK falls back to Noto Sans CJK.
- Metrics from the face + OS/2 (cap/x height); advances from hmtx (`FT_LOAD_NO_SCALE`); legacy `kern` pairs.
- Clusters: .NET `StringInfo` (UAX #29); indices are UTF-16 code units of the cluster start.
- Raster: grayscale A8 with 4 horizontal subpixel variants (¼ px FreeType transform), light hinting; color emoji from CBDT strikes
  (BGRA premultiplied, area-resampled).
- **Shaping engine** (`LinuxTextSystem.ShapingEngine`, reported as `text.shaping_engine`):
  - **HarfBuzz** (`Text/HarfBuzz.cs`): loaded with `NativeLibrary` from `GPX_HARFBUZZ_LIB`, else soname `libharfbuzz.so.0`; function
    pointers via `GetExport` (AOT-safe). Text is cut into segments by actual font, each shaped with `hb_shape` (`hb_buffer_add_utf16`
    with the full line as context, `guess_segment_properties`) on an `hb_face` from the font file at upem scale; clusters come back as
    UTF-16 indices. Ligatures, Arabic contextual forms, ZWJ emoji, flags and combining marks shape correctly.
  - **Simple** (fallback; also `GPX_SHAPING=simple`): one glyph per code point from the cmap, legacy `kern`, combining marks at the
    pen. No GSUB/GPOS, no complex scripts, first emoji of a ZWJ cluster only.
  - Neither does font features or synthetic bold/italic. Upstream uses cosmic-text (rustybuzz).
- **Bidi** (`Text/Bidi.cs`, `Text/BidiLine.cs`): a UAX #9 subset written from the algorithm text: bidi classes from a compact table,
  paragraph level P2/P3 (or forced), X9 removal of BN, W1–W7, N0 bracket pairs (63-deep stack, canonical equivalents of
  U+2329/232A), N1/N2, I1/I2, L1, L2 reordering and L4 mirroring. **Not done**: explicit embeddings, overrides and isolates (LRE…PDI
  are treated as BN), multiple paragraphs per line, line breaking. Lines without a strong RTL/AN character skip it.
  `LayoutLine` cuts text by font AND level, shapes each piece with HarfBuzz (`hb_buffer_set_direction`) or the simple shaper (RTL
  reversed, mirrored brackets when the font has them, kerning only in LTR) and places pieces in L2 visual order; glyph `Index` stays
  the logical UTF-16 index. GNU FriBidi is a **test-only oracle** (`GPX_FRIBIDI_LIB`; the backend never loads fribidi): 412/412
  strings (12 fixed + 400 random) give identical levels, visual order and paragraph level.
  `LinuxTextSystem.GetBidiLine(LineLayout)` returns a `BidiLine` with `XForIndex`, `IndexForX` and `ClosestIndexForX` over grapheme
  clusters (RTL cluster: caret at its right edge; end of text: trailing edge of the last logical cluster).

### 3.7 Rendering
- Default (`WindowOptions.Renderer = Auto` or `Wgpu`, or `GPX_RENDERER=wgpu`): `Renderers.Find("wgpu")` →
  `CreateForSurface(new PlatformSurface(SurfaceKind.XlibWindow, Display*, Window))` → a Vulkan Xlib surface. On lavapipe
  `RendererInfo` reports DeviceType Cpu and **IsSoftware = true**; presentation goes through lavapipe's X11 WSI.
- `X11SoftwareRenderer` (SoftwareRaster + XPutImage) reports `software-x11`. If the preferred renderer is unavailable or fails, read
  `LinuxWindowSimulation.GetRendererFallbackReason(window)`. `GPX_RENDERER=software` selects it directly and leaves the reason `null`.
- Readback: `Window.CaptureFrame()` returns the renderer's last frame; `Gpx.Platform.Linux.Testing.LinuxWindowSimulation.CaptureFromServer(window)`
  reads the window back from the X server with XGetImage (what the display shows). Tests assert on the server readback.
- HiDPI: scale = `GPX_X11_SCALE_FACTOR` (a number, or `randr`) → `Xft.dpi`/96 → the primary RandR monitor's factor → 1 (upstream's
  order). RandR rule (upstream): ppmm = √(w·h / (w_mm·h_mm)), scale = max(1, round(ppmm·12·25.4/96)/12), 1 when above 20 or the
  physical size is unknown. One scale per process; per-monitor scale changes are not handled.
- Displays (`X11Displays.cs`): RandR ≥ 1.5 monitors (`XRRGetMonitors`) of every X screen, default screen first; the RandR primary (else
  the first) is `IsPrimary`; id = screen·256 + index + 1; bounds in logical px; refresh from the CRTC mode (dot clock /
  (htotal·vtotal)), 0 when unknown; `DisplayInfos` adds name, mm size, device bounds, RandR scale and source. Without RandR: one display
  per core screen. Multi-monitor on one screen and non-96-dpi monitors are untested (the Xvfb runs do not set them up).
- Native AOT: wgpu-native loads as `libwgpu_native.so` next to the executable (dlopen); the Gpx.Renderer.Wgpu targets copy it. Static
  linking of `libwgpu_native.a` on Linux was not attempted.

### 3.8 Limits of the initial Xvfb run
Xvfb has no window manager, physical input devices or IME daemon: tests observe WM requests and inject pointer events, but real WM
transitions, touchpad scrolling and interactive IME sessions need a desktop. [Platforms](PLATFORMS.md#linux) lists the desktop runs.

### 3.9 Native Wayland
The Wayland backend connects directly to the compositor, handles `xdg_toplevel` windows, uses compositor frame callbacks, takes input
from `wl_seat` and supports `zwp_text_input_v3`. See [Wayland backend and verification](WAYLAND-BACKEND.md).

### 3.10 Desktop services: D-Bus, portals, PRIMARY, cursor themes
- **D-Bus client** (`DBus/`, pure managed, AOT/trim-safe, no dependency): wire format for every type in both byte orders (values are
  plain CLR objects, `DBusReader`), framing with header validation, addresses (`unix:path=`, `unix:abstract=`, %-escapes; session bus
  from `DBUS_SESSION_BUS_ADDRESS`, else `$XDG_RUNTIME_DIR/bus`), SASL EXTERNAL (uid from /proc/self/status), Hello, calls with
  timeouts (default 25 s) and concurrent replies, signals by match rule (AddMatch confirmed before `Subscribe` returns; RemoveMatch on
  dispose), exported objects (Peer.Ping answered), a background reader whose handlers run on the UI thread. A closed connection fails
  every pending call. Not done: unix fd passing, TCP, other auth mechanisms.
- **File dialogs** (`PromptForPaths`, `PromptForNewPath`): org.freedesktop.portal.FileChooser OpenFile/SaveFile as upstream via ashpd:
  titles "Open File"/"Open Folder"/"Save File", `modal`, `multiple`, `directory` (the portal cannot mix files and folders),
  `accept_label` = Prompt, `current_folder` (NUL-terminated bytes), `current_name`; parent `x11:<xid hex>` of the focused window. The
  client subscribes to the predicted Request path before calling and follows a different returned handle (old portals). Response 0 →
  paths from file:// uris; 1 (cancel) and 2 (other) → null. No session bus, portal or FileChooser backend → the task fails with
  `Gpx.Platform.Linux.PortalNotFoundException` ("Cannot show a file dialog: no xdg-desktop-portal FileChooser is reachable on the
  D-Bus session bus."). The portal leaving the bus or the bus closing also fails an open dialog; the user's answer has no timeout.
  `ClosePortalDialogs` sends Request.Close and completes open prompts with null. Tasks complete on the UI thread. Gpx addition:
  `current_folder` for OpenFile when `PathPromptOptions.Directory` is set.
- **Appearance** (`Appearance`, `OnAppearanceChange`, `X11Window.Appearance`): Settings.ReadOne("org.freedesktop.appearance",
  "color-scheme"), falling back to the deprecated Read; 1 → Dark, anything else → Light (as upstream); SettingChanged fires the callbacks
  on the UI thread. The first read runs in the background; the getter waits at most 250 ms, then reports Light until the value arrives.
  Without a bus or portal it stays Light and `DesktopFacts()` `appearance` says why. XSETTINGS is not read (nor upstream on X11).
- **PRIMARY** (`ReadPrimaryText`/`WritePrimaryText` on `IPlatform`, alongside `ReadFromPrimary`/`WriteToPrimary`): the CLIPBOARD owner
  window also owns/converts PRIMARY; same targets, same 1 s timeout, independent text.
- **Cursor themes**: theme = `XCURSOR_THEME`, else `Xcursor.theme`, else "default"; size = `XCURSOR_SIZE`, else `Xcursor.size`, else
  Xft.dpi × 16 / 72, else min(screen w, h) / 48 (libXcursor's rules). Search path `XCURSOR_PATH` or
  `$XDG_DATA_HOME/icons:~/.icons:/usr/share/icons:/usr/share/pixmaps`, following `Inherits=` of index.theme. Per style the upstream name
  list is tried in order (`XcursorFilenameLoadCursor` at the resolved size, else `XcursorLibraryLoadCursor(name)`); when no name resolves
  or libXcursor.so.1 is missing, the X core font shape is used (upstream: the theme's left_ptr). `DesktopFacts()` `cursor_arrow` /
  `cursor_ibeam` report the path. Upstream's portal cursor theme/size is Wayland-only and not read here.
- Tests: `dbus/*` and `cursor-theme/*` run on macOS against an in-process fake bus; real buses, portals, PRIMARY and themes are
  `desktop/*` tests that skip off Linux.

### 3.11 Input methods: XIM and IBus
Portable tests cover the protocols and state machines against fake peers.

**Choice.** Upstream talks XIM on X11 (on-the-spot = PreeditCallbacks, spot location from the input handler, a new IC per focus-in)
and text-input-v3 on Wayland. IBus (ibus-x11) and Fcitx5 both serve XIM via `XMODIFIERS=@im=ibus|fcitx`, so XIM is the default.
IBus over D-Bus is the fallback: GTK/Qt use it, it carries UTF-8 instead of COMPOUND_TEXT, and Fcitx5's ibus frontend serves it.
`GPX_LINUX_IME`: `auto` (default: XIM if an XIM server runs, else IBus if reachable, else none), `xim`, `ibus`, `off`.
`DesktopFacts()` `input_method` reports path and state (e.g. "xim @server=ibus: ready (style 0x402, COMPOUND_TEXT)" or
"none: xim: no XIM server registered …; ibus: …").

**Flow (`Input/Ime/ImeController.cs`).** Every key press/release of a focused window goes to the input method first
(`X11Window.HandleKey` → `X11ImeManager.OfferKey`). Unconsumed keys come back (XIM_FORWARD_EVENT / ProcessKeyEvent → false / IBus
ForwardKeyEvent) and take the normal path (`HandleKeyCore`). Preedit → `ReplaceAndMarkTextInRange(null, text, caret)` (code points →
UTF-16); empty preedit / PREEDIT_DONE / HidePreeditText remove the marked text; commit → `ReplaceTextInRange(null, text)`. Focus loss
mid-composition resets the IM and deletes the marked text (IBus preedit mode COMMIT commits instead); a mouse press resets and keeps
the text unmarked (as upstream). Candidate window: the caret rectangle (start of marked text, else the selection's right edge) from
`BoundsForRange` in device px, sent when it changes: XIM SET_IC_VALUES spotLocation(x, bottom) window-relative, IBus
SetCursorLocation(x, y, 0, h) in root coordinates. Keys are handled locally while the context is not ready, the window lacks FocusIn,
or the IM server is gone (keys in flight when a server dies are lost, as upstream).

**XIM client** (`XimProtocol.cs`, `XimClient.cs`, `CompoundText.cs`, `X11Ime.cs`; from the X11 Input Method Protocol spec): server from
root property XIM_SERVERS + the owner of `@server=<name>` (first listed when XMODIFIERS names none); X transport 0.2 (`_XIM_XCONNECT`,
private InputOnly comm window; ≤ 20-byte messages as ClientMessages, longer ones through a property; `_XIM_MOREDATA` reassembled);
DestroyNotify of the server window marks the engine dead. Handshake CONNECT (little-endian, 1.0, no auth) → OPEN("C") →
ENCODING_NEGOTIATION(COMPOUND_TEXT) → GET_IM_VALUES(queryInputStyle) → PreeditCallbacks|StatusNothing when offered. Per window
CREATE_IC, SET/UNSET_IC_FOCUS, FORWARD_EVENT (static flow; sync flag where SET_EVENT_MASK asks), PREEDIT_START/DRAW (incremental
edits)/CARET/DONE, COMMIT, SYNC, RESET_IC, DESTROY_IC, DISCONNECT. COMPOUND_TEXT decoding: ASCII/ISO 8859, JIS X 0201, GB 2312, JIS X
0208, KS C 5601 (via EUC code pages), UTF-8 and extended segments. Legacy encodings use glibc's `iconv`.
Minimal distributions need the matching gconv modules for those encodings. Missing converters give U+FFFD.
Not done: XIM authentication, dynamic event flow
(REGISTER_TRIGGERKEYS recorded only), status callbacks, string conversion, preedit feedback styles (the core underlines marked text),
IM switching while running, reconnecting after the XIM server restarts (typing continues without an input method, as upstream).

**IBus engine** (`IBusEngine.cs`): private bus from `IBUS_ADDRESS` or `$XDG_CONFIG_HOME/ibus/bus/<machine-id>-<host>-<display>`, where `<display>` is `WAYLAND_DISPLAY` when set (as ibus_get_socket_path; on GNOME Wayland ibus-daemon writes only that file, so XWayland clients need it), else the `DISPLAY` number (stale
daemon pid ignored), else `org.freedesktop.portal.IBus` on the session bus. Per window CreateInputContext("gpx") →
SetCapabilities(PREEDIT_TEXT|FOCUS) + one match rule; FocusIn/FocusOut/Reset/SetCursorLocation fire-and-forget; ProcessKeyEvent(keysym,
X keycode − 8, state | 1<<30 on release) pipelined, replies delivered in wire order with the signals (`DBusConnection.CallWithCallback`),
so a CommitText sent before a "not handled" reply lands first; no reply within 3 s → the key passes through. Signals: CommitText,
UpdatePreeditText(+WithMode), Show/HidePreeditText, ForwardKeyEvent; DeleteSurroundingText ignored. Contexts are destroyed with their
window.

Tests: `ime/*` (20 portable against fake peers, 2 Linux-only live). Still open: scale 2, focus changes during composition, XIM
property transfer and COMPOUND_TEXT across real servers, Chinese punctuation, Korean passthrough ordering, KDE/Fcitx5, the trimmed
Native AOT code-pages path and round-trip latency. Native Wayland preedit and commit: [Wayland input](WAYLAND-BACKEND.md).

### 3.12 System services: open_with_system, display changes, power mode, dispatcher
- **OpenWithSystem** (as upstream): `xdg-open` with the path as its only argument (no shell), stdio inherited, `DISPLAY` = this
  platform's X display, run and awaited on a thread-pool thread; a missing program or non-zero exit is logged, never thrown. No OpenURI
  portal (nor upstream). Tests replace the `OpenLauncher` seam. Not handled (as upstream): a path starting with `-` reaches xdg-open as
  an option.
- **OnDisplaysChange**: on first registration Gpx selects RandR screen, CRTC and output notifications on every root (`XRRSelectInput`,
  mask 7). RRScreenChangeNotify / RRNotify mark displays dirty (a screen change also runs `XRRUpdateConfiguration`); after the event
  batch the callbacks run once on the UI thread and the core diffs the live `Displays` into `App.ObserveDisplays`. **Deliberate
  difference:** upstream X11 reports changes only when the display connection is replaced, so a monitor plugged in later is not
  reported there. Without RandR nothing is reported. Tests send RandR events to our own window and change no display setting.
- **PowerMode / OnPowerModeChange** (as upstream power.rs): power-profiles-daemon on the **system** bus (`DBUS_SYSTEM_BUS_ADDRESS`, else
  `unix:path=/var/run/dbus/system_bus_socket`), connected in the background on the first `OnPowerModeChange`. Watches
  `org.freedesktop.UPower.PowerProfiles` (daemon ≥ 0.20) then `net.hadess.PowerProfiles`; match rules before the first read; every
  PropertiesChanged or NameOwnerChanged re-reads `ActiveProfile` (no cache), first answer wins. `power-saver` = LowPower, `balanced` =
  Balanced, `performance` = HighPower, anything else, no daemon or a closed bus = Unknown. Callbacks run on the UI thread only on a
  change; without a system bus the reason is in `DesktopFacts()` `power_mode`. Read-only (AddMatch/RemoveMatch, Properties.Get). Not
  ported: login1 PrepareForSleep (Gpx has no sleep/wake API).
- **Dispatcher**: main-thread work runs FIFO per enqueuing thread; work queued during a turn runs next turn; DispatchAfter never fires
  early; Dispose cancels timers. Releasing the owning entity cancels a task (Gpx timers and `BackgroundExecutor.Run` cancel their await;
  awaits that ignore `SpawnToken` never resume). Background work runs on the .NET thread pool (`BackgroundExecutor`), not dedicated
  worker threads. Tests: `x2/` groups `dispatcher/*` (no X server) and `executor/*` (live platform).

## 6. Desktop verification

Linux examples call `Gpx.Platform.Linux.Testing.LinuxWindowSimulation` with the `Gpx.Window` they opened (`IPlatformWindow` and `LinuxPlatform.LastOpenedPlatformWindow` are internal). Workbench reads draw counts and device-pixel sizes. Kit Gallery sends synthetic events to its own window and inserts text through the focused input handler, on the window's UI thread. Synthetic input does not test the compositor, X server or system input method. See [Platforms](PLATFORMS.md#linux) for the desktops and open items.
