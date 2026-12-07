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

On 2026-12-08, at commit `cbc1f6651af504fec2009d89b7d1f8232e164126`, all commands above passed on Linux x64 without a display:

| Check | Result |
|---|---|
| Managed Release build | 0 warnings, 0 errors |
| API check | 10 assemblies matched |
| `pr-check` | 11 suites: 1,257 passed, 0 failed, 258 skipped |
| Documentation links | 169 checked, 0 broken |

The Boat-only `~/bin/gpx-verify` also passed: 0 build warnings and 13 suites with 1,402 passed, 0 failed, and 282 skipped.

The headless checks do not verify native desktop behavior, assistive technology or GPU hardware. [Platform verification](PLATFORMS.md) records separate desktop runs and their limits. The [December 6 verification report](history/VERIFICATION-2026-12-06.md) is historical.

## Native AOT

On December 7, 2026, the Linux x64 Native AOT publish of the Core suite generated native code, but six Core retention and lifecycle tests failed. They inspect window state, accessibility actions and cached replay buffers through private reflection metadata that AOT can trim. The JIT suite is unaffected. The JIT and AOT parity in the [December 6 report](history/VERIFICATION-2026-12-06.md) describes that macOS snapshot only.
