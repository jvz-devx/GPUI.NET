using Gpx.Analyzers.Tests;
using Gpx.Testing;

return TestRunner.Run("Gpx.Analyzers.Tests", args,
    ConventionTests.Register,
    InfrastructureTests.Register,
    Gpx0001Tests.Register,
    Gpx2002Tests.Register,
    Gpx2003Tests.Register,
    Gpx5001Tests.Register,
    Gpx5002Tests.Register,
    Gpx5003Tests.Register,
    CorpusTests.Register);
return TestRunner.Run("Gpx.Analyzers.Tests", args, ConventionTests.Register, InfrastructureTests.Register, Gpx0001Tests.Register, Gpx2002Tests.Register, Gpx2003Tests.Register, Gpx5001Tests.Register, Gpx5002Tests.Register, Gpx5003Tests.Register, CorpusTests.Register);
// One registration per line, so lanes that each append a line union-merge cleanly.
Action<TestRegistry>[] suites =
[
    CorpusTests.Register,
    Gpx3001Tests.Register,
    Gpx3002Tests.Register,
    Gpx3003Tests.Register,
    Gpx4001Tests.Register,
    Gpx4002Tests.Register,
    Gpx4003Tests.Register,
    Gpx4004Tests.Register,
    ThreadBreakItTests.Register,
    UseAfterReachTests.Register,
];

return TestRunner.Run("Gpx.Analyzers.Tests", args, suites);
