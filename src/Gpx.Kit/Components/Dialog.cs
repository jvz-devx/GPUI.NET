// Dialog: modal overlay with scrim, focus trap, initial focus, Escape/scrim-click close and focus
// restore to the element focused before it opened (GPUI Kit/shadcn Dialog + AlertDialog behavior).
using Gpx.ComponentKit.Base;

namespace Gpx.ComponentKit;

/// <summary>
/// A modal dialog with app-owned open state:
/// <code>
/// Kit.Dialog("confirm", _open).Title("Delete project?").Description("This cannot be undone.")
///    .Footer(Kit.Button("Cancel").Outline().OnClick((e, w, cx) =&gt; SetOpen(false)), Kit.Button("Delete").Destructive().OnClick(...))
///    .OnOpenChange((open, w, cx) =&gt; SetOpen(open))
/// </code>
/// Place it anywhere in the tree (it renders nothing in place) and keep rendering it while closed. While open: Tab cycles
/// inside, Escape (and a click on the scrim unless <see cref="Alert"/>) asks to close via OnOpenChange(false); on close, focus
/// returns to what was focused before it opened.
/// </summary>
public sealed class Dialog : IRenderOnce
{
    readonly ElementId _id;
    readonly bool _open;
    string? _title, _description;
    readonly List<IIntoElement> _body = [];
    readonly List<IIntoElement> _footer = [];
    Action<bool, Window, App>? _onOpenChange;
    bool _alert;
    FocusHandle? _initial;
    Length _width = Length.Rems(28);

    /// <summary>Creates the component; same as the <c>Kit</c> factory (public so copied source from <c>./gx add</c> can build it).</summary>
    /// <param name="id">Keys the dialog's overlay; the panel, scrim and focus-scope ids are derived from it.</param>
    /// <param name="open">The app-owned open state. While false the dialog renders nothing and registers no overlay; while true
    /// its render needs a <see cref="Kit.Root"/> in the window (without one it throws <see cref="InvalidOperationException"/>).</param>
    public Dialog(ElementId id, bool open) { _id = id; _open = open; }

    /// <summary>Title text.</summary>
    /// <param name="title">The heading; also the dialog's accessible name.</param>
    /// <returns>This dialog, for chaining.</returns>
    public Dialog Title(string title) { _title = title; return this; }
    /// <summary>Muted description under the title.</summary>
    /// <param name="text">The description; also the dialog's accessible description.</param>
    /// <returns>This dialog, for chaining.</returns>
    public Dialog Description(string text) { _description = text; return this; }
    /// <summary>Adds body content.</summary>
    /// <param name="content">An element placed under the title and description; each call appends one.</param>
    /// <returns>This dialog, for chaining.</returns>
    public Dialog Child(IIntoElement content) { _body.Add(content); return this; }
    /// <summary>Footer actions, right-aligned (put the primary action last).</summary>
    /// <param name="actions">Elements appended to the footer row in order (each call adds to the earlier ones).</param>
    /// <returns>This dialog, for chaining.</returns>
    public Dialog Footer(params IIntoElement[] actions) { _footer.AddRange(actions); return this; }
    /// <summary>Rejects asynchronous callbacks.</summary>
    [System.ComponentModel.EditorBrowsable(System.ComponentModel.EditorBrowsableState.Never)]
    [Obsolete("This callback must be synchronous. Start async work with cx.Spawn, then apply the result in a separate synchronous Update. If this lambda always throws, cast it to the matching Action<...> delegate.", error: true)]
    public Dialog OnOpenChange(Func<bool, Window, App, ValueTask> handler) => throw new NotSupportedException();

