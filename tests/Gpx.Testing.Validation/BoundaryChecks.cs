namespace Gpx.Testing.Validation;

static class BoundaryChecks
{
    public static void Register(TestRegistry t) => t.Group("boundary", t =>
    {
        t.Test("sessions are independent: two headless sessions have separate clocks and clipboards", () =>
        {
            using var a = Bench.Open("indep-a", (p, w, c) => El.Root(p));
            using var z = Bench.Open("indep-b", (p, w, c) => El.Root(p));
            a.Ui.AdvanceClock(TimeSpan.FromSeconds(5));
            Assert.Equal(TimeSpan.Zero, z.Ui.Driver.Now);
            a.Ui.Clipboard.WriteText("only-in-a");
            Assert.Equal("only-in-a", a.Ui.Clipboard.ReadText());
            Assert.True(z.Ui.Clipboard.ReadText() != "only-in-a", "clipboard leaked between sessions");
        });
    });
}
