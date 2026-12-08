using Gpx.Testing;
using Gpx.Testing.Tests;

// Gpx.Testing.Tests (lane T): the UI testing library's own tests, headless. Options: --filter, --results, --list (TestKit).
return TestRunner.Run("Gpx.Testing.Tests", args, LocatorTests.Register, ActionabilityTests.Register, ActionTests.Register,
    ExpectTests.Register, ArtifactTests.Register, BoundaryTests.Register, SecureFlagTests.Register,
    FindingFixTests.Register, DispatcherDeadlineTests.Register, OwnershipTests.Register,
    MacRendererSelectionTests.Register, MacDispatcherStopTokenTests.Register, TestKitSelfTests.Register,
    SpawnFailureTests.Register, ExpectDiagnosticsTests.Register);   // lane TX1: the shared runner's --results JSON and TestFiles (tests/Gpx.TestKit)
