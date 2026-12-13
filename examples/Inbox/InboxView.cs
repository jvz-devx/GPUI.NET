// The main window: a toolbar (filter field, sort menu, filter popover, theme switch, compose), a virtualized list of every
// message with rows of different kinds and heights, and a detail pane with the sender's avatar, labels, a photo and icon
// buttons. Compose and delete open dialogs; the list has a context menu.
using Gpx;
using Gpx.ComponentKit;
using Gpx.Components;
using Gpx.Styling;

namespace InboxExample;

public sealed record SelectNext : IAction;
public sealed record SelectPrevious : IAction;
public sealed record FocusFilter : IAction;
public sealed record ComposeMessage : IAction;

public sealed class InboxView : IRender<InboxView>
{
    public const string Context = "Inbox";

    readonly Mailbox _mail;
    readonly Entity<TextInput> _filter, _to, _subject, _body;
    readonly ListState _list = new(0);
    readonly ScrollHandle _detailScroll = new();
    readonly FocusHandle _focus;
    readonly WeakEntity<InboxView> _self;
    readonly State<IReadOnlyList<Row>> _rows = new([], nameof(Rows));
    string _query = "";
    readonly State<SortOrder> _order = new(SortOrder.Newest, nameof(Order));
    readonly State<bool> _unreadOnly = new(false, "Unread only"), _starredOnly = new(false, "Starred only");
    readonly State<bool> _dark = new(false, nameof(Dark));
    readonly State<int?> _selected = new(null, nameof(SelectedId));
    readonly State<bool> _composing = new(false, nameof(Composing));
    readonly State<bool> _confirming = new(false, nameof(ConfirmingDelete));
    readonly State<string> _status = new("", nameof(Status));

    public int? SelectedId => _selected.Value;
    public bool Composing => _composing.Value;
    public bool ConfirmingDelete => _confirming.Value;
    public string Status => _status.Value;
    public IReadOnlyList<Row> Rows => _rows.Value;
    public Mailbox Mail => _mail;
    public ListState List => _list;
    public SortOrder Order => _order.Value;
    public bool Dark => _dark.Value;

    public InboxView(Mailbox mail, Window window, Context<InboxView> cx)
    {
        _mail = mail;
        _focus = cx.FocusHandle();
        _self = cx.WeakEntity;
        _filter = TextInput.New(cx, placeholder: "Filter messages");
        _to = TextInput.New(cx, placeholder: "name@example.com");
        _subject = TextInput.New(cx);
        _body = TextInput.NewMultiLine(cx);
        cx.Subscribe<TextInput, TextInputChanged>(_filter, (self, _, e, _) => { self._query = e.Text; self.Refilter(); });
        Refilter();
        if (FirstMessage() is { } first) Select(first, cx);
        window.Focus(_focus);
    }

    int? FirstMessage()
    {
        foreach (var r in Rows) if (r.Message is { } m) return m.Id;
        return null;
    }

    void Refilter()
    {
        _rows.Value = _mail.Rows(_query, _unreadOnly.Value, _starredOnly.Value, Order);
        _list.Reset(Rows.Count);
    }

    int IndexOf(int id)
    {
        var rows = Rows;
        for (int i = 0; i < rows.Count; i++) if (rows[i].Message?.Id == id) return i;
        return -1;
    }

    void Select(int id, Context<InboxView> cx)
    {
        // Reselecting the same message can still clear its unread flag and reset the scroll handle.
        bool same = SelectedId == id;
        _selected.Value = id;
        var m = _mail.Get(id);
        if (m.Unread)
        {
            m.Unread = false;
            // The row shows the unread dot and bold subject; its height may change, so measure it again.
            if (IndexOf(id) is >= 0 and var i) _list.RemeasureItems(new ItemRange(i, i + 1));
        }
        _detailScroll.Offset = Point.Zero;
        if (same) cx.Notify();
    }

    void Move(int delta, Context<InboxView> cx)
    {
        int index = SelectedId is { } id ? IndexOf(id) : -1;
        var rows = Rows;
        for (int i = index + delta; i >= 0 && i < rows.Count; i += delta)
        {
            if (rows[i].Message is not { } m) continue;
            Select(m.Id, cx);
            _list.ScrollToRevealItem(i);
            return;
        }
    }

