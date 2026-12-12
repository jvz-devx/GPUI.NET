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
    /// <param name="id">Keys the retained open state and the overlay; the trigger's id is derived from it
    /// (<c>id + ":trigger"</c>), so it must be unique within the rendering view.</param>
    /// <param name="value">The selected option's value, owned by the app, or null (or a value no option has) to show the
    /// <see cref="Placeholder"/>.</param>
    public Select(ElementId id, string? value) { _id = id; _value = value; }

    /// <summary>Adds an option.</summary>
    /// <param name="value">Passed to <see cref="OnChange(Action{string, Window, App})"/> and compared (ordinal) with the
    /// selected value; the first option with a matching value is shown as selected.</param>
    /// <param name="label">The text in the list and on the trigger while selected; also matched by typeahead.</param>
    /// <param name="disabled">True to skip the option in keyboard navigation and ignore clicks on it.</param>
    /// <returns>This select, for chaining.</returns>
    public Select Option(string value, string label, bool disabled = false) { _options.Add((value, label, disabled)); return this; }
    /// <summary>Rejects asynchronous callbacks.</summary>
    [System.ComponentModel.EditorBrowsable(System.ComponentModel.EditorBrowsableState.Never)]
    [Obsolete("This callback must be synchronous. Start async work with cx.Spawn, then apply the result in a separate synchronous Update. If this lambda always throws, cast it to the matching Action<...> delegate.", error: true)]
    public Select OnChange(Func<string, Window, App, ValueTask> handler) => throw new NotSupportedException();

    /// <summary>Called with the chosen value.</summary>
    /// <remarks>The selection does not change by itself: store the value and pass it to the next render. The list closes
    /// before the handler runs, and choosing the option that is already selected calls it too.</remarks>
    /// <param name="handler">Runs on the UI thread when an option is clicked or chosen with Enter or Space, with the option's
    /// value, the window and the app. A later call replaces it.</param>
    /// <returns>This select, for chaining.</returns>
    public Select OnChange(Action<string, Window, App> handler) { _onChange = handler; return this; }
    /// <summary>Text shown when no option is selected.</summary>
    /// <param name="text">The placeholder (default "Select…"), also exported as the accessible placeholder.</param>
    /// <returns>This select, for chaining.</returns>
    public Select Placeholder(string text) { _placeholder = text; return this; }
    /// <summary>Trigger width (default 12rem).</summary>
    /// <param name="width">The trigger's width; the open list is at least as wide as the trigger.</param>
    /// <returns>This select, for chaining.</returns>
    public Select Width(Length width) { _width = width; return this; }
    /// <summary>Disables the control.</summary>
    /// <param name="disabled">True to dim the trigger, ignore clicks on it and drop it from the Tab order; false re-enables.</param>
    /// <returns>This select, for chaining.</returns>
    public Select Disabled(bool disabled = true) { _disabled = disabled; return this; }
    /// <summary>Name read by screen readers ("Plan"); the selected option is announced as the value.</summary>
    /// <param name="label">The accessible name of the trigger and of the open list.</param>
    /// <returns>This select, for chaining.</returns>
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
        var trigger = Ui.Div().Pressable(window, cx, new ElementId(GlobalElementId.FromPath(_id) + ":trigger"), (e, w, app) =>
            {
                if (st.Open) { st.Open = false; w.Refresh(); } else Open(w, e.IsKeyboard || e.IsAccessibility);
            }, _disabled)
            .Flex().FlexRow().ItemsCenter().JustifyBetween().Gap(8).H(t.ControlHeight ?? KitStyle.Height(KitSize.Medium)).W(_width).Px(Length.Rems(0.75f))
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
