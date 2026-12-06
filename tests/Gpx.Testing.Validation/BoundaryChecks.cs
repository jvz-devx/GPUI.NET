using Gpx.Testing.Mac;

namespace Gpx.Testing.Validation;

static class BoundaryChecks
{
    public static void Register(TestRegistry t) => t.Group("boundary", t =>
    {
        t.Test("headless: RealWindow and Require(RealWindow) refuse; metadata says headless and lists what it does not prove", () =>
        {
            using var b = Bench.Open("boundary-headless", (p, w, c) => El.Root(p));
            Assert.Equal(UiTestMode.Headless, b.Ui.Mode);
            var ex = Assert.Throws<ModeBoundaryException>(() => _ = b.Ui.RealWindow);
            Has.All(ex.Message, "only available in real-window mode", "OS focus");
            Assert.Throws<ModeBoundaryException>(() => b.Ui.Require(UiTestMode.RealWindow, "needs OS focus"));
            b.Ui.Require(UiTestMode.Headless, "fine");
        });

        t.Test("Mac driver: the public constructor and Open refuse before touching anything when GPX_NO_ACTIVATE is not 1", () =>
        {
            var old = Environment.GetEnvironmentVariable("GPX_NO_ACTIVATE");
            try
            {
                foreach (var v in new string?[] { null, "0", "true", "" })
                {
                    Environment.SetEnvironmentVariable("GPX_NO_ACTIVATE", v);
                    var ex = Assert.Throws<ModeBoundaryException>(() => new MacRealWindowDriver(null!, null!, null!, null!));
                    Has.All(ex.Message, "GPX_NO_ACTIVATE=1");
                    Assert.Throws<ModeBoundaryException>(() => MacRealWindowDriver.Open<Probe>(null, (w, c) => new Probe(), out _));
                }
            }
            finally { Environment.SetEnvironmentVariable("GPX_NO_ACTIVATE", old); }
        });

        t.Test("sessions are independent: two headless sessions have separate clocks", () =>
        {
            using var a = Bench.Open("indep-a", (p, w, c) => El.Root(p));
            using var z = Bench.Open("indep-b", (p, w, c) => El.Root(p));
            a.Ui.AdvanceClock(TimeSpan.FromSeconds(5));
            Assert.Equal(TimeSpan.Zero, z.Ui.Driver.Now);
        });
    });
}