    /// <summary>Called with false when the user asks to close (Escape, scrim click).</summary>
    /// <remarks>The dialog stays open until the app passes <c>open: false</c>; the dialog itself never calls the handler with
    /// true.</remarks>
    /// <param name="handler">Runs on the UI thread with false, the window and the app. A later call replaces it.</param>
    /// <returns>This dialog, for chaining.</returns>
    public Dialog OnOpenChange(Action<bool, Window, App> handler) { _onOpenChange = handler; return this; }
    /// <summary>Alert dialog: a click on the scrim does not close it (explicit confirmation required).</summary>
    /// <param name="alert">True for an alert dialog (also reported to accessibility as an alert dialog); Escape still asks
    /// to close.</param>
    /// <returns>This dialog, for chaining.</returns>
    public Dialog Alert(bool alert = true) { _alert = alert; return this; }
    /// <summary>Element to focus when the dialog opens (default: its first tab stop).</summary>
    /// <param name="handle">A focus handle inside the dialog, or null for the default.</param>
    /// <returns>This dialog, for chaining.</returns>
    public Dialog InitialFocus(FocusHandle? handle) { _initial = handle; return this; }
    /// <summary>Panel width (default 28rem).</summary>
    /// <param name="width">The panel width; it never exceeds the window width minus 32 px.</param>
    /// <returns>This dialog, for chaining.</returns>
    public Dialog Width(Length width) { _width = width; return this; }

    /// <inheritdoc/>
    public IIntoElement Render(Window window, App cx)
    {
        if (!_open) return Ui.Empty();
        var id = _id;
        var onOpenChange = _onOpenChange;
        bool alert = _alert;
        var title = _title; var description = _description; var body = _body.ToArray(); var footer = _footer.ToArray();
        var initial = _initial; var width = _width;
        OverlayRequest? req = null;
        req = Overlays.Request(window, new OverlayRequest
        {
            Key = id,
            FullWindow = true,
            Build = (w, app) =>
            {
                var t = app.KitTheme();
                var c = t.Colors;
                var vp = w.ViewportSize;
                void Close(Window w2, App a2) => onOpenChange?.Invoke(false, w2, a2);
                var panel = Ui.Div().Id(new ElementId(id.ToString() + ":panel")).Occlude()
                    .Flex().FlexCol().Gap(Length.Rems(1)).P(Length.Rems(1.5f)).W(width).MaxW(vp.Width - 32)
                    .Bg(c.Background).TextColor(c.Foreground).Border(1).BorderColor(c.Border).Rounded(t.Radius.Xl)
                    .Shadow(new BoxShadow(new Rgba(0, 0, 0, 0.25f), new Point(0, 10), 30, 0))
                    .KeyContext("KitDialog")
                    .Role(alert ? AccessibilityRole.AlertDialog : AccessibilityRole.Dialog)
                    .DismissableLayer((_, w2, a2) => Close(w2, a2), escape: true, outsideClick: false, layerIndex: req!.Index);
                if (title is not null) panel.AriaLabel(title);
                if (description is not null) panel.AriaDescription(description);
                if (title is not null || description is not null)
                {
                    var head = Ui.Div().Flex().FlexCol().Gap(Length.Rems(0.375f));
                    if (title is not null) head.Child(Ui.Div().TextSize(t.Typography.Lg).FontWeight(t.Typography.Semibold).Child(title));
                    if (description is not null) head.Child(KitStyle.Muted(Ui.Div(), t).Child(description));
                    panel.Child(head);
                }
                foreach (var b in body) panel.Child(b);
                if (footer.Length > 0) panel.Child(Ui.Div().Flex().FlexRow().JustifyEnd().Gap(Length.Rems(0.5f)).Children(footer));
                var scrim = Ui.Div().Id(new ElementId(id.ToString() + ":scrim")).W(vp.Width).H(vp.Height).Occlude()
                    .Flex().ItemsCenter().JustifyCenter().Bg(c.Overlay)
                    .Child(new FocusScope(new ElementId(id.ToString() + ":scope"), panel).Trap().AutoFocus().Restore().InitialFocus(initial));
                if (!alert) scrim.OnMouseDown(MouseButton.Left, (_, w2, a2) => Close(w2, a2));
                return scrim;
            },
        });
        return Ui.Empty();
    }
}

/// <summary>
/// A non-modal floating panel attached to a trigger button: <c>Kit.Popover("filters", "Filters").Content(() =&gt; ...)</c>.
/// Click or Enter/Space on the trigger toggles it; Escape or a click outside closes it; focus moves into it on open and returns
/// to the trigger on close. Open state is kept by Kit unless you control it with <see cref="Open"/> + <see cref="OnOpenChange(Action{bool, Window, App})"/>.
/// </summary>
public sealed class Popover : IRenderOnce
{
    sealed class PopoverState { public bool Open; public readonly KitAnchor Anchor = new(); }
    readonly ElementId _id;
    readonly string _label;
    Func<IIntoElement>? _content;
    bool? _controlledOpen;
    Action<bool, Window, App>? _onOpenChange;
    ButtonVariant _variant = ButtonVariant.Outline;
    OverlaySide _side = OverlaySide.Bottom;
    OverlayAlign _align = OverlayAlign.Start;

