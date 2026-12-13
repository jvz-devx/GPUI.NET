# Animation CPU profiles

Native AOT, Release, linux-x64, pinned wgpu-native 29.184.62.182, Vulkan on the UHD 630.
These are **diagnostic samples**, separate from the 30-second budget trials. Each row is one
14-second idle animation with two seconds of settling. The intermediate builds include the changes
above them. SHA prefixes identify CompareGpx. The baseline profile came from the initial investigation.

| Change | Protocol | SHA-256 prefix | Samples | App | Intel Vulkan | libc | wgpu | Coalescer | Prepaint + paint | Text finish |
|---|---|---|---:|---:|---:|---:|---:|---:|---:|---:|
| Initial investigation | X11 | | | 65% | 14% | 13% | 7% | 20% | 27% | 6.6% |
| Reuse permutation | X11 | 6eed3ca5 | 1632 | 56.9% | 18.3% | 12.4% | 10.2% | 4.3% | 33.0% | 6.1% |
| Keep scene slices and text owners | X11 | 600106ef | 1515 | 48.3% | 21.9% | 13.9% | 13.8% | 1.0% | 30.5% | 0.3% |
| Same | Wayland | 600106ef | 1486 | 50.0% | 19.9% | 14.5% | 12.0% | 1.1% | 28.1% | 0.3% |
| Pollable deadline | X11 | ea0cf827 | 2097 | 47.9% | 18.5% | 18.1% | 12.9% | 0.5% | 31.3% | 0.1% |
| Same | Wayland | ea0cf827 | 2289 | 47.2% | 20.4% | 17.6% | 11.5% | 1.0% | 28.8% | 0.1% |
| Index clipped batches | X11 | 6d65d8d9 | 2449 | 47.5% | 19.9% | 17.8% | 12.2% | 0.9% | 30.2% | 0.3% |
| Same | Wayland | 6d65d8d9 | 2265 | 47.8% | 20.4% | 17.4% | 10.9% | 1.1% | 29.4% | 0.4% |
| Keep state groups, skip stale parent recordings | X11 | 84dd2dd1 | 2156 | 41.1% | 22.2% | 19.6% | 14.2% | 1.0% | 21.1% | 0.2% |
| Same | Wayland | 84dd2dd1 | 2032 | 43.8% | 20.6% | 20.1% | 11.6% | 0.8% | 21.5% | 0.1% |
| Reuse glyph uploads, uniforms and fill, append dispatch nodes | X11 | 10ff4637 | 1832 | 36.6% | 25.3% | 23.5% | 10.8% | 2.0% | 22.3% | 0.3% |
| Same | Wayland | 10ff4637 | 1909 | 37.6% | 22.4% | 21.8% | 13.3% | 1.6% | 21.6% | 0.5% |

The first four percentages are self samples by shared object. App includes the AOT runtime. The last three
are inclusive shares of stacks containing BatchCoalescer, Window.PrepaintAndPaint or TextSystem.FinishFrame,
not extra work to add to the first four. These are shares of sampled user time, not absolute times or kernel
samples. Clock speeds varied. A larger share does not by itself mean more CPU time.

On Wayland, stacks containing RhSpinWait went from 1.4% before the timer change to none after it.
In the last X11 and Wayland profiles, memset alone took 8.5% and 8.6% of user samples. The pinned wgpu
interface takes a new command encoder and a single submission per normal frame. It has no reset function
for a submitted command buffer. The animation now writes the changed instance rather than refreshing the
viewport uniform and clear quad on each frame. It still draws the damaged region and blits the retained
target to the swapchain. Replay still registers input, focus and accessibility state.

To sample a build with its .dbg file beside it, set the display environment as in the comparison README:

```sh
CMP_SECONDS=14 CMP_SETTLE=2 CMP_ANIM=1 CMP_WORKLOAD=idle GPX_DIAG=1 \
  perf record -e cpu-clock:u --user-callchains -F 1800 --delay 2200 --call-graph fp -- out/gpx/CompareGpx
perf report --stdio --no-children --no-call-graph --sort dso
perf script
```
