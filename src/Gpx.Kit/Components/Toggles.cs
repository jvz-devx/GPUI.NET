// Checkbox and Switch: app-owned value, click/Enter/Space toggle, focus ring, disabled state.
using Gpx.ComponentKit.Base;
using Gpx.Styling;

namespace Gpx.ComponentKit;

/// <summary>
/// A checkbox: <c>Kit.Checkbox("terms", accepted).Label("Accept terms").OnChange((v, w, cx) =&gt; ...)</c>. The value is
/// app-owned: store it in your view and pass it back next render.
/// </summary>
public sealed class Checkbox : IRenderOnce
{
    readonly ElementId _id;
    readonly bool _checked;
    string? _label, _description, _ariaLabel;
    bool _disabled;
    Action<bool, Window, App>? _onChange;

    /// <summary>Creates the component; same as the <c>Kit</c> factory (public so copied source from <c>./gx add</c> can build it).</summary>
    /// <param name="id">Element id; keys the retained focus state, so it must be unique among the Kit controls of the rendering
    /// view (a duplicate makes the render throw <see cref="InvalidOperationException"/>).</param>
    /// <param name="isChecked">The current value, owned by the app; <see cref="OnChange(Action{bool, Window, App})"/> receives its negation.</param>
    public Checkbox(ElementId id, bool isChecked) { _id = id; _checked = isChecked; }

    /// <summary>Label to the right of the box (clicking it toggles too).</summary>
    /// <param name="label">The visible label; also the accessible name unless <see cref="AriaLabel"/> is set.</param>
    /// <returns>This checkbox, for chaining.</returns>
    public Checkbox Label(string label) { _label = label; return this; }
    /// <summary>Name read by screen readers when the checkbox has no <see cref="Label"/> of its own (its label is a separate element,
    /// as in a table row); takes precedence over <see cref="Label"/> for assistive technology.</summary>
    /// <param name="label">The accessible name.</param>
    /// <returns>This checkbox, for chaining.</returns>
    public Checkbox AriaLabel(string label) { _ariaLabel = label; return this; }
    /// <summary>Muted helper text under the label.</summary>
    /// <param name="text">The helper text; also exported as the accessible description.</param>
    /// <returns>This checkbox, for chaining.</returns>
    public Checkbox Description(string text) { _description = text; return this; }
    /// <summary>Disabled: ignores input, skipped by Tab, dimmed.</summary>
    /// <param name="disabled">True to disable; false re-enables.</param>
    /// <returns>This checkbox, for chaining.</returns>
    public Checkbox Disabled(bool disabled = true) { _disabled = disabled; return this; }
    /// <summary>Rejects asynchronous callbacks.</summary>
    [System.ComponentModel.EditorBrowsable(System.ComponentModel.EditorBrowsableState.Never)]
    [Obsolete("This callback must be synchronous. Start async work with cx.Spawn, then apply the result in a separate synchronous Update. If this lambda always throws, cast it to the matching Action<...> delegate.", error: true)]
    public Checkbox OnChange(Func<bool, Window, App, ValueTask> handler) => throw new NotSupportedException();

    /// <summary>Called with the new value.</summary>
    /// <remarks>The checkbox does not change by itself: store the value the handler receives and pass it to the next render.</remarks>
    /// <param name="handler">Runs on the UI thread when the checkbox is clicked or activated with Enter or Space, with the
    /// negated current value, the window and the app. Not called while disabled. A later call replaces it.</param>
    /// <returns>This checkbox, for chaining.</returns>
    public Checkbox OnChange(Action<bool, Window, App> handler) { _onChange = handler; return this; }

    // One focus-ring refinement per theme, shared by every checkbox instead of built per checkbox per frame. It is handed
    // to elements as it is, so nothing may modify it after the constructor.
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
        var box = Ui.Div().Size(Length.Rems(1f)).FlexShrink0().Rounded(t.Radius.Sm).Border(1)
            .Flex().ItemsCenter().JustifyCenter()
            .BorderColor(_checked ? c.Primary : c.Input).Bg(_checked ? c.Primary : Rgba.Transparent)
            .TextColor(c.PrimaryForeground).TextSize(t.Typography.Xs).LineHeight(Length.Rems(1f));
        if (_checked) box.Child("✓");
        var row = Ui.Div().Toggle(window, cx, _id, _checked, _onChange, _disabled)
            .Flex().FlexRow().ItemsStart().Gap(Length.Rems(0.5f)).Rounded(t.Radius.Sm).Border(1).BorderColor(Rgba.Transparent)
            .Child(box)
            .Role(AccessibilityRole.CheckBox).AriaToggled(_checked).AriaDisabled(_disabled);
        if ((_ariaLabel ?? _label) is { } name) row.AriaLabel(name);
        if (_description is not null) row.AriaDescription(_description);
        if (_label is not null || _description is not null)
        {
            var text = Ui.Div().Flex().FlexCol().Gap(Length.Rems(0.125f));
            if (_label is not null) text.Child(Ui.Div().FontWeight(t.Typography.Medium).LineHeight(Length.Rems(1f)).Child(_label));
            if (_description is not null) text.Child(KitStyle.Muted(Ui.Div(), t).Child(_description));
            row.Child(text);
        }
        if (_disabled) return row.Opacity(0.5f).CursorNotAllowed();
        var styles = t_styles is { } cached && ReferenceEquals(cached.Theme, t) ? cached : t_styles = new ThemeStyles(t);
        return row.FocusVisible(styles.FocusRing);
    }
}

