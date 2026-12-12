// Independent oracle for gpui_macros/src/styles.rs at 7c643f45. Do not derive the scales
// or fields from the production generator: its output is what this test checks.
using S = Gpx.StyledExtensions;
using Setter = System.Func<Gpx.StyleRefinement, Gpx.StyleRefinement>;

namespace Gpx.StyleTests;

static class SurfaceTable
{
    internal static readonly string[] BoxFields = ["MarginTop", "MarginRight", "MarginBottom", "MarginLeft", "PaddingTop", "PaddingRight", "PaddingBottom", "PaddingLeft", "InsetTop", "InsetRight", "InsetBottom", "InsetLeft", "Width", "Height", "MinWidth", "MinHeight", "MaxWidth", "MaxHeight", "GapX", "GapY", "BorderTop", "BorderRight", "BorderBottom", "BorderLeft", "RadiusTopLeft", "RadiusTopRight", "RadiusBottomRight", "RadiusBottomLeft"];

    internal static Length? Get(StyleRefinement r, string field) => field switch
    {
        "MarginTop" => r.MarginTop,
        "MarginRight" => r.MarginRight,
        "MarginBottom" => r.MarginBottom,
        "MarginLeft" => r.MarginLeft,
        "PaddingTop" => r.PaddingTop,
        "PaddingRight" => r.PaddingRight,
        "PaddingBottom" => r.PaddingBottom,
        "PaddingLeft" => r.PaddingLeft,
        "InsetTop" => r.InsetTop,
        "InsetRight" => r.InsetRight,
        "InsetBottom" => r.InsetBottom,
        "InsetLeft" => r.InsetLeft,
        "Width" => r.Width,
        "Height" => r.Height,
        "MinWidth" => r.MinWidth,
        "MinHeight" => r.MinHeight,
        "MaxWidth" => r.MaxWidth,
        "MaxHeight" => r.MaxHeight,
        "GapX" => r.GapX,
        "GapY" => r.GapY,
        "BorderTop" => r.BorderTop,
        "BorderRight" => r.BorderRight,
        "BorderBottom" => r.BorderBottom,
        "BorderLeft" => r.BorderLeft,
        "RadiusTopLeft" => r.RadiusTopLeft,
        "RadiusTopRight" => r.RadiusTopRight,
        "RadiusBottomRight" => r.RadiusBottomRight,
        "RadiusBottomLeft" => r.RadiusBottomLeft,
        _ => throw new ArgumentException(field),
    };

    internal readonly record struct Row(string Name, string Upstream, Setter Call, string[] Fields, Length Expected);
    readonly record struct Variant(string Suffix, string Upstream, Length Value);

    internal static readonly Row[] Rows = Build();

