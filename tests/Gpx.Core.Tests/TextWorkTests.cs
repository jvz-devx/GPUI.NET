using Gpx.Headless;
using Gpx.Testing;

namespace Gpx.Core.Tests;

static class TextWorkTests
{
    static ShapedLine Shape(int length)
    {
        var text = new string('a', length);
        return new TextSystem(new HeadlessTextSystem()).ShapeLine(text, 16, [new TextRun(length, new Font(Font.SystemUi), Rgba.Black)]);
    }

    public static void Register(TestRegistry tests) => tests.Group("paragraph work", group =>
    {
        group.Test("wrap visits logical clusters linearly", () => CheckWidths(true));
        group.Test("min-content visits logical clusters linearly", () => CheckWidths(false));
        group.Test("paint visits only wrapped glyph ranges", () =>
        {
            var line = Shape(1024);
            var wrapped = new WrappedLine(line, LineWrapper.WrapBoundaries(line.Text, line, 64));
            using var app = TestAppContext.New(new Size(100, 100));
            var view = app.AddEmptyWindow();
            view.Draw((window, cx) => Ui.Canvas((bounds, w, c) => 0, (bounds, state, w, c) =>
                wrapped.Paint(Point.Zero, 16, TextAlign.Left, null, w, c)).SizeFull());
            Assert.Equal((long)line.Glyphs.Length, line.PaintGlyphVisits);
        });
    });

    static void CheckWidths(bool wrap)
    {
        long Count(int length)
        {
            var line = Shape(length);
            if (wrap) Assert.Equal(length / 8 - 1, LineWrapper.WrapBoundaries(line.Text, line, 64).Length);
            else Assert.Near(length * 8, LineWrapper.MinContentWidth(line.Text, line));
            return line.ClusterVisits;
        }
        long small = Count(1024), large = Count(2048);
        Assert.True(small > 0 && large <= small * 2.2, $"cluster visits for 1024/2048 glyphs: {small}/{large}");
    }
}
