using Gpx.Testing;

namespace Gpx.Input.Tests;

static class StyleIdentityTests
{
    public static void Register(TestRegistry tests) => tests.Group("style identity", group =>
    {
        group.Test("Active without Id names the feature and remedy", () =>
        {
            var error = Assert.Throws<InvalidOperationException>(() =>
                Harness.Open((_, _) => Ui.Div().Active(style => style.Bg(Rgba.White))));
            Assert.True(error.Message.Contains(".Active") && error.Message.Contains(".Id(\""), error.Message);
        });
        group.Test("hover paint without Id", () =>
        {
            var color = Rgba.FromRgb(0x00ff00);
            var (context, _) = Harness.Open((_, _) => Ui.Div().W(40).H(40).Hover(style => style.Bg(color)));
            using (context)
            {
                context.SimulateMouseMove(new Point(80, 80));
                context.SimulateMouseMove(new Point(10, 10));
                context.Draw();
                Assert.True(InteractionTests.HasQuad(context, color));
            }
        });
    });
}
