// Style gallery: every panel is plain fluent styling (upstream-mirroring names) plus the labelled .NET conveniences from
// Gpx.Styling (Theme tokens, ThemeStyles presets via .Apply, StateStyles.Disabled). Probe.Wrap only records bounds for the
// self-test; it draws nothing.
using Gpx;
using Gpx.Examples;
using Gpx.Styling;

namespace StyleGalleryExample;

/// <summary>Switch between the light and dark theme (cmd-t).</summary>
public sealed record ToggleThemeAction : IAction;
/// <summary>Flip the layout playground between row and column (cmd-d).</summary>
public sealed record ToggleDirection : IAction;
/// <summary>Cycle the playground's justify_content value (cmd-j).</summary>
public sealed record NextJustify : IAction;

/// <summary>The gallery view. State: playground direction and justify mode; the theme lives in the App global (cx.Theme()).</summary>
public sealed class Gallery : IRender<Gallery>
{
    static readonly string[] JustifyNames = ["start", "center", "end", "between", "around", "evenly"];
    readonly FocusHandle _focus;

    public Gallery(Window window, Context<Gallery> cx)
    {
        _focus = cx.FocusHandle();
        window.Focus(_focus); // the "Gallery" key context is active while focus is inside the view
    }

    /// <summary>True when the playground lays its boxes out in a column.</summary>
    public bool Column { get; private set; }
    /// <summary>Index into the justify modes (start, center, end, between, around, evenly).</summary>
    public int Justify { get; private set; }

    void Flip(Context<Gallery> cx) { Column = !Column; cx.Notify(); }
    void Cycle(Context<Gallery> cx) { Justify = (Justify + 1) % JustifyNames.Length; cx.Notify(); }

    public IIntoElement Render(Window window, Context<Gallery> cx)
    {
        var th = cx.Theme();
        return Ui.Div()
            .Id("gallery").KeyContext("Gallery").TrackFocus(_focus)
            .OnAction(cx.Listener<ToggleThemeAction>((_, _, _, cx) => cx.ToggleTheme()))
            .OnAction(cx.Listener<ToggleDirection>((self, _, _, cx) => self.Flip(cx)))
            .OnAction(cx.Listener<NextJustify>((self, _, _, cx) => self.Cycle(cx)))
            .Flex().FlexCol().SizeFull()
            .Apply(th.AppRoot())
            .Child(Header(th, cx))
            .Child(Ui.Div().Id("body").Flex().FlexWrap().ContentStart().ItemsStart().Gap4().P4().Flex1().OverflowYScroll()
                .Child(Panel(th, "layout-card", "Layout playground", LayoutDemo(th, cx)))
                .Child(Panel(th, "state-card", "State styles", StateDemo(th)))
                .Child(Panel(th, "paint-card", "Borders, radii, shadows, gradients", PaintDemo(th)))
                .Child(Panel(th, "type-card", "Typography", TypographyDemo(th)))
                .Child(Panel(th, "grid-card", "Grid tracks", GridDemo(th))));
    }

    // Track lists: "Auto, *" sizes the label column to its widest label and gives the fields the rest; "120, *" is a fixed
    // sidebar beside flexible content. CSS lists ("120px 1fr", "minmax(80px, 1fr)") work too, as do GridTrack values:
    // .GridCols(GridTrack.Px(120), GridTrack.Fr()).
    static Div GridDemo(Theme th)
    {
        Div Label(string text) => Ui.Div().Flex().ItemsCenter().Child(text);
        Div Field(string text) => Ui.Div().H(28).Px2().Flex().ItemsCenter().Rounded(th.Radii.Sm).Border1().BorderColor(th.Colors.Border)
            .Bg(th.Colors.Background).Apply(th.Muted()).Child(text);
        return Ui.Div().Flex().FlexCol().Gap3()
            .Child(Ui.Div().Grid().GridCols("Auto, *").GapX3().GapY2()
                .Child(Label("Name")).Child(Field("Ada Lovelace"))
                .Child(Label("Email address")).Child(Field("ada@example.com")))
            .Child(Ui.Div().Grid().GridCols("120, *").Gap2().H(64)
                .Child(Ui.Div().P2().Rounded(th.Radii.Sm).Bg(th.Colors.SurfaceRaised).TextXs().Child("120 px sidebar"))
                .Child(Ui.Div().P2().Rounded(th.Radii.Sm).Border1().BorderColor(th.Colors.Border).TextXs().Child("* takes the rest")));
    }

