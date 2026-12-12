using Gpx.Testing;

namespace Gpx.Core.Tests;

static class GridChromeProperties
{
    public static void Register(TestRegistry t) => t.Group("grid Chrome properties", t =>
    {
        t.Test("flexible spans share intrinsic contributions before single-track floors", () =>
            Prop.ForAll(g => (Tracks: g.Int(2, 5), Gap: g.Int(0, 9), Share: g.Int(10, 50),
                Extra: g.Int(1, 80), Max: g.Chance(0.5), Reverse: g.Chance(0.5), Text: g.Chance(0.5)), x =>
            {
                var engine = new LayoutEngine();
                var first = new GridLine(GridPlacement.Line(1), GridPlacement.Auto);
                var all = new GridLine(GridPlacement.Line(1), GridPlacement.Span((ushort)x.Tracks));
                int wide = x.Share + x.Extra;
                int span = x.Share * x.Tracks + x.Gap * (x.Tracks - 1);
                var single = engine.RequestLayout(new Style { Width = wide, GridLocation = new(first, first) }, 16, []);
                var across = x.Text
                    ? engine.RequestMeasuredLayout(new Style { GridLocation = new(all, first) }, 16, (known, avail) =>
                        new Size(known.Width ?? wide + span + (avail.Width.Kind == AvailableSpaceKind.MaxContent ? x.Tracks * x.Extra : 0), 10))
                    : engine.RequestLayout(new Style { Width = span, GridLocation = new(all, first) }, 16, []);
                var probe = engine.RequestLayout(new Style
                {
                    GridLocation = new(new GridLine(GridPlacement.Line(2), GridPlacement.Auto), first),
                }, 16, []);
                LayoutId[] children = x.Reverse ? [across, single, probe] : [single, across, probe];
                var root = engine.RequestLayout(new Style
                {
                    Display = Display.Grid, Width = span, GapX = x.Gap,
                    GridCols = new GridTemplate((ushort)x.Tracks, x.Max ? GridTemplateMinSize.MaxContent : GridTemplateMinSize.MinContent),
                }, 16, children);
                engine.ComputeLayout(root, AvailableSize.Definite(new Size(500, 500)), 64);
                // Grid-125: fixed sizes compete in one round. Grid-71: measured text
                // shares its remaining deficit after the single item's width is known.
                int share = x.Share + (x.Text && x.Max ? x.Extra : 0);
                var box = engine.LayoutBounds(probe);
                Assert.Near(wide + x.Gap + (x.Text ? share : 0), box.Left, 0.02f);
                Assert.Near(share, box.Width, 0.02f);
            }, cases: 150));
    });
}
