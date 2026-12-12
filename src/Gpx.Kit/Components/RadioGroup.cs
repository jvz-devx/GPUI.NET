// RadioGroup: one choice out of a few visible options. Roving focus (one tab stop on the checked radio), arrow keys move
// and check (WAI-ARIA radio group practice), Space checks the focused radio, disabled options are skipped. App-owned value.
using Gpx.ComponentKit.Base;

namespace Gpx.ComponentKit;

/// <summary>
/// A group of radio buttons with an app-owned value:
/// <c>Kit.RadioGroup("plan", plan).AriaLabel("Plan").Option("free", "Free").Option("pro", "Pro").OnChange((v, w, cx) =&gt; ...)</c>.
/// Tab enters the group on the checked radio (the first enabled one when none is checked); the arrow keys move to the next or
/// previous enabled radio and check it, wrapping at the ends; Space checks the focused radio.
/// </summary>
public sealed class RadioGroup : IRenderOnce
{
    readonly ElementId _id;
    readonly string? _value;
    readonly List<(string Value, string Label, string? Description, bool Disabled)> _options = [];
    Action<string, Window, App>? _onChange;
    bool _disabled, _horizontal;
    string? _ariaLabel;

    /// <summary>Creates the component; same as the <c>Kit</c> factory (public so copied source from <c>./gx add</c> can build it).</summary>
    /// <param name="id">Id of the group; the radio ids are derived from it (<c>id + ":radio:" + value</c>), so it must be unique
    /// within the rendering view.</param>
    /// <param name="value">The checked option's value, owned by the app, or null (or a value no option has) for none.</param>
    public RadioGroup(ElementId id, string? value) { _id = id; _value = value; }

    /// <summary>Adds a radio button.</summary>
    /// <param name="value">Identifies the option: compared (ordinal) with the group's value and passed to
    /// <see cref="OnChange(Action{string, Window, App})"/>. Values must be unique in one group; a duplicate makes the render throw
    /// <see cref="InvalidOperationException"/> (both radios would claim one focus id).</param>
    /// <param name="label">The visible text, also the radio's accessible name.</param>
    /// <param name="description">Muted helper text under the label, also exported as the accessible description; null for none.</param>
    /// <param name="disabled">True to dim the radio, skip it with the arrow keys and ignore clicks on it.</param>
    /// <returns>This group, for chaining.</returns>
    public RadioGroup Option(string value, string label, string? description = null, bool disabled = false)
    { _options.Add((value, label, description, disabled)); return this; }

    /// <summary>Lays the radios out in a row instead of a column.</summary>
    /// <param name="horizontal">True for a row; false (the default) for a column. Arrow keys work the same either way.</param>
    /// <returns>This group, for chaining.</returns>
    public RadioGroup Horizontal(bool horizontal = true) { _horizontal = horizontal; return this; }
    /// <summary>Disables every radio in the group: dimmed, skipped by Tab, ignores input.</summary>
    /// <param name="disabled">True to disable; false re-enables (options added with <c>disabled: true</c> stay disabled).</param>
    /// <returns>This group, for chaining.</returns>
    public RadioGroup Disabled(bool disabled = true) { _disabled = disabled; return this; }
    /// <summary>Name of the group read by screen readers ("Plan").</summary>
    /// <param name="label">The accessible name of the group.</param>
    /// <returns>This group, for chaining.</returns>
    public RadioGroup AriaLabel(string label) { _ariaLabel = label; return this; }
    /// <summary>Rejects asynchronous callbacks.</summary>
    [System.ComponentModel.EditorBrowsable(System.ComponentModel.EditorBrowsableState.Never)]
    [Obsolete("This callback must be synchronous. Start async work with cx.Spawn, then apply the result in a separate synchronous Update. If this lambda always throws, cast it to the matching Action<...> delegate.", error: true)]
    public RadioGroup OnChange(Func<string, Window, App, ValueTask> handler) => throw new NotSupportedException();

