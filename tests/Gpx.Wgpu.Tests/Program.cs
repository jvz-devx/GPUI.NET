using Gpx.Wgpu.Tests;

bool selected = args.Contains("--filter") || args.Contains("--only");
// GPU frame timing is opt-in; the suite measures it (timing, path and window tests), so the shared contexts are created with it.
if (Environment.GetEnvironmentVariable("GPX_WGPU_TIMESTAMPS") is null) Environment.SetEnvironmentVariable("GPX_WGPU_TIMESTAMPS", "1");
string? windowSkip = Environment.GetEnvironmentVariable("GPX_SKIP_WINDOW") == "1" ? "GPX_SKIP_WINDOW=1" : null;
return TestRunner.Run("Gpx.Wgpu.Tests", args, NativeLifetimeTests.Register, AbiTests.Register, AtlasTests.Register, StyleTests.Register, SurfaceGateTests.RegisterManaged,
    ContextLifetimeTests.Register, RegressionTests.Register, BackendChoiceTests.Register, RegressionTests.RegisterBatching, MacInputTests.Register, OcclusionTests.Register,
    t => WgpuChecks.Native.Register(t, selected, null, AbiTests.RegisterNative, PixelTests.Register, DamageTests.Register, ParityTests.Register, PathTests.Register,
        SurfaceTests.Register, NativeTargetTests.Register, TimingTests.Register, LifecycleTests.Register, SurfaceGateTests.Register, PipelineTests.Register,
        RenderOnlyFallbackTests.Register, OcclusionTests.RegisterNative),
    t => WgpuChecks.Native.Register(t, selected || OperatingSystem.IsMacOS(), windowSkip, WindowTests.Register));
