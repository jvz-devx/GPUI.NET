# Gpx.HeadlessBench

One console app that times 61 headless scenarios and prints a checksum of each scenario's output. Build it against two
commits, hand both binaries to `bench/run-headless-bench.sh`, and you get a before/after table with a pass or fail on
output parity. It compiles as JIT and as Native AOT from the same source and calls only public Gpx API. Its assembly
name is on no `InternalsVisibleTo` list, so the compiler rejects any use of internals.

## Build

Both commands need the .NET SDK pinned in `global.json`. On Linux, `nix develop` at the checkout root supplies it. `Gpx.slnx` also builds the project with the rest of the solution.

```bash
dotnet build bench/Gpx.HeadlessBench/Gpx.HeadlessBench.csproj -c Release -warnaserror
dotnet publish bench/Gpx.HeadlessBench/Gpx.HeadlessBench.csproj -c Release -r linux-x64
```

With the repo's default artifacts layout the JIT build lands in `artifacts/bin/Gpx.HeadlessBench/release/Gpx.HeadlessBench.dll`
and the AOT executable in `artifacts/publish/Gpx.HeadlessBench/release_linux-x64/Gpx.HeadlessBench`.

## Run

```bash
dotnet artifacts/bin/Gpx.HeadlessBench/release/Gpx.HeadlessBench.dll --suite all --rounds 2
artifacts/publish/Gpx.HeadlessBench/release_linux-x64/Gpx.HeadlessBench --suite raster,text --format jsonl
```

| flag | default | meaning |
|---|---|---|
| `--suite <list>` | `all` | `all`, `raster`, `text`, `div`, `layout`, `scene`, `input`, `kit`, `img`, `headless`, comma-separated |
| `--warmup <N>` | 10 | warmup iterations per round |
| `--iters <N>` | 50 | measured iterations per round |
| `--rounds <N>` | 3 | rounds. Every scenario is rebuilt from scratch each round |
| `--format <table\|jsonl>` | `table` | results on stdout. Progress and errors go to stderr |
| `--filter <text>` | | only scenarios whose id contains the text |
| `--min-warmup-ms <N>` | 300 JIT, 0 AOT | wall-time floor of each scenario's first warmup |
| `--dump <dir>` | | write the frame behind each checksum as `<suite>-<name>.png` |
| `--list` | | print the scenario ids and exit |
| `--quiet` | | no progress lines |

Exit code 0 means every scenario ran and kept one checksum across its rounds. 1 means a scenario failed or its checksum
changed between rounds. 2 means bad arguments.

Columns: `scenario`, `p50_ms`, `p95_ms`, `mean_ms`, `alloc_bytes_per_iter`, `gc0`, `gc1`, `gc2`, `checksum`. The jsonl
format adds `suite`, `runtime` (`jit` or `aot`), `status`, `rounds`, `iters`, `min_ms`, `checksum_stable`,
`round_p50_ms`, `detail` and `message`. `detail` carries the counts behind the checksum, for example
`layout_nodes=5461 quads=4096 scene=... px=...`, so a mismatch report shows whether the scene changed or only the raster.
To see a mismatch, run both builds with `--filter <scenario> --dump <dir>` and compare the two PNGs.

## Compare two builds

```bash
bench/run-headless-bench.sh --base <binA> --head <binB> [--suite div,layout] [--rounds 5]
```

The script starts each binary once per round with `--rounds 1 --format jsonl`, in the order A B B A A B B A, so drift
on the machine hits both sides alike. It prints a Markdown table with the median of the per-round p50 for each side,
the speedup, a noise figure, allocations per iteration and the checksum verdict. It exits 1 if any scenario's checksum
differs between the sides or between runs of one side, or if a scenario failed. After the table it lists every
mismatched scenario with both detail strings and says whether the scene differs or only the pixels. A `.dll` path runs
through `dotnet`.
`--base-label` and `--head-label` rename the columns, which is handy for a JIT against AOT table. `--keep <dir>` keeps
the raw jsonl and logs.

Read the noise column before the speedup. It is the larger `(max - min) / median` of the two sides over the rounds. A
1.05x speedup next to 20% noise says nothing.

The base commit usually does not contain this project. Build the harness against any checkout with

```bash
bench/run-headless-bench.sh build --tree <base checkout> --out <dir>      # prints the jit and aot binary paths
```

This passes `-p:GpxRoot=<tree>/ -p:ArtifactsPath=<dir>` to the same project file, so the base tree needs no changes.

## How it measures

- A scenario's setup builds a fresh instance for every round. The runner goes round by round over all scenarios, so
  the rounds of one scenario are spread over the whole run.
- Each round runs the scenario's canonical steps (1 or 2), takes the checksum, warms up, forces a full GC, then times
  `--iters` steps one by one. p50, p95 and mean are over the samples of all rounds.
