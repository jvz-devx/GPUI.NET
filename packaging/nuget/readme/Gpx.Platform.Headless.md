# Gpx.Platform.Headless

Headless platform for tests and CI: deterministic text system, in-memory sprite atlas, CPU raster of every frame, scene capture and input simulation (`TestAppContext`, `VisualTestContext`). No window server or GPU needed. Gpx.Platform.Windows and Gpx.Platform.Linux use its CPU raster for their software fallback renderers.

**Status:** local prerelease (`-local` version) built from the GPUI.NET source tree. It is not published and not a 1.0. No licence has been chosen for GPUI.NET yet, so this package carries no licence grant.

Target framework: `net11.0`. Trimming and Native AOT compatible. Full package matrix and per-RID claims: `docs/PACKAGING.md` in the source tree.

```csharp
using Gpx.Headless;
using var cx = TestAppContext.New(new Size(640, 480));
cx.OpenWindow(() => new MyView());
cx.SimulateClick(new Point(20, 20));
var png = cx.Capture();
```
