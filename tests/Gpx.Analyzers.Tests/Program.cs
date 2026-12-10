using Gpx.Analyzers.Tests;
using Gpx.Testing;

return TestRunner.Run("Gpx.Analyzers.Tests", args, ConventionTests.Register, InfrastructureTests.Register, Gpx0001Tests.Register, CorpusTests.Register);