    static Row[] Build()
    {
        var rows = new List<Row>(1009);
        var seen = new HashSet<Setter>();
        void Family(string prefix, string upstream, string[] fields, Variant[] scale, Setter[] calls)
        {
            if (calls.Length != scale.Length) throw new InvalidOperationException($"Incomplete {prefix} scale");
            for (int i = 0; i < calls.Length; i++)
            {
                var variant = scale[i];
                string name = prefix + variant.Suffix;
                if (!seen.Add(calls[i])) throw new InvalidOperationException($"Duplicate setter at {name}");
                rows.Add(new(name, upstream + "_" + variant.Upstream, calls[i], fields, variant.Value));
            }
        }

        Variant[] spacing =
        [
            new("0", "0", Length.Px(0f)),
            new("0p5", "0p5", Length.Rems(0.125f)),
            new("1", "1", Length.Rems(0.25f)),
            new("1p5", "1p5", Length.Rems(0.375f)),
            new("2", "2", Length.Rems(0.5f)),
            new("2p5", "2p5", Length.Rems(0.625f)),
            new("3", "3", Length.Rems(0.75f)),
            new("3p5", "3p5", Length.Rems(0.875f)),
            new("4", "4", Length.Rems(1f)),
            new("5", "5", Length.Rems(1.25f)),
            new("6", "6", Length.Rems(1.5f)),
            new("7", "7", Length.Rems(1.75f)),
            new("8", "8", Length.Rems(2f)),
            new("9", "9", Length.Rems(2.25f)),
            new("10", "10", Length.Rems(2.5f)),
            new("11", "11", Length.Rems(2.75f)),
            new("12", "12", Length.Rems(3f)),
            new("16", "16", Length.Rems(4f)),
            new("20", "20", Length.Rems(5f)),
            new("24", "24", Length.Rems(6f)),
            new("32", "32", Length.Rems(8f)),
            new("40", "40", Length.Rems(10f)),
            new("48", "48", Length.Rems(12f)),
            new("56", "56", Length.Rems(14f)),
            new("64", "64", Length.Rems(16f)),
            new("72", "72", Length.Rems(18f)),
            new("80", "80", Length.Rems(20f)),
            new("96", "96", Length.Rems(24f)),
            new("Px1", "px", Length.Px(1f)),
        ];
        Variant auto = new("Auto", "auto", Length.Auto);
        Variant[] margin = [.. spacing, auto];
        Variant[] limit =
        [
            .. spacing,
            new("Full", "full", Length.Fraction(1f)),
            new("1_2", "1_2", Length.Fraction(0.5f)),
            new("1_3", "1_3", Length.Fraction(0.333333f)),
            new("2_3", "2_3", Length.Fraction(0.666667f)),
            new("1_4", "1_4", Length.Fraction(0.25f)),
            new("3_4", "3_4", Length.Fraction(0.75f)),
        ];
        Variant[] size = [.. limit, auto];
        Variant[] border =
        [
            new("0", "0", Length.Px(0f)),
            new("1", "1", Length.Px(1f)),
            new("2", "2", Length.Px(2f)),
            new("4", "4", Length.Px(4f)),
            new("8", "8", Length.Px(8f)),
        ];
        Variant[] radius =
        [
            new("None", "none", Length.Px(0)),
            new("Xs", "xs", Length.Rems(0.125f)),
            new("Sm", "sm", Length.Rems(0.25f)),
            new("Md", "md", Length.Rems(0.375f)),
            new("Lg", "lg", Length.Rems(0.5f)),
            new("Xl", "xl", Length.Rems(0.75f)),
            new("2xl", "2xl", Length.Rems(1f)),
            new("3xl", "3xl", Length.Rems(1.5f)),
            new("Full", "full", Length.Px(9999)),
        ];

        // Typed method groups keep every call checked at compile time, including in Native AOT.
        Family("M", "m", ["MarginTop", "MarginRight", "MarginBottom", "MarginLeft"], margin,
        [
            S.M0, S.M0p5, S.M1, S.M1p5, S.M2, S.M2p5, S.M3, S.M3p5, S.M4, S.M5, S.M6, S.M7, S.M8, S.M9, S.M10,
            S.M11, S.M12, S.M16, S.M20, S.M24, S.M32, S.M40, S.M48, S.M56, S.M64, S.M72, S.M80, S.M96, S.MPx1,
            S.MAuto
        ]);
        Family("Mt", "mt", ["MarginTop"], margin,
        [
            S.Mt0, S.Mt0p5, S.Mt1, S.Mt1p5, S.Mt2, S.Mt2p5, S.Mt3, S.Mt3p5, S.Mt4, S.Mt5, S.Mt6, S.Mt7, S.Mt8,
            S.Mt9, S.Mt10, S.Mt11, S.Mt12, S.Mt16, S.Mt20, S.Mt24, S.Mt32, S.Mt40, S.Mt48, S.Mt56, S.Mt64, S.Mt72,
            S.Mt80, S.Mt96, S.MtPx1, S.MtAuto
        ]);
        Family("Mb", "mb", ["MarginBottom"], margin,
        [
            S.Mb0, S.Mb0p5, S.Mb1, S.Mb1p5, S.Mb2, S.Mb2p5, S.Mb3, S.Mb3p5, S.Mb4, S.Mb5, S.Mb6, S.Mb7, S.Mb8,
            S.Mb9, S.Mb10, S.Mb11, S.Mb12, S.Mb16, S.Mb20, S.Mb24, S.Mb32, S.Mb40, S.Mb48, S.Mb56, S.Mb64, S.Mb72,
            S.Mb80, S.Mb96, S.MbPx1, S.MbAuto
        ]);
        Family("My", "my", ["MarginTop", "MarginBottom"], margin,
        [
            S.My0, S.My0p5, S.My1, S.My1p5, S.My2, S.My2p5, S.My3, S.My3p5, S.My4, S.My5, S.My6, S.My7, S.My8,
            S.My9, S.My10, S.My11, S.My12, S.My16, S.My20, S.My24, S.My32, S.My40, S.My48, S.My56, S.My64, S.My72,
            S.My80, S.My96, S.MyPx1, S.MyAuto
        ]);
        Family("Mx", "mx", ["MarginLeft", "MarginRight"], margin,
        [
            S.Mx0, S.Mx0p5, S.Mx1, S.Mx1p5, S.Mx2, S.Mx2p5, S.Mx3, S.Mx3p5, S.Mx4, S.Mx5, S.Mx6, S.Mx7, S.Mx8,
            S.Mx9, S.Mx10, S.Mx11, S.Mx12, S.Mx16, S.Mx20, S.Mx24, S.Mx32, S.Mx40, S.Mx48, S.Mx56, S.Mx64, S.Mx72,
            S.Mx80, S.Mx96, S.MxPx1, S.MxAuto
        ]);
        Family("Ml", "ml", ["MarginLeft"], margin,
        [
            S.Ml0, S.Ml0p5, S.Ml1, S.Ml1p5, S.Ml2, S.Ml2p5, S.Ml3, S.Ml3p5, S.Ml4, S.Ml5, S.Ml6, S.Ml7, S.Ml8,
            S.Ml9, S.Ml10, S.Ml11, S.Ml12, S.Ml16, S.Ml20, S.Ml24, S.Ml32, S.Ml40, S.Ml48, S.Ml56, S.Ml64, S.Ml72,
            S.Ml80, S.Ml96, S.MlPx1, S.MlAuto
        ]);
        Family("Mr", "mr", ["MarginRight"], margin,
        [
            S.Mr0, S.Mr0p5, S.Mr1, S.Mr1p5, S.Mr2, S.Mr2p5, S.Mr3, S.Mr3p5, S.Mr4, S.Mr5, S.Mr6, S.Mr7, S.Mr8,
            S.Mr9, S.Mr10, S.Mr11, S.Mr12, S.Mr16, S.Mr20, S.Mr24, S.Mr32, S.Mr40, S.Mr48, S.Mr56, S.Mr64, S.Mr72,
            S.Mr80, S.Mr96, S.MrPx1, S.MrAuto
        ]);
        Family("P", "p", ["PaddingTop", "PaddingRight", "PaddingBottom", "PaddingLeft"], spacing,
        [
            S.P0, S.P0p5, S.P1, S.P1p5, S.P2, S.P2p5, S.P3, S.P3p5, S.P4, S.P5, S.P6, S.P7, S.P8, S.P9, S.P10,
            S.P11, S.P12, S.P16, S.P20, S.P24, S.P32, S.P40, S.P48, S.P56, S.P64, S.P72, S.P80, S.P96, S.PPx1
        ]);
        Family("Pt", "pt", ["PaddingTop"], spacing,
        [
            S.Pt0, S.Pt0p5, S.Pt1, S.Pt1p5, S.Pt2, S.Pt2p5, S.Pt3, S.Pt3p5, S.Pt4, S.Pt5, S.Pt6, S.Pt7, S.Pt8,
            S.Pt9, S.Pt10, S.Pt11, S.Pt12, S.Pt16, S.Pt20, S.Pt24, S.Pt32, S.Pt40, S.Pt48, S.Pt56, S.Pt64, S.Pt72,
            S.Pt80, S.Pt96, S.PtPx1
        ]);
        Family("Pb", "pb", ["PaddingBottom"], spacing,
        [
            S.Pb0, S.Pb0p5, S.Pb1, S.Pb1p5, S.Pb2, S.Pb2p5, S.Pb3, S.Pb3p5, S.Pb4, S.Pb5, S.Pb6, S.Pb7, S.Pb8,
            S.Pb9, S.Pb10, S.Pb11, S.Pb12, S.Pb16, S.Pb20, S.Pb24, S.Pb32, S.Pb40, S.Pb48, S.Pb56, S.Pb64, S.Pb72,
            S.Pb80, S.Pb96, S.PbPx1
        ]);
        Family("Px", "px", ["PaddingLeft", "PaddingRight"], spacing,
        [
            S.Px0, S.Px0p5, S.Px1, S.Px1p5, S.Px2, S.Px2p5, S.Px3, S.Px3p5, S.Px4, S.Px5, S.Px6, S.Px7, S.Px8,
            S.Px9, S.Px10, S.Px11, S.Px12, S.Px16, S.Px20, S.Px24, S.Px32, S.Px40, S.Px48, S.Px56, S.Px64, S.Px72,
            S.Px80, S.Px96, S.PxPx1
        ]);
        Family("Py", "py", ["PaddingTop", "PaddingBottom"], spacing,
        [
            S.Py0, S.Py0p5, S.Py1, S.Py1p5, S.Py2, S.Py2p5, S.Py3, S.Py3p5, S.Py4, S.Py5, S.Py6, S.Py7, S.Py8,
            S.Py9, S.Py10, S.Py11, S.Py12, S.Py16, S.Py20, S.Py24, S.Py32, S.Py40, S.Py48, S.Py56, S.Py64, S.Py72,
            S.Py80, S.Py96, S.PyPx1
        ]);
        Family("Pl", "pl", ["PaddingLeft"], spacing,
        [
            S.Pl0, S.Pl0p5, S.Pl1, S.Pl1p5, S.Pl2, S.Pl2p5, S.Pl3, S.Pl3p5, S.Pl4, S.Pl5, S.Pl6, S.Pl7, S.Pl8,
            S.Pl9, S.Pl10, S.Pl11, S.Pl12, S.Pl16, S.Pl20, S.Pl24, S.Pl32, S.Pl40, S.Pl48, S.Pl56, S.Pl64, S.Pl72,
            S.Pl80, S.Pl96, S.PlPx1
        ]);
        Family("Pr", "pr", ["PaddingRight"], spacing,
        [
            S.Pr0, S.Pr0p5, S.Pr1, S.Pr1p5, S.Pr2, S.Pr2p5, S.Pr3, S.Pr3p5, S.Pr4, S.Pr5, S.Pr6, S.Pr7, S.Pr8,
            S.Pr9, S.Pr10, S.Pr11, S.Pr12, S.Pr16, S.Pr20, S.Pr24, S.Pr32, S.Pr40, S.Pr48, S.Pr56, S.Pr64, S.Pr72,
            S.Pr80, S.Pr96, S.PrPx1
        ]);
        Family("Inset", "inset", ["InsetTop", "InsetRight", "InsetBottom", "InsetLeft"], spacing,
        [
            S.Inset0, S.Inset0p5, S.Inset1, S.Inset1p5, S.Inset2, S.Inset2p5, S.Inset3, S.Inset3p5, S.Inset4,
            S.Inset5, S.Inset6, S.Inset7, S.Inset8, S.Inset9, S.Inset10, S.Inset11, S.Inset12, S.Inset16, S.Inset20,
            S.Inset24, S.Inset32, S.Inset40, S.Inset48, S.Inset56, S.Inset64, S.Inset72, S.Inset80, S.Inset96,
            S.InsetPx1
        ]);
        Family("Top", "top", ["InsetTop"], spacing,
        [
            S.Top0, S.Top0p5, S.Top1, S.Top1p5, S.Top2, S.Top2p5, S.Top3, S.Top3p5, S.Top4, S.Top5, S.Top6, S.Top7,
            S.Top8, S.Top9, S.Top10, S.Top11, S.Top12, S.Top16, S.Top20, S.Top24, S.Top32, S.Top40, S.Top48,
            S.Top56, S.Top64, S.Top72, S.Top80, S.Top96, S.TopPx1
        ]);
        Family("Bottom", "bottom", ["InsetBottom"], spacing,
        [
            S.Bottom0, S.Bottom0p5, S.Bottom1, S.Bottom1p5, S.Bottom2, S.Bottom2p5, S.Bottom3, S.Bottom3p5,
            S.Bottom4, S.Bottom5, S.Bottom6, S.Bottom7, S.Bottom8, S.Bottom9, S.Bottom10, S.Bottom11, S.Bottom12,
            S.Bottom16, S.Bottom20, S.Bottom24, S.Bottom32, S.Bottom40, S.Bottom48, S.Bottom56, S.Bottom64,
            S.Bottom72, S.Bottom80, S.Bottom96, S.BottomPx1
        ]);
        Family("Left", "left", ["InsetLeft"], spacing,
        [
            S.Left0, S.Left0p5, S.Left1, S.Left1p5, S.Left2, S.Left2p5, S.Left3, S.Left3p5, S.Left4, S.Left5,
            S.Left6, S.Left7, S.Left8, S.Left9, S.Left10, S.Left11, S.Left12, S.Left16, S.Left20, S.Left24,
            S.Left32, S.Left40, S.Left48, S.Left56, S.Left64, S.Left72, S.Left80, S.Left96, S.LeftPx1
        ]);
        Family("Right", "right", ["InsetRight"], spacing,
        [
            S.Right0, S.Right0p5, S.Right1, S.Right1p5, S.Right2, S.Right2p5, S.Right3, S.Right3p5, S.Right4,
            S.Right5, S.Right6, S.Right7, S.Right8, S.Right9, S.Right10, S.Right11, S.Right12, S.Right16, S.Right20,
            S.Right24, S.Right32, S.Right40, S.Right48, S.Right56, S.Right64, S.Right72, S.Right80, S.Right96,
            S.RightPx1
        ]);
        Family("W", "w", ["Width"], size,
        [
            S.W0, S.W0p5, S.W1, S.W1p5, S.W2, S.W2p5, S.W3, S.W3p5, S.W4, S.W5, S.W6, S.W7, S.W8, S.W9, S.W10,
            S.W11, S.W12, S.W16, S.W20, S.W24, S.W32, S.W40, S.W48, S.W56, S.W64, S.W72, S.W80, S.W96, S.WPx1,
            S.WFull, S.W1_2, S.W1_3, S.W2_3, S.W1_4, S.W3_4, S.WAuto
        ]);
        Family("H", "h", ["Height"], size,
        [
            S.H0, S.H0p5, S.H1, S.H1p5, S.H2, S.H2p5, S.H3, S.H3p5, S.H4, S.H5, S.H6, S.H7, S.H8, S.H9, S.H10,
            S.H11, S.H12, S.H16, S.H20, S.H24, S.H32, S.H40, S.H48, S.H56, S.H64, S.H72, S.H80, S.H96, S.HPx1,
            S.HFull, S.H1_2, S.H1_3, S.H2_3, S.H1_4, S.H3_4, S.HAuto
        ]);
        Family("Size", "size", ["Width", "Height"], size,
        [
            S.Size0, S.Size0p5, S.Size1, S.Size1p5, S.Size2, S.Size2p5, S.Size3, S.Size3p5, S.Size4, S.Size5,
            S.Size6, S.Size7, S.Size8, S.Size9, S.Size10, S.Size11, S.Size12, S.Size16, S.Size20, S.Size24,
            S.Size32, S.Size40, S.Size48, S.Size56, S.Size64, S.Size72, S.Size80, S.Size96, S.SizePx1, S.SizeFull,
            S.Size1_2, S.Size1_3, S.Size2_3, S.Size1_4, S.Size3_4, S.SizeAuto
        ]);
        Family("MinW", "min_w", ["MinWidth"], limit,
        [
            S.MinW0, S.MinW0p5, S.MinW1, S.MinW1p5, S.MinW2, S.MinW2p5, S.MinW3, S.MinW3p5, S.MinW4, S.MinW5,
            S.MinW6, S.MinW7, S.MinW8, S.MinW9, S.MinW10, S.MinW11, S.MinW12, S.MinW16, S.MinW20, S.MinW24,
            S.MinW32, S.MinW40, S.MinW48, S.MinW56, S.MinW64, S.MinW72, S.MinW80, S.MinW96, S.MinWPx1, S.MinWFull,
            S.MinW1_2, S.MinW1_3, S.MinW2_3, S.MinW1_4, S.MinW3_4
        ]);
        Family("MinH", "min_h", ["MinHeight"], limit,
        [
            S.MinH0, S.MinH0p5, S.MinH1, S.MinH1p5, S.MinH2, S.MinH2p5, S.MinH3, S.MinH3p5, S.MinH4, S.MinH5,
            S.MinH6, S.MinH7, S.MinH8, S.MinH9, S.MinH10, S.MinH11, S.MinH12, S.MinH16, S.MinH20, S.MinH24,
            S.MinH32, S.MinH40, S.MinH48, S.MinH56, S.MinH64, S.MinH72, S.MinH80, S.MinH96, S.MinHPx1, S.MinHFull,
            S.MinH1_2, S.MinH1_3, S.MinH2_3, S.MinH1_4, S.MinH3_4
        ]);
        Family("MaxW", "max_w", ["MaxWidth"], limit,
        [
            S.MaxW0, S.MaxW0p5, S.MaxW1, S.MaxW1p5, S.MaxW2, S.MaxW2p5, S.MaxW3, S.MaxW3p5, S.MaxW4, S.MaxW5,
            S.MaxW6, S.MaxW7, S.MaxW8, S.MaxW9, S.MaxW10, S.MaxW11, S.MaxW12, S.MaxW16, S.MaxW20, S.MaxW24,
            S.MaxW32, S.MaxW40, S.MaxW48, S.MaxW56, S.MaxW64, S.MaxW72, S.MaxW80, S.MaxW96, S.MaxWPx1, S.MaxWFull,
            S.MaxW1_2, S.MaxW1_3, S.MaxW2_3, S.MaxW1_4, S.MaxW3_4
        ]);
        Family("MaxH", "max_h", ["MaxHeight"], limit,
        [
            S.MaxH0, S.MaxH0p5, S.MaxH1, S.MaxH1p5, S.MaxH2, S.MaxH2p5, S.MaxH3, S.MaxH3p5, S.MaxH4, S.MaxH5,
            S.MaxH6, S.MaxH7, S.MaxH8, S.MaxH9, S.MaxH10, S.MaxH11, S.MaxH12, S.MaxH16, S.MaxH20, S.MaxH24,
            S.MaxH32, S.MaxH40, S.MaxH48, S.MaxH56, S.MaxH64, S.MaxH72, S.MaxH80, S.MaxH96, S.MaxHPx1, S.MaxHFull,
            S.MaxH1_2, S.MaxH1_3, S.MaxH2_3, S.MaxH1_4, S.MaxH3_4
        ]);
        Family("Gap", "gap", ["GapX", "GapY"], spacing,
        [
            S.Gap0, S.Gap0p5, S.Gap1, S.Gap1p5, S.Gap2, S.Gap2p5, S.Gap3, S.Gap3p5, S.Gap4, S.Gap5, S.Gap6, S.Gap7,
            S.Gap8, S.Gap9, S.Gap10, S.Gap11, S.Gap12, S.Gap16, S.Gap20, S.Gap24, S.Gap32, S.Gap40, S.Gap48,
            S.Gap56, S.Gap64, S.Gap72, S.Gap80, S.Gap96, S.GapPx1
        ]);
        Family("GapX", "gap_x", ["GapX"], spacing,
        [
            S.GapX0, S.GapX0p5, S.GapX1, S.GapX1p5, S.GapX2, S.GapX2p5, S.GapX3, S.GapX3p5, S.GapX4, S.GapX5,
            S.GapX6, S.GapX7, S.GapX8, S.GapX9, S.GapX10, S.GapX11, S.GapX12, S.GapX16, S.GapX20, S.GapX24,
            S.GapX32, S.GapX40, S.GapX48, S.GapX56, S.GapX64, S.GapX72, S.GapX80, S.GapX96, S.GapXPx1
        ]);
        Family("GapY", "gap_y", ["GapY"], spacing,
        [
            S.GapY0, S.GapY0p5, S.GapY1, S.GapY1p5, S.GapY2, S.GapY2p5, S.GapY3, S.GapY3p5, S.GapY4, S.GapY5,
            S.GapY6, S.GapY7, S.GapY8, S.GapY9, S.GapY10, S.GapY11, S.GapY12, S.GapY16, S.GapY20, S.GapY24,
            S.GapY32, S.GapY40, S.GapY48, S.GapY56, S.GapY64, S.GapY72, S.GapY80, S.GapY96, S.GapYPx1
        ]);
        Family("Border", "border", ["BorderTop", "BorderRight", "BorderBottom", "BorderLeft"], border,
        [
            S.Border0, S.Border1, S.Border2, S.Border4, S.Border8
        ]);
        Family("BorderT", "border_t", ["BorderTop"], border,
        [
            S.BorderT0, S.BorderT1, S.BorderT2, S.BorderT4, S.BorderT8
        ]);
        Family("BorderB", "border_b", ["BorderBottom"], border,
        [
            S.BorderB0, S.BorderB1, S.BorderB2, S.BorderB4, S.BorderB8
        ]);
        Family("BorderR", "border_r", ["BorderRight"], border,
        [
            S.BorderR0, S.BorderR1, S.BorderR2, S.BorderR4, S.BorderR8
        ]);
        Family("BorderL", "border_l", ["BorderLeft"], border,
        [
            S.BorderL0, S.BorderL1, S.BorderL2, S.BorderL4, S.BorderL8
        ]);
        Family("BorderX", "border_x", ["BorderLeft", "BorderRight"], border,
        [
            S.BorderX0, S.BorderX1, S.BorderX2, S.BorderX4, S.BorderX8
        ]);
        Family("BorderY", "border_y", ["BorderTop", "BorderBottom"], border,
        [
            S.BorderY0, S.BorderY1, S.BorderY2, S.BorderY4, S.BorderY8
        ]);
        Family("Rounded", "rounded", ["RadiusTopLeft", "RadiusTopRight", "RadiusBottomRight", "RadiusBottomLeft"], radius,
        [
            S.RoundedNone, S.RoundedXs, S.RoundedSm, S.RoundedMd, S.RoundedLg, S.RoundedXl, S.Rounded2xl,
            S.Rounded3xl, S.RoundedFull
        ]);
        Family("RoundedT", "rounded_t", ["RadiusTopLeft", "RadiusTopRight"], radius,
        [
            S.RoundedTNone, S.RoundedTXs, S.RoundedTSm, S.RoundedTMd, S.RoundedTLg, S.RoundedTXl, S.RoundedT2xl,
            S.RoundedT3xl, S.RoundedTFull
        ]);
        Family("RoundedB", "rounded_b", ["RadiusBottomLeft", "RadiusBottomRight"], radius,
        [
            S.RoundedBNone, S.RoundedBXs, S.RoundedBSm, S.RoundedBMd, S.RoundedBLg, S.RoundedBXl, S.RoundedB2xl,
            S.RoundedB3xl, S.RoundedBFull
        ]);
        Family("RoundedR", "rounded_r", ["RadiusTopRight", "RadiusBottomRight"], radius,
        [
            S.RoundedRNone, S.RoundedRXs, S.RoundedRSm, S.RoundedRMd, S.RoundedRLg, S.RoundedRXl, S.RoundedR2xl,
            S.RoundedR3xl, S.RoundedRFull
        ]);
        Family("RoundedL", "rounded_l", ["RadiusTopLeft", "RadiusBottomLeft"], radius,
        [
            S.RoundedLNone, S.RoundedLXs, S.RoundedLSm, S.RoundedLMd, S.RoundedLLg, S.RoundedLXl, S.RoundedL2xl,
            S.RoundedL3xl, S.RoundedLFull
        ]);
        Family("RoundedTl", "rounded_tl", ["RadiusTopLeft"], radius,
        [
            S.RoundedTlNone, S.RoundedTlXs, S.RoundedTlSm, S.RoundedTlMd, S.RoundedTlLg, S.RoundedTlXl,
            S.RoundedTl2xl, S.RoundedTl3xl, S.RoundedTlFull
        ]);
        Family("RoundedTr", "rounded_tr", ["RadiusTopRight"], radius,
        [
            S.RoundedTrNone, S.RoundedTrXs, S.RoundedTrSm, S.RoundedTrMd, S.RoundedTrLg, S.RoundedTrXl,
            S.RoundedTr2xl, S.RoundedTr3xl, S.RoundedTrFull
        ]);
        Family("RoundedBl", "rounded_bl", ["RadiusBottomLeft"], radius,
        [
            S.RoundedBlNone, S.RoundedBlXs, S.RoundedBlSm, S.RoundedBlMd, S.RoundedBlLg, S.RoundedBlXl,
            S.RoundedBl2xl, S.RoundedBl3xl, S.RoundedBlFull
        ]);
        Family("RoundedBr", "rounded_br", ["RadiusBottomRight"], radius,
        [
            S.RoundedBrNone, S.RoundedBrXs, S.RoundedBrSm, S.RoundedBrMd, S.RoundedBrLg, S.RoundedBrXl,
            S.RoundedBr2xl, S.RoundedBr3xl, S.RoundedBrFull
        ]);
        return rows.ToArray();
    }
}
