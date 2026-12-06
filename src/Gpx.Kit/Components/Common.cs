// Owner: agent K. Shared styling helpers for Kit components (all values come from the active KitTheme).
using Gpx.ComponentKit.Base;

namespace Gpx.ComponentKit;

/// <summary>Control size scale.</summary>
public enum KitSize
{
    /// <summary>Compact (2rem high).</summary>
    Small,
    /// <summary>Default (2.25rem high).</summary>
    Medium,
    /// <summary>Large (2.5rem high).</summary>
    Large,
}

/// <summary>Reusable style presets of the Kit look. Public so apps can style their own parts consistently.</summary>
public static class KitStyle
{
    /// <summary>Control height for a size.</summary>
    public static Length Height(KitSize size) => size switch { KitSize.Small => Length.Rems(2f), KitSize.Large => Length.Rems(2.5f), _ => Length.Rems(2.25f) };

    /// <summary>Horizontal padding for a size.</summary>
    public static Length PaddingX(KitSize size) => size switch { KitSize.Small => Length.Rems(0.75f), KitSize.Large => Length.Rems(1.5f), _ => Length.Rems(1f) };

    /// <summary>The keyboard focus ring: ring-colored border plus a 3px translucent halo (paint only; no layout change).</summary>
    public static Func<StyleRefinement, StyleRefinement> FocusRing(KitTheme t)
        => s => s.BorderColor(t.Colors.Ring).Shadow(new BoxShadow(KitColor.Fade(t.Colors.Ring, 0.45f), Point.Zero, 0, 3));

    /// <summary>Popover surface: popover fill, border, large radius, medium shadow, small padding.</summary>
    public static Div PopoverSurface(Div d, KitTheme t) => d
        .Bg(t.Colors.Popover).TextColor(t.Colors.PopoverForeground)
        .Border(1).BorderColor(t.Colors.Border).Rounded(t.Radius.Lg)
        .Shadow(new BoxShadow(new Rgba(0, 0, 0, t.Appearance == Gpx.Styling.ThemeAppearance.Dark ? 0.5f : 0.12f), new Point(0, 4), 12, 0));

    /// <summary>Muted secondary text.</summary>
    public static Div Muted(Div d, KitTheme t) => d.TextColor(t.Colors.MutedForeground).TextSize(t.Typography.Sm);

    /// <summary>A text element.</summary>
    public static Div Label(string text) => Ui.Div().Child(text);
}
