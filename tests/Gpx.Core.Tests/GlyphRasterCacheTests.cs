using Gpx.Headless;
using Gpx.Testing;

namespace Gpx.Core.Tests;

static class GlyphRasterCacheTests
{
    public static void Register(TestRegistry tests) => tests.Group("glyph raster cache", tests =>
    {
        tests.Test("reuses all recipes in a 3000-glyph working set", () =>
        {
            var text = new TextSystem(new HeadlessTextSystem());
            var font = text.ResolveFont(new Font(Font.SystemUi));
            var keys = Enumerable.Range(0, 3000).Select(index => Glyph(font, index)).ToArray();
            var warm = keys.Select(glyph => text.Raster(glyph).Build).ToArray();
            for (int frame = 0; frame < 40; frame++)
                for (int index = 0; index < keys.Length; index++)
                    Assert.True(ReferenceEquals(warm[index], text.Raster(keys[index]).Build));
        });

        tests.Test("retains a frequently used recipe through 30000 new keys", () =>
        {
            var text = new TextSystem(new HeadlessTextSystem());
            var font = text.ResolveFont(new Font(Font.SystemUi));
            var hot = Glyph(font, 0);
            var recipe = text.Raster(hot).Build;
            for (int index = 1; index <= 30_000; index++)
            {
                text.Raster(Glyph(font, index));
                Assert.True(ReferenceEquals(recipe, text.Raster(hot).Build));
            }
        });
    });

    static RenderGlyphParams Glyph(FontId font, int index) => new(font, new GlyphId((uint)index), 12, 0, 0, 1, false);
}
