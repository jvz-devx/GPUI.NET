// Owner: agent C. Small keyboard-operable controls built only on the public element API (GPUI has no built-in widgets; Zed's
// ui crate has Button/Checkbox/Switch with similar behavior — clean-room). Each is an IRenderOnce component: the caller owns
// the state and passes it in every frame, like GPUI's RenderOnce components.
namespace Gpx.Components;

/// <summary>Colors used by the built-in controls. Replace <see cref="Current"/> to theme them.</summary>
public sealed record ControlTheme(Rgba Accent, Rgba AccentHover, Rgba AccentActive, Rgba Surface, Rgba SurfaceHover, Rgba SurfaceActive,
                                  Rgba Border, Rgba Text, Rgba TextOnAccent, Rgba FocusRing)
{
    /// <summary>The theme the controls render with.</summary>
    public static ControlTheme Current { get; set; } = new(
        Accent: Rgba.FromRgb(0x2f6fed), AccentHover: Rgba.FromRgb(0x2a63d4), AccentActive: Rgba.FromRgb(0x2457bb),
        Surface: Rgba.FromRgb(0xffffff), SurfaceHover: Rgba.FromRgb(0xf1f3f5), SurfaceActive: Rgba.FromRgb(0xe3e7eb),
        Border: Rgba.FromRgb(0xc4cad1), Text: Rgba.FromRgb(0x1d2024), TextOnAccent: Rgba.FromRgb(0xffffff), FocusRing: Rgba.FromRgb(0x5b9bff));
}

/// <summary>Visual weight of a <see cref="Button"/>.</summary>
public enum ButtonStyle { Filled, Outlined }

/// <summary>
/// A push button. Clicking it, or pressing Enter/Space while it has keyboard focus, calls the click handler.
/// <code>new Button("save", "Save").OnClick((e, w, cx) => Save())</code>
/// The id must be unique among siblings; it keeps the pressed/focus state between frames.
/// </summary>
public sealed class Button(ElementId id, string label) : IRenderOnce
{
    Action<ClickEvent, Window, App>? _onClick;
    bool _disabled;
    ButtonStyle _style = ButtonStyle.Filled;
    int? _tabIndex;

    /// <summary>Called on mouse click (down and up on the button) or keyboard activation (Enter/Space).</summary>
    public Button OnClick(Action<ClickEvent, Window, App> handler) { _onClick = handler; return this; }
    /// <summary>A disabled button ignores clicks, is skipped by Tab and renders dimmed.</summary>
    public Button Disabled(bool disabled = true) { _disabled = disabled; return this; }
    /// <summary>Filled (accent background) or outlined.</summary>
    public Button Style(ButtonStyle style) { _style = style; return this; }
    /// <summary>Tab order position (default 0: document order).</summary>
    public Button TabIndex(int index) { _tabIndex = index; return this; }

    /// <inheritdoc/>
    public IIntoElement Render(Window window, App cx)
    {
        var t = ControlTheme.Current;
        bool filled = _style == ButtonStyle.Filled;
        var div = Ui.Div().Id(id)
            .Flex().FlexRow().ItemsCenter().JustifyCenter()
            .Px(12).Py(5).RoundedMd().Border(1)
            .BorderColor(filled ? t.Accent : t.Border)
            .Bg(filled ? t.Accent : t.Surface)
            .TextColor(filled ? t.TextOnAccent : t.Text)
            .Role(AccessibilityRole.Button).AriaLabel(label).AriaDisabled(_disabled)
            .Child(label);
        if (_disabled) return div.Opacity(0.45f).CursorNotAllowed();
        div.TabIndex(_tabIndex ?? 0)
            .CursorPointer()
            .Hover(s => s.Bg(filled ? t.AccentHover : t.SurfaceHover))
            .Active(s => s.Bg(filled ? t.AccentActive : t.SurfaceActive))
            .FocusVisible(s => s.Border(2).BorderColor(t.FocusRing));
        if (_onClick is { } click) div.OnClick(click);
        return div;
    }
}

