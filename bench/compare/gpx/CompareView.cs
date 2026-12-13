using Compare;
using Gpx;
using Gpx.ComponentKit;
using Gpx.Components;
using Gpx.Styling;

namespace CompareGpx;

/// <summary>The comparison app on Gpx (bench/compare/SPEC.md): Kit.TextField filter, Kit.DataGrid with 7 text columns, an
/// indeterminate Kit.ProgressBar (CMP_GPX_BAR=anim: a bar animated with WithAnimation instead, as before 2026-12-13), and a
/// Kit.Switch that stops it. The grid is its own view
/// (<see cref="GridPane"/>). By default it renders as a plain child view, so every animation frame renders it again, as
/// examples/Workbench's grid does. CMP_GPX_CACHED=1 renders it through ToAnyView().Cached(...), which AnyView.Cached's docs
/// recommend for "expensive views that change rarely, such as panes next to a frequently updating one".</summary>
public sealed class CompareView : IRender<CompareView>
{
    public static readonly bool CachedGrid = Environment.GetEnvironmentVariable("CMP_GPX_CACHED") == "1";
    public static readonly bool AnimatedBar = Environment.GetEnvironmentVariable("CMP_GPX_BAR") == "anim";
    readonly Entity<TextInput> _filterInput;
    readonly Entity<GridPane> _pane;
    string _filter = "";
    bool _animate = Bench.AnimateAtStart;

    public Entity<TextInput> FilterInput => _filterInput;
    public Entity<GridPane> Pane => _pane;
    public string Filter => _filter;

    public CompareView(Window window, Context<CompareView> cx)
    {
        _pane = cx.New<GridPane>(_ => new GridPane());
        _filterInput = TextInput.New(cx, "", "Filter customers");
        cx.Subscribe<TextInput, TextInputChanged>(_filterInput, (self, _, e, cx) => self.ApplyFilter(e.Text, cx)).Detach();
        cx.Observe(_pane, (_, _, cx) => cx.Notify()).Detach();
    }

    void ApplyFilter(string text, Context<CompareView> cx)
    {
        text = text.Trim();
        if (text == _filter) return;
        _filter = text;
        _pane.Update(cx, (p, c) => p.SetFilter(text, c));
    }

    public IIntoElement Render(Window window, Context<CompareView> cx)
    {
        var t = cx.KitTheme();
        var c = t.Colors;
        var pane = _pane.Read(cx);
        var rows = pane.Rows;
        int selected = pane.Grid.Selection.SelectedCount(rows);

        // Kit's indeterminate bar animates with paint-only frames, as Avalonia's indeterminate ProgressBar animates a render
        // transform; the WithAnimation bar renders the view again every frame.
        IIntoElement track;
        if (!AnimatedBar)
            track = Kit.ProgressBar("busy", _animate ? null : 0).Width(Length.Px(160)).AriaLabel("Busy");
        else
        {
            var bar = Ui.Div().Relative().W(Length.Px(160)).H(Length.Px(4)).Rounded(Length.Px(2)).Bg(c.Muted).OverflowHidden();
            if (_animate)
                bar.Child(Ui.Div().Absolute().Top(0).H(Length.Full).W(Length.Px(64)).Rounded(Length.Px(2)).Bg(c.Primary)
                    .WithAnimation("busy", new Animation(TimeSpan.FromSeconds(1.5)).Repeat(), (d, p) => d.Left(-64 + p * 224)));
            track = bar;
        }

        var header = Ui.Div().Flex().FlexRow().ItemsCenter().Gap(16).H(Length.Px(52)).Px(20).FlexShrink0()
            .BorderB(1).BorderColor(c.Border).Bg(c.Background)
            .Child(Ui.Div().TextSize(t.Typography.Lg).FontWeight(t.Typography.Semibold).Child("Orders"))
            .Child(Ui.Div().W(Length.Px(320)).Child(Kit.TextField(_filterInput)))
            .Child(Ui.Div().Flex1())
            .Child(track)
            .Child(Kit.Switch("animate", _animate).Label("Animate").OnChange((on, _, app) => cx.Entity.Update(app, (v, c2) => { v._animate = on; c2.Notify(); })));

        IIntoElement grid = CachedGrid ? _pane.ToAnyView().Cached(s => s.Flex1().MinH(Length.Px(0))) : _pane;

        var status = Ui.Div().Flex().FlexRow().ItemsCenter().H(Length.Px(30)).Px(16).FlexShrink0()
            .BorderT(1).BorderColor(c.Border).Bg(c.Background).TextSize(t.Typography.Xs).TextColor(c.MutedForeground)
            .Child($"{rows.Count:N0} rows · {selected:N0} selected · filter: {(_filter.Length == 0 ? "(none)" : _filter)}");

        return Kit.Root(Ui.Div().Size(Length.Full).Flex().FlexCol().Bg(c.Background).TextColor(c.Foreground)
            .Child(header)
            .Child(Ui.Div().Flex1().Flex().FlexCol().P(16).MinH(Length.Px(0)).Child(grid))
            .Child(status));
    }
}

/// <summary>The 100,000-row grid as its own view.</summary>
public sealed class GridPane : IRender<GridPane>
{
    readonly Orders _data = new();

    public DataGridState<int> Grid { get; } = new();
    public IGridRows<int> Rows { get; private set; }

    public GridPane() => Rows = GridRows.From(_data.Filter(""));

    public void SetFilter(string text, Context<GridPane> cx)
    {
        Rows = GridRows.From(_data.Filter(text));
        cx.Notify();
    }

    public IIntoElement Render(Window window, Context<GridPane> cx)
    {
        var data = _data;
        return Ui.Div().Size(Length.Full).Flex().FlexCol().MinH(Length.Px(0)).Child(
            Kit.DataGrid("orders", Grid, Rows).AriaLabel("Orders").Fill().RowHeight(Bench.RowHeight)
                .Column("#", k => data.Number(k), col => col.Width(80).RightAligned())
                .Column("Customer", k => data.Customer[k], col => col.Width(220))
                .Column("Region", k => Orders.Regions[data.Region[k]], col => col.Width(90))
                .Column("Qty", k => data.Qty[k].ToString(System.Globalization.CultureInfo.InvariantCulture), col => col.Width(70).RightAligned())
                .Column("Price", k => data.Price(k), col => col.Width(100).RightAligned())
                .Column("Total", k => data.Total(k), col => col.Width(120).RightAligned())
                .Column("Status", k => Orders.Statuses[data.Status[k]], col => col.Width(90)));
    }
}