    void SetOrder(SortOrder order) { _order.Value = order; Refilter(); }

    void ToggleStar(Context<InboxView> cx)
    {
        if (SelectedId is not { } id) return;
        var m = _mail.Get(id);
        m.Starred = !m.Starred;
        if (_starredOnly.Value) Refilter(); else cx.Notify();
    }

    void MarkUnread(Context<InboxView> cx)
    {
        if (SelectedId is not { } id) return;
        _mail.Get(id).Unread = true;
        if (IndexOf(id) is >= 0 and var i) _list.RemeasureItems(new ItemRange(i, i + 1));
        cx.Notify();
    }

    void Delete(Context<InboxView> cx)
    {
        _confirming.Value = false;
        if (SelectedId is not { } id) return;
        int index = IndexOf(id);
        var subject = _mail.Get(id).Subject;
        _mail.Delete(id);
        _selected.Value = null;
        Refilter();
        var rows = Rows;
        for (int i = Math.Max(0, index); i < rows.Count; i++) if (rows[i].Message is { } next) { Select(next.Id, cx); break; }
        _status.Value = $"Deleted “{subject}”";
    }

    void OpenCompose(Window window, Context<InboxView> cx, Message? replyTo = null)
    {
        _composing.Value = true;
        _to.Update(cx, (t, c) => t.SetText(replyTo?.From.Email ?? "", c));
        _subject.Update(cx, (t, c) => t.SetText(replyTo is null ? "" : "Re: " + replyTo.Subject, c));
        _body.Update(cx, (t, c) => t.SetText("", c));
    }

    void Send(Window window, Context<InboxView> cx)
    {
        var to = _to.Read(cx).Text;
        if (to.Length == 0) return;
        _composing.Value = false;
        _status.Value = $"Sent to {to}";
        cx.ShowToast("Message sent", to);
    }

    void SetDark(bool dark, Context<InboxView> cx)
    {
        _dark.Value = dark;
        cx.SetKitAppearance(dark ? ThemeAppearance.Dark : ThemeAppearance.Light);
    }

