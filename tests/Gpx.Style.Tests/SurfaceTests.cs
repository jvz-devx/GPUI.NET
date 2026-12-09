using Gpx.Styling;
using Gpx.Testing;

namespace Gpx.StyleTests;

/// <summary>
/// The Styled surface vs upstream: every generated box/border/corner helper sets exactly the fields upstream sets, with the
/// same value (compared resolved at rem 16 / percent base 1000), and nothing else; plus the hand-written helpers.
/// </summary>
static class SurfaceTests
{
    static bool Same(Length expected, Length? actual)
    {
        if (actual is not { } a) return false;
        if (expected.IsAuto || a.IsAuto) return expected.IsAuto == a.IsAuto;
        if (expected.IsFraction != a.IsFraction) return false;
        var e = expected.Resolve(16, 1000)!.Value; var v = a.Resolve(16, 1000)!.Value;
        return MathF.Abs(e - v) < 1e-3f;
    }

    public static void Register(TestRegistry t) => t.Group("surface", t =>
    {
        t.Test("box/border/corner helpers set upstream fields+values (generated table)", () =>
        {
            // Every row, including the rounded_xs / rounded_sm radii (0.125rem / 0.25rem upstream).
            var errors = new List<string>();
            foreach (var (name, upstream, call, fields, expected) in SurfaceTable.Rows)
            {
                var r = new StyleRefinement();
                call(r);
                foreach (var f in SurfaceTable.BoxFields)
                {
                    var actual = SurfaceTable.Get(r, f);
                    if (fields.Contains(f)) { if (!Same(expected, actual)) errors.Add($"{name} ({upstream}): {f} expected {expected} got {actual?.ToString() ?? "unset"}"); }
                    else if (actual is not null) errors.Add($"{name} ({upstream}): unexpected {f} = {actual}");
                }
            }
            if (errors.Count > 0) Assert.Fail($"{errors.Count} mismatches:\n  " + string.Join("\n  ", errors.Take(40)));
            Assert.Equal(1009, SurfaceTable.Rows.Length, "table should cover every generated box/border/corner helper");
        });

        t.Test("flex shorthands (flex_1 / flex_auto / flex_initial / flex_none)", () =>
        {
            var a = new StyleRefinement().Flex1();
            Assert.Equal(1f, a.FlexGrow); Assert.Equal(1f, a.FlexShrink); Assert.True(a.FlexBasis is { IsFraction: true, Value: 0 }, $"flex_1 basis = relative(0), got {a.FlexBasis}");
            var b = new StyleRefinement().FlexAuto();
            Assert.Equal(1f, b.FlexGrow); Assert.Equal(1f, b.FlexShrink); Assert.True(b.FlexBasis is { IsAuto: true });
            var c = new StyleRefinement().FlexInitial();
            Assert.Equal(0f, c.FlexGrow); Assert.Equal(1f, c.FlexShrink); Assert.True(c.FlexBasis is { IsAuto: true });
            var d = new StyleRefinement().FlexNone();
            Assert.Equal(0f, d.FlexGrow); Assert.Equal(0f, d.FlexShrink); Assert.True(d.FlexBasis is { IsAuto: true });
            Assert.Equal(1f, new StyleRefinement().FlexGrow1().FlexGrow); Assert.Equal(1f, new StyleRefinement().FlexShrink1().FlexShrink);
            Assert.Equal(0f, new StyleRefinement().FlexGrow0().FlexGrow); Assert.Equal(0f, new StyleRefinement().FlexShrink0().FlexShrink);
        });

        t.Test("overflow helpers: per-axis helpers leave the other axis unset", () =>
        {
            var o = new StyleRefinement().OverflowHidden(); Assert.Equal(Overflow.Hidden, o.OverflowX); Assert.Equal(Overflow.Hidden, o.OverflowY);
            var ox = new StyleRefinement().OverflowXHidden(); Assert.Equal(Overflow.Hidden, ox.OverflowX); Assert.Null(ox.OverflowY);
            var oy = new StyleRefinement().OverflowYHidden(); Assert.Equal(Overflow.Hidden, oy.OverflowY); Assert.Null(oy.OverflowX);
        });

        t.Test("alignment helpers", () =>
        {
            Assert.Equal(AlignItems.FlexStart, new StyleRefinement().ItemsStart().AlignItems); // upstream items_start = FlexStart
            Assert.Equal(AlignItems.FlexEnd, new StyleRefinement().ItemsEnd().AlignItems);
            Assert.Equal(AlignItems.FlexStart, new StyleRefinement().SelfFlexStart().AlignSelf);
            Assert.Equal(AlignItems.FlexEnd, new StyleRefinement().SelfFlexEnd().AlignSelf);
            Assert.Equal(AlignItems.End, new StyleRefinement().SelfEnd().AlignSelf);
            Assert.Equal(JustifyContent.Start, new StyleRefinement().JustifyStart().JustifyContent);
            Assert.Equal(JustifyContent.FlexStart, new StyleRefinement().ContentStart().AlignContent);
            Assert.Equal(JustifyContent.FlexEnd, new StyleRefinement().ContentEnd().AlignContent);
            // No layout test reaches these two.
            Assert.Equal(AlignItems.Baseline, new StyleRefinement().ItemsBaseline().AlignItems);
            Assert.Equal(AlignItems.Stretch, new StyleRefinement().ItemsStretch().AlignItems);
            // content_normal clears a set field instead of writing a value.
            Assert.Null(new StyleRefinement().ContentCenter().ContentNormal().AlignContent);
        });

        t.Test("shadow presets match upstream values (2xs..2xl)", () =>
        {
            static string D(StyleRefinement r) => string.Join(" | ", r.BoxShadows!.Select(s => $"{s.Offset.X},{s.Offset.Y} b{s.BlurRadius} s{s.SpreadRadius} a{MathF.Round(s.Color.A, 2)}"));
            Assert.Equal("0,1 b0 s0 a0.05", D(new StyleRefinement().Shadow2xs()));
            Assert.Equal("0,1 b2 s0 a0.05", D(new StyleRefinement().ShadowXs()));
            Assert.Equal("0,1 b3 s0 a0.1 | 0,1 b2 s-1 a0.1", D(new StyleRefinement().ShadowSm()));
            Assert.Equal("0,4 b6 s-1 a0.1 | 0,2 b4 s-2 a0.1", D(new StyleRefinement().ShadowMd()));
            Assert.Equal("0,10 b15 s-3 a0.1 | 0,4 b6 s-4 a0.1", D(new StyleRefinement().ShadowLg()));
            Assert.Equal("0,20 b25 s-5 a0.1 | 0,8 b10 s-6 a0.1", D(new StyleRefinement().ShadowXl()));
            Assert.Equal("0,25 b50 s-12 a0.25", D(new StyleRefinement().Shadow2xl()));
            Assert.Equal(0, new StyleRefinement().ShadowNone().BoxShadows!.Count);
        });

        t.Test("text size scale matches upstream rems", () =>
        {
            Assert.Equal(Length.Rems(0.75f), new StyleRefinement().TextXs().Text.FontSize);
            Assert.Equal(Length.Rems(0.875f), new StyleRefinement().TextSm().Text.FontSize);
            Assert.Equal(Length.Rems(1f), new StyleRefinement().TextBase().Text.FontSize);
            Assert.Equal(Length.Rems(1.125f), new StyleRefinement().TextLg().Text.FontSize);
            Assert.Equal(Length.Rems(1.25f), new StyleRefinement().TextXl().Text.FontSize);
            Assert.Equal(Length.Rems(1.5f), new StyleRefinement().Text2xl().Text.FontSize);
            Assert.Equal(Length.Rems(1.875f), new StyleRefinement().Text3xl().Text.FontSize);
        });

        t.Test("text helpers (italic, whitespace, ellipsis, align, truncate, line clamp, font)", () =>
        {
            // Single-field helpers no text test reaches.
            Assert.Equal(FontStyle.Italic, new StyleRefinement().Italic().Text.FontStyle);
            Assert.Equal(FontStyle.Normal, new StyleRefinement().NotItalic().Text.FontStyle);
            Assert.Equal(WhiteSpace.Normal, new StyleRefinement().WhitespaceNormal().Text.WhiteSpace);
            Assert.Equal(TextAlign.Right, new StyleRefinement().TextAlign(TextAlign.Right).Text.TextAlign);
            Assert.Equal(Rgba.White, new StyleRefinement().TextBg(Rgba.White).Text.BackgroundColor);
            // text_ellipsis / _start / _middle: same "…", different side.
            Assert.Equal(new TextOverflow("…", TruncateSide.End), new StyleRefinement().TextEllipsis().Text.TextOverflow);
            Assert.Equal(new TextOverflow("…", TruncateSide.Start), new StyleRefinement().TextEllipsisStart().Text.TextOverflow);
            Assert.Equal(new TextOverflow("…", TruncateSide.Middle), new StyleRefinement().TextEllipsisMiddle().Text.TextOverflow);
            // Shorthands that set several fields.
            var tr = new StyleRefinement().Truncate();
            Assert.Equal(Overflow.Hidden, tr.OverflowX); Assert.Equal(Overflow.Hidden, tr.OverflowY);
            Assert.Equal(WhiteSpace.Nowrap, tr.Text.WhiteSpace); Assert.NotNull(tr.Text.TextOverflow);
            var lc = new StyleRefinement().LineClamp(2);
            Assert.Equal(2, lc.Text.LineClamp);
            Assert.Equal(Overflow.Hidden, lc.OverflowY);
            Assert.Equal(Overflow.Hidden, lc.OverflowX, "upstream line_clamp calls overflow_hidden() (both axes)");
            var f = new StyleRefinement().Font(new Font("Menlo", FontWeight.Bold, FontStyle.Italic));
            Assert.Equal("Menlo", f.Text.FontFamily); Assert.Equal(FontWeight.Bold, f.Text.FontWeight); Assert.Equal(FontStyle.Italic, f.Text.FontStyle);
        });

        t.Test("text decoration helpers follow upstream defaults", () =>
        {
            Assert.Equal(new UnderlineStyle(1, null, false), new StyleRefinement().Underline().Text.Underline);
            Assert.Equal(new StrikethroughStyle(1, null), new StyleRefinement().LineThrough().Text.Strikethrough);
            // Without a prior underline the helpers start from the zero default (thickness 0), exactly like upstream.
            Assert.Equal(new UnderlineStyle(0, Rgba.White, false), new StyleRefinement().TextDecorationColor(Rgba.White).Text.Underline);
            Assert.Equal(new UnderlineStyle(2, null, true), new StyleRefinement().TextDecorationWavy().TextDecoration2().Text.Underline);
            Assert.Equal(new UnderlineStyle(8, null, false), new StyleRefinement().Underline().TextDecoration8().Text.Underline);
            Assert.Equal(new UnderlineStyle(1, null, false), new StyleRefinement().Underline().TextDecorationWavy().TextDecorationSolid().Text.Underline);
            Assert.Null(new StyleRefinement().Underline().TextDecorationNone().Text.Underline);
        });

        t.Test("cursor helpers cover every upstream cursor_* method (21 CursorStyle members)", () =>
        {
            var cases = new (string Upstream, CursorStyle? Got, CursorStyle Want)[]
            {
                ("cursor_default", new StyleRefinement().CursorDefault().Cursor, CursorStyle.Arrow),
                ("cursor_pointer", new StyleRefinement().CursorPointer().Cursor, CursorStyle.PointingHand),
                ("cursor_text", new StyleRefinement().CursorText().Cursor, CursorStyle.IBeam),
                ("cursor_move", new StyleRefinement().CursorMove().Cursor, CursorStyle.ClosedHand),
                ("cursor_not_allowed", new StyleRefinement().CursorNotAllowed().Cursor, CursorStyle.OperationNotAllowed),
                ("cursor_grab", new StyleRefinement().CursorGrab().Cursor, CursorStyle.OpenHand),
                ("cursor_grabbing", new StyleRefinement().CursorGrabbing().Cursor, CursorStyle.ClosedHand),
                ("cursor_ew_resize", new StyleRefinement().CursorEwResize().Cursor, CursorStyle.ResizeLeftRight),
                ("cursor_ns_resize", new StyleRefinement().CursorNsResize().Cursor, CursorStyle.ResizeUpDown),
                ("cursor_no_drop", new StyleRefinement().CursorNoDrop().Cursor, CursorStyle.OperationNotAllowed),
                ("cursor_context_menu", new StyleRefinement().CursorContextMenu().Cursor, CursorStyle.ContextualMenu),
                ("cursor_crosshair", new StyleRefinement().CursorCrosshair().Cursor, CursorStyle.Crosshair),
                ("cursor_vertical_text", new StyleRefinement().CursorVerticalText().Cursor, CursorStyle.IBeamCursorForVerticalLayout),
                ("cursor_alias", new StyleRefinement().CursorAlias().Cursor, CursorStyle.DragLink),
                ("cursor_copy", new StyleRefinement().CursorCopy().Cursor, CursorStyle.DragCopy),
                ("cursor_nesw_resize", new StyleRefinement().CursorNeswResize().Cursor, CursorStyle.ResizeUpRightDownLeft),
                ("cursor_nwse_resize", new StyleRefinement().CursorNwseResize().Cursor, CursorStyle.ResizeUpLeftDownRight),
                ("cursor_col_resize", new StyleRefinement().CursorColResize().Cursor, CursorStyle.ResizeColumn),
                ("cursor_row_resize", new StyleRefinement().CursorRowResize().Cursor, CursorStyle.ResizeRow),
                ("cursor_n_resize", new StyleRefinement().CursorNResize().Cursor, CursorStyle.ResizeUp),
                ("cursor_e_resize", new StyleRefinement().CursorEResize().Cursor, CursorStyle.ResizeRight),
                ("cursor_s_resize", new StyleRefinement().CursorSResize().Cursor, CursorStyle.ResizeDown),
                ("cursor_w_resize", new StyleRefinement().CursorWResize().Cursor, CursorStyle.ResizeLeft),
            };
            foreach (var (u, got, want) in cases) Assert.Equal(want, got, u);
            var covered = cases.Select(c => c.Want).ToHashSet();
            var missing = Enum.GetValues<CursorStyle>().Where(c => !covered.Contains(c)).ToArray();
            Assert.True(missing.Length == 0, "CursorStyle members without a helper: " + string.Join(", ", missing));
        });

        t.Test("refinement merge: later set fields win, unset fields keep earlier values", () =>
        {
            var a = new StyleRefinement().P4().Bg(Rgba.White).TextColor(Rgba.Black);
            var b = new StyleRefinement().Pt2().Bg(Rgba.Black);
            a.Refine(b);
            Assert.Equal(Length.Rems(0.5f), a.PaddingTop); Assert.Equal(Length.Rems(1f), a.PaddingLeft);
            Assert.Equal(Background.Solid(Rgba.Black), a.Background); Assert.Equal(Rgba.Black, a.Text.Color);
            var style = new Style().Refine(a);
            Assert.Equal(Length.Rems(0.5f), style.PaddingTop);
            Assert.Equal(Display.Block, style.Display, "GPUI default display is block");
            Assert.Equal(0f, style.FlexGrow); Assert.Equal(1f, style.FlexShrink); Assert.True(style.FlexBasis.IsAuto);
        });

        t.Test("presets: Apply / Compose / Then / Build (.NET convenience)", () =>
        {
            Func<StyleRefinement, StyleRefinement> pad = s => s.P2();
            Func<StyleRefinement, StyleRefinement> red = s => s.Bg(Rgba.FromRgb(0xFF0000));
            var both = Refinements.Compose(pad, red, s => s.Pt4());
            var built = both.Build();
            Assert.Equal(Length.Rems(1f), built.PaddingTop); Assert.Equal(Length.Rems(0.5f), built.PaddingLeft);
            var d = Ui.Div().Apply(pad.Then(red)).Apply(new StyleRefinement().Mt1());
            Assert.Equal(Length.Rems(0.5f), d.Style.PaddingBottom); Assert.Equal(Background.Solid(Rgba.FromRgb(0xFF0000)), d.Style.Background);
            Assert.Equal(Length.Rems(0.25f), d.Style.MarginTop);
            // A preset that returns a different refinement is merged, not dropped.
            var e = Ui.Div().Apply(_ => new StyleRefinement().W4());
            Assert.Equal(Length.Rems(1f), e.Style.Width);
        });
    });
}
