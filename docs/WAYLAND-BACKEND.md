# Wayland backend (Gpx.Platform.Linux.Wayland) design and parity inventory

The backend follows the public behavior of `crates/gpui_linux` in Zed at `7c643f4538453dab53a963456a0eed06f12fc8c2`. Related guides cover [Linux X11](LINUX-BACKEND.md), [wgpu](WGPU.md), [window chrome](WINDOW-CHROME.md) and [accessibility](ACCESSIBILITY.md).

## 1. Scope and test environment

`Gpx.Platform.Linux` includes a native Wayland client and an X11 client. Both use the shared Linux text and desktop services. Native Wayland connects directly to the compositor.

Private bare-metal runs used NixOS with GNOME Shell 50.4, Mutter 50.5, Intel UHD 630 Vulkan (`anv`) and Wayland 1.26.0. The compositor advertised the 40 registry globals listed in section 5.

## 2. Backend selection and display connections

Backend selection mirrors upstream `crates/gpui_linux/src/linux/display_connection.rs` (`select_backend`) and `platform.rs`, controlled by `GPX_LINUX_BACKEND` (`auto`, `wayland`, or `x11`; default `auto`):

1. `GPX_LINUX_BACKEND=wayland`: connect to Wayland only. Fail with an actionable error if neither `WAYLAND_SOCKET` nor `WAYLAND_DISPLAY` is available or if `libwayland-client.so.0` cannot load. The backend opens only a Wayland display connection.
2. `GPX_LINUX_BACKEND=x11`: connect to X11 only via `DISPLAY`. Never touch Wayland.
3. `GPX_LINUX_BACKEND=auto` (default, or unset): if `WAYLAND_SOCKET` or a non-empty `WAYLAND_DISPLAY` is set and `libwayland-client.so.0` loads, select Wayland. Otherwise, if a non-empty `DISPLAY` is set, select X11. If neither is available, throw `InvalidOperationException` naming both `WAYLAND_DISPLAY` and `DISPLAY`.

Connection socket rules match `libwayland-client` and upstream `client.rs`:

- If `WAYLAND_SOCKET` is set to a non-negative file descriptor integer, mark it `FD_CLOEXEC`, remove `WAYLAND_SOCKET` from the process environment so child processes do not inherit it, and connect with `wl_display_connect_to_fd`.
- Otherwise resolve `WAYLAND_DISPLAY` (absolute path as given, relative name joined under `XDG_RUNTIME_DIR`) via `wl_display_connect`.
- Startup `XDG_ACTIVATION_TOKEN` is read once at platform creation and removed from the environment so child processes do not inherit it.

With `WAYLAND_DISPLAY` set and `DISPLAY` unset, the native Wayland backend connects to the compositor without calling `XOpenDisplay`. Optional libraries used by an app can still map libX11, as the SVG test in section 8 demonstrates. `IPlatform.Name` reports `"linux-wayland"` under Wayland and `"linux-x11"` under X11.

## 3. Architecture and Native AOT interop

All Wayland code lives under `src/Gpx.Platform.Linux/Wayland/` with `[SupportedOSPlatform("linux")]` and zero runtime reflection or dynamic code generation.

```
Gpx core (IPlatform / IPlatformWindow / IPlatformTextSystem / IRendererFactory)
src/Gpx.Platform.Linux
  LinuxPlatform                 Selects Wayland or X11 backend; owns shared Linux services
  Wayland/
    WaylandBackend.cs           Wayland ILinuxBackend entry point; connection, seat, and window lifecycle
    WaylandBackend.Platform.cs  Platform event loop, clipboard, system launches, and shutdown
  Wayland/Interop/
    WaylandNative.cs            NativeLibrary resolver (GPX_WAYLAND_CLIENT_LIB, GPX_WAYLAND_CURSOR_LIB, sonames)
                                Fixed-signature P/Invokes (zero C variadics; wl_proxy_marshal_array_flags)
    WlTypes.cs                  Native Wayland structs, including the 8-byte wl_argument union and WlFixed helpers
    WaylandInterfaces.cs        Unmanaged wl_interface / wl_message descriptor tables (NativeMemory.AllocZeroed)
    WaylandOpcodes.cs           Request and event opcodes for the bound protocols
  Wayland/Core/
    WaylandProxy.cs             Managed proxy handle wrapper, typed marshal helpers, deterministic GCHandle cleanup
    WaylandDispatch.cs          Single [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])] event dispatcher
    WaylandGlobals.cs           Registry binding with version clamping, capability flags, global_remove handling
    WaylandSerialTracker.cs     Latest serial per kind (MouseEnter, MousePress, KeyPress, DataDevice, InputMethod)
                                + latest press serial and focused surface for selection and xdg_activation_v1
    WaylandConnection.cs        Display lifecycle, initial roundtrip, xdg_wm_base ping/pong, race-free poll() loop
    WaylandDisplayRegistry.cs   wl_output + zxdg_output_v1 accumulation, atomic commit on done, OnDisplaysChanged
  Wayland/Windowing/
    WaylandWindow.cs            IPlatformWindow for Normal, Floating, Dialog, PopUp, and AnchoredPopup
    WaylandWindow.Shell.cs      xdg-shell roles, configure events, geometry, and output scaling
    WaylandWindowState.cs       Configure state, buffer geometry, popup position, and child window bookkeeping
    WaylandFrameLoop.cs         Compositor wl_surface.frame pacing + 60 Hz retry fallback state machine
    WaylandSoftwareRenderer.cs  Labelled CPU fallback over memfd_create + wl_shm_pool + double-buffered wl_buffer
    WaylandSystemBell.cs        Compositor bell requests over xdg_system_bell_v1 when available
  Wayland/Input/
    WaylandSeat.cs              Tracks wl_seat capabilities and coordinates seat input objects
    WaylandKeyboard.cs          wl_keyboard events, xkbcommon keymap/state/compose, and timerfd key repeat
    WaylandPointer.cs           wl_pointer events, click-count detection, and scroll accumulation
    WaylandPinch.cs             Pointer gesture pinch dispatch
    WaylandCursor.cs            wp_cursor_shape_device_v1 primary path + libwayland-cursor wl_shm fallback
    WaylandActivation.cs        xdg_activation_v1 tokens for windows and external launches
    WaylandClipboard.cs         wl_data_device + zwp_primary_selection_device_v1 pipe I/O and self-MIME short-circuit
    WaylandDnd.cs               wl_data_device enter/motion/drop/leave text/uri-list drop target
    WaylandTransfer.cs          Data offers and pipe I/O helpers shared by clipboard and drag-and-drop
    WaylandTextInput.cs         zwp_text_input_v3 enable/disable, cursor rectangle, preedit/commit/done state machine
  Shared Linux services reused verbatim by both backends:
    LinuxDispatcher             ConcurrentQueue + eventfd wakeup integrated into WaylandConnection.PollOnce
    Text/LinuxTextSystem        fontconfig + FreeType + HarfBuzz shaping + UAX #9 bidi
    Imaging/*                   PNG, JPEG, GIF, WebP, librsvg SVG
    DBus/*                      Managed D-Bus client: FileChooser portal, Settings color-scheme, PowerProfiles
    Accessibility/AtspiBridge   AT-SPI2 bridge attached via WaylandAtspiHost (screen origin (0, 0))
    Input/X11InputMapping       Unshifted punctuation and keysym mapping contract shared across Linux backends
    Input/X11Compose            xkbcommon compose table and dead-key fallback
    XdgOpen                     xdg-open launcher propagating WAYLAND_DISPLAY and optional XDG_ACTIVATION_TOKEN
src/Gpx.Renderer.Wgpu
  WgpuRenderer                  PlatformSurface(SurfaceKind.WaylandSurface, wl_display*, wl_surface*)
                                -> WGPUSurfaceSourceWaylandSurface over Vulkan WSI
```

