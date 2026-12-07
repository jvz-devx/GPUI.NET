using Gpx.StyleTests;
using Gpx.Testing;

// Known-gap tests (behavior upstream GPUI has and Gpx lacks, each tied to a coord/issues file) are evaluated up front:
// passing ones are reported as PASS, failing ones as SKIP "KNOWN GAP (...)". GPX_STYLE_STRICT=1 turns them into failures.
Gaps.Configure(args);
return TestRunner.Run("Gpx.Style.Tests", args,
    SurfaceTests.Register,
    LayoutMatrixTests.Register,
    SceneSnapshotTests.Register,
    TextStyleTests.Register,
    ThemeTests.Register,
    InvalidationTests.Register, StateTests.Register, GridTests.Register, ProvenanceTests.Register,
    PixelTests.Register, StyleModelTests.Register, StyleModelTests.RegisterFonts, StyleModelTests.RegisterGpu, GpuGapTests.Register,
    t => WgpuChecks.Native.Test(t, "preflight/wgpu-native", WgpuChecks.Offscreen));
