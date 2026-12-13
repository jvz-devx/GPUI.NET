# Comparison app spec: Gpx vs Avalonia

One data-heavy desktop app, built twice: `gpx/` on Gpx with Kit components, `avalonia/` on Avalonia with its stock controls.
The numbers in REPORT.md come only from these two apps run on real desktops. Headless runs don't count.

## The app

- Window: 1280 x 820 logical px at (80, 60), light theme, scale 1 on every test machine.
- Header (52 px): title "Orders", a filter text box (320 px), a progress bar that animates continuously, and an "Animate" toggle
  that stops it.
- Body: a virtualized grid of 100,000 rows with 7 text columns (#, Customer, Region, Qty, Price, Total, Status), column widths
  80/220/90/70/100/120/90 px, row height 28 px, about 14 px text. Selection by mouse (click, shift-click, ctrl-click) and by
  keyboard (arrows, shift+arrows), as each framework's grid provides it.
- Status bar (30 px): row count, selected count, current filter.
- Filtering: every text change re-runs the filter synchronously on the UI thread: rows whose Customer contains the trimmed text,
  ordinal and case-insensitive, in row order. An unchanged trimmed text does nothing.

Both apps compile `shared/CompareCore.cs` unchanged: the data generator (the same xorshift generator and values as
examples/Workbench), the filter predicate, the cell formatting, the workload timing and the stderr markers. Cell text is formatted
when a cell is shown: Gpx formats in the column's cell function at render time; Avalonia formats in the bound property's getter
when the binding reads it.

| Part | Gpx | Avalonia |
|---|---|---|
| Grid | `Kit.DataGrid` (virtualized uniform rows) | `DataGrid` (Avalonia.Controls.DataGrid), `ItemsSource` set to a new `List<OrderRow>` per filter |
| Filter box | `Kit.TextField` over `TextInput` | `TextBox` |
| Animation | `Kit.ProgressBar(id, null)` (indeterminate, 160 px, 1.5 s sweep, paint-only frames); before 2026-12-13 a 160 px track with a 64 px bar, `WithAnimation(...Repeat())`, kept as `CMP_GPX_BAR=anim` | `ProgressBar IsIndeterminate="True"` (Fluent theme) |
| Toggle | `Kit.Switch` | `CheckBox` |
| Theme | Kit light theme | `FluentTheme`, light, DataGrid Fluent styles |
| Bindings | n/a (C# element tree) | XAML with compiled bindings (`AvaloniaUseCompiledBindingsByDefault`) |

The two progress bars are not pixel-identical; both are the framework's normal way to show one.

## Builds

Same settings for both (bench/compare/Directory.Build.props): net11.0, Release, self-contained, Native AOT (`PublishAot=true`),
`OptimizationPreference=Speed`, `InvariantGlobalization=true`, symbols split off (`.dbg` files are not counted).

Renderers:
- Gpx: use the [pinned wgpu-native revision](../../native/wgpu/revision) on Vulkan (Linux), DX12 or Vulkan (Windows),
  Metal (macOS). Record the actual backend and version. Keep forced-backend results separate from the default.
  Every run must log `GPX_DIAG renderer=wgpu software=false`.
- Avalonia: its documented default GPU backend with the `Software` fallback removed, so a GPU failure stops the run: X11 `Glx`,
  Win32 `AngleEgl`, macOS `Metal`. On Linux the early-stage Wayland backend (`UseWayland()`, EGL, opt-in per Avalonia's docs) is
  built separately (`-p:CmpWayland=true`) and run only when `CMP_AVALONIA_WAYLAND=1`.

## Scripted workloads

The apps script themselves (no OS input injection, which would move the real pointer on a live desktop). `CMP_WORKLOAD` picks
one; it starts `CMP_SETTLE` (2) seconds after the first frame and runs `CMP_SECONDS`. Every step is a function of the time since
the workload started, applied once per framework frame callback (Gpx `Window.OnNextFrame`, Avalonia
`TopLevel.RequestAnimationFrame`), so a framework that drops frames still covers the same content.

| Workload | Per frame | Default length |
|---|---|---|
| idle | nothing; progress animation on (`idle-anim`) or off (`idle-static`, `CMP_ANIM=0`) | 30 s |
| scroll | grid offset = 960 px/s x t (16 px per 60 Hz frame). Gpx sets the grid's scroll handle; Avalonia's DataGrid has no public pixel offset, so it gets a `ScrollGestureEventArgs` with the pixel delta (the touchpad/touch pan path) | 60 s |
| type | filter text = "fabrikam labs 4" typed one character per 150 ms, then erased one per 150 ms, repeated. Set through the text box's API (Gpx `TextInput.SetText`, Avalonia `TextBox.Text`), which runs the app's change handler | 20 s |
| resize | window content size = (1280, 820) x (0.85 + 0.15 sin(2 pi t / 4 s)), set programmatically (Gpx `Window.Resize`, Avalonia `Width`/`Height`) | 20 s |

The animation runs during scroll, type and resize, so both apps have a reason to draw every refresh.

## What "a frame" means

A frame is presented when the app hands a finished buffer to the display server. That is the same event for both frameworks and
is observed from outside the app where possible:
- Linux: `tools/presenthook.so` (LD_PRELOAD) timestamps every X11 PresentPixmap request (`xcb_present_pixmap*`, used by Mesa's GLX
  and Vulkan WSI alike) and every Wayland `wl_surface.attach` of a buffer (Mesa's EGL and Vulkan WSI attach once per present).
  Clock: CLOCK_MONOTONIC.
- Windows and macOS: no external hook. The in-app markers fire right after the same hand-off: Gpx's renderer
  (`GPX_FIRST_PRESENT`, `GPX_FRAME present_call_ns`), Avalonia's `CompositionBatch.Rendered` (completes on the render thread after
  the batch was rendered and presented). On Linux both markers land within 1 ms of the hook's timestamp (checked per run in
  `analyze.py`: `marker_ms` vs `startup_ms`).

These are hand-off times, not the moment pixels reach the screen; neither framework exposes presentation feedback on all three
platforms.

## Measurements

- Published size: the executable alone, and the publish folder without `.dbg` files (native libraries included).
- Startup to first frame: process spawn (runner's monotonic clock right before exec) to the first present. Warm: right after a
  previous run. Cold ("app files cold"): the app's own files are dropped from the page cache with `POSIX_FADV_DONTNEED` first
  (`fincore` confirms 0 resident pages); system libraries (Mesa, X11, glibc) stay cached because dropping them needs root.
- Memory: resident set (Linux VmRSS from /proc; Windows/macOS working set) at the end of `idle-static` (30 s after load, nothing
  moving) and at the end of 60 s of `scroll`.
- Frame times under scroll, type and resize: intervals between consecutive presents inside the workload window; p50, p95, p99,
  max, intervals over budget (> 1.5 refreshes) and missed refreshes (sum of round(interval / refresh) - 1); refresh 16.667 ms.
- CPU at idle: process CPU time / wall time over the 30 s idle workload, with the animation running and stopped (100% = one core).
- Sample-to-photon latency (Wayland only): the compositor's presentation time of each frame minus the time the app sampled the
  workload for it (`tools/latency.sh`, README "Latency on Wayland"). Input latency from a real device is not measured.

Every measurement runs at least 5 times per app, interleaved (each repetition runs every app before the next measurement, and
the app order flips each repetition). Tables give the median with the min-max range.
