# Inbox scroll, Wayland

Linux x64, Intel UHD 630, Vulkan via wgpu-native, .NET 11 Native AOT Release, 1180 × 760 at scale 1.
Before is the variable list with the scrollbar and without row reuse. After includes kept rows and layout reuse.
Both builds ran the same [driver](../../../../inbox/Program.cs) with the same pinned wgpu library.

Five alternating pairs, before then after. Each cell gives the median of the five per-run means and their range.

| Per frame | Before | After | Change |
|---|---:|---:|---:|
| UI-thread allocated bytes | 287,488 [284,056 to 288,975] | 90,883 [89,500 to 93,368] | -68.4% |
| UI-thread CPU, ms | 6.145 [4.316 to 6.353] | 3.338 [3.055 to 4.188] | -45.7% |
| Layout visits | 1,029.4 [same in every run] | 121.3 [same in every run] | -88.2% |

Each run opens a fresh Inbox and waits one second. It scrolls 60 steps down and 60 back up to warm the rows
and atlas, then repeats the same 120 steps for measurement. Each step calls `ListState.ScrollBy` for 90 px,
waits at least 20 ms for a frame, and records the first visible index. All ten CSVs contain 120 consecutive
paint-only frame numbers. No inspector, no forced layout. Output is buffered until the measurement ends.

`bytes` and `layout_visits` come from `Window.Diagnostics.LastProfile`. Allocation counts include normal GC
noise, unlike the no-GC headless guard. `cpu_ns` is the change in Linux `CLOCK_THREAD_CPUTIME_ID` on the UI
thread across each step. This includes event loop and timer work, excludes idle time and other threads, and
is not frame latency. CPU varied even for identical layout counts. All five pairs improved.

To reproduce, use the same driver on both revisions. Put the pinned Linux library next to the executable
or run `native/wgpu/fetch.sh linux-x64` before publishing. From the repository root in the development shell:

```sh
dotnet publish bench/compare/inbox -c Release -o artifacts/inbox-bench
GPX_LINUX_BACKEND=wayland GPX_RENDERER=wgpu artifacts/inbox-bench/InboxScroll
```
