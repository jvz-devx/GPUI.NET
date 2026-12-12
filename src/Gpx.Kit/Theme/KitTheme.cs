// Semantic theme layer of Gpx.Kit, derived from typed tokens (Gpx.Styling.Theme).
// .NET convenience: GPUI itself has no theme; GPUI Kit's component layer reads semantic colors from cx.theme(). The token
// names follow the familiar background/foreground/primary/... roles; values are our own.
using Gpx.Styling;

namespace Gpx.ComponentKit;

/// <summary>Semantic color roles used by every Kit component. Straight-alpha sRGB.</summary>
public sealed record KitColors
{
    /// <summary>Window/app background.</summary>
    public required Rgba Background { get; init; }
    /// <summary>Default text on <see cref="Background"/>.</summary>
    public required Rgba Foreground { get; init; }
    /// <summary>Card/panel surface.</summary>
    public required Rgba Card { get; init; }
    /// <summary>Text on <see cref="Card"/>.</summary>
    public required Rgba CardForeground { get; init; }
    /// <summary>Floating surfaces: menus, popovers, dialogs, tooltips' container.</summary>
    public required Rgba Popover { get; init; }
    /// <summary>Text on <see cref="Popover"/>.</summary>
    public required Rgba PopoverForeground { get; init; }
    /// <summary>Principal action / selection emphasis.</summary>
    public required Rgba Primary { get; init; }
    /// <summary>Text on <see cref="Primary"/>.</summary>
    public required Rgba PrimaryForeground { get; init; }
    /// <summary>Secondary (neutral filled) actions.</summary>
    public required Rgba Secondary { get; init; }
    /// <summary>Text on <see cref="Secondary"/>.</summary>
    public required Rgba SecondaryForeground { get; init; }
    /// <summary>Muted fills (tab list background, disabled fills, table header).</summary>
    public required Rgba Muted { get; init; }
    /// <summary>Supporting text: descriptions, placeholders, metadata.</summary>
    public required Rgba MutedForeground { get; init; }
    /// <summary>Hover/highlight fill for ghost buttons, menu items and rows.</summary>
    public required Rgba Accent { get; init; }
    /// <summary>Text on <see cref="Accent"/>.</summary>
    public required Rgba AccentForeground { get; init; }
    /// <summary>Destructive actions and errors.</summary>
    public required Rgba Destructive { get; init; }
    /// <summary>Text on <see cref="Destructive"/>.</summary>
    public required Rgba DestructiveForeground { get; init; }
    /// <summary>Hairline borders and separators.</summary>
    public required Rgba Border { get; init; }
    /// <summary>Border of inputs and other editable or toggleable controls.</summary>
    public required Rgba Input { get; init; }
    /// <summary>Keyboard focus ring.</summary>
    public required Rgba Ring { get; init; }
    /// <summary>Scrim behind modal dialogs.</summary>
    public required Rgba Overlay { get; init; }
    /// <summary>Success status.</summary>
    public required Rgba Success { get; init; }
    /// <summary>Warning status.</summary>
    public required Rgba Warning { get; init; }
}

/// <summary>Corner radius scale (finite tiers; pick one, never an ad-hoc value).</summary>
public sealed record KitRadius
{
    /// <summary>Small controls inside other controls (checkbox box, menu items).</summary>
    public Length Sm { get; init; } = Length.Rems(0.25f);
    /// <summary>Buttons, inputs, tabs.</summary>
    public Length Md { get; init; } = Length.Rems(0.375f);
    /// <summary>Menus, popovers, cards.</summary>
    public Length Lg { get; init; } = Length.Rems(0.5f);
    /// <summary>Dialogs and large surfaces.</summary>
    public Length Xl { get; init; } = Length.Rems(0.75f);
    /// <summary>Pills and circles.</summary>
    public Length Full { get; init; } = Length.Px(9999);
}

