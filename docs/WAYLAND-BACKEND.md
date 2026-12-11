# Wayland backend (Gpx.Platform.Linux.Wayland) design and parity inventory

The backend follows the public behavior of `crates/gpui_linux` in Zed at `7c643f4538453dab53a963456a0eed06f12fc8c2`. Related guides cover [Linux X11](LINUX-BACKEND.md), [wgpu](WGPU.md), [window chrome](WINDOW-CHROME.md) and [accessibility](ACCESSIBILITY.md).

## 1. Scope and test environment

`Gpx.Platform.Linux` includes a native Wayland client and an X11 client; both use the shared Linux text and desktop services. Testing used NixOS with GNOME Shell 50.4, Mutter 50.5, Intel UHD 630 Vulkan (`anv`) and Wayland 1.26.0, plus headless Sway 1.12; the "Advertised on Mutter 50.5" columns in section 4 come from that setup. [Platforms](PLATFORMS.md#linux) lists what was tested and the open items.

## 2. Backend selection and display connections

Backend selection mirrors upstream `display_connection.rs` (`select_backend`) and `platform.rs`, controlled by `GPX_LINUX_BACKEND` (`auto`, `wayland` or `x11`; default `auto`):

1. `wayland`: connect to Wayland only. Fail with an actionable error if neither `WAYLAND_SOCKET` nor `WAYLAND_DISPLAY` is available or `libwayland-client.so.0` cannot load.
2. `x11`: connect to X11 only via the display name passed to `LinuxPlatform` or `DISPLAY`; never touch Wayland.
3. `auto` (default, or unset): a display name passed to `LinuxPlatform` selects X11. Otherwise, if `WAYLAND_SOCKET` holds a non-negative fd or `WAYLAND_DISPLAY` is non-empty, and `libwayland-client.so.0` loads, select Wayland; else a non-empty `DISPLAY` selects X11; else throw `InvalidOperationException` naming `WAYLAND_DISPLAY`, `WAYLAND_SOCKET`, `libwayland-client.so.0` and `DISPLAY`.

Connection rules match `libwayland-client` and upstream `client.rs`:

- A non-negative integer `WAYLAND_SOCKET` fd is marked `FD_CLOEXEC`, removed from the environment (children do not inherit it) and connected with `wl_display_connect_to_fd`.
- Otherwise `WAYLAND_DISPLAY` (absolute path as given, relative name under `XDG_RUNTIME_DIR`) is connected via `wl_display_connect`.
- Startup `XDG_ACTIVATION_TOKEN` is read once at platform creation and removed from the environment.

With `WAYLAND_DISPLAY` set and `DISPLAY` unset, the backend never calls `XOpenDisplay`. Optional libraries can still map libX11, as SVG rendering does through librsvg and libcairo (see [Platforms](PLATFORMS.md#linux)). `IPlatform.Name` is `"linux-wayland"` under Wayland and `"linux-x11"` under X11.

## 3. Architecture and Native AOT interop

All Wayland code lives under `src/Gpx.Platform.Linux/Wayland/`, is `[SupportedOSPlatform("linux")]` and uses no runtime reflection or dynamic code generation.

```
Gpx core (IPlatform / IPlatformWindow / IPlatformTextSystem / IRendererFactory)
src/Gpx.Platform.Linux
  LinuxPlatform                 Selects Wayland or X11 backend; owns shared Linux services
  Wayland/
    WaylandBackend.cs           ILinuxBackend entry point; connection, seat and window lifecycle
    WaylandBackend.Platform.cs  Platform event loop, clipboard, system launches, shutdown
  Wayland/Interop/
    WaylandNative.cs            NativeLibrary resolver (GPX_WAYLAND_CLIENT_LIB, GPX_WAYLAND_CURSOR_LIB, sonames);
                                fixed-signature P/Invokes (no C variadics; wl_proxy_marshal_array_flags)
    WlTypes.cs                  Native structs, the 8-byte wl_argument union, WlFixed helpers
    WaylandInterfaces.cs        Unmanaged wl_interface / wl_message tables (NativeMemory.AllocZeroed)
    WaylandOpcodes.cs           Request and event opcodes for the bound protocols
  Wayland/Core/
    WaylandProxy.cs             Proxy handle wrapper, typed marshal helpers, deterministic GCHandle cleanup
    WaylandDispatch.cs          Single [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])] event dispatcher
    WaylandGlobals.cs           Registry binding with version clamping, capability flags, global_remove
    WaylandSerialTracker.cs     Latest serial per kind + latest press serial and focused surface
    WaylandConnection.cs        Display lifecycle, initial roundtrip, xdg_wm_base ping/pong, race-free poll() loop
    WaylandDisplayRegistry.cs   wl_output + zxdg_output_v1 accumulation, atomic commit on done, OnDisplaysChanged
  Wayland/Windowing/
    WaylandWindow.cs            IPlatformWindow for Normal, Floating, Dialog, PopUp and AnchoredPopup
    WaylandWindow.Shell.cs      xdg-shell roles, configure events, geometry, output scaling
    WaylandWindowState.cs       Configure state, buffer geometry, popup position, child windows
    WaylandFrameLoop.cs         wl_surface.frame pacing + 60 Hz retry fallback state machine
    WaylandSoftwareRenderer.cs  Labelled CPU fallback over memfd_create + wl_shm_pool + double-buffered wl_buffer
    WaylandSystemBell.cs        xdg_system_bell_v1 when available
  Wayland/Input/
    WaylandSeat.cs              wl_seat capabilities; coordinates seat input objects
    WaylandKeyboard.cs          wl_keyboard, xkbcommon keymap/state/compose, timerfd key repeat
    WaylandPointer.cs           wl_pointer, click counting, scroll accumulation
    WaylandPinch.cs             Pointer gesture pinch dispatch
    WaylandCursor.cs            wp_cursor_shape_device_v1, else libwayland-cursor wl_shm fallback
    WaylandActivation.cs        xdg_activation_v1 tokens for windows and external launches
    WaylandClipboard.cs         wl_data_device + zwp_primary_selection_device_v1 pipe I/O, self-MIME short-circuit
    WaylandDnd.cs               wl_data_device text/uri-list drop target
    WaylandTransfer.cs          Data offers and pipe I/O shared by clipboard and drag-and-drop
    WaylandTextInput.cs         zwp_text_input_v3 enable/disable, cursor rectangle, preedit/commit/done
src/Gpx.Renderer.Wgpu
  WgpuRenderer                  PlatformSurface(SurfaceKind.WaylandSurface, wl_display*, wl_surface*)
                                -> WGPUSurfaceSourceWaylandSurface over Vulkan WSI
```

Shared with X11: `LinuxDispatcher` (eventfd wakeup, polled in `WaylandConnection.PollOnce`), `Text/LinuxTextSystem` (fontconfig, FreeType, HarfBuzz, UAX #9 bidi), `Imaging/*` (PNG, JPEG, GIF, WebP, librsvg SVG), `DBus/*` (FileChooser, Settings color-scheme, PowerProfiles), `Accessibility/AtspiBridge` (attached via `WaylandAtspiHost`, screen origin (0, 0)), `Input/X11InputMapping` (unshifted punctuation), `Input/X11Compose` (compose table, dead keys) and `XdgOpen` (passes `WAYLAND_DISPLAY` and optional `XDG_ACTIVATION_TOKEN` to xdg-open).

### 3.1 Native AOT marshalling rules

The variadic `wl_proxy_marshal_flags` functions are unsafe across x86_64 and arm64 calling conventions, so GPUI.NET calls `wl_proxy_marshal_array_flags` (Wayland 1.20+) with stack-allocated `WlArgument` arrays, and `wl_proxy_add_dispatcher` with one static `[UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]` function pointer.

`WlArgument` is `[StructLayout(LayoutKind.Explicit, Size = 8)]` over `int i`, `uint u`, `int f` (`wl_fixed_t` 24.8), `byte* s`, `nint o`, `uint n`, `WlArray* a` and `int h` (fd). The `wl_interface` and `wl_message` tables are built once in unmanaged memory (`NativeMemory.AllocZeroed`) with the exact XML signature strings (`i`, `u`, `f`, `s`, `?s`, `o`, `?o`, `n`, `a`, `h`, version prefixes such as `2`), because `libwayland-client` parses them to encode payloads and pass fds via `SCM_RIGHTS`.

### 3.2 Race-free event loop

`WaylandConnection.PollOnce` uses the `libwayland-client` prepare-read sequence with `LinuxDispatcher.WakeFd` and a `timerfd` for key repeat and frame retries:

1. Call `wl_display_dispatch_pending` until no queued events remain.
2. Drain `LinuxDispatcher` main-thread work.
3. Loop `wl_display_prepare_read`; on `-1`, call `wl_display_dispatch_pending` and retry.
4. Call `wl_display_flush`. On `EAGAIN`, add `POLLOUT` on the Wayland fd.
5. `poll()` the Wayland fd, dispatcher `eventfd`, repeat/retry `timerfd` and active non-blocking clipboard write pipes.
6. If the Wayland fd is readable, `wl_display_read_events` then `wl_display_dispatch_pending`; otherwise `wl_display_cancel_read`.

### 3.3 Required Wayland object destruction order

Destroying a parent before its dependent role objects is a fatal protocol error. `WaylandWindow.Dispose` follows upstream `wayland/window.rs`:

1. Stop frame scheduling and dispose the `WgpuRenderer` or `WaylandSoftwareRenderer` (Vulkan swapchain objects reference `wl_surface` and `wl_display`).
2. Destroy `zxdg_toplevel_decoration_v1` (if bound).
3. Destroy `xdg_dialog_v1` (if bound) before `xdg_toplevel`, so the compositor clears modal state.
4. Destroy the role object (`xdg_toplevel` or `xdg_popup`).
5. Destroy `xdg_surface`.
6. Destroy `wp_fractional_scale_v1` and `wp_viewport` (if bound).
7. Destroy `wl_surface` last.

Closing a parent window first closes its tracked child dialogs and popups.

## 4. Upstream Zed Wayland parity inventory

This covers every capability in Zed `7c643f45` across the eight files in `crates/gpui_linux/src/linux/wayland/` (`client.rs`, `window.rs`, `clipboard.rs`, `cursor.rs`, `display.rs`, `layer_shell.rs`, `popup.rs`, `serial.rs`), plus `wayland.rs`, `display_connection.rs`, `platform.rs` and `xdg_desktop_portal.rs`.

### 4.1 Required core protocols

| Protocol | Upstream version range | Upstream source | GPUI.NET class and behavior |
|---|---|---|---|
| `wl_display`, `wl_registry`, `wl_callback` | v1 | `client.rs`, `window.rs` | `WaylandConnection`, `WaylandGlobals`, `WaylandFrameLoop`. Initial roundtrip, dynamic `global` and `global_remove`, `wl_surface.frame` pacing. |
| `wl_compositor`, `wl_surface`, `wl_region` | v4 to v6 | `client.rs`, `window.rs` | `WaylandWindow`. Surface creation, `enter`/`leave` output tracking, `set_buffer_scale`, `preferred_buffer_scale` (v6, when fractional scale is absent), `set_opaque_region`, `set_input_region`, `commit`. |
| `wl_shm`, `wl_shm_pool`, `wl_buffer` | v1 to v2 | `client.rs`, `cursor.rs` | `WaylandCursor` (SHM fallback via `libwayland-cursor`) and `WaylandSoftwareRenderer` (double-buffered `WL_SHM_FORMAT_ARGB8888` / `XRGB8888`). |
| `wl_seat`, `wl_pointer`, `wl_keyboard` | v5 to v9 (clamp to 9; Mutter offers v10) | `client.rs`, `serial.rs` | `WaylandSeat`. v5 guarantees `wl_pointer.frame`. `wl_pointer`: enter/leave/motion/button (`BTN_LEFT`..`BTN_BACK`), `axis`, `axis_source`, `axis_discrete`, `axis_value120` (v8), `frame`; `wl_keyboard`: `keymap` (XKB v1 fd), `repeat_info`, `enter`/`leave`, `modifiers`, `key` (`evdev + 8`). |
| `wl_output` | v2 to v4 | `client.rs`, `display.rs` | `WaylandDisplayRegistry`. Accumulates `geometry`, `mode` (`Current`, size, mHz refresh), `scale`, `name`/`description` (v4); commits on `done`; releases on `global_remove` (v3+) and fires `OnDisplaysChanged`. |
| `xdg_wm_base`, `xdg_surface`, `xdg_toplevel` | v1 to v6 (clamp to 6; Mutter offers v7) | `client.rs`, `window.rs` | `ping`/`pong`; `configure`/`ack_configure`, `set_window_geometry`, title, `app_id`, `set_parent`, `set_min_size`, `set_max_size` (clamped to the GPU max texture size), maximize, fullscreen, minimize, `move`, `resize`, `show_window_menu`, states (`maximized`, `fullscreen`, `resizing`, `tiled_*` v2, `suspended` v6 for `WindowVisibility`), `wm_capabilities` (v5, `WindowControls`), `close` (`OnShouldClose` veto). |
| `xdg_popup`, `xdg_positioner` | v1 to v6 (reposition since v3) | `window.rs`, `popup.rs` | `WindowKind.AnchoredPopup`: `PopupAnchor`, `PopupGravity`, `PopupConstraintAdjustment`, `Offset`; `AnchorRect` clamped to at least 1x1 inside the parent geometry; optional `grab` with the latest press serial; `reposition` on resize after the first configure; closes on `popup_done`. |
| `wl_data_device_manager`, `wl_data_device`, `wl_data_source`, `wl_data_offer` | v3 | `client.rs`, `clipboard.rs` | `WaylandClipboard`, `WaylandDnd`. Selection over Unix pipes, self-MIME (`pid/<pid>`) fast path, `text/uri-list` drops with a stale-read generation counter (`DragState`). |

### 4.2 Extension protocols used when advertised

The backend binds each extension only when advertised, so a missing one turns off a feature instead of failing startup.

| Protocol | Upstream version | Advertised on Mutter 50.5 | Upstream source | GPUI.NET behavior |
|---|---|---|---|---|
| `wp_fractional_scale_manager_v1`, `wp_fractional_scale_v1` | v1 | Yes (v1) | `client.rs`, `window.rs` | Primary HiDPI source: `preferred_scale / 120.0`; overrides `preferred_buffer_scale` and `wl_output.scale`. |
| `wp_viewporter`, `wp_viewport` | v1 | Yes (v1) | `client.rs`, `window.rs` | With fractional scaling, `set_destination(logicalWidth, logicalHeight)` gives the exact logical extent of fractional buffers. |
| `wp_cursor_shape_manager_v1`, `wp_cursor_shape_device_v1` | v1 (Mutter offers v2) | Yes (v2) | `client.rs`, `wayland.rs` | Preferred cursor path: all 21 `CursorStyle` values → `set_shape(enterSerial, shape)`; `libwayland-cursor` SHM only when absent. |
| `zxdg_output_manager_v1`, `zxdg_output_v1` | Not used by Zed (GPUI.NET addition) | Yes (v3) | N/A (`wl_output` in Zed) | `logical_position`, `logical_size`, `name`, `description` for exact multi-monitor bounds under fractional scaling. |
| `zxdg_decoration_manager_v1`, `zxdg_toplevel_decoration_v1` | v1 | No (absent) | `client.rs`, `window.rs` | Negotiates server- vs client-side decorations (KWin, Sway, Hyprland). Absent (Mutter): `Decorations.Client(tiling)`; windows draw their own frame. |
| `xdg_wm_dialog_v1`, `xdg_dialog_v1` | v1 | Yes (v1) | `client.rs`, `window.rs` | `WindowKind.Dialog` toplevels get `set_modal()`; the parent drops pointer/keyboard/IME input while the dialog is open. |
| `xdg_activation_v1`, `xdg_activation_token_v1` | v1 | Yes (v1) | `client.rs`, `window.rs`, `serial.rs` | Consumes startup `XDG_ACTIVATION_TOKEN` on the first toplevel; requests tokens with `(serial, seat, requesting_surface)` for `Activate()`, `OpenUrl()`, `RevealPath()`. |
| `zwp_primary_selection_device_manager_v1` (`device`, `source`, `offer`) | v1 | Yes (v1) | `client.rs`, `clipboard.rs` | PRIMARY (`ReadPrimaryText`, `WritePrimaryText`, `ReadFromPrimary`, `WriteToPrimary`) with the clipboard's serial-gated pipe and self-MIME design. |
| `zwp_text_input_manager_v3`, `zwp_text_input_v3` | v1 (Mutter offers v2) | Yes (v2) | `client.rs`, `window.rs` | IME. `enter` enables (`ContentHint.None` / `ContentPurpose.Normal`) and sends `set_cursor_rectangle` + `commit`; `leave` disables; `preedit_string` + `done` → `ReplaceAndMarkTextInRange`; `commit_string`: 1-byte ASCII via `KeyDownEvent` (as upstream, for keymaps/vim), longer text → `ReplaceTextInRange`; a mouse press mid-composition does `disable` + `enable` + `UnmarkText`. |
| `xdg_system_bell_v1` | v1 | Yes (v1) | `client.rs`, `window.rs` | `IPlatformWindow.PlaySystemBell()` → `ring(surface)` on toplevels. |
| `zwp_pointer_gestures_v1`, `zwp_pointer_gesture_pinch_v1` | v1 to v3 | Yes (v3) | `client.rs` | Trackpad pinch (`begin`, `update` scale delta, `end`) → `PinchEvent` with `TouchPhase`. |
| `zwp_linux_dmabuf_v1`, `zwp_linux_dmabuf_feedback_v1` | v4 (Mutter offers v5) | Yes (v5) | `client.rs`, `platform.rs` | Upstream passes the `main_device` PCI vendor/device as a wgpu hint. Optional (single-GPU hosts pick the GPU automatically). |
| `zxdg_exporter_v2` | Via `ashpd` | Yes (v1) | `client.rs` (`window_identifier`) | `wayland:<handle>` parent for `org.freedesktop.portal.FileChooser`; unexported, an empty parent string (valid per the portal spec). |

### 4.3 Explicitly optional or out-of-scope compositor protocols

| Protocol | Advertised on Mutter 50.5 | Upstream source | GPUI.NET support |
|---|---|---|---|
| `zwlr_layer_shell_v1`, `zwlr_layer_surface_v1` | **No (absent)** | `layer_shell.rs`, `window.rs`, `client.rs` | **Out of scope** on every compositor. wlroots-only (Sway, Hyprland, River) panels and wallpapers; no `WindowKind.LayerShell` API. |
| `ext_background_effect_manager_v1` | **No (absent)** | `client.rs`, `window.rs` | **Optional.** Blur regions (KDE Plasma 6.7+). Without it `WindowBackgroundAppearance.Blurred` falls back to transparent/opaque. |
| `org_kde_kwin_blur_manager` | **No (absent)** | `client.rs`, `window.rs` | **Optional.** Deprecated KDE-only blur protocol. |
| `gtk_shell1` | Yes (v7) | Not used | **Out of scope.** GNOME/GTK private protocol; neither upstream nor GPUI.NET binds it. |

### 4.4 Detailed behavioral inventory by subsystem

1. **Serial tracking (`serial.rs` → `WaylandSerialTracker`):** five kinds (`DataDevice`, `InputMethod`, `MouseEnter`, `MousePress`, `KeyPress`). Only `KeyPress` and `MousePress` update `latest_press` (with the focused `wl_surface`), because compositors reject selections, popup grabs, moves and activation tokens given release or enter serials. Arrival order wins over numeric comparison (32-bit rollover), and `0` is valid once received.
2. **Keyboard and compose (`client.rs`, `platform.rs` → `WaylandSeat`):** the `keymap` fd (`XKB_KEYMAP_FORMAT_TEXT_V1`) is read and compiled with `xkb_keymap_new_from_string` (`XKB_CONTEXT_NO_DEFAULT_INCLUDES`); `keycode = key + 8`; `modifiers` updates modifiers and capslock and fires `OnKeyboardLayoutChange` when the layout name changes. Repeat uses `repeat_info` (default 16 chars/s, 500 ms delay; rate 0 disables) on a `timerfd` armed on press and disarmed on release or `leave`. Dead keys use `xkbcommon` compose (`LC_CTYPE`, fallback `C`) when `zwp_text_input_v3` is not composing. **Deliberate GPUI.NET contract match:** shifted punctuation reports the unshifted key name with `Modifiers.Shift = true` and the shifted character in `KeyChar` (via `X11InputMapping`), unlike upstream Linux.
3. **Pointer and scroll (`client.rs` → `WaylandSeat`):** `enter` synthesizes a `MouseMoveEvent` at the entry point (Wayland sends no `motion` until the pointer moves). Clicks count within 400 ms and 5 px (GTK defaults); `first_mouse` is set on the first press after keyboard enter without prior motion. Buttons: `0x110` Left, `0x111` Right, `0x112` Middle, `0x113`/`0x116` Back, `0x114`/`0x115` Forward. Scroll accumulates per `frame`: `axis_value120` (`value120 / 120.0 * 3.0` lines) and `axis_discrete` (`discrete * 3.0` lines) give line deltas; non-wheel `axis` (`AxisSource != Wheel`) gives pixel-precise deltas (Shift maps vertical to horizontal, sign negated).
4. **Cursors (`cursor.rs`, `wayland.rs` → `WaylandCursor`):** without cursor-shape, `libwayland-cursor.so.0` (`wl_cursor_theme_load`, `wl_cursor_theme_get_cursor`, `wl_cursor_image_get_buffer`) loads the upstream name fallback lists onto a dedicated cursor `wl_surface` with `set_buffer_scale` and `wl_pointer.set_cursor(enterSerial, surface, hotX / scale, hotY / scale)`. Parents blocked by a modal dialog force `CursorStyle.Arrow`. Hiding sets `set_cursor(enterSerial, null, 0, 0)` and restores on motion or focus loss.
5. **Clipboard, PRIMARY and drag-and-drop (`clipboard.rs`, `client.rs` → `WaylandClipboard`, `WaylandDnd`):** offers `text/plain;charset=utf-8`, `UTF8_STRING`, `text/plain` and `pid/<pid>`. Reads check `pid/<pid>` first and return the in-process `ClipboardItem`; external reads use a non-blocking pipe, `offer.receive(mime, writeFd)`, a flush and a 4-second per-chunk timeout, normalize `\r\n` to `\n`, and support `ClipboardEntry.Image` (`image/png`, `image/jpeg`, `image/webp`, `image/gif`). Outgoing `send(mime, fd)` writes in non-blocking chunks on the event loop, so large writes never deadlock. Drops accept `text/uri-list` with `DndAction.Copy`, read URIs off the UI thread with a generation counter (stale reads after `leave`/`drop` are discarded) and emit `FileDropEvent` (`Entered`, `Pending`, `Submit`, `Exited`). The core has no app-initiated OS drag API, so `start_drag` stays internal, as on X11.
6. **Desktop portals and power (`xdg_desktop_portal.rs`, `platform.rs`):** the managed D-Bus client (`DBus/*`) serves `org.freedesktop.portal.Settings` (`color-scheme`), `org.freedesktop.portal.FileChooser` (`OpenFile`/`SaveFile`), `org.freedesktop.UPower.PowerProfiles` (`PowerMode`) and `AtspiBridge`. Under Wayland, Settings also reads `org.gnome.desktop.interface` `cursor-theme` and `cursor-size` for the `libwayland-cursor` fallback.

## 5. Compositor capabilities

GNOME Mutter 50.5 advertises 40 globals. It lacks `zxdg_decoration_manager_v1` (windows draw their own frame), both blur protocols (`Blurred` falls back) and `zwlr_layer_shell_v1` (out of scope everywhere); see 4.2 and 4.3.

## 6. Architectural differences versus X11, macOS, and Windows

These follow from the Wayland protocol and match upstream Zed `7c643f45`:

| Area | X11 / macOS / Windows | Native Wayland (upstream Zed and GPUI.NET) |
|---|---|---|
| Global window position | `ScreenBounds` origin, `SetScreenPosition`, `WindowOptions.Bounds.Origin` work. | No global coordinates. `ScreenBounds` has origin `(0, 0)` with `ContentSize`; `SetScreenPosition` is a no-op; `WindowOptions.Bounds` applies size only; `WaylandAtspiHost.ClientOriginOnScreen()` returns `(0, 0)`. |
| Window decorations | Server-drawn by default (WM, AppKit, DWM). | Negotiated via `zxdg_decoration_manager_v1`. On Mutter `Decorations` reports `Decorations.Client(tiling)` even when `WindowOptions.Decorations == WindowDecorations.Server`. |
| `WindowKind.AnchoredPopup` | Throws `PopupNotSupportedException` (apps fall back to in-window `Ui.Anchored`). | **Natively supported** via `xdg_popup` and `xdg_positioner` (section 4.1). |
| Clipboard and PRIMARY access | Readable and settable without an input serial. | Claiming a selection needs a focused window and a `KeyPress` or `MousePress` serial; reading external offers needs focus and uses a Unix pipe with a 4-second timeout. |
| Window icon (`WindowOptions.Icon`) | X11 sets `_NET_WM_ICON`; Windows sets `WM_SETICON`. | No per-window icon request; desktops resolve icons from `xdg_toplevel.set_app_id` and `.desktop` files. Ignored, as on macOS. |
| Window activation and focus | X11 can call `XSetInputFocus`; macOS/Windows can raise windows. | No focus stealing. `Activate()` requests an `xdg_activation_v1` token (latest press serial and surface when available) and calls `activate(token, surface)`. |
| Frame pacing | X11 uses a timer at the RandR refresh rate (`GPX_FRAME_HZ` overrides); macOS uses `CVDisplayLink`. | `wl_surface.frame` callbacks follow the compositor's refresh; a 60 Hz retry timer runs only after a throttled frame or failed presentation. Idle windows draw zero frames. |
| Keyboard repeat | X11 uses server `XkbSetDetectableAutoRepeat` events. | Client-side repeat from `repeat_info(rate, delay)` on a `timerfd`, cancelled on release or `leave`. |
| Input methods (IME) | X11 XIM or IBus over D-Bus; Windows IMM32; macOS `NSTextInputClient`. | `zwp_text_input_v3`, plus `xkbcommon` compose for dead keys when it is inactive. |
| Window visibility | macOS occlusion state; X11 `_NET_WM_STATE_HIDDEN`. | `xdg_toplevel` v6 `suspended` → `WindowVisibility.Hidden`, else `Visible`. |

## 7. Rendering and presentation design

### 7.1 GPU path (`wgpu-native` on Vulkan)

`SurfaceKind.WaylandSurface` (`src/Gpx/Platform/Renderer.cs`) becomes `WGPUSurfaceSourceWaylandSurface` with `Display = Handle0` (`wl_display*`) and `Surface = Handle1` (`wl_surface*`) in `src/Gpx.Renderer.Wgpu/WgpuRenderer.cs`. `WaylandWindow` adds three requirements:

1. **Pre-configure gate:** until the first `xdg_surface.configure` is acked and `set_window_geometry` sent, `IPresentGatedRenderer.PresentPrecondition` (`src/Gpx/Platform/Renderer.cs`) blocks `wgpuSurfaceConfigure` and frame acquisition, also while the logical size is zero, avoiding `wgpu-native` fatal configure aborts.
2. **Fractional scale and `wp_viewport`:** device size is `round(logicalSize * scaleFactor)`, clamped to at least 1x1 and `max_texture_size`. With `wp_viewporter`, `set_destination(logicalWidth, logicalHeight)` is updated on every resize or scale change, avoiding integer `set_buffer_scale` rounding. Without `wp_fractional_scale_manager_v1`, `set_buffer_scale` gets the integer `preferred_buffer_scale` or primary `wl_output.scale`.
3. **Opaque region and alpha mode:** with `Decorations == Server` and an opaque `WindowBackground`, `set_opaque_region` covers the window geometry so the compositor skips blending. With client decorations (always on Mutter 50.5) or a non-opaque background, `set_opaque_region(null)` keeps rounded corners, shadows and transparency correct; `WgpuRenderer` picks a transparent alpha mode (`PreMultiplied` or `PostMultiplied`) when the window requests transparency.

### 7.2 Software fallback path (`WaylandSoftwareRenderer`)

With `GPX_RENDERER=software`, or no Vulkan adapter/surface, `WaylandWindow` uses `WaylandSoftwareRenderer` (`IsSoftware = true`, `"software-wayland"`), like `X11SoftwareRenderer`:

- Double-buffered shared memory from `memfd_create("gpx-wl-shm", MFD_CLOEXEC)` (unlinked `shm_open` on `ENOSYS`), sized with `ftruncate`, mapped with `mmap`.
- A `wl_shm_pool` with two `wl_buffer`s (`WL_SHM_FORMAT_ARGB8888` when transparent/CSD, `XRGB8888` when opaque); `wl_buffer.release` tracking means a buffer the compositor still reads is never overwritten.
- Each `Scene` goes through `SoftwareRaster`, straight RGBA8 → premultiplied ARGB8888/XRGB8888, then `attach(buffer, 0, 0)`, `damage_buffer(0, 0, width, height)` and commit. `CaptureFrame()` returns straight-alpha RGBA8 from the last buffer (or `WgpuRenderer.Capture()` on the GPU path).

### 7.3 Frame pacing state machine (`WaylandFrameLoop`)

`WaylandFrameLoop` implements the eight-state machine from upstream `wayland/window.rs`:

- `Unconfigured`: before the first `xdg_surface.configure`; `RequestFrame()` is ignored until the initial configure runs the first frame.
- `Ticking`: inside `OnRequestFrame`; a re-entrant `RequestFrame()` moves to `RescheduleRequested`.
- `AwaitingCallback`: as many presented frames as `Depth` allows are waiting for their `wl_callback.done`; the next frame starts
  when one arrives. Every presented frame carries its own `wl_surface.frame` callback.
- `Scheduled`: `RequestFrame()` while `Parked`; wakes the event loop on the next turn without a timer.
- `PresentationFailed` / `RetryScheduled`: no new buffer was attached, so no frame callback is guaranteed; a 60 Hz (`16.667 ms`) retry tick is scheduled.
- `Parked`: idle; zero callbacks, timers and draws.

`Depth` is 1 or 2, chosen per window by `WaylandFramePacing`; the software renderer always uses 1 because it has two
`wl_buffer`s and the compositor holds the one it shows. Upstream GPUI uses 1: a frame starts only after the compositor has shown
the previous one, which gives the lowest latency. On Mutter 50 with Mesa 26.2 `done` arrives 5-11 ms after vblank, so a frame
whose CPU and GPU work does not fit in what is left of the refresh misses the next latch. That happens on a UHD 630 at the
default clocks (about 7 ms of GPU work at the GPU's 350 MHz floor plus the CPU at 1.1-1.6 GHz): scrolling the bench app at depth
1 showed 45.6 displayed frames per second. Depth 2 starts the next frame while the previous one waits for the latch and showed
59.6, but every frame then reaches the screen about one refresh later (42.8 ms sample-to-photon instead of 33.6).

So the controller starts at 1 and goes to 2 only after 6 missed latches among the last 60 continuous frames. A frame whose own
CPU time exceeds the refresh (a collection, a page fault) is a stall that depth 2 cannot hide, so its late `done` does not count.
It probes 1 again after holding 2 for 120 frames, once at least 80% of the last 60 frames kept their CPU time within a quarter of
the refresh (GPU time needs timestamp queries, which are off by default, so the rest of the refresh is the GPU's margin). A probe
that misses again doubles the hold, up to 1,920 frames; one that lasts 600 frames resets it. The refresh is the output's mode,
or the shortest recent interval between `done` events. `tests/Gpx.Linux.Tests/Wayland/WaylandFramePacingTests.cs` holds the
properties (no flapping, depth 2 only after sustained misses, the return to 1, stalls and breaks are not misses, and a steady
miss rate below the threshold keeps 1 for good).

Fewer than 6 misses in 60 is still visible stutter, so the window removes their causes rather than going to 2 for them, which
would cost a refresh of latency on every frame. Traced on Mutter 50 (bench idle-anim at depth 1), a tick starts on `done` about
5 ms before the previous frame's vblank and the latch is about 8-9 ms after it, so a frame has about 13 ms. Most misses were
frames with a garbage collection inside (a young collection there took 5-6 ms at the default clocks). So after a frame, while
the window waits for `done`, it runs `GC.Collect(0, GCCollectionMode.Optimized)`: the runtime collects only when less than about
30% of the young generation's budget is left, so the collection happens in the wait instead of inside the next frame
(`GPX_WAYLAND_IDLE_GC=0` turns it off).

A frame that fits in much less than that wastes the rest: started on `done`, it commits a buffer that waits most of a refresh
for the screen and shows state sampled that much earlier. So at depth 1 a GPU window holds back the start of a frame that `done`
unblocked until its predicted end lands half a refresh after `done` (`WaylandFramePacing.NextStartDelayNs`). The prediction is
the largest CPU time of the last 8 frames; the delay grows by at most 0.5 ms per frame, so animations keep an even step, and drops
at once when frames get dearer. Input during the wait starts the frame at once. GPU time is not measured, so the other half of
the refresh is its margin. Mutter misses just under 1% of latches whether or not the frame started late, so one miss says nothing;
3 misses among the last 60 delayed frames turn the delay off for 120 frames, doubling each time up to 1,920. No delay at depth 2,
while probing depth 1, for the software renderer, or with `GPX_WAYLAND_LATE_START=0`. On the bench idle-anim (linux-uhd630,
default clocks) frames reach the screen 16.2 ms after they start instead of 22.1, at the same displayed frame rate.

Measured with the compositor's presentation feedback (bench/compare/REPORT.md, Wayland latency): at high CPU clocks the
controller stays at 1 and matches Avalonia's latency; at the default clocks it runs at 2, with Avalonia's frame rate and about
one refresh more latency. A window whose callbacks stop (hidden, which minimizes on Wayland; occluded; on another workspace)
parks after at most two frames: no timer and no draw until a `done` arrives.

## 8. Verification strategy

1. **Portable unit tests (macOS and Linux):** `WlArgument` layout, `WlFixed` conversions, interface signature/opcode tables, serial rollover and per-kind rules, display-registry atomic commits, frame-loop transitions, `xdg_positioner` anchor clamping, the `zwp_text_input_v3` state machine and backend auto-selection.
2. **Real `libwayland-client` wire tests against the in-process `MockWaylandServer` (Linux, no compositor):** `wl_display_connect_to_fd` over a `socketpair` with real framing and `SCM_RIGHTS`, covering registry binding, ping/pong, toplevel configure/resize/close/tiling/capabilities/suspended, popups, dialogs, fractional scale + viewporter, pointer/keyboard/repeat/keymap fd, cursor shape, clipboard and DnD pipes, primary selection, text-input preedit/commit and activation.
3. **Desktop sessions (Linux, a compositor needed):** the Linux suite, WorkbenchLinux and KitGalleryLinux under JIT and Native AOT. Tests that need a display skip without one and say why. [Platforms](PLATFORMS.md#linux) lists the desktops and open items.

### Operator check for the live Wayland cursor

`wp_cursor_shape_device_v1.set_shape` needs the serial from a real `wl_pointer.enter` on the test window. The socketpair tests check the shape request and SHM fallback on the wire, but an unattended run leaves the pointer alone, so the live assertion can skip.

In a Wayland session with `WAYLAND_DISPLAY` set and the cursor-shape protocol available, run from the directory of the published Linux test executable:

```sh
printf '%s\n' 'wayland-live/cursor-and-x2' > cursor-allowlist.txt
env -u DISPLAY GPX_LINUX_BACKEND=wayland ./Gpx.Linux.Tests --only cursor-allowlist.txt
```

When the blue 320×240 window appears, move the physical pointer inside and hover for one second. The test waits up to two seconds for entry, requests the I-beam and checks a compositor round trip. Record a pass only if the case reports one pass and zero skips; a skip leaves live cursor verification open.
