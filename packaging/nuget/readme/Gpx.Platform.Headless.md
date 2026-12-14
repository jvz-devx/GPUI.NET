# Gpx.Platform.Headless

Headless platform for tests and CI: deterministic text system, in-memory sprite atlas, CPU raster of every frame, scene capture and input simulation (`TestAppContext`, `VisualTestContext`). No window server or GPU needed. Gpx.Platform.Windows and Gpx.Platform.Linux use its CPU raster for their software fallback renderers.

Use the same version of all Gpx packages. Local builds are unpublished. The API can change during 0.x and prereleases. Starting with 1.0, breaking changes to the supported API require a new major version. See `docs/VERSIONING.md` for exclusions.

**License:** MIT, Copyright (c) 2026 jvz-devx. The licence text is `LICENSE.txt` in this package and third-party notices are in `THIRD_PARTY_NOTICES.md`.

Target framework: `net10.0` (compatible with .NET 10 and .NET 11+). Trimming and Native AOT compatible. Full package matrix and per-RID claims: `docs/PACKAGING.md` in the source tree.

```csharp
using Gpx.Headless;
using var cx = TestAppContext.New(new Size(640, 480));
cx.OpenWindow(() => new MyView());
cx.SimulateClick(new Point(20, 20));
var png = cx.Capture();
```