### 3.1 Native AOT marshalling rules

Wayland's C client API exposes variadic `wl_proxy_marshal_flags` functions that are unsafe and non-portable across x86_64 and arm64 ABI calling conventions. GPUI.NET avoids all C variadic calls by calling `wl_proxy_marshal_array_flags` (present since Wayland 1.20) with stack-allocated `WlArgument` arrays and `wl_proxy_add_dispatcher` with one static `[UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]` function pointer.

`WlArgument` has `[StructLayout(LayoutKind.Explicit, Size = 8)]` covering `int i`, `uint u`, `int f` (`wl_fixed_t` 24.8 signed fixed point), `byte* s`, `nint o`, `uint n`, `WlArray* a`, and `int h` (file descriptor). All protocol `wl_interface` and `wl_message` tables are built once into unmanaged memory via `NativeMemory.AllocZeroed` with exact Wayland XML argument signature strings (`i`, `u`, `f`, `s`, `?s`, `o`, `?o`, `n`, `a`, `h`, and version prefixes such as `2` or `3`) because `libwayland-client` parses those strings at runtime to encode wire payloads and transfer file descriptors via `SCM_RIGHTS`.

### 3.2 Race-free event loop

`WaylandConnection.PollOnce` uses the standard `libwayland-client` prepare-read sequence alongside `LinuxDispatcher.WakeFd` and a Linux `timerfd` for key repeat and frame retries:

1. Call `wl_display_dispatch_pending` until no queued events remain.
2. Drain `LinuxDispatcher` main-thread work.
3. Loop `wl_display_prepare_read`; if it returns `-1`, call `wl_display_dispatch_pending` and retry.
4. Call `wl_display_flush`. If `EAGAIN`, add `POLLOUT` on the Wayland fd.
5. Call `poll()` over the Wayland fd, dispatcher `eventfd`, repeat/retry `timerfd`, and any active non-blocking clipboard write pipes.
6. If the Wayland fd is readable, call `wl_display_read_events` followed by `wl_display_dispatch_pending`; otherwise call `wl_display_cancel_read`.

### 3.3 Required Wayland object destruction order

Wayland compositors raise fatal protocol errors when parent objects are destroyed before dependent role objects. `WaylandWindow.Dispose` destroys resources in the exact upstream order (`wayland/window.rs`):

1. Stop frame scheduling and dispose the `WgpuRenderer` or `WaylandSoftwareRenderer` (releasing Vulkan swapchain objects that reference `wl_surface` and `wl_display`).
2. Destroy `zxdg_toplevel_decoration_v1` (if bound).
3. Destroy `xdg_dialog_v1` (if bound) before `xdg_toplevel` so the compositor clears modal state cleanly.
4. Destroy the role object (`xdg_toplevel` or `xdg_popup`).
5. Destroy `xdg_surface`.
6. Destroy `wp_fractional_scale_v1` (if bound) and `wp_viewport` (if bound).
7. Destroy `wl_surface` last.

Closing a parent window closes all tracked child dialogs and popups first.

## 4. Upstream Zed Wayland parity inventory

This inventory covers every capability in pinned Zed `7c643f45` across all eight files in `crates/gpui_linux/src/linux/wayland/` (`client.rs`, `window.rs`, `clipboard.rs`, `cursor.rs`, `display.rs`, `layer_shell.rs`, `popup.rs`, `serial.rs`), plus `wayland.rs`, `display_connection.rs`, `platform.rs`, and `xdg_desktop_portal.rs`.

### 4.1 Required core protocols

