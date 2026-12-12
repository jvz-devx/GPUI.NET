// Tabs: roving-focus tab list (arrow keys move focus and select, Home/End), app-owned selection,
// selected tab shown by its own surface (design guide: no one-sided selection bars).
using Gpx.ComponentKit.Base;

namespace Gpx.ComponentKit;

/// <summary>
/// Tabs with app-owned selection: <c>Kit.Tabs("settings", selected).Tab("account", "Account").Tab("password", "Password")
/// .OnChange((value, w, cx) =&gt; ...).Content(value =&gt; ...)</c>. Arrow keys move between tabs and select (automatic activation).
/// </summary>
public sealed class Tabs : IRenderOnce
{
    readonly ElementId _id;
    readonly string _selected;
    readonly List<(string Value, string Label, bool Disabled)> _tabs = [];
    Action<string, Window, App>? _onChange;
    Func<string, IIntoElement>? _content;
    KitSize _size = KitSize.Medium;
    bool _fullWidth, _fill;
    string? _ariaLabel;

    /// <summary>Creates the component; same as the <c>Kit</c> factory (public so copied source from <c>./gx add</c> can build it).</summary>
    /// <param name="id">Id of the tab list; the tab, list and panel ids are derived from it, so it must be unique within the
    /// rendering view.</param>
    /// <param name="selected">The selected tab's value, owned by the app (ordinal comparison with each
    /// <see cref="Tab"/> value).</param>
    public Tabs(ElementId id, string selected) { _id = id; _selected = selected; }

    /// <summary>Adds a tab.</summary>
    /// <param name="value">Identifies the tab: compared with the selected value, passed to <see cref="OnChange(Action{string, Window, App})"/>
    /// and <see cref="Content"/>. Values must be unique in one list; a duplicate makes the render throw
    /// <see cref="InvalidOperationException"/> (both tabs would claim one focus id).</param>
    /// <param name="label">The visible and accessible text.</param>
    /// <param name="disabled">True to dim the tab and ignore clicks on it.</param>
    /// <returns>This tab list, for chaining.</returns>
    public Tabs Tab(string value, string label, bool disabled = false) { _tabs.Add((value, label, disabled)); return this; }
    /// <summary>Rejects asynchronous callbacks.</summary>
    [System.ComponentModel.EditorBrowsable(System.ComponentModel.EditorBrowsableState.Never)]
    [Obsolete("This callback must be synchronous. Start async work with cx.Spawn, then apply the result in a separate synchronous Update. If this lambda always throws, cast it to the matching Action<...> delegate.", error: true)]
    public Tabs OnChange(Func<string, Window, App, ValueTask> handler) => throw new NotSupportedException();

    /// <summary>Called with the newly selected value (click, Enter/Space, or arrow keys).</summary>
    /// <remarks>The selection does not change by itself: store the value and pass it as <c>selected</c> next render. A click on
    /// the already selected tab does not call the handler; arrow, Home and End keys call it for every tab they move focus to
    /// (automatic activation).</remarks>
    /// <param name="handler">Runs on the UI thread during event dispatch with the tab's value, the window and the app. A later
    /// call replaces it.</param>
    /// <returns>This tab list, for chaining.</returns>
    public Tabs OnChange(Action<string, Window, App> handler) { _onChange = handler; return this; }
    /// <summary>Renders the panel for the selected value under the tab list.</summary>
    /// <param name="panel">Called once per render with the selected value; its element is placed in the tab panel. Without
    /// a call, no panel is rendered.</param>
    /// <returns>This tab list, for chaining.</returns>
    public Tabs Content(Func<string, IIntoElement> panel) { _content = panel; return this; }
    /// <summary>Tab height scale.</summary>
    /// <param name="size"><see cref="KitSize.Small"/> makes 1.5rem tabs; any other value 1.75rem. Default <see cref="KitSize.Medium"/>.</param>
    /// <returns>This tab list, for chaining.</returns>
    public Tabs Size(KitSize size) { _size = size; return this; }
    /// <summary>Stretch the tab list to the parent's width (tabs share it equally).</summary>
    /// <param name="full">True to stretch; false sizes the list to its tabs.</param>
    /// <returns>This tab list, for chaining.</returns>
    public Tabs FullWidth(bool full = true) { _fullWidth = full; return this; }

