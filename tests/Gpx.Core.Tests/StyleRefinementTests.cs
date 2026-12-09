using Gpx.Headless;
using Gpx.Styling;
using Gpx.Testing;

namespace Gpx.Core.Tests;

// StyleRefinement keeps a presence bit per field and creates its text refinement on first use. These tests pin the
// behaviour the per-field code had before: null writes, refine and clone, the base-style match and the layout mask.
static class StyleRefinementTests
{
    static readonly Rgba Black = Rgba.FromRgb(0x000000), White = Rgba.FromRgb(0xffffff), Red = Rgba.FromRgb(0xff0000),
        Blue = Rgba.FromRgb(0x0000ff);

    public static void Register(TestRegistry tests) => tests.Group("style refinement", tests =>
    {
        tests.Test("a textless div with state styles does not create text refinements on full and paint-only frames", () =>
        {
            using var cx = TestAppContext.New(new Size(100, 40));
            var target = Ui.Div().Id("t").Size(20).Bg(Black).Hover(s => s.Bg(White)).Active(s => s.Bg(Blue)).OnClick((_, _, _) => { });
            var texted = Ui.Div().Size(20).TextColor(Red);
            var window = cx.OpenWindow(() => new FnView((_, _, _) => Ui.Div().FlexRow().SizeFull().Child(target).Child(texted))).Window;
            long paintFrames = window.Diagnostics.PaintOnlyFrames;
            cx.SimulateMouseMove(new Point(10, 10));
            cx.SimulateMouseDown(new Point(10, 10));
            cx.SimulateMouseUp(new Point(10, 10));
            cx.SimulateMouseMove(new Point(90, 30));
            Assert.True(window.Diagnostics.PaintOnlyFrames > paintFrames, "hover and press ran paint-only frames");
            cx.Draw(window);
            Assert.Null(target.Style.TextOrNull, "base refinement");
            Assert.Null(target.Interactivity.HoverStyle!.TextOrNull, "hover refinement");
            Assert.Null(target.Interactivity.ActiveStyle!.TextOrNull, "active refinement");
            Assert.Equal(Red, Assert.NotNull(texted.Style.TextOrNull).Color);
        });

        tests.Test("a null write clears the field and an empty text refinement counts as unset", () =>
        {
            var r = new StyleRefinement { Width = Length.Px(10), Background = Background.Solid(Red), BoxShadows = [] };
            r.Width = null;
            r.Background = null;
            r.BoxShadows = null;
            r.Text.Underline = null;
            var empty = new StyleRefinement();
            Assert.Null(r.Width);
            Assert.Null(r.Background);
            Assert.Null(r.BoxShadows);
            Assert.True(r.Text.IsEmpty);
            Assert.False(r.AffectsLayout);
            Assert.Equal(empty.BaseStyleBucket(), r.BaseStyleBucket());
            Assert.True(new Style().MatchesBase(r));
            Assert.Null(r.Clone().TextOrNull);
            Assert.Equal(Length.Auto, r.ToStyle().Width);
        });

        tests.Test("the base-style bucket hashes field values without allocating, also after tiering", () =>
        {
            // The fields it hashes, set the way bench rows and cards set them. Under Dynamic PGO the old HashCode.Combine over
            // nullable structs boxed some of them; field bits can't box at any tier.
            var rows = new StyleRefinement[64];
            for (int i = 0; i < rows.Length; i++)
                rows[i] = new StyleRefinement().W(i).H(20).Pt(i % 3).FlexCol().BorderColor(Red).TextSize(12 + i % 2).TextColor(Blue);
            rows[1].Background = Background.LinearGradient(90, Red, Blue);
            rows[2].Bg(Black);
            Assert.Equal(new StyleRefinement().W(5).Bg(Red).BaseStyleBucket(), new StyleRefinement().W(5).Bg(Red).BaseStyleBucket(), "equal fields, equal bucket");
            Assert.Equal(new StyleRefinement { Width = Length.Px(0) }.BaseStyleBucket(), new StyleRefinement { Width = Length.Px(-0f) }.BaseStyleBucket(), "-0 and +0");
            Assert.NotEqual(new StyleRefinement().W(5).BaseStyleBucket(), new StyleRefinement().W(6).BaseStyleBucket(), "a hashed field changes the bucket");
            // Rows and their two children, every div with its own color (n/255 channels), as in a 10,000-row list: a colliding
            // pair takes turns evicting each other from the cache.
            var buckets = new HashSet<int>();
            for (int i = 0; i < 10_000; i++)
            {
                buckets.Add(new StyleRefinement().H(20).FlexRow().Bg(Rgba.FromRgb((uint)i * 2654435761u & 0xffffffu)).BaseStyleBucket());
                buckets.Add(new StyleRefinement().W(16).H(16).Bg(Rgba.FromRgb((uint)(i + 1) * 2654435761u & 0xffffffu)).BaseStyleBucket());
                buckets.Add(new StyleRefinement().W(200).H(12).Bg(Rgba.FromRgb((uint)(i + 2) * 2654435761u & 0xffffffu)).BaseStyleBucket());
            }
            Assert.True(buckets.Count >= 29_990, $"30,000 distinct styles fell into {buckets.Count} buckets");

            int sink = 0;
            var clock = System.Diagnostics.Stopwatch.StartNew();
            while (clock.ElapsedMilliseconds < 300)   // past tier-0, instrumentation and the tier-1 rejit
                foreach (var r in rows) sink += r.BaseStyleBucket();
            long start = GC.GetAllocatedBytesForCurrentThread();
            for (int round = 0; round < 1000; round++)
                foreach (var r in rows) sink += r.BaseStyleBucket();
            long bytes = GC.GetAllocatedBytesForCurrentThread() - start;
            Assert.Equal(0L, bytes, $"64,000 bucket hashes allocated {bytes} B (sink {sink})");
        });

        tests.Test("refine copies set fields only and never shares the text refinement", () =>
        {
            var a = new StyleRefinement().W(10).Bg(Black).TextColor(Red);
            var b = new StyleRefinement().H(5).TextSize(12);
            Assert.True(ReferenceEquals(a, a.Refine(b)));
            Assert.Equal(Length.Px(10), a.Width);
            Assert.Equal(Length.Px(5), a.Height);
            Assert.Equal(Background.Solid(Black), a.Background);
            Assert.Equal(Red, a.Text.Color);
            Assert.Equal(Length.Px(12), a.Text.FontSize);
            a.Text.FontSize = Length.Px(20);
            Assert.Equal(Length.Px(12), b.Text.FontSize);

            var into = new StyleRefinement().Refine(b);
            Assert.False(ReferenceEquals(b.Text, into.Text));
            Assert.Null(new StyleRefinement().Refine(new StyleRefinement().W(4)).TextOrNull);

            var c = a.Clone();
            c.Text.Color = Blue;
            c.Width = null;
            Assert.Equal(Red, a.Text.Color);
            Assert.Equal(Length.Px(10), a.Width);
            Assert.Equal(Length.Px(5), c.Height);
        });

        tests.Test("the base-style match keeps explicit defaults, signed zeros and NaN as before", () =>
        {
            var defaults = new Style();
            Assert.True(defaults.MatchesBase(new StyleRefinement { FlexShrink = 1, Display = Display.Block, Width = Length.Auto }),
                "explicit defaults match an unset field");
            Assert.True(defaults.MatchesBase(new StyleRefinement { FlexGrow = -0f }), "-0 == +0 on a float field");
            var nanGrow = new StyleRefinement { FlexGrow = float.NaN };
            Assert.False(nanGrow.ToStyle().MatchesBase(nanGrow), "NaN != NaN on a float field");
            var nanWidth = new StyleRefinement { Width = Length.Px(float.NaN) };
            Assert.True(nanWidth.ToStyle().MatchesBase(nanWidth), "Length compares floats with Equals, so NaN matches");
            var nanText = new StyleRefinement().TextSize(float.NaN);
            Assert.True(nanText.ToStyle().MatchesBase(nanText), "text fields compare with Equals");
            Assert.False(defaults.MatchesBase(new StyleRefinement().TextColor(Red)));
            Assert.False(new StyleRefinement().TextColor(Red).ToStyle().MatchesBase(new StyleRefinement()));

            var shadowed = new StyleRefinement { BoxShadows = [new BoxShadow(Black, new Point(0, 1), 2)] };
            var style = shadowed.ToStyle();
            Assert.True(style.MatchesBase(shadowed), "same shadow list");
            Assert.False(style.Clone().MatchesBase(shadowed), "shadows compare by reference");
        });

        tests.Test("only layout fields and layout text fields affect layout", () =>
        {
            var paint = new StyleRefinement().Bg(Black).BorderColor(Red).Opacity(0.5f).TextColor(Red);
            paint.Cursor = CursorStyle.PointingHand;
            paint.Debug = true;
            paint.ScrollbarHidden = true;
            Assert.False(paint.AffectsLayout);
            Assert.True(paint.Clone().TextSize(14).AffectsLayout);
            Assert.True(new StyleRefinement { ScrollbarWidth = Length.Px(4) }.AffectsLayout);
            Assert.True(new StyleRefinement { GridLocation = default(GridLocation) }.AffectsLayout);
            Assert.True(new StyleRefinement().FlexGrow().AffectsLayout);
        });

        tests.Test("style clone copies the fields and deep-copies shadows and text", () =>
        {
            var r = new StyleRefinement { BoxShadows = [new BoxShadow(Black, new Point(1, 2), 3)] }
                .W(10).Pt(4).FlexCol().Bg(Red).Opacity(0.25f).TextColor(Blue).TextSize(13);
            var s = r.ToStyle();
            var c = s.Clone();
            Assert.Equal(Length.Px(10), c.Width);
            Assert.Equal(Length.Px(4), c.PaddingTop);
            Assert.Equal(FlexDirection.Column, c.FlexDirection);
            Assert.Equal(Background.Solid(Red), c.Background);
            Assert.Equal((float?)0.25f, c.Opacity);
            Assert.Equal(Blue, c.Text.Color);
            Assert.False(ReferenceEquals(s.Text, c.Text));
            Assert.False(ReferenceEquals(s.BoxShadows, c.BoxShadows));
            Assert.SequenceEqual(s.BoxShadows!, c.BoxShadows!);
            Assert.True(c.Text.SameFields(s.Text));
        });

        tests.Test("provenance explains table fields except the debug outlines", () =>
        {
            var r = new StyleRefinement().W(10).TextColor(Red);
            r.Debug = true;
            var fields = StyleProvenance.Explain(r.ToStyle(), new Interactivity(r)).Select(row => row.Field).ToArray();
            Assert.SequenceEqual(["Width", "Text.Color"], fields);
        });
    });
}