| Protocol | Upstream version range | Upstream source | GPUI.NET class and behavior |
|---|---|---|---|
| `wl_display`, `wl_registry`, `wl_callback` | v1 | `client.rs`, `window.rs` | `WaylandConnection`, `WaylandGlobals`, `WaylandFrameLoop`. Initial roundtrip, dynamic `global` and `global_remove`, `wl_surface.frame` callback pacing. |
| `wl_compositor`, `wl_surface`, `wl_region` | v4 to v6 | `client.rs`, `window.rs` | `WaylandWindow`. Surface creation, `enter`/`leave` output tracking, `set_buffer_scale`, `preferred_buffer_scale` (v6 fallback when fractional scale is absent), `set_opaque_region`, `set_input_region`, `commit`. |
| `wl_shm`, `wl_shm_pool`, `wl_buffer` | v1 to v2 | `client.rs`, `cursor.rs` | `WaylandCursor` (SHM fallback via `libwayland-cursor`) and `WaylandSoftwareRenderer` (double-buffered CPU raster presentation using `WL_SHM_FORMAT_ARGB8888` / `XRGB8888`). |
| `wl_seat`, `wl_pointer`, `wl_keyboard` | v5 to v9 (clamp to 9; Mutter offers v10) | `client.rs`, `serial.rs` | `WaylandSeat`. Minimum v5 guarantees `wl_pointer.frame`. Capabilities attach/release pointer and keyboard; `wl_pointer` handles enter/leave/motion/button (`BTN_LEFT`..`BTN_BACK`), `axis`, `axis_source`, `axis_discrete`, `axis_value120` (v8), `frame`; `wl_keyboard` handles `keymap` (XKB v1 fd), `repeat_info`, `enter`/`leave`, `modifiers`, `key` (`evdev + 8`). |
| `wl_output` | v2 to v4 | `client.rs`, `display.rs` | `WaylandDisplayRegistry`. Accumulates `geometry` (position, subpixel), `mode` (`Current` flag, width, height, millihertz refresh rate), `scale`, `name` (v4), `description` (v4); commits atomically on `done`; releases on `global_remove` (v3+) and fires `OnDisplaysChanged`. |
| `xdg_wm_base`, `xdg_surface`, `xdg_toplevel` | v1 to v6 (clamp to 6; Mutter offers v7) | `client.rs`, `window.rs` | `WaylandConnection` answers `ping` with `pong`. `WaylandWindow` manages `xdg_surface.configure` / `ack_configure`, `set_window_geometry`, `xdg_toplevel` title, `app_id`, `set_parent`, `set_min_size`, `set_max_size` (clamped to GPU max texture dimension), maximize/unmaximize, fullscreen/unfullscreen, minimize, `move`, `resize`, `show_window_menu`, `configure` states (`maximized`, `fullscreen`, `resizing`, `tiled_*` v2, `suspended` v6 for `WindowVisibility`), `wm_capabilities` (v5 for `WindowControls`), and `close` (`OnShouldClose` veto). |
| `xdg_popup`, `xdg_positioner` | v1 to v6 (reposition since v3) | `window.rs`, `popup.rs` | `WaylandWindow` for `WindowKind.AnchoredPopup`. Maps `PopupAnchor`, `PopupGravity`, `PopupConstraintAdjustment` bitflags, `Offset`, clamps `AnchorRect` relative to parent window geometry to at least 1x1 inside parent bounds, optionally calls `xdg_popup.grab` with latest press serial, calls `xdg_popup.reposition` on resize after first configure, closes on `popup_done`. |
| `wl_data_device_manager`, `wl_data_device`, `wl_data_source`, `wl_data_offer` | v3 | `client.rs`, `clipboard.rs` | `WaylandClipboard` and `WaylandDnd`. Clipboard selection ownership and reading over Unix pipes, self-MIME (`pid/<pid>`) fast path, drag-and-drop `enter`/`motion`/`drop`/`leave` for `text/uri-list` with stale-read generation counter (`DragState`). |

### 4.2 Extension protocols used when advertised

| Protocol | Upstream version | Advertised on Mutter 50.5 | Upstream source | GPUI.NET behavior |
|---|---|---|---|---|
| `wp_fractional_scale_manager_v1`, `wp_fractional_scale_v1` | v1 | Yes (v1) | `client.rs`, `window.rs` | Primary HiDPI source. `preferred_scale` divided by `120.0` sets logical-to-device scale; overrides `wl_surface.preferred_buffer_scale` and `wl_output.scale`. |
| `wp_viewporter`, `wp_viewport` | v1 | Yes (v1) | `client.rs`, `window.rs` | Paired with fractional scaling: `set_destination(logicalWidth, logicalHeight)` tells the compositor the exact logical surface extent for fractional device-pixel buffers. |
| `wp_cursor_shape_manager_v1`, `wp_cursor_shape_device_v1` | v1 (Mutter offers v2) | Yes (v2) | `client.rs`, `wayland.rs` | Preferred cursor path. Maps all 21 `CursorStyle` enum values to `wp_cursor_shape_device_v1.set_shape(enterSerial, shape)`. Falls back to `libwayland-cursor` SHM surface only when absent. |
| `zxdg_output_manager_v1`, `zxdg_output_v1` | Not used by Zed (GPUI.NET addition) | Yes (v3) | N/A (`wl_output` in Zed) | `WaylandDisplayRegistry` binds `zxdg_output_v1` when advertised to read `logical_position`, `logical_size`, `name`, and `description`, giving exact logical multi-monitor bounds under fractional scaling. |
| `zxdg_decoration_manager_v1`, `zxdg_toplevel_decoration_v1` | v1 | No (absent) | `client.rs`, `window.rs` | Negotiates server-side vs client-side decorations on compositors that advertise it (KDE KWin, Sway, Hyprland). When absent (GNOME Mutter), reports `Decorations.Client(tiling)`. |
| `xdg_wm_dialog_v1`, `xdg_dialog_v1` | v1 | Yes (v1) | `client.rs`, `window.rs` | Attached to `WindowKind.Dialog` toplevels with `set_modal()`. Parent tracks blocking child and drops pointer/keyboard/IME input while modal dialog is open. |
| `xdg_activation_v1`, `xdg_activation_token_v1` | v1 | Yes (v1) | `client.rs`, `window.rs`, `serial.rs` | Consumes startup `XDG_ACTIVATION_TOKEN` on first toplevel open. Requests activation tokens with `(serial, seat, requesting_surface)` for `Activate()`, `OpenUrl()`, and `RevealPath()`. |
| `zwp_primary_selection_device_manager_v1` (`device`, `source`, `offer`) | v1 | Yes (v1) | `client.rs`, `clipboard.rs` | Middle-click PRIMARY selection (`ReadPrimaryText`, `WritePrimaryText`, `ReadFromPrimary`, `WriteToPrimary`) using the same serial-gated pipe transfer and self-MIME design as clipboard. |
| `zwp_text_input_manager_v3`, `zwp_text_input_v3` | v1 (Mutter offers v2) | Yes (v2) | `client.rs`, `window.rs` | Wayland IME. `enter` enables with `ContentHint.None` / `ContentPurpose.Normal` and sends `set_cursor_rectangle` + `commit`; `leave` disables and commits; `preedit_string` + `done` calls `ReplaceAndMarkTextInRange`; `commit_string` routes 1-byte ASCII through `KeyDownEvent` (matching upstream keymap/vim behavior) and multi-byte text to `ReplaceTextInRange`; mouse press mid-composition resets via `disable` + `enable` + `UnmarkText`. |
| `xdg_system_bell_v1` | v1 | Yes (v1) | `client.rs`, `window.rs` | Maps to `IPlatformWindow.PlaySystemBell()` by calling `ring(surface)` on toplevel windows. |
| `zwp_pointer_gestures_v1`, `zwp_pointer_gesture_pinch_v1` | v1 to v3 | Yes (v3) | `client.rs` | Optional trackpad pinch gesture support (`begin`, `update` delta scale, `end` mapped to `PinchEvent` with `TouchPhase`). |
| `zwp_linux_dmabuf_v1`, `zwp_linux_dmabuf_feedback_v1` | v4 (Mutter offers v5) | Yes (v5) | `client.rs`, `platform.rs` | Upstream probes `get_default_feedback` `main_device` to pass a PCI vendor/device hint to wgpu. Optional (single-GPU hosts select Intel UHD 630 automatically). |
| `zxdg_exporter_v2` | Via `ashpd` | Yes (v1) | `client.rs` (`window_identifier`) | Exports `wayland:<handle>` parent window identifier for `org.freedesktop.portal.FileChooser`. When unexported, GPUI.NET passes an empty parent string (valid per XDG portal spec). |

