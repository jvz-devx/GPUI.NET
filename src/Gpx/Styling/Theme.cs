// Typed theme tokens..NET CONVENIENCE: upstream GPUI has no built-in theme system (Zed's themes live
// in Zed's own crates, not in gpui). Themes here are plain immutable records read during Render; switching the active
// theme sets an App global and refreshes all windows, mirroring how a GPUI app would store a theme in a Global.
namespace Gpx.Styling;

/// <summary>Light or dark appearance of a <see cref="Theme"/>.</summary>
public enum ThemeAppearance
{
    /// <summary>Dark text on light surfaces.</summary>
    Light,
    /// <summary>Light text on dark surfaces.</summary>
    Dark,
}

/// <summary>Semantic color tokens of a theme. All colors are straight-alpha sRGB.</summary>
public sealed record ThemeColors
{
    /// <summary>Window/app background.</summary>
    public required Rgba Background { get; init; }
    /// <summary>Default surface (cards, panels) drawn on <see cref="Background"/>.</summary>
    public required Rgba Surface { get; init; }
    /// <summary>Raised surface (popovers, hovered rows).</summary>
    public required Rgba SurfaceRaised { get; init; }
    /// <summary>Hairline borders and separators.</summary>
    public required Rgba Border { get; init; }
    /// <summary>Emphasized borders (inputs, focused containers).</summary>
    public required Rgba BorderStrong { get; init; }
    /// <summary>Primary text.</summary>
    public required Rgba Text { get; init; }
    /// <summary>Secondary/muted text.</summary>
    public required Rgba TextMuted { get; init; }
    /// <summary>Text drawn on top of <see cref="Accent"/>.</summary>
    public required Rgba TextOnAccent { get; init; }
    /// <summary>Accent fill (primary buttons, selection).</summary>
    public required Rgba Accent { get; init; }
    /// <summary>Accent fill while hovered.</summary>
    public required Rgba AccentHover { get; init; }
    /// <summary>Accent fill while pressed.</summary>
    public required Rgba AccentActive { get; init; }
    /// <summary>Focus ring color.</summary>
    public required Rgba Focus { get; init; }
    /// <summary>Destructive/error color.</summary>
    public required Rgba Danger { get; init; }
    /// <summary>Success color.</summary>
    public required Rgba Success { get; init; }
    /// <summary>Warning color.</summary>
    public required Rgba Warning { get; init; }
    /// <summary>Drop shadow color.</summary>
    public required Rgba Shadow { get; init; }
}

/// <summary>Spacing scale tokens (defaults follow the Tailwind/GPUI spacing scale: 1 unit = 0.25rem).</summary>
public sealed record ThemeSpacing
{
    /// <summary>Extra small, default 0.25rem (GPUI p_1).</summary>
    public Length Xs { get; init; } = Length.Rems(0.25f);
    /// <summary>Small, default 0.5rem (GPUI p_2).</summary>
    public Length Sm { get; init; } = Length.Rems(0.5f);
    /// <summary>Medium, default 1rem (GPUI p_4).</summary>
    public Length Md { get; init; } = Length.Rems(1f);
    /// <summary>Large, default 1.5rem (GPUI p_6).</summary>
    public Length Lg { get; init; } = Length.Rems(1.5f);
    /// <summary>Extra large, default 2rem (GPUI p_8).</summary>
    public Length Xl { get; init; } = Length.Rems(2f);
}

/// <summary>Corner radius tokens (defaults follow GPUI's rounded_* scale).</summary>
public sealed record ThemeRadii
{
    /// <summary>Small, default 0.25rem (GPUI rounded_sm).</summary>
    public Length Sm { get; init; } = Length.Rems(0.25f);
    /// <summary>Medium, default 0.375rem (GPUI rounded_md).</summary>
    public Length Md { get; init; } = Length.Rems(0.375f);
    /// <summary>Large, default 0.5rem (GPUI rounded_lg).</summary>
    public Length Lg { get; init; } = Length.Rems(0.5f);
    /// <summary>Pill/circle, default 9999px (GPUI rounded_full).</summary>
    public Length Full { get; init; } = Length.Px(9999);
}

