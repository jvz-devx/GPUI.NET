// Button (K3). Visual direction after GPUI Kit/shadcn variants (default, secondary, outline, ghost,
// destructive, link) and the desktop design guide (arrow cursor on buttons, visible focus ring, distinct disabled state).
using Gpx.ComponentKit.Base;

namespace Gpx.ComponentKit;

/// <summary>Visual variant of a <see cref="Button"/>.</summary>
public enum ButtonVariant
{
    /// <summary>Filled with the primary color: the main action of a surface.</summary>
    Primary,
    /// <summary>Neutral filled.</summary>
    Secondary,
    /// <summary>Bordered, transparent fill.</summary>
    Outline,
    /// <summary>No border or fill until hovered (toolbars, dense UIs).</summary>
    Ghost,
    /// <summary>Filled with the destructive color.</summary>
    Destructive,
    /// <summary>Text-only, underlined on hover (for URLs; prefer Ghost for commands).</summary>
    Link,
}

/// <summary>
/// A push button: <c>Kit.Button("Save").Primary().Small().OnClick((e, window, cx) =&gt; ...)</c>. Click, Enter or Space activates
/// it while focused. The id defaults to "button:" + label; give same-label buttons in one view distinct ids with <see cref="Id"/>.
/// </summary>
public sealed class Button : IRenderOnce
{
    readonly string _label;
    ElementId? _id;
    ButtonVariant _variant = ButtonVariant.Primary;
    KitSize _size = KitSize.Medium;
    bool _disabled, _fullWidth, _pressed;
    Action<ClickEvent, Window, App>? _onClick;
    IIntoElement? _leading, _trailing;
    int _tabIndex;
    string? _ariaLabel;
    bool? _expanded;

    /// <summary>Creates the component; same as the <c>Kit</c> factory (public so copied source from <c>./gx add</c> can build it).</summary>
    public Button(string label) { _label = label; }

    /// <summary>The element id (default "button:" + label).</summary>
    public Button Id(ElementId id) { _id = id; return this; }
    /// <summary>Sets the variant.</summary>
    public Button Variant(ButtonVariant variant) { _variant = variant; return this; }
    /// <summary>Primary (default) variant.</summary>
    public Button Primary() => Variant(ButtonVariant.Primary);
    /// <summary>Secondary variant.</summary>
    public Button Secondary() => Variant(ButtonVariant.Secondary);
    /// <summary>Outline variant.</summary>
    public Button Outline() => Variant(ButtonVariant.Outline);
    /// <summary>Ghost variant.</summary>
    public Button Ghost() => Variant(ButtonVariant.Ghost);
    /// <summary>Destructive variant.</summary>
    public Button Destructive() => Variant(ButtonVariant.Destructive);
    /// <summary>Link variant.</summary>
    public Button Link() => Variant(ButtonVariant.Link);
    /// <summary>Sets the size.</summary>
    public Button Size(KitSize size) { _size = size; return this; }
    /// <summary>Small size.</summary>
    public Button Small() => Size(KitSize.Small);
    /// <summary>Large size.</summary>
    public Button Large() => Size(KitSize.Large);
    /// <summary>A disabled button ignores input, is skipped by Tab and renders at half opacity.</summary>
    public Button Disabled(bool disabled = true) { _disabled = disabled; return this; }
    /// <summary>Stretches to the parent's width.</summary>
    public Button FullWidth(bool full = true) { _fullWidth = full; return this; }
    /// <summary>Shows the pressed/open look persistently (a trigger whose popup is open).</summary>
    public Button Pressed(bool pressed = true) { _pressed = pressed; return this; }
    /// <summary>An element (icon, glyph) before the label.</summary>
    public Button Leading(IIntoElement element) { _leading = element; return this; }
    /// <summary>An element (chevron, shortcut) after the label.</summary>
    public Button Trailing(IIntoElement element) { _trailing = element; return this; }
    /// <summary>Tab order position (default 0: document order).</summary>
    public Button TabIndex(int index) { _tabIndex = index; return this; }
    /// <summary>Name read by screen readers when the visible label is not enough (icon buttons such as "×"). Default: the label.</summary>
    public Button AriaLabel(string label) { _ariaLabel = label; return this; }
    /// <summary>Reports an expanded/collapsed state to accessibility (a trigger that opens a menu or popover).</summary>
    public Button Expanded(bool expanded) { _expanded = expanded; return this; }
    /// <summary>Rejects asynchronous callbacks.</summary>
    [System.ComponentModel.EditorBrowsable(System.ComponentModel.EditorBrowsableState.Never)]
    [Obsolete("This callback must be synchronous. Start async work with cx.Spawn, then apply the result in a separate synchronous Update. If this lambda always throws, cast it to the matching Action<...> delegate.", error: true)]
    public Button OnClick(Func<ClickEvent, Window, App, ValueTask> handler) => throw new NotSupportedException();