/// <summary>Typography tokens used by Kit components.</summary>
public sealed record KitTypography
{
    /// <summary>UI font family.</summary>
    public string FontFamily { get; init; } = Gpx.Font.SystemUi;
    /// <summary>Monospace family (shortcuts, code).</summary>
    public string MonoFamily { get; init; } = "Menlo";
    /// <summary>Extra small (badges, shortcut hints): 0.75rem.</summary>
    public Length Xs { get; init; } = Length.Rems(0.75f);
    /// <summary>Small (most control labels): 0.875rem.</summary>
    public Length Sm { get; init; } = Length.Rems(0.875f);
    /// <summary>Body: 1rem.</summary>
    public Length Base { get; init; } = Length.Rems(1f);
    /// <summary>Large (dialog titles): 1.125rem.</summary>
    public Length Lg { get; init; } = Length.Rems(1.125f);
    /// <summary>Extra large (page titles): 1.5rem.</summary>
    public Length Xl { get; init; } = Length.Rems(1.5f);
    /// <summary>Regular weight.</summary>
    public FontWeight Normal { get; init; } = FontWeight.Normal;
    /// <summary>Medium weight (control labels).</summary>
    public FontWeight Medium { get; init; } = FontWeight.Medium;
    /// <summary>Semibold weight (titles).</summary>
    public FontWeight Semibold { get; init; } = FontWeight.Semibold;
}

/// <summary>
/// The complete semantic theme of Gpx.Kit. Derived from <see cref="Theme"/> with <see cref="FromTheme"/>, so switching
/// the app theme (<c>cx.SetTheme(Theme.Dark)</c>) re-themes every Kit component; customize at runtime with
/// <see cref="KitThemeExtensions.SetKitThemeOverride"/>. Immutable: derive variants with <c>with</c> expressions.
/// </summary>
/// <param name="Name">Display name.</param>
/// <param name="Appearance">Light or dark.</param>
/// <param name="Colors">Semantic colors.</param>
/// <param name="Radius">Radius scale.</param>
/// <param name="Typography">Fonts, sizes, weights.</param>
/// <param name="Spacing">Theme spacing scale.</param>
public sealed record KitTheme(string Name, ThemeAppearance Appearance, KitColors Colors, KitRadius Radius, KitTypography Typography, ThemeSpacing Spacing)
{
    /// <summary>Kit theme derived from built-in light theme.</summary>
    public static KitTheme Light { get; } = FromTheme(Theme.Light);
    /// <summary>Kit theme derived from built-in dark theme.</summary>
    public static KitTheme Dark { get; } = FromTheme(Theme.Dark);

    /// <summary>Duration of overlay entrances and switch transitions. Zero disables them. App.ReduceMotion takes precedence.</summary>
    public TimeSpan MotionDuration { get; init; }

    /// <summary>Optional replacement for the medium control height. Small and large retain their own sizes.</summary>
    public Length? ControlHeight { get; init; }

    /// <summary>Apply a neutral, monochrome palette and rounded controls to the current appearance.
    /// Use with SetKitThemeOverride so light/dark changes still apply. Customize the result with a with-expression.</summary>
    public static KitTheme Neutral(KitTheme source)
    {
        bool dark = source.Appearance == ThemeAppearance.Dark;
        Rgba Tone(uint light, uint night) => Rgba.FromRgb(dark ? night : light);
        var foreground = Tone(0x0a0a0a, 0xfafafa);
        var card = Tone(0xffffff, 0x171717);
        var muted = Tone(0xf5f5f5, 0x262626);
        return source with
        {
            Name = dark ? "Neutral dark" : "Neutral light",
            Colors = source.Colors with
            {
                Background = Tone(0xffffff, 0x0a0a0a), Foreground = foreground,
                Card = card, CardForeground = foreground, Popover = card, PopoverForeground = foreground,
                Primary = Tone(0x171717, 0xe5e5e5), PrimaryForeground = Tone(0xfafafa, 0x171717),
                Secondary = muted, SecondaryForeground = foreground, Muted = muted,
                MutedForeground = Tone(0x737373, 0xa1a1a1), Accent = muted, AccentForeground = foreground,
                Destructive = Tone(0xe7000b, 0xff6467), DestructiveForeground = Tone(0xffffff, 0x171717),
                Border = Tone(0xe5e5e5, 0x303030), Input = Tone(0xe5e5e5, 0x3a3a3a),
                Ring = Tone(0xa1a1a1, 0x737373), Overlay = Rgba.Black.WithAlpha(0.5f),
            },
            Radius = new KitRadius { Sm = Length.Px(4), Md = Length.Px(8), Lg = Length.Px(10), Xl = Length.Px(14) },
            MotionDuration = TimeSpan.FromMilliseconds(180),
        };
    }

