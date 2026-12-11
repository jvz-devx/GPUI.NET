// Select: trigger showing the selected option + listbox popup (Kit overlay, ListNavigator with
// typeahead, check mark on the selected option). App-owned value.
using Gpx.ComponentKit.Base;

namespace Gpx.ComponentKit;

/// <summary>
/// A single-choice dropdown: <c>Kit.Select("theme", value).Option("light", "Light").Option("dark", "Dark").OnChange((v, w, cx) =&gt; ...)</c>.
/// Enter/Space/Down open it with the selected option highlighted; arrows, Home/End and typing move; Enter chooses; Escape closes.
/// </summary>
public sealed class Select : IRenderOnce
{
    readonly ElementId _id;
    readonly string? _value;
    readonly List<(string Value, string Label, bool Disabled)> _options = [];
    Action<string, Window, App>? _onChange;
    string _placeholder = "Select…";
    Length _width = Length.Rems(12);
    bool _disabled;
    string? _ariaLabel;

    /// <summary>Creates the component; same as the <c>Kit</c> factory (public so copied source from <c>./gx add</c> can build it).</summary>
    public Select(ElementId id, string? value) { _id = id; _value = value; }

    /// <summary>Adds an option.</summary>
    public Select Option(string value, string label, bool disabled = false) { _options.Add((value, label, disabled)); return this; }
    /// <summary>Rejects asynchronous callbacks.</summary>
    [System.ComponentModel.EditorBrowsable(System.ComponentModel.EditorBrowsableState.Never)]
    [Obsolete("This callback must be synchronous. Start async work with cx.Spawn, then apply the result in a separate synchronous Update. If this lambda always throws, cast it to the matching Action<...> delegate.", error: true)]
    public Select OnChange(Func<string, Window, App, ValueTask> handler) => throw new NotSupportedException();

    /// <summary>Called with the chosen value.</summary>
    public Select OnChange(Action<string, Window, App> handler) { _onChange = handler; return this; }
    /// <summary>Text shown when no option is selected.</summary>
    public Select Placeholder(string text) { _placeholder = text; return this; }
    /// <summary>Trigger width (default 12rem).</summary>
    public Select Width(Length width) { _width = width; return this; }
    /// <summary>Disables the control.</summary>
    public Select Disabled(bool disabled = true) { _disabled = disabled; return this; }
    /// <summary>Name read by screen readers ("Plan"); the selected option is announced as the value.</summary>
    public Select AriaLabel(string label) { _ariaLabel = label; return this; }

    // One focus-ring refinement per theme, shared by every select trigger instead of built per select per frame. It is
    // handed to elements as it is, so nothing may modify it after the constructor.
    sealed class ThemeStyles(KitTheme theme)
    {
        public readonly KitTheme Theme = theme;
        public readonly StyleRefinement FocusRing = KitStyle.FocusRing(theme)(new StyleRefinement());
    }

    [ThreadStatic] static ThemeStyles? t_styles;

    /// <inheritdoc/>
    public IIntoElement Render(Window window, App cx)
    {
        var t = cx.KitTheme();
        var c = t.Colors;
        var st = KitState.Get(window, _id, () => new MenuState());
        var options = _options.ToArray();
        var onChange = _onChange;
        var value = _value;
        int selectedIx = -1;
        for (int i = 0; i < options.Length; i++)
            if (options[i].Value == value) { selectedIx = i; break; }
        var label = selectedIx >= 0 ? options[selectedIx].Label : _placeholder;
        var disabled = _disabled;
        void Open(Window w, bool byKeyboard)
        {
            st.Open = true; st.ByKeyboard = false; st.ReturnFocus = w.FocusedHandle;
            st.Nav.Count = options.Length; st.Nav.IsDisabled = i => options[i].Disabled; st.Nav.Label = i => options[i].Label;
            st.Nav.ResetTypeahead();
            st.Nav.Highlighted = selectedIx >= 0 ? selectedIx : (byKeyboard ? st.Nav.First() : -1);
            w.Refresh();
        }
        var trigger = Ui.Div().Pressable(window, cx, new ElementId(_id.ToString() + ":trigger"), (e, w, app) =>
            {
                if (st.Open) { st.Open = false; w.Refresh(); } else Open(w, e.IsKeyboard || e.IsAccessibility);
            }, _disabled)
            .Flex().FlexRow().ItemsCenter().JustifyBetween().Gap(8).H(KitStyle.Height(KitSize.Medium)).W(_width).Px(Length.Rems(0.75f))
            .Rounded(t.Radius.Md).Border(1).BorderColor(c.Input).TextSize(t.Typography.Sm).WhitespaceNowrap()
            .TextColor(selectedIx >= 0 ? c.Foreground : c.MutedForeground)
            .Child(Ui.Div().Child(label))
            .Child(Ui.Div().TextColor(c.MutedForeground).TextSize(Length.Rems(0.625f)).Child("▾"))
            .Role(AccessibilityRole.ComboBox).AriaValue(selectedIx >= 0 ? label : "").AriaExpanded(st.Open).AriaDisabled(_disabled)
            .OnKeyDown((e, w, app) =>
            {
                // A disabled trigger keeps its focus handle (a press still focuses it), so Down/Up must check the flag too.
                if (disabled || st.Open || e.Keystroke.Modifiers.Any || e.Keystroke.Key is not ("down" or "up")) return;
                app.StopPropagation();
                Open(w, true);
            });
        if (_ariaLabel is not null) trigger.AriaLabel(_ariaLabel);
        if (selectedIx < 0) trigger.AriaPlaceholder(_placeholder);
        if (_disabled) trigger.Opacity(0.5f).CursorNotAllowed();
        else
        {
            var styles = t_styles is { } cached && ReferenceEquals(cached.Theme, t) ? cached : t_styles = new ThemeStyles(t);
            trigger.FocusVisible(styles.FocusRing);
        }
        if (st.Open)
        {
            var items = options.Select((o, i) =>
                Kit.MenuItem(o.Label).Checked(i == selectedIx).Disabled(o.Disabled).OnSelect((w, app) => onChange?.Invoke(o.Value, w, app))).ToArray();
            var id = _id;
            var ariaLabel = _ariaLabel;
            OverlayRequest? req = null;
            req = Overlays.Request(window, new OverlayRequest
            {
                Key = id,
                Anchor = st.Anchor,
                Build = (w, app) => new FocusScope(new ElementId(id.ToString() + ":scope"),
                    MenuPanel.Build(w, app, id, items, st, req!.Index, (w2, _) => { st.Open = false; w2.Refresh(); },
                        p => st.Anchor.Bounds?.Contains(p) == true, st.Anchor.Bounds is { } b ? Length.Px(b.Width) : null, listbox: true, ariaLabel: ariaLabel))
                    .AutoFocus().Restore(),
            });
        }
        return trigger.AnchoredBy(st.Anchor);
    }
}
