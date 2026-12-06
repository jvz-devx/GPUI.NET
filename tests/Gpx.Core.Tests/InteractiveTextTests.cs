using Gpx.Headless;
using Gpx.Testing;

namespace Gpx.Core.Tests;

// PARITY 2.6 (B part): InteractiveText — click ranges, hover index, pointer cursor.
static class InteractiveTextTests
{
    public static void Register(TestRegistry t) => t.Group("interactive-text", t =>
    {
        t.Test("click inside a range calls the listener with the range index; outside does nothing", () =>
        {
            var clicked = new List<int>();
            var hovered = new List<int?>();
            // Headless glyphs are 0.5em = 8px wide at the default 16px: "docs" = [9,13) spans x 72..104, "FAQ" = [21,24) x 168..192.
            var (cx, h) = H.Window((v, w, c) => Ui.InteractiveText("t", Ui.Text("Read the docs or the FAQ"))
                .OnClick([(9, 13), (21, 24)], (ix, ww, app) => clicked.Add(ix))
                .OnHover((ix, e, ww, app) => hovered.Add(ix)), 400, 100);
            using var _ = cx;
            float y = 8;
            cx.SimulateClick(new Point(80, y));
            cx.SimulateClick(new Point(180, y));
            cx.SimulateClick(new Point(20, y));
            cx.RunUntilParked();
            Assert.SequenceEqual(new[] { 0, 1 }, clicked);

            // Press in one range, release in the other: no click.
            cx.SimulateMouseDown(new Point(80, y));
            cx.SimulateMouseUp(new Point(180, y));
            Assert.Equal(2, clicked.Count);

            hovered.Clear();
            cx.SimulateMouseMove(new Point(4, y));
            cx.SimulateMouseMove(new Point(6, y));
            cx.SimulateMouseMove(new Point(12, y));
            Assert.SequenceEqual(new int?[] { 0, 1 }, hovered, "reported only when the index changes");
            Assert.Throws<ArgumentOutOfRangeException>(() => Ui.InteractiveText("x", Ui.Text("ab")).OnClick([(1, 5)], (_, _, _) => { }));
        });
    });
}