    /// <summary>Grows to fill a flex-column parent and gives the panel the remaining height (Flex1, MinH 0), so content such as
    /// <c>DataGrid.Fill()</c> can take the full panel.</summary>
    /// <param name="fill">True to fill; false keeps the content height.</param>
    /// <returns>This tab list, for chaining.</returns>
    public Tabs Fill(bool fill = true) { _fill = fill; return this; }
    /// <summary>Name of the tab list read by screen readers ("Settings sections").</summary>
    /// <param name="label">The accessible name of the tab list.</param>
    /// <returns>This tab list, for chaining.</returns>
    public Tabs AriaLabel(string label) { _ariaLabel = label; return this; }

    // Hover and focus-ring refinements depend only on the theme: one set per theme is shared by every tab instead of built
    // per tab per frame. They are handed to elements as they are, so nothing may modify them after the constructor.
    sealed class ThemeStyles(KitTheme theme)
    {
        public readonly KitTheme Theme = theme;
        public readonly StyleRefinement Hover = new StyleRefinement().TextColor(theme.Colors.Foreground);
        public readonly StyleRefinement FocusRing = KitStyle.FocusRing(theme)(new StyleRefinement());
    }

    [ThreadStatic] static ThemeStyles? t_styles;

    // The selected tab's shadow is the same for every tab list (elements only read it; never modify it).
    static readonly List<BoxShadow> s_selectedShadow = [new BoxShadow(new Rgba(0, 0, 0, 0.08f), new Point(0, 1), 2, 0)];

    /// <inheritdoc/>
    public IIntoElement Render(Window window, App cx)
    {
        var t = cx.KitTheme();
        var c = t.Colors;
        var styles = t_styles is { } cached && ReferenceEquals(cached.Theme, t) ? cached : t_styles = new ThemeStyles(t);
        var group = RovingFocusGroup.Begin(window, cx, _id).Orientation(RovingOrientation.Horizontal);
        var tabs = _tabs.ToArray();
        var onChange = _onChange;
        group.OnFocusItem((i, w, app) => onChange?.Invoke(tabs[i].Value, w, app));
        var prefix = GlobalElementId.FromPath(_id).ToString();
        var list = Ui.Div().Id(new ElementId(prefix + ":list")).Role(AccessibilityRole.TabList).Flex().FlexRow().ItemsCenter().P(3).Gap(2).Rounded(t.Radius.Lg).Bg(c.Muted).TextColor(c.MutedForeground);
        if (_fullWidth) list.W(Length.Full);
        if (_ariaLabel is not null) list.AriaLabel(_ariaLabel);
        string? selectedLabel = null;
        int position = 0;
        foreach (var (value, label, disabled) in tabs)
        {
            position++;
            bool sel = value == _selected;
            var id = new ElementId(prefix + ":tab:" + value.Replace("~", "~0").Replace(":", "~2"));
            var h = group.Item(id, current: sel, disabled: disabled);
            var v = value;
            var trigger = Ui.Div().Id(id).TrackFocus(h)
                .Flex().ItemsCenter().JustifyCenter().Px(Length.Rems(0.75f)).H(_size == KitSize.Small ? Length.Rems(1.5f) : Length.Rems(1.75f))
                .Rounded(t.Radius.Md).Border(1).BorderColor(Rgba.Transparent)
                .TextSize(t.Typography.Sm).FontWeight(t.Typography.Medium).WhitespaceNowrap()
                .Child(label)
                .Role(AccessibilityRole.Tab).AriaLabel(label).AriaSelected(sel).AriaPositionInSet(position, tabs.Length).AriaDisabled(disabled);
            if (sel) selectedLabel = label;
            if (_fullWidth) trigger.Flex1();
            if (sel) trigger.Bg(c.Background).TextColor(c.Foreground).Style.BoxShadows = s_selectedShadow;
            if (disabled) { trigger.Opacity(0.5f).CursorNotAllowed(); }
            else
            {
                trigger.OnClick((_, w, app) => { if (!sel) onChange?.Invoke(v, w, app); });
                if (!sel) trigger.Hover(styles.Hover);
                trigger.FocusVisible(styles.FocusRing);
            }
            list.Child(trigger);
        }
        group.Attach(list);
        var root = Ui.Div().Flex().FlexCol().Gap(Length.Rems(0.5f)).Child(list);
        if (_fill) root.Flex1().MinH(Length.Px(0));
        if (_content is not null)
        {
            var panel = Ui.Div().Id(new ElementId(prefix + ":panel")).Role(AccessibilityRole.TabPanel).AriaLabel(selectedLabel ?? _selected)
                .Flex().FlexCol().Child(_content(_selected));
            if (_fill) panel.Flex1().MinH(Length.Px(0));
            root.Child(panel);
        }
        return root;
    }
}