    static Div Header(Theme th, Context<Gallery> cx) =>
        Ui.Div().Flex().ItemsCenter().JustifyBetween().Px4().Py3().BorderB1().BorderColor(th.Colors.Border).Bg(th.Colors.Surface)
            .Child(Ui.Div().Flex().FlexCol().Gap1()
                .Child(Ui.Div().Apply(th.Heading()).Child("Gpx Style Gallery"))
                .Child(Ui.Div().Apply(th.Muted()).Child("GPUI-style fluent styling in C#. Themes and presets are .NET conveniences (Gpx.Styling).")))
            .Child(Probe.Wrap("theme-button", Ui.Div().Id("theme-button")
                .Apply(th.ButtonPrimary()).Hover(th.ButtonPrimaryHover()).Active(th.ButtonPrimaryActive())
                .OnClick(cx.Listener<ClickEvent>((_, _, _, cx) => cx.ToggleTheme()))
                .Child((th.Appearance == ThemeAppearance.Light ? "Dark theme" : "Light theme") + Keys(cx, new ToggleThemeAction()))));

    /// <summary>"  " + the action's shortcut as the keymap binds it on this OS ("  ⌘T" on macOS, "  Ctrl+T" on Windows), or "".</summary>
    static string Keys(App cx, IAction action) => Gpx.ComponentKit.KeyDisplay.ForAction(cx, action) is { } k ? "  " + k : "";

    static Probe Panel(Theme th, string id, string title, IIntoElement body) =>
        Probe.Wrap(id, Ui.Div().Apply(th.Card()).W(392).Flex().FlexCol().Gap3()
            .Child(Ui.Div().FontWeight(th.Typography.Strong).Child(title))
            .Child(body));

    static Div SecondaryButton(Theme th, string id, string label, Action<ClickEvent, Window, App> onClick) =>
        Ui.Div().Id(id).Px3().Py1().Rounded(th.Radii.Sm).Border1().BorderColor(th.Colors.Border).Bg(th.Colors.SurfaceRaised)
            .Apply(th.Muted()).CursorPointer()
            .Hover(s => s.BorderColor(th.Colors.BorderStrong).TextColor(th.Colors.Text))
            .Active(s => s.Bg(th.Colors.Border))
            .OnClick(onClick)
            .Child(label);

    Div LayoutDemo(Theme th, Context<Gallery> cx)
    {
        var area = Ui.Div().Flex().Gap2().P2().H(180).Bg(th.Colors.SurfaceRaised).Border1().BorderColor(th.Colors.Border).Rounded(th.Radii.Sm);
        area = Column ? area.FlexCol() : area.FlexRow();
        area = Justify switch
        {
            0 => area.JustifyStart(), 1 => area.JustifyCenter(), 2 => area.JustifyEnd(),
            3 => area.JustifyBetween(), 4 => area.JustifyAround(), _ => area.JustifyEvenly(),
        };
        Rgba[] colors = [th.Colors.Accent, th.Colors.Success, th.Colors.Warning, th.Colors.Danger];
        for (int i = 0; i < colors.Length; i++)
            area = area.Child(Probe.Wrap($"box-{i}", Ui.Div().W(28).H(28).Rounded(th.Radii.Sm).Bg(colors[i])));

        var chips = Ui.Div().Flex().FlexWrap().GapX2().GapY1();
        foreach (var w in new[] { "flex", "wrap", "gap_x_2", "gap_y_1", "rounded_full", "px_2", "text_xs" })
            chips = chips.Child(Ui.Div().Px2().RoundedFull().Bg(th.Colors.Background).Border1().BorderColor(th.Colors.Border).TextXs().Child(w));

        return Ui.Div().Flex().FlexCol().Gap3()
            .Child(Ui.Div().Flex().Gap2()
                .Child(Probe.Wrap("direction-button", SecondaryButton(th, "direction", $"Direction: {(Column ? "col" : "row")}{Keys(cx, new ToggleDirection())}", cx.Listener<ClickEvent>((self, _, _, cx) => self.Flip(cx)))))
                .Child(Probe.Wrap("justify-button", SecondaryButton(th, "justify", $"Justify: {JustifyNames[Justify]}{Keys(cx, new NextJustify())}", cx.Listener<ClickEvent>((self, _, _, cx) => self.Cycle(cx))))))
            .Child(area)
            .Child(Ui.Div().Flex().Gap2()
                .Child(Ui.Div().W1_3().H(8).RoundedFull().Bg(th.Colors.Accent))
                .Child(Ui.Div().Flex1().H(8).RoundedFull().Bg(th.Colors.BorderStrong)))
            .Child(chips)
            .Child(Ui.Div().Flex().ItemsCenter()
                .Child(Avatar(th, th.Colors.Accent, 0)).Child(Avatar(th, th.Colors.Success, 1)).Child(Avatar(th, th.Colors.Warning, 2))
                .Child(Ui.Div().Ml2().Apply(th.Muted()).Child("negative margins (ml_neg_2) overlap")));
    }

