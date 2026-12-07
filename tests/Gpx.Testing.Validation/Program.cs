using Gpx.Testing;
using Gpx.Testing.Validation;

// Lane TV validation suite. Args: --real-window (background real-window group only), plus TestKit's --filter/--results/--list.
// GPX_TESTING_ARTIFACTS=<dir>: every headless scenario writes artifacts there (policy Always) for the byte-for-byte determinism check.
bool real = args.Contains("--real-window");
var rest = args.Where(a => a != "--real-window").ToArray();
if (real)
    return TestRunner.Run("Gpx.Testing.Validation (real window, background)", rest, RealWindowChecks.Register);
return TestRunner.Run("Gpx.Testing.Validation (headless)", rest,
    LocatorChecks.Register, ActionabilityChecks.Register, ActionChecks.Register, AssertionChecks.Register,
    SecretChecks.Register, ArtifactChecks.Register, BoundaryChecks.Register, StarterChecks.Register);
