using Gpx.StyleTests;
using Gpx.Testing;

// Known-gap tests (behavior upstream GPUI has and Gpx lacks, each tied to a coord/issues file) are evaluated up front:
// passing ones are reported as PASS, failing ones as SKIP "KNOWN GAP (...)". GPX_STYLE_STRICT=1 turns them into failures.
Gaps.Configure(args);
return TestRunner.Run(typeof(SurfaceTests).Assembly.GetName().Name!, args,
[
    SurfaceTests.Register,
    LayoutMatrixTests.Register,
    SceneSnapshotTests.Register,
    TextStyleTests.Register,
    ThemeTests.Register,
    InvalidationTests.Register, StateTests.Register, GridTests.Register, ProvenanceTests.Register,
#if !GPX_MANAGED_TESTS
    PixelTests.Register,
#endif
    StyleModelTests.Register, StyleModelTests.RegisterFonts, GpuGapTests.Register,
#if !GPX_MANAGED_TESTS
    StyleModelTests.RegisterGpu,
    t => WgpuChecks.Native.Test(t, "preflight/wgpu-native", WgpuChecks.Offscreen),
#endif
]);
