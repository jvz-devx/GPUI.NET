using Gpx.Headless;
using Gpx.Testing;

namespace Gpx.Core.Tests;

// PARITY 3.5 (B part): VisualTestContext — window-bound context, element bounds by id, standalone element drawing.
static class VisualTests
{
    sealed class ClickCounter : IRender<ClickCounter>
    {
        public int Count;
        public IIntoElement Render(Window window, Context<ClickCounter> cx)
        {
            var self = cx.Entity;
            return Ui.Div().SizeFull().Flex().FlexCol().Gap(Units.Px(10)).Children(
                Ui.Div().Id("label").H(Units.Px(20)).Child("count " + Count),
                Ui.Div().Id("inc").Size(Units.Px(40)).OnClick((e, w, app) => self.Update(app, (v, c) => { v.Count++; c.Notify(); })));
        }
    }

    public static void Register(TestRegistry t) => t.Group("visual", t =>
    {
        t.Test("AddWindowView: find an element by id, click it, read the view", () =>
        {
            using var cx = TestAppContext.New(new Size(200, 200));
            var (view, vcx) = cx.AddWindowView<ClickCounter>((w, c) => new ClickCounter());
            var inc = vcx.BoundsOf("inc");
            Assert.Equal(new Bounds(0, 30, 40, 40), inc!.Value);
            vcx.SimulateClick(inc.Value.Center);
            vcx.SimulateClick(inc.Value.Center);
            Assert.Equal(2, vcx.Read(view).Count);
            Assert.Equal(null, vcx.BoundsOf("missing"));
            Assert.False(vcx.Window.Diagnostics.Enabled, "BoundsOf restores diagnostics");
        });

        t.Test("Draw renders one element standalone at an origin and returns its bounds", () =>
        {
            using var cx = TestAppContext.New(new Size(200, 200));
            var vcx = cx.AddEmptyWindow();
            var b = vcx.Draw(new Point(10, 20), AvailableSize.Definite(new Size(100, 100)), (w, app) => Ui.Div().Size(Units.Px(30)).Bg(Rgba.FromRgb(0xff0000)));
            Assert.Equal(new Bounds(10, 20, 30, 30), b);
            var quads = vcx.Scene!.Quads.AsSpan().ToArray();
            Assert.Equal(1, quads.Length);
            Assert.Equal(new Bounds(10, 20, 30, 30), quads[0].Bounds);
            var img = vcx.CaptureScreenshot()!;
            Assert.True(img.GetPixel(15, 25).R > 0.9f && img.GetPixel(15, 25).G < 0.1f, "red pixel inside the drawn element: " + img.GetPixel(15, 25));
            // The next refresh renders the root view (empty) again.
            vcx.Update((w, app) => w.Refresh());
            Assert.Equal(0, vcx.Scene!.Quads.Count);
        });

        t.Test("Update and Resize run until parked", () =>
        {
            using var cx = TestAppContext.New(new Size(200, 200));
            var (view, vcx) = cx.AddWindowView<ClickCounter>((w, c) => new ClickCounter());
            vcx.Update(view, (v, c) => { v.Count = 5; c.Notify(); return 0; });
            Assert.Equal(5, vcx.Read(view).Count);
            vcx.Resize(new Size(300, 120));
            Assert.Equal(new Size(300, 120), vcx.Window.ViewportSize);
        });
    });
}
