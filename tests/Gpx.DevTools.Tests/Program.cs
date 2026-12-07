using Gpx.DevTools.Tests;
using Gpx.Testing;

return TestRunner.Run(typeof(InspectorTests).Assembly.GetName().Name!, args,
[
    InspectorTests.Register, ReplayInspectorTests.Register, HotReloadTests.Register,
#if !GPX_MANAGED_TESTS
    MacRecordingTests.Register,
#endif
]);