### 4.3 Explicitly optional or out-of-scope compositor protocols

| Protocol | Advertised on Mutter 50.5 | Upstream source | GPUI.NET support |
|---|---|---|---|
| `zwlr_layer_shell_v1`, `zwlr_layer_surface_v1` | **No (absent)** | `layer_shell.rs`, `window.rs`, `client.rs` | **Out of scope.** wlroots-only protocol (Sway, Hyprland, River) for desktop panels and wallpapers; GNOME Mutter does not implement it, and GPUI.NET has no `WindowKind.LayerShell` public API. |
| `ext_background_effect_manager_v1` | **No (absent)** | `client.rs`, `window.rs` | **Optional.** Compositor blur region protocol (KDE Plasma 6.7+); absent on GNOME Mutter 50.5. `WindowBackgroundAppearance.Blurred` degrades cleanly to transparent/opaque without error. |
| `org_kde_kwin_blur_manager` | **No (absent)** | `client.rs`, `window.rs` | **Optional.** Deprecated KDE-only blur protocol; absent on GNOME Mutter 50.5. |
| `gtk_shell1` | Yes (v7) | Not used | **Out of scope.** GNOME/GTK private protocol; neither upstream Zed nor GPUI.NET binds it. |

### 4.4 Detailed behavioral inventory by subsystem

1. **Serial tracking (`serial.rs` to `WaylandSerialTracker`):** Tracks five serial kinds (`DataDevice`, `InputMethod`, `MouseEnter`, `MousePress`, `KeyPress`). Only `KeyPress` and `MousePress` update `latest_press` (along with the focused `wl_surface`) because compositors reject selection ownership, popup grabs, interactive moves, and activation tokens given release or enter serials. Arrival order wins over numeric comparison so 32-bit serial rollover works, and `0` is a valid serial once received.
2. **Keyboard and compose (`client.rs`, `platform.rs` to `WaylandSeat`):** `wl_keyboard.keymap` passes a memory-mapped file descriptor (`XKB_KEYMAP_FORMAT_TEXT_V1`); GPUI.NET compiles it with `xkb_keymap_new_from_string` after reading the fd (`xkb_context_new(XKB_CONTEXT_NO_DEFAULT_INCLUDES)`), maps evdev scancodes via `keycode = key + 8`, updates modifiers and capslock on `wl_keyboard.modifiers`, and fires `OnKeyboardLayoutChange` when the effective layout name changes. Key repeat uses `wl_keyboard.repeat_info` (default 16 chars/s, 500 ms delay; rate 0 disables repeat) driven by a Linux `timerfd` armed on key press and disarmed on key release or `wl_keyboard.leave`. Dead-key compose sequences run through `xkbcommon` compose (`LC_CTYPE`, fallback `C`) when `zwp_text_input_v3` is not actively composing. **Deliberate GPUI.NET contract match:** like X11, macOS, and Windows in GPUI.NET, shifted punctuation keys report the unshifted base key name with `Modifiers.Shift = true` and the shifted character in `KeyChar` (shared via `X11InputMapping`), rather than upstream Linux's shifted symbol key name.
3. **Pointer and scroll (`client.rs` to `WaylandSeat`):** `wl_pointer.enter` synthesizes an initial `MouseMoveEvent` at the entry coordinates because Wayland does not follow `enter` with `motion` until the pointer moves. Multi-click counting tracks same button within 400 ms and 5 px (upstream GTK defaults; `first_mouse` is set on the first press after keyboard enter without prior motion). Buttons map Linux `input-event-codes.h` constants (`0x110` Left, `0x111` Right, `0x112` Middle, `0x113`/`0x116` Back, `0x114`/`0x115` Forward). Scroll events accumulate per `wl_pointer.frame`: `axis_value120` (v8, `value120 / 120.0 * 3.0` lines) and `axis_discrete` (`discrete * 3.0` lines) emit line-based `ScrollWheelEvent`, while non-wheel `axis` (`AxisSource != Wheel`) emits pixel-precise `ScrollWheelEvent` (holding Shift maps vertical scroll to horizontal scroll, sign negated to match GPUI.NET scroll direction).
4. **Cursors (`cursor.rs`, `wayland.rs` to `WaylandCursor`):** Uses `wp_cursor_shape_device_v1.set_shape` when `wp_cursor_shape_manager_v1` is advertised (Mutter 50.5 advertises v2). When absent, loads `libwayland-cursor.so.0` (`wl_cursor_theme_load`, `wl_cursor_theme_get_cursor`, `wl_cursor_image_get_buffer`) using the upstream cursor icon name fallback lists, attaches the scaled SHM buffer to a dedicated cursor `wl_surface`, sets `set_buffer_scale`, and calls `wl_pointer.set_cursor(enterSerial, surface, hotX / scale, hotY / scale)`. Blocked parent windows (with an open modal dialog) force `CursorStyle.Arrow`. Cursor hide sets `wl_pointer.set_cursor(enterSerial, null, 0, 0)` and restores on motion or focus loss.
5. **Clipboard, PRIMARY, and drag-and-drop (`clipboard.rs`, `client.rs` to `WaylandClipboard`, `WaylandDnd`):** Offers `text/plain;charset=utf-8`, `UTF8_STRING`, `text/plain`, and `pid/<pid>` on `wl_data_source` and `zwp_primary_selection_source_v1`. Reads check `pid/<pid>` first to return the in-process `ClipboardItem` directly; external reads create a non-blocking pipe, call `offer.receive(mime, writeFd)`, flush the Wayland display, and read with a 4-second per-chunk timeout, normalizing `\r\n` to `\n` for text and supporting `ClipboardEntry.Image` MIME types (`image/png`, `image/jpeg`, `image/webp`, `image/gif`). Outgoing `send(mime, fd)` events write asynchronously in non-blocking chunks on the event loop so large writes never deadlock. Drag-and-drop accepts `text/uri-list` with `DndAction.Copy`, reads URIs off the UI thread with a generation counter (discarding stale reads if `leave` or `drop` happened in flight), and emits `FileDropEvent` (`Entered`, `Pending`, `Submit`, `Exited`). Note: GPUI.NET core does not yet expose an app-initiated OS drag API, so `start_drag` stays internal, matching X11.
6. **Desktop portals and power (`xdg_desktop_portal.rs`, `platform.rs`):** Reuses GPUI.NET's existing pure-managed D-Bus client (`DBus/*`) for `org.freedesktop.portal.Settings` (`color-scheme` light/dark appearance), `org.freedesktop.portal.FileChooser` (`OpenFile`/`SaveFile`), `org.freedesktop.UPower.PowerProfiles` (`PowerMode`), and `AtspiBridge` (`AT-SPI2`). Under Wayland, `org.freedesktop.portal.Settings` can also read `org.gnome.desktop.interface` `cursor-theme` and `cursor-size` for the `libwayland-cursor` fallback path.

