# Window chrome, decorations and display options (macOS)

Milestone 2 slice, lead, 2026-12-06. Reference: upstream zed @7c643f45 `crates/gpui/src/platform.rs` (PlatformWindow, WindowOptions),
`crates/gpui/src/window.rs` (Window API) and `crates/gpui_macos/src/window.rs` (macOS behavior). Clean-room: behavior was read from upstream,
the code is original. The titlebar drag rectangle uses the private AppKit selector described below.

Everything here is in `IPlatformWindow` (src/Gpx/Platform/Platform.cs) as additive members with defaults, forwarded by `Window`
(src/Gpx/Window/Window.System.cs), implemented on macOS in src/Gpx.Platform.Mac/MacWindow.Chrome.cs + native/src/gpx_window.m, and simulated
in the headless platform so app code is testable without a window server.

## Options (WindowOptions)

| Option | GPUI | macOS behavior | Test |
|---|---|---|---|
| `Titlebar` (AppearsTransparent, TrafficLightPosition) | `titlebar` | full-size content view under a transparent titlebar, title hidden; buttons at the given window px | Render chrome/window opened blurred… (M1) |
| `WindowBackground` | `window_background` | opaque / transparent / blurred (public NSVisualEffectView; upstream uses a private blur call) | Render chrome/background appearance… (M1) |
| `StartState` Windowed/Maximized/Fullscreen + `Bounds` as restore bounds | `window_bounds` | Maximized: open at Bounds, then zoom. Fullscreen: queues a native toggle on open, including hidden windows. The test records the request without changing Spaces | Render chrome/WindowOptions 2.1.6… (M1), Core system/WindowOptions start state… |
| `DisplayId` | `display_id` | centered in that screen's visible frame when Bounds is null | same |
| `Minimizable` | `is_minimizable` | drops NSWindowStyleMaskMiniaturizable | same |
| `TabbingIdentifier` | `tabbing_identifier` | NSWindow.tabbingIdentifier, tabbing mode Preferred, app-wide automatic tabbing on | same + M2 tabs test |
| `AppId`, `Decorations` | `app_id`, `window_decorations` | ignored on macOS (Linux/Wayland hints), as upstream | same |
| `Kind = Dialog` (new) | `WindowKind::Dialog` | titled, closable, no minimize button, no fullscreen. Attached as a sheet to `NSApp.mainWindow` (or its current sheet) when there is one, else a free-standing window. An NSPanel subclass (GpxNSPanel), as upstream (lane M; was NSWindow) | Render window-modes/A3 tests cover a main window, its attached sheet, hidden opens, detach on close and the free-standing case |
| `Kind = PopUp` | `WindowKind::PopUp` | lane M, as upstream: a non-activating NSPanel (`NSWindowStyleMaskNonactivatingPanel`: clicking it does not activate the app) at the pop-up level (101), `CanJoinAllSpaces \| FullScreenAuxiliary`, utility-window animation, can become key. Differences: Gpx keeps it borderless (upstream: a titled full-size-content panel) | Render window-kinds/PopUp, Floating and Dialog are panels… (class, style, level, collection behavior, animation, key/main eligibility, shown without activating) |
| `Kind = Floating` | `WindowKind::Floating` | NSPanel at the floating level (lane M; was NSWindow). AppKit's NSPanel default `hidesOnDeactivate = YES` is kept, as upstream: floating panels and dialogs hide while the app is inactive (the non-activating pop-up does not) | same |
| `Kind = AnchoredPopup` + `Popup` (`PopupOptions`: parent, anchor rect, anchor, gravity, constraint adjustment, offset, grab) | `WindowKind::AnchoredPopup(PopupOptions)` | **rejected** with `PopupNotSupportedException` ("popups are not supported on this platform"), exactly as upstream `MacPlatform::open_window` (upstream implements it on Wayland only). Use an in-window `Ui.Deferred(Ui.Anchored()…)` overlay instead | Render window-kinds/AnchoredPopup is rejected… (platform + core App path, no window created); Core system/lane M: WindowKind.AnchoredPopup is rejected… (headless rejects too; option defaults and flag values as upstream) |
| `UseDisplayP3` (new) | `use_display_p3` | the window's CAMetalLayer colorspace is Display P3 (scene colors are read as P3). Applies to the Metal and wgpu lanes (both draw to that layer) | Render chrome/M2: … Display P3 layer… |