/// <summary>Typography tokens.</summary>
public sealed record ThemeTypography
{
    /// <summary>UI font family (default: the platform UI font).</summary>
    public string FontFamily { get; init; } = Gpx.Font.SystemUi;
    /// <summary>Monospace family for code.</summary>
    public string MonoFamily { get; init; } = "Menlo";
    /// <summary>Small text size, default 0.875rem (GPUI text_sm).</summary>
    public Length SizeSm { get; init; } = Length.Rems(0.875f);
    /// <summary>Body text size, default 1rem (GPUI text_base).</summary>
    public Length SizeBase { get; init; } = Length.Rems(1f);
    /// <summary>Large text size, default 1.125rem (GPUI text_lg).</summary>
    public Length SizeLg { get; init; } = Length.Rems(1.125f);
    /// <summary>Heading size, default 1.5rem (GPUI text_2xl).</summary>
    public Length SizeHeading { get; init; } = Length.Rems(1.5f);
    /// <summary>Body line height as a multiple of the font size (Fraction kind), default 1.5.</summary>
    public Length LineHeight { get; init; } = Length.Fraction(1.5f);
    /// <summary>Body weight.</summary>
    public FontWeight Body { get; init; } = FontWeight.Normal;
    /// <summary>Emphasis/heading weight.</summary>
    public FontWeight Strong { get; init; } = FontWeight.Semibold;
}

/// <summary>
/// A complete set of typed design tokens (.NET convenience; GPUI has no theme type). Immutable: derive variants with
/// <c>with</c> expressions, e.g. <c>Theme.Light with { Colors = Theme.Light.Colors with { Accent = Colors.Rgb(0xE11D48) } }</c>.
/// </summary>
/// <param name="Name">Display name.</param>
/// <param name="Appearance">Light or dark.</param>
/// <param name="Colors">Semantic colors.</param>
/// <param name="Spacing">Spacing scale.</param>
/// <param name="Radii">Corner radii.</param>
/// <param name="Typography">Fonts, sizes, weights.</param>
public sealed record Theme(string Name, ThemeAppearance Appearance, ThemeColors Colors, ThemeSpacing Spacing, ThemeRadii Radii, ThemeTypography Typography)
{
    /// <summary>Built-in light theme.</summary>
    public static Theme Light { get; } = new("Gpx Light", ThemeAppearance.Light, new ThemeColors
    {
        Background = Rgba.FromRgb(0xF4F4F5),
        Surface = Rgba.FromRgb(0xFFFFFF),
        SurfaceRaised = Rgba.FromRgb(0xFAFAFA),
        Border = Rgba.FromRgb(0xE4E4E7),
        BorderStrong = Rgba.FromRgb(0xA1A1AA),
        Text = Rgba.FromRgb(0x18181B),
        TextMuted = Rgba.FromRgb(0x52525B),
        TextOnAccent = Rgba.FromRgb(0xFFFFFF),
        Accent = Rgba.FromRgb(0x2563EB),
        AccentHover = Rgba.FromRgb(0x1D4ED8),
        AccentActive = Rgba.FromRgb(0x1E3A8A),
        Focus = Rgba.FromRgb(0x3B82F6),
        Danger = Rgba.FromRgb(0xDC2626),
        Success = Rgba.FromRgb(0x16A34A),
        Warning = Rgba.FromRgb(0xD97706),
        Shadow = new Rgba(0, 0, 0, 0.12f),
    }, new ThemeSpacing(), new ThemeRadii(), new ThemeTypography());

