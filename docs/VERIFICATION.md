# Verification

Run these checks at the checkout root with the SDK pinned by `global.json`:

```sh
dotnet build scripts/gx/managed.slnx -c Release --no-incremental -warnaserror -p:GpxMacNative=false
packaging/api-check.sh --build
dotnet run --file scripts/gx.cs -- pr-check
python3 scripts/qa/doc-links.py
```

`pr-check` builds and compares the managed public APIs with the checked-in baselines. It also runs the required headless suites and checks their expected case IDs. See the [developer loop](DEV-LOOP.md) and [testing guide](TESTING.md) for suite selection and CI details.

## Boat results

On 2026-12-08, at commit `b524443840a58d2666b658cc25f9d79ca275a7f8`, all commands above passed on Linux x64 without a display:

| Check | Result |
|---|---|
| Managed Release build | 0 warnings, 0 errors |
| API check | 10 assemblies matched |
| `pr-check` | 12 suites: 1,475 passed, 0 failed, 283 skipped; 20/20 negative-compile fixtures |
| Documentation links | 174 checked, 0 broken |

The Boat-only `~/bin/gpx-verify` also passed: 0 build warnings and 13 suites with 1,491 passed, 0 failed, and 283 skipped.

The headless checks do not verify native desktop behavior, assistive technology or GPU hardware. [Platform verification](PLATFORMS.md) records separate desktop runs and their limits. The [December 6 verification report](history/VERIFICATION-2026-12-06.md) is historical.

## Atlas pressure diagnostics

Set `GPX_DIAG=1` to log each blocking emergency collection to standard error. The `emergency full GC #` counter is per atlas instance and excludes background requests.
The native (Wgpu and Metal) soft budget is 16 MiB per atlas. `Gpx.Atlas.NativeEmergencyBudgetBytes` in the application's `runtimeconfig.json` `configProperties` sets the emergency ceiling in bytes; the default and minimum are 83,886,080 bytes (80 MiB: one maximum-sized Wgpu BGRA page plus the soft budget). Integers below the minimum are clamped; missing or invalid values use the default. The ceiling applies to already-resident bytes, not the incoming page. After an emergency, the next one waits until residency grows 64 MiB (four times the soft budget) above the lowest point seen since, so the background collector can catch up. This margin applies whether that low point is below or above the ceiling. Live leases are never evicted to meet these limits.
The headless managed policy is independent: it requests background collection above 8,192 tiles and uses `Gpx.Atlas.ManagedEmergencyTileLimit` for the emergency ceiling (default 65,536 tiles; missing, invalid and below-8,192 values use the default).

Custom `IPlatformAtlas` implementations with a finite texture limit should override `MaxTileSize` with the largest insertable edge, after subtracting their packing gap. Existing implementations need no change: the default is `int.MaxValue`. `Window.PaintImage` fits uploads to that edge without changing the layout bounds or the decoded source.

Wgpu and Metal use dedicated rectangular textures when either padded tile dimension exceeds the 1024-pixel shared-page size. Each dedicated texture has one padding texel per dimension. Page accounting uses both dimensions and the texture's bytes per pixel.

For `Window.PaintImage` sources of at least 512 × 512 pixels by area, Wgpu and Metal use dedicated pages owned by prepared renderer frames. A cached view or saved scene keeps an upload snapshot, not a GPU page; drawing it again re-uploads the pixels if needed. The renderer releases a page after its last prepared frame drops the image. These known-live pages are separate from the GC-based budget, which still applies to raw `GetOrInsertWith` and `Insert` tiles and to glyphs. The frame path does not cap the total size of simultaneously visible images or snapshots retained by saved scenes.

The software atlas limits each `Window.PaintImage` upload to 8 MiB and avoids keeping more source pixels than the displayed bounds need. An image tile that leaves the presented scene leaves the active lookup, even if a saved scene still holds its pixels. The budget does not cap decoded data, the total of simultaneously visible images, or caller-retained scene copies.

## Native AOT

On December 7, 2026, the Linux x64 Native AOT publish of the Core suite generated native code, but six Core retention and lifecycle tests failed. They inspect window state, accessibility actions and cached replay buffers through private reflection metadata that AOT can trim. The JIT suite is unaffected. The JIT and AOT parity in the [December 6 report](history/VERIFICATION-2026-12-06.md) describes that macOS snapshot only.
