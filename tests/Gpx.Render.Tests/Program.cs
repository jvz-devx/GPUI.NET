using Gpx.Render.Tests;
using Gpx.Testing;

// Gpx.Render.Tests: offscreen Metal pixel tests, Metal-vs-CoreGraphics agreement, CoreText shaping,
// and real-NSWindow tests (background windows, no permissions). Options: --filter, --results, --list (TestKit).
// GPX_RENDER_DUMP=<dir> writes PNGs of rendered images; GPX_SKIP_WINDOW=1 skips the window group.
return TestRunner.Run("Gpx.Render.Tests", args,
    MetalTests.Register,
    TextTests.Register,
    WindowTests.Register,
    SystemTests.Register,
    SurfaceTests.Register,
    AccessibilityTests.Register,
    MenuTests.Register,
    ChromeTests.Register,
    ImageTests.Register,
    PathRenderTests.Register,
    InputBridgeTests.Register,
    StyleRenderTests.Register,
    FontFeatureTests.Register,
    AccessibilityCoreTests.Register,
    PathCoreTests.Register,
    SurfaceCoreTests.Register,
    MacClipboardTests.Register,
    MacDispatcherTests.Register,
    MacDispatchDiag.Register,
    MacPowerTests.Register,
    MacWindowOptionsTests.Register,
    MacFrameThrottleTests.Register,
    MacSecureTextTests.Register,
    MacSecureSignalTests.Register,
    MacOpenDisplaysTests.Register,
    MacWindowModesTests.Register,
    MacWindowConstructionTests.Register);
