# Gpx.Platform.Headless

Headless platform for tests and CI: deterministic text system, in-memory sprite atlas, CPU raster of every frame, scene capture and input simulation (`TestAppContext`, `VisualTestContext`). No window server or GPU needed. Gpx.Platform.Windows and Gpx.Platform.Linux use its CPU raster for their software fallback renderers.

**Status:** pre-1.0. Versions ending in `-local` are local test builds that were never published; `-preview.N` and `-rc.N` versions are public prereleases. The API can change between 0.x releases (`docs/VERSIONING.md` in the source tree).

**License:** MIT, Copyright (c) 2026 jvz-devx. The licence text is `LICENSE.txt` in this package and third-party notices are in `THIRD_PARTY_NOTICES.md`.

Target framework: `net11.0`. Trimming and Native AOT compatible. Full package matrix and per-RID claims: `docs/PACKAGING.md` in the source tree.

```csharp
using Gpx.Headless;
using var cx = TestAppContext.New(new Size(640, 480));
cx.OpenWindow(() => new MyView());
cx.SimulateClick(new Point(20, 20));
var png = cx.Capture();
```