    public IIntoElement Render(Window window, Context<InboxView> cx)
    {
        var t = cx.KitTheme();
        var c = t.Colors;
        var selected = SelectedId is { } sid ? _mail.Get(sid) : null;

        var toolbar = Ui.Div().Flex().FlexRow().ItemsCenter().Gap(8).Px(12).Py(8).BorderB(1).BorderColor(c.Border)
            .Child(Icon("inbox", c.Foreground, 20))
            .Child(Ui.Div().FontWeight(t.Typography.Semibold).Child("Inbox"))
            .Child(Badge($"{_mail.UnreadCount:N0} unread", c.Primary, c.PrimaryForeground))
            .Child(Ui.Div().W(Length.Px(260)).Child(Kit.TextField(_filter).AriaLabel("Filter messages")))
            .Child(Kit.DropdownMenu("sort", "Sort: " + Order).Variant(ButtonVariant.Outline).Items(
                Kit.MenuItem("Newest first").Checked(Order == SortOrder.Newest).OnSelect(Do((v, _) => v.SetOrder(SortOrder.Newest))),
                Kit.MenuItem("Oldest first").Checked(Order == SortOrder.Oldest).OnSelect(Do((v, _) => v.SetOrder(SortOrder.Oldest))),
                Kit.MenuItem("By sender").Checked(Order == SortOrder.Sender).OnSelect(Do((v, _) => v.SetOrder(SortOrder.Sender)))))
            .Child(Kit.Popover("filters", "Filters").Variant(ButtonVariant.Outline).Content(() => Ui.Div().Flex().FlexCol().Gap(10).W(Length.Px(220))
                .Child(Ui.Div().FontWeight(t.Typography.Medium).Child("Show"))
                .Child(Kit.Switch("unread-only", _unreadOnly.Value).Label("Unread only")
                    .OnChange(cx.Listener<bool>((v, on, _, _) => { v._unreadOnly.Value = on; v.Refilter(); })))
                .Child(Kit.Switch("starred-only", _starredOnly.Value).Label("Starred only")
                    .OnChange(cx.Listener<bool>((v, on, _, _) => { v._starredOnly.Value = on; v.Refilter(); })))))
            .Child(Ui.Div().Flex1())
            .Child(Kit.Switch("dark", Dark).Label("Dark").OnChange(cx.Listener<bool>((v, on, _, c2) => v.SetDark(on, c2))))
            .Child(Kit.Button("Compose").Id("compose").Primary().Leading(Icon("mail", c.PrimaryForeground, 16))
                .OnClick(cx.Listener<ClickEvent>((v, _, w, c2) => v.OpenCompose(w, c2))));

        var list = Kit.ContextMenu("list-menu", Ui.List(_list, (i, w, app) => RowElement(Rows[i], t))
                .Id("messages").Role(AccessibilityRole.List).AriaLabel("Messages").Flex1())
            .AriaLabel("Message actions").Fill()
            .Items(
                Kit.MenuItem("Mark as unread").Disabled(selected is null).OnSelect(Do((v, c2) => v.MarkUnread(c2))),
                Kit.MenuItem(selected?.Starred == true ? "Remove star" : "Star").Disabled(selected is null).OnSelect(Do((v, c2) => v.ToggleStar(c2))),
                Kit.MenuSeparator(),
                Kit.MenuItem("Delete…").Destructive().Disabled(selected is null)
                    .OnSelect(Do((v, _) => v._confirming.Value = true)));

        var sidebar = Ui.Div().Flex().FlexCol().W(Length.Px(380)).MinH(Length.Px(0)).BorderR(1).BorderColor(c.Border)
            .Child(list)
            .Child(Ui.Div().Px(12).Py(4).TextXs().TextColor(c.MutedForeground).BorderT(1).BorderColor(c.Border)
                .Child($"{Rows.Count(r => r.Message is not null):N0} of {_mail.Count:N0} messages"));

        var detail = selected is null
            ? Ui.Div().Flex1().Flex().ItemsCenter().JustifyCenter().TextColor(c.MutedForeground).Child("No message selected")
            : Detail(selected, t, cx);

        var compose = Kit.Dialog("compose", Composing).Title("New message").Width(Length.Px(520))
            .Child(Ui.Div().Flex().FlexCol().Gap(10)
                .Child(Kit.TextField(_to).Label("To"))
                .Child(Kit.TextField(_subject).Label("Subject"))
                .Child(Kit.TextArea(_body).Label("Message").Height(Length.Px(140))))
            .Footer(
                Kit.Button("Cancel").Id("compose-cancel").Outline().OnClick(cx.Listener<ClickEvent>((v, _, _, _) => v._composing.Value = false)),
                Kit.Button("Send").Id("compose-send").Primary().Disabled(_to.Read(cx).Text.Length == 0)
                    .OnClick(cx.Listener<ClickEvent>((v, _, w, c2) => v.Send(w, c2))))
            .OnOpenChange(cx.Listener<bool>((v, open, _, _) => { if (!open) v._composing.Value = false; }));

        var confirm = Kit.Dialog("confirm-delete", ConfirmingDelete).Alert().Title("Delete message")
            .Description(selected is null ? "" : $"Delete “{selected.Subject}” from {selected.From.Name}?")
            .Footer(
                Kit.Button("Cancel").Id("delete-cancel").Outline().OnClick(cx.Listener<ClickEvent>((v, _, _, _) => v._confirming.Value = false)),
                Kit.Button("Delete").Id("delete-confirm").Destructive().OnClick(cx.Listener<ClickEvent>((v, _, _, c2) => v.Delete(c2))))
            .OnOpenChange(cx.Listener<bool>((v, open, _, _) => { if (!open) v._confirming.Value = false; }));

        return Kit.Root(Ui.Div().Id("inbox").KeyContext(Context).TrackFocus(_focus).SizeFull().Flex().FlexCol().Bg(c.Background).TextColor(c.Foreground)
            .OnAction(cx.Listener<SelectNext>((v, _, _, c2) => v.Move(1, c2)))
            .OnAction(cx.Listener<SelectPrevious>((v, _, _, c2) => v.Move(-1, c2)))
            .OnAction(cx.Listener<FocusFilter>((v, _, w, c2) => v._filter.Read(c2).FocusHandle.Focus(w)))
            .OnAction(cx.Listener<ComposeMessage>((v, _, w, c2) => v.OpenCompose(w, c2)))
            .Child(toolbar)
            .Child(Ui.Div().Flex().FlexRow().Flex1().MinH(Length.Px(0)).Child(sidebar).Child(detail))
            .Child(Ui.Div().Px(12).Py(4).TextXs().TextColor(c.MutedForeground).BorderT(1).BorderColor(c.Border).Child(Status.Length > 0 ? Status : " "))
            .Child(compose)
            .Child(confirm));
    }

