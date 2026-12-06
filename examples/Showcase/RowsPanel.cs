using Gpx;
using Gpx.Examples;

namespace ShowcaseExample;

/// <summary>A focusable, keyboard-driven 10,000-row uniform_list. Clicking or arrowing selects a row in the shared state.</summary>
public sealed class RowsPanel : IRender<RowsPanel>
{
    public const float RowHeight = 26;
    readonly Entity<ShowcaseState> _state;
    public FocusHandle Focus { get; }
    public UniformListScrollHandle Scroll { get; } = new();
    public long RenderedRevision { get; private set; }

    public RowsPanel(Entity<ShowcaseState> state, Context<RowsPanel> cx)
    {
        _state = state;
        Focus = cx.FocusHandle().TabStop(true);
        cx.Observe(state, (_, _, cx) => cx.Notify()).Detach();
    }

    void Select(int row, App cx)
    {
        _state.Update(cx, (s, c) => s.Select(row, c));
        Scroll.ScrollToItem(Math.Clamp(row, 0, ShowcaseState.RowCount - 1), ScrollStrategy.Nearest);
    }

    int PageRows => Math.Max(1, Scroll.VisibleRange.Count - 2);

    public IIntoElement Render(Window window, Context<RowsPanel> cx)
    {
        var s = _state.Read(cx);
        var p = Palette.For(s);
        RenderedRevision = s.Revision;
        bool focused = Focus.IsFocused(window);
        int sel = s.SelectedRow;
        // Handlers read the selection when they run, not when the frame was rendered: several keystrokes can arrive
        // before the next render.
        int Sel(App app) => _state.Read(app).SelectedRow;

        return Ui.Div()
            .Id("rows-panel")
            .KeyContext("Rows")
            .TrackFocus(Focus)
            .Role(AccessibilityRole.List).AriaLabel("Rows")       // accessibility: a list; the selected row is its active descendant
            .OnAction(cx.Listener<SelectNext>((v, _, _, cx) => v.Select(Sel(cx) + 1, cx)))
            .OnAction(cx.Listener<SelectPrev>((v, _, _, cx) => v.Select(Sel(cx) - 1, cx)))
            .OnAction(cx.Listener<SelectFirst>((v, _, _, cx) => v.Select(0, cx)))
            .OnAction(cx.Listener<SelectLast>((v, _, _, cx) => v.Select(ShowcaseState.RowCount - 1, cx)))
            .OnAction(cx.Listener<PageDown>((v, _, _, cx) => v.Select(Sel(cx) + v.PageRows, cx)))
            .OnAction(cx.Listener<PageUp>((v, _, _, cx) => v.Select(Sel(cx) - v.PageRows, cx)))
            .Flex().FlexCol().HFull()
            .Bg(p.Panel).TextColor(p.Text).TextSm()
            .Border(focused ? 2 : 1).BorderColor(focused ? p.Accent : p.PanelBorder).RoundedMd()
            .Child(Ui.Div().Px3().Py2().Bg(p.Header).Flex().JustifyBetween()
                .Child($"{ShowcaseState.RowCount:N0} rows (uniform_list)")
                .Child(Ui.Div().TextColor(p.Muted).Child($"selected #{sel} · visible {Scroll.VisibleRange}")))
            .Child(Probe.Wrap("list", Ui.UniformList("rows", ShowcaseState.RowCount, (range, _, _) => Rows(range, s, p, cx))
                .TrackScroll(Scroll)
                .Flex1().WFull()));
    }

    IEnumerable<IIntoElement> Rows(ItemRange range, ShowcaseState s, Palette p, Context<RowsPanel> cx)
    {
        foreach (var ix in range)
        {
            int row = ix;
            bool selected = ix == s.SelectedRow;
            var bg = selected ? p.RowSelected : s.Zebra && ix % 2 == 1 ? p.RowOdd : p.RowEven;
            yield return Probe.Wrap($"row-{ix}", Ui.Div()
                .Id(("row", ix))
                .Role(AccessibilityRole.ListItem).AriaLabel($"Item {ix}").AriaPositionInSet(ix + 1, ShowcaseState.RowCount)
                .AriaSelected(selected).AriaActiveDescendant(selected)
                .WFull().H(Length.Px(RowHeight)).Px3().Flex().ItemsCenter().Gap3()
                .Bg(bg)
                .Hover(st => st.Bg(selected ? p.RowSelected : p.RowHover))
                .Active(st => st.Bg(p.RowActive))
                .CursorPointer()
                .OnClick(cx.Listener<ClickEvent>((v, _, _, cx) => v.Select(row, cx)))
                .Child(Ui.Div().W(Length.Px(52)).TextColor(p.Muted).Child(ix.ToString("N0")))
                .Child(Ui.Div().Flex1().TruncateText().Child(selected && s.Note.Length > 0 ? $"Item {ix} — {s.Note}" : $"Item {ix}"))
                .Child(Ui.Div().W(Length.Px(40)).H(Length.Px(6)).RoundedFull().Bg(p.PanelBorder)
                    .Child(Ui.Div().H(Length.Px(6)).W(Length.Fraction((ix * 37 % 100) / 100f)).RoundedFull().Bg(p.Accent))));
        }
    }
}
