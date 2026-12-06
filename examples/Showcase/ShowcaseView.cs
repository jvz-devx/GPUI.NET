using Gpx;
using Gpx.Examples;

namespace ShowcaseExample;

/// <summary>Root view: owns the three panels (child entities) and handles the window-wide shortcuts.</summary>
public sealed class ShowcaseView : IRender<ShowcaseView>
{
    public Entity<ShowcaseState> State { get; }
    public Entity<ControlsPanel> Controls { get; }
    public Entity<RowsPanel> Rows { get; }
    public Entity<InspectorPanel> Inspector { get; }
    string _rendererLabel;

    public void SetRendererLabel(string label, Context<ShowcaseView> cx) { _rendererLabel = label; cx.Notify(); }

    public ShowcaseView(Entity<ShowcaseState> state, Func<string[]> rendererLines, string rendererLabel, Window window, Context<ShowcaseView> cx)
    {
        State = state;
        _rendererLabel = rendererLabel;
        Controls = cx.New<ControlsPanel>(c => new ControlsPanel(state, c));
        Rows = cx.New<RowsPanel>(c => new RowsPanel(state, c));
        Inspector = cx.New<InspectorPanel>(c => new InspectorPanel(state, rendererLines, c));
        cx.Observe(state, (_, _, cx) => cx.Notify()).Detach();
        window.Focus(Rows.Read(cx).Focus);
    }

    void UpdateState(App cx, Action<ShowcaseState, Context<ShowcaseState>> f) => State.Update(cx, f);

    public IIntoElement Render(Window window, Context<ShowcaseView> cx)
    {
        var s = State.Read(cx);
        var p = Palette.For(s);
        return Probe.Wrap("root", Ui.Div()
            .Id("showcase")
            .KeyContext("Showcase")
            .OnAction(cx.Listener<Increment>((v, _, _, cx) => v.UpdateState(cx, (st, c) => st.AddClicks(+1, c))))
            .OnAction(cx.Listener<Decrement>((v, _, _, cx) => v.UpdateState(cx, (st, c) => st.AddClicks(-1, c))))
            .OnAction(cx.Listener<ResetClicks>((v, _, _, cx) => v.UpdateState(cx, (st, c) => st.ResetClicks(c))))
            .OnAction(cx.Listener<ToggleDark>((v, _, _, cx) => v.UpdateState(cx, (st, c) => st.SetDark(!st.Dark, c))))
            .OnAction(cx.Listener<ToggleZebra>((v, _, _, cx) => v.UpdateState(cx, (st, c) => st.SetZebra(!st.Zebra, c))))
            .OnAction(cx.Listener<FocusNote>((v, _, w, cx) => w.Focus(v.Controls.Read(cx).Note.Read(cx).FocusHandle)))
            .OnAction(cx.Listener<FocusList>((v, _, w, cx) => w.Focus(v.Rows.Read(cx).Focus)))
            .SizeFull().Flex().FlexCol()
            .Bg(p.Background).TextColor(p.Text)
            .Child(Ui.Div().Flex().ItemsCenter().JustifyBetween().Px4().Py2().Bg(p.Header).BorderB(1).BorderColor(p.PanelBorder)
                .Child(Ui.Div().TextLg().FontBold().Child("Gpx Showcase"))
                .Child(Ui.Div().TextSm().TextColor(p.Muted).Child($"renderer: {_rendererLabel} · {s.Clicks} clicks · {(s.Dark ? "dark" : "light")}")))
            .Child(Ui.Div().Flex1().Flex().Gap3().P3().MinH(Length.Px(0))
                .Child(Ui.Div().W(Length.Px(290)).FlexShrink0().RoundedMd().Border(1).BorderColor(p.PanelBorder).OverflowHidden().Child(Controls))
                .Child(Ui.Div().Flex1().MinW(Length.Px(0)).Child(Rows))
                .Child(Ui.Div().W(Length.Px(340)).FlexShrink0().RoundedMd().Border(1).BorderColor(p.PanelBorder).OverflowHidden().Child(Inspector)))
            .Child(Ui.Div().Px4().Py1().TextXs().TextColor(p.Muted).Bg(p.Header).BorderT(1).BorderColor(p.PanelBorder)
                .Child($"{window.ViewportSize.Width:0}×{window.ViewportSize.Height:0} pt @{window.ScaleFactor}x · tab/shift-tab move focus · {Gpx.Examples.KeyHints.For(cx, new ToggleDark())} theme")));
    }
}
