# Window chrome, decorations and display options (macOS)

Reference: upstream zed @7c643f45 `crates/gpui/src/platform.rs` (PlatformWindow, WindowOptions), `crates/gpui/src/window.rs` (Window
API) and `crates/gpui_macos/src/window.rs` (macOS behavior). Behavior was read from upstream; the code is original. The titlebar drag
rectangle uses a private AppKit selector (see `AppOwnsTitlebarDrag`).

The public [Window API](../src/Gpx/Window/Window.System.cs) delegates to the
[platform contracts](../src/Gpx/Platform/PlatformWindow.cs). Native tabs, titlebar controls and state restoration
are optional. Only macOS and the headless simulator implement `IWindowTabs`, `IWindowTitlebar` and
`IWindowRestoration`. Other hosts keep the documented no-op, false and null behavior.
[WindowSubscriptions](../src/Gpx/Window/WindowSubscriptions.cs) owns the observer lists and detaches the native callbacks on close.

## Window members

| Window / backend | GPUI | macOS | Headless | Test |
|---|---|---|---|---|
| `WindowTitle()` / `Title` | `window_title` / `get_title` | NSWindow.title | stored | Render + Core M2 chrome |
| `IsResizable`, `IsMinimizable` | `is_resizable`, `is_minimizable` | from WindowOptions (pop-ups: neither; dialogs: not minimizable) | from WindowOptions | Render + Core |
| `SetDocumentPath(path?)`, `DocumentPath` | `set_document_path` | representedFilename (proxy icon, AXDocument); window buttons re-placed afterwards (also after SetTitle), as upstream | stored | Render + Core |
| `TitlebarDoubleClick()` | `titlebar_double_click` | reads NSGlobalDomain `AppleActionOnDoubleClick` (read-only): None → nothing; Minimize → minimize if minimizable; Maximize, Fill or unset → zoom if resizable. "Fill" uses public `zoom:` (upstream: private `_zoomFill:`). Synchronous (upstream defers a run-loop turn) | `TitlebarDoubleClickAction` simulates the setting | Render: every branch via `MacWindow.PerformTitlebarAction` except a real minimize; Core: all branches |
| `SetTrafficLightPosition(p)` | `set_traffic_light_position` | moves close/minimize/zoom to p (window px, top-left); kept across resize, title and document-path changes | stored | Render (close button read back at 14,20) |
| `SetNativeTitlebarVisibility(bool)` | `set_native_titlebar_visibility` | hides/shows the NSTitlebarContainerView (title + buttons), found from the close button like upstream | stored | Render |
| `WindowControls()` | `window_controls` | all true (upstream's macOS default) | all true | Render + Core |
| `WindowDecorations()`, `RequestDecorations()` | `window_decorations`, `request_decorations` | always Server; requests ignored | Client when requested or opened Client | Render + Core |
| `RequestAttention()` | `request_attention` | informational Dock bounce, only while not key. **Not driven on macOS** (visible outside the app) | counts requests while inactive | Core |
| `Visibility`, `IsVisible`, `ObserveWindowVisibility` | `visibility`, `is_visible`, `observe_window_visibility` | NSWindow occlusion state; observers run once per change | `SimulateVisibility` | Render + Core |
| `TabbedWindows()`, `TabBarVisible` | `tabbed_windows`, `tab_bar_visible` | NSWindow.tabbedWindows mapped to Gpx handles (null when not tabbed), tabGroup.isTabBarVisible | simulated groups | Render + Core |
| `MergeAllWindows()` | `merge_all_windows` | `mergeAllWindows:` on the main queue (async, as upstream) | groups windows with the same identifier | Render + Core |
| `MoveTabToNewWindow()` | `move_tab_to_new_window` | `moveTabToNewWindow:` (async). Upstream then calls `makeKeyAndOrderFront:`; Gpx keeps background windows where they are and orders GPX_NO_ACTIVATE windows front without focus. AppKit makes the moved tab key only in an active app | leaves the group | Render (no activation) + Core |
| `ObserveSystemWindowTabActions(f)` / `IWindowTabs.OnSystemWindowTabAction` | `on_move_tab_to_new_window`, `on_merge_all_windows`, `on_select_next_tab`, `on_select_previous_tab`, `on_toggle_tab_bar` | GpxNSWindow/GpxNSPanel override `moveTabToNewWindow:`, `mergeAllWindows:`, `selectNextTab:`, `selectPreviousTab:`, `toggleTabBar:`: AppKit's behavior runs (super), toggle re-places the traffic lights, then the action is reported as `SystemWindowTabAction`. Upstream replaces AppKit's next/previous switch with its app-wide `SystemWindowTabController`; Gpx keeps AppKit's switch and reports it. An inactive app does not switch the selected tab | `SimulateSystemWindowTabAction` mimics AppKit (merge keeps the merging tab selected, next/previous wrap, toggle flips the bar, move) and reports | Render via `MacWindow.SendSystemWindowTabAction` = `[NSApp sendAction:to:from:]` (menu targeting needs a key window, not driven); Core |
| `ToggleWindowTabOverview()` | `toggle_window_tab_overview` | `toggleTabOverview:`. **Not driven** (full-window overview on the shared screen) | counted | — |
| `SetTabbingIdentifier(id?)` | `set_tabbing_identifier` | sets the identifier; null turns automatic tabbing off (mode Automatic, app-wide flag off) | stored | Render + Core |
| `NativeWindowState()`, `RestoreNativeWindowState()` | `native_window_state`, `restore_native_window_state` | keyed archive of `encodeRestorableStateWithCoder:` (secure coding; a public archiver delegate drops window/view objects as upstream's does); null while fullscreen; restore via `restoreStateWithCoder:`, invalid data ignored. Upstream's macOS 15 Space-restoration workaround (private `_windowRestorationOptions`) is not ported | text blob of origin/size/zoom | Render (frame back within 1 px; garbage ignored) + Core |

All macOS tests open background windows of an Accessory-policy app (WindowTests.P: `Background = true`): nothing is activated, nothing
goes fullscreen, the Dock is not bounced, no screen capture, no user defaults are written.

## No-activation modes (GPX_NO_ACTIVATE, Background)

A Gpx process in GPX_NO_ACTIVATE or Background mode never becomes the active app, never has a key window, and the user's frontmost app
keeps focus. `MacPlatform.DescribeFocus()` (NSApp.isActive, keyWindow, mainWindow, frontmost app, activation count, dropped requests)
and `MacPlatform.ActivationCount` check it; a violation prints `[gpx] warning: the app became active in no-activation mode`.

Two AppKit behaviors had to be handled:
1. A process launched by the frontmost app counts as "launching" until it first asks AppKit for an event. A window ordered in before
   that (even `orderBack:` of an Accessory app) makes the window server activate the process and key the window. `finishLaunching`, a
   run-loop pass or draining the main queue do not help; one non-dequeuing `nextEventMatchingMask:` peek does. Gpx finishes launching
   that way before its first window in these modes (`gpx_app_ensure_launched`). `Run()`-mode apps were not affected.
2. `-[NSAlert beginSheetModalForWindow:completionHandler:]` calls `[NSApp activateIgnoringOtherApps:]` for every sheet. Gpx's
   NSApplication subclass (GpxApplication, like upstream's GPUIApplication) drops such implicit requests in these modes and reports the
   count in its focus description; an explicit `IPlatformBackend.Activate` still goes through outside GPX_NO_ACTIVATE.

Tests: Render focus/no-activation launch (a fresh child process whose first act is opening a window), focus/no-activation mode…,
chrome/no-activation mode, the prompt test's no-activation assertion and the native-tabs test. The launch check proves something only
when the frontmost app launched the process tree (a terminal or IDE in front), which is how tests normally run.

## WindowOptions audit for macOS

Every `WindowOptions` member, what macOS does with it, and the background-window Render test that reads it back from AppKit. Upstream:
`crates/gpui/src/platform.rs` WindowOptions and `crates/gpui_macos/src/window.rs` open_window @7c643f45.

| WindowOptions member | GPUI | macOS | Test (Render group/test) |
|---|---|---|---|
| `Title` | `titlebar.title` | NSWindow.title | window-options/A3: Title, Bounds, MinSize… |
| `Bounds` | `window_bounds` (Windowed bounds) | content rect, Gpx screen coordinates (top-left of the primary display, y down); null = 1024×700 centered | same (content rect read back) + window/screen geometry… |
| `MinSize` | `window_min_size` | NSWindow.contentMinSize | window-options/A3: Title, Bounds, MinSize… |
| `Focus` | `focus` | upstream: makeKeyAndOrderFront when focus && show. Gpx: the same outside the no-activation modes; in GPX_NO_ACTIVATE / Background mode a window is never made key, whatever Focus says | window-options/A3: Show=false opens hidden; Focus never keys… Keying in an active app is **not driven** |
| `Show` | `show` | false: created but not ordered in | same (visible=0) |
| `Resizable` | `is_resizable` | NSWindowStyleMaskResizable; no fullscreen-primary behavior when not resizable | window-options/A3: Title, Bounds… |
| `Movable` | `is_movable` | NSWindow.movable | same + chrome/popup and floating kinds, edited flag, movable |
| `Kind = Dialog` | `WindowKind::Dialog` | GpxNSPanel (NSPanel subclass, as upstream): titled, closable, no minimize, no fullscreen. Attached as a sheet to `NSApp.mainWindow` (or its current sheet) when there is one, else free-standing | window-modes/A3/dialogs attach… (main window, its sheet, hidden opens, detach on close, free-standing), chrome/M2: Dialog kind… |
| `Kind = PopUp` | `WindowKind::PopUp` | as upstream: non-activating NSPanel (`NSWindowStyleMaskNonactivatingPanel`) at the pop-up level (101), `CanJoinAllSpaces \| FullScreenAuxiliary`, utility-window animation, can become key. Gpx keeps it borderless (upstream: titled full-size-content panel) | window-kinds/PopUp, Floating and Dialog are panels… |
| `Kind = Floating` | `WindowKind::Floating` | NSPanel at the floating level; NSPanel's `hidesOnDeactivate = YES` is kept, as upstream, so floating panels and dialogs hide while the app is inactive (the pop-up does not) | same |
| `Kind = AnchoredPopup`, `Popup` (`PopupOptions`: parent, anchor rect, anchor, gravity, constraint adjustment, offset, grab) | `WindowKind::AnchoredPopup(PopupOptions)` | **rejected** with `PopupNotSupportedException`, as upstream `MacPlatform::open_window` (upstream implements it on Wayland only); use an in-window `Ui.Deferred(Ui.Anchored()…)` overlay. `Popup` is ignored for other kinds | window-kinds/AnchoredPopup is rejected… (no window created); Core checks it too (headless rejects; defaults and flags as upstream) |
| `BackgroundColor` | — (Gpx) | NSWindow.backgroundColor (sRGB) and layer opacity; the color shown before the first frame | window-options/A3: Title, Bounds… (bg read back) |
| `Renderer` | — (Gpx) | lane: Metal, CoreGraphics or a registered external renderer (wgpu); GPX_RENDERER overrides | same + window/coregraphics window renderer, window/external renderer factory… |
| `WindowBackground` | `window_background` | opaque / transparent / blurred (public NSVisualEffectView; upstream uses a private blur call) | chrome/background appearance… |
| `Titlebar` (AppearsTransparent, TrafficLightPosition) | `titlebar` | full-size content view under a transparent titlebar, title hidden; buttons at the given window px | chrome/window opened blurred with a transparent titlebar… |
| `StartState` (Windowed/Maximized/Fullscreen, `Bounds` = restore bounds) | `window_bounds` Maximized/Fullscreen | Maximized: open at Bounds, then zoom. Fullscreen: queues the native toggle on open, even with `Show=false` | window-modes/A3/fullscreen start requests native fullscreen… (recorded, Spaces unchanged), chrome/WindowOptions 2.1.6…, Core system/WindowOptions start state… |
| `DisplayId` | `display_id` | centered on that display's visible frame when Bounds is null | chrome/WindowOptions 2.1.6… |
| `Minimizable` | `is_minimizable` | NSWindowStyleMaskMiniaturizable | chrome/WindowOptions 2.1.6… |
| `TabbingIdentifier` | `tabbing_identifier` | NSWindow.tabbingIdentifier, tabbing mode Preferred, app-wide automatic tabbing on | chrome/WindowOptions 2.1.6…, chrome/M2: native tabs… |
| `UseDisplayP3` | `use_display_p3` | CAMetalLayer colorspace Display P3 (scene colors read as P3), for the Metal and wgpu lanes | chrome/M2: … Display P3 layer… |
| `AppId` | `app_id` | **ignored** (Linux desktop hint; gpui_macos does not read it) | window-options/A3: AppId, Decorations, Popup… |
| `Decorations` | `window_decorations` | **ignored**, always server-side (upstream: "X11 and Wayland") | same + chrome/M2 controls/decorations |
| `InactiveFrameInterval`, `LowPowerFrameInterval`, `ThermalFrameInterval` | `inactive_frame_interval`, `low_power_frame_interval`, `thermal_frame_interval` | **applied by the core frame loop** (src/Gpx/Window/Window.FrameThrottle.cs, as upstream minimum_frame_interval); the NSWindow is unchanged. See "Frame throttle on macOS" | window-options/A3: AppId, Decorations, Popup…; Core frame-interval tests; Render throttle/M3/A9: … |
| `AppOwnsTitlebarDrag` | `app_owns_titlebar_drag` | when enabled, the content view returns its bounds for the private AppKit titlebar-drag selector; by default an empty rectangle. Independent of `Movable` | window-modes/A3/app-owned titlebar drag follows view bounds independently of Movable |
| — | `icon` | X11-only upstream option; inapplicable on macOS | — |

## Clipboard, Find pasteboard and power state

Recorded here with the other macOS platform behavior. Types: src/Gpx/Platform/Clipboard.cs; macOS: src/Gpx.Platform.Mac/MacPasteboard.cs,
MacPlatform.Clipboard.cs, MacPlatform.Power.cs, native/src/gpx_app.m.

- `IPlatformBackend.ReadFromClipboard` / `WriteToClipboard(ClipboardItem)` (gpui_macos pasteboard.rs). Reading prefers file paths
  (filenames list, else file URLs; their text follows as a second entry), then UTF-8 text with metadata (kept only while the stored
  hash matches), then the first image type in ImageFormat order (PNG, JPEG, WebP, GIF, SVG, BMP, TIFF, ICO, PNM by UTI). An image
  type with empty data is skipped (AppKit offers derived types such as TIFF that convert to nothing; upstream returns an empty image).
  As upstream, a valid ICO or PNM reads back as AppKit's TIFF conversion because TIFF comes first.
- Writing: no entries clears; one string writes text + hash + metadata; one image writes its bytes under its UTI; one paths entry writes
  nothing (as upstream); several entries write their strings joined with the first metadata. Metadata types are `gpx-text-hash` /
  `gpx-metadata` with an FNV-1a 64 hash (upstream: `zed-*` types, SeaHash), so metadata does not travel between Zed and Gpx apps; text
  from any app is read either way.
- `ReadFromClipboardAsync` completes at once on macOS; a failing platform fails the task with ClipboardReadException.
- `ReadFromFindPasteboard` / `WriteToFindPasteboard` (NSPasteboardNameFind). Tests never touch the system pasteboards:
  GPX_PASTEBOARD_NAME (set by ./gx test) also makes the Find pasteboard private (`<name>.find`, or GPX_FIND_PASTEBOARD_NAME /
  MacPlatformOptions.FindPasteboardName); clipboard tests switch to fresh private pasteboards and assert that before the first write.
- `ThermalState` / `PowerMode` + change callbacks come from `NSProcessInfo`. Tests post the real notification names on a private
  NSNotificationCenter; the system state is never changed.
- Headless: items stored as written; `SimulatedClipboardReadDelayMs` / `SimulatedClipboardReadError` for the async read;
  `SimulateThermalStateChange` / `SimulatePowerModeChange`. Tests: Render clipboard/*, power/*, dispatcher/*, window-options/*.

## Frame throttle on macOS

The core throttle (upstream window.rs minimum_frame_interval, FramePacer, InputRateTracker) measured on real background NSWindows driven
by their CADisplayLink. Tests: tests/Gpx.Render.Tests/MacFrameThrottleTests.cs, group `throttle/`. Each opens a no-activation window
(never key, so inactive), renders a view that calls `RequestAnimationFrame()` from every render, and counts `Window.Diagnostics.Frames`
and render timestamps over 1.0 s of wall clock, pumping only the run loop.

| Test | What it shows |
|---|---|
| inactive window, default options | `MinimumFrameInterval` = 33.333 ms, frames deferred (`ThrottledFrames` > 0), count and median gap inside the bounds below |
| `InactiveFrameInterval = 100 ms` | the limit follows the option (about 10 frames per second) |
| all three limits `null` | display rate, nothing deferred, a frame on (almost) every display-link tick |
| `GPX_FRAME_THROTTLE=0`, default options | same: the env var (read when the App is created) turns the limits off |
| `ForceRender` during a throttled run | 5 resizes (`-setFrameSize:` → `win_frame(force)`, the live-resize redraw) each draw exactly one frame inside the call, none deferred; the 33 ms limit applies again right after |

Bounds (I = the limit, P = display-link period measured in the same run, W = measured seconds):
- at most `floor((1000·W + 1 + I/4) / I) + 1` frames: slots are at least I apart, a frame may run 1 ms early (FramePacer tolerance) and
  up to I/4 late without moving the cadence;
- at least `floor(1000·W / (I + P + 8)) − 1` frames: a deferred frame is re-requested by a timer at its deadline and waits for the next
  tick, so a gap is at most I + P; 8 ms covers timer and run-loop latency. On a 60 Hz panel P = 16.7 ms exceeds I/4, so each late frame
  restarts the cadence and the rate can fall toward 1000/(I+P) ≈ 20 (a 120 Hz panel gives 29–30);
- median gap within [I − 1.5, I + P + 1.5] ms and shortest gap at least 3/4·I − 2 ms (a frame up to I/4 late keeps the cadence);
- unlimited runs: at least 45 frames/s and at least 90 % of the display-link ticks.

The retry timer is the Mac dispatcher's alarm, a strict GCD timer (`MacStrictTimeProvider`, `gpx_timer_*`: DISPATCH_TIMER_STRICT, no
leeway). A process running as a darwin background process (`taskpolicy -b`; GitHub's macOS runners start jobs that way) gets ordinary
timers coalesced: on the MacBook a 20 ms System.Threading.Timer fired 95–100 ms late there, and these tests drew 8–9 and 5–6 frames per
second instead of 30 and 10. The strict timer fires within 0.2 ms. `dispatcher/timers stay on time when the process runs as a darwin
background process` pins it in a child process that calls setpriority(PRIO_DARWIN_PROCESS, PRIO_DARWIN_BG).

On a 120 Hz panel the default limit gives 29–30 frames per second, the 100 ms limit 10, and unlimited runs 120–122; each forced resize
draws inside the call (1.4–9.2 ms including the synchronous Metal present). Not measured on macOS: Low Power Mode and thermal limits (a
test cannot force them; Core frame-throttle/* cover them) and the high-rate-input exception (needs ≥ 60 real input events per second
into a background window; Core tests cover the tracker).

## Secure text fields

- Accessibility: a node with `AccessibilityNode.IsSecure` (`.AriaSecure()`, Gpx.Components `TextInput.Secure`, Kit `TextField.Secure()`)
  is exposed like NSSecureTextField. Details in [ACCESSIBILITY.md](ACCESSIBILITY.md#secure-password-fields-on-macos).
- Secure event input: NSSecureTextField turns on Carbon secure event input while edited in the key window, so other processes' event
  taps cannot read the keystrokes. Upstream GPUI @7c643f45 never does this (AccessKit only maps the role). Gpx follows the AppKit
  convention in src/Gpx.Platform.Mac/MacSecureEventInput.cs: the mode is held only while a key window's focused input is secure, at most
  one enable per process, released when focus leaves the field, the window resigns key (also on app deactivation), the window closes
  or is disposed, or the process exits. While on, macOS limits input sources to Roman ones, as for NSSecureTextField.
- The core reports secure focus through the input handler; `MacWindow.SetInputHandler` updates the native state on handler changes and
  frames.
- Tests (Render `secure-text-mac/`): balance with a recording backend (a background window never takes the mode; key + secure focus
  enables once; a second secure window shares it; blur, resign key, close and dispose each disable; enables = disables at the end), and
  one real Carbon enable/disable checked with `IsSecureEventInputEnabled`.

## Open with system and display changes

`App.OpenWithSystem(path)` (GPUI `open_with_system`) runs `/usr/bin/open -- <path>` on a background thread and returns at once, as
gpui_macos does. The path is one argv entry (no shell); `--` keeps a path starting with `-` from being read as an option. A non-zero
exit or launch failure goes to stderr, never thrown. `open` activates the application that opens the file, so tests never reach the
real launcher.

Display changes: the NSApplicationDidChangeScreenParametersNotification observer (display connected, disconnected, rearranged or mode
change, including refresh rate) calls the `IPlatformBackend.OnDisplaysChange` callbacks on a later main-queue turn (never inside the
post, as upstream). The core re-reads `Displays` (live NSScreen list), diffs it and notifies `App.ObserveDisplays`.

Tests (tests/Gpx.Render.Tests/MacOpenDisplaysTests.cs, group `open-displays-mac/`) replace the launcher and check program and argv; the
default launcher runs only inert programs (`/usr/bin/true`, `/usr/bin/false`, `/bin/sh -c` argument check). Display tests post the
notification in-process and simulate a changed screen list; no display setting is touched. A physical connect/disconnect or real mode
change is untested.

## Fullscreen, sheets and remaining Mac checks

`Window.ToggleSimpleFullscreen()` makes the window borderless and sized to its screen in the current Space. The first such window saves
the application's presentation options; the last exit, close or disposal restores them. The sheet tests use real AppKit panels and a
test-owned main window ([window-mode tests](../tests/Gpx.Render.Tests/MacWindowModesTests.cs)).

Still needing a person at a Mac: physical mouse dragging, real fullscreen Space transitions and animations, visible menu-bar and Dock
behavior, tab overview, tab selection in an active app and restoring the original Space. Low Power Mode and thermal pressure have
headless coverage only.

Anchored native popups are rejected on macOS and Windows (callers use an in-window overlay, [WINDOWS-BACKEND.md](WINDOWS-BACKEND.md));
native Wayland opens them as `xdg_popup` surfaces ([WAYLAND-BACKEND.md](WAYLAND-BACKEND.md)). [Platforms](PLATFORMS.md) lists what was
tested. Quick Look previews, client corner radii and Wayland layer-shell windows are outside this Mac implementation.