    static Div Avatar(Theme th, Rgba color, int i)
    {
        var a = Ui.Div().W(28).H(28).RoundedFull().Bg(color).Border2().BorderColor(th.Colors.Surface);
        return i == 0 ? a : a.Ml(-Length.Rems(0.5f));
    }

    static Div TypographyDemo(Theme th) =>
        Ui.Div().Flex().FlexCol().Gap2()
            .Child(Ui.Div().Flex().ItemsEnd().Gap3()
                .Child(Ui.Div().TextXs().Child("xs")).Child(Ui.Div().TextSm().Child("sm")).Child(Ui.Div().TextBase().Child("base"))
                .Child(Ui.Div().TextLg().Child("lg")).Child(Ui.Div().TextXl().Child("xl")).Child(Ui.Div().Text2xl().Child("2xl")))
            .Child(Ui.Div().Flex().Gap3()
                .Child(Ui.Div().FontWeight(FontWeight.Light).Child("Light"))
                .Child(Ui.Div().FontWeight(FontWeight.Normal).Child("Normal"))
                .Child(Ui.Div().FontWeight(FontWeight.Semibold).Child("Semibold"))
                .Child(Ui.Div().FontWeight(FontWeight.Bold).Child("Bold"))
                .Child(Ui.Div().Italic().Child("Italic")))
            .Child(Ui.Div().Flex().Gap3()
                .Child(Ui.Div().Underline().Child("underline"))
                .Child(Ui.Div().Underline().TextDecorationWavy().TextDecorationColor(th.Colors.Danger).TextDecoration2().Child("wavy"))
                .Child(Ui.Div().LineThrough().Child("line-through"))
                .Child(Ui.Div().Apply(th.Mono()).Child("mono()")))
            .Child(Ui.Div().W(300).Truncate().Apply(th.Muted())
                .Child("truncate(): a single line that is far too long for its box ends in an ellipsis"))
            .Child(Ui.Div().W(300).LineClamp(2).Apply(th.Muted())
                .Child("line_clamp(2): this paragraph wraps onto several lines, but only the first two are shown; the rest is clipped."))
            .Child(Ui.Div().TextColor(th.Colors.Accent).Child(Ui.Div().Child(Ui.Div().Child("Nested text inherits the accent color from an ancestor"))))
            .Child(Ui.Div().Flex().Gap2()
                .Child(Ui.Div().Flex1().TextCenter().Border1().BorderColor(th.Colors.Border).Child("text_center"))
                .Child(Ui.Div().Flex1().TextRight().Border1().BorderColor(th.Colors.Border).Px1().Child("text_right")));