    /// <summary>Maps theme tokens onto Kit's semantic roles (missing fills are mixed from theme colors).</summary>
    /// <remarks>Tokens the S theme has no counterpart for keep the Kit defaults: <see cref="KitRadius.Xl"/>,
    /// <see cref="KitTypography.Xs"/> and <see cref="KitTypography.Medium"/>.</remarks>
    /// <param name="t">The S theme to map.</param>
    /// <returns>A new Kit theme named "Kit " + the theme's name, with the theme's appearance and spacing.</returns>
    public static KitTheme FromTheme(Theme t)
    {
        var c = t.Colors;
        bool dark = t.Appearance == ThemeAppearance.Dark;
        var colors = new KitColors
        {
            Background = dark ? c.Background : c.Surface,
            Foreground = c.Text,
            Card = c.Surface,
            CardForeground = c.Text,
            Popover = c.Surface,
            PopoverForeground = c.Text,
            Primary = c.Accent,
            PrimaryForeground = c.TextOnAccent,
            Secondary = KitColor.Mix(c.Surface, c.Text, dark ? 0.12f : 0.06f),
            SecondaryForeground = c.Text,
            Muted = KitColor.Mix(c.Surface, c.Text, dark ? 0.10f : 0.05f),
            MutedForeground = c.TextMuted,
            Accent = KitColor.Mix(c.Surface, c.Text, dark ? 0.14f : 0.07f),
            AccentForeground = c.Text,
            Destructive = c.Danger,
            DestructiveForeground = Rgba.White,
            Border = c.Border,
            Input = KitColor.Mix(c.Border, c.BorderStrong, 0.35f),
            Ring = c.Focus,
            Overlay = new Rgba(0, 0, 0, dark ? 0.6f : 0.4f),
            Success = c.Success,
            Warning = c.Warning,
        };
        var r = t.Radii;
        var radius = new KitRadius { Sm = r.Sm, Md = r.Md, Lg = r.Lg, Full = r.Full };
        var ty = t.Typography;
        var typo = new KitTypography { FontFamily = ty.FontFamily, MonoFamily = ty.MonoFamily, Sm = ty.SizeSm, Base = ty.SizeBase, Lg = ty.SizeLg, Xl = ty.SizeHeading, Normal = ty.Body, Semibold = ty.Strong };
        return new KitTheme("Kit " + t.Name, t.Appearance, colors, radius, typo, t.Spacing);
    }
}

/// <summary>Small color helpers for theme definitions (not for call sites: use semantic tokens there).</summary>
public static class KitColor
{
    /// <summary>Linear mix of a toward b by t (0 = a, 1 = b), alpha included.</summary>
    public static Rgba Mix(Rgba a, Rgba b, float t) =>
        new(a.R + (b.R - a.R) * t, a.G + (b.G - a.G) * t, a.B + (b.B - a.B) * t, a.A + (b.A - a.A) * t);

    /// <summary>The color with its alpha multiplied by factor.</summary>
    public static Rgba Fade(Rgba c, float factor) => c with { A = c.A * factor };
}

/// <summary>Reading and customizing the active Kit theme at runtime.</summary>
public static class KitThemeExtensions
{
    sealed class KitThemeState
    {
        public Theme? Source;
        public KitTheme? Cached;
        public Func<KitTheme, KitTheme>? Override;
        public KitTheme? Explicit;
        // The override applied to Explicit. Components key their per-theme style caches on the theme instance, so the
        // explicit path must return one instance per theme like the derived path does.
        public KitTheme? ExplicitCached;
    }

