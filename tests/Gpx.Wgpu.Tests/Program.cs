using Gpx.Renderer.Wgpu;
using Gpx.Testing;
using Gpx.Wgpu.Tests;

// Gpx.Wgpu.Tests (agent W). Options: --filter, --results, --list (TestKit). GPX_RENDER_DUMP=<dir> writes PNGs (wgpu + metal);
// GPX_SKIP_WINDOW=1 skips the real-window group. Without the pinned wgpu-native library (fresh copy before native/wgpu/fetch.sh)
// every test is reported as skipped with that reason instead of failing.
if (!WgpuContext.IsLibraryAvailable)
    return TestRunner.Run("Gpx.Wgpu.Tests", args, NativeLifetimeTests.Register, t => t.Skip("wgpu/all", "wgpu-native library not found next to the test exe: run native/wgpu/fetch.sh osx-arm64 and rebuild"));
return TestRunner.Run("Gpx.Wgpu.Tests", args, NativeLifetimeTests.Register, AbiTests.Register, PixelTests.Register, AtlasTests.Register, ParityTests.Register, StyleTests.Register, PathTests.Register,
    SurfaceTests.Register, NativeTargetTests.Register, TimingTests.Register, LifecycleTests.Register, SurfaceGateTests.Register, WindowTests.Register);