    /// <summary>Creates the component; same as the <c>Kit</c> factory (public so copied source from <c>./gx add</c> can build it).</summary>
    /// <param name="id">Keys the retained open state and the overlay; the trigger button's id is derived from it
    /// (<c>id + ":trigger"</c>), so it must be unique within the rendering view.</param>
    /// <param name="label">The trigger button's text and the panel's accessible name.</param>
    public Popover(ElementId id, string label) { _id = id; _label = label; }

    /// <summary>Content builder (called while open).</summary>
    /// <param name="content">Called on every frame the popover is open, while the overlay layer lays out. Without content the
    /// popover never shows a panel.</param>
    /// <returns>This popover, for chaining.</returns>
    public Popover Content(Func<IIntoElement> content) { _content = content; return this; }
    /// <summary>Controlled open state (pair with <see cref="OnOpenChange(Action{bool, Window, App})"/>).</summary>
    /// <remarks>Once set, Kit no longer keeps the open state: the trigger, Escape and outside clicks only call the
    /// <see cref="OnOpenChange(Action{bool, Window, App})"/> handler.</remarks>
    /// <param name="open">Whether the panel is shown.</param>
    /// <returns>This popover, for chaining.</returns>
    public Popover Open(bool open) { _controlledOpen = open; return this; }
    /// <summary>Rejects asynchronous callbacks.</summary>
    [System.ComponentModel.EditorBrowsable(System.ComponentModel.EditorBrowsableState.Never)]
    [Obsolete("This callback must be synchronous. Start async work with cx.Spawn, then apply the result in a separate synchronous Update. If this lambda always throws, cast it to the matching Action<...> delegate.", error: true)]
    public Popover OnOpenChange(Func<bool, Window, App, ValueTask> handler) => throw new NotSupportedException();

    /// <summary>Called when the user opens or closes the popover.</summary>
    /// <param name="handler">Runs on the UI thread with the requested state (true from the trigger when closed; false from the
    /// trigger, Escape or a click outside), the window and the app. Uncontrolled, Kit has already applied the state. A later call
    /// replaces it.</param>
    /// <returns>This popover, for chaining.</returns>
    public Popover OnOpenChange(Action<bool, Window, App> handler) { _onOpenChange = handler; return this; }
    /// <summary>Trigger button variant (default Outline).</summary>
    /// <param name="variant">The trigger's look.</param>
    /// <returns>This popover, for chaining.</returns>
    public Popover Variant(ButtonVariant variant) { _variant = variant; return this; }
    /// <summary>Preferred side and alignment.</summary>
    /// <param name="side">Side of the trigger to open on (default bottom); it flips to the opposite side when the panel doesn't
    /// fit there and does fit on the other.</param>
    /// <param name="align">Alignment along the trigger's edge.</param>
    /// <returns>This popover, for chaining.</returns>
    public Popover Placement(OverlaySide side, OverlayAlign align = OverlayAlign.Start) { _side = side; _align = align; return this; }