/// <summary>
/// An on/off switch: <c>Kit.Switch("wifi", on).Label("Wi-Fi").OnChange((v, w, cx) =&gt; ...)</c>. App-owned value.
/// </summary>
public sealed class Switch : IRenderOnce
{
    readonly ElementId _id;
    readonly bool _on;
    string? _label, _ariaLabel;
    bool _disabled;
    KitSize _size = KitSize.Medium;
    Action<bool, Window, App>? _onChange;

    /// <summary>Creates the component; same as the <c>Kit</c> factory (public so copied source from <c>./gx add</c> can build it).</summary>
    /// <param name="id">Element id; keys the retained focus state, so it must be unique among the Kit controls of the rendering
    /// view (a duplicate makes the render throw <see cref="InvalidOperationException"/>).</param>
    /// <param name="on">The current value, owned by the app; <see cref="OnChange(Action{bool, Window, App})"/> receives its negation.</param>
    public Switch(ElementId id, bool on) { _id = id; _on = on; }

    /// <summary>Label to the right of the switch.</summary>
    /// <param name="label">The visible label; also the accessible name unless <see cref="AriaLabel"/> is set.</param>
    /// <returns>This switch, for chaining.</returns>
    public Switch Label(string label) { _label = label; return this; }
    /// <summary>Name read by screen readers when the switch has no <see cref="Label"/> of its own (a settings row whose label is a
    /// separate element); takes precedence over <see cref="Label"/> for assistive technology.</summary>
    /// <param name="label">The accessible name.</param>
    /// <returns>This switch, for chaining.</returns>
    public Switch AriaLabel(string label) { _ariaLabel = label; return this; }
    /// <summary>Disabled: ignores input, skipped by Tab, dimmed.</summary>
    /// <param name="disabled">True to disable; false re-enables.</param>
    /// <returns>This switch, for chaining.</returns>
    public Switch Disabled(bool disabled = true) { _disabled = disabled; return this; }
    /// <summary>Small or medium (large renders as medium).</summary>
    /// <param name="size"><see cref="KitSize.Small"/> draws a 28×16 px track; any other value a 36×20 px track. Default
    /// <see cref="KitSize.Medium"/>.</param>
    /// <returns>This switch, for chaining.</returns>
    public Switch Size(KitSize size) { _size = size; return this; }
    /// <summary>Rejects asynchronous callbacks.</summary>
    [System.ComponentModel.EditorBrowsable(System.ComponentModel.EditorBrowsableState.Never)]
    [Obsolete("This callback must be synchronous. Start async work with cx.Spawn, then apply the result in a separate synchronous Update. If this lambda always throws, cast it to the matching Action<...> delegate.", error: true)]
    public Switch OnChange(Func<bool, Window, App, ValueTask> handler) => throw new NotSupportedException();

    /// <summary>Called with the new value.</summary>
    /// <remarks>The switch does not change by itself: store the value the handler receives and pass it to the next render.</remarks>
    /// <param name="handler">Runs on the UI thread when the switch is clicked or activated with Enter or Space, with the negated
    /// current value, the window and the app. Not called while disabled. A later call replaces it.</param>
    /// <returns>This switch, for chaining.</returns>
    public Switch OnChange(Action<bool, Window, App> handler) { _onChange = handler; return this; }

    // The knob shadow is the same for every switch: one shared list instead of a list and two arrays per switch per
    // frame. Elements only read it; never modify it.
    static readonly List<BoxShadow> s_knobShadow = [new BoxShadow(new Rgba(0, 0, 0, 0.2f), new Point(0, 1), 2, 0)];

    /// <inheritdoc/>
    public IIntoElement Render(Window window, App cx)
    {
        var t = cx.KitTheme();
        var c = t.Colors;
        float h = _size == KitSize.Small ? 16 : 20, w = _size == KitSize.Small ? 28 : 36;
        var track = Ui.Div().W(w).H(h).FlexShrink0().RoundedFull().Relative().Border(1).BorderColor(Rgba.Transparent);
        var thumb = Ui.Div().Absolute().Top(1).Size(h - 4).RoundedFull();
        thumb.Style.BoxShadows = s_knobShadow;
        track.Child(thumb);
        Div Position(Div d, float amount)
        {
            thumb.Left(1 + (w - h) * amount).Bg(KitColor.Mix(c.Background, c.PrimaryForeground, amount));
            return d.Bg(KitColor.Mix(c.Input, c.Primary, amount));
        }
        float target = _on ? 1 : 0;
        IIntoElement visual;
        if (t.MotionDuration > TimeSpan.Zero && !cx.ReduceMotion)
        {
            // A critically damped spring starts at the initial value and reverses from the current position.
            float speed = 7 / Math.Clamp((float)t.MotionDuration.TotalSeconds, 0.01f, 10f);
            var motion = new SpringAnimation(new SpringConfig(speed * speed, 2 * speed, 1)) { Target = target, Epsilon = 0.01f };
            visual = track.WithSpring("thumb", motion, Position);
        }
        else visual = Position(track, target);
        var onChange = _onChange; bool on = _on;
        var row = Ui.Div().Pressable(window, cx, _id, onChange is null ? null : (_, w2, app) => onChange(!on, w2, app), out var focus, _disabled)
            .Flex().FlexRow().ItemsCenter().Gap(t.Spacing.Sm).Child(visual)
            .Role(AccessibilityRole.Switch).AriaToggled(_on).AriaDisabled(_disabled);
        if ((_ariaLabel ?? _label) is { } name) row.AriaLabel(name);
        if (_label is not null) row.Child(Ui.Div().FontWeight(t.Typography.Medium).Child(_label));
        if (_disabled) return row.Opacity(0.5f).CursorNotAllowed();
        // The ring goes around the track, not the label: read the row's focus state during render (focus changes re-render).
        if (focus.IsFocused(window) && window.LastInputWasKeyboard) track.Apply(KitStyle.FocusRing(t));
        return row;
    }
}