    IIntoElement RowElement(Row row, KitTheme t)
    {
        var c = t.Colors;
        if (row.Day is { } day)
            return Ui.Div().Id(row.Key).Px(12).Pt(10).Pb(4).TextXs().FontWeight(t.Typography.Semibold).TextColor(c.MutedForeground)
                .Child(day.ToString("dddd, d MMMM yyyy", System.Globalization.CultureInfo.InvariantCulture));
        var m = row.Message!;
        bool isSelected = m.Id == SelectedId;
        var header = Ui.Div().Flex().FlexRow().ItemsCenter().Gap(6)
            .Child(Ui.Div().Flex1().MinW(Length.Px(0)).TruncateText().FontWeight(m.Unread ? t.Typography.Semibold : t.Typography.Normal).Child(m.From.Name))
            .Child(Ui.Div().TextXs().TextColor(c.MutedForeground).Child(m.Received.ToString("HH:mm", System.Globalization.CultureInfo.InvariantCulture)));
        var subject = Ui.Div().Flex().FlexRow().ItemsCenter().Gap(6)
            .Child(Ui.Div().Flex1().MinW(Length.Px(0)).TruncateText().TextSm().Child(m.Subject));
        if (m.Starred) subject.Child(Icon("star", c.Warning, 12));
        if (m.Attachments > 0 || m.Photo is not null) subject.Child(Icon("paperclip", c.MutedForeground, 12));
        foreach (var label in m.Labels) subject.Child(Badge(label, c.Secondary, c.SecondaryForeground));
        var text = Ui.Div().Flex().FlexCol().Flex1().MinW(Length.Px(0)).Gap(2).Child(header).Child(subject);
        // Long messages show a preview of up to three wrapped lines, so rows have different heights.
        if (m.Preview.Length > 0) text.Child(Ui.Div().TextXs().TextColor(c.MutedForeground).LineClamp(3).Child(m.Preview));
        return Ui.Div().Id(row.Key).Flex().FlexRow().Gap(10).Px(12).Py(8).BorderB(1).BorderColor(c.Border)
            .Bg(isSelected ? c.Accent : Rgba.Transparent).Cursor(CursorStyle.PointingHand)
            .Role(AccessibilityRole.ListItem).AriaLabel(m.Subject + ", " + m.From.Name).AriaSelected(isSelected)
            .OnClick((_, _, app) => _self.TryUpdate(app, (v, c2) => v.Select(m.Id, c2)))
            .Child(Ui.Div().Flex().ItemsCenter().W(Length.Px(8)).Child(m.Unread ? Ui.Div().Size(Length.Px(8)).Rounded(Length.Px(4)).Bg(c.Primary) : Ui.Div()))
            .Child(Avatar(m.From, 36))
            .Child(text);
    }

    /// <summary>A menu item handler that updates this view.</summary>
    Action<Window, App> Do(Action<InboxView, Context<InboxView>> f) => (_, app) => _self.TryUpdate(app, (v, c) => f(v, c));

