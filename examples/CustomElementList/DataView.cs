using Gpx;
using Gpx.Examples;

namespace CustomElementListExample;

public sealed record SelectNext : IAction;
public sealed record SelectPrev : IAction;
public sealed record SelectFirst : IAction;
public sealed record SelectLast : IAction;

/// <summary>A 10,000-row virtualized list (uniform_list) whose selected row is charted by the custom Sparkline element.</summary>
public sealed class DataView : IRender<DataView>
{
    public const int RowCount = 10_000;
    public const int Samples = 48;
    public const float RowHeight = 28;

    readonly FocusHandle _focus;
    public UniformListScrollHandle Scroll { get; } = new();
    public int Selected { get; private set; }
    public int? HoveredSample { get; private set; }

    public DataView(Window window, Context<DataView> cx)
    {
        _focus = cx.FocusHandle();
        window.Focus(_focus);
    }

    /// <summary>Deterministic pseudo-random series for a row (same input → same chart).</summary>
    public static float[] Series(int row)
    {
        var v = new float[Samples];
        uint s = (uint)row * 2654435761u + 12345u;
        float acc = 0.5f;
        for (int i = 0; i < Samples; i++)
        {
            s ^= s << 13; s ^= s >> 17; s ^= s << 5;
            acc = Math.Clamp(acc + ((s % 1000) / 1000f - 0.5f) * 0.35f, 0.05f, 1f);
            v[i] = acc;
        }
        return v;
    }

    public static string RowName(int row) => $"Series {row:00000} · {(row % 7 == 0 ? "weekly" : row % 3 == 0 ? "daily" : "hourly")}";

    public void Select(int row, Context<DataView> cx)
    {
        Selected = Math.Clamp(row, 0, RowCount - 1);
        HoveredSample = null;
        Scroll.ScrollToItem(Selected, ScrollStrategy.Nearest);
        cx.Notify();
    }

    public IIntoElement Render(Window window, Context<DataView> cx)
    {
        var values = Series(Selected);
        var entity = cx.Entity;
        return Ui.Div()
            .Id("root")
            .KeyContext("DataView")
            .TrackFocus(_focus)
            .OnAction(cx.Listener<SelectNext>((v, _, _, cx) => v.Select(v.Selected + 1, cx)))
            .OnAction(cx.Listener<SelectPrev>((v, _, _, cx) => v.Select(v.Selected - 1, cx)))
            .OnAction(cx.Listener<SelectFirst>((v, _, _, cx) => v.Select(0, cx)))
            .OnAction(cx.Listener<SelectLast>((v, _, _, cx) => v.Select(RowCount - 1, cx)))
            .SizeFull().Flex().FlexCol().Gap3().P4()
            .Bg(Colors.Rgb(0x1e1e2e)).TextColor(Colors.Rgb(0xcdd6f4)).TextSm()
            .Child(Ui.Div().TextLg().Child($"{RowName(Selected)}"))
            .Child(Probe.Wrap("sparkline", new Sparkline(values, HoveredSample, (ix, _, app) =>
                entity.Update(app, (v, cx) => { v.HoveredSample = ix; cx.Notify(); }))))
            .Child(Ui.Div().TextColor(Colors.Rgb(0x6c7086)).Child("↑/↓ select · home/end · click a row · scroll the list"))
            .Child(Probe.Wrap("list", Ui.UniformList("rows", RowCount, (range, _, _) => RenderRows(range, cx))
                .TrackScroll(Scroll)
                .Flex1().WFull()
                .Rounded(Length.Px(8)).Bg(Colors.Rgb(0x181825))));
    }

    IEnumerable<IIntoElement> RenderRows(ItemRange range, Context<DataView> cx)
    {
        foreach (var ix in range)
        {
            var values = Series(ix);
            float last = values[^1];
            bool selected = ix == Selected;
            int row = ix;
            yield return Probe.Wrap($"row-{ix}", Ui.Div()
                .Id(("row", ix))
                .WFull().H(Length.Px(RowHeight)).Px3().Flex().ItemsCenter().Gap3()
                .When(selected, d => d.Bg(Colors.Rgb(0x313244)))
                .Hover(s => s.Bg(Colors.Rgb(0x26263a)))
                .CursorPointer()
                .OnClick(cx.Listener<ClickEvent>((v, _, _, cx) => v.Select(row, cx)))
                .Child(Ui.Div().W(Length.Px(56)).TextColor(Colors.Rgb(0x6c7086)).Child(ix.ToString()))
                .Child(Ui.Div().Flex1().Child(RowName(ix)))
                .Child(Ui.Div().W(Length.Px(120)).H(Length.Px(6)).Rounded(Length.Px(3)).Bg(Colors.Rgb(0x313244))
                    .Child(Ui.Div().H(Length.Px(6)).W(Length.Fraction(last)).Rounded(Length.Px(3)).Bg(Sparkline.BarColor))));
        }
    }
}