## Window members

| Window / IPlatformWindow | GPUI | macOS | Headless | Test |
|---|---|---|---|---|
| `WindowTitle()` / `Title` | `window_title` / `get_title` | NSWindow.title | stored | Render + Core M2 chrome |
| `IsResizable`, `IsMinimizable` | `is_resizable`, `is_minimizable` | from WindowOptions (pop-ups: neither; dialogs: not minimizable) | from WindowOptions | Render + Core |
| `SetDocumentPath(path?)`, `DocumentPath` | `set_document_path` | representedFilename (proxy icon, AXDocument); window buttons are re-placed afterwards (also after SetTitle), as upstream | stored | Render + Core |
| `TitlebarDoubleClick()` | `titlebar_double_click` | reads the user setting NSGlobalDomain `AppleActionOnDoubleClick` (read-only): None → nothing; Minimize → minimize if minimizable; Maximize, Fill or unset → zoom if resizable. "Fill" uses public `zoom:` (upstream calls private `_zoomFill:`). Runs synchronously (upstream defers to the next run-loop turn) | `TitlebarDoubleClickAction` simulates the setting | Render: every branch via `MacWindow.PerformTitlebarAction` except a real minimize (not driven: Dock animation); Core: all branches |
| `SetTrafficLightPosition(p)` | `set_traffic_light_position` | moves close/minimize/zoom to p (window px, top-left); kept across resize, title and document-path changes | stored | Render (close button read back at 14,20) |
| `SetNativeTitlebarVisibility(bool)` | `set_native_titlebar_visibility` | hides/shows the NSTitlebarContainerView (title + buttons), found from the close button like upstream | stored | Render (container hidden state read back) |
| `WindowControls()` | `window_controls` | all true (upstream's default on macOS) | all true | Render + Core |
| `WindowDecorations()`, `RequestDecorations()` | `window_decorations`, `request_decorations` | always Server; requests ignored | Client when requested or opened Client | Render + Core |
| `RequestAttention()` | `request_attention` | informational Dock bounce, only while the window is not key. **Not driven on macOS** (visible outside the app) | counts requests while inactive | Core |
| `Visibility`, `IsVisible`, `ObserveWindowVisibility` | `visibility`, `is_visible`, `observe_window_visibility` | NSWindow occlusion state; observers run once per change (native reports changes only) | `SimulateVisibility` | Render (callback once per change, value = state) + Core |
| `IsWindowHovered` | `is_window_hovered` | = IsActive (as upstream on macOS) | = IsActive | — |
| `TabbedWindows()`, `TabBarVisible` | `tabbed_windows`, `tab_bar_visible` | NSWindow.tabbedWindows mapped back to Gpx window handles (null when not tabbed), tabGroup.isTabBarVisible | simulated groups | Render (2 windows merged, third with another id excluded) + Core |
| `MergeAllWindows()` | `merge_all_windows` | `mergeAllWindows:` on the main queue (async, as upstream) | groups windows with the same identifier | Render + Core |
| `MoveTabToNewWindow()` | `move_tab_to_new_window` | `moveTabToNewWindow:` (async). Upstream then calls `makeKeyAndOrderFront:` (focus for an active app); Gpx keeps background windows where they are and orders GPX_NO_ACTIVATE windows front without focus. AppKit itself makes the moved tab key only in an active app | leaves the group | Render (moved tab separate and visible; app inactive, no key window, front app unchanged, no activation) + Core |
| `ObserveSystemWindowTabActions(f)` / `IPlatformWindow.OnSystemWindowTabAction` | platform `on_move_tab_to_new_window`, `on_merge_all_windows`, `on_select_next_tab`, `on_select_previous_tab`, `on_toggle_tab_bar` | lane M. Gpx windows are GpxNSWindow/GpxNSPanel subclasses overriding `moveTabToNewWindow:`, `mergeAllWindows:`, `selectNextTab:`, `selectPreviousTab:`, `toggleTabBar:`: AppKit's behavior runs (super), toggle re-places the traffic lights, then the action is reported as `SystemWindowTabAction`. Differences: upstream replaces AppKit's next/previous tab switch with its app-wide `SystemWindowTabController` and feeds all five into it; Gpx keeps AppKit's switch and reports it to its system tab controller. In an app that is not active AppKit does not switch the selected tab (observed: `tabGroup.selectedWindow` unchanged) | `SimulateSystemWindowTabAction` does what AppKit does (merge keeps the merging tab selected, next/previous wrap, toggle flips the bar, move) and reports | Render window-kinds/Window-menu tab actions… via `MacWindow.SendSystemWindowTabAction` = `[NSApp sendAction:to:from:]`, the call a menu item makes once AppKit picked its target (menu targeting itself needs a key window, so not driven); Core system/lane M: Window-menu tab actions… |
| `ToggleWindowTabOverview()` | `toggle_window_tab_overview` | `toggleTabOverview:`. **Not driven** (full-window overview on the shared screen) | counted | — |
| `SetTabbingIdentifier(id?)` | `set_tabbing_identifier` | sets the identifier; null turns automatic tabbing off (mode Automatic, app-wide flag off) | stored | Render + Core |
| `NativeWindowState()`, `RestoreNativeWindowState()` | `native_window_state`, `restore_native_window_state` | keyed archive of `encodeRestorableStateWithCoder:` (secure coding; a public archiver delegate drops the window/view objects as upstream's does); null while fullscreen; restore via `restoreStateWithCoder:`, invalid data ignored. Upstream's macOS 15 Space-restoration workaround (private `_windowRestorationOptions` override) is not ported | text blob of origin/size/zoom | Render (move + resize, restore, frame back within 1 px; garbage ignored) + Core |

All macOS tests open background windows of an Accessory-policy app (WindowTests.P: `Background = true`): nothing is activated, nothing goes
fullscreen, the Dock is not bounced, no screen capture, no user defaults are written.

## No-activation modes (GPX_NO_ACTIVATE, Background) — lane M, 2026-12-06

The guarantee: a Gpx process in GPX_NO_ACTIVATE or Background mode never becomes the active app, never has a key window, and the user's
frontmost app keeps focus. Checked by `MacPlatform.DescribeFocus()` (NSApp.isActive, keyWindow, mainWindow, frontmost app, activation
count, dropped requests), `MacPlatform.ActivationCount` and a stderr warning `[gpx] warning: the app became active in no-activation mode`.

Before lane M the test process did become the active app, which made "chrome/M2: native tabs … the moved tab did not take focus" fail
(AppKit makes a moved tab key in an active app). Two causes, both measured (raw output under results/M/):

1. A process launched by the frontmost app is still "launching" for the window server until it first asks AppKit for an event. A window
   ordered in before that (even `orderBack:` of an Accessory app) makes the window server activate the process and key that window: a
   KitDefined subtype-1 "app activated" event arrives in the first pump (probe1, probe4–6). `finishLaunching` alone, a run-loop pass or
   draining the main queue do not help (probe5, p9a, p9q); one non-dequeuing `nextEventMatchingMask:` peek before the first window does
   (p10e ×3). Gpx now finishes launching and checks in that way before its first window in these modes (`gpx_app_ensure_launched`).
   `Run()`-mode apps (examples, smoke, bench) were not affected (runmode-counter-bg0*).
2. `-[NSAlert beginSheetModalForWindow:completionHandler:]` calls `[NSApp activateIgnoringOtherApps:]` for every sheet; the request was
   honoured when the sheet's window closed (prompt-swizzle). Gpx's NSApplication subclass (GpxApplication, like upstream's
   GPUIApplication) drops such implicit requests in these modes and counts them (`MacPlatform.DroppedActivationRequests`); an explicit
   `IPlatform.Activate` still goes through outside GPX_NO_ACTIVATE.

Tests: Render focus/no-activation launch (a fresh child process whose first act is opening a window; fails without the fix, see
fix1-negative-control), focus/no-activation mode… (start of the window tests), chrome/no-activation mode: still never activated after the
chrome tests, the prompt test's no-activation assertion, and the native-tabs test. The launch check only proves something when the
frontmost app launched the process tree (an agent or terminal in front), which is how tests normally run.

## WindowOptions audit for macOS (A3, lane M2, 2026-12-06)

Every `WindowOptions` member, what macOS does with it, and the background-window test that reads it back from AppKit (Render suite; windows of
the Accessory-policy, background-mode test app: nothing is activated). Upstream reference: `crates/gpui/src/platform.rs` WindowOptions and
`crates/gpui_macos/src/window.rs` open_window @7c643f45.

| WindowOptions member | GPUI | macOS | Test (Render group/test) |
|---|---|---|---|
| `Title` | `titlebar.title` | NSWindow.title | window-options/A3: Title, Bounds, MinSize… |
| `Bounds` | `window_bounds` (Windowed bounds) | content rect, Gpx screen coordinates (top-left of the primary display, y down); null = 1024×700 centered | same (content rect read back) + window/screen geometry… |
| `MinSize` | `window_min_size` | NSWindow.contentMinSize | window-options/A3: Title, Bounds, MinSize… |
| `Focus` | `focus` | upstream: makeKeyAndOrderFront when focus && show. Gpx: the same outside the no-activation modes; in GPX_NO_ACTIVATE / Background mode a window is never made key (it would activate the app), whatever Focus says | window-options/A3: Show=false opens hidden; Focus never keys… (key=0 for Focus true and false, activation count unchanged). Keying in an active app is **not driven** (needs activation) |
| `Show` | `show` | false: the window is created but not ordered in | same (visible=0) |
| `Resizable` | `is_resizable` | NSWindowStyleMaskResizable; no fullscreen-primary behavior when not resizable | window-options/A3: Title, Bounds… (resizable=0, fullscreen_primary=0) |
| `Movable` | `is_movable` | NSWindow.movable | same + chrome/popup and floating kinds, edited flag, movable |
| `Kind` (Normal, PopUp, Floating, Dialog, AnchoredPopup) | `kind` | see the Options table above, including the sheet-parent and free-standing paths | window-modes/A3/dialogs attach…, window-kinds/PopUp, Floating and Dialog are panels…, window-kinds/AnchoredPopup is rejected…, chrome/M2: Dialog kind… |
| `BackgroundColor` | — (Gpx) | NSWindow.backgroundColor (sRGB) and the layer's opacity; the color shown before the first frame | window-options/A3: Title, Bounds… (bg read back) |
| `Renderer` | — (Gpx) | lane choice: Metal, CoreGraphics or a registered external renderer (wgpu); GPX_RENDERER overrides | same (CoreGraphics lane) + window/coregraphics window renderer, window/external renderer factory… |
| `WindowBackground` | `window_background` | Options table above | chrome/background appearance… |
| `Titlebar` | `titlebar` | Options table above | chrome/window opened blurred with a transparent titlebar… |
| `StartState` | `window_bounds` Maximized/Fullscreen | Maximized: zoom after opening; Fullscreen: queues the native fullscreen request even with `Show=false` | window-modes/A3/fullscreen start requests native fullscreen for shown and hidden windows (recording), chrome/WindowOptions 2.1.6… |
| `DisplayId` | `display_id` | centered on that display's visible frame when Bounds is null | chrome/WindowOptions 2.1.6… |
| `Minimizable` | `is_minimizable` | NSWindowStyleMaskMiniaturizable | chrome/WindowOptions 2.1.6… |
| `TabbingIdentifier` | `tabbing_identifier` | Options table above | chrome/WindowOptions 2.1.6…, chrome/M2: native tabs… |
| `UseDisplayP3` | `use_display_p3` | CAMetalLayer colorspace Display P3 | chrome/M2: title, document path, … Display P3 layer… |
| `AppId` | `app_id` | **ignored** (upstream: used by Linux desktop environments; gpui_macos does not read it) | window-options/A3: AppId, Decorations, Popup… (window unchanged) |
| `Decorations` | `window_decorations` | **ignored**, always server-side (upstream: "X11 and Wayland") | same + chrome/M2 controls/decorations |
| `Popup` | the PopupOptions inside `WindowKind::AnchoredPopup` | ignored for every other kind; with Kind = AnchoredPopup the window is rejected (PopupNotSupportedException), as upstream on macOS | window-kinds/AnchoredPopup is rejected… |
| `InactiveFrameInterval`, `LowPowerFrameInterval`, `ThermalFrameInterval` (lane M2) | `inactive_frame_interval`, `low_power_frame_interval`, `thermal_frame_interval` | carried by the platform and **applied by the core frame loop** (lane C1, src/Gpx/Window/Window.FrameThrottle.cs, as upstream window.rs minimum_frame_interval); the NSWindow itself does not change. Measured on a real background window: "Frame throttle on macOS" below | window-options/A3: AppId, Decorations, Popup… (window unchanged); Core system/lane M2: … frame-interval policy …; Render throttle/M3/A9: … |
| `AppOwnsTitlebarDrag` | `app_owns_titlebar_drag` | The content view returns its bounds for the private AppKit titlebar-drag selector when enabled and an empty rectangle by default. `Movable` is independent. | window-modes/A3/app-owned titlebar drag follows view bounds independently of Movable |
| — | `icon` | X11-only upstream option; inapplicable on macOS | — |

## Clipboard, Find pasteboard and power state (lane M2, 2026-12-06)

Not window chrome, recorded here with the other macOS platform behavior. Types: src/Gpx/Platform/Clipboard.cs; macOS:
src/Gpx.Platform.Mac/MacPasteboard.cs, MacPlatform.Clipboard.cs, MacPlatform.Power.cs, native/src/gpx_app.m.

- `IPlatform.ReadFromClipboard` / `WriteToClipboard(ClipboardItem)` (GPUI read_from_clipboard / write_to_clipboard, gpui_macos pasteboard.rs):
  reading prefers file paths (filenames list, else file URLs; the paths' text follows as a second entry), then UTF-8 text with metadata
  (kept only while the stored text hash matches), then the first image type in ImageFormat order (PNG, JPEG, WebP, GIF, SVG, BMP, TIFF,
  ICO, PNM by UTI; an image type whose data is empty is skipped — AppKit offers derived types such as TIFF that convert to nothing when it
  cannot decode the source; upstream would return an empty image. As upstream, a valid ICO or PNM image reads back as AppKit's TIFF
  conversion because TIFF comes first in that order). Writing: no entries clears; one string writes text + hash + metadata; one image writes its bytes under its UTI; one
  paths entry writes nothing (as upstream); several entries write their strings joined with the first metadata. Differences: metadata
  pasteboard types are `gpx-text-hash` / `gpx-metadata` and the hash is FNV-1a 64 (upstream: `zed-*` types, SeaHash), so metadata does
  not travel between Zed and Gpx apps; text written by any app is read either way.
- `ReadFromClipboardAsync`: macOS completes at once (upstream default); a failing platform fails the task with ClipboardReadException.
- `ReadFromFindPasteboard` / `WriteToFindPasteboard` (NSPasteboardNameFind). Tests never touch the system pasteboards: GPX_PASTEBOARD_NAME (set
  by ./gx test) also makes the Find pasteboard private (`<name>.find`, or GPX_FIND_PASTEBOARD_NAME / MacPlatformOptions.FindPasteboardName);
  the clipboard tests switch to fresh private pasteboards and assert that before the first write.
- `ThermalState` / `PowerMode` + change callbacks: NSProcessInfo, see coord/issues/M2-root-frame-throttle-contract.md. Tests post the real
  notification names on a private NSNotificationCenter; the system state is never changed.
- Headless: items stored as written; `SimulatedClipboardReadDelayMs` / `SimulatedClipboardReadError` for the async read;
  `SimulateThermalStateChange` / `SimulatePowerModeChange`.
- Tests: Render clipboard/*, power/*, dispatcher/* (X2 real threads), window-options/*; Core system/lane M2: ….

## Frame throttle on macOS (lane M3, 2026-12-06)

The core throttle (lane C1; upstream window.rs minimum_frame_interval, FramePacer, InputRateTracker) measured on real background NSWindows
driven by their CADisplayLink. Tests: tests/Gpx.Render.Tests/MacFrameThrottleTests.cs, group `throttle/`. Each test opens a window in the
no-activation mode (never key, so always inactive), renders a view that calls `RequestAnimationFrame()` from every render (continuous
demand, no input), and counts `Window.Diagnostics.Frames` plus render timestamps over a 1.0 s wall-clock window, pumping the run loop only.

| Test | What it shows |
|---|---|
| inactive window, default options | `MinimumFrameInterval` = 33.333 ms, frames deferred (`ThrottledFrames` > 0), frame count and median gap inside the bounds below |
| `InactiveFrameInterval = 100 ms` | the limit follows the option (about 10 frames per second) |
| all three limits `null` | display rate, nothing deferred, a frame on (almost) every display-link tick |
| `GPX_FRAME_THROTTLE=0`, default options | same as above: the env var (read when the App is created) turns the limits off |
| `ForceRender` during a throttled run | 5 window resizes (AppKit `-setFrameSize:` → `win_frame(force)`, the live-resize redraw) each draw exactly one frame inside the resize call, none deferred; the 33 ms limit applies again right after |

Bounds (I = the limit, P = display-link period measured in the same run, W = measured seconds):
- at most `floor((1000·W + 1 + I/4) / I) + 1` frames: frame slots are at least I apart, a frame may run 1 ms early (FramePacer tolerance)
  and up to I/4 late without moving the cadence;
- at least `floor(1000·W / (I + P + 8)) − 1` frames: a deferred frame is re-requested by a timer at its deadline and then waits for the
  next display-link tick, so a gap is at most I + P; 8 ms covers timer and run-loop latency on a busy machine. On a 60 Hz panel P = 16.7 ms
  is more than I/4, so each late frame restarts the cadence and the rate can fall toward 1000/(I+P) ≈ 20; this is why the lower bound is
  that wide even though a 120 Hz panel gives 29–30;
- median gap within [I − 1.5, I + P + 1.5] ms and shortest gap at least 3/4·I − 2 ms (a frame up to I/4 late keeps the cadence, so the next
  gap can be that much shorter);
- unlimited runs: at least 45 frames/s and at least 90 % of the display-link ticks.

Distribution over 10 runs of the full Render suite (MacBook panel at 120 Hz, P = 8.33 ms; raw lines in
results/M3/render-x10/m3-measurements.txt, table in results/M3/render-x10/throttle-distribution.txt):

| Scenario | frames in 1 s (min / median / max) | deferred | gap p50 (ms) | gap min / max (ms, over all runs) |
|---|---|---|---|---|
| inactive, default 33.3 ms | 29 / 30 / 30 | 29–30 | 33.33–33.35 | 33.19 / 41.70 |
| inactive, 100 ms | 10 / 10 / 10 | 10 | 99.99–100.03 | 91.66 / 108.35 |
| limits null | 120 / 120 / 122 | 0 | 8.32–8.34 | 2.44 / 14.61 |
| GPX_FRAME_THROTTLE=0 | 120 / 121 / 122 | 0 | 8.17–8.33 | 1.36 / 16.13 |
| default + 5 forced resizes | 32 / 33 / 34 | 28–30 | 33.33–33.34 | 0.83 / 41.89 |

Each forced resize drew its frame inside the call (+1 frame, +0 deferred, 1.4–9.2 ms per call including the synchronous Metal present) in
all 50 resizes. Bounds for these runs: default 19–31 frames, 100 ms 7–11 frames. The same group passed in the two Native AOT runs
(results/M3/aot-render). Not measured on macOS: Low Power Mode and thermal limits (cannot be forced on a shared Mac; Core
frame-throttle/* tests cover them), and the high-rate-input exception (needs ≥ 60 real input events per second into a background window;
Core tests cover the tracker).

## Secure text fields (lane M3, 2026-12-06)

- Accessibility: a node with `AccessibilityNode.IsSecure` (`.AriaSecure()`, Gpx.Components `TextInput.Secure`, Kit `TextField.Secure()`)
  is exposed like NSSecureTextField. Details in [ACCESSIBILITY.md](ACCESSIBILITY.md#secure-password-fields-on-macos-lane-m3).
- Secure event input: NSSecureTextField turns on Carbon secure event input while it is edited in the key window, so other processes'
  event taps cannot read the keystrokes. Upstream GPUI @7c643f45 never does this (no call in gpui_macos; AccessKit only maps the role).
  Gpx follows the AppKit convention in src/Gpx.Platform.Mac/MacSecureEventInput.cs: the mode is held only while a key window's focused
  input is secure, Gpx holds at most one enable per process, and it is released when focus leaves the field, the window resigns key (AppKit
  also sends that when the app deactivates), the window closes or is disposed, or the process exits (the OS also drops it at exit).
  While it is on, macOS limits input sources to Roman ones, as for NSSecureTextField.
- The core reports secure focus through the input handler. `MacWindow.SetInputHandler` updates the native focus state on handler changes and frames.
- Tests (Render `secure-text-mac/`): balance with a recording backend (background window never takes the mode; key + secure focus enables
  once; a second secure window shares it; blur, resign key, close and dispose each disable; enables = disables at the end), and one real
  Carbon enable/disable that checks `IsSecureEventInputEnabled` (10/10 runs: before false, during true, after false).

## Open with system and display changes (lane M4, 2026-12-06)

`App.OpenWithSystem(path)` (GPUI `open_with_system`) runs `/usr/bin/open -- <path>` on a background thread and returns at once, as
gpui_macos platform.rs does. The path is passed verbatim as one argv entry (no shell); `--` keeps a path that starts with `-` from being
read as an option. A non-zero exit or a launch failure is written to stderr, never thrown. `open` activates the application that opens
the file; that is the requested behaviour, so tests never reach the real launcher on the shared Mac.

Display changes: the NSApplicationDidChangeScreenParametersNotification observer (posted when a display is connected, disconnected,
rearranged or changes mode, which includes its refresh rate) calls the `IPlatform.OnDisplaysChanged` callbacks on the main thread, on a
later main-queue turn (never inside the notification post, as upstream). The core then re-reads `Displays` (live NSScreen list), diffs it
and notifies `App.ObserveDisplays`.

Tests (tests/Gpx.Render.Tests/MacOpenDisplaysTests.cs, group `open-displays-mac/`): the launcher is replaced and the exact program and argv
are checked (background thread, fire and forget, errors logged); the default launcher runs only inert programs (`/usr/bin/true`,
`/usr/bin/false`, `/bin/sh -c` argument check). Display tests post the real notification inside the test process only and simulate a
changed screen list through an internal seam; no display setting is touched. Not tested on macOS: a physical connect/disconnect or a real
mode change (needs someone at the machine).

## Fullscreen, sheets and remaining Mac checks

`Window.ToggleSimpleFullscreen()` makes the window borderless and sizes it to its screen in the current Space. The first such window saves the application's presentation options. The last exit, close or disposal restores them. A recording covers two windows entering and leaving. A background AppKit test applies the style and frame changes at a small size and checks the first responder. The native fullscreen startup test records the deferred request for shown and hidden windows.

The sheet tests use real AppKit panels and a test-owned main window. They cover attachment to that window and to its existing sheet, hidden opens, detachment on close and the free-standing case when there is no main window. All seven window-mode cases passed in three macOS JIT Render runs and one fresh osx-arm64 Native AOT run, each with 172 passing tests. [Window-mode tests](../tests/Gpx.Render.Tests/MacWindowModesTests.cs).

The private titlebar selector's response rectangle was read back. Physical mouse dragging, real fullscreen Space transitions and animations, and visible menu-bar and Dock behavior still need a person at a Mac. Tab overview, tab selection in an active app and restoring the original Space also remain unverified. Low Power Mode and thermal pressure have headless coverage only here.

On macOS, anchored native popups are rejected. The separate platform reports describe Windows and X11 window kinds and their host evidence. [Platform reports](PLATFORMS.md).

Quick Look previews, client corner radii and native Wayland layer-shell windows remain outside this Mac implementation. The macOS window icon option is inapplicable because the pinned upstream defines it for X11 only.
