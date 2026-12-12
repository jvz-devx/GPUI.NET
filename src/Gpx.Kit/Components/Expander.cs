// Expander: a titled section whose header shows and hides its content (the WAI-ARIA disclosure pattern). Click, Enter or
// Space on the header toggles it. The content builder runs only while the section is open.
using Gpx.ComponentKit.Base;
using Gpx.Styling;

namespace Gpx.ComponentKit;

/// <summary>
/// A collapsible section: <c>Kit.Expander("advanced", "Advanced").Content(() =&gt; ...)</c>. Click, Enter or Space on the
/// header shows or hides the content. Kit keeps the open state unless you control it with <see cref="Open"/> and
/// <see cref="OnOpenChange(Action{bool, Window, App})"/>.
/// </summary>
public sealed class Expander : IRenderOnce
{
    sealed class OpenState { public bool Open; }

    readonly ElementId _id;
    readonly string _title;
    string? _description;
    Func<IIntoElement>? _content;
    bool? _controlledOpen;
    bool _defaultOpen, _disabled, _rtl;
    Action<bool, Window, App>? _onOpenChange;

    /// <summary>Creates the component; same as the <c>Kit</c> factory (public so copied source from <c>./gx add</c> can build it).</summary>
    /// <param name="id">Keys the retained open state; the header's id is derived from it (<c>id + ":trigger"</c>) and the
    /// content's (<c>id + ":content"</c>), so it must be unique among the Kit controls of the rendering view (a duplicate makes
    /// the render throw <see cref="InvalidOperationException"/>).</param>
    /// <param name="title">The header text; also the accessible name of the header and of the content group.</param>
    public Expander(ElementId id, string title) { _id = id; _title = title; }

    /// <summary>Content builder, called on every render while the section is open and never while it is closed.</summary>
    /// <param name="content">Builds the section body.</param>
    /// <returns>This expander, for chaining.</returns>
    public Expander Content(Func<IIntoElement> content) { _content = content; return this; }
    /// <summary>Muted text under the title in the header.</summary>
    /// <param name="text">The helper text; also exported as the header's accessible description.</param>
    /// <returns>This expander, for chaining.</returns>
    public Expander Description(string text) { _description = text; return this; }
    /// <summary>Whether the section starts open when Kit keeps the state (default closed). Ignored once <see cref="Open"/> is set.</summary>
    /// <param name="open">True to start open.</param>
    /// <returns>This expander, for chaining.</returns>
    public Expander DefaultOpen(bool open = true) { _defaultOpen = open; return this; }
    /// <summary>Controlled open state (pair with <see cref="OnOpenChange(Action{bool, Window, App})"/>).</summary>
    /// <remarks>Once set, Kit no longer keeps the open state: the header only calls the
    /// <see cref="OnOpenChange(Action{bool, Window, App})"/> handler.</remarks>
    /// <param name="open">Whether the content is shown.</param>
    /// <returns>This expander, for chaining.</returns>
    public Expander Open(bool open) { _controlledOpen = open; return this; }
    /// <summary>Disabled: the header ignores input, is skipped by Tab and is dimmed. Open content stays visible.</summary>
    /// <param name="disabled">True to disable; false re-enables.</param>
    /// <returns>This expander, for chaining.</returns>
    public Expander Disabled(bool disabled = true) { _disabled = disabled; return this; }
    /// <summary>Right-to-left: the chevron sits at the right of the header and points left while closed.</summary>
    /// <param name="rtl">True for right-to-left.</param>
    /// <returns>This expander, for chaining.</returns>
    public Expander RightToLeft(bool rtl = true) { _rtl = rtl; return this; }
    /// <summary>Rejects asynchronous callbacks.</summary>
    [System.ComponentModel.EditorBrowsable(System.ComponentModel.EditorBrowsableState.Never)]
    [Obsolete("This callback must be synchronous. Start async work with cx.Spawn, then apply the result in a separate synchronous Update. If this lambda always throws, cast it to the matching Action<...> delegate.", error: true)]
    public Expander OnOpenChange(Func<bool, Window, App, ValueTask> handler) => throw new NotSupportedException();