    /// <summary>Called on click or keyboard activation.</summary>
    public Button OnClick(Action<ClickEvent, Window, App> handler) { _onClick = handler; return this; }

    // The id the button's retained press/focus state is keyed by.
    internal ElementId EffectiveId => _id ?? new ElementId("button:" + _label);

    // Colors and state styles that depend only on the theme and the variant. One set per theme is shared by every button,
    // instead of mixing the colors and building hover, pressed and focus-ring refinements per button per frame. The
    // refinements are handed to elements as they are, so nothing may modify them after the constructor.
    sealed class ThemeStyles
    {
        public const int Variants = (int)ButtonVariant.Link + 1;
        public readonly KitTheme Theme;
        public readonly (Rgba Bg, Rgba Fg, Rgba Border, Rgba Hover, Rgba Active)[] Palette = new (Rgba, Rgba, Rgba, Rgba, Rgba)[Variants];
        public readonly StyleRefinement[] Hover = new StyleRefinement[Variants], Active = new StyleRefinement[Variants];
        public readonly StyleRefinement FocusRing;

        public ThemeStyles(KitTheme t)
        {
            Theme = t;
            var c = t.Colors;
            for (int v = 0; v < Variants; v++)
            {
                var p = Palette[v] = (ButtonVariant)v switch
                {
                    ButtonVariant.Secondary => (c.Secondary, c.SecondaryForeground, c.Secondary, KitColor.Mix(c.Secondary, c.Foreground, 0.06f), KitColor.Mix(c.Secondary, c.Foreground, 0.12f)),
                    ButtonVariant.Outline => (Rgba.Transparent, c.Foreground, c.Input, c.Accent, KitColor.Mix(c.Accent, c.Foreground, 0.06f)),
                    ButtonVariant.Ghost => (Rgba.Transparent, c.Foreground, Rgba.Transparent, c.Accent, KitColor.Mix(c.Accent, c.Foreground, 0.06f)),
                    ButtonVariant.Destructive => (c.Destructive, c.DestructiveForeground, c.Destructive, KitColor.Mix(c.Destructive, c.Background, 0.12f), KitColor.Mix(c.Destructive, c.Foreground, 0.15f)),
                    ButtonVariant.Link => (Rgba.Transparent, c.Primary, Rgba.Transparent, Rgba.Transparent, Rgba.Transparent),
                    _ => (c.Primary, c.PrimaryForeground, c.Primary, KitColor.Mix(c.Primary, c.Background, 0.12f), KitColor.Mix(c.Primary, c.Foreground, 0.15f)),
                };
                // A link underlines on hover and has no pressed style; every other variant changes its fill.
                Hover[v] = v == (int)ButtonVariant.Link ? new StyleRefinement().Underline() : new StyleRefinement().Bg(p.Hover);
                Active[v] = new StyleRefinement().Bg(p.Active);
            }
            FocusRing = KitStyle.FocusRing(t)(new StyleRefinement());
        }
    }

    [ThreadStatic] static ThemeStyles? t_styles;

    /// <inheritdoc/>
    public IIntoElement Render(Window window, App cx)
    {
        var t = cx.KitTheme();
        var styles = t_styles is { } cached && ReferenceEquals(cached.Theme, t) ? cached : t_styles = new ThemeStyles(t);
        // An undefined variant value renders as Primary.
        int variant = (uint)_variant < ThemeStyles.Variants ? (int)_variant : (int)ButtonVariant.Primary;
        var (bg, fg, border, _, active) = styles.Palette[variant];
        if (_pressed && !_disabled) bg = active;
        var div = Ui.Div()
            .Pressable(window, cx, EffectiveId, _onClick, _disabled, _tabIndex)
            .Flex().FlexRow().ItemsCenter().JustifyCenter().Gap(Length.Rems(0.5f)).FlexShrink0()
            .H(KitStyle.Height(_size)).Px(_variant == ButtonVariant.Link ? Length.Px(0) : KitStyle.PaddingX(_size))
            .Rounded(t.Radius.Md).Border(1).BorderColor(border).Bg(bg).TextColor(fg)
            .TextSize(t.Typography.Sm).FontWeight(t.Typography.Medium).WhitespaceNowrap()
            .Role(AccessibilityRole.Button).AriaLabel(_ariaLabel ?? _label).AriaDisabled(_disabled);
        if (_expanded is { } expanded) div.AriaExpanded(expanded);
        if (_fullWidth) div.W(Length.Full);
        if (_leading is not null) div.Child(_leading);
        div.Child(_label);
        if (_trailing is not null) div.Child(_trailing);
        if (_disabled) return div.Opacity(0.5f).CursorNotAllowed();
        var state = div.Interactivity;
        state.FocusVisibleStyle = styles.FocusRing;
        state.HoverStyle = styles.Hover[variant];
        if (_variant == ButtonVariant.Link) return div.CursorPointer();
        state.ActiveStyle = styles.Active[variant];
        return div;
    }
}
