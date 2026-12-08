using System.Runtime.CompilerServices;
using Gpx.Headless;
using Gpx.Testing;

namespace Gpx.Core.Tests;

static partial class Round6CoreTests
{
    public static void Register(TestRegistry tests) => tests.Group("round6-core", tests =>
    {
        tests.Test("application creation must run on the platform thread", () =>
        {
            var platform = new HeadlessPlatform();
            var error = Task.Run(() => Assert.Throws<InvalidOperationException>(() => Application.New(platform)))
                .GetAwaiter().GetResult();
            Assert.True(error.Message.Contains("platform's main (UI) thread", StringComparison.Ordinal), error.Message);
        });
    });
}