    /// <summary>Called when the user opens or closes the section.</summary>
    /// <param name="handler">Runs on the UI thread with the requested state, the window and the app, after a click, Enter or
    /// Space on the header, or an accessibility Expand, Collapse or Click. Uncontrolled, Kit has already applied the state. Not
    /// called while disabled. A later call replaces it.</param>
    /// <returns>This expander, for chaining.</returns>
    public Expander OnOpenChange(Action<bool, Window, App> handler) { _onOpenChange = handler; return this; }

    sealed class ThemeStyles(KitTheme theme)
    {
        public readonly KitTheme Theme = theme;
        public readonly StyleRefinement FocusRing = KitStyle.FocusRing(theme)(new StyleRefinement());
        public readonly StyleRefinement Hover = new StyleRefinement().Bg(KitColor.Fade(theme.Colors.Accent, 0.5f));
    }

    [ThreadStatic] static ThemeStyles? t_styles;

    /// <inheritdoc/>
    public IIntoElement Render(Window window, App cx)
    {
        var t = cx.KitTheme();
        var c = t.Colors;
        var st = KitState.Get(window, _id, () => new OpenState { Open = _defaultOpen });
        bool controlled = _controlledOpen is not null;
        bool open = _controlledOpen ?? st.Open;
        var onOpenChange = _onOpenChange;
        void Set(bool v, Window w, App app)
        {
            if (!controlled) { st.Open = v; w.Refresh(); }
            onOpenChange?.Invoke(v, w, app);
        }

        var chevron = Ui.Div().W(14).FlexShrink0().TextColor(c.MutedForeground).Child(open ? "▾" : _rtl ? "◂" : "▸");
        var text = Ui.Div().Flex().FlexCol().FlexGrow().Gap(Length.Rems(0.125f))
            .Child(Ui.Div().FontWeight(t.Typography.Medium).Child(_title));
        if (_description is not null) text.Child(KitStyle.Muted(Ui.Div(), t).Child(_description));
        if (_rtl) text.ItemsEnd();

        var prefix = GlobalElementId.FromPath(_id).ToString();
        var header = Ui.Div().Pressable(window, cx, new ElementId(prefix + ":trigger"), (_, w, app) => Set(!open, w, app), _disabled)
            .Flex().ItemsCenter().Gap(Length.Rems(0.5f)).Px(Length.Rems(0.75f)).Py(Length.Rems(0.5f)).Rounded(t.Radius.Md)
            .Role(AccessibilityRole.Button).AriaLabel(_title).AriaExpanded(open).AriaDisabled(_disabled);
        if (_rtl) header.FlexRowReverse(); else header.FlexRow();
        header.Child(chevron).Child(text);
        if (_description is not null) header.AriaDescription(_description);
        if (!_disabled)
        {
            header.OnAccessibilityAction(AccessibilityAction.Expand, (w, app) => { if (!open) Set(true, w, app); })
                  .OnAccessibilityAction(AccessibilityAction.Collapse, (w, app) => { if (open) Set(false, w, app); });
            var styles = t_styles is { } cached && ReferenceEquals(cached.Theme, t) ? cached : t_styles = new ThemeStyles(t);
            header.FocusVisible(styles.FocusRing).Hover(styles.Hover);
        }
        else header.Opacity(0.5f).CursorNotAllowed();

        var root = Ui.Div().Flex().FlexCol().Border(1).BorderColor(c.Border).Rounded(t.Radius.Lg).Child(header);
        if (open && _content is { } content)
            root.Child(Ui.Div().Id(new ElementId(prefix + ":content")).Role(AccessibilityRole.Group).AriaLabel(_title)
                .BorderT(1).BorderColor(c.Border).P(Length.Rems(0.75f)).Child(content()));
        return root;
    }
}