    /// <summary>Built-in dark theme (same spacing/radii/typography as <see cref="Light"/>, only colors differ).</summary>
    public static Theme Dark { get; } = new("Gpx Dark", ThemeAppearance.Dark, new ThemeColors
    {
        Background = Rgba.FromRgb(0x09090B),
        Surface = Rgba.FromRgb(0x18181B),
        SurfaceRaised = Rgba.FromRgb(0x27272A),
        Border = Rgba.FromRgb(0x3F3F46),
        BorderStrong = Rgba.FromRgb(0x71717A),
        Text = Rgba.FromRgb(0xFAFAFA),
        TextMuted = Rgba.FromRgb(0xA1A1AA),
        TextOnAccent = Rgba.FromRgb(0xFFFFFF),
        Accent = Rgba.FromRgb(0x3B82F6),
        AccentHover = Rgba.FromRgb(0x60A5FA),
        AccentActive = Rgba.FromRgb(0x93C5FD),
        Focus = Rgba.FromRgb(0x60A5FA),
        Danger = Rgba.FromRgb(0xF87171),
        Success = Rgba.FromRgb(0x4ADE80),
        Warning = Rgba.FromRgb(0xFBBF24),
        Shadow = new Rgba(0, 0, 0, 0.5f),
    }, new ThemeSpacing(), new ThemeRadii(), new ThemeTypography());
}

/// <summary>The App global that holds the active theme. Read it with <see cref="ThemeExtensions.Theme(App)"/>.</summary>
public sealed class ActiveTheme
{
    /// <summary>Creates the holder.</summary>
    public ActiveTheme(Theme theme) => Theme = theme;
    /// <summary>The active theme.</summary>
    public Theme Theme { get; internal set; }
}

/// <summary>Runtime theme switching on an <see cref="App"/> (.NET convenience).</summary>
public static class ThemeExtensions
{
    /// <summary>The active theme, or <see cref="Styling.Theme.Light"/> when none was set.</summary>
    /// <param name="cx">The app.</param>
    /// <returns>The theme set as the active theme, or the light theme.</returns>
    public static Theme Theme(this App cx) => cx.TryGlobal<ActiveTheme>()?.Theme ?? Styling.Theme.Light;

    /// <summary>
    /// Makes theme the active theme: updates the <see cref="ActiveTheme"/> global (theme observers run) and refreshes all
    /// windows so their views re-render with the new tokens. Setting the already-active theme does nothing.
    /// </summary>
    public static void SetTheme(this App cx, Theme theme)
    {
        if (cx.TryGlobal<ActiveTheme>() is { } holder)
        {
            if (ReferenceEquals(holder.Theme, theme) || holder.Theme == theme) return;
            cx.UpdateGlobal<ActiveTheme>((g, _) => g.Theme = theme);
        }
        else cx.SetGlobal(new ActiveTheme(theme));
        cx.RefreshWindows();
    }

    /// <summary>Switches between <see cref="Styling.Theme.Light"/> and <see cref="Styling.Theme.Dark"/> (based on the active appearance).</summary>
    public static Theme ToggleTheme(this App cx)
    {
        var next = cx.Theme().Appearance == ThemeAppearance.Dark ? Styling.Theme.Light : Styling.Theme.Dark;
        cx.SetTheme(next);
        return next;
    }

    /// <summary>Rejects asynchronous callbacks.</summary>
    [System.ComponentModel.EditorBrowsable(System.ComponentModel.EditorBrowsableState.Never)]
    [Obsolete(SynchronousCallback.UseSpawn, error: true)]
    public static Subscription ObserveTheme(this App cx, Func<Theme, App, ValueTask> f) => throw new NotSupportedException(SynchronousCallback.UseSpawn);

    /// <summary>Calls f with the new theme every time the active theme changes. Dispose the subscription to stop.</summary>
    public static Subscription ObserveTheme(this App cx, Action<Theme, App> f) => cx.ObserveGlobal<ActiveTheme>(app => f(app.Theme(), app));
}
