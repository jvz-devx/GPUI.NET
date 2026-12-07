using Gpx.Render.Tests;
using Gpx.Testing;

// Gpx.Render.Tests (agent A): offscreen Metal pixel tests, Metal-vs-CoreGraphics agreement, CoreText shaping,
// and real-NSWindow tests (background windows, no permissions). Options: --filter, --results, --list (TestKit).
// GPX_RENDER_DUMP=<dir> writes PNGs of rendered images; GPX_SKIP_WINDOW=1 skips the window group.
return TestRunner.Run("Gpx.Render.Tests", args, MetalTests.Register, TextTests.Register, WindowTests.Register, SystemTests.Register, SurfaceTests.Register, AccessibilityTests.Register, MenuTests.Register, ChromeTests.Register, ImageTests.Register, PathRenderTests.Register, InputBridgeTests.Register, StyleRenderTests.Register, FontFeatureTests.Register
#if !GPX_STANDALONE
            , AccessibilityCoreTests.Register, PathCoreTests.Register, SurfaceCoreTests.Register
            , MacClipboardTests.Register, MacDispatcherTests.Register, MacPowerTests.Register, MacWindowOptionsTests.Register   // lane M2
            , MacFrameThrottleTests.Register, MacSecureTextTests.Register   // lane M3
            , MacSecureSignalTests.Register   // lane C3
            , MacOpenDisplaysTests.Register   // lane M4
            , MacWindowModesTests.Register   // lane M5
            , MacWindowConstructionTests.Register
#endif
            );
