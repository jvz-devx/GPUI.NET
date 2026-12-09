# Benchmarks

The performance guard is [`bench/Gpx.HeadlessBench`](../bench/Gpx.HeadlessBench): one console app that times about 60 headless
scenarios (raster, text, div, layout, scene, input, kit, img, headless) and prints a checksum of each scenario's output. It calls
only public Gpx API and builds as JIT and as Native AOT from the same source, so the same harness runs against any two commits.
`Gpx.slnx` builds it with the rest of the solution.

```sh
dotnet build bench/Gpx.HeadlessBench/Gpx.HeadlessBench.csproj -c Release -warnaserror
dotnet artifacts/bin/Gpx.HeadlessBench/release/Gpx.HeadlessBench.dll --suite all --rounds 2
```

To compare a change with its base, build both trees and hand the two binaries to
[`bench/run-headless-bench.sh`](../bench/run-headless-bench.sh):

```sh
bench/run-headless-bench.sh build --tree <base checkout> --out <dir>   # prints the JIT and AOT binary paths
bench/run-headless-bench.sh --base <binA> --head <binB> [--suite div,layout] [--rounds 5]
```

It runs the two sides interleaved (A B B A ...), prints a table with the median per-round p50, the speedup, a noise figure,
allocations per iteration and a checksum verdict, and exits 1 when a scenario's output differs between the sides. Flags, output
columns and the scenario list are in the [HeadlessBench README](../bench/Gpx.HeadlessBench/README.md).

## What is not measured

HeadlessBench measures per-frame CPU time and allocations without a window. Nothing in the repository measures these any more:

- startup to first present, idle memory and idle CPU of a packaged app;
- GPU time and present pacing on a real Metal or wgpu window, and surface frame pacing;
- `.app` and DMG size;
- edit-to-visible time of the hot-reload dev loop.

`./gx publish` still fails on any trim or AOT warning, and `./gx smoke` still checks that a packaged app starts, presents and passes
its self-test on both renderers (see [DEV-LOOP.md](DEV-LOOP.md#smoke-test)).
