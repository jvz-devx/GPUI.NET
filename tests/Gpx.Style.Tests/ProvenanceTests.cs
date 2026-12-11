using Gpx.Headless;
using Gpx.Styling;
using Gpx.Testing;
using static Gpx.StyleTests.H;

namespace Gpx.StyleTests;

/// <summary>DX10 token provenance (dev-only .NET convenience): which preset / theme token / state layer produced a value.</summary>
static class ProvenanceTests
{
    sealed class Recorder : IWindowInspector
    {
        public FrameReport? Last;
        public bool CaptureNodes => true;
        public void OnFrame(Window window, FrameReport report) => Last = report;
    }

    static void WithProvenance(Action body)
    {
        bool was = StyleProvenance.Enabled;
        StyleProvenance.Enabled = true;
        try { body(); } finally { StyleProvenance.Enabled = was; }
    }

    static ProvenanceRow Row(IReadOnlyList<ProvenanceRow> rows, string field) =>
        rows.FirstOrDefault(r => r.Field == field) ?? throw new AssertionException($"no provenance row for {field}: {string.Join(", ", rows.Select(r => r.Field))}");

    public static void Register(TestRegistry t) => t.Group("provenance", t =>
    {
        var th = Theme.Light;
        t.Test("off by default: presets are returned unwrapped and nothing is recorded", () =>
        {
            Assert.False(StyleProvenance.Enabled, "GPX_STYLE_PROVENANCE is not set in the test run");
            Func<StyleRefinement, StyleRefinement> f = s => s.P4();
            Assert.True(ReferenceEquals(f, StyleProvenance.Named("x", f)), "Named returns the same delegate when disabled");
            var d = Ui.Div().Apply(th.Card());
            Assert.Equal(0, StyleProvenance.Of(d.Style).Count);
        });
        t.Test("preset records each field it wrote with the matching theme tokens", () => WithProvenance(() =>
        {
            var d = Ui.Div().Apply(th.Card());
            var e = StyleProvenance.Of(d.Style);
            var bg = e.Single(x => x.Field == "Background");
            Assert.Equal("ThemeStyles.Card", bg.Source);
            Assert.Equal("Gpx Light", bg.Theme);
            Assert.True(bg.Tokens.Contains("Colors.Surface"), "background ← Colors.Surface: " + string.Join(",", bg.Tokens));
            Assert.SequenceEqual(["Spacing.Md"], e.Single(x => x.Field == "PaddingLeft").Tokens);
            Assert.SequenceEqual(["Radii.Md"], e.Single(x => x.Field == "RadiusTopLeft").Tokens);
            Assert.SequenceEqual(["Colors.Text"], e.Single(x => x.Field == "Text.Color").Tokens);
            Assert.SequenceEqual(["Colors.Border"], e.Single(x => x.Field == "BorderColor").Tokens);
        }));
        t.Test("Explain: the winning state layer, its preset and token (hover over base)", () => WithProvenance(() =>
        {
            var d = Ui.Div().Id("card").Apply(th.Card()).Hover(th.CardHover());
            var i = d.Interactivity;
            var hovered = new Style().Refine(i.BaseStyle).Refine(i.HoverStyle!);
            var rows = StyleProvenance.Explain(hovered, i, th, StyleLayers.Base | StyleLayers.Hover);
            var bg = Row(rows, "Background");
            Assert.Equal(StyleLayers.Hover, bg.Layer);
            Assert.Equal("ThemeStyles.CardHover", bg.Source);
            Assert.SequenceEqual(["Colors.SurfaceRaised"], bg.Tokens);
            var pad = Row(rows, "PaddingLeft");
            Assert.Equal(StyleLayers.Base, pad.Layer);
            Assert.Equal("ThemeStyles.Card", pad.Source);

            var idle = new Style().Refine(i.BaseStyle);
            var bg0 = Row(StyleProvenance.Explain(idle, i, th, StyleLayers.Base), "Background");
            Assert.Equal(StyleLayers.Base, bg0.Layer);
            Assert.Equal("ThemeStyles.Card", bg0.Source);
        }));
        t.Test("Explain: a direct call after a preset wins and is reported as such", () => WithProvenance(() =>
        {
            var red = Rgba.FromRgb(0xFF0000);
            var d = Ui.Div().Apply(th.Card()).Bg(red);
            var bg = Row(StyleProvenance.Explain(new Style().Refine(d.Style), d.Interactivity, th), "Background");
            Assert.Equal(StyleLayers.Base, bg.Layer);
            Assert.Equal(null, bg.Source);
            Assert.Equal(0, bg.Tokens.Count, "red is not a theme token");
            Assert.True(bg.Note is not null && bg.Note.Contains("ThemeStyles.Card"), "note names the replaced preset: " + bg.Note);
        }));
        t.Test("Explain without a preset matches theme tokens by value", () =>
        {
            var d = Ui.Div().Bg(th.Colors.Accent).P(th.Spacing.Lg);
            var rows = StyleProvenance.Explain(new Style().Refine(d.Style), d.Interactivity, th);
            Assert.SequenceEqual(["Colors.Accent"], Row(rows, "Background").Tokens);
            Assert.SequenceEqual(["Spacing.Lg"], Row(rows, "PaddingTop").Tokens);
            Assert.Equal(null, Row(rows, "Background").Source);
        });
        t.Test("presets run by state methods (.Hover) record on the state refinement", () => WithProvenance(() =>
        {
            var d = Ui.Div().Id("b").Hover(th.ButtonPrimaryHover());
            var e = StyleProvenance.Of(d.Interactivity.HoverStyle!);
            Assert.Equal("ThemeStyles.ButtonPrimaryHover", e.Single(x => x.Field == "Background").Source);
            Assert.SequenceEqual(["Colors.AccentHover"], e.Single(x => x.Field == "Background").Tokens);
        }));
        t.Test("works on B's inspector data: resolved node style → theme tokens", () =>
        {
            var (cx, _) = Open((v, w, c) => Ui.Div().Flex().P4().Child(Ui.Div().Apply(c.Theme().Card()).W(120).H(40)));
            var rec = new Recorder();
            cx.Window!.Inspector = rec;
            cx.Update(app => app.RefreshWindows()); cx.RunUntilParked();
            Assert.True(rec.Last is not null, "inspector received a frame");
            var node = rec.Last!.Nodes.FirstOrDefault(n => n.LayoutStyle?.Background == Background.Solid(th.Colors.Surface))
                ?? throw new AssertionException("no node with the card background in the inspector report");
            var rows = StyleProvenance.Explain(node.LayoutStyle!, null, cx.App.Theme());
            Assert.True(Row(rows, "Background").Tokens.Contains("Colors.Surface"), "background token");
            Assert.SequenceEqual(["Radii.Md"], Row(rows, "RadiusTopLeft").Tokens);
            Assert.SequenceEqual(["Spacing.Md"], Row(rows, "PaddingLeft").Tokens);
            cx.Dispose();
        });
        t.Test("end to end: InspectorNode.Interactivity → layer, preset and token for base and hover frames", () => WithProvenance(() =>
        {
            var (cx, _) = Open((v, w, c) => Ui.Div().Flex().P4().Child(Ui.Div().Id("card").Apply(c.Theme().Card()).Hover(c.Theme().CardHover()).W(120).H(40)));
            var rec = new Recorder();
            cx.Window!.Inspector = rec;
            cx.SimulateMouseMove(new Point(390, 290)); cx.Update(app => app.RefreshWindows()); cx.RunUntilParked();
            InspectorNode Card() => rec.Last!.Nodes.FirstOrDefault(n => n.Interactivity?.HoverStyle is not null)
                ?? throw new AssertionException("no inspector node with an Interactivity carrying the hover refinement");
            var idle = StyleProvenance.Explain(Card().LayoutStyle!, Card().Interactivity, th);
            var bg = Row(idle, "Background");
            Assert.Equal(StyleLayers.Base, bg.Layer);
            Assert.Equal("ThemeStyles.Card", bg.Source);
            Assert.True(bg.Tokens.Contains("Colors.Surface"), "idle background ← Colors.Surface");
            Assert.Equal("ThemeStyles.Card", Row(idle, "PaddingLeft").Source);

            cx.SimulateMouseMove(new Point(40, 30)); cx.RunUntilParked();
            var hov = Row(StyleProvenance.Explain(Card().LayoutStyle!, Card().Interactivity, th), "Background");
            Assert.Equal(StyleLayers.Hover, hov.Layer);
            Assert.Equal("ThemeStyles.CardHover", hov.Source);
            Assert.SequenceEqual(["Colors.SurfaceRaised"], hov.Tokens);
            cx.Dispose();
        }));
    });
}