    /// <inheritdoc/>
    public IIntoElement Render(Window window, App cx)
    {
        var st = KitState.Get(window, _id, () => new PopoverState());
        bool open = _controlledOpen ?? st.Open;
        var onOpenChange = _onOpenChange; bool controlled = _controlledOpen is not null;
        void Set(bool v, Window w, App app) { if (!controlled) { st.Open = v; w.Refresh(); } onOpenChange?.Invoke(v, w, app); }
        var trigger = Kit.Button(_label).Id(new ElementId(GlobalElementId.FromPath(_id) + ":trigger")).Variant(_variant).Pressed(open).Expanded(open)
            .OnClick((_, w, app) => Set(!open, w, app));
        if (open && _content is { } content)
        {
            var id = _id;
            var label = _label;
            OverlayRequest? req = null;
            req = Overlays.Request(window, new OverlayRequest
            {
                Key = id,
                Anchor = st.Anchor,
                Side = _side,
                Align = _align,
                Gap = 6,
                Build = (w, app) =>
                {
                    var t = app.KitTheme();
                    var panel = KitStyle.PopoverSurface(Ui.Div(), t).Occlude().P(Length.Rems(1)).MinW(Length.Rems(12))
                        .Id(new ElementId(id.ToString() + ":popover")).Role(AccessibilityRole.Dialog).AriaLabel(label)
                        .DismissableLayer((_, w2, a2) => Set(false, w2, a2), layerIndex: req!.Index, ignore: p => st.Anchor.Bounds?.Contains(p) == true)
                        .Child(content());
                    return new FocusScope(new ElementId(id.ToString() + ":scope"), panel).AutoFocus().Restore();
                },
            });
        }
        return trigger.AnchoredBy(st.Anchor);
    }
}

/// <summary>
/// A hover hint: <c>Kit.Tooltip("save-tip", Kit.Button("Save"), "Save (" + KeyDisplay.Format("secondary-s") + ")")</c>. Appears after <see cref="Delay"/> of hover
/// and disappears when the mouse leaves or presses. Keyboard focus does not show it.
/// </summary>
public sealed class Tooltip : IRenderOnce
{
    sealed class TipState { public bool Hovered, Visible; public int Epoch; public readonly KitAnchor Anchor = new(); }
    readonly ElementId _id;
    readonly IIntoElement _content;
    readonly string _text;

    /// <summary>Creates the component; same as the <c>Kit</c> factory (public so copied source from <c>./gx add</c> can build it).</summary>
    /// <param name="id">The wrapper element's id; also keys the retained hover state and the overlay.</param>
    /// <param name="content">The element the tooltip describes.</param>
    /// <param name="text">The hint text, also the tooltip's accessible name.</param>
    public Tooltip(ElementId id, IIntoElement content, string text) { _id = id; _content = content; _text = text; }

    TimeSpan _delay = TimeSpan.FromMilliseconds(500);

    /// <summary>Hover delay before the tooltip shows (default 500 ms).</summary>
    /// <param name="delay">How long the pointer must stay over the content, measured with the app's background timer.</param>
    /// <returns>This tooltip, for chaining.</returns>
    public Tooltip Delay(TimeSpan delay) { _delay = delay; return this; }

    /// <inheritdoc/>
    public IIntoElement Render(Window window, App cx)
    {
        var st = KitState.Get(window, _id, () => new TipState());
        var delay = _delay;
        var wrapper = Ui.Div().Id(_id).Child(_content)
            .OnHover((hovered, w, app) =>
            {
                st.Hovered = hovered;
                int epoch = ++st.Epoch;
                if (!hovered) { if (st.Visible) { st.Visible = false; w.Refresh(); } return; }
                app.Spawn(async a =>
                {
                    await a.BackgroundExecutor.Timer(delay);
                    if (st.Epoch != epoch || !st.Hovered || w.IsClosed) return;
                    st.Visible = true;
                    w.Refresh();
                });
            })
            .CaptureAnyMouseDown((_, w, _) => { st.Epoch++; if (st.Visible) { st.Visible = false; w.Refresh(); } });
        if (st.Visible)
        {
            var text = _text;
            var tipId = _id;
            Overlays.Request(window, new OverlayRequest
            {
                Key = _id,
                Anchor = st.Anchor,
                Side = OverlaySide.Top,
                Align = OverlayAlign.Center,
                Gap = 6,
                Build = (w, app) =>
                {
                    var t = app.KitTheme();
                    return Ui.Div().Id(new ElementId(tipId.ToString() + ":tooltip")).Role(AccessibilityRole.Tooltip).AriaLabel(text).Px(Length.Rems(0.5f)).Py(Length.Rems(0.25f)).Rounded(t.Radius.Md)
                        .Bg(t.Colors.Foreground).TextColor(t.Colors.Background).TextSize(t.Typography.Xs).WhitespaceNowrap()
                        .Child(text);
                },
            });
        }
        return wrapper.AnchoredBy(st.Anchor);
    }
}