    static Div PaintDemo(Theme th)
    {
        Div Tile(Func<Div, Div> style, string label) =>
            Ui.Div().Flex().FlexCol().ItemsCenter().Gap1()
                .Child(style(Ui.Div().W(50).H(36)))
                .Child(Ui.Div().TextXs().TextColor(th.Colors.TextMuted).Child(label));

        return Ui.Div().Flex().FlexCol().Gap3()
            .Child(Ui.Div().Flex().Gap2()
                .Child(Tile(d => d.Bg(th.Colors.Accent), "none"))
                .Child(Tile(d => d.Bg(th.Colors.Accent).RoundedSm(), "sm"))
                .Child(Tile(d => d.Bg(th.Colors.Accent).RoundedMd(), "md"))
                .Child(Tile(d => d.Bg(th.Colors.Accent).RoundedXl(), "xl"))
                .Child(Tile(d => d.Bg(th.Colors.Accent).RoundedTl2xl().RoundedBr2xl(), "tl+br"))
                .Child(Tile(d => d.Bg(th.Colors.Accent).RoundedFull(), "full")))
            .Child(Ui.Div().Flex().Gap2()
                .Child(Tile(d => d.Border1().BorderColor(th.Colors.BorderStrong), "border"))
                .Child(Tile(d => d.Border2().BorderDashed().BorderColor(th.Colors.Accent), "dashed"))
                .Child(Tile(d => d.BorderT4().BorderColor(th.Colors.Danger).Bg(th.Colors.SurfaceRaised), "border_t_4"))
                .Child(Tile(d => d.BorderL4().BorderR1().BorderColor(th.Colors.Success).RoundedMd(), "l4 + r1"))
                .Child(Tile(d => d.Bg(th.Colors.Accent).Opacity(0.5f), "opacity"))
                .Child(Tile(d => d.RoundedMd().OverflowHidden().Bg(th.Colors.Warning)
                    .Child(Ui.Div().W(80).H(18).Bg(th.Colors.Danger)), "clip")))
            .Child(Ui.Div().Flex().Gap4().Py2()
                .Child(Tile(d => d.Bg(th.Colors.SurfaceRaised).RoundedMd().ShadowXs(), "xs"))
                .Child(Tile(d => d.Bg(th.Colors.SurfaceRaised).RoundedMd().ShadowSm(), "sm"))
                .Child(Tile(d => d.Bg(th.Colors.SurfaceRaised).RoundedMd().ShadowMd(), "md"))
                .Child(Tile(d => d.Bg(th.Colors.SurfaceRaised).RoundedMd().ShadowLg(), "lg"))
                .Child(Tile(d => d.Bg(th.Colors.SurfaceRaised).RoundedMd().ShadowXl(), "xl")))
            .Child(Ui.Div().Flex().Gap3()
                .Child(Probe.Wrap("gradient-90", Ui.Div().Flex1().H(28).RoundedMd()
                    .Bg(Backgrounds.LinearGradient(90, Backgrounds.LinearColorStop(th.Colors.Accent, 0), Backgrounds.LinearColorStop(th.Colors.Success, 1)))))
                .Child(Ui.Div().Flex1().H(28).RoundedMd()
                    .Bg(Backgrounds.LinearGradient(180, Backgrounds.LinearColorStop(th.Colors.Warning, 0.2f), Backgrounds.LinearColorStop(th.Colors.Danger, 0.8f)))));
    }

    static Div StateDemo(Theme th) =>
        Ui.Div().Flex().FlexCol().Gap3()
            .Child(Ui.Div().Flex().Gap3().ItemsCenter()
                .Child(Probe.Wrap("primary", Ui.Div().Id("primary").FlexNone().WhitespaceNowrap()
                    .Apply(th.ButtonPrimary()).Hover(th.ButtonPrimaryHover()).Active(th.ButtonPrimaryActive())
                    .Child("Hover / press")))
                .Child(Probe.Wrap("disabled", Ui.Div().Id("disabled").FlexNone().WhitespaceNowrap()
                    .Apply(th.ButtonPrimary()).Hover(th.ButtonPrimaryHover()).Active(th.ButtonPrimaryActive())
                    .Disabled(true)
                    .Child("Disabled")))
                .Child(Probe.Wrap("focusable", Ui.Div().Id("focusable").TabIndex(0).FlexNone().WhitespaceNowrap()
                    .Px3().Py1().Rounded(th.Radii.Sm).Border2().BorderColor(th.Colors.Border).Bg(th.Colors.Surface)
                    .FocusVisible(th.FocusRing())
                    .Child("Tab to focus"))))
            .Child(Probe.Wrap("group-card", Ui.Div().Id("group-card").Group("card")
                .Flex().ItemsCenter().Gap3().P3().Rounded(th.Radii.Md).Border1().BorderColor(th.Colors.Border).Bg(th.Colors.Surface)
                .Hover(th.CardHover())
                .Child(Probe.Wrap("group-icon", Ui.Div().Id("group-icon").W(24).H(24).RoundedFull().Bg(th.Colors.BorderStrong)
                    .GroupHover("card", s => s.Bg(th.Colors.Accent))))
                .Child(Ui.Div().Flex().FlexCol()
                    .Child("group_hover")
                    .Child(Ui.Div().Apply(th.Muted()).Child("Hover anywhere on this row: the dot follows the group")))))
            .Child(Ui.Div().Apply(th.Muted())
                .Child("Precedence (GPUI div.rs): base < in_focus < focus < focus_visible < group_hover < hover < group_active < active. Disabled is a .NET convenience."));
}