## 5. GNOME Mutter 50.5 capabilities

The table lists the globals from the bare-metal run and the versions the backend bound.

### 5.1 Globals advertised by the test compositor

| # | Global ID | Interface | Advertised version | GPUI.NET category | Bound version | Purpose in GPUI.NET |
|---|---|---|---|---|---|---|
| 1 | 1 | `wl_compositor` | v6 | Core (required) | v6 | Create `wl_surface`, `wl_region`, `preferred_buffer_scale` |
| 2 | 2 | `wl_shm` | v2 | Core (required) | v1 | `WaylandSoftwareRenderer` buffers and SHM fallback cursors |
| 3 | 3 | `wl_output` | v4 | Core (required) | v4 | Monitor modes, millihertz refresh rate, subpixel layout, scale, hot-plug |
| 4 | 4 | `zxdg_output_manager_v1` | v3 | Extension (used) | v3 | Logical monitor position, logical size, name, description |
| 5 | 5 | `wl_data_device_manager` | v3 | Core (required) | v3 | Clipboard and drag-and-drop (`wl_data_device`, `source`, `offer`) |
| 6 | 6 | `xdg_toplevel_drag_manager_v1` | v1 | Unused | N/A | Tab-tear window drags; not used by upstream Zed or GPUI.NET |
| 7 | 7 | `zwp_primary_selection_device_manager_v1` | v1 | Extension (used) | v1 | Linux PRIMARY selection (middle-click paste) |
| 8 | 8 | `wl_subcompositor` | v1 | Unused | N/A | Subsurfaces; not used by upstream Zed or GPUI.NET |
| 9 | 9 | `xdg_wm_base` | v7 | Core (required) | v6 | `xdg_surface`, `xdg_toplevel`, `xdg_popup`, `xdg_positioner`, `ping`/`pong`, `suspended` state |
| 10 | 10 | `gtk_shell1` | v7 | Out of scope | N/A | GNOME/GTK private protocol |
| 11 | 11 | `wp_viewporter` | v1 | Extension (used) | v1 | Logical destination viewport paired with fractional scaling |
| 12 | 12 | `wp_fractional_scale_manager_v1` | v1 | Extension (used) | v1 | Exact fractional HiDPI scale (`preferred_scale / 120.0`) |
| 13 | 13 | `zwp_pointer_gestures_v1` | v3 | Extension (optional) | v3 | Trackpad pinch gestures (`PinchEvent`) |
| 14 | 14 | `zwp_tablet_manager_v2` | v2 | Unused | N/A | Stylus/tablet input; not used by upstream Zed (`IN9` partial) |
| 15 | 15 | `wp_pointer_warp_v1` | v1 | Unused | N/A | Pointer warping; not used by upstream Zed or GPUI.NET |
| 16 | 16 | `wl_seat` | v10 | Core (required) | v9 | `wl_pointer` (incl. `frame`, `axis_value120`), `wl_keyboard`, input serials |
| 17 | 17 | `zwp_relative_pointer_manager_v1` | v1 | Unused | N/A | Relative pointer motion; not used by upstream Zed or GPUI.NET |
| 18 | 18 | `zwp_pointer_constraints_v1` | v1 | Unused | N/A | Pointer lock/confine; not used by upstream Zed or GPUI.NET |
| 19 | 19 | `zxdg_exporter_v2` | v1 | Extension (optional) | v1 | Optional `wayland:<handle>` export for portal modal parenting |
| 20 | 20 | `zxdg_importer_v2` | v1 | Unused | N/A | Foreign surface import; not used by GPUI.NET |
| 21 | 21 | `zxdg_exporter_v1` | v1 | Unused | N/A | Superseded by `zxdg_exporter_v2` |
| 22 | 22 | `zxdg_importer_v1` | v1 | Unused | N/A | Superseded by `zxdg_importer_v2` |
| 23 | 23 | `zwp_linux_dmabuf_v1` | v5 | Extension (optional) | N/A (v4 optional) | Compositor GPU hint via `main_device`; wgpu Vulkan manages swapchain buffers directly |
| 24 | 24 | `wp_single_pixel_buffer_manager_v1` | v1 | Unused | N/A | Solid 1x1 buffers; not used by upstream Zed or GPUI.NET |
| 25 | 25 | `zwp_keyboard_shortcuts_inhibit_manager_v1` | v1 | Unused | N/A | Shortcut inhibition; not used by upstream Zed or GPUI.NET |
| 26 | 26 | `zwp_text_input_manager_v3` | v2 | Extension (used) | v1 | Wayland IME preedit, commit, and candidate cursor rectangle |
| 27 | 27 | `wp_presentation` | v2 | Unused | N/A | Presentation timing feedback; not used by upstream Zed or GPUI.NET |
| 28 | 28 | `xdg_activation_v1` | v1 | Extension (used) | v1 | Startup token consumption, window activation, `OpenUrl`/`RevealPath` token handoff |
| 29 | 29 | `zwp_idle_inhibit_manager_v1` | v1 | Unused | N/A | Idle inhibit; upstream uses portal `org.freedesktop.portal.Inhibit` instead |
| 30 | 30 | `wp_linux_drm_syncobj_manager_v1` | v1 | Unused | N/A | Explicit GPU sync; handled internally by Mesa Vulkan WSI (`anv`) |
| 31 | 31 | `xdg_wm_dialog_v1` | v1 | Extension (used) | v1 | Modal `WindowKind.Dialog` surfaces |
| 32 | 32 | `wp_color_manager_v1` | v2 | Unused | N/A | HDR / wide color management |
| 33 | 33 | `xdg_system_bell_v1` | v1 | Extension (used) | v1 | `IPlatformWindow.PlaySystemBell()` |
| 34 | 34 | `xdg_toplevel_tag_manager_v1` | v1 | Unused | N/A | Toplevel tagging; not used by upstream Zed or GPUI.NET |
| 35 | 35 | `wp_drm_lease_device_v1` | v1 | Unused | N/A | VR/HMD direct display lease; not applicable |
| 36 | 36 | `wp_commit_timing_manager_v1` | v1 | Unused | N/A | Commit timestamp scheduling; not used by upstream Zed or GPUI.NET |
| 37 | 37 | `wp_fifo_manager_v1` | v1 | Unused | N/A | FIFO surface presentation; handled internally by Mesa Vulkan WSI |
| 38 | 38 | `wp_cursor_shape_manager_v1` | v2 | Extension (used) | v1 | Server-side cursor shapes for all 21 `CursorStyle` values |
| 39 | 39 | `wp_color_representation_manager_v1` | v1 | Unused | N/A | YCbCr/alpha buffer representation; not used by GPUI.NET |
| 40 | 40 | `wl_fixes` | v1 | Unused | N/A | Registry destroy helper; `libwayland-client` handles registry teardown |

