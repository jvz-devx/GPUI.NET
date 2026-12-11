using Gpx.Analyzers.Tests;
using Gpx.Testing;

// One registration per line, so lanes that each append a line union-merge cleanly.
Action<TestRegistry>[] suites =
[
    CorpusTests.Register,
    Gpx0001AdversarialTests.Register,
    Gpx0001FixTests.Register,
    Gpx0001DiscardTests.Register,
// One "X.Register," line per test class, so the union merge of tests/*/Program.cs combines lanes (R10-RULE-LANE.md).
return TestRunner.Run("Gpx.Analyzers.Tests", args,
    ConventionTests.Register,
    InfrastructureTests.Register,
    Gpx0001Tests.Register,
    Gpx2001Tests.Register,
    Gpx2002Tests.Register,
    Gpx2003Tests.Register,
    Gpx5001Tests.Register,
    Gpx5002Tests.Register,
    Gpx5003Tests.Register,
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
    Gpx0101Tests.Register,
    Gpx0102Tests.Register,
    KeymapDifferentialTests.Register,
    Gpx0103Tests.Register,
    Gpx8001Tests.Register,
    Gpx8002Tests.Register,
    Gpx8003Tests.Register,
    Gpx8004Tests.Register,
    Gpx1001Tests.Register,
    Gpx1002Tests.Register,
    Gpx1005Tests.Register,
    Gpx1006Tests.Register,
    Gpx1003Tests.Register,
    Gpx1004Tests.Register,
    Gpx6006Tests.Register,
    FramePhaseTests.Register,
    RenderStateTests.Register,
    Gpx6008Tests.Register,
    Gpx6009Tests.Register,
    Gpx7003Tests.Register,
    CorpusTests.Register);
return TestRunner.Run("Gpx.Analyzers.Tests", args, ConventionTests.Register, InfrastructureTests.Register, Gpx0001Tests.Register, Gpx0001AdversarialTests.Register, Gpx2002Tests.Register, Gpx2003Tests.Register, Gpx5001Tests.Register, Gpx5002Tests.Register, Gpx5003Tests.Register, CorpusTests.Register);
return TestRunner.Run("Gpx.Analyzers.Tests", args, ConventionTests.Register, InfrastructureTests.Register, Gpx0001Tests.Register, Gpx0001AdversarialTests.Register, Gpx0001FixTests.Register, Gpx2002Tests.Register, Gpx2003Tests.Register, Gpx5001Tests.Register, Gpx5002Tests.Register, Gpx5003Tests.Register, CorpusTests.Register);
    CorpusTests.Register);