    IIntoElement Detail(Message m, KitTheme t, Context<InboxView> cx)
    {
        var c = t.Colors;
        var labels = Ui.Div().Flex().FlexRow().Gap(6);
        foreach (var label in m.Labels) labels.Child(Badge(label, c.Secondary, c.SecondaryForeground));
        var actions = Ui.Div().Flex().FlexRow().Gap(4)
            .Child(IconButton("reply", "Reply", c, cx.Listener<ClickEvent>((v, _, w, c2) => v.OpenCompose(w, c2, v._mail.Get(v.SelectedId!.Value)))))
            .Child(IconButton("star", m.Starred ? "Remove star" : "Star", c, cx.Listener<ClickEvent>((v, _, _, c2) => v.ToggleStar(c2))))
            .Child(IconButton("archive", "Mark as unread", c, cx.Listener<ClickEvent>((v, _, _, c2) => v.MarkUnread(c2))))
            .Child(IconButton("trash", "Delete", c, cx.Listener<ClickEvent>((v, _, _, _) => v._confirming.Value = true)));
        var body = Ui.Div().Id("detail").Flex1().MinH(Length.Px(0)).OverflowYScroll().TrackScroll(_detailScroll).P(20).Flex().FlexCol().Gap(14)
            .Role(AccessibilityRole.Group).AriaLabel("Message")
            .Child(Ui.Div().Flex().FlexRow().ItemsCenter().Gap(12)
                .Child(Avatar(m.From, 48))
                .Child(Ui.Div().Flex().FlexCol().Flex1().Gap(2)
                    .Child(Ui.Div().TextSize(t.Typography.Lg).FontWeight(t.Typography.Semibold).Child(m.Subject))
                    .Child(Ui.Div().TextSm().TextColor(c.MutedForeground).Child($"{m.From.Name} <{m.From.Email}> · {m.Received.ToString("ddd d MMM, HH:mm", System.Globalization.CultureInfo.InvariantCulture)}")))
                .Child(actions))
            .Child(labels)
            .Child(Ui.Div().Child(m.Body));
        if (m.Photo is { } photo)
            body.Child(Ui.Img(ImageSource.Path(photo)).Id("photo").W(Length.Px(480)).H(Length.Px(288)).Rounded(t.Radius.Lg)
                .Role(AccessibilityRole.Image).AriaLabel("Photo"));
        if (m.Attachments > 0)
        {
            var files = Ui.Div().Flex().FlexRow().FlexWrap().Gap(8);
            for (int i = 1; i <= m.Attachments; i++)
                files.Child(Ui.Div().Flex().FlexRow().ItemsCenter().Gap(6).Px(10).Py(6).Rounded(t.Radius.Md).Border(1).BorderColor(c.Border)
                    .Child(Icon("paperclip", c.MutedForeground, 14)).Child(Ui.Div().TextSm().Child($"attachment-{i}.pdf")));
            body.Child(files);
        }
        return body;
    }

    static IIntoElement Avatar(Person p, float size) =>
        Ui.Img(ImageSource.Path(p.Avatar)).Size(Length.Px(size)).Rounded(Length.Px(size / 2)).FlexShrink0();

    static IIntoElement Icon(string name, Rgba color, float size) =>
        Ui.Svg().Path($"icons/{name}.svg").Size(Length.Px(size)).TextColor(color).FlexShrink0();

    [Preview("Inbox labels", Width = 320, Height = 96)]
    static IIntoElement Labels(Window window, App app)
    {
        var c = app.KitTheme().Colors;
        return Ui.Div().Flex().FlexRow().Gap(6).P(16).ItemsCenter()
            .Child(Badge("Work", c.Secondary, c.SecondaryForeground))
            .Child(Badge("Follow up", c.Primary, c.PrimaryForeground));
    }

    [Preview("Unread", Width = 200, Height = 80, Theme = ThemeAppearance.Dark)]
    static IIntoElement Unread(Window window, App app)
    {
        var c = app.KitTheme().Colors;
        return Ui.Div().Flex().FlexRow().P(16).Child(Badge("Unread", c.Primary, c.PrimaryForeground));
    }

    static Div Badge(string text, Rgba bg, Rgba fg) =>
        Ui.Div().Px(6).Py(1).Rounded(Length.Px(9)).Bg(bg).TextColor(fg).TextXs().FontWeight(FontWeight.Medium).WhitespaceNowrap().Child(text);

    static IIntoElement IconButton(string icon, string label, KitColors c, Action<ClickEvent, Window, App> click) =>
        Kit.Tooltip("tip-" + icon, Kit.Button("").Id(icon).Ghost().Small().AriaLabel(label).Leading(Icon(icon, c.Foreground, 16)).OnClick(click), label);
}
