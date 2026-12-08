# Verification

Run these checks at the checkout root with the SDK pinned by `global.json`:

```sh
dotnet build scripts/gx/managed.slnx -c Release --no-incremental -warnaserror -p:GpxMacNative=false
dotnet run --file scripts/gx.cs -- pr-check
python3 scripts/qa/doc-links.py
```

`pr-check` builds and compares the managed public APIs with the checked-in baselines. It also runs the required headless suites and checks their expected case IDs. See the [developer loop](DEV-LOOP.md) and [testing guide](TESTING.md) for suite selection and CI details.

The headless checks do not verify native desktop behavior, assistive technology or GPU hardware. [Platform verification](PLATFORMS.md) records separate desktop runs and their limits. The [December 6 verification report](history/VERIFICATION-2026-12-06.md) is historical.