- The checksum never depends on `--warmup`, `--iters` or `--rounds`, because the runner takes it before warmup.
- Allocations come from `GC.GetAllocatedBytesForCurrentThread`. The gc columns count collections during timed steps.
- Under JIT the first warmup of a scenario lasts at least 300 ms. Tiered compilation needs call counts plus a quiet
  period before it optimizes a method, and 10 short iterations would otherwise time tier-0 code.
- The project pins the workstation, non-concurrent GC for both runtimes.
- Every app runs with a seeded headless dispatcher (`Stage.Seed`), so background work runs on the measuring thread in
  a fixed order and both the time and the allocation column include it.
- Scenarios slower than about 30 ms per step divide `--warmup` and `--iters` by a fixed factor. That is 5 for the
  1280x720 raster rows, the two 10,000-line text rows and the two capture rows, 10 for the 2560x1600 raster rows and
  2 for `layout/deep-dirty-5461`. The `iters` field of the jsonl output shows what ran.

## Checksums

A checksum is 64-bit FNV-1a over the scenario's output, read as little-endian bytes with -0 folded to +0.

- Frame scenarios hash the presented scene and then the pixels the software raster makes of it. The scene hash covers
  every primitive's bounds, clip, colours, radii and border widths, and the count of each primitive kind. It leaves out
  paint order numbers, atlas tile ids and atlas positions, so a change in batching or atlas packing keeps the checksum.
  A change in geometry, colour or pixels does not.
- Scene scenarios hash the same two halves as frame scenarios: the scene hash, then the software raster of the scene. The
  batch sequence is left out, so a tree that merges batches keeps the checksum, and the batch count is in the detail only.
- Raster scenarios hash the RGBA output. PNG scenarios hash the pixels a decode gives back, not the encoded bytes.
- The other scenarios hash their results. For example the keymap row hashes match counts and matched actions.

Frame scenarios also assert their own shape. Each checks a lower bound on its primitive counts and that every canonical
step drew a frame, so a row cannot turn into a no-op unnoticed. A failed assertion reports the scenario as an error.

A row whose steps change something takes its checksum with the change applied. The dirty-leaf row hashes the frame with
the wider leaf, the theme row the dark frame, the atlas swap row the second page, the edit rows the edited text. A
build that skips an invalidation shows the opening frame there and fails the checksum. Rows that share a checksum, such
as the paint-only and full-frame row of the same tree, show the same frame on purpose.

The headless text system draws every glyph as a filled box at a fixed advance of half an em. Two strings of the same
length therefore make the same frame, and frame checksums cannot tell which glyph the atlas holds at a position. Rows
that swap text make the swap visible another way: the atlas swap row colours the second page, the Kit notify row
lengthens a badge label, and the edit rows hash the text itself. A change that should show up as different glyph
shapes needs the three `real-*` rows, which hash shaped glyph ids and rasterised coverage from the Linux text system.

## Scenarios

`raster` renders hand-built scenes with the headless CPU rasterizer at 1280x720 and 2560x1600. `SoftwareRaster.Render` is internal to
Gpx.Platform.Headless; the bench calls it through `InternalsVisibleTo`, so apps cannot reproduce this suite.

- `solid-quads`, `alpha-quads`, `rounded-border-quads`: 4,000 quads each
- `shadows`: 500 blurred shadows
- `mixed-text-quads`: cards with a shadow, a rounded quad and glyph sprites

`text` runs on the stock headless text system, which shapes one glyph per grapheme with fixed advances.

- `scroll-10k-lines-wheel`: 10,000 one-line children in a scroll view, one wheel event per step
- `clipped-10k-lines-full-frame`: the same view, scroll offset set and a full frame per step
- `multi-run-120-lines-paint`, `multi-run-120-lines-full-frame`: lines of six runs with different colour, weight,
  style, underline and background
- `atlas-1600-glyphs-paint`: 1,600 distinct glyphs on screen, more than the 1,024 the atlas holds strongly
- `atlas-1600-glyphs-swap`: two pages of 1,600 glyphs shown in turn
- `uniform-list-10k-scroll`, `uniform-list-10k-jump`: a 10,000-row `UniformList`, scrolled by 37 px or jumped to a
  far row each step
- `real-shape-64-lines-cold`, `real-shape-64-lines-cached`, `real-rasterize-190-glyphs`: FreeType and HarfBuzz through
  `LinuxTextSystem`, with no window. Their checksums depend on the installed fonts, so compare them only between runs
  on the same machine. They report `skipped` where the Linux text system cannot start

`div`

- `wide-4000-paint`, `wide-4000-notify-root`: 4,000 divs in a wrapping flex row, paint-only frame or root notify.
  The notify moves a black marker to the next div
