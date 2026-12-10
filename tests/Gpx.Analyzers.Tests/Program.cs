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
