using Gpx.DevTools.Tests;
using Gpx.Testing;

return TestRunner.Run("Gpx.DevTools.Tests", args, InspectorTests.Register, ReplayInspectorTests.Register, HotReloadTests.Register, MacRecordingTests.Register);
