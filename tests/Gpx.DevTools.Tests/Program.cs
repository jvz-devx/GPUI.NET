using Gpx.DevTools.Tests;
using Gpx.Testing;

return TestRunner.Run(typeof(InspectorTests).Assembly.GetName().Name!, args,
[
    InspectorTests.Register, ReplayInspectorTests.Register, HotReloadTests.Register, RegressInspectorTests.Register,
#if GPX_MANAGED_TESTS
    PreviewTests.Register,
#else
    MacRecordingTests.Register,
#endif
]);
