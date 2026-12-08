// Small keyboard-operable controls built only on the public element API (GPUI has no built-in widgets; Zed's
// ui crate has Button/Checkbox/Switch with similar behavior — clean-room). Each is an IRenderOnce component: the caller owns
// the state and passes it in every frame, like GPUI's RenderOnce components.
namespace Gpx.Components;

/// <summary>
/// Colors used by the built-in controls. The controls pick them with <see cref="For(App)"/>: an app-level theme set with
/// <see cref="ControlThemeExtensions.SetControlTheme(App, ControlTheme?)"/>, else an explicit <see cref="Current"/>, else colors derived
/// from the app's active <see cref="Gpx.Styling.Theme"/> (<c>cx.SetTheme(..)</c>, which Kit's appearance switch also uses), else <see cref="Light"/>.
/// One appearance switch therefore restyles Kit and these controls together.
/// </summary>
public sealed record ControlTheme(Rgba Accent, Rgba AccentHover, Rgba AccentActive, Rgba Surface, Rgba SurfaceHover, Rgba SurfaceActive,
                                  Rgba Border, Rgba Text, Rgba TextOnAccent, Rgba FocusRing)
{
    /// <summary>The built-in light colors (used when nothing else is set).</summary>
    public static ControlTheme Light { get; } = new(
        Accent: Rgba.FromRgb(0x2f6fed), AccentHover: Rgba.FromRgb(0x2a63d4), AccentActive: Rgba.FromRgb(0x2457bb),
        Surface: Rgba.FromRgb(0xffffff), SurfaceHover: Rgba.FromRgb(0xf1f3f5), SurfaceActive: Rgba.FromRgb(0xe3e7eb),
        Border: Rgba.FromRgb(0xc4cad1), Text: Rgba.FromRgb(0x1d2024), TextOnAccent: Rgba.FromRgb(0xffffff), FocusRing: Rgba.FromRgb(0x5b9bff));

    static ControlTheme? s_override;
    /// <summary>
    /// Process-wide override. Reading it gives the override or <see cref="Light"/>; assigning it makes every app use those colors
    /// (kept for compatibility; prefer <see cref="ControlThemeExtensions.SetControlTheme(App, ControlTheme?)"/> or the app theme).
    /// Assign null to go back to following the app theme.
    /// </summary>
    public static ControlTheme Current { get => s_override ?? Light; set => s_override = value; }

    /// <summary>Control colors from the app theme's tokens (accent, surfaces, strong border, text, focus).</summary>
    public static ControlTheme FromTheme(Gpx.Styling.Theme theme)
    {
        var c = theme.Colors;
        return new(Accent: c.Accent, AccentHover: c.AccentHover, AccentActive: c.AccentActive,
                   Surface: c.Surface, SurfaceHover: c.SurfaceRaised, SurfaceActive: c.Border,
                   Border: c.BorderStrong, Text: c.Text, TextOnAccent: c.TextOnAccent, FocusRing: c.Focus);
    }

    sealed record Derived(Gpx.Styling.Theme Theme, ControlTheme Controls);
    static Derived? s_derived;   // one reference: reads and writes are atomic

    /// <summary>The colors the controls render with in this app (order in the type summary).</summary>
    public static ControlTheme For(App cx)
    {
        if (cx.TryGlobal<AppControlTheme>()?.Theme is { } app) return app;
        if (s_override is { } o) return o;
        if (cx.TryGlobal<Gpx.Styling.ActiveTheme>()?.Theme is not { } theme) return Light;
        if (s_derived is { } d && ReferenceEquals(d.Theme, theme)) return d.Controls;
        var derived = FromTheme(theme);
        s_derived = new Derived(theme, derived);
        return derived;
    }
}

/// <summary>App global holding an app-level <see cref="ControlTheme"/> (set with <see cref="ControlThemeExtensions.SetControlTheme(App, ControlTheme?)"/>).</summary>
public sealed class AppControlTheme
{
    /// <summary>The app-level control colors, or null to follow <see cref="ControlTheme.For(App)"/>'s fallbacks.</summary>
    public ControlTheme? Theme { get; internal set; }
}

/// <summary>App-level control theming.</summary>
public static class ControlThemeExtensions
{
    /// <summary>Uses theme for this app's built-in controls (null: follow the app theme again) and refreshes the windows.</summary>
    public static void SetControlTheme(this App cx, ControlTheme? theme)
    {
        if (cx.TryGlobal<AppControlTheme>() is not null) cx.UpdateGlobal<AppControlTheme>((h, _) => h.Theme = theme);
        else cx.SetGlobal(new AppControlTheme { Theme = theme });
        cx.Refresh();
    }
}

/// <summary>Visual weight of a <see cref="Button"/>.</summary>
public enum ButtonStyle { /** <summary>Accent background.</summary> */ Filled, /** <summary>Border on the surface color.</summary> */ Outlined }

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

    /// <summary>Rejects asynchronous callbacks.</summary>
    [System.ComponentModel.EditorBrowsable(System.ComponentModel.EditorBrowsableState.Never)]
    [Obsolete(SynchronousCallback.UseSpawn, error: true)]
    public Button OnClick(Func<ClickEvent, Window, App, ValueTask> handler) => throw new NotSupportedException(SynchronousCallback.UseSpawn);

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
        var t = ControlTheme.For(cx);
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

    /// <summary>Rejects asynchronous callbacks.</summary>
    [System.ComponentModel.EditorBrowsable(System.ComponentModel.EditorBrowsableState.Never)]
    [Obsolete(SynchronousCallback.UseSpawn, error: true)]
    public Checkbox OnToggle(Func<bool, Window, App, ValueTask> handler) => throw new NotSupportedException(SynchronousCallback.UseSpawn);

    /// <summary>Called with the new value when the user toggles the box.</summary>
    public Checkbox OnToggle(Action<bool, Window, App> handler) { _onToggle = handler; return this; }
    /// <summary>Text shown to the right of the box; clicking it toggles too.</summary>
    public Checkbox Label(string label) { _label = label; return this; }
    /// <summary>A disabled checkbox ignores input and renders dimmed.</summary>
    public Checkbox Disabled(bool disabled = true) { _disabled = disabled; return this; }

    /// <inheritdoc/>
    public IIntoElement Render(Window window, App cx)
    {
        var t = ControlTheme.For(cx);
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

    /// <summary>Rejects asynchronous callbacks.</summary>
    [System.ComponentModel.EditorBrowsable(System.ComponentModel.EditorBrowsableState.Never)]
    [Obsolete(SynchronousCallback.UseSpawn, error: true)]
    public Switch OnToggle(Func<bool, Window, App, ValueTask> handler) => throw new NotSupportedException(SynchronousCallback.UseSpawn);

    /// <summary>Called with the new value when the user toggles the switch.</summary>
    public Switch OnToggle(Action<bool, Window, App> handler) { _onToggle = handler; return this; }
    /// <summary>Text shown to the right of the switch.</summary>
    public Switch Label(string label) { _label = label; return this; }
    /// <summary>A disabled switch ignores input and renders dimmed.</summary>
    public Switch Disabled(bool disabled = true) { _disabled = disabled; return this; }

    /// <inheritdoc/>
    public IIntoElement Render(Window window, App cx)
    {
        var t = ControlTheme.For(cx);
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