    /// <summary>Called with the value of the radio the user checked.</summary>
    /// <remarks>The group does not change by itself: store the value and pass it to the next render. A click on the checked
    /// radio does not call the handler; arrow keys call it for every radio they move to.</remarks>
    /// <param name="handler">Runs on the UI thread with the option's value, the window and the app. Not called for disabled
    /// options. A later call replaces it.</param>
    /// <returns>This group, for chaining.</returns>
    public RadioGroup OnChange(Action<string, Window, App> handler) { _onChange = handler; return this; }

    // One focus-ring refinement per theme, shared by every radio instead of built per radio per frame. It is handed to
    // elements as it is, so nothing may modify it after the constructor.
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
        var styles = t_styles is { } cached && ReferenceEquals(cached.Theme, t) ? cached : t_styles = new ThemeStyles(t);
        var options = _options.ToArray();
        var onChange = _onChange;
        bool groupDisabled = _disabled;
        var current = _value;
        var group = RovingFocusGroup.Begin(window, cx, _id).Orientation(RovingOrientation.Both);
        group.OnFocusItem((i, w, app) => { if (options[i].Value != current) onChange?.Invoke(options[i].Value, w, app); });
        var root = Ui.Div().Id(_id).Role(AccessibilityRole.Group).Flex().Gap(_horizontal ? Length.Rems(1f) : Length.Rems(0.75f));
        if (_horizontal) root.FlexRow().FlexWrap().ItemsCenter(); else root.FlexCol();
        if (_ariaLabel is not null) root.AriaLabel(_ariaLabel);
        if (groupDisabled) root.AriaDisabled();
        var prefix = GlobalElementId.FromPath(_id).ToString();
        for (int i = 0; i < options.Length; i++)
        {
            var (value, label, description, optionDisabled) = options[i];
            bool disabled = groupDisabled || optionDisabled;
            bool on = value == _value;
            var id = new ElementId(prefix + ":radio:" + value.Replace("~", "~0").Replace(":", "~2"));
            var h = group.Item(id, current: on, disabled: disabled);
            var circle = Ui.Div().Size(Length.Rems(1f)).FlexShrink0().RoundedFull().Border(1).Flex().ItemsCenter().JustifyCenter()
                .BorderColor(on ? c.Primary : c.Input).Bg(c.Background);
            if (on) circle.Child(Ui.Div().Size(Length.Rems(0.5f)).RoundedFull().Bg(c.Primary));
            var radio = Ui.Div().Id(id).TrackFocus(h)
                .Flex().FlexRow().ItemsStart().Gap(Length.Rems(0.5f)).Rounded(t.Radius.Sm).Border(1).BorderColor(Rgba.Transparent)
                .Child(circle)
                .Role(AccessibilityRole.RadioButton).AriaLabel(label).AriaToggled(on).AriaPositionInSet(i + 1, options.Length).AriaDisabled(disabled);
            var text = Ui.Div().Flex().FlexCol().Gap(Length.Rems(0.125f))
                .Child(Ui.Div().FontWeight(t.Typography.Medium).LineHeight(Length.Rems(1f)).Child(label));
            if (description is not null)
            {
                radio.AriaDescription(description);
                text.Child(KitStyle.Muted(Ui.Div(), t).Child(description));
            }
            radio.Child(text);
            if (disabled) radio.Opacity(0.5f).CursorNotAllowed();
            else
            {
                var v = value;
                radio.OnClick((e, w, app) =>
                {
                    // An accessibility press focuses the radio first, like a mouse click does.
                    if (e.IsAccessibility && !h.IsFocused(w)) w.Focus(h);
                    if (!on) onChange?.Invoke(v, w, app);
                });
                radio.FocusVisible(styles.FocusRing);
            }
            root.Child(radio);
        }
        return group.Attach(root);
    }
}