### 5.2 Notable protocols absent on GNOME Mutter 50.5

| Protocol | Status on Mutter 50.5 | Effect on GPUI.NET |
|---|---|---|
| `zxdg_decoration_manager_v1` | Absent | Server-side decorations are unavailable on Mutter. `WaylandWindow.Decorations` reports `Decorations.Client(tiling)` on Mutter. When another compositor (KDE KWin, Sway, Hyprland) advertises `zxdg_decoration_manager_v1`, GPUI.NET binds it and negotiates `ServerSide` or `ClientSide`. |
| `zwlr_layer_shell_v1` | Absent | wlroots-only protocol; out of scope. |
| `ext_background_effect_manager_v1` | Absent | Backdrop blur unavailable on Mutter. |
| `org_kde_kwin_blur_manager` | Absent | Legacy KDE blur unavailable on Mutter. |

## 6. Architectural differences versus X11, macOS, and Windows

These differences are inherent to the Wayland protocol and match upstream Zed `7c643f45`:

| Area | X11 / macOS / Windows | Native Wayland (upstream Zed and GPUI.NET) |
|---|---|---|
| Global window position | Clients read `ScreenBounds` origin and call `SetScreenPosition` or pass `WindowOptions.Bounds.Origin`. | Wayland forbids global window coordinates. `ScreenBounds` has origin `(0, 0)` with `ContentSize`; `SetScreenPosition` is a no-op; `WindowOptions.Bounds` applies size only; `WaylandAtspiHost.ClientOriginOnScreen()` returns `(0, 0)`. |
| Window decorations | Server-drawn frames by default on X11 (WM), macOS (AppKit), and Windows (DWM). | Negotiated via `zxdg_decoration_manager_v1` when advertised. GNOME Mutter 50.5 omits this protocol, so `IPlatformWindow.Decorations` reports `Decorations.Client(tiling)` on Mutter even when `WindowOptions.Decorations == WindowDecorations.Server`. |
| `WindowKind.AnchoredPopup` | Throws `PopupNotSupportedException` (apps fall back to in-window `Ui.Anchored`). | **Natively supported** via `xdg_popup` and `xdg_positioner` with anchor rect clamping, gravity, constraint adjustment, optional press-serial `grab`, resize `reposition`, and `popup_done` dismissal. |
| Clipboard and PRIMARY access | X11/macOS/Windows allow reading or setting clipboard without an active input serial. | Focus-scoped and serial-gated by Wayland security policy. Claiming selection requires a focused window and a `KeyPress` or `MousePress` serial from `wl_seat`. Reading external offers requires focus and reads over a Unix pipe with a 4-second timeout. |
| Window icon (`WindowOptions.Icon`) | X11 sets `_NET_WM_ICON` CARDINALs; Windows sets `WM_SETICON`. | Wayland has no per-window pixel icon request in `xdg_toplevel` (desktop environments resolve icons from `xdg_toplevel.set_app_id` and `.desktop` files). `WindowOptions.Icon` is ignored on Wayland, matching macOS. |
| Window activation and focus | X11 can call `XSetInputFocus`; macOS/Windows can raise windows. | Compositors refuse unsolicited focus stealing. `Activate()` requests an `xdg_activation_v1` token (with the latest press serial and surface when available) and calls `xdg_activation_v1.activate(token, surface)`. |
| Frame pacing | X11 uses a 60 Hz timer (`GPX_FRAME_HZ`); macOS uses `CVDisplayLink`. | Compositor-driven `wl_surface.frame` callbacks synchronize presentation to the compositor's refresh cycle; a 60 Hz retry timer runs only when a frame was throttled or presentation failed. Idle windows draw zero frames. |
| Keyboard repeat | X11 uses server `XkbSetDetectableAutoRepeat` KeyPress events. | Wayland delivers `wl_keyboard.repeat_info(rate, delay)` and requires client-side repeat scheduling via `timerfd`, cancelling immediately on key release or `wl_keyboard.leave`. |
| Input methods (IME) | X11 uses XIM or IBus over D-Bus; Windows uses IMM32; macOS uses `NSTextInputClient`. | Native `zwp_text_input_v3` over the Wayland connection, plus `xkbcommon` compose for dead keys when `zwp_text_input_v3` is inactive. |
| Window visibility | macOS uses `NSWindow` occlusion state; X11 tracks `_NET_WM_STATE_HIDDEN`. | Follows `xdg_toplevel` v6 `suspended` state (`WindowVisibility.Hidden` while suspended, `Visible` otherwise). |

