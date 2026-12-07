using Gpx.Testing;
using Gpx.Testing.Validation;

// Lane TV validation suite. Args: --real-window (background real-window group only), plus TestKit's --filter/--results/--list.
// GPX_TESTING_ARTIFACTS=<dir>: every headless scenario writes artifacts there (policy Always) for the byte-for-byte determinism check.
bool real = false;
var runnerArgs = new List<string>();
for (int index = 0; index < args.Length; index++)
{
    string option = args[index];
    if (option == "--real-window")
    {
        if (real) { Console.Error.WriteLine($"duplicate option {option}; nothing was run"); return 2; }
        real = true;
        continue;
    }
    runnerArgs.Add(option);
    if (option is not ("--filter" or "--only" or "--results")) continue;
    if (++index == args.Length || string.IsNullOrWhiteSpace(args[index]) || args[index].StartsWith("--", StringComparison.Ordinal))
    { Console.Error.WriteLine($"{option} requires a value; nothing was run"); return 2; }
    runnerArgs.Add(args[index]);
}
var rest = runnerArgs.ToArray();
if (real)
    return TestRunner.Run("Gpx.Testing.Validation (real window, background)", rest, RealWindowChecks.Register);
return TestRunner.Run("Gpx.Testing.Validation (headless)", rest,
    LocatorChecks.Register, ActionabilityChecks.Register, ActionChecks.Register, AssertionChecks.Register,
    SecretChecks.Register, ArtifactChecks.Register, BoundaryChecks.Register, StarterChecks.Register);