- `deep-5461-paint`: the 5,461-node tree, paint-only
- `hover-1000-interactive`: a mouse move per step over 1,000 divs with hover style and click handler
- `keymap-lookup-x192`: `Keymap.BindingsForInput` against 348 bindings, 192 lookups per step
- `key-dispatch-x64`: 64 keystrokes per step into a focused leaf 13 key contexts deep
- `inspector-1000-frame`: a full frame with the DevTools inspector active and a node selected

`layout`

- `deep-dirty-5461`: 5,461 flex nodes, one leaf changes width by a pixel each step
- `deep-5461-full-frame`: the same tree, full frame with nothing changed
- `wide-flex-1000-dirty`, `wide-flex-1000-resize`: 1,000 growing items in a wrapping flex row, one item changes or
  the window resizes
- `nested-grid-1440-dirty`: 36 grid panels of 40 cells, one cell changes height

`scene`

- `build-1000-mixed`, `batches-1000-mixed`, `clone-1000-mixed`: insert 1,000 interleaved shadows, quads and glyph
  sprites, walk `Scene.Batches()`, or clone the scene, 16 times per step. The clone row hashes the copy
- `build-batches-10000-mixed`: build and batch a 10,000-primitive scene once per step

`input` drives a focused `TextInput` holding 10,000 characters through window key and mouse events.

- `backspace-type-mid-10k`, `backspace-type-end-10k`: delete the character before the caret and type another
- `caret-left-right-mid-10k`: one caret move per step, left and right in turn
- `click-caret-10k`, `paint-10k`

`kit` uses a 1920x1400 window.

- `dense-panel-full-frame`, `dense-panel-paint`, `dense-panel-notify`, `dense-panel-theme-switch`: 476 widgets, that
  is 140 buttons, 60 checkboxes, 60 switches, 40 text fields, 16 tab lists, 30 selects, 20 dropdown menus, 20 tooltips,
  20 popovers, 30 cards and 40 badges. Kit has no badge type, so the badges are pills built from theme tokens. The
  first badge's label grows with the root view's tick, which is what the notify row's checksum sees
- `data-grid-10k-rows-scroll`, `trees-10x120-full-frame`: Kit has no plain list type. These two are its list widgets

`img`

- `color-convert-65536`, `color-blend-65536`, `easing-sweep-6x4096`: colour conversion, mixing and easing in bulk
- `img-200-cached-full-frame`, `img-200-cached-paint`: 200 images whose tiles are already in the atlas
- `img-downsample-4x1024-to-512`: four new 1024x1024 images per frame, shown at 512x512
- `animation-500-tick`: 500 animated divs, one 16 ms clock tick per step

`headless` uses a 1280x720 dashboard with a sidebar, a toolbar and 60 cards.

- `present-dashboard-full-frame`, `present-dashboard-paint`
- `capture-dashboard-1280x720`: `TestAppContext.Capture`
- `png-encode-1280x720`, `png-decode-1280x720`: `HeadlessPng`
- `frame-capture-png-1280x720`: full frame, capture and encode, which is what a screenshot test pays per picture

## Things to know

- `--suite all --rounds 2` takes about 100 s under JIT and 80 s under AOT on the base commit `8949e7e0`. Most of
  that goes to the raster rows, the two 10,000-line text rows and the software raster every frame scenario runs once
  per round for its checksum. One suite takes seconds.
- A compare run starts 2 x `--rounds` processes of about 45 s each for `--suite all` on the base commit, so the default
  5 rounds take 7 to 8 minutes. Pass `--suite` with the suites your change touches. Three rounds of `div,scene,layout`
  took 30 s.
- Build both sides of a comparison from the same harness source. A scenario that exists on one side only shows up as
  `MISSING` and fails the run.
- The JIT build of this project runs with `IsDynamicCodeSupported` off, because `PublishAot=true` sets that switch in
  the runtimeconfig. The harness tells JIT from AOT by `JitInfo.GetCompiledMethodCount()` instead.
- Adding a scenario: add a `Scenario` to the suite's `Scenarios()` list. Give it deterministic input, a `Step` that
  allocates nothing of its own, and a checksum over what the step produced. `Stage.Run` does the last part for frames.

## What is not measured

HeadlessBench measures per-frame CPU time and allocations without a window. Nothing in the repository measures these any more:

- startup to first present, idle memory and idle CPU of a packaged app;
- GPU time and present pacing on a real Metal or wgpu window, and surface frame pacing;
- `.app` and DMG size;
- edit-to-visible time of the hot-reload dev loop.

`./gx publish` still fails on any trim or AOT warning, and `./gx smoke` still checks that a packaged app starts, presents and passes
its self-test on both renderers (see [DEV-LOOP.md](../../docs/DEV-LOOP.md#smoke-test)).