## 7. Rendering and presentation design

### 7.1 GPU path (`wgpu-native` on Vulkan)

`Gpx.Renderer.Wgpu` already defines `SurfaceKind.WaylandSurface` (`src/Gpx/Platform/Renderer.cs`) and constructs `WGPUSurfaceSourceWaylandSurface` with `Display = Handle0` (`wl_display*`) and `Surface = Handle1` (`wl_surface*`) in `src/Gpx.Renderer.Wgpu/WgpuRenderer.cs`.

Wayland presentation adds three requirements for `WaylandWindow`:

1. **Pre-configure gate:** Until the compositor sends the initial `xdg_surface.configure` and the window calls `ack_configure` and `set_window_geometry`, the window has no committed configure state. `WaylandWindow` hooks `IPresentGatedRenderer.PresentPrecondition` (from `src/Gpx/Platform/Renderer.cs`) to block `wgpuSurfaceConfigure` and frame acquisition while unconfigured or while the logical size is zero, avoiding `wgpu-native` fatal configure aborts.
2. **Fractional scale and `wp_viewport`:** Device pixel size is `round(logicalSize * scaleFactor)` (clamped to at least 1x1 and `max_texture_size`). When `wp_viewporter` is bound, `wp_viewport.set_destination(logicalWidth, logicalHeight)` is updated on every resize or scale change so the compositor scales fractional buffers cleanly without integer `set_buffer_scale` rounding artifacts. When `wp_fractional_scale_manager_v1` is absent, `wl_surface.set_buffer_scale` receives the integer `preferred_buffer_scale` or primary `wl_output.scale`.
3. **Opaque region and alpha mode:** When `Decorations == Server` and `WindowBackground == Opaque`, `WaylandWindow` sets `wl_surface.set_opaque_region` to the window geometry so the compositor skips blending behind the window. When `Decorations == Client` (always true on Mutter 50.5) or `WindowBackground != Opaque`, `set_opaque_region(null)` is sent so rounded corners, client shadows, and transparent backgrounds composite cleanly; `WgpuRenderer` selects a transparent composite alpha mode (`PreMultiplied` or `PostMultiplied`) when the window requests transparency.

### 7.2 Software fallback path (`WaylandSoftwareRenderer`)

When `GPX_RENDERER=software` is set or no Vulkan adapter/surface is available, `WaylandWindow` creates `WaylandSoftwareRenderer`, which is labelled `IsSoftware = true` (`"software-wayland"`) just like `X11SoftwareRenderer`.

- Allocates a double-buffered shared-memory backing store using Linux `memfd_create("gpx-wl-shm", MFD_CLOEXEC)` (falling back to unlinked `shm_open` if `memfd_create` returns `ENOSYS`), sized with `ftruncate` and mapped with `mmap`.
- Creates a `wl_shm_pool` and two `wl_buffer` objects (`WL_SHM_FORMAT_ARGB8888` when transparent/CSD, `WL_SHM_FORMAT_XRGB8888` when opaque) with `wl_buffer.release` tracking so the renderer never overwrites a buffer the compositor still reads.
- Renders each `Scene` through GPUI.NET's `SoftwareRaster`, converts straight RGBA8 to premultiplied ARGB8888/XRGB8888, attaches the idle buffer via `wl_surface.attach(buffer, 0, 0)`, marks damage via `wl_surface.damage_buffer(0, 0, width, height)`, and commits.
- `CaptureFrame()` returns straight-alpha RGBA8 copied from the last rendered software buffer (or from `WgpuRenderer.Capture()` on the GPU path).

### 7.3 Frame pacing state machine (`WaylandFrameLoop`)

`WaylandFrameLoop` implements the eight-state machine from upstream `wayland/window.rs`:

- `Unconfigured`: initial state before the first `xdg_surface.configure`; `RequestFrame()` is ignored until initial configure runs the first frame.
- `Ticking`: inside `OnRequestFrame` callback. A re-entrant `RequestFrame()` transitions to `RescheduleRequested`.
- `AwaitingCallback`: `Draw()` registered a `wl_surface.frame` callback and presented; the next frame starts when `wl_callback.done` fires.
- `Scheduled`: `RequestFrame()` called while `Parked`; wakes the event loop immediately on the next turn without a timer.
- `PresentationFailed` / `RetryScheduled`: presentation failed or was throttled without attaching a new buffer, so a `wl_surface.frame` callback is not guaranteed; schedules a 60 Hz (`16.667 ms`) retry tick.
- `Parked`: idle window; zero callbacks, zero timers, zero draws.

