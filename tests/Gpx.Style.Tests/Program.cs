using Gpx.StyleTests;
using Gpx.Testing;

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
    StyleModelTests.Register, StyleModelTests.RegisterFonts,
#if !GPX_MANAGED_TESTS
    StyleModelTests.RegisterGpu,
    t => WgpuChecks.Native.Test(t, "preflight/wgpu-native", WgpuChecks.Offscreen),
#endif
]);
