using Gpx;
using Gpx.ComponentKit;
using Gpx.Components;
using Gpx.Examples;
using Gpx.Styling;

namespace WorkbenchExample;

/// <summary>
/// The window's root view: header, a resizable sidebar (dataset name, filter, selection stats, delete), and tabs with the
/// 100,000-row DataGrid and the live surface. The command palette and the delete dialog are Kit overlays hosted by Kit.Root.
/// All app data lives in the shared <see cref="WorkbenchState"/> entity; this view keeps only UI state (grid selection,
/// splitter drag, the text inputs).
/// </summary>
public sealed class WorkbenchView : IRender<WorkbenchView>
{

    readonly Entity<WorkbenchState> _state;
    readonly Entity<TextInput> _name, _filter;
    readonly FocusHandle _rootFocus;
    readonly FocusHandle _sidebarFocus;
    readonly Func<string> _rendererLabel;
    (float StartX, float StartWidth)? _drag;
    string _lastEvent = "ready";

    public DataGridState<int> Grid { get; } = new();
    public Entity<SurfacePanel> Surface { get; }
    public Entity<TextInput> NameInput => _name;
    public Entity<TextInput> FilterInput => _filter;
    /// <summary>What the last Render showed (the self-test checks the header followed the state).</summary>
    public string RenderedTitle { get; private set; } = "";

    public WorkbenchView(Entity<WorkbenchState> state, Func<string> rendererLabel, Window window, Context<WorkbenchView> cx)
    {
        _state = state;
        _rendererLabel = rendererLabel;
        var s = state.Read(cx);
        _name = TextInput.New(cx, s.DatasetName, "Dataset name");
        _filter = TextInput.New(cx, "", "Type part of a customer name");
        _rootFocus = cx.FocusHandle();
        _sidebarFocus = cx.FocusHandle();
        Surface = cx.New<SurfacePanel>(c => new SurfacePanel(state, c));

        // GPUI: cx.observe(&state, |_, _, cx| cx.notify()) and cx.subscribe(&input, ...).
        cx.Observe(state, (_, _, cx) => cx.Notify()).Detach();
        cx.Subscribe<WorkbenchState, WorkbenchEvent>(state, (self, _, e, _) => self._lastEvent = e.What).Detach();
        cx.Subscribe<TextInput, TextInputChanged>(_name, (self, _, e, cx) => self._state.Update(cx, (st, c) => st.SetDatasetName(e.Text, c))).Detach();
        cx.Subscribe<TextInput, TextInputChanged>(_filter, (self, _, e, cx) => self._state.Update(cx, (st, c) => st.SetFilter(e.Text, c))).Detach();
        window.Focus(_rootFocus);
    }

    static void Update(Entity<WorkbenchState> state, App app, Action<WorkbenchState, Context<WorkbenchState>> f) => state.Update(app, f);