## 8. Verification strategy

The verification plan covers three environments:

1. **Portable unit tests (macOS and Linux):** Verify `WlArgument` 8-byte layout, `WlFixed` 24.8 conversions, `WaylandInterfaces` signature/opcode table integrity, `WaylandSerialTracker` rollover and per-kind rules, `WaylandDisplayRegistry` atomic commits, `WaylandFrameLoop` state transitions, `xdg_positioner` anchor clamping, `zwp_text_input_v3` state machine, and backend auto-selection logic.
2. **Real `libwayland-client` wire tests against in-process `MockWaylandServer` (Linux, no compositor needed):** Connects `WaylandConnection` to an in-process Unix `socketpair` server via `wl_display_connect_to_fd` speaking genuine Wayland binary framing and `SCM_RIGHTS` fd passing. Exercises registry binding, `xdg_wm_base.ping` / `pong`, `xdg_toplevel` configure/resize/close/tiling/capabilities/suspended, `xdg_popup` placement/grab/reposition/popup_done, `xdg_dialog_v1`, `wp_fractional_scale_v1` + `wp_viewporter`, `wl_pointer` / `wl_keyboard` / `repeat_info` / `xkb` keymap fd, `wp_cursor_shape_v1`, `wl_data_device` clipboard and `text/uri-list` DnD pipes, `zwp_primary_selection_v1`, `zwp_text_input_v3` preedit/commit, and `xdg_activation_v1`.
3. **C4b private bare-metal runs.** With `DISPLAY` unset, explicit Wayland selection presented GPU and software windows under JIT and Native AOT. Automatic selection also presented a frame in Native AOT. Each process reported `linux-wayland` and ran without mapping `libX11.so`. Mesa mapped the separate `libX11-xcb.so.1` during Vulkan driver discovery.

The C4b snapshot passed all twelve Native AOT socketpair tests individually and together. On Mutter, each grouped live run recorded six passes and one skip. The cursor test completed its dispatcher checks, then skipped because the compositor never sent a pointer-enter event. Native AOT passed 72 wgpu checks with 22 skips, 14 Workbench checks and all 23 executed gallery steps.

LXCJK1 ran a C4d JIT application with the software renderer in a private-headless-session. Sway 1.12 used its headless output with Xwayland disabled and `DISPLAY` unset. Fcitx5 Pinyin composed ni hao, received `set_cursor_rectangle(12,22,1,18)`, committed 你好 once and cancelled a second ni. A virtual pointer entered the window and triggered default and text cursor shapes using the same enter serial. Independent wl-copy and wl-paste clients exchanged distinct CLIPBOARD and PRIMARY data with the app in both directions.

LXD1 verified AT-SPI registry readback on both backends and Orca inspection of the X11 app, frame and button. On headless Sway, Orca 50.2 inspected the app, frame, button and entry during programmatic focus changes. Bus traffic identifies Orca as the caller on all four objects. On direct Mutter, real Orca queried the app, frame, button and text entry during physical Tab and click input over a temporary AT-SPI bus. The normal desktop bus socket was missing. Default-bus traversal on Mutter and audible speech remain open.

On bare-metal Mutter 50.5, physical pointer entry supplied serial 360 in JIT and 364 in Native AOT. Each process requested the I-beam with its enter serial and passed with zero skips. GPX and an independent GTK4 client exchanged both distinct selections in both directions. Open and Save each returned the exact path on acceptance and null on cancellation. A Nautilus drag delivered the exact path on Entered, followed by a native drop and GPX Submit. In a headless native Wayland session, the URI-list round trip passed alone and with the socketpair drop test in both JIT and Native AOT. All four processes ran with `DISPLAY` unset and mapped zero libX11 libraries.

The options probe mapped four windows at scale 1. The probe reported client decorations even when the client requested server decorations. In headless Sway 1.12, JIT and Native AOT negotiated a 25 px server frame and switched between server and client decorations at runtime. A parented Floating child stayed above its refocused Normal parent. Standalone Floating stayed tiled. After minimize, a sibling click activated the target with serial 269. Overview selection also restored visibility and focus. Alt+Tab alone left the target hidden. The minimized getter read false throughout.

Physical input placed the Japanese candidate list below the initial caret, the moved caret and the caret after a window drag on XWayland with IBus/Anthy and on native Wayland in visible nested Sway with Fcitx5/Anthy. Both clients committed 日本 and cancelled か. Direct GNOME Mutter CJK placement remains unverified. The desktop IBus registry on Mutter contained no CJK engine. The compositor exposed text-input-v3 and no input-method manager for the separate Fcitx5 process.

C4c checked the software window buffer on native Wayland with `DISPLAY` unset and on X11. IM1 sampled asynchronously decoded image pixels. IM4 sampled the tinted SVG mask. Both passed alone and together in JIT and Native AOT on each backend. Neither Wayland image-only process mapped libX11. For SVG, the distro's librsvg loaded libcairo, whose `DT_NEEDED` entry for `libX11.so.6` mapped that library in all four SVG-only and grouped Wayland processes. The window used no X11 connection. All four failed the separate zero-libX11 loader check.

### Operator check for the live Wayland cursor (IN10)

`wp_cursor_shape_device_v1.set_shape` requires the serial from a real `wl_pointer.enter` for the test window. The socketpair tests verify the shape request and shared-memory cursor fallback on the wire. An unattended run leaves the physical pointer alone, so the live assertion can skip even when the dispatcher passes.

In a Wayland session with `WAYLAND_DISPLAY` set and the cursor-shape protocol available, run these two commands from the directory containing the published Linux test executable:

```sh
printf '%s\n' 'wayland-live/cursor-and-x2' > in10-allowlist.txt
env -u DISPLAY GPX_LINUX_BACKEND=wayland ./Gpx.Linux.Tests --only in10-allowlist.txt
```

As soon as the blue 320×240 window appears, move the physical pointer inside and hover for one second. The test waits up to two seconds for entry, requests the I-beam and checks a compositor round trip. Record a pass only if the named case reports one pass and zero skips. A skip leaves live cursor verification open.