/// <summary>
/// A checkbox with an optional label. The caller owns the checked state:
/// <code>new Checkbox("agree", agreed).Label("I agree").OnToggle((value, w, cx) => ...)</code>
/// Click, Enter or Space toggles it.
/// </summary>
public sealed class Checkbox(ElementId id, bool isChecked) : IRenderOnce
{
    Action<bool, Window, App>? _onToggle;
    string? _label;
    bool _disabled;

    /// <summary>Called with the new value when the user toggles the box.</summary>
    public Checkbox OnToggle(Action<bool, Window, App> handler) { _onToggle = handler; return this; }
    /// <summary>Text shown to the right of the box; clicking it toggles too.</summary>
    public Checkbox Label(string label) { _label = label; return this; }
    /// <summary>A disabled checkbox ignores input and renders dimmed.</summary>
    public Checkbox Disabled(bool disabled = true) { _disabled = disabled; return this; }

    /// <inheritdoc/>
    public IIntoElement Render(Window window, App cx)
    {
        var t = ControlTheme.Current;
        var box = Ui.Div().Size(16).RoundedMd().Border(1)
            .Flex().ItemsCenter().JustifyCenter()
            .BorderColor(isChecked ? t.Accent : t.Border)
            .Bg(isChecked ? t.Accent : t.Surface)
            .TextColor(t.TextOnAccent).TextSm();
        if (isChecked) box.Child("✓");
        var row = Ui.Div().Id(id).Flex().FlexRow().ItemsCenter().Gap(6).TextColor(t.Text).Child(box)
            .Role(AccessibilityRole.CheckBox).AriaToggled(isChecked).AriaDisabled(_disabled);
        if (_label is not null) row.AriaLabel(_label);
        if (_label is not null) row.Child(_label);
        if (_disabled) return row.Opacity(0.45f).CursorNotAllowed();
        row.TabIndex(0).CursorPointer()
            .FocusVisible(s => s.Border(1).BorderColor(t.FocusRing).RoundedMd());
        if (_onToggle is { } toggle) row.OnClick((e, w, app) => toggle(!isChecked, w, app));
        return row;
    }
}

/// <summary>
/// An on/off switch. The caller owns the state: <c>new Switch("wifi", on).OnToggle((v, w, cx) => ...)</c>.
/// Click, Enter or Space toggles it.
/// </summary>
public sealed class Switch(ElementId id, bool isOn) : IRenderOnce
{
    Action<bool, Window, App>? _onToggle;
    string? _label;
    bool _disabled;

    /// <summary>Called with the new value when the user toggles the switch.</summary>
    public Switch OnToggle(Action<bool, Window, App> handler) { _onToggle = handler; return this; }
    /// <summary>Text shown to the right of the switch.</summary>
    public Switch Label(string label) { _label = label; return this; }
    /// <summary>A disabled switch ignores input and renders dimmed.</summary>
    public Switch Disabled(bool disabled = true) { _disabled = disabled; return this; }

    /// <inheritdoc/>
    public IIntoElement Render(Window window, App cx)
    {
        var t = ControlTheme.Current;
        var knob = Ui.Div().Size(14).RoundedFull().Bg(t.Surface);
        var track = Ui.Div().W(30).H(18).RoundedFull().P(2).Flex().FlexRow().ItemsCenter()
            .Bg(isOn ? t.Accent : t.Border);
        if (isOn) track.JustifyEnd(); else track.JustifyStart();
        track.Child(knob);
        var row = Ui.Div().Id(id).Flex().FlexRow().ItemsCenter().Gap(6).TextColor(t.Text).Child(track)
            .Role(AccessibilityRole.Switch).AriaToggled(isOn).AriaDisabled(_disabled);
        if (_label is not null) row.AriaLabel(_label);
        if (_label is not null) row.Child(_label);
        if (_disabled) return row.Opacity(0.45f).CursorNotAllowed();
        row.TabIndex(0).CursorPointer()
            .FocusVisible(s => s.Border(1).BorderColor(t.FocusRing).RoundedFull());
        if (_onToggle is { } toggle) row.OnClick((e, w, app) => toggle(!isOn, w, app));
        return row;
    }
}