    public IIntoElement Render(Window window, Context<WorkbenchView> cx)
    {
        var s = _state.Read(cx);
        var t = cx.KitTheme();
        var c = t.Colors;
        var state = _state;
        var rows = s.Rows;
        int selected = Grid.Selection.SelectedCount(rows);
        RenderedTitle = s.DatasetName;
        string K(IAction a) => WorkbenchKeys.Label(cx, a);
        Gpx.ComponentKit.Command Keys(Gpx.ComponentKit.Command command, IAction a) => KeyDisplay.BindingFor(cx, a) is { } keys ? command.Shortcut(keys) : command;

        // Header: title follows the editable "Dataset name" field through the shared state.
        var header = Ui.Div().Flex().FlexRow().ItemsCenter().JustifyBetween().H(Length.Px(52)).Px(20).FlexShrink0()
            .BorderB(1).BorderColor(c.Border).Bg(c.Background)
            .Child(Ui.Div().Flex().FlexRow().ItemsCenter().Gap(12)
                .Child(Ui.Div().TextSize(t.Typography.Lg).FontWeight(t.Typography.Semibold).Child("Workbench"))
                .Child(Probe.Wrap("title", Ui.Div().TextColor(c.MutedForeground).Child(s.DatasetName.Length == 0 ? "(untitled)" : s.DatasetName))))
            .Child(Ui.Div().Flex().FlexRow().ItemsCenter().Gap(12)
                .Child(Ui.Div().TextColor(c.MutedForeground).TextSize(t.Typography.Sm).WhitespaceNowrap().Child(_rendererLabel()))
                .Child(Probe.Wrap("palette-button", Kit.Button(WorkbenchKeys.PaletteButton(cx)).Outline().Small().Id("palette-button")
                    .OnClick((_, _, app) => Update(state, app, (st, c2) => st.SetPaletteOpen(true, c2))))));

        // Sidebar.
        var sidebar = Ui.Div().Id("sidebar").TrackFocus(_sidebarFocus).Flex().FlexCol().Gap(16).P(16).W(Length.Px(s.SidebarWidth)).FlexShrink0()
            .Bg(c.Card).OverflowYScroll()
            .Child(Probe.Wrap("name-field", Kit.TextField(_name).Label("Dataset name")))
            .Child(Probe.Wrap("filter-field", Kit.TextField(_filter).Label("Filter customers").Description($"{rows.Count:N0} of {Orders.Count - s.DeletedCount:N0} rows")))
            .Child(Ui.Div().Flex().FlexCol().Gap(4).TextSize(t.Typography.Sm)
                .Child(Line(t, "selected", selected.ToString("N0")))
                .Child(Line(t, "edits", s.Edits.ToString("N0")))
                .Child(Line(t, "deleted", s.DeletedCount.ToString("N0"))))
            .Child(Probe.Wrap("delete-button", Kit.Button("Delete selected…").Destructive().Small().Id("delete-selected").Disabled(selected == 0)
                .OnClick((_, _, app) => Update(state, app, (st, c2) => st.SetDeleteDialogOpen(true, c2)))))
            .Child(Ui.Div().Flex().FlexCol().Gap(2).TextSize(t.Typography.Xs).TextColor(c.MutedForeground)
                .Child(Ui.Div().FontWeight(t.Typography.Semibold).Child("RECENT CHANGES"))
                .Children(s.Log.Count == 0 ? new[] { "—" } : s.Log.ToArray()));

        // Splitter: drag to resize the sidebar (the NarrowSidebar / WidenSidebar bindings do the same from the keyboard).
        var splitter = Probe.Wrap("splitter", Ui.Div().Id("splitter").W(Length.Px(6)).H(Length.Full).FlexShrink0().CursorEwResize()
            .Bg(_drag is null ? c.Border : c.Ring).Hover(st => st.Bg(c.Ring))
            .OnMouseDown(MouseButton.Left, (e, _, app) => { _drag = (e.Position.X, s.SidebarWidth); app.StopPropagation(); }));

        // Main pane: tabs with the grid and the surface.
        var grid = Probe.Wrap("grid", Kit.DataGrid("orders", Grid, rows).AriaLabel("Orders")
            .Fill()                                   // take the tab panel's remaining height (Kit.Tabs(..).Fill() below)
            .RowHeight(28)
            .Column("#", k => (k + 1).ToString("N0"), col => col.Width(80).RightAligned())
            .Column("Customer", k => s.Data.Customer[k], col => col.Width(220)
                .Editable((k, text, _, app) => Update(state, app, (st, c2) => st.EditCustomer(k, text, c2))))
            .Column("Region", k => Orders.Regions[s.Data.Region[k]], col => col.Width(90))
            .Column("Qty", k => s.Data.Qty[k].ToString(), col => col.Width(70).RightAligned()
                .Editable((k, text, _, app) => Update(state, app, (st, c2) => st.EditQty(k, text, c2))))
            .Column("Price", k => Orders.Money(s.Data.PriceCents[k]), col => col.Width(100).RightAligned())
            .Column("Total", k => Orders.Money((long)s.Data.PriceCents[k] * s.Data.Qty[k]), col => col.Width(120).RightAligned())
            .Column("Status", k => Orders.Statuses[s.Data.Status[k]], col => col.Width(90)));

        var main = Ui.Div().Flex1().Flex().FlexCol().P(16).MinW(Length.Px(0)).MinH(Length.Px(0))
            .Child(Probe.Wrap("tabs", Kit.Tabs("main", s.Tab).Fill().AriaLabel("Views").Tab("orders", "Orders").Tab("surface", "Live surface")
                .OnChange((v, _, app) => Update(state, app, (st, c2) => st.SetTab(v, c2)))
                .Content(v => v == "orders" ? (IIntoElement)grid : Surface)));

        var body = Ui.Div().Flex1().Flex().FlexRow().MinH(Length.Px(0));
        if (s.SidebarVisible) body.Child(sidebar).Child(splitter);
        body.Child(main);

        var status = Ui.Div().Flex().FlexRow().ItemsCenter().JustifyBetween().H(Length.Px(30)).Px(16).FlexShrink0()
            .BorderT(1).BorderColor(c.Border).Bg(c.Background).TextSize(t.Typography.Xs).TextColor(c.MutedForeground)
            .Child($"{rows.Count:N0} rows · {selected:N0} selected · last change: {_lastEvent}")
            .Child($"{K(new OpenPalette())} commands · {K(new ShowOrders())} orders · {K(new ShowSurface())} surface · {K(new ToggleSidebar())} sidebar · "
                + $"{K(new NarrowSidebar())} {K(new WidenSidebar())} resize · {K(new FocusFilter())} filter");

        var dialog = Kit.Dialog("delete-dialog", s.DeleteDialogOpen)
            .Title("Delete selected rows?")
            .Description($"{selected:N0} rows will be removed from {s.DatasetName}. This cannot be undone in this sample.")
            .Footer(Probe.Wrap("delete-cancel", Kit.Button("Cancel").Outline().Id("delete-cancel")
                        .OnClick((_, _, app) => Update(state, app, (st, c2) => st.SetDeleteDialogOpen(false, c2)))),
                    Probe.Wrap("delete-confirm", Kit.Button("Delete").Destructive().Id("delete-confirm")
                        .OnClick((_, _, app) =>
                        {
                            var keys = Grid.Selection.SelectedRows(state.Read(app).Rows).ToList();
                            Update(state, app, (st, c2) => { st.Delete(keys, c2); st.SetDeleteDialogOpen(false, c2); });
                        })))
            .OnOpenChange((v, _, app) => Update(state, app, (st, c2) => st.SetDeleteDialogOpen(v, c2)));

        var palette = Kit.CommandPalette("palette", s.PaletteOpen)
            .Placeholder("Type a command…")
            .Commands(
                Keys(Kit.Command("Show orders").Group("View"), new ShowOrders()).OnRun((_, app) => Update(state, app, (st, c2) => st.SetTab("orders", c2))),
                Keys(Kit.Command("Show live surface").Group("View"), new ShowSurface()).Keywords("gpu chart animation").OnRun((_, app) => Update(state, app, (st, c2) => st.SetTab("surface", c2))),
                Keys(Kit.Command("Toggle sidebar").Group("View"), new ToggleSidebar()).OnRun((_, app) => Update(state, app, (st, c2) => st.ToggleSidebar(c2))),
                Kit.Command("Toggle dark theme").Group("View").Keywords("appearance light").OnRun((_, app) => ToggleDark(state, app)),
                Kit.Command("Pause or resume animation").Group("Surface").OnRun((_, app) => Update(state, app, (st, c2) => st.SetAnimate(!st.Animate, c2))),
                Kit.Command("Delete selected rows…").Group("Data").OnRun((_, app) => Update(state, app, (st, c2) => st.SetDeleteDialogOpen(true, c2))),
                Kit.Command("Clear filter").Group("Data").OnRun((_, app) => _filter.Update(app, (ti, c2) => ti.SetText("", c2))))
            .OnOpenChange((v, _, app) => Update(state, app, (st, c2) => st.SetPaletteOpen(v, c2)));

        return Kit.Root(Probe.Wrap("root", Ui.Div().Id("workbench").KeyContext("Workbench").TrackFocus(_rootFocus)
            .Size(Length.Full).Flex().FlexCol().Bg(c.Background).TextColor(c.Foreground)
            .OnAction<OpenPalette>((_, _, app) => Update(state, app, (st, c2) => st.SetPaletteOpen(true, c2)))
            .OnAction<ShowOrders>((_, _, app) => Update(state, app, (st, c2) => st.SetTab("orders", c2)))
            .OnAction<ShowSurface>((_, _, app) => Update(state, app, (st, c2) => st.SetTab("surface", c2)))
            .OnAction<ToggleSidebar>((_, w, app) =>
            {
                // Hiding the sidebar removes a focused field or button with it. With no rendered focus, keys dispatch from the
                // window root, outside the "Workbench" key context (same as GPUI), so move focus to the root view first.
                if (state.Read(app).SidebarVisible && _sidebarFocus.ContainsFocused(w)) w.Focus(_rootFocus);
                Update(state, app, (st, c2) => st.ToggleSidebar(c2));
            })
            .OnAction<WidenSidebar>((_, _, app) => Update(state, app, (st, c2) => st.SetSidebarWidth(st.SidebarWidth + 20, c2)))
            .OnAction<NarrowSidebar>((_, _, app) => Update(state, app, (st, c2) => st.SetSidebarWidth(st.SidebarWidth - 20, c2)))
            .OnAction<FocusFilter>((_, w, app) => w.Focus(_filter.Read(app).FocusHandle))
            .OnAnyMouseMove((e, _, app) =>
            {
                if (_drag is not { } d) return;
                if (e.PressedButton != MouseButton.Left) { _drag = null; return; }
                Update(state, app, (st, c2) => st.SetSidebarWidth(d.StartWidth + e.Position.X - d.StartX, c2));
            })
            .OnAnyMouseUp((_, w, _) => { if (_drag is not null) { _drag = null; w.Refresh(); } })
            .Child(header).Child(body).Child(status).Child(dialog).Child(palette)));
    }

    static void ToggleDark(Entity<WorkbenchState> state, App app)
    {
        bool dark = !state.Read(app).Dark;
        app.SetKitAppearance(dark ? ThemeAppearance.Dark : ThemeAppearance.Light);
        state.Update(app, (st, c) => st.SetDark(dark, c));
    }

    static Div Line(KitTheme t, string label, string value) => Ui.Div().Flex().FlexRow().Gap(8)
        .Child(Ui.Div().W(Length.Px(80)).TextColor(t.Colors.MutedForeground).Child(label))
        .Child(Ui.Div().Child(value));
}
