using Gpx.Testing;
using Gpx.Testing.Tests;

// Gpx.Testing.Tests: the UI testing library's own tests, headless. Options: --filter, --results, --list (TestKit).
return TestRunner.Run("Gpx.Testing.Tests", args,
    LocatorTests.Register,
    ActionabilityTests.Register,
    ActionTests.Register,
    ExpectTests.Register,
    ArtifactTests.Register,
    BoundaryTests.Register,
    SecureFlagTests.Register,
    FindingFixTests.Register,
    DispatcherDeadlineTests.Register,
    OwnershipTests.Register,
    MacRendererSelectionTests.Register,
    MacDispatcherStopTokenTests.Register,
    TestKitSelfTests.Register,
    TestIdDiagnosticsTests.Register,
    DisposedContextTests.Register,
    FailureArtifactTests.Register,
    SpawnFailureTests.Register,
    ExpectDiagnosticsTests.Register,
    HeadlessSceneCopyTests.Register,
    HeadlessHotPathTests.Register,
    RegressTestingTests.Register,
    MacRegressionTests.Register,
    RegressSuspectsTests.Register,
    RegressLocatorSuspectsTests.Register);