    /// <summary>
    /// The active Kit theme: <see cref="KitTheme.FromTheme"/> of the app's active S theme (<c>cx.Theme()</c>), with the user
    /// override applied, or the theme set with <see cref="SetKitTheme"/>. Cached until the S theme or the override changes.
    /// </summary>
    /// <param name="cx">The app.</param>
    /// <returns>The cached theme instance; the same instance until the S theme, the override or the explicit theme
    /// changes.</returns>
    /// <exception cref="InvalidOperationException">Called off the UI thread.</exception>
    public static KitTheme KitTheme(this App cx)
    {
        var st = cx.GlobalOrDefault(() => new KitThemeState());
        if (st.Explicit is { } ex) return st.Override is { } o0 ? st.ExplicitCached ??= o0(ex) : ex;
        var src = cx.Theme();
        if (st.Cached is null || !ReferenceEquals(st.Source, src))
        {
            var t = ComponentKit.KitTheme.FromTheme(src);
            st.Cached = st.Override is { } o ? o(t) : t;
            st.Source = src;
        }
        return st.Cached;
    }

    /// <summary>
    /// Sets a runtime customization applied on top of the derived theme, e.g.
    /// <c>cx.SetKitThemeOverride(t =&gt; t with { Colors = t.Colors with { Primary = Colors.Rgb(0xE11D48) } })</c>.
    /// Pass null to remove it. All windows re-render; only paint changes (colors), unless the override changes radii or sizes.
    /// </summary>
    /// <remarks>It also applies on top of a theme set with <see cref="SetKitTheme"/>. <paramref name="customize"/> runs
    /// lazily, the next time <see cref="KitTheme(App)"/> is read, not during this call.</remarks>
    /// <param name="cx">The app.</param>
    /// <param name="customize">Receives the base Kit theme and returns the theme to use, or null to remove the
    /// override.</param>
    /// <exception cref="InvalidOperationException">Called off the UI thread.</exception>
    public static void SetKitThemeOverride(this App cx, Func<KitTheme, KitTheme>? customize)
    {
        var st = cx.GlobalOrDefault(() => new KitThemeState());
        st.Override = customize;
        st.Cached = null;
        st.ExplicitCached = null;
        cx.RefreshWindows();
    }

    /// <summary>Uses an explicit Kit theme instead of deriving it from the S theme (null returns to deriving).</summary>
    /// <remarks>While an explicit theme is set, changing the S theme (including <see cref="SetKitAppearance"/>) does not
    /// change the Kit theme. All windows re-render.</remarks>
    /// <param name="cx">The app.</param>
    /// <param name="theme">The Kit theme to use, or null to derive it from the S theme again.</param>
    /// <exception cref="InvalidOperationException">Called off the UI thread.</exception>
    public static void SetKitTheme(this App cx, KitTheme? theme)
    {
        var st = cx.GlobalOrDefault(() => new KitThemeState());
        st.Explicit = theme;
        st.Cached = null;
        st.ExplicitCached = null;
        cx.RefreshWindows();
    }

    /// <summary>Switches light/dark by changing the active theme (<see cref="Theme.Light"/> / <see cref="Theme.Dark"/>).</summary>
    /// <remarks>It replaces the app's S theme with a built-in one, so a custom S theme is lost, and it changes nothing the
    /// Kit shows while <see cref="SetKitTheme"/> holds an explicit theme. Setting the theme already active changes nothing
    /// visible; otherwise the <see cref="ActiveTheme"/> observers run and all windows re-render.</remarks>
    /// <param name="cx">The app.</param>
    /// <param name="appearance"><see cref="ThemeAppearance.Dark"/> selects <see cref="Theme.Dark"/>; any other value
    /// selects <see cref="Theme.Light"/>.</param>
    /// <exception cref="InvalidOperationException">Called off the UI thread.</exception>
    public static void SetKitAppearance(this App cx, ThemeAppearance appearance)
    {
        var st = cx.GlobalOrDefault(() => new KitThemeState());
        st.Cached = null;
        st.ExplicitCached = null;
        cx.SetTheme(appearance == ThemeAppearance.Dark ? Theme.Dark : Theme.Light);
    }
}
