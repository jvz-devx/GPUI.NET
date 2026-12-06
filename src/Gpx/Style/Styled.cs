// Tailwind-like fluent style methods (GPUI: Styled trait, gpui/src/styled.rs). Generated list; spacing scale in rems
// (1 unit = 0.25rem: P4 = 1rem). Methods return the same type so chains keep their concrete element type.
// Produced by agent B's generator script; keep the method list consistent when editing by hand.
namespace Gpx;

/// <summary>Elements (and StyleRefinement itself) whose style can be set with the fluent extension methods.</summary>
public interface IStyled
{
    /// <summary>The style refinement the fluent methods write into.</summary>
    StyleRefinement Style { get; }
}

/// <summary>Fluent style setters for any <see cref="IStyled"/> (GPUI: Styled).</summary>
public static class StyledExtensions
{
    /// <summary>Sets PaddingTop, PaddingRight, PaddingBottom, PaddingLeft.</summary>
    public static T P<T>(this T e, Length v) where T : IStyled { var s = e.Style; s.PaddingTop = v; s.PaddingRight = v; s.PaddingBottom = v; s.PaddingLeft = v; return e; }
    /// <summary>Sets PaddingTop, PaddingRight, PaddingBottom, PaddingLeft to 0.</summary>
    public static T P0<T>(this T e) where T : IStyled { var s = e.Style; s.PaddingTop = Length.Rems(0f); s.PaddingRight = Length.Rems(0f); s.PaddingBottom = Length.Rems(0f); s.PaddingLeft = Length.Rems(0f); return e; }
    /// <summary>Sets PaddingTop, PaddingRight, PaddingBottom, PaddingLeft to 0.125rem (2px at a 16px rem).</summary>
    public static T P0p5<T>(this T e) where T : IStyled { var s = e.Style; s.PaddingTop = Length.Rems(0.125f); s.PaddingRight = Length.Rems(0.125f); s.PaddingBottom = Length.Rems(0.125f); s.PaddingLeft = Length.Rems(0.125f); return e; }
    /// <summary>Sets PaddingTop, PaddingRight, PaddingBottom, PaddingLeft to 0.25rem (4px at a 16px rem).</summary>
    public static T P1<T>(this T e) where T : IStyled { var s = e.Style; s.PaddingTop = Length.Rems(0.25f); s.PaddingRight = Length.Rems(0.25f); s.PaddingBottom = Length.Rems(0.25f); s.PaddingLeft = Length.Rems(0.25f); return e; }
    /// <summary>Sets PaddingTop, PaddingRight, PaddingBottom, PaddingLeft to 0.375rem (6px at a 16px rem).</summary>
    public static T P1p5<T>(this T e) where T : IStyled { var s = e.Style; s.PaddingTop = Length.Rems(0.375f); s.PaddingRight = Length.Rems(0.375f); s.PaddingBottom = Length.Rems(0.375f); s.PaddingLeft = Length.Rems(0.375f); return e; }
    /// <summary>Sets PaddingTop, PaddingRight, PaddingBottom, PaddingLeft to 0.5rem (8px at a 16px rem).</summary>
    public static T P2<T>(this T e) where T : IStyled { var s = e.Style; s.PaddingTop = Length.Rems(0.5f); s.PaddingRight = Length.Rems(0.5f); s.PaddingBottom = Length.Rems(0.5f); s.PaddingLeft = Length.Rems(0.5f); return e; }
    /// <summary>Sets PaddingTop, PaddingRight, PaddingBottom, PaddingLeft to 0.625rem (10px at a 16px rem).</summary>
    public static T P2p5<T>(this T e) where T : IStyled { var s = e.Style; s.PaddingTop = Length.Rems(0.625f); s.PaddingRight = Length.Rems(0.625f); s.PaddingBottom = Length.Rems(0.625f); s.PaddingLeft = Length.Rems(0.625f); return e; }
    /// <summary>Sets PaddingTop, PaddingRight, PaddingBottom, PaddingLeft to 0.75rem (12px at a 16px rem).</summary>
    public static T P3<T>(this T e) where T : IStyled { var s = e.Style; s.PaddingTop = Length.Rems(0.75f); s.PaddingRight = Length.Rems(0.75f); s.PaddingBottom = Length.Rems(0.75f); s.PaddingLeft = Length.Rems(0.75f); return e; }
    /// <summary>Sets PaddingTop, PaddingRight, PaddingBottom, PaddingLeft to 0.875rem (14px at a 16px rem).</summary>
    public static T P3p5<T>(this T e) where T : IStyled { var s = e.Style; s.PaddingTop = Length.Rems(0.875f); s.PaddingRight = Length.Rems(0.875f); s.PaddingBottom = Length.Rems(0.875f); s.PaddingLeft = Length.Rems(0.875f); return e; }
    /// <summary>Sets PaddingTop, PaddingRight, PaddingBottom, PaddingLeft to 1rem (16px at a 16px rem).</summary>
    public static T P4<T>(this T e) where T : IStyled { var s = e.Style; s.PaddingTop = Length.Rems(1f); s.PaddingRight = Length.Rems(1f); s.PaddingBottom = Length.Rems(1f); s.PaddingLeft = Length.Rems(1f); return e; }
    /// <summary>Sets PaddingTop, PaddingRight, PaddingBottom, PaddingLeft to 1.25rem (20px at a 16px rem).</summary>
    public static T P5<T>(this T e) where T : IStyled { var s = e.Style; s.PaddingTop = Length.Rems(1.25f); s.PaddingRight = Length.Rems(1.25f); s.PaddingBottom = Length.Rems(1.25f); s.PaddingLeft = Length.Rems(1.25f); return e; }
    /// <summary>Sets PaddingTop, PaddingRight, PaddingBottom, PaddingLeft to 1.5rem (24px at a 16px rem).</summary>
    public static T P6<T>(this T e) where T : IStyled { var s = e.Style; s.PaddingTop = Length.Rems(1.5f); s.PaddingRight = Length.Rems(1.5f); s.PaddingBottom = Length.Rems(1.5f); s.PaddingLeft = Length.Rems(1.5f); return e; }
    /// <summary>Sets PaddingTop, PaddingRight, PaddingBottom, PaddingLeft to 1.75rem (28px at a 16px rem).</summary>
    public static T P7<T>(this T e) where T : IStyled { var s = e.Style; s.PaddingTop = Length.Rems(1.75f); s.PaddingRight = Length.Rems(1.75f); s.PaddingBottom = Length.Rems(1.75f); s.PaddingLeft = Length.Rems(1.75f); return e; }
    /// <summary>Sets PaddingTop, PaddingRight, PaddingBottom, PaddingLeft to 2rem (32px at a 16px rem).</summary>
    public static T P8<T>(this T e) where T : IStyled { var s = e.Style; s.PaddingTop = Length.Rems(2f); s.PaddingRight = Length.Rems(2f); s.PaddingBottom = Length.Rems(2f); s.PaddingLeft = Length.Rems(2f); return e; }
    /// <summary>Sets PaddingTop, PaddingRight, PaddingBottom, PaddingLeft to 2.25rem (36px at a 16px rem).</summary>
    public static T P9<T>(this T e) where T : IStyled { var s = e.Style; s.PaddingTop = Length.Rems(2.25f); s.PaddingRight = Length.Rems(2.25f); s.PaddingBottom = Length.Rems(2.25f); s.PaddingLeft = Length.Rems(2.25f); return e; }
    /// <summary>Sets PaddingTop, PaddingRight, PaddingBottom, PaddingLeft to 2.5rem (40px at a 16px rem).</summary>
    public static T P10<T>(this T e) where T : IStyled { var s = e.Style; s.PaddingTop = Length.Rems(2.5f); s.PaddingRight = Length.Rems(2.5f); s.PaddingBottom = Length.Rems(2.5f); s.PaddingLeft = Length.Rems(2.5f); return e; }
    /// <summary>Sets PaddingTop, PaddingRight, PaddingBottom, PaddingLeft to 2.75rem (44px at a 16px rem).</summary>
    public static T P11<T>(this T e) where T : IStyled { var s = e.Style; s.PaddingTop = Length.Rems(2.75f); s.PaddingRight = Length.Rems(2.75f); s.PaddingBottom = Length.Rems(2.75f); s.PaddingLeft = Length.Rems(2.75f); return e; }
    /// <summary>Sets PaddingTop, PaddingRight, PaddingBottom, PaddingLeft to 3rem (48px at a 16px rem).</summary>
    public static T P12<T>(this T e) where T : IStyled { var s = e.Style; s.PaddingTop = Length.Rems(3f); s.PaddingRight = Length.Rems(3f); s.PaddingBottom = Length.Rems(3f); s.PaddingLeft = Length.Rems(3f); return e; }
    /// <summary>Sets PaddingTop, PaddingRight, PaddingBottom, PaddingLeft to 4rem (64px at a 16px rem).</summary>
    public static T P16<T>(this T e) where T : IStyled { var s = e.Style; s.PaddingTop = Length.Rems(4f); s.PaddingRight = Length.Rems(4f); s.PaddingBottom = Length.Rems(4f); s.PaddingLeft = Length.Rems(4f); return e; }
    /// <summary>Sets PaddingTop, PaddingRight, PaddingBottom, PaddingLeft to 5rem (80px at a 16px rem).</summary>
    public static T P20<T>(this T e) where T : IStyled { var s = e.Style; s.PaddingTop = Length.Rems(5f); s.PaddingRight = Length.Rems(5f); s.PaddingBottom = Length.Rems(5f); s.PaddingLeft = Length.Rems(5f); return e; }
    /// <summary>Sets PaddingTop, PaddingRight, PaddingBottom, PaddingLeft to 6rem (96px at a 16px rem).</summary>
    public static T P24<T>(this T e) where T : IStyled { var s = e.Style; s.PaddingTop = Length.Rems(6f); s.PaddingRight = Length.Rems(6f); s.PaddingBottom = Length.Rems(6f); s.PaddingLeft = Length.Rems(6f); return e; }
    /// <summary>Sets PaddingTop, PaddingRight, PaddingBottom, PaddingLeft to 8rem (128px at a 16px rem).</summary>
    public static T P32<T>(this T e) where T : IStyled { var s = e.Style; s.PaddingTop = Length.Rems(8f); s.PaddingRight = Length.Rems(8f); s.PaddingBottom = Length.Rems(8f); s.PaddingLeft = Length.Rems(8f); return e; }
    /// <summary>Sets PaddingTop, PaddingRight, PaddingBottom, PaddingLeft to 10rem (160px at a 16px rem).</summary>
    public static T P40<T>(this T e) where T : IStyled { var s = e.Style; s.PaddingTop = Length.Rems(10f); s.PaddingRight = Length.Rems(10f); s.PaddingBottom = Length.Rems(10f); s.PaddingLeft = Length.Rems(10f); return e; }
    /// <summary>Sets PaddingTop, PaddingRight, PaddingBottom, PaddingLeft to 12rem (192px at a 16px rem).</summary>
    public static T P48<T>(this T e) where T : IStyled { var s = e.Style; s.PaddingTop = Length.Rems(12f); s.PaddingRight = Length.Rems(12f); s.PaddingBottom = Length.Rems(12f); s.PaddingLeft = Length.Rems(12f); return e; }
    /// <summary>Sets PaddingTop, PaddingRight, PaddingBottom, PaddingLeft to 14rem (224px at a 16px rem).</summary>
    public static T P56<T>(this T e) where T : IStyled { var s = e.Style; s.PaddingTop = Length.Rems(14f); s.PaddingRight = Length.Rems(14f); s.PaddingBottom = Length.Rems(14f); s.PaddingLeft = Length.Rems(14f); return e; }
    /// <summary>Sets PaddingTop, PaddingRight, PaddingBottom, PaddingLeft to 16rem (256px at a 16px rem).</summary>
    public static T P64<T>(this T e) where T : IStyled { var s = e.Style; s.PaddingTop = Length.Rems(16f); s.PaddingRight = Length.Rems(16f); s.PaddingBottom = Length.Rems(16f); s.PaddingLeft = Length.Rems(16f); return e; }
    /// <summary>Sets PaddingTop, PaddingRight, PaddingBottom, PaddingLeft to 18rem (288px at a 16px rem).</summary>
    public static T P72<T>(this T e) where T : IStyled { var s = e.Style; s.PaddingTop = Length.Rems(18f); s.PaddingRight = Length.Rems(18f); s.PaddingBottom = Length.Rems(18f); s.PaddingLeft = Length.Rems(18f); return e; }
    /// <summary>Sets PaddingTop, PaddingRight, PaddingBottom, PaddingLeft to 20rem (320px at a 16px rem).</summary>
    public static T P80<T>(this T e) where T : IStyled { var s = e.Style; s.PaddingTop = Length.Rems(20f); s.PaddingRight = Length.Rems(20f); s.PaddingBottom = Length.Rems(20f); s.PaddingLeft = Length.Rems(20f); return e; }
    /// <summary>Sets PaddingTop, PaddingRight, PaddingBottom, PaddingLeft to 24rem (384px at a 16px rem).</summary>
    public static T P96<T>(this T e) where T : IStyled { var s = e.Style; s.PaddingTop = Length.Rems(24f); s.PaddingRight = Length.Rems(24f); s.PaddingBottom = Length.Rems(24f); s.PaddingLeft = Length.Rems(24f); return e; }
    /// <summary>Sets PaddingTop, PaddingRight, PaddingBottom, PaddingLeft to 1px.</summary>
    public static T PPx1<T>(this T e) where T : IStyled { var s = e.Style; s.PaddingTop = Length.Px(1); s.PaddingRight = Length.Px(1); s.PaddingBottom = Length.Px(1); s.PaddingLeft = Length.Px(1); return e; }
    /// <summary>Sets PaddingLeft, PaddingRight.</summary>
    public static T Px<T>(this T e, Length v) where T : IStyled { var s = e.Style; s.PaddingLeft = v; s.PaddingRight = v; return e; }
    /// <summary>Sets PaddingLeft, PaddingRight to 0.</summary>
    public static T Px0<T>(this T e) where T : IStyled { var s = e.Style; s.PaddingLeft = Length.Rems(0f); s.PaddingRight = Length.Rems(0f); return e; }
    /// <summary>Sets PaddingLeft, PaddingRight to 0.125rem (2px at a 16px rem).</summary>
    public static T Px0p5<T>(this T e) where T : IStyled { var s = e.Style; s.PaddingLeft = Length.Rems(0.125f); s.PaddingRight = Length.Rems(0.125f); return e; }
    /// <summary>Sets PaddingLeft, PaddingRight to 0.25rem (4px at a 16px rem).</summary>
    public static T Px1<T>(this T e) where T : IStyled { var s = e.Style; s.PaddingLeft = Length.Rems(0.25f); s.PaddingRight = Length.Rems(0.25f); return e; }
    /// <summary>Sets PaddingLeft, PaddingRight to 0.375rem (6px at a 16px rem).</summary>
    public static T Px1p5<T>(this T e) where T : IStyled { var s = e.Style; s.PaddingLeft = Length.Rems(0.375f); s.PaddingRight = Length.Rems(0.375f); return e; }
    /// <summary>Sets PaddingLeft, PaddingRight to 0.5rem (8px at a 16px rem).</summary>
    public static T Px2<T>(this T e) where T : IStyled { var s = e.Style; s.PaddingLeft = Length.Rems(0.5f); s.PaddingRight = Length.Rems(0.5f); return e; }
    /// <summary>Sets PaddingLeft, PaddingRight to 0.625rem (10px at a 16px rem).</summary>
    public static T Px2p5<T>(this T e) where T : IStyled { var s = e.Style; s.PaddingLeft = Length.Rems(0.625f); s.PaddingRight = Length.Rems(0.625f); return e; }
    /// <summary>Sets PaddingLeft, PaddingRight to 0.75rem (12px at a 16px rem).</summary>
    public static T Px3<T>(this T e) where T : IStyled { var s = e.Style; s.PaddingLeft = Length.Rems(0.75f); s.PaddingRight = Length.Rems(0.75f); return e; }
    /// <summary>Sets PaddingLeft, PaddingRight to 0.875rem (14px at a 16px rem).</summary>
    public static T Px3p5<T>(this T e) where T : IStyled { var s = e.Style; s.PaddingLeft = Length.Rems(0.875f); s.PaddingRight = Length.Rems(0.875f); return e; }
    /// <summary>Sets PaddingLeft, PaddingRight to 1rem (16px at a 16px rem).</summary>
    public static T Px4<T>(this T e) where T : IStyled { var s = e.Style; s.PaddingLeft = Length.Rems(1f); s.PaddingRight = Length.Rems(1f); return e; }
    /// <summary>Sets PaddingLeft, PaddingRight to 1.25rem (20px at a 16px rem).</summary>
    public static T Px5<T>(this T e) where T : IStyled { var s = e.Style; s.PaddingLeft = Length.Rems(1.25f); s.PaddingRight = Length.Rems(1.25f); return e; }
    /// <summary>Sets PaddingLeft, PaddingRight to 1.5rem (24px at a 16px rem).</summary>
    public static T Px6<T>(this T e) where T : IStyled { var s = e.Style; s.PaddingLeft = Length.Rems(1.5f); s.PaddingRight = Length.Rems(1.5f); return e; }
    /// <summary>Sets PaddingLeft, PaddingRight to 1.75rem (28px at a 16px rem).</summary>
    public static T Px7<T>(this T e) where T : IStyled { var s = e.Style; s.PaddingLeft = Length.Rems(1.75f); s.PaddingRight = Length.Rems(1.75f); return e; }
    /// <summary>Sets PaddingLeft, PaddingRight to 2rem (32px at a 16px rem).</summary>
    public static T Px8<T>(this T e) where T : IStyled { var s = e.Style; s.PaddingLeft = Length.Rems(2f); s.PaddingRight = Length.Rems(2f); return e; }
    /// <summary>Sets PaddingLeft, PaddingRight to 2.25rem (36px at a 16px rem).</summary>
    public static T Px9<T>(this T e) where T : IStyled { var s = e.Style; s.PaddingLeft = Length.Rems(2.25f); s.PaddingRight = Length.Rems(2.25f); return e; }
    /// <summary>Sets PaddingLeft, PaddingRight to 2.5rem (40px at a 16px rem).</summary>
    public static T Px10<T>(this T e) where T : IStyled { var s = e.Style; s.PaddingLeft = Length.Rems(2.5f); s.PaddingRight = Length.Rems(2.5f); return e; }
    /// <summary>Sets PaddingLeft, PaddingRight to 2.75rem (44px at a 16px rem).</summary>
    public static T Px11<T>(this T e) where T : IStyled { var s = e.Style; s.PaddingLeft = Length.Rems(2.75f); s.PaddingRight = Length.Rems(2.75f); return e; }
    /// <summary>Sets PaddingLeft, PaddingRight to 3rem (48px at a 16px rem).</summary>
    public static T Px12<T>(this T e) where T : IStyled { var s = e.Style; s.PaddingLeft = Length.Rems(3f); s.PaddingRight = Length.Rems(3f); return e; }
    /// <summary>Sets PaddingLeft, PaddingRight to 4rem (64px at a 16px rem).</summary>
    public static T Px16<T>(this T e) where T : IStyled { var s = e.Style; s.PaddingLeft = Length.Rems(4f); s.PaddingRight = Length.Rems(4f); return e; }
    /// <summary>Sets PaddingLeft, PaddingRight to 5rem (80px at a 16px rem).</summary>
    public static T Px20<T>(this T e) where T : IStyled { var s = e.Style; s.PaddingLeft = Length.Rems(5f); s.PaddingRight = Length.Rems(5f); return e; }
    /// <summary>Sets PaddingLeft, PaddingRight to 6rem (96px at a 16px rem).</summary>
    public static T Px24<T>(this T e) where T : IStyled { var s = e.Style; s.PaddingLeft = Length.Rems(6f); s.PaddingRight = Length.Rems(6f); return e; }
    /// <summary>Sets PaddingLeft, PaddingRight to 8rem (128px at a 16px rem).</summary>
    public static T Px32<T>(this T e) where T : IStyled { var s = e.Style; s.PaddingLeft = Length.Rems(8f); s.PaddingRight = Length.Rems(8f); return e; }
    /// <summary>Sets PaddingLeft, PaddingRight to 10rem (160px at a 16px rem).</summary>
    public static T Px40<T>(this T e) where T : IStyled { var s = e.Style; s.PaddingLeft = Length.Rems(10f); s.PaddingRight = Length.Rems(10f); return e; }
    /// <summary>Sets PaddingLeft, PaddingRight to 12rem (192px at a 16px rem).</summary>
    public static T Px48<T>(this T e) where T : IStyled { var s = e.Style; s.PaddingLeft = Length.Rems(12f); s.PaddingRight = Length.Rems(12f); return e; }
    /// <summary>Sets PaddingLeft, PaddingRight to 14rem (224px at a 16px rem).</summary>
    public static T Px56<T>(this T e) where T : IStyled { var s = e.Style; s.PaddingLeft = Length.Rems(14f); s.PaddingRight = Length.Rems(14f); return e; }
    /// <summary>Sets PaddingLeft, PaddingRight to 16rem (256px at a 16px rem).</summary>
    public static T Px64<T>(this T e) where T : IStyled { var s = e.Style; s.PaddingLeft = Length.Rems(16f); s.PaddingRight = Length.Rems(16f); return e; }
    /// <summary>Sets PaddingLeft, PaddingRight to 18rem (288px at a 16px rem).</summary>
    public static T Px72<T>(this T e) where T : IStyled { var s = e.Style; s.PaddingLeft = Length.Rems(18f); s.PaddingRight = Length.Rems(18f); return e; }
    /// <summary>Sets PaddingLeft, PaddingRight to 20rem (320px at a 16px rem).</summary>
    public static T Px80<T>(this T e) where T : IStyled { var s = e.Style; s.PaddingLeft = Length.Rems(20f); s.PaddingRight = Length.Rems(20f); return e; }
    /// <summary>Sets PaddingLeft, PaddingRight to 24rem (384px at a 16px rem).</summary>
    public static T Px96<T>(this T e) where T : IStyled { var s = e.Style; s.PaddingLeft = Length.Rems(24f); s.PaddingRight = Length.Rems(24f); return e; }
    /// <summary>Sets PaddingLeft, PaddingRight to 1px.</summary>
    public static T PxPx1<T>(this T e) where T : IStyled { var s = e.Style; s.PaddingLeft = Length.Px(1); s.PaddingRight = Length.Px(1); return e; }
    /// <summary>Sets PaddingTop, PaddingBottom.</summary>
    public static T Py<T>(this T e, Length v) where T : IStyled { var s = e.Style; s.PaddingTop = v; s.PaddingBottom = v; return e; }
    /// <summary>Sets PaddingTop, PaddingBottom to 0.</summary>
    public static T Py0<T>(this T e) where T : IStyled { var s = e.Style; s.PaddingTop = Length.Rems(0f); s.PaddingBottom = Length.Rems(0f); return e; }
    /// <summary>Sets PaddingTop, PaddingBottom to 0.125rem (2px at a 16px rem).</summary>
    public static T Py0p5<T>(this T e) where T : IStyled { var s = e.Style; s.PaddingTop = Length.Rems(0.125f); s.PaddingBottom = Length.Rems(0.125f); return e; }
    /// <summary>Sets PaddingTop, PaddingBottom to 0.25rem (4px at a 16px rem).</summary>
    public static T Py1<T>(this T e) where T : IStyled { var s = e.Style; s.PaddingTop = Length.Rems(0.25f); s.PaddingBottom = Length.Rems(0.25f); return e; }
    /// <summary>Sets PaddingTop, PaddingBottom to 0.375rem (6px at a 16px rem).</summary>
    public static T Py1p5<T>(this T e) where T : IStyled { var s = e.Style; s.PaddingTop = Length.Rems(0.375f); s.PaddingBottom = Length.Rems(0.375f); return e; }
    /// <summary>Sets PaddingTop, PaddingBottom to 0.5rem (8px at a 16px rem).</summary>
    public static T Py2<T>(this T e) where T : IStyled { var s = e.Style; s.PaddingTop = Length.Rems(0.5f); s.PaddingBottom = Length.Rems(0.5f); return e; }
    /// <summary>Sets PaddingTop, PaddingBottom to 0.625rem (10px at a 16px rem).</summary>
    public static T Py2p5<T>(this T e) where T : IStyled { var s = e.Style; s.PaddingTop = Length.Rems(0.625f); s.PaddingBottom = Length.Rems(0.625f); return e; }
    /// <summary>Sets PaddingTop, PaddingBottom to 0.75rem (12px at a 16px rem).</summary>
    public static T Py3<T>(this T e) where T : IStyled { var s = e.Style; s.PaddingTop = Length.Rems(0.75f); s.PaddingBottom = Length.Rems(0.75f); return e; }
    /// <summary>Sets PaddingTop, PaddingBottom to 0.875rem (14px at a 16px rem).</summary>
    public static T Py3p5<T>(this T e) where T : IStyled { var s = e.Style; s.PaddingTop = Length.Rems(0.875f); s.PaddingBottom = Length.Rems(0.875f); return e; }
    /// <summary>Sets PaddingTop, PaddingBottom to 1rem (16px at a 16px rem).</summary>
    public static T Py4<T>(this T e) where T : IStyled { var s = e.Style; s.PaddingTop = Length.Rems(1f); s.PaddingBottom = Length.Rems(1f); return e; }
    /// <summary>Sets PaddingTop, PaddingBottom to 1.25rem (20px at a 16px rem).</summary>
    public static T Py5<T>(this T e) where T : IStyled { var s = e.Style; s.PaddingTop = Length.Rems(1.25f); s.PaddingBottom = Length.Rems(1.25f); return e; }
    /// <summary>Sets PaddingTop, PaddingBottom to 1.5rem (24px at a 16px rem).</summary>
    public static T Py6<T>(this T e) where T : IStyled { var s = e.Style; s.PaddingTop = Length.Rems(1.5f); s.PaddingBottom = Length.Rems(1.5f); return e; }
    /// <summary>Sets PaddingTop, PaddingBottom to 1.75rem (28px at a 16px rem).</summary>
    public static T Py7<T>(this T e) where T : IStyled { var s = e.Style; s.PaddingTop = Length.Rems(1.75f); s.PaddingBottom = Length.Rems(1.75f); return e; }
    /// <summary>Sets PaddingTop, PaddingBottom to 2rem (32px at a 16px rem).</summary>
    public static T Py8<T>(this T e) where T : IStyled { var s = e.Style; s.PaddingTop = Length.Rems(2f); s.PaddingBottom = Length.Rems(2f); return e; }
    /// <summary>Sets PaddingTop, PaddingBottom to 2.25rem (36px at a 16px rem).</summary>
    public static T Py9<T>(this T e) where T : IStyled { var s = e.Style; s.PaddingTop = Length.Rems(2.25f); s.PaddingBottom = Length.Rems(2.25f); return e; }
    /// <summary>Sets PaddingTop, PaddingBottom to 2.5rem (40px at a 16px rem).</summary>
    public static T Py10<T>(this T e) where T : IStyled { var s = e.Style; s.PaddingTop = Length.Rems(2.5f); s.PaddingBottom = Length.Rems(2.5f); return e; }
    /// <summary>Sets PaddingTop, PaddingBottom to 2.75rem (44px at a 16px rem).</summary>
    public static T Py11<T>(this T e) where T : IStyled { var s = e.Style; s.PaddingTop = Length.Rems(2.75f); s.PaddingBottom = Length.Rems(2.75f); return e; }
    /// <summary>Sets PaddingTop, PaddingBottom to 3rem (48px at a 16px rem).</summary>
    public static T Py12<T>(this T e) where T : IStyled { var s = e.Style; s.PaddingTop = Length.Rems(3f); s.PaddingBottom = Length.Rems(3f); return e; }
    /// <summary>Sets PaddingTop, PaddingBottom to 4rem (64px at a 16px rem).</summary>
    public static T Py16<T>(this T e) where T : IStyled { var s = e.Style; s.PaddingTop = Length.Rems(4f); s.PaddingBottom = Length.Rems(4f); return e; }
    /// <summary>Sets PaddingTop, PaddingBottom to 5rem (80px at a 16px rem).</summary>
    public static T Py20<T>(this T e) where T : IStyled { var s = e.Style; s.PaddingTop = Length.Rems(5f); s.PaddingBottom = Length.Rems(5f); return e; }
    /// <summary>Sets PaddingTop, PaddingBottom to 6rem (96px at a 16px rem).</summary>
    public static T Py24<T>(this T e) where T : IStyled { var s = e.Style; s.PaddingTop = Length.Rems(6f); s.PaddingBottom = Length.Rems(6f); return e; }
    /// <summary>Sets PaddingTop, PaddingBottom to 8rem (128px at a 16px rem).</summary>
    public static T Py32<T>(this T e) where T : IStyled { var s = e.Style; s.PaddingTop = Length.Rems(8f); s.PaddingBottom = Length.Rems(8f); return e; }
    /// <summary>Sets PaddingTop, PaddingBottom to 10rem (160px at a 16px rem).</summary>
    public static T Py40<T>(this T e) where T : IStyled { var s = e.Style; s.PaddingTop = Length.Rems(10f); s.PaddingBottom = Length.Rems(10f); return e; }
    /// <summary>Sets PaddingTop, PaddingBottom to 12rem (192px at a 16px rem).</summary>
    public static T Py48<T>(this T e) where T : IStyled { var s = e.Style; s.PaddingTop = Length.Rems(12f); s.PaddingBottom = Length.Rems(12f); return e; }
    /// <summary>Sets PaddingTop, PaddingBottom to 14rem (224px at a 16px rem).</summary>
    public static T Py56<T>(this T e) where T : IStyled { var s = e.Style; s.PaddingTop = Length.Rems(14f); s.PaddingBottom = Length.Rems(14f); return e; }
    /// <summary>Sets PaddingTop, PaddingBottom to 16rem (256px at a 16px rem).</summary>
    public static T Py64<T>(this T e) where T : IStyled { var s = e.Style; s.PaddingTop = Length.Rems(16f); s.PaddingBottom = Length.Rems(16f); return e; }
    /// <summary>Sets PaddingTop, PaddingBottom to 18rem (288px at a 16px rem).</summary>
    public static T Py72<T>(this T e) where T : IStyled { var s = e.Style; s.PaddingTop = Length.Rems(18f); s.PaddingBottom = Length.Rems(18f); return e; }
    /// <summary>Sets PaddingTop, PaddingBottom to 20rem (320px at a 16px rem).</summary>
    public static T Py80<T>(this T e) where T : IStyled { var s = e.Style; s.PaddingTop = Length.Rems(20f); s.PaddingBottom = Length.Rems(20f); return e; }
    /// <summary>Sets PaddingTop, PaddingBottom to 24rem (384px at a 16px rem).</summary>
    public static T Py96<T>(this T e) where T : IStyled { var s = e.Style; s.PaddingTop = Length.Rems(24f); s.PaddingBottom = Length.Rems(24f); return e; }
    /// <summary>Sets PaddingTop, PaddingBottom to 1px.</summary>
    public static T PyPx1<T>(this T e) where T : IStyled { var s = e.Style; s.PaddingTop = Length.Px(1); s.PaddingBottom = Length.Px(1); return e; }
    /// <summary>Sets PaddingTop.</summary>
    public static T Pt<T>(this T e, Length v) where T : IStyled { var s = e.Style; s.PaddingTop = v; return e; }
    /// <summary>Sets PaddingTop to 0.</summary>
    public static T Pt0<T>(this T e) where T : IStyled { var s = e.Style; s.PaddingTop = Length.Rems(0f); return e; }
    /// <summary>Sets PaddingTop to 0.125rem (2px at a 16px rem).</summary>
    public static T Pt0p5<T>(this T e) where T : IStyled { var s = e.Style; s.PaddingTop = Length.Rems(0.125f); return e; }
    /// <summary>Sets PaddingTop to 0.25rem (4px at a 16px rem).</summary>
    public static T Pt1<T>(this T e) where T : IStyled { var s = e.Style; s.PaddingTop = Length.Rems(0.25f); return e; }
    /// <summary>Sets PaddingTop to 0.375rem (6px at a 16px rem).</summary>
    public static T Pt1p5<T>(this T e) where T : IStyled { var s = e.Style; s.PaddingTop = Length.Rems(0.375f); return e; }
    /// <summary>Sets PaddingTop to 0.5rem (8px at a 16px rem).</summary>
    public static T Pt2<T>(this T e) where T : IStyled { var s = e.Style; s.PaddingTop = Length.Rems(0.5f); return e; }
    /// <summary>Sets PaddingTop to 0.625rem (10px at a 16px rem).</summary>
    public static T Pt2p5<T>(this T e) where T : IStyled { var s = e.Style; s.PaddingTop = Length.Rems(0.625f); return e; }
    /// <summary>Sets PaddingTop to 0.75rem (12px at a 16px rem).</summary>
    public static T Pt3<T>(this T e) where T : IStyled { var s = e.Style; s.PaddingTop = Length.Rems(0.75f); return e; }
    /// <summary>Sets PaddingTop to 0.875rem (14px at a 16px rem).</summary>
    public static T Pt3p5<T>(this T e) where T : IStyled { var s = e.Style; s.PaddingTop = Length.Rems(0.875f); return e; }
    /// <summary>Sets PaddingTop to 1rem (16px at a 16px rem).</summary>
    public static T Pt4<T>(this T e) where T : IStyled { var s = e.Style; s.PaddingTop = Length.Rems(1f); return e; }
    /// <summary>Sets PaddingTop to 1.25rem (20px at a 16px rem).</summary>
    public static T Pt5<T>(this T e) where T : IStyled { var s = e.Style; s.PaddingTop = Length.Rems(1.25f); return e; }
    /// <summary>Sets PaddingTop to 1.5rem (24px at a 16px rem).</summary>
    public static T Pt6<T>(this T e) where T : IStyled { var s = e.Style; s.PaddingTop = Length.Rems(1.5f); return e; }
    /// <summary>Sets PaddingTop to 1.75rem (28px at a 16px rem).</summary>
    public static T Pt7<T>(this T e) where T : IStyled { var s = e.Style; s.PaddingTop = Length.Rems(1.75f); return e; }
    /// <summary>Sets PaddingTop to 2rem (32px at a 16px rem).</summary>
    public static T Pt8<T>(this T e) where T : IStyled { var s = e.Style; s.PaddingTop = Length.Rems(2f); return e; }
    /// <summary>Sets PaddingTop to 2.25rem (36px at a 16px rem).</summary>
    public static T Pt9<T>(this T e) where T : IStyled { var s = e.Style; s.PaddingTop = Length.Rems(2.25f); return e; }
    /// <summary>Sets PaddingTop to 2.5rem (40px at a 16px rem).</summary>
    public static T Pt10<T>(this T e) where T : IStyled { var s = e.Style; s.PaddingTop = Length.Rems(2.5f); return e; }
    /// <summary>Sets PaddingTop to 2.75rem (44px at a 16px rem).</summary>
    public static T Pt11<T>(this T e) where T : IStyled { var s = e.Style; s.PaddingTop = Length.Rems(2.75f); return e; }
    /// <summary>Sets PaddingTop to 3rem (48px at a 16px rem).</summary>
    public static T Pt12<T>(this T e) where T : IStyled { var s = e.Style; s.PaddingTop = Length.Rems(3f); return e; }
    /// <summary>Sets PaddingTop to 4rem (64px at a 16px rem).</summary>
    public static T Pt16<T>(this T e) where T : IStyled { var s = e.Style; s.PaddingTop = Length.Rems(4f); return e; }
    /// <summary>Sets PaddingTop to 5rem (80px at a 16px rem).</summary>
    public static T Pt20<T>(this T e) where T : IStyled { var s = e.Style; s.PaddingTop = Length.Rems(5f); return e; }
    /// <summary>Sets PaddingTop to 6rem (96px at a 16px rem).</summary>
    public static T Pt24<T>(this T e) where T : IStyled { var s = e.Style; s.PaddingTop = Length.Rems(6f); return e; }
    /// <summary>Sets PaddingTop to 8rem (128px at a 16px rem).</summary>
    public static T Pt32<T>(this T e) where T : IStyled { var s = e.Style; s.PaddingTop = Length.Rems(8f); return e; }
    /// <summary>Sets PaddingTop to 10rem (160px at a 16px rem).</summary>
    public static T Pt40<T>(this T e) where T : IStyled { var s = e.Style; s.PaddingTop = Length.Rems(10f); return e; }
    /// <summary>Sets PaddingTop to 12rem (192px at a 16px rem).</summary>
    public static T Pt48<T>(this T e) where T : IStyled { var s = e.Style; s.PaddingTop = Length.Rems(12f); return e; }
    /// <summary>Sets PaddingTop to 14rem (224px at a 16px rem).</summary>
    public static T Pt56<T>(this T e) where T : IStyled { var s = e.Style; s.PaddingTop = Length.Rems(14f); return e; }
    /// <summary>Sets PaddingTop to 16rem (256px at a 16px rem).</summary>
    public static T Pt64<T>(this T e) where T : IStyled { var s = e.Style; s.PaddingTop = Length.Rems(16f); return e; }
    /// <summary>Sets PaddingTop to 18rem (288px at a 16px rem).</summary>
    public static T Pt72<T>(this T e) where T : IStyled { var s = e.Style; s.PaddingTop = Length.Rems(18f); return e; }
    /// <summary>Sets PaddingTop to 20rem (320px at a 16px rem).</summary>
    public static T Pt80<T>(this T e) where T : IStyled { var s = e.Style; s.PaddingTop = Length.Rems(20f); return e; }
    /// <summary>Sets PaddingTop to 24rem (384px at a 16px rem).</summary>
    public static T Pt96<T>(this T e) where T : IStyled { var s = e.Style; s.PaddingTop = Length.Rems(24f); return e; }
    /// <summary>Sets PaddingTop to 1px.</summary>
    public static T PtPx1<T>(this T e) where T : IStyled { var s = e.Style; s.PaddingTop = Length.Px(1); return e; }
    /// <summary>Sets PaddingRight.</summary>
    public static T Pr<T>(this T e, Length v) where T : IStyled { var s = e.Style; s.PaddingRight = v; return e; }
    /// <summary>Sets PaddingRight to 0.</summary>
    public static T Pr0<T>(this T e) where T : IStyled { var s = e.Style; s.PaddingRight = Length.Rems(0f); return e; }
    /// <summary>Sets PaddingRight to 0.125rem (2px at a 16px rem).</summary>
    public static T Pr0p5<T>(this T e) where T : IStyled { var s = e.Style; s.PaddingRight = Length.Rems(0.125f); return e; }
    /// <summary>Sets PaddingRight to 0.25rem (4px at a 16px rem).</summary>
    public static T Pr1<T>(this T e) where T : IStyled { var s = e.Style; s.PaddingRight = Length.Rems(0.25f); return e; }
    /// <summary>Sets PaddingRight to 0.375rem (6px at a 16px rem).</summary>
    public static T Pr1p5<T>(this T e) where T : IStyled { var s = e.Style; s.PaddingRight = Length.Rems(0.375f); return e; }
    /// <summary>Sets PaddingRight to 0.5rem (8px at a 16px rem).</summary>
    public static T Pr2<T>(this T e) where T : IStyled { var s = e.Style; s.PaddingRight = Length.Rems(0.5f); return e; }
    /// <summary>Sets PaddingRight to 0.625rem (10px at a 16px rem).</summary>
    public static T Pr2p5<T>(this T e) where T : IStyled { var s = e.Style; s.PaddingRight = Length.Rems(0.625f); return e; }
    /// <summary>Sets PaddingRight to 0.75rem (12px at a 16px rem).</summary>
    public static T Pr3<T>(this T e) where T : IStyled { var s = e.Style; s.PaddingRight = Length.Rems(0.75f); return e; }
    /// <summary>Sets PaddingRight to 0.875rem (14px at a 16px rem).</summary>
    public static T Pr3p5<T>(this T e) where T : IStyled { var s = e.Style; s.PaddingRight = Length.Rems(0.875f); return e; }
    /// <summary>Sets PaddingRight to 1rem (16px at a 16px rem).</summary>
    public static T Pr4<T>(this T e) where T : IStyled { var s = e.Style; s.PaddingRight = Length.Rems(1f); return e; }
    /// <summary>Sets PaddingRight to 1.25rem (20px at a 16px rem).</summary>
    public static T Pr5<T>(this T e) where T : IStyled { var s = e.Style; s.PaddingRight = Length.Rems(1.25f); return e; }
    /// <summary>Sets PaddingRight to 1.5rem (24px at a 16px rem).</summary>
    public static T Pr6<T>(this T e) where T : IStyled { var s = e.Style; s.PaddingRight = Length.Rems(1.5f); return e; }
    /// <summary>Sets PaddingRight to 1.75rem (28px at a 16px rem).</summary>
    public static T Pr7<T>(this T e) where T : IStyled { var s = e.Style; s.PaddingRight = Length.Rems(1.75f); return e; }
    /// <summary>Sets PaddingRight to 2rem (32px at a 16px rem).</summary>
    public static T Pr8<T>(this T e) where T : IStyled { var s = e.Style; s.PaddingRight = Length.Rems(2f); return e; }
    /// <summary>Sets PaddingRight to 2.25rem (36px at a 16px rem).</summary>
    public static T Pr9<T>(this T e) where T : IStyled { var s = e.Style; s.PaddingRight = Length.Rems(2.25f); return e; }
    /// <summary>Sets PaddingRight to 2.5rem (40px at a 16px rem).</summary>
    public static T Pr10<T>(this T e) where T : IStyled { var s = e.Style; s.PaddingRight = Length.Rems(2.5f); return e; }
    /// <summary>Sets PaddingRight to 2.75rem (44px at a 16px rem).</summary>
    public static T Pr11<T>(this T e) where T : IStyled { var s = e.Style; s.PaddingRight = Length.Rems(2.75f); return e; }
    /// <summary>Sets PaddingRight to 3rem (48px at a 16px rem).</summary>
    public static T Pr12<T>(this T e) where T : IStyled { var s = e.Style; s.PaddingRight = Length.Rems(3f); return e; }
    /// <summary>Sets PaddingRight to 4rem (64px at a 16px rem).</summary>
    public static T Pr16<T>(this T e) where T : IStyled { var s = e.Style; s.PaddingRight = Length.Rems(4f); return e; }
    /// <summary>Sets PaddingRight to 5rem (80px at a 16px rem).</summary>
    public static T Pr20<T>(this T e) where T : IStyled { var s = e.Style; s.PaddingRight = Length.Rems(5f); return e; }
    /// <summary>Sets PaddingRight to 6rem (96px at a 16px rem).</summary>
    public static T Pr24<T>(this T e) where T : IStyled { var s = e.Style; s.PaddingRight = Length.Rems(6f); return e; }
    /// <summary>Sets PaddingRight to 8rem (128px at a 16px rem).</summary>
    public static T Pr32<T>(this T e) where T : IStyled { var s = e.Style; s.PaddingRight = Length.Rems(8f); return e; }
    /// <summary>Sets PaddingRight to 10rem (160px at a 16px rem).</summary>
    public static T Pr40<T>(this T e) where T : IStyled { var s = e.Style; s.PaddingRight = Length.Rems(10f); return e; }
    /// <summary>Sets PaddingRight to 12rem (192px at a 16px rem).</summary>
    public static T Pr48<T>(this T e) where T : IStyled { var s = e.Style; s.PaddingRight = Length.Rems(12f); return e; }
    /// <summary>Sets PaddingRight to 14rem (224px at a 16px rem).</summary>
    public static T Pr56<T>(this T e) where T : IStyled { var s = e.Style; s.PaddingRight = Length.Rems(14f); return e; }
    /// <summary>Sets PaddingRight to 16rem (256px at a 16px rem).</summary>
    public static T Pr64<T>(this T e) where T : IStyled { var s = e.Style; s.PaddingRight = Length.Rems(16f); return e; }
    /// <summary>Sets PaddingRight to 18rem (288px at a 16px rem).</summary>
    public static T Pr72<T>(this T e) where T : IStyled { var s = e.Style; s.PaddingRight = Length.Rems(18f); return e; }
    /// <summary>Sets PaddingRight to 20rem (320px at a 16px rem).</summary>
    public static T Pr80<T>(this T e) where T : IStyled { var s = e.Style; s.PaddingRight = Length.Rems(20f); return e; }
    /// <summary>Sets PaddingRight to 24rem (384px at a 16px rem).</summary>
    public static T Pr96<T>(this T e) where T : IStyled { var s = e.Style; s.PaddingRight = Length.Rems(24f); return e; }
    /// <summary>Sets PaddingRight to 1px.</summary>
    public static T PrPx1<T>(this T e) where T : IStyled { var s = e.Style; s.PaddingRight = Length.Px(1); return e; }
    /// <summary>Sets PaddingBottom.</summary>
    public static T Pb<T>(this T e, Length v) where T : IStyled { var s = e.Style; s.PaddingBottom = v; return e; }
    /// <summary>Sets PaddingBottom to 0.</summary>
    public static T Pb0<T>(this T e) where T : IStyled { var s = e.Style; s.PaddingBottom = Length.Rems(0f); return e; }
    /// <summary>Sets PaddingBottom to 0.125rem (2px at a 16px rem).</summary>
    public static T Pb0p5<T>(this T e) where T : IStyled { var s = e.Style; s.PaddingBottom = Length.Rems(0.125f); return e; }
    /// <summary>Sets PaddingBottom to 0.25rem (4px at a 16px rem).</summary>
    public static T Pb1<T>(this T e) where T : IStyled { var s = e.Style; s.PaddingBottom = Length.Rems(0.25f); return e; }
    /// <summary>Sets PaddingBottom to 0.375rem (6px at a 16px rem).</summary>
    public static T Pb1p5<T>(this T e) where T : IStyled { var s = e.Style; s.PaddingBottom = Length.Rems(0.375f); return e; }
    /// <summary>Sets PaddingBottom to 0.5rem (8px at a 16px rem).</summary>
    public static T Pb2<T>(this T e) where T : IStyled { var s = e.Style; s.PaddingBottom = Length.Rems(0.5f); return e; }
    /// <summary>Sets PaddingBottom to 0.625rem (10px at a 16px rem).</summary>
    public static T Pb2p5<T>(this T e) where T : IStyled { var s = e.Style; s.PaddingBottom = Length.Rems(0.625f); return e; }
    /// <summary>Sets PaddingBottom to 0.75rem (12px at a 16px rem).</summary>
    public static T Pb3<T>(this T e) where T : IStyled { var s = e.Style; s.PaddingBottom = Length.Rems(0.75f); return e; }
    /// <summary>Sets PaddingBottom to 0.875rem (14px at a 16px rem).</summary>
    public static T Pb3p5<T>(this T e) where T : IStyled { var s = e.Style; s.PaddingBottom = Length.Rems(0.875f); return e; }
    /// <summary>Sets PaddingBottom to 1rem (16px at a 16px rem).</summary>
    public static T Pb4<T>(this T e) where T : IStyled { var s = e.Style; s.PaddingBottom = Length.Rems(1f); return e; }
    /// <summary>Sets PaddingBottom to 1.25rem (20px at a 16px rem).</summary>
    public static T Pb5<T>(this T e) where T : IStyled { var s = e.Style; s.PaddingBottom = Length.Rems(1.25f); return e; }
    /// <summary>Sets PaddingBottom to 1.5rem (24px at a 16px rem).</summary>
    public static T Pb6<T>(this T e) where T : IStyled { var s = e.Style; s.PaddingBottom = Length.Rems(1.5f); return e; }
    /// <summary>Sets PaddingBottom to 1.75rem (28px at a 16px rem).</summary>
    public static T Pb7<T>(this T e) where T : IStyled { var s = e.Style; s.PaddingBottom = Length.Rems(1.75f); return e; }
    /// <summary>Sets PaddingBottom to 2rem (32px at a 16px rem).</summary>
    public static T Pb8<T>(this T e) where T : IStyled { var s = e.Style; s.PaddingBottom = Length.Rems(2f); return e; }
    /// <summary>Sets PaddingBottom to 2.25rem (36px at a 16px rem).</summary>
    public static T Pb9<T>(this T e) where T : IStyled { var s = e.Style; s.PaddingBottom = Length.Rems(2.25f); return e; }
    /// <summary>Sets PaddingBottom to 2.5rem (40px at a 16px rem).</summary>
    public static T Pb10<T>(this T e) where T : IStyled { var s = e.Style; s.PaddingBottom = Length.Rems(2.5f); return e; }
    /// <summary>Sets PaddingBottom to 2.75rem (44px at a 16px rem).</summary>
    public static T Pb11<T>(this T e) where T : IStyled { var s = e.Style; s.PaddingBottom = Length.Rems(2.75f); return e; }
    /// <summary>Sets PaddingBottom to 3rem (48px at a 16px rem).</summary>
    public static T Pb12<T>(this T e) where T : IStyled { var s = e.Style; s.PaddingBottom = Length.Rems(3f); return e; }
    /// <summary>Sets PaddingBottom to 4rem (64px at a 16px rem).</summary>
    public static T Pb16<T>(this T e) where T : IStyled { var s = e.Style; s.PaddingBottom = Length.Rems(4f); return e; }
    /// <summary>Sets PaddingBottom to 5rem (80px at a 16px rem).</summary>
    public static T Pb20<T>(this T e) where T : IStyled { var s = e.Style; s.PaddingBottom = Length.Rems(5f); return e; }
    /// <summary>Sets PaddingBottom to 6rem (96px at a 16px rem).</summary>
    public static T Pb24<T>(this T e) where T : IStyled { var s = e.Style; s.PaddingBottom = Length.Rems(6f); return e; }
    /// <summary>Sets PaddingBottom to 8rem (128px at a 16px rem).</summary>
    public static T Pb32<T>(this T e) where T : IStyled { var s = e.Style; s.PaddingBottom = Length.Rems(8f); return e; }
    /// <summary>Sets PaddingBottom to 10rem (160px at a 16px rem).</summary>
    public static T Pb40<T>(this T e) where T : IStyled { var s = e.Style; s.PaddingBottom = Length.Rems(10f); return e; }
    /// <summary>Sets PaddingBottom to 12rem (192px at a 16px rem).</summary>
    public static T Pb48<T>(this T e) where T : IStyled { var s = e.Style; s.PaddingBottom = Length.Rems(12f); return e; }
    /// <summary>Sets PaddingBottom to 14rem (224px at a 16px rem).</summary>
    public static T Pb56<T>(this T e) where T : IStyled { var s = e.Style; s.PaddingBottom = Length.Rems(14f); return e; }
    /// <summary>Sets PaddingBottom to 16rem (256px at a 16px rem).</summary>
    public static T Pb64<T>(this T e) where T : IStyled { var s = e.Style; s.PaddingBottom = Length.Rems(16f); return e; }
    /// <summary>Sets PaddingBottom to 18rem (288px at a 16px rem).</summary>
    public static T Pb72<T>(this T e) where T : IStyled { var s = e.Style; s.PaddingBottom = Length.Rems(18f); return e; }
    /// <summary>Sets PaddingBottom to 20rem (320px at a 16px rem).</summary>
    public static T Pb80<T>(this T e) where T : IStyled { var s = e.Style; s.PaddingBottom = Length.Rems(20f); return e; }
    /// <summary>Sets PaddingBottom to 24rem (384px at a 16px rem).</summary>
    public static T Pb96<T>(this T e) where T : IStyled { var s = e.Style; s.PaddingBottom = Length.Rems(24f); return e; }
    /// <summary>Sets PaddingBottom to 1px.</summary>
    public static T PbPx1<T>(this T e) where T : IStyled { var s = e.Style; s.PaddingBottom = Length.Px(1); return e; }
    /// <summary>Sets PaddingLeft.</summary>
    public static T Pl<T>(this T e, Length v) where T : IStyled { var s = e.Style; s.PaddingLeft = v; return e; }
    /// <summary>Sets PaddingLeft to 0.</summary>
    public static T Pl0<T>(this T e) where T : IStyled { var s = e.Style; s.PaddingLeft = Length.Rems(0f); return e; }
    /// <summary>Sets PaddingLeft to 0.125rem (2px at a 16px rem).</summary>
    public static T Pl0p5<T>(this T e) where T : IStyled { var s = e.Style; s.PaddingLeft = Length.Rems(0.125f); return e; }
    /// <summary>Sets PaddingLeft to 0.25rem (4px at a 16px rem).</summary>
    public static T Pl1<T>(this T e) where T : IStyled { var s = e.Style; s.PaddingLeft = Length.Rems(0.25f); return e; }
    /// <summary>Sets PaddingLeft to 0.375rem (6px at a 16px rem).</summary>
    public static T Pl1p5<T>(this T e) where T : IStyled { var s = e.Style; s.PaddingLeft = Length.Rems(0.375f); return e; }
    /// <summary>Sets PaddingLeft to 0.5rem (8px at a 16px rem).</summary>
    public static T Pl2<T>(this T e) where T : IStyled { var s = e.Style; s.PaddingLeft = Length.Rems(0.5f); return e; }
    /// <summary>Sets PaddingLeft to 0.625rem (10px at a 16px rem).</summary>
    public static T Pl2p5<T>(this T e) where T : IStyled { var s = e.Style; s.PaddingLeft = Length.Rems(0.625f); return e; }
    /// <summary>Sets PaddingLeft to 0.75rem (12px at a 16px rem).</summary>
    public static T Pl3<T>(this T e) where T : IStyled { var s = e.Style; s.PaddingLeft = Length.Rems(0.75f); return e; }
    /// <summary>Sets PaddingLeft to 0.875rem (14px at a 16px rem).</summary>
    public static T Pl3p5<T>(this T e) where T : IStyled { var s = e.Style; s.PaddingLeft = Length.Rems(0.875f); return e; }
    /// <summary>Sets PaddingLeft to 1rem (16px at a 16px rem).</summary>
    public static T Pl4<T>(this T e) where T : IStyled { var s = e.Style; s.PaddingLeft = Length.Rems(1f); return e; }
    /// <summary>Sets PaddingLeft to 1.25rem (20px at a 16px rem).</summary>
    public static T Pl5<T>(this T e) where T : IStyled { var s = e.Style; s.PaddingLeft = Length.Rems(1.25f); return e; }
    /// <summary>Sets PaddingLeft to 1.5rem (24px at a 16px rem).</summary>
    public static T Pl6<T>(this T e) where T : IStyled { var s = e.Style; s.PaddingLeft = Length.Rems(1.5f); return e; }
    /// <summary>Sets PaddingLeft to 1.75rem (28px at a 16px rem).</summary>
    public static T Pl7<T>(this T e) where T : IStyled { var s = e.Style; s.PaddingLeft = Length.Rems(1.75f); return e; }
    /// <summary>Sets PaddingLeft to 2rem (32px at a 16px rem).</summary>
    public static T Pl8<T>(this T e) where T : IStyled { var s = e.Style; s.PaddingLeft = Length.Rems(2f); return e; }
    /// <summary>Sets PaddingLeft to 2.25rem (36px at a 16px rem).</summary>
    public static T Pl9<T>(this T e) where T : IStyled { var s = e.Style; s.PaddingLeft = Length.Rems(2.25f); return e; }
    /// <summary>Sets PaddingLeft to 2.5rem (40px at a 16px rem).</summary>
    public static T Pl10<T>(this T e) where T : IStyled { var s = e.Style; s.PaddingLeft = Length.Rems(2.5f); return e; }
    /// <summary>Sets PaddingLeft to 2.75rem (44px at a 16px rem).</summary>
    public static T Pl11<T>(this T e) where T : IStyled { var s = e.Style; s.PaddingLeft = Length.Rems(2.75f); return e; }
    /// <summary>Sets PaddingLeft to 3rem (48px at a 16px rem).</summary>
    public static T Pl12<T>(this T e) where T : IStyled { var s = e.Style; s.PaddingLeft = Length.Rems(3f); return e; }
    /// <summary>Sets PaddingLeft to 4rem (64px at a 16px rem).</summary>
    public static T Pl16<T>(this T e) where T : IStyled { var s = e.Style; s.PaddingLeft = Length.Rems(4f); return e; }
    /// <summary>Sets PaddingLeft to 5rem (80px at a 16px rem).</summary>
    public static T Pl20<T>(this T e) where T : IStyled { var s = e.Style; s.PaddingLeft = Length.Rems(5f); return e; }
    /// <summary>Sets PaddingLeft to 6rem (96px at a 16px rem).</summary>
    public static T Pl24<T>(this T e) where T : IStyled { var s = e.Style; s.PaddingLeft = Length.Rems(6f); return e; }
    /// <summary>Sets PaddingLeft to 8rem (128px at a 16px rem).</summary>
    public static T Pl32<T>(this T e) where T : IStyled { var s = e.Style; s.PaddingLeft = Length.Rems(8f); return e; }
    /// <summary>Sets PaddingLeft to 10rem (160px at a 16px rem).</summary>
    public static T Pl40<T>(this T e) where T : IStyled { var s = e.Style; s.PaddingLeft = Length.Rems(10f); return e; }
    /// <summary>Sets PaddingLeft to 12rem (192px at a 16px rem).</summary>
    public static T Pl48<T>(this T e) where T : IStyled { var s = e.Style; s.PaddingLeft = Length.Rems(12f); return e; }
    /// <summary>Sets PaddingLeft to 14rem (224px at a 16px rem).</summary>
    public static T Pl56<T>(this T e) where T : IStyled { var s = e.Style; s.PaddingLeft = Length.Rems(14f); return e; }
    /// <summary>Sets PaddingLeft to 16rem (256px at a 16px rem).</summary>
    public static T Pl64<T>(this T e) where T : IStyled { var s = e.Style; s.PaddingLeft = Length.Rems(16f); return e; }
    /// <summary>Sets PaddingLeft to 18rem (288px at a 16px rem).</summary>
    public static T Pl72<T>(this T e) where T : IStyled { var s = e.Style; s.PaddingLeft = Length.Rems(18f); return e; }
    /// <summary>Sets PaddingLeft to 20rem (320px at a 16px rem).</summary>
    public static T Pl80<T>(this T e) where T : IStyled { var s = e.Style; s.PaddingLeft = Length.Rems(20f); return e; }
    /// <summary>Sets PaddingLeft to 24rem (384px at a 16px rem).</summary>
    public static T Pl96<T>(this T e) where T : IStyled { var s = e.Style; s.PaddingLeft = Length.Rems(24f); return e; }
    /// <summary>Sets PaddingLeft to 1px.</summary>
    public static T PlPx1<T>(this T e) where T : IStyled { var s = e.Style; s.PaddingLeft = Length.Px(1); return e; }
    /// <summary>Sets MarginTop, MarginRight, MarginBottom, MarginLeft.</summary>
    public static T M<T>(this T e, Length v) where T : IStyled { var s = e.Style; s.MarginTop = v; s.MarginRight = v; s.MarginBottom = v; s.MarginLeft = v; return e; }
    /// <summary>Sets MarginTop, MarginRight, MarginBottom, MarginLeft to 0.</summary>
    public static T M0<T>(this T e) where T : IStyled { var s = e.Style; s.MarginTop = Length.Rems(0f); s.MarginRight = Length.Rems(0f); s.MarginBottom = Length.Rems(0f); s.MarginLeft = Length.Rems(0f); return e; }
    /// <summary>Sets MarginTop, MarginRight, MarginBottom, MarginLeft to 0.125rem (2px at a 16px rem).</summary>
    public static T M0p5<T>(this T e) where T : IStyled { var s = e.Style; s.MarginTop = Length.Rems(0.125f); s.MarginRight = Length.Rems(0.125f); s.MarginBottom = Length.Rems(0.125f); s.MarginLeft = Length.Rems(0.125f); return e; }
    /// <summary>Sets MarginTop, MarginRight, MarginBottom, MarginLeft to 0.25rem (4px at a 16px rem).</summary>
    public static T M1<T>(this T e) where T : IStyled { var s = e.Style; s.MarginTop = Length.Rems(0.25f); s.MarginRight = Length.Rems(0.25f); s.MarginBottom = Length.Rems(0.25f); s.MarginLeft = Length.Rems(0.25f); return e; }
    /// <summary>Sets MarginTop, MarginRight, MarginBottom, MarginLeft to 0.375rem (6px at a 16px rem).</summary>
    public static T M1p5<T>(this T e) where T : IStyled { var s = e.Style; s.MarginTop = Length.Rems(0.375f); s.MarginRight = Length.Rems(0.375f); s.MarginBottom = Length.Rems(0.375f); s.MarginLeft = Length.Rems(0.375f); return e; }
    /// <summary>Sets MarginTop, MarginRight, MarginBottom, MarginLeft to 0.5rem (8px at a 16px rem).</summary>
    public static T M2<T>(this T e) where T : IStyled { var s = e.Style; s.MarginTop = Length.Rems(0.5f); s.MarginRight = Length.Rems(0.5f); s.MarginBottom = Length.Rems(0.5f); s.MarginLeft = Length.Rems(0.5f); return e; }
    /// <summary>Sets MarginTop, MarginRight, MarginBottom, MarginLeft to 0.625rem (10px at a 16px rem).</summary>
    public static T M2p5<T>(this T e) where T : IStyled { var s = e.Style; s.MarginTop = Length.Rems(0.625f); s.MarginRight = Length.Rems(0.625f); s.MarginBottom = Length.Rems(0.625f); s.MarginLeft = Length.Rems(0.625f); return e; }
    /// <summary>Sets MarginTop, MarginRight, MarginBottom, MarginLeft to 0.75rem (12px at a 16px rem).</summary>
    public static T M3<T>(this T e) where T : IStyled { var s = e.Style; s.MarginTop = Length.Rems(0.75f); s.MarginRight = Length.Rems(0.75f); s.MarginBottom = Length.Rems(0.75f); s.MarginLeft = Length.Rems(0.75f); return e; }
    /// <summary>Sets MarginTop, MarginRight, MarginBottom, MarginLeft to 0.875rem (14px at a 16px rem).</summary>
    public static T M3p5<T>(this T e) where T : IStyled { var s = e.Style; s.MarginTop = Length.Rems(0.875f); s.MarginRight = Length.Rems(0.875f); s.MarginBottom = Length.Rems(0.875f); s.MarginLeft = Length.Rems(0.875f); return e; }
    /// <summary>Sets MarginTop, MarginRight, MarginBottom, MarginLeft to 1rem (16px at a 16px rem).</summary>
    public static T M4<T>(this T e) where T : IStyled { var s = e.Style; s.MarginTop = Length.Rems(1f); s.MarginRight = Length.Rems(1f); s.MarginBottom = Length.Rems(1f); s.MarginLeft = Length.Rems(1f); return e; }
    /// <summary>Sets MarginTop, MarginRight, MarginBottom, MarginLeft to 1.25rem (20px at a 16px rem).</summary>
    public static T M5<T>(this T e) where T : IStyled { var s = e.Style; s.MarginTop = Length.Rems(1.25f); s.MarginRight = Length.Rems(1.25f); s.MarginBottom = Length.Rems(1.25f); s.MarginLeft = Length.Rems(1.25f); return e; }
    /// <summary>Sets MarginTop, MarginRight, MarginBottom, MarginLeft to 1.5rem (24px at a 16px rem).</summary>
    public static T M6<T>(this T e) where T : IStyled { var s = e.Style; s.MarginTop = Length.Rems(1.5f); s.MarginRight = Length.Rems(1.5f); s.MarginBottom = Length.Rems(1.5f); s.MarginLeft = Length.Rems(1.5f); return e; }
    /// <summary>Sets MarginTop, MarginRight, MarginBottom, MarginLeft to 1.75rem (28px at a 16px rem).</summary>
    public static T M7<T>(this T e) where T : IStyled { var s = e.Style; s.MarginTop = Length.Rems(1.75f); s.MarginRight = Length.Rems(1.75f); s.MarginBottom = Length.Rems(1.75f); s.MarginLeft = Length.Rems(1.75f); return e; }
    /// <summary>Sets MarginTop, MarginRight, MarginBottom, MarginLeft to 2rem (32px at a 16px rem).</summary>
    public static T M8<T>(this T e) where T : IStyled { var s = e.Style; s.MarginTop = Length.Rems(2f); s.MarginRight = Length.Rems(2f); s.MarginBottom = Length.Rems(2f); s.MarginLeft = Length.Rems(2f); return e; }
    /// <summary>Sets MarginTop, MarginRight, MarginBottom, MarginLeft to 2.25rem (36px at a 16px rem).</summary>
    public static T M9<T>(this T e) where T : IStyled { var s = e.Style; s.MarginTop = Length.Rems(2.25f); s.MarginRight = Length.Rems(2.25f); s.MarginBottom = Length.Rems(2.25f); s.MarginLeft = Length.Rems(2.25f); return e; }
    /// <summary>Sets MarginTop, MarginRight, MarginBottom, MarginLeft to 2.5rem (40px at a 16px rem).</summary>
    public static T M10<T>(this T e) where T : IStyled { var s = e.Style; s.MarginTop = Length.Rems(2.5f); s.MarginRight = Length.Rems(2.5f); s.MarginBottom = Length.Rems(2.5f); s.MarginLeft = Length.Rems(2.5f); return e; }
    /// <summary>Sets MarginTop, MarginRight, MarginBottom, MarginLeft to 2.75rem (44px at a 16px rem).</summary>
    public static T M11<T>(this T e) where T : IStyled { var s = e.Style; s.MarginTop = Length.Rems(2.75f); s.MarginRight = Length.Rems(2.75f); s.MarginBottom = Length.Rems(2.75f); s.MarginLeft = Length.Rems(2.75f); return e; }
    /// <summary>Sets MarginTop, MarginRight, MarginBottom, MarginLeft to 3rem (48px at a 16px rem).</summary>
    public static T M12<T>(this T e) where T : IStyled { var s = e.Style; s.MarginTop = Length.Rems(3f); s.MarginRight = Length.Rems(3f); s.MarginBottom = Length.Rems(3f); s.MarginLeft = Length.Rems(3f); return e; }
    /// <summary>Sets MarginTop, MarginRight, MarginBottom, MarginLeft to 4rem (64px at a 16px rem).</summary>
    public static T M16<T>(this T e) where T : IStyled { var s = e.Style; s.MarginTop = Length.Rems(4f); s.MarginRight = Length.Rems(4f); s.MarginBottom = Length.Rems(4f); s.MarginLeft = Length.Rems(4f); return e; }
    /// <summary>Sets MarginTop, MarginRight, MarginBottom, MarginLeft to 5rem (80px at a 16px rem).</summary>
    public static T M20<T>(this T e) where T : IStyled { var s = e.Style; s.MarginTop = Length.Rems(5f); s.MarginRight = Length.Rems(5f); s.MarginBottom = Length.Rems(5f); s.MarginLeft = Length.Rems(5f); return e; }
    /// <summary>Sets MarginTop, MarginRight, MarginBottom, MarginLeft to 6rem (96px at a 16px rem).</summary>
    public static T M24<T>(this T e) where T : IStyled { var s = e.Style; s.MarginTop = Length.Rems(6f); s.MarginRight = Length.Rems(6f); s.MarginBottom = Length.Rems(6f); s.MarginLeft = Length.Rems(6f); return e; }
    /// <summary>Sets MarginTop, MarginRight, MarginBottom, MarginLeft to 8rem (128px at a 16px rem).</summary>
    public static T M32<T>(this T e) where T : IStyled { var s = e.Style; s.MarginTop = Length.Rems(8f); s.MarginRight = Length.Rems(8f); s.MarginBottom = Length.Rems(8f); s.MarginLeft = Length.Rems(8f); return e; }
    /// <summary>Sets MarginTop, MarginRight, MarginBottom, MarginLeft to 10rem (160px at a 16px rem).</summary>
    public static T M40<T>(this T e) where T : IStyled { var s = e.Style; s.MarginTop = Length.Rems(10f); s.MarginRight = Length.Rems(10f); s.MarginBottom = Length.Rems(10f); s.MarginLeft = Length.Rems(10f); return e; }
    /// <summary>Sets MarginTop, MarginRight, MarginBottom, MarginLeft to 12rem (192px at a 16px rem).</summary>
    public static T M48<T>(this T e) where T : IStyled { var s = e.Style; s.MarginTop = Length.Rems(12f); s.MarginRight = Length.Rems(12f); s.MarginBottom = Length.Rems(12f); s.MarginLeft = Length.Rems(12f); return e; }
    /// <summary>Sets MarginTop, MarginRight, MarginBottom, MarginLeft to 14rem (224px at a 16px rem).</summary>
    public static T M56<T>(this T e) where T : IStyled { var s = e.Style; s.MarginTop = Length.Rems(14f); s.MarginRight = Length.Rems(14f); s.MarginBottom = Length.Rems(14f); s.MarginLeft = Length.Rems(14f); return e; }
    /// <summary>Sets MarginTop, MarginRight, MarginBottom, MarginLeft to 16rem (256px at a 16px rem).</summary>
    public static T M64<T>(this T e) where T : IStyled { var s = e.Style; s.MarginTop = Length.Rems(16f); s.MarginRight = Length.Rems(16f); s.MarginBottom = Length.Rems(16f); s.MarginLeft = Length.Rems(16f); return e; }
    /// <summary>Sets MarginTop, MarginRight, MarginBottom, MarginLeft to 18rem (288px at a 16px rem).</summary>
    public static T M72<T>(this T e) where T : IStyled { var s = e.Style; s.MarginTop = Length.Rems(18f); s.MarginRight = Length.Rems(18f); s.MarginBottom = Length.Rems(18f); s.MarginLeft = Length.Rems(18f); return e; }
    /// <summary>Sets MarginTop, MarginRight, MarginBottom, MarginLeft to 20rem (320px at a 16px rem).</summary>
    public static T M80<T>(this T e) where T : IStyled { var s = e.Style; s.MarginTop = Length.Rems(20f); s.MarginRight = Length.Rems(20f); s.MarginBottom = Length.Rems(20f); s.MarginLeft = Length.Rems(20f); return e; }
    /// <summary>Sets MarginTop, MarginRight, MarginBottom, MarginLeft to 24rem (384px at a 16px rem).</summary>
    public static T M96<T>(this T e) where T : IStyled { var s = e.Style; s.MarginTop = Length.Rems(24f); s.MarginRight = Length.Rems(24f); s.MarginBottom = Length.Rems(24f); s.MarginLeft = Length.Rems(24f); return e; }
    /// <summary>Sets MarginTop, MarginRight, MarginBottom, MarginLeft to 1px.</summary>
    public static T MPx1<T>(this T e) where T : IStyled { var s = e.Style; s.MarginTop = Length.Px(1); s.MarginRight = Length.Px(1); s.MarginBottom = Length.Px(1); s.MarginLeft = Length.Px(1); return e; }
    /// <summary>Sets MarginLeft, MarginRight.</summary>
    public static T Mx<T>(this T e, Length v) where T : IStyled { var s = e.Style; s.MarginLeft = v; s.MarginRight = v; return e; }
    /// <summary>Sets MarginLeft, MarginRight to 0.</summary>
    public static T Mx0<T>(this T e) where T : IStyled { var s = e.Style; s.MarginLeft = Length.Rems(0f); s.MarginRight = Length.Rems(0f); return e; }
    /// <summary>Sets MarginLeft, MarginRight to 0.125rem (2px at a 16px rem).</summary>
    public static T Mx0p5<T>(this T e) where T : IStyled { var s = e.Style; s.MarginLeft = Length.Rems(0.125f); s.MarginRight = Length.Rems(0.125f); return e; }
    /// <summary>Sets MarginLeft, MarginRight to 0.25rem (4px at a 16px rem).</summary>
    public static T Mx1<T>(this T e) where T : IStyled { var s = e.Style; s.MarginLeft = Length.Rems(0.25f); s.MarginRight = Length.Rems(0.25f); return e; }
    /// <summary>Sets MarginLeft, MarginRight to 0.375rem (6px at a 16px rem).</summary>
    public static T Mx1p5<T>(this T e) where T : IStyled { var s = e.Style; s.MarginLeft = Length.Rems(0.375f); s.MarginRight = Length.Rems(0.375f); return e; }
    /// <summary>Sets MarginLeft, MarginRight to 0.5rem (8px at a 16px rem).</summary>
    public static T Mx2<T>(this T e) where T : IStyled { var s = e.Style; s.MarginLeft = Length.Rems(0.5f); s.MarginRight = Length.Rems(0.5f); return e; }
    /// <summary>Sets MarginLeft, MarginRight to 0.625rem (10px at a 16px rem).</summary>
    public static T Mx2p5<T>(this T e) where T : IStyled { var s = e.Style; s.MarginLeft = Length.Rems(0.625f); s.MarginRight = Length.Rems(0.625f); return e; }
    /// <summary>Sets MarginLeft, MarginRight to 0.75rem (12px at a 16px rem).</summary>
    public static T Mx3<T>(this T e) where T : IStyled { var s = e.Style; s.MarginLeft = Length.Rems(0.75f); s.MarginRight = Length.Rems(0.75f); return e; }
    /// <summary>Sets MarginLeft, MarginRight to 0.875rem (14px at a 16px rem).</summary>
    public static T Mx3p5<T>(this T e) where T : IStyled { var s = e.Style; s.MarginLeft = Length.Rems(0.875f); s.MarginRight = Length.Rems(0.875f); return e; }
    /// <summary>Sets MarginLeft, MarginRight to 1rem (16px at a 16px rem).</summary>
    public static T Mx4<T>(this T e) where T : IStyled { var s = e.Style; s.MarginLeft = Length.Rems(1f); s.MarginRight = Length.Rems(1f); return e; }
    /// <summary>Sets MarginLeft, MarginRight to 1.25rem (20px at a 16px rem).</summary>
    public static T Mx5<T>(this T e) where T : IStyled { var s = e.Style; s.MarginLeft = Length.Rems(1.25f); s.MarginRight = Length.Rems(1.25f); return e; }
    /// <summary>Sets MarginLeft, MarginRight to 1.5rem (24px at a 16px rem).</summary>
    public static T Mx6<T>(this T e) where T : IStyled { var s = e.Style; s.MarginLeft = Length.Rems(1.5f); s.MarginRight = Length.Rems(1.5f); return e; }
    /// <summary>Sets MarginLeft, MarginRight to 1.75rem (28px at a 16px rem).</summary>
    public static T Mx7<T>(this T e) where T : IStyled { var s = e.Style; s.MarginLeft = Length.Rems(1.75f); s.MarginRight = Length.Rems(1.75f); return e; }
    /// <summary>Sets MarginLeft, MarginRight to 2rem (32px at a 16px rem).</summary>
    public static T Mx8<T>(this T e) where T : IStyled { var s = e.Style; s.MarginLeft = Length.Rems(2f); s.MarginRight = Length.Rems(2f); return e; }
    /// <summary>Sets MarginLeft, MarginRight to 2.25rem (36px at a 16px rem).</summary>
    public static T Mx9<T>(this T e) where T : IStyled { var s = e.Style; s.MarginLeft = Length.Rems(2.25f); s.MarginRight = Length.Rems(2.25f); return e; }
    /// <summary>Sets MarginLeft, MarginRight to 2.5rem (40px at a 16px rem).</summary>
    public static T Mx10<T>(this T e) where T : IStyled { var s = e.Style; s.MarginLeft = Length.Rems(2.5f); s.MarginRight = Length.Rems(2.5f); return e; }
    /// <summary>Sets MarginLeft, MarginRight to 2.75rem (44px at a 16px rem).</summary>
    public static T Mx11<T>(this T e) where T : IStyled { var s = e.Style; s.MarginLeft = Length.Rems(2.75f); s.MarginRight = Length.Rems(2.75f); return e; }
    /// <summary>Sets MarginLeft, MarginRight to 3rem (48px at a 16px rem).</summary>
    public static T Mx12<T>(this T e) where T : IStyled { var s = e.Style; s.MarginLeft = Length.Rems(3f); s.MarginRight = Length.Rems(3f); return e; }
    /// <summary>Sets MarginLeft, MarginRight to 4rem (64px at a 16px rem).</summary>
    public static T Mx16<T>(this T e) where T : IStyled { var s = e.Style; s.MarginLeft = Length.Rems(4f); s.MarginRight = Length.Rems(4f); return e; }
    /// <summary>Sets MarginLeft, MarginRight to 5rem (80px at a 16px rem).</summary>
    public static T Mx20<T>(this T e) where T : IStyled { var s = e.Style; s.MarginLeft = Length.Rems(5f); s.MarginRight = Length.Rems(5f); return e; }
    /// <summary>Sets MarginLeft, MarginRight to 6rem (96px at a 16px rem).</summary>
    public static T Mx24<T>(this T e) where T : IStyled { var s = e.Style; s.MarginLeft = Length.Rems(6f); s.MarginRight = Length.Rems(6f); return e; }
    /// <summary>Sets MarginLeft, MarginRight to 8rem (128px at a 16px rem).</summary>
    public static T Mx32<T>(this T e) where T : IStyled { var s = e.Style; s.MarginLeft = Length.Rems(8f); s.MarginRight = Length.Rems(8f); return e; }
    /// <summary>Sets MarginLeft, MarginRight to 10rem (160px at a 16px rem).</summary>
    public static T Mx40<T>(this T e) where T : IStyled { var s = e.Style; s.MarginLeft = Length.Rems(10f); s.MarginRight = Length.Rems(10f); return e; }
    /// <summary>Sets MarginLeft, MarginRight to 12rem (192px at a 16px rem).</summary>
    public static T Mx48<T>(this T e) where T : IStyled { var s = e.Style; s.MarginLeft = Length.Rems(12f); s.MarginRight = Length.Rems(12f); return e; }
    /// <summary>Sets MarginLeft, MarginRight to 14rem (224px at a 16px rem).</summary>
    public static T Mx56<T>(this T e) where T : IStyled { var s = e.Style; s.MarginLeft = Length.Rems(14f); s.MarginRight = Length.Rems(14f); return e; }
    /// <summary>Sets MarginLeft, MarginRight to 16rem (256px at a 16px rem).</summary>
    public static T Mx64<T>(this T e) where T : IStyled { var s = e.Style; s.MarginLeft = Length.Rems(16f); s.MarginRight = Length.Rems(16f); return e; }
    /// <summary>Sets MarginLeft, MarginRight to 18rem (288px at a 16px rem).</summary>
    public static T Mx72<T>(this T e) where T : IStyled { var s = e.Style; s.MarginLeft = Length.Rems(18f); s.MarginRight = Length.Rems(18f); return e; }
    /// <summary>Sets MarginLeft, MarginRight to 20rem (320px at a 16px rem).</summary>
    public static T Mx80<T>(this T e) where T : IStyled { var s = e.Style; s.MarginLeft = Length.Rems(20f); s.MarginRight = Length.Rems(20f); return e; }
    /// <summary>Sets MarginLeft, MarginRight to 24rem (384px at a 16px rem).</summary>
    public static T Mx96<T>(this T e) where T : IStyled { var s = e.Style; s.MarginLeft = Length.Rems(24f); s.MarginRight = Length.Rems(24f); return e; }
    /// <summary>Sets MarginLeft, MarginRight to 1px.</summary>
    public static T MxPx1<T>(this T e) where T : IStyled { var s = e.Style; s.MarginLeft = Length.Px(1); s.MarginRight = Length.Px(1); return e; }
    /// <summary>Sets MarginTop, MarginBottom.</summary>
    public static T My<T>(this T e, Length v) where T : IStyled { var s = e.Style; s.MarginTop = v; s.MarginBottom = v; return e; }
    /// <summary>Sets MarginTop, MarginBottom to 0.</summary>
    public static T My0<T>(this T e) where T : IStyled { var s = e.Style; s.MarginTop = Length.Rems(0f); s.MarginBottom = Length.Rems(0f); return e; }
    /// <summary>Sets MarginTop, MarginBottom to 0.125rem (2px at a 16px rem).</summary>
    public static T My0p5<T>(this T e) where T : IStyled { var s = e.Style; s.MarginTop = Length.Rems(0.125f); s.MarginBottom = Length.Rems(0.125f); return e; }
    /// <summary>Sets MarginTop, MarginBottom to 0.25rem (4px at a 16px rem).</summary>
    public static T My1<T>(this T e) where T : IStyled { var s = e.Style; s.MarginTop = Length.Rems(0.25f); s.MarginBottom = Length.Rems(0.25f); return e; }
    /// <summary>Sets MarginTop, MarginBottom to 0.375rem (6px at a 16px rem).</summary>
    public static T My1p5<T>(this T e) where T : IStyled { var s = e.Style; s.MarginTop = Length.Rems(0.375f); s.MarginBottom = Length.Rems(0.375f); return e; }
    /// <summary>Sets MarginTop, MarginBottom to 0.5rem (8px at a 16px rem).</summary>
    public static T My2<T>(this T e) where T : IStyled { var s = e.Style; s.MarginTop = Length.Rems(0.5f); s.MarginBottom = Length.Rems(0.5f); return e; }
    /// <summary>Sets MarginTop, MarginBottom to 0.625rem (10px at a 16px rem).</summary>
    public static T My2p5<T>(this T e) where T : IStyled { var s = e.Style; s.MarginTop = Length.Rems(0.625f); s.MarginBottom = Length.Rems(0.625f); return e; }
    /// <summary>Sets MarginTop, MarginBottom to 0.75rem (12px at a 16px rem).</summary>
    public static T My3<T>(this T e) where T : IStyled { var s = e.Style; s.MarginTop = Length.Rems(0.75f); s.MarginBottom = Length.Rems(0.75f); return e; }
    /// <summary>Sets MarginTop, MarginBottom to 0.875rem (14px at a 16px rem).</summary>
    public static T My3p5<T>(this T e) where T : IStyled { var s = e.Style; s.MarginTop = Length.Rems(0.875f); s.MarginBottom = Length.Rems(0.875f); return e; }
    /// <summary>Sets MarginTop, MarginBottom to 1rem (16px at a 16px rem).</summary>
    public static T My4<T>(this T e) where T : IStyled { var s = e.Style; s.MarginTop = Length.Rems(1f); s.MarginBottom = Length.Rems(1f); return e; }
    /// <summary>Sets MarginTop, MarginBottom to 1.25rem (20px at a 16px rem).</summary>
    public static T My5<T>(this T e) where T : IStyled { var s = e.Style; s.MarginTop = Length.Rems(1.25f); s.MarginBottom = Length.Rems(1.25f); return e; }
    /// <summary>Sets MarginTop, MarginBottom to 1.5rem (24px at a 16px rem).</summary>
    public static T My6<T>(this T e) where T : IStyled { var s = e.Style; s.MarginTop = Length.Rems(1.5f); s.MarginBottom = Length.Rems(1.5f); return e; }
    /// <summary>Sets MarginTop, MarginBottom to 1.75rem (28px at a 16px rem).</summary>
    public static T My7<T>(this T e) where T : IStyled { var s = e.Style; s.MarginTop = Length.Rems(1.75f); s.MarginBottom = Length.Rems(1.75f); return e; }
    /// <summary>Sets MarginTop, MarginBottom to 2rem (32px at a 16px rem).</summary>
    public static T My8<T>(this T e) where T : IStyled { var s = e.Style; s.MarginTop = Length.Rems(2f); s.MarginBottom = Length.Rems(2f); return e; }
    /// <summary>Sets MarginTop, MarginBottom to 2.25rem (36px at a 16px rem).</summary>
    public static T My9<T>(this T e) where T : IStyled { var s = e.Style; s.MarginTop = Length.Rems(2.25f); s.MarginBottom = Length.Rems(2.25f); return e; }
    /// <summary>Sets MarginTop, MarginBottom to 2.5rem (40px at a 16px rem).</summary>
    public static T My10<T>(this T e) where T : IStyled { var s = e.Style; s.MarginTop = Length.Rems(2.5f); s.MarginBottom = Length.Rems(2.5f); return e; }
    /// <summary>Sets MarginTop, MarginBottom to 2.75rem (44px at a 16px rem).</summary>
    public static T My11<T>(this T e) where T : IStyled { var s = e.Style; s.MarginTop = Length.Rems(2.75f); s.MarginBottom = Length.Rems(2.75f); return e; }
    /// <summary>Sets MarginTop, MarginBottom to 3rem (48px at a 16px rem).</summary>
    public static T My12<T>(this T e) where T : IStyled { var s = e.Style; s.MarginTop = Length.Rems(3f); s.MarginBottom = Length.Rems(3f); return e; }
    /// <summary>Sets MarginTop, MarginBottom to 4rem (64px at a 16px rem).</summary>
    public static T My16<T>(this T e) where T : IStyled { var s = e.Style; s.MarginTop = Length.Rems(4f); s.MarginBottom = Length.Rems(4f); return e; }
    /// <summary>Sets MarginTop, MarginBottom to 5rem (80px at a 16px rem).</summary>
    public static T My20<T>(this T e) where T : IStyled { var s = e.Style; s.MarginTop = Length.Rems(5f); s.MarginBottom = Length.Rems(5f); return e; }
    /// <summary>Sets MarginTop, MarginBottom to 6rem (96px at a 16px rem).</summary>
    public static T My24<T>(this T e) where T : IStyled { var s = e.Style; s.MarginTop = Length.Rems(6f); s.MarginBottom = Length.Rems(6f); return e; }
    /// <summary>Sets MarginTop, MarginBottom to 8rem (128px at a 16px rem).</summary>
    public static T My32<T>(this T e) where T : IStyled { var s = e.Style; s.MarginTop = Length.Rems(8f); s.MarginBottom = Length.Rems(8f); return e; }
    /// <summary>Sets MarginTop, MarginBottom to 10rem (160px at a 16px rem).</summary>
    public static T My40<T>(this T e) where T : IStyled { var s = e.Style; s.MarginTop = Length.Rems(10f); s.MarginBottom = Length.Rems(10f); return e; }
    /// <summary>Sets MarginTop, MarginBottom to 12rem (192px at a 16px rem).</summary>
    public static T My48<T>(this T e) where T : IStyled { var s = e.Style; s.MarginTop = Length.Rems(12f); s.MarginBottom = Length.Rems(12f); return e; }
    /// <summary>Sets MarginTop, MarginBottom to 14rem (224px at a 16px rem).</summary>
    public static T My56<T>(this T e) where T : IStyled { var s = e.Style; s.MarginTop = Length.Rems(14f); s.MarginBottom = Length.Rems(14f); return e; }
    /// <summary>Sets MarginTop, MarginBottom to 16rem (256px at a 16px rem).</summary>
    public static T My64<T>(this T e) where T : IStyled { var s = e.Style; s.MarginTop = Length.Rems(16f); s.MarginBottom = Length.Rems(16f); return e; }
    /// <summary>Sets MarginTop, MarginBottom to 18rem (288px at a 16px rem).</summary>
    public static T My72<T>(this T e) where T : IStyled { var s = e.Style; s.MarginTop = Length.Rems(18f); s.MarginBottom = Length.Rems(18f); return e; }
    /// <summary>Sets MarginTop, MarginBottom to 20rem (320px at a 16px rem).</summary>
    public static T My80<T>(this T e) where T : IStyled { var s = e.Style; s.MarginTop = Length.Rems(20f); s.MarginBottom = Length.Rems(20f); return e; }
    /// <summary>Sets MarginTop, MarginBottom to 24rem (384px at a 16px rem).</summary>
    public static T My96<T>(this T e) where T : IStyled { var s = e.Style; s.MarginTop = Length.Rems(24f); s.MarginBottom = Length.Rems(24f); return e; }
    /// <summary>Sets MarginTop, MarginBottom to 1px.</summary>
    public static T MyPx1<T>(this T e) where T : IStyled { var s = e.Style; s.MarginTop = Length.Px(1); s.MarginBottom = Length.Px(1); return e; }
    /// <summary>Sets MarginTop.</summary>
    public static T Mt<T>(this T e, Length v) where T : IStyled { var s = e.Style; s.MarginTop = v; return e; }
    /// <summary>Sets MarginTop to 0.</summary>
    public static T Mt0<T>(this T e) where T : IStyled { var s = e.Style; s.MarginTop = Length.Rems(0f); return e; }
    /// <summary>Sets MarginTop to 0.125rem (2px at a 16px rem).</summary>
    public static T Mt0p5<T>(this T e) where T : IStyled { var s = e.Style; s.MarginTop = Length.Rems(0.125f); return e; }
    /// <summary>Sets MarginTop to 0.25rem (4px at a 16px rem).</summary>
    public static T Mt1<T>(this T e) where T : IStyled { var s = e.Style; s.MarginTop = Length.Rems(0.25f); return e; }
    /// <summary>Sets MarginTop to 0.375rem (6px at a 16px rem).</summary>
    public static T Mt1p5<T>(this T e) where T : IStyled { var s = e.Style; s.MarginTop = Length.Rems(0.375f); return e; }
    /// <summary>Sets MarginTop to 0.5rem (8px at a 16px rem).</summary>
    public static T Mt2<T>(this T e) where T : IStyled { var s = e.Style; s.MarginTop = Length.Rems(0.5f); return e; }
    /// <summary>Sets MarginTop to 0.625rem (10px at a 16px rem).</summary>
    public static T Mt2p5<T>(this T e) where T : IStyled { var s = e.Style; s.MarginTop = Length.Rems(0.625f); return e; }
    /// <summary>Sets MarginTop to 0.75rem (12px at a 16px rem).</summary>
    public static T Mt3<T>(this T e) where T : IStyled { var s = e.Style; s.MarginTop = Length.Rems(0.75f); return e; }
    /// <summary>Sets MarginTop to 0.875rem (14px at a 16px rem).</summary>
    public static T Mt3p5<T>(this T e) where T : IStyled { var s = e.Style; s.MarginTop = Length.Rems(0.875f); return e; }
    /// <summary>Sets MarginTop to 1rem (16px at a 16px rem).</summary>
    public static T Mt4<T>(this T e) where T : IStyled { var s = e.Style; s.MarginTop = Length.Rems(1f); return e; }
    /// <summary>Sets MarginTop to 1.25rem (20px at a 16px rem).</summary>
    public static T Mt5<T>(this T e) where T : IStyled { var s = e.Style; s.MarginTop = Length.Rems(1.25f); return e; }
    /// <summary>Sets MarginTop to 1.5rem (24px at a 16px rem).</summary>
    public static T Mt6<T>(this T e) where T : IStyled { var s = e.Style; s.MarginTop = Length.Rems(1.5f); return e; }
    /// <summary>Sets MarginTop to 1.75rem (28px at a 16px rem).</summary>
    public static T Mt7<T>(this T e) where T : IStyled { var s = e.Style; s.MarginTop = Length.Rems(1.75f); return e; }
    /// <summary>Sets MarginTop to 2rem (32px at a 16px rem).</summary>
    public static T Mt8<T>(this T e) where T : IStyled { var s = e.Style; s.MarginTop = Length.Rems(2f); return e; }
    /// <summary>Sets MarginTop to 2.25rem (36px at a 16px rem).</summary>
    public static T Mt9<T>(this T e) where T : IStyled { var s = e.Style; s.MarginTop = Length.Rems(2.25f); return e; }
    /// <summary>Sets MarginTop to 2.5rem (40px at a 16px rem).</summary>
    public static T Mt10<T>(this T e) where T : IStyled { var s = e.Style; s.MarginTop = Length.Rems(2.5f); return e; }
    /// <summary>Sets MarginTop to 2.75rem (44px at a 16px rem).</summary>
    public static T Mt11<T>(this T e) where T : IStyled { var s = e.Style; s.MarginTop = Length.Rems(2.75f); return e; }
    /// <summary>Sets MarginTop to 3rem (48px at a 16px rem).</summary>
    public static T Mt12<T>(this T e) where T : IStyled { var s = e.Style; s.MarginTop = Length.Rems(3f); return e; }
    /// <summary>Sets MarginTop to 4rem (64px at a 16px rem).</summary>
    public static T Mt16<T>(this T e) where T : IStyled { var s = e.Style; s.MarginTop = Length.Rems(4f); return e; }
    /// <summary>Sets MarginTop to 5rem (80px at a 16px rem).</summary>
    public static T Mt20<T>(this T e) where T : IStyled { var s = e.Style; s.MarginTop = Length.Rems(5f); return e; }
    /// <summary>Sets MarginTop to 6rem (96px at a 16px rem).</summary>
    public static T Mt24<T>(this T e) where T : IStyled { var s = e.Style; s.MarginTop = Length.Rems(6f); return e; }
    /// <summary>Sets MarginTop to 8rem (128px at a 16px rem).</summary>
    public static T Mt32<T>(this T e) where T : IStyled { var s = e.Style; s.MarginTop = Length.Rems(8f); return e; }
    /// <summary>Sets MarginTop to 10rem (160px at a 16px rem).</summary>
    public static T Mt40<T>(this T e) where T : IStyled { var s = e.Style; s.MarginTop = Length.Rems(10f); return e; }
    /// <summary>Sets MarginTop to 12rem (192px at a 16px rem).</summary>
    public static T Mt48<T>(this T e) where T : IStyled { var s = e.Style; s.MarginTop = Length.Rems(12f); return e; }
    /// <summary>Sets MarginTop to 14rem (224px at a 16px rem).</summary>
    public static T Mt56<T>(this T e) where T : IStyled { var s = e.Style; s.MarginTop = Length.Rems(14f); return e; }
    /// <summary>Sets MarginTop to 16rem (256px at a 16px rem).</summary>
    public static T Mt64<T>(this T e) where T : IStyled { var s = e.Style; s.MarginTop = Length.Rems(16f); return e; }
    /// <summary>Sets MarginTop to 18rem (288px at a 16px rem).</summary>
    public static T Mt72<T>(this T e) where T : IStyled { var s = e.Style; s.MarginTop = Length.Rems(18f); return e; }
    /// <summary>Sets MarginTop to 20rem (320px at a 16px rem).</summary>
    public static T Mt80<T>(this T e) where T : IStyled { var s = e.Style; s.MarginTop = Length.Rems(20f); return e; }
    /// <summary>Sets MarginTop to 24rem (384px at a 16px rem).</summary>
    public static T Mt96<T>(this T e) where T : IStyled { var s = e.Style; s.MarginTop = Length.Rems(24f); return e; }
    /// <summary>Sets MarginTop to 1px.</summary>
    public static T MtPx1<T>(this T e) where T : IStyled { var s = e.Style; s.MarginTop = Length.Px(1); return e; }
    /// <summary>Sets MarginRight.</summary>
    public static T Mr<T>(this T e, Length v) where T : IStyled { var s = e.Style; s.MarginRight = v; return e; }
    /// <summary>Sets MarginRight to 0.</summary>
    public static T Mr0<T>(this T e) where T : IStyled { var s = e.Style; s.MarginRight = Length.Rems(0f); return e; }
    /// <summary>Sets MarginRight to 0.125rem (2px at a 16px rem).</summary>
    public static T Mr0p5<T>(this T e) where T : IStyled { var s = e.Style; s.MarginRight = Length.Rems(0.125f); return e; }
    /// <summary>Sets MarginRight to 0.25rem (4px at a 16px rem).</summary>
    public static T Mr1<T>(this T e) where T : IStyled { var s = e.Style; s.MarginRight = Length.Rems(0.25f); return e; }
    /// <summary>Sets MarginRight to 0.375rem (6px at a 16px rem).</summary>
    public static T Mr1p5<T>(this T e) where T : IStyled { var s = e.Style; s.MarginRight = Length.Rems(0.375f); return e; }
    /// <summary>Sets MarginRight to 0.5rem (8px at a 16px rem).</summary>
    public static T Mr2<T>(this T e) where T : IStyled { var s = e.Style; s.MarginRight = Length.Rems(0.5f); return e; }
    /// <summary>Sets MarginRight to 0.625rem (10px at a 16px rem).</summary>
    public static T Mr2p5<T>(this T e) where T : IStyled { var s = e.Style; s.MarginRight = Length.Rems(0.625f); return e; }
    /// <summary>Sets MarginRight to 0.75rem (12px at a 16px rem).</summary>
    public static T Mr3<T>(this T e) where T : IStyled { var s = e.Style; s.MarginRight = Length.Rems(0.75f); return e; }
    /// <summary>Sets MarginRight to 0.875rem (14px at a 16px rem).</summary>
    public static T Mr3p5<T>(this T e) where T : IStyled { var s = e.Style; s.MarginRight = Length.Rems(0.875f); return e; }
    /// <summary>Sets MarginRight to 1rem (16px at a 16px rem).</summary>
    public static T Mr4<T>(this T e) where T : IStyled { var s = e.Style; s.MarginRight = Length.Rems(1f); return e; }
    /// <summary>Sets MarginRight to 1.25rem (20px at a 16px rem).</summary>
    public static T Mr5<T>(this T e) where T : IStyled { var s = e.Style; s.MarginRight = Length.Rems(1.25f); return e; }
    /// <summary>Sets MarginRight to 1.5rem (24px at a 16px rem).</summary>
    public static T Mr6<T>(this T e) where T : IStyled { var s = e.Style; s.MarginRight = Length.Rems(1.5f); return e; }
    /// <summary>Sets MarginRight to 1.75rem (28px at a 16px rem).</summary>
    public static T Mr7<T>(this T e) where T : IStyled { var s = e.Style; s.MarginRight = Length.Rems(1.75f); return e; }
    /// <summary>Sets MarginRight to 2rem (32px at a 16px rem).</summary>
    public static T Mr8<T>(this T e) where T : IStyled { var s = e.Style; s.MarginRight = Length.Rems(2f); return e; }
    /// <summary>Sets MarginRight to 2.25rem (36px at a 16px rem).</summary>
    public static T Mr9<T>(this T e) where T : IStyled { var s = e.Style; s.MarginRight = Length.Rems(2.25f); return e; }
    /// <summary>Sets MarginRight to 2.5rem (40px at a 16px rem).</summary>
    public static T Mr10<T>(this T e) where T : IStyled { var s = e.Style; s.MarginRight = Length.Rems(2.5f); return e; }
    /// <summary>Sets MarginRight to 2.75rem (44px at a 16px rem).</summary>
    public static T Mr11<T>(this T e) where T : IStyled { var s = e.Style; s.MarginRight = Length.Rems(2.75f); return e; }
    /// <summary>Sets MarginRight to 3rem (48px at a 16px rem).</summary>
    public static T Mr12<T>(this T e) where T : IStyled { var s = e.Style; s.MarginRight = Length.Rems(3f); return e; }
    /// <summary>Sets MarginRight to 4rem (64px at a 16px rem).</summary>
    public static T Mr16<T>(this T e) where T : IStyled { var s = e.Style; s.MarginRight = Length.Rems(4f); return e; }
    /// <summary>Sets MarginRight to 5rem (80px at a 16px rem).</summary>
    public static T Mr20<T>(this T e) where T : IStyled { var s = e.Style; s.MarginRight = Length.Rems(5f); return e; }
    /// <summary>Sets MarginRight to 6rem (96px at a 16px rem).</summary>
    public static T Mr24<T>(this T e) where T : IStyled { var s = e.Style; s.MarginRight = Length.Rems(6f); return e; }
    /// <summary>Sets MarginRight to 8rem (128px at a 16px rem).</summary>
    public static T Mr32<T>(this T e) where T : IStyled { var s = e.Style; s.MarginRight = Length.Rems(8f); return e; }
    /// <summary>Sets MarginRight to 10rem (160px at a 16px rem).</summary>
    public static T Mr40<T>(this T e) where T : IStyled { var s = e.Style; s.MarginRight = Length.Rems(10f); return e; }
    /// <summary>Sets MarginRight to 12rem (192px at a 16px rem).</summary>
    public static T Mr48<T>(this T e) where T : IStyled { var s = e.Style; s.MarginRight = Length.Rems(12f); return e; }
    /// <summary>Sets MarginRight to 14rem (224px at a 16px rem).</summary>
    public static T Mr56<T>(this T e) where T : IStyled { var s = e.Style; s.MarginRight = Length.Rems(14f); return e; }
    /// <summary>Sets MarginRight to 16rem (256px at a 16px rem).</summary>
    public static T Mr64<T>(this T e) where T : IStyled { var s = e.Style; s.MarginRight = Length.Rems(16f); return e; }
    /// <summary>Sets MarginRight to 18rem (288px at a 16px rem).</summary>
    public static T Mr72<T>(this T e) where T : IStyled { var s = e.Style; s.MarginRight = Length.Rems(18f); return e; }
    /// <summary>Sets MarginRight to 20rem (320px at a 16px rem).</summary>
    public static T Mr80<T>(this T e) where T : IStyled { var s = e.Style; s.MarginRight = Length.Rems(20f); return e; }
    /// <summary>Sets MarginRight to 24rem (384px at a 16px rem).</summary>
    public static T Mr96<T>(this T e) where T : IStyled { var s = e.Style; s.MarginRight = Length.Rems(24f); return e; }
    /// <summary>Sets MarginRight to 1px.</summary>
    public static T MrPx1<T>(this T e) where T : IStyled { var s = e.Style; s.MarginRight = Length.Px(1); return e; }
    /// <summary>Sets MarginBottom.</summary>
    public static T Mb<T>(this T e, Length v) where T : IStyled { var s = e.Style; s.MarginBottom = v; return e; }
    /// <summary>Sets MarginBottom to 0.</summary>
    public static T Mb0<T>(this T e) where T : IStyled { var s = e.Style; s.MarginBottom = Length.Rems(0f); return e; }
    /// <summary>Sets MarginBottom to 0.125rem (2px at a 16px rem).</summary>
    public static T Mb0p5<T>(this T e) where T : IStyled { var s = e.Style; s.MarginBottom = Length.Rems(0.125f); return e; }
    /// <summary>Sets MarginBottom to 0.25rem (4px at a 16px rem).</summary>
    public static T Mb1<T>(this T e) where T : IStyled { var s = e.Style; s.MarginBottom = Length.Rems(0.25f); return e; }
    /// <summary>Sets MarginBottom to 0.375rem (6px at a 16px rem).</summary>
    public static T Mb1p5<T>(this T e) where T : IStyled { var s = e.Style; s.MarginBottom = Length.Rems(0.375f); return e; }
    /// <summary>Sets MarginBottom to 0.5rem (8px at a 16px rem).</summary>
    public static T Mb2<T>(this T e) where T : IStyled { var s = e.Style; s.MarginBottom = Length.Rems(0.5f); return e; }
    /// <summary>Sets MarginBottom to 0.625rem (10px at a 16px rem).</summary>
    public static T Mb2p5<T>(this T e) where T : IStyled { var s = e.Style; s.MarginBottom = Length.Rems(0.625f); return e; }
    /// <summary>Sets MarginBottom to 0.75rem (12px at a 16px rem).</summary>
    public static T Mb3<T>(this T e) where T : IStyled { var s = e.Style; s.MarginBottom = Length.Rems(0.75f); return e; }
    /// <summary>Sets MarginBottom to 0.875rem (14px at a 16px rem).</summary>
    public static T Mb3p5<T>(this T e) where T : IStyled { var s = e.Style; s.MarginBottom = Length.Rems(0.875f); return e; }
    /// <summary>Sets MarginBottom to 1rem (16px at a 16px rem).</summary>
    public static T Mb4<T>(this T e) where T : IStyled { var s = e.Style; s.MarginBottom = Length.Rems(1f); return e; }
    /// <summary>Sets MarginBottom to 1.25rem (20px at a 16px rem).</summary>
    public static T Mb5<T>(this T e) where T : IStyled { var s = e.Style; s.MarginBottom = Length.Rems(1.25f); return e; }
    /// <summary>Sets MarginBottom to 1.5rem (24px at a 16px rem).</summary>
    public static T Mb6<T>(this T e) where T : IStyled { var s = e.Style; s.MarginBottom = Length.Rems(1.5f); return e; }
    /// <summary>Sets MarginBottom to 1.75rem (28px at a 16px rem).</summary>
    public static T Mb7<T>(this T e) where T : IStyled { var s = e.Style; s.MarginBottom = Length.Rems(1.75f); return e; }
    /// <summary>Sets MarginBottom to 2rem (32px at a 16px rem).</summary>
    public static T Mb8<T>(this T e) where T : IStyled { var s = e.Style; s.MarginBottom = Length.Rems(2f); return e; }
    /// <summary>Sets MarginBottom to 2.25rem (36px at a 16px rem).</summary>
    public static T Mb9<T>(this T e) where T : IStyled { var s = e.Style; s.MarginBottom = Length.Rems(2.25f); return e; }
    /// <summary>Sets MarginBottom to 2.5rem (40px at a 16px rem).</summary>
    public static T Mb10<T>(this T e) where T : IStyled { var s = e.Style; s.MarginBottom = Length.Rems(2.5f); return e; }
    /// <summary>Sets MarginBottom to 2.75rem (44px at a 16px rem).</summary>
    public static T Mb11<T>(this T e) where T : IStyled { var s = e.Style; s.MarginBottom = Length.Rems(2.75f); return e; }
    /// <summary>Sets MarginBottom to 3rem (48px at a 16px rem).</summary>
    public static T Mb12<T>(this T e) where T : IStyled { var s = e.Style; s.MarginBottom = Length.Rems(3f); return e; }
    /// <summary>Sets MarginBottom to 4rem (64px at a 16px rem).</summary>
    public static T Mb16<T>(this T e) where T : IStyled { var s = e.Style; s.MarginBottom = Length.Rems(4f); return e; }
    /// <summary>Sets MarginBottom to 5rem (80px at a 16px rem).</summary>
    public static T Mb20<T>(this T e) where T : IStyled { var s = e.Style; s.MarginBottom = Length.Rems(5f); return e; }
    /// <summary>Sets MarginBottom to 6rem (96px at a 16px rem).</summary>
    public static T Mb24<T>(this T e) where T : IStyled { var s = e.Style; s.MarginBottom = Length.Rems(6f); return e; }
    /// <summary>Sets MarginBottom to 8rem (128px at a 16px rem).</summary>
    public static T Mb32<T>(this T e) where T : IStyled { var s = e.Style; s.MarginBottom = Length.Rems(8f); return e; }
    /// <summary>Sets MarginBottom to 10rem (160px at a 16px rem).</summary>
    public static T Mb40<T>(this T e) where T : IStyled { var s = e.Style; s.MarginBottom = Length.Rems(10f); return e; }
    /// <summary>Sets MarginBottom to 12rem (192px at a 16px rem).</summary>
    public static T Mb48<T>(this T e) where T : IStyled { var s = e.Style; s.MarginBottom = Length.Rems(12f); return e; }
    /// <summary>Sets MarginBottom to 14rem (224px at a 16px rem).</summary>
    public static T Mb56<T>(this T e) where T : IStyled { var s = e.Style; s.MarginBottom = Length.Rems(14f); return e; }
    /// <summary>Sets MarginBottom to 16rem (256px at a 16px rem).</summary>
    public static T Mb64<T>(this T e) where T : IStyled { var s = e.Style; s.MarginBottom = Length.Rems(16f); return e; }
    /// <summary>Sets MarginBottom to 18rem (288px at a 16px rem).</summary>
    public static T Mb72<T>(this T e) where T : IStyled { var s = e.Style; s.MarginBottom = Length.Rems(18f); return e; }
    /// <summary>Sets MarginBottom to 20rem (320px at a 16px rem).</summary>
    public static T Mb80<T>(this T e) where T : IStyled { var s = e.Style; s.MarginBottom = Length.Rems(20f); return e; }
    /// <summary>Sets MarginBottom to 24rem (384px at a 16px rem).</summary>
    public static T Mb96<T>(this T e) where T : IStyled { var s = e.Style; s.MarginBottom = Length.Rems(24f); return e; }
    /// <summary>Sets MarginBottom to 1px.</summary>
    public static T MbPx1<T>(this T e) where T : IStyled { var s = e.Style; s.MarginBottom = Length.Px(1); return e; }
    /// <summary>Sets MarginLeft.</summary>
    public static T Ml<T>(this T e, Length v) where T : IStyled { var s = e.Style; s.MarginLeft = v; return e; }
    /// <summary>Sets MarginLeft to 0.</summary>
    public static T Ml0<T>(this T e) where T : IStyled { var s = e.Style; s.MarginLeft = Length.Rems(0f); return e; }
    /// <summary>Sets MarginLeft to 0.125rem (2px at a 16px rem).</summary>
    public static T Ml0p5<T>(this T e) where T : IStyled { var s = e.Style; s.MarginLeft = Length.Rems(0.125f); return e; }
    /// <summary>Sets MarginLeft to 0.25rem (4px at a 16px rem).</summary>
    public static T Ml1<T>(this T e) where T : IStyled { var s = e.Style; s.MarginLeft = Length.Rems(0.25f); return e; }
    /// <summary>Sets MarginLeft to 0.375rem (6px at a 16px rem).</summary>
    public static T Ml1p5<T>(this T e) where T : IStyled { var s = e.Style; s.MarginLeft = Length.Rems(0.375f); return e; }
    /// <summary>Sets MarginLeft to 0.5rem (8px at a 16px rem).</summary>
    public static T Ml2<T>(this T e) where T : IStyled { var s = e.Style; s.MarginLeft = Length.Rems(0.5f); return e; }
    /// <summary>Sets MarginLeft to 0.625rem (10px at a 16px rem).</summary>
    public static T Ml2p5<T>(this T e) where T : IStyled { var s = e.Style; s.MarginLeft = Length.Rems(0.625f); return e; }
    /// <summary>Sets MarginLeft to 0.75rem (12px at a 16px rem).</summary>
    public static T Ml3<T>(this T e) where T : IStyled { var s = e.Style; s.MarginLeft = Length.Rems(0.75f); return e; }
    /// <summary>Sets MarginLeft to 0.875rem (14px at a 16px rem).</summary>
    public static T Ml3p5<T>(this T e) where T : IStyled { var s = e.Style; s.MarginLeft = Length.Rems(0.875f); return e; }
    /// <summary>Sets MarginLeft to 1rem (16px at a 16px rem).</summary>
    public static T Ml4<T>(this T e) where T : IStyled { var s = e.Style; s.MarginLeft = Length.Rems(1f); return e; }
    /// <summary>Sets MarginLeft to 1.25rem (20px at a 16px rem).</summary>
    public static T Ml5<T>(this T e) where T : IStyled { var s = e.Style; s.MarginLeft = Length.Rems(1.25f); return e; }
    /// <summary>Sets MarginLeft to 1.5rem (24px at a 16px rem).</summary>
    public static T Ml6<T>(this T e) where T : IStyled { var s = e.Style; s.MarginLeft = Length.Rems(1.5f); return e; }
    /// <summary>Sets MarginLeft to 1.75rem (28px at a 16px rem).</summary>
    public static T Ml7<T>(this T e) where T : IStyled { var s = e.Style; s.MarginLeft = Length.Rems(1.75f); return e; }
    /// <summary>Sets MarginLeft to 2rem (32px at a 16px rem).</summary>
    public static T Ml8<T>(this T e) where T : IStyled { var s = e.Style; s.MarginLeft = Length.Rems(2f); return e; }
    /// <summary>Sets MarginLeft to 2.25rem (36px at a 16px rem).</summary>
    public static T Ml9<T>(this T e) where T : IStyled { var s = e.Style; s.MarginLeft = Length.Rems(2.25f); return e; }
    /// <summary>Sets MarginLeft to 2.5rem (40px at a 16px rem).</summary>
    public static T Ml10<T>(this T e) where T : IStyled { var s = e.Style; s.MarginLeft = Length.Rems(2.5f); return e; }
    /// <summary>Sets MarginLeft to 2.75rem (44px at a 16px rem).</summary>
    public static T Ml11<T>(this T e) where T : IStyled { var s = e.Style; s.MarginLeft = Length.Rems(2.75f); return e; }
    /// <summary>Sets MarginLeft to 3rem (48px at a 16px rem).</summary>
    public static T Ml12<T>(this T e) where T : IStyled { var s = e.Style; s.MarginLeft = Length.Rems(3f); return e; }
    /// <summary>Sets MarginLeft to 4rem (64px at a 16px rem).</summary>
    public static T Ml16<T>(this T e) where T : IStyled { var s = e.Style; s.MarginLeft = Length.Rems(4f); return e; }
    /// <summary>Sets MarginLeft to 5rem (80px at a 16px rem).</summary>
    public static T Ml20<T>(this T e) where T : IStyled { var s = e.Style; s.MarginLeft = Length.Rems(5f); return e; }
    /// <summary>Sets MarginLeft to 6rem (96px at a 16px rem).</summary>
    public static T Ml24<T>(this T e) where T : IStyled { var s = e.Style; s.MarginLeft = Length.Rems(6f); return e; }
    /// <summary>Sets MarginLeft to 8rem (128px at a 16px rem).</summary>
    public static T Ml32<T>(this T e) where T : IStyled { var s = e.Style; s.MarginLeft = Length.Rems(8f); return e; }
    /// <summary>Sets MarginLeft to 10rem (160px at a 16px rem).</summary>
    public static T Ml40<T>(this T e) where T : IStyled { var s = e.Style; s.MarginLeft = Length.Rems(10f); return e; }
    /// <summary>Sets MarginLeft to 12rem (192px at a 16px rem).</summary>
    public static T Ml48<T>(this T e) where T : IStyled { var s = e.Style; s.MarginLeft = Length.Rems(12f); return e; }
    /// <summary>Sets MarginLeft to 14rem (224px at a 16px rem).</summary>
    public static T Ml56<T>(this T e) where T : IStyled { var s = e.Style; s.MarginLeft = Length.Rems(14f); return e; }
    /// <summary>Sets MarginLeft to 16rem (256px at a 16px rem).</summary>
    public static T Ml64<T>(this T e) where T : IStyled { var s = e.Style; s.MarginLeft = Length.Rems(16f); return e; }
    /// <summary>Sets MarginLeft to 18rem (288px at a 16px rem).</summary>
    public static T Ml72<T>(this T e) where T : IStyled { var s = e.Style; s.MarginLeft = Length.Rems(18f); return e; }
    /// <summary>Sets MarginLeft to 20rem (320px at a 16px rem).</summary>
    public static T Ml80<T>(this T e) where T : IStyled { var s = e.Style; s.MarginLeft = Length.Rems(20f); return e; }
    /// <summary>Sets MarginLeft to 24rem (384px at a 16px rem).</summary>
    public static T Ml96<T>(this T e) where T : IStyled { var s = e.Style; s.MarginLeft = Length.Rems(24f); return e; }
    /// <summary>Sets MarginLeft to 1px.</summary>
    public static T MlPx1<T>(this T e) where T : IStyled { var s = e.Style; s.MarginLeft = Length.Px(1); return e; }
    /// <summary>Sets GapX, GapY.</summary>
    public static T Gap<T>(this T e, Length v) where T : IStyled { var s = e.Style; s.GapX = v; s.GapY = v; return e; }
    /// <summary>Sets GapX, GapY to 0.</summary>
    public static T Gap0<T>(this T e) where T : IStyled { var s = e.Style; s.GapX = Length.Rems(0f); s.GapY = Length.Rems(0f); return e; }
    /// <summary>Sets GapX, GapY to 0.125rem (2px at a 16px rem).</summary>
    public static T Gap0p5<T>(this T e) where T : IStyled { var s = e.Style; s.GapX = Length.Rems(0.125f); s.GapY = Length.Rems(0.125f); return e; }
    /// <summary>Sets GapX, GapY to 0.25rem (4px at a 16px rem).</summary>
    public static T Gap1<T>(this T e) where T : IStyled { var s = e.Style; s.GapX = Length.Rems(0.25f); s.GapY = Length.Rems(0.25f); return e; }
    /// <summary>Sets GapX, GapY to 0.375rem (6px at a 16px rem).</summary>
    public static T Gap1p5<T>(this T e) where T : IStyled { var s = e.Style; s.GapX = Length.Rems(0.375f); s.GapY = Length.Rems(0.375f); return e; }
    /// <summary>Sets GapX, GapY to 0.5rem (8px at a 16px rem).</summary>
    public static T Gap2<T>(this T e) where T : IStyled { var s = e.Style; s.GapX = Length.Rems(0.5f); s.GapY = Length.Rems(0.5f); return e; }
    /// <summary>Sets GapX, GapY to 0.625rem (10px at a 16px rem).</summary>
    public static T Gap2p5<T>(this T e) where T : IStyled { var s = e.Style; s.GapX = Length.Rems(0.625f); s.GapY = Length.Rems(0.625f); return e; }
    /// <summary>Sets GapX, GapY to 0.75rem (12px at a 16px rem).</summary>
    public static T Gap3<T>(this T e) where T : IStyled { var s = e.Style; s.GapX = Length.Rems(0.75f); s.GapY = Length.Rems(0.75f); return e; }
    /// <summary>Sets GapX, GapY to 0.875rem (14px at a 16px rem).</summary>
    public static T Gap3p5<T>(this T e) where T : IStyled { var s = e.Style; s.GapX = Length.Rems(0.875f); s.GapY = Length.Rems(0.875f); return e; }
    /// <summary>Sets GapX, GapY to 1rem (16px at a 16px rem).</summary>
    public static T Gap4<T>(this T e) where T : IStyled { var s = e.Style; s.GapX = Length.Rems(1f); s.GapY = Length.Rems(1f); return e; }
    /// <summary>Sets GapX, GapY to 1.25rem (20px at a 16px rem).</summary>
    public static T Gap5<T>(this T e) where T : IStyled { var s = e.Style; s.GapX = Length.Rems(1.25f); s.GapY = Length.Rems(1.25f); return e; }
    /// <summary>Sets GapX, GapY to 1.5rem (24px at a 16px rem).</summary>
    public static T Gap6<T>(this T e) where T : IStyled { var s = e.Style; s.GapX = Length.Rems(1.5f); s.GapY = Length.Rems(1.5f); return e; }
    /// <summary>Sets GapX, GapY to 1.75rem (28px at a 16px rem).</summary>
    public static T Gap7<T>(this T e) where T : IStyled { var s = e.Style; s.GapX = Length.Rems(1.75f); s.GapY = Length.Rems(1.75f); return e; }
    /// <summary>Sets GapX, GapY to 2rem (32px at a 16px rem).</summary>
    public static T Gap8<T>(this T e) where T : IStyled { var s = e.Style; s.GapX = Length.Rems(2f); s.GapY = Length.Rems(2f); return e; }
    /// <summary>Sets GapX, GapY to 2.25rem (36px at a 16px rem).</summary>
    public static T Gap9<T>(this T e) where T : IStyled { var s = e.Style; s.GapX = Length.Rems(2.25f); s.GapY = Length.Rems(2.25f); return e; }
    /// <summary>Sets GapX, GapY to 2.5rem (40px at a 16px rem).</summary>
    public static T Gap10<T>(this T e) where T : IStyled { var s = e.Style; s.GapX = Length.Rems(2.5f); s.GapY = Length.Rems(2.5f); return e; }
    /// <summary>Sets GapX, GapY to 2.75rem (44px at a 16px rem).</summary>
    public static T Gap11<T>(this T e) where T : IStyled { var s = e.Style; s.GapX = Length.Rems(2.75f); s.GapY = Length.Rems(2.75f); return e; }
    /// <summary>Sets GapX, GapY to 3rem (48px at a 16px rem).</summary>
    public static T Gap12<T>(this T e) where T : IStyled { var s = e.Style; s.GapX = Length.Rems(3f); s.GapY = Length.Rems(3f); return e; }
    /// <summary>Sets GapX, GapY to 4rem (64px at a 16px rem).</summary>
    public static T Gap16<T>(this T e) where T : IStyled { var s = e.Style; s.GapX = Length.Rems(4f); s.GapY = Length.Rems(4f); return e; }
    /// <summary>Sets GapX, GapY to 5rem (80px at a 16px rem).</summary>
    public static T Gap20<T>(this T e) where T : IStyled { var s = e.Style; s.GapX = Length.Rems(5f); s.GapY = Length.Rems(5f); return e; }
    /// <summary>Sets GapX, GapY to 6rem (96px at a 16px rem).</summary>
    public static T Gap24<T>(this T e) where T : IStyled { var s = e.Style; s.GapX = Length.Rems(6f); s.GapY = Length.Rems(6f); return e; }
    /// <summary>Sets GapX, GapY to 8rem (128px at a 16px rem).</summary>
    public static T Gap32<T>(this T e) where T : IStyled { var s = e.Style; s.GapX = Length.Rems(8f); s.GapY = Length.Rems(8f); return e; }
    /// <summary>Sets GapX, GapY to 10rem (160px at a 16px rem).</summary>
    public static T Gap40<T>(this T e) where T : IStyled { var s = e.Style; s.GapX = Length.Rems(10f); s.GapY = Length.Rems(10f); return e; }
    /// <summary>Sets GapX, GapY to 12rem (192px at a 16px rem).</summary>
    public static T Gap48<T>(this T e) where T : IStyled { var s = e.Style; s.GapX = Length.Rems(12f); s.GapY = Length.Rems(12f); return e; }
    /// <summary>Sets GapX, GapY to 14rem (224px at a 16px rem).</summary>
    public static T Gap56<T>(this T e) where T : IStyled { var s = e.Style; s.GapX = Length.Rems(14f); s.GapY = Length.Rems(14f); return e; }
    /// <summary>Sets GapX, GapY to 16rem (256px at a 16px rem).</summary>
    public static T Gap64<T>(this T e) where T : IStyled { var s = e.Style; s.GapX = Length.Rems(16f); s.GapY = Length.Rems(16f); return e; }
    /// <summary>Sets GapX, GapY to 18rem (288px at a 16px rem).</summary>
    public static T Gap72<T>(this T e) where T : IStyled { var s = e.Style; s.GapX = Length.Rems(18f); s.GapY = Length.Rems(18f); return e; }
    /// <summary>Sets GapX, GapY to 20rem (320px at a 16px rem).</summary>
    public static T Gap80<T>(this T e) where T : IStyled { var s = e.Style; s.GapX = Length.Rems(20f); s.GapY = Length.Rems(20f); return e; }
    /// <summary>Sets GapX, GapY to 24rem (384px at a 16px rem).</summary>
    public static T Gap96<T>(this T e) where T : IStyled { var s = e.Style; s.GapX = Length.Rems(24f); s.GapY = Length.Rems(24f); return e; }
    /// <summary>Sets GapX, GapY to 1px.</summary>
    public static T GapPx1<T>(this T e) where T : IStyled { var s = e.Style; s.GapX = Length.Px(1); s.GapY = Length.Px(1); return e; }
    /// <summary>Sets GapX.</summary>
    public static T GapX<T>(this T e, Length v) where T : IStyled { var s = e.Style; s.GapX = v; return e; }
    /// <summary>Sets GapX to 0.</summary>
    public static T GapX0<T>(this T e) where T : IStyled { var s = e.Style; s.GapX = Length.Rems(0f); return e; }
    /// <summary>Sets GapX to 0.125rem (2px at a 16px rem).</summary>
    public static T GapX0p5<T>(this T e) where T : IStyled { var s = e.Style; s.GapX = Length.Rems(0.125f); return e; }
    /// <summary>Sets GapX to 0.25rem (4px at a 16px rem).</summary>
    public static T GapX1<T>(this T e) where T : IStyled { var s = e.Style; s.GapX = Length.Rems(0.25f); return e; }
    /// <summary>Sets GapX to 0.375rem (6px at a 16px rem).</summary>
    public static T GapX1p5<T>(this T e) where T : IStyled { var s = e.Style; s.GapX = Length.Rems(0.375f); return e; }
    /// <summary>Sets GapX to 0.5rem (8px at a 16px rem).</summary>
    public static T GapX2<T>(this T e) where T : IStyled { var s = e.Style; s.GapX = Length.Rems(0.5f); return e; }
    /// <summary>Sets GapX to 0.625rem (10px at a 16px rem).</summary>
    public static T GapX2p5<T>(this T e) where T : IStyled { var s = e.Style; s.GapX = Length.Rems(0.625f); return e; }
    /// <summary>Sets GapX to 0.75rem (12px at a 16px rem).</summary>
    public static T GapX3<T>(this T e) where T : IStyled { var s = e.Style; s.GapX = Length.Rems(0.75f); return e; }
    /// <summary>Sets GapX to 0.875rem (14px at a 16px rem).</summary>
    public static T GapX3p5<T>(this T e) where T : IStyled { var s = e.Style; s.GapX = Length.Rems(0.875f); return e; }
    /// <summary>Sets GapX to 1rem (16px at a 16px rem).</summary>
    public static T GapX4<T>(this T e) where T : IStyled { var s = e.Style; s.GapX = Length.Rems(1f); return e; }
    /// <summary>Sets GapX to 1.25rem (20px at a 16px rem).</summary>
    public static T GapX5<T>(this T e) where T : IStyled { var s = e.Style; s.GapX = Length.Rems(1.25f); return e; }
    /// <summary>Sets GapX to 1.5rem (24px at a 16px rem).</summary>
    public static T GapX6<T>(this T e) where T : IStyled { var s = e.Style; s.GapX = Length.Rems(1.5f); return e; }
    /// <summary>Sets GapX to 1.75rem (28px at a 16px rem).</summary>
    public static T GapX7<T>(this T e) where T : IStyled { var s = e.Style; s.GapX = Length.Rems(1.75f); return e; }
    /// <summary>Sets GapX to 2rem (32px at a 16px rem).</summary>
    public static T GapX8<T>(this T e) where T : IStyled { var s = e.Style; s.GapX = Length.Rems(2f); return e; }
    /// <summary>Sets GapX to 2.25rem (36px at a 16px rem).</summary>
    public static T GapX9<T>(this T e) where T : IStyled { var s = e.Style; s.GapX = Length.Rems(2.25f); return e; }
    /// <summary>Sets GapX to 2.5rem (40px at a 16px rem).</summary>
    public static T GapX10<T>(this T e) where T : IStyled { var s = e.Style; s.GapX = Length.Rems(2.5f); return e; }
    /// <summary>Sets GapX to 2.75rem (44px at a 16px rem).</summary>
    public static T GapX11<T>(this T e) where T : IStyled { var s = e.Style; s.GapX = Length.Rems(2.75f); return e; }
    /// <summary>Sets GapX to 3rem (48px at a 16px rem).</summary>
    public static T GapX12<T>(this T e) where T : IStyled { var s = e.Style; s.GapX = Length.Rems(3f); return e; }
    /// <summary>Sets GapX to 4rem (64px at a 16px rem).</summary>
    public static T GapX16<T>(this T e) where T : IStyled { var s = e.Style; s.GapX = Length.Rems(4f); return e; }
    /// <summary>Sets GapX to 5rem (80px at a 16px rem).</summary>
    public static T GapX20<T>(this T e) where T : IStyled { var s = e.Style; s.GapX = Length.Rems(5f); return e; }
    /// <summary>Sets GapX to 6rem (96px at a 16px rem).</summary>
    public static T GapX24<T>(this T e) where T : IStyled { var s = e.Style; s.GapX = Length.Rems(6f); return e; }
    /// <summary>Sets GapX to 8rem (128px at a 16px rem).</summary>
    public static T GapX32<T>(this T e) where T : IStyled { var s = e.Style; s.GapX = Length.Rems(8f); return e; }
    /// <summary>Sets GapX to 10rem (160px at a 16px rem).</summary>
    public static T GapX40<T>(this T e) where T : IStyled { var s = e.Style; s.GapX = Length.Rems(10f); return e; }
    /// <summary>Sets GapX to 12rem (192px at a 16px rem).</summary>
    public static T GapX48<T>(this T e) where T : IStyled { var s = e.Style; s.GapX = Length.Rems(12f); return e; }
    /// <summary>Sets GapX to 14rem (224px at a 16px rem).</summary>
    public static T GapX56<T>(this T e) where T : IStyled { var s = e.Style; s.GapX = Length.Rems(14f); return e; }
    /// <summary>Sets GapX to 16rem (256px at a 16px rem).</summary>
    public static T GapX64<T>(this T e) where T : IStyled { var s = e.Style; s.GapX = Length.Rems(16f); return e; }
    /// <summary>Sets GapX to 18rem (288px at a 16px rem).</summary>
    public static T GapX72<T>(this T e) where T : IStyled { var s = e.Style; s.GapX = Length.Rems(18f); return e; }
    /// <summary>Sets GapX to 20rem (320px at a 16px rem).</summary>
    public static T GapX80<T>(this T e) where T : IStyled { var s = e.Style; s.GapX = Length.Rems(20f); return e; }
    /// <summary>Sets GapX to 24rem (384px at a 16px rem).</summary>
    public static T GapX96<T>(this T e) where T : IStyled { var s = e.Style; s.GapX = Length.Rems(24f); return e; }
    /// <summary>Sets GapX to 1px.</summary>
    public static T GapXPx1<T>(this T e) where T : IStyled { var s = e.Style; s.GapX = Length.Px(1); return e; }
    /// <summary>Sets GapY.</summary>
    public static T GapY<T>(this T e, Length v) where T : IStyled { var s = e.Style; s.GapY = v; return e; }
    /// <summary>Sets GapY to 0.</summary>
    public static T GapY0<T>(this T e) where T : IStyled { var s = e.Style; s.GapY = Length.Rems(0f); return e; }
    /// <summary>Sets GapY to 0.125rem (2px at a 16px rem).</summary>
    public static T GapY0p5<T>(this T e) where T : IStyled { var s = e.Style; s.GapY = Length.Rems(0.125f); return e; }
    /// <summary>Sets GapY to 0.25rem (4px at a 16px rem).</summary>
    public static T GapY1<T>(this T e) where T : IStyled { var s = e.Style; s.GapY = Length.Rems(0.25f); return e; }
    /// <summary>Sets GapY to 0.375rem (6px at a 16px rem).</summary>
    public static T GapY1p5<T>(this T e) where T : IStyled { var s = e.Style; s.GapY = Length.Rems(0.375f); return e; }
    /// <summary>Sets GapY to 0.5rem (8px at a 16px rem).</summary>
    public static T GapY2<T>(this T e) where T : IStyled { var s = e.Style; s.GapY = Length.Rems(0.5f); return e; }
    /// <summary>Sets GapY to 0.625rem (10px at a 16px rem).</summary>
    public static T GapY2p5<T>(this T e) where T : IStyled { var s = e.Style; s.GapY = Length.Rems(0.625f); return e; }
    /// <summary>Sets GapY to 0.75rem (12px at a 16px rem).</summary>
    public static T GapY3<T>(this T e) where T : IStyled { var s = e.Style; s.GapY = Length.Rems(0.75f); return e; }
    /// <summary>Sets GapY to 0.875rem (14px at a 16px rem).</summary>
    public static T GapY3p5<T>(this T e) where T : IStyled { var s = e.Style; s.GapY = Length.Rems(0.875f); return e; }
    /// <summary>Sets GapY to 1rem (16px at a 16px rem).</summary>
    public static T GapY4<T>(this T e) where T : IStyled { var s = e.Style; s.GapY = Length.Rems(1f); return e; }
    /// <summary>Sets GapY to 1.25rem (20px at a 16px rem).</summary>
    public static T GapY5<T>(this T e) where T : IStyled { var s = e.Style; s.GapY = Length.Rems(1.25f); return e; }
    /// <summary>Sets GapY to 1.5rem (24px at a 16px rem).</summary>
    public static T GapY6<T>(this T e) where T : IStyled { var s = e.Style; s.GapY = Length.Rems(1.5f); return e; }
    /// <summary>Sets GapY to 1.75rem (28px at a 16px rem).</summary>
    public static T GapY7<T>(this T e) where T : IStyled { var s = e.Style; s.GapY = Length.Rems(1.75f); return e; }
    /// <summary>Sets GapY to 2rem (32px at a 16px rem).</summary>
    public static T GapY8<T>(this T e) where T : IStyled { var s = e.Style; s.GapY = Length.Rems(2f); return e; }
    /// <summary>Sets GapY to 2.25rem (36px at a 16px rem).</summary>
    public static T GapY9<T>(this T e) where T : IStyled { var s = e.Style; s.GapY = Length.Rems(2.25f); return e; }
    /// <summary>Sets GapY to 2.5rem (40px at a 16px rem).</summary>
    public static T GapY10<T>(this T e) where T : IStyled { var s = e.Style; s.GapY = Length.Rems(2.5f); return e; }
    /// <summary>Sets GapY to 2.75rem (44px at a 16px rem).</summary>
    public static T GapY11<T>(this T e) where T : IStyled { var s = e.Style; s.GapY = Length.Rems(2.75f); return e; }
    /// <summary>Sets GapY to 3rem (48px at a 16px rem).</summary>
    public static T GapY12<T>(this T e) where T : IStyled { var s = e.Style; s.GapY = Length.Rems(3f); return e; }
    /// <summary>Sets GapY to 4rem (64px at a 16px rem).</summary>
    public static T GapY16<T>(this T e) where T : IStyled { var s = e.Style; s.GapY = Length.Rems(4f); return e; }
    /// <summary>Sets GapY to 5rem (80px at a 16px rem).</summary>
    public static T GapY20<T>(this T e) where T : IStyled { var s = e.Style; s.GapY = Length.Rems(5f); return e; }
    /// <summary>Sets GapY to 6rem (96px at a 16px rem).</summary>
    public static T GapY24<T>(this T e) where T : IStyled { var s = e.Style; s.GapY = Length.Rems(6f); return e; }
    /// <summary>Sets GapY to 8rem (128px at a 16px rem).</summary>
    public static T GapY32<T>(this T e) where T : IStyled { var s = e.Style; s.GapY = Length.Rems(8f); return e; }
    /// <summary>Sets GapY to 10rem (160px at a 16px rem).</summary>
    public static T GapY40<T>(this T e) where T : IStyled { var s = e.Style; s.GapY = Length.Rems(10f); return e; }
    /// <summary>Sets GapY to 12rem (192px at a 16px rem).</summary>
    public static T GapY48<T>(this T e) where T : IStyled { var s = e.Style; s.GapY = Length.Rems(12f); return e; }
    /// <summary>Sets GapY to 14rem (224px at a 16px rem).</summary>
    public static T GapY56<T>(this T e) where T : IStyled { var s = e.Style; s.GapY = Length.Rems(14f); return e; }
    /// <summary>Sets GapY to 16rem (256px at a 16px rem).</summary>
    public static T GapY64<T>(this T e) where T : IStyled { var s = e.Style; s.GapY = Length.Rems(16f); return e; }
    /// <summary>Sets GapY to 18rem (288px at a 16px rem).</summary>
    public static T GapY72<T>(this T e) where T : IStyled { var s = e.Style; s.GapY = Length.Rems(18f); return e; }
    /// <summary>Sets GapY to 20rem (320px at a 16px rem).</summary>
    public static T GapY80<T>(this T e) where T : IStyled { var s = e.Style; s.GapY = Length.Rems(20f); return e; }
    /// <summary>Sets GapY to 24rem (384px at a 16px rem).</summary>
    public static T GapY96<T>(this T e) where T : IStyled { var s = e.Style; s.GapY = Length.Rems(24f); return e; }
    /// <summary>Sets GapY to 1px.</summary>
    public static T GapYPx1<T>(this T e) where T : IStyled { var s = e.Style; s.GapY = Length.Px(1); return e; }
    /// <summary>Sets Width.</summary>
    public static T W<T>(this T e, Length v) where T : IStyled { var s = e.Style; s.Width = v; return e; }
    /// <summary>Sets Width to 0.</summary>
    public static T W0<T>(this T e) where T : IStyled { var s = e.Style; s.Width = Length.Rems(0f); return e; }
    /// <summary>Sets Width to 0.125rem (2px at a 16px rem).</summary>
    public static T W0p5<T>(this T e) where T : IStyled { var s = e.Style; s.Width = Length.Rems(0.125f); return e; }
    /// <summary>Sets Width to 0.25rem (4px at a 16px rem).</summary>
    public static T W1<T>(this T e) where T : IStyled { var s = e.Style; s.Width = Length.Rems(0.25f); return e; }
    /// <summary>Sets Width to 0.375rem (6px at a 16px rem).</summary>
    public static T W1p5<T>(this T e) where T : IStyled { var s = e.Style; s.Width = Length.Rems(0.375f); return e; }
    /// <summary>Sets Width to 0.5rem (8px at a 16px rem).</summary>
    public static T W2<T>(this T e) where T : IStyled { var s = e.Style; s.Width = Length.Rems(0.5f); return e; }
    /// <summary>Sets Width to 0.625rem (10px at a 16px rem).</summary>
    public static T W2p5<T>(this T e) where T : IStyled { var s = e.Style; s.Width = Length.Rems(0.625f); return e; }
    /// <summary>Sets Width to 0.75rem (12px at a 16px rem).</summary>
    public static T W3<T>(this T e) where T : IStyled { var s = e.Style; s.Width = Length.Rems(0.75f); return e; }
    /// <summary>Sets Width to 0.875rem (14px at a 16px rem).</summary>
    public static T W3p5<T>(this T e) where T : IStyled { var s = e.Style; s.Width = Length.Rems(0.875f); return e; }
    /// <summary>Sets Width to 1rem (16px at a 16px rem).</summary>
    public static T W4<T>(this T e) where T : IStyled { var s = e.Style; s.Width = Length.Rems(1f); return e; }
    /// <summary>Sets Width to 1.25rem (20px at a 16px rem).</summary>
    public static T W5<T>(this T e) where T : IStyled { var s = e.Style; s.Width = Length.Rems(1.25f); return e; }
    /// <summary>Sets Width to 1.5rem (24px at a 16px rem).</summary>
    public static T W6<T>(this T e) where T : IStyled { var s = e.Style; s.Width = Length.Rems(1.5f); return e; }
    /// <summary>Sets Width to 1.75rem (28px at a 16px rem).</summary>
    public static T W7<T>(this T e) where T : IStyled { var s = e.Style; s.Width = Length.Rems(1.75f); return e; }
    /// <summary>Sets Width to 2rem (32px at a 16px rem).</summary>
    public static T W8<T>(this T e) where T : IStyled { var s = e.Style; s.Width = Length.Rems(2f); return e; }
    /// <summary>Sets Width to 2.25rem (36px at a 16px rem).</summary>
    public static T W9<T>(this T e) where T : IStyled { var s = e.Style; s.Width = Length.Rems(2.25f); return e; }
    /// <summary>Sets Width to 2.5rem (40px at a 16px rem).</summary>
    public static T W10<T>(this T e) where T : IStyled { var s = e.Style; s.Width = Length.Rems(2.5f); return e; }
    /// <summary>Sets Width to 2.75rem (44px at a 16px rem).</summary>
    public static T W11<T>(this T e) where T : IStyled { var s = e.Style; s.Width = Length.Rems(2.75f); return e; }
    /// <summary>Sets Width to 3rem (48px at a 16px rem).</summary>
    public static T W12<T>(this T e) where T : IStyled { var s = e.Style; s.Width = Length.Rems(3f); return e; }
    /// <summary>Sets Width to 4rem (64px at a 16px rem).</summary>
    public static T W16<T>(this T e) where T : IStyled { var s = e.Style; s.Width = Length.Rems(4f); return e; }
    /// <summary>Sets Width to 5rem (80px at a 16px rem).</summary>
    public static T W20<T>(this T e) where T : IStyled { var s = e.Style; s.Width = Length.Rems(5f); return e; }
    /// <summary>Sets Width to 6rem (96px at a 16px rem).</summary>
    public static T W24<T>(this T e) where T : IStyled { var s = e.Style; s.Width = Length.Rems(6f); return e; }
    /// <summary>Sets Width to 8rem (128px at a 16px rem).</summary>
    public static T W32<T>(this T e) where T : IStyled { var s = e.Style; s.Width = Length.Rems(8f); return e; }
    /// <summary>Sets Width to 10rem (160px at a 16px rem).</summary>
    public static T W40<T>(this T e) where T : IStyled { var s = e.Style; s.Width = Length.Rems(10f); return e; }
    /// <summary>Sets Width to 12rem (192px at a 16px rem).</summary>
    public static T W48<T>(this T e) where T : IStyled { var s = e.Style; s.Width = Length.Rems(12f); return e; }
    /// <summary>Sets Width to 14rem (224px at a 16px rem).</summary>
    public static T W56<T>(this T e) where T : IStyled { var s = e.Style; s.Width = Length.Rems(14f); return e; }
    /// <summary>Sets Width to 16rem (256px at a 16px rem).</summary>
    public static T W64<T>(this T e) where T : IStyled { var s = e.Style; s.Width = Length.Rems(16f); return e; }
    /// <summary>Sets Width to 18rem (288px at a 16px rem).</summary>
    public static T W72<T>(this T e) where T : IStyled { var s = e.Style; s.Width = Length.Rems(18f); return e; }
    /// <summary>Sets Width to 20rem (320px at a 16px rem).</summary>
    public static T W80<T>(this T e) where T : IStyled { var s = e.Style; s.Width = Length.Rems(20f); return e; }
    /// <summary>Sets Width to 24rem (384px at a 16px rem).</summary>
    public static T W96<T>(this T e) where T : IStyled { var s = e.Style; s.Width = Length.Rems(24f); return e; }
    /// <summary>Sets Width to 1px.</summary>
    public static T WPx1<T>(this T e) where T : IStyled { var s = e.Style; s.Width = Length.Px(1); return e; }
    /// <summary>Sets Height.</summary>
    public static T H<T>(this T e, Length v) where T : IStyled { var s = e.Style; s.Height = v; return e; }
    /// <summary>Sets Height to 0.</summary>
    public static T H0<T>(this T e) where T : IStyled { var s = e.Style; s.Height = Length.Rems(0f); return e; }
    /// <summary>Sets Height to 0.125rem (2px at a 16px rem).</summary>
    public static T H0p5<T>(this T e) where T : IStyled { var s = e.Style; s.Height = Length.Rems(0.125f); return e; }
    /// <summary>Sets Height to 0.25rem (4px at a 16px rem).</summary>
    public static T H1<T>(this T e) where T : IStyled { var s = e.Style; s.Height = Length.Rems(0.25f); return e; }
    /// <summary>Sets Height to 0.375rem (6px at a 16px rem).</summary>
    public static T H1p5<T>(this T e) where T : IStyled { var s = e.Style; s.Height = Length.Rems(0.375f); return e; }
    /// <summary>Sets Height to 0.5rem (8px at a 16px rem).</summary>
    public static T H2<T>(this T e) where T : IStyled { var s = e.Style; s.Height = Length.Rems(0.5f); return e; }
    /// <summary>Sets Height to 0.625rem (10px at a 16px rem).</summary>
    public static T H2p5<T>(this T e) where T : IStyled { var s = e.Style; s.Height = Length.Rems(0.625f); return e; }
    /// <summary>Sets Height to 0.75rem (12px at a 16px rem).</summary>
    public static T H3<T>(this T e) where T : IStyled { var s = e.Style; s.Height = Length.Rems(0.75f); return e; }
    /// <summary>Sets Height to 0.875rem (14px at a 16px rem).</summary>
    public static T H3p5<T>(this T e) where T : IStyled { var s = e.Style; s.Height = Length.Rems(0.875f); return e; }
    /// <summary>Sets Height to 1rem (16px at a 16px rem).</summary>
    public static T H4<T>(this T e) where T : IStyled { var s = e.Style; s.Height = Length.Rems(1f); return e; }
    /// <summary>Sets Height to 1.25rem (20px at a 16px rem).</summary>
    public static T H5<T>(this T e) where T : IStyled { var s = e.Style; s.Height = Length.Rems(1.25f); return e; }
    /// <summary>Sets Height to 1.5rem (24px at a 16px rem).</summary>
    public static T H6<T>(this T e) where T : IStyled { var s = e.Style; s.Height = Length.Rems(1.5f); return e; }
    /// <summary>Sets Height to 1.75rem (28px at a 16px rem).</summary>
    public static T H7<T>(this T e) where T : IStyled { var s = e.Style; s.Height = Length.Rems(1.75f); return e; }
    /// <summary>Sets Height to 2rem (32px at a 16px rem).</summary>
    public static T H8<T>(this T e) where T : IStyled { var s = e.Style; s.Height = Length.Rems(2f); return e; }
    /// <summary>Sets Height to 2.25rem (36px at a 16px rem).</summary>
    public static T H9<T>(this T e) where T : IStyled { var s = e.Style; s.Height = Length.Rems(2.25f); return e; }
    /// <summary>Sets Height to 2.5rem (40px at a 16px rem).</summary>
    public static T H10<T>(this T e) where T : IStyled { var s = e.Style; s.Height = Length.Rems(2.5f); return e; }
    /// <summary>Sets Height to 2.75rem (44px at a 16px rem).</summary>
    public static T H11<T>(this T e) where T : IStyled { var s = e.Style; s.Height = Length.Rems(2.75f); return e; }
    /// <summary>Sets Height to 3rem (48px at a 16px rem).</summary>
    public static T H12<T>(this T e) where T : IStyled { var s = e.Style; s.Height = Length.Rems(3f); return e; }
    /// <summary>Sets Height to 4rem (64px at a 16px rem).</summary>
    public static T H16<T>(this T e) where T : IStyled { var s = e.Style; s.Height = Length.Rems(4f); return e; }
    /// <summary>Sets Height to 5rem (80px at a 16px rem).</summary>
    public static T H20<T>(this T e) where T : IStyled { var s = e.Style; s.Height = Length.Rems(5f); return e; }
    /// <summary>Sets Height to 6rem (96px at a 16px rem).</summary>
    public static T H24<T>(this T e) where T : IStyled { var s = e.Style; s.Height = Length.Rems(6f); return e; }
    /// <summary>Sets Height to 8rem (128px at a 16px rem).</summary>
    public static T H32<T>(this T e) where T : IStyled { var s = e.Style; s.Height = Length.Rems(8f); return e; }
    /// <summary>Sets Height to 10rem (160px at a 16px rem).</summary>
    public static T H40<T>(this T e) where T : IStyled { var s = e.Style; s.Height = Length.Rems(10f); return e; }
    /// <summary>Sets Height to 12rem (192px at a 16px rem).</summary>
    public static T H48<T>(this T e) where T : IStyled { var s = e.Style; s.Height = Length.Rems(12f); return e; }
    /// <summary>Sets Height to 14rem (224px at a 16px rem).</summary>
    public static T H56<T>(this T e) where T : IStyled { var s = e.Style; s.Height = Length.Rems(14f); return e; }
    /// <summary>Sets Height to 16rem (256px at a 16px rem).</summary>
    public static T H64<T>(this T e) where T : IStyled { var s = e.Style; s.Height = Length.Rems(16f); return e; }
    /// <summary>Sets Height to 18rem (288px at a 16px rem).</summary>
    public static T H72<T>(this T e) where T : IStyled { var s = e.Style; s.Height = Length.Rems(18f); return e; }
    /// <summary>Sets Height to 20rem (320px at a 16px rem).</summary>
    public static T H80<T>(this T e) where T : IStyled { var s = e.Style; s.Height = Length.Rems(20f); return e; }
    /// <summary>Sets Height to 24rem (384px at a 16px rem).</summary>
    public static T H96<T>(this T e) where T : IStyled { var s = e.Style; s.Height = Length.Rems(24f); return e; }
    /// <summary>Sets Height to 1px.</summary>
    public static T HPx1<T>(this T e) where T : IStyled { var s = e.Style; s.Height = Length.Px(1); return e; }
    /// <summary>Sets Width, Height.</summary>
    public static T Size<T>(this T e, Length v) where T : IStyled { var s = e.Style; s.Width = v; s.Height = v; return e; }
    /// <summary>Sets Width, Height to 0.</summary>
    public static T Size0<T>(this T e) where T : IStyled { var s = e.Style; s.Width = Length.Rems(0f); s.Height = Length.Rems(0f); return e; }
    /// <summary>Sets Width, Height to 0.125rem (2px at a 16px rem).</summary>
    public static T Size0p5<T>(this T e) where T : IStyled { var s = e.Style; s.Width = Length.Rems(0.125f); s.Height = Length.Rems(0.125f); return e; }
    /// <summary>Sets Width, Height to 0.25rem (4px at a 16px rem).</summary>
    public static T Size1<T>(this T e) where T : IStyled { var s = e.Style; s.Width = Length.Rems(0.25f); s.Height = Length.Rems(0.25f); return e; }
    /// <summary>Sets Width, Height to 0.375rem (6px at a 16px rem).</summary>
    public static T Size1p5<T>(this T e) where T : IStyled { var s = e.Style; s.Width = Length.Rems(0.375f); s.Height = Length.Rems(0.375f); return e; }
    /// <summary>Sets Width, Height to 0.5rem (8px at a 16px rem).</summary>
    public static T Size2<T>(this T e) where T : IStyled { var s = e.Style; s.Width = Length.Rems(0.5f); s.Height = Length.Rems(0.5f); return e; }
    /// <summary>Sets Width, Height to 0.625rem (10px at a 16px rem).</summary>
    public static T Size2p5<T>(this T e) where T : IStyled { var s = e.Style; s.Width = Length.Rems(0.625f); s.Height = Length.Rems(0.625f); return e; }
    /// <summary>Sets Width, Height to 0.75rem (12px at a 16px rem).</summary>
    public static T Size3<T>(this T e) where T : IStyled { var s = e.Style; s.Width = Length.Rems(0.75f); s.Height = Length.Rems(0.75f); return e; }
    /// <summary>Sets Width, Height to 0.875rem (14px at a 16px rem).</summary>
    public static T Size3p5<T>(this T e) where T : IStyled { var s = e.Style; s.Width = Length.Rems(0.875f); s.Height = Length.Rems(0.875f); return e; }
    /// <summary>Sets Width, Height to 1rem (16px at a 16px rem).</summary>
    public static T Size4<T>(this T e) where T : IStyled { var s = e.Style; s.Width = Length.Rems(1f); s.Height = Length.Rems(1f); return e; }
    /// <summary>Sets Width, Height to 1.25rem (20px at a 16px rem).</summary>
    public static T Size5<T>(this T e) where T : IStyled { var s = e.Style; s.Width = Length.Rems(1.25f); s.Height = Length.Rems(1.25f); return e; }
    /// <summary>Sets Width, Height to 1.5rem (24px at a 16px rem).</summary>
    public static T Size6<T>(this T e) where T : IStyled { var s = e.Style; s.Width = Length.Rems(1.5f); s.Height = Length.Rems(1.5f); return e; }
    /// <summary>Sets Width, Height to 1.75rem (28px at a 16px rem).</summary>
    public static T Size7<T>(this T e) where T : IStyled { var s = e.Style; s.Width = Length.Rems(1.75f); s.Height = Length.Rems(1.75f); return e; }
    /// <summary>Sets Width, Height to 2rem (32px at a 16px rem).</summary>
    public static T Size8<T>(this T e) where T : IStyled { var s = e.Style; s.Width = Length.Rems(2f); s.Height = Length.Rems(2f); return e; }
    /// <summary>Sets Width, Height to 2.25rem (36px at a 16px rem).</summary>
    public static T Size9<T>(this T e) where T : IStyled { var s = e.Style; s.Width = Length.Rems(2.25f); s.Height = Length.Rems(2.25f); return e; }
    /// <summary>Sets Width, Height to 2.5rem (40px at a 16px rem).</summary>
    public static T Size10<T>(this T e) where T : IStyled { var s = e.Style; s.Width = Length.Rems(2.5f); s.Height = Length.Rems(2.5f); return e; }
    /// <summary>Sets Width, Height to 2.75rem (44px at a 16px rem).</summary>
    public static T Size11<T>(this T e) where T : IStyled { var s = e.Style; s.Width = Length.Rems(2.75f); s.Height = Length.Rems(2.75f); return e; }
    /// <summary>Sets Width, Height to 3rem (48px at a 16px rem).</summary>
    public static T Size12<T>(this T e) where T : IStyled { var s = e.Style; s.Width = Length.Rems(3f); s.Height = Length.Rems(3f); return e; }
    /// <summary>Sets Width, Height to 4rem (64px at a 16px rem).</summary>
    public static T Size16<T>(this T e) where T : IStyled { var s = e.Style; s.Width = Length.Rems(4f); s.Height = Length.Rems(4f); return e; }
    /// <summary>Sets Width, Height to 5rem (80px at a 16px rem).</summary>
    public static T Size20<T>(this T e) where T : IStyled { var s = e.Style; s.Width = Length.Rems(5f); s.Height = Length.Rems(5f); return e; }
    /// <summary>Sets Width, Height to 6rem (96px at a 16px rem).</summary>
    public static T Size24<T>(this T e) where T : IStyled { var s = e.Style; s.Width = Length.Rems(6f); s.Height = Length.Rems(6f); return e; }
    /// <summary>Sets Width, Height to 8rem (128px at a 16px rem).</summary>
    public static T Size32<T>(this T e) where T : IStyled { var s = e.Style; s.Width = Length.Rems(8f); s.Height = Length.Rems(8f); return e; }
    /// <summary>Sets Width, Height to 10rem (160px at a 16px rem).</summary>
    public static T Size40<T>(this T e) where T : IStyled { var s = e.Style; s.Width = Length.Rems(10f); s.Height = Length.Rems(10f); return e; }
    /// <summary>Sets Width, Height to 12rem (192px at a 16px rem).</summary>
    public static T Size48<T>(this T e) where T : IStyled { var s = e.Style; s.Width = Length.Rems(12f); s.Height = Length.Rems(12f); return e; }
    /// <summary>Sets Width, Height to 14rem (224px at a 16px rem).</summary>
    public static T Size56<T>(this T e) where T : IStyled { var s = e.Style; s.Width = Length.Rems(14f); s.Height = Length.Rems(14f); return e; }
    /// <summary>Sets Width, Height to 16rem (256px at a 16px rem).</summary>
    public static T Size64<T>(this T e) where T : IStyled { var s = e.Style; s.Width = Length.Rems(16f); s.Height = Length.Rems(16f); return e; }
    /// <summary>Sets Width, Height to 18rem (288px at a 16px rem).</summary>
    public static T Size72<T>(this T e) where T : IStyled { var s = e.Style; s.Width = Length.Rems(18f); s.Height = Length.Rems(18f); return e; }
    /// <summary>Sets Width, Height to 20rem (320px at a 16px rem).</summary>
    public static T Size80<T>(this T e) where T : IStyled { var s = e.Style; s.Width = Length.Rems(20f); s.Height = Length.Rems(20f); return e; }
    /// <summary>Sets Width, Height to 24rem (384px at a 16px rem).</summary>
    public static T Size96<T>(this T e) where T : IStyled { var s = e.Style; s.Width = Length.Rems(24f); s.Height = Length.Rems(24f); return e; }
    /// <summary>Sets Width, Height to 1px.</summary>
    public static T SizePx1<T>(this T e) where T : IStyled { var s = e.Style; s.Width = Length.Px(1); s.Height = Length.Px(1); return e; }
    /// <summary>Sets MinWidth.</summary>
    public static T MinW<T>(this T e, Length v) where T : IStyled { var s = e.Style; s.MinWidth = v; return e; }
    /// <summary>Sets MinWidth to 0.</summary>
    public static T MinW0<T>(this T e) where T : IStyled { var s = e.Style; s.MinWidth = Length.Rems(0f); return e; }
    /// <summary>Sets MinWidth to 0.125rem (2px at a 16px rem).</summary>
    public static T MinW0p5<T>(this T e) where T : IStyled { var s = e.Style; s.MinWidth = Length.Rems(0.125f); return e; }
    /// <summary>Sets MinWidth to 0.25rem (4px at a 16px rem).</summary>
    public static T MinW1<T>(this T e) where T : IStyled { var s = e.Style; s.MinWidth = Length.Rems(0.25f); return e; }
    /// <summary>Sets MinWidth to 0.375rem (6px at a 16px rem).</summary>
    public static T MinW1p5<T>(this T e) where T : IStyled { var s = e.Style; s.MinWidth = Length.Rems(0.375f); return e; }
    /// <summary>Sets MinWidth to 0.5rem (8px at a 16px rem).</summary>
    public static T MinW2<T>(this T e) where T : IStyled { var s = e.Style; s.MinWidth = Length.Rems(0.5f); return e; }
    /// <summary>Sets MinWidth to 0.625rem (10px at a 16px rem).</summary>
    public static T MinW2p5<T>(this T e) where T : IStyled { var s = e.Style; s.MinWidth = Length.Rems(0.625f); return e; }
    /// <summary>Sets MinWidth to 0.75rem (12px at a 16px rem).</summary>
    public static T MinW3<T>(this T e) where T : IStyled { var s = e.Style; s.MinWidth = Length.Rems(0.75f); return e; }
    /// <summary>Sets MinWidth to 0.875rem (14px at a 16px rem).</summary>
    public static T MinW3p5<T>(this T e) where T : IStyled { var s = e.Style; s.MinWidth = Length.Rems(0.875f); return e; }
    /// <summary>Sets MinWidth to 1rem (16px at a 16px rem).</summary>
    public static T MinW4<T>(this T e) where T : IStyled { var s = e.Style; s.MinWidth = Length.Rems(1f); return e; }
    /// <summary>Sets MinWidth to 1.25rem (20px at a 16px rem).</summary>
    public static T MinW5<T>(this T e) where T : IStyled { var s = e.Style; s.MinWidth = Length.Rems(1.25f); return e; }
    /// <summary>Sets MinWidth to 1.5rem (24px at a 16px rem).</summary>
    public static T MinW6<T>(this T e) where T : IStyled { var s = e.Style; s.MinWidth = Length.Rems(1.5f); return e; }
    /// <summary>Sets MinWidth to 1.75rem (28px at a 16px rem).</summary>
    public static T MinW7<T>(this T e) where T : IStyled { var s = e.Style; s.MinWidth = Length.Rems(1.75f); return e; }
    /// <summary>Sets MinWidth to 2rem (32px at a 16px rem).</summary>
    public static T MinW8<T>(this T e) where T : IStyled { var s = e.Style; s.MinWidth = Length.Rems(2f); return e; }
    /// <summary>Sets MinWidth to 2.25rem (36px at a 16px rem).</summary>
    public static T MinW9<T>(this T e) where T : IStyled { var s = e.Style; s.MinWidth = Length.Rems(2.25f); return e; }
    /// <summary>Sets MinWidth to 2.5rem (40px at a 16px rem).</summary>
    public static T MinW10<T>(this T e) where T : IStyled { var s = e.Style; s.MinWidth = Length.Rems(2.5f); return e; }
    /// <summary>Sets MinWidth to 2.75rem (44px at a 16px rem).</summary>
    public static T MinW11<T>(this T e) where T : IStyled { var s = e.Style; s.MinWidth = Length.Rems(2.75f); return e; }
    /// <summary>Sets MinWidth to 3rem (48px at a 16px rem).</summary>
    public static T MinW12<T>(this T e) where T : IStyled { var s = e.Style; s.MinWidth = Length.Rems(3f); return e; }
    /// <summary>Sets MinWidth to 4rem (64px at a 16px rem).</summary>
    public static T MinW16<T>(this T e) where T : IStyled { var s = e.Style; s.MinWidth = Length.Rems(4f); return e; }
    /// <summary>Sets MinWidth to 5rem (80px at a 16px rem).</summary>
    public static T MinW20<T>(this T e) where T : IStyled { var s = e.Style; s.MinWidth = Length.Rems(5f); return e; }
    /// <summary>Sets MinWidth to 6rem (96px at a 16px rem).</summary>
    public static T MinW24<T>(this T e) where T : IStyled { var s = e.Style; s.MinWidth = Length.Rems(6f); return e; }
    /// <summary>Sets MinWidth to 8rem (128px at a 16px rem).</summary>
    public static T MinW32<T>(this T e) where T : IStyled { var s = e.Style; s.MinWidth = Length.Rems(8f); return e; }
    /// <summary>Sets MinWidth to 10rem (160px at a 16px rem).</summary>
    public static T MinW40<T>(this T e) where T : IStyled { var s = e.Style; s.MinWidth = Length.Rems(10f); return e; }
    /// <summary>Sets MinWidth to 12rem (192px at a 16px rem).</summary>
    public static T MinW48<T>(this T e) where T : IStyled { var s = e.Style; s.MinWidth = Length.Rems(12f); return e; }
    /// <summary>Sets MinWidth to 14rem (224px at a 16px rem).</summary>
    public static T MinW56<T>(this T e) where T : IStyled { var s = e.Style; s.MinWidth = Length.Rems(14f); return e; }
    /// <summary>Sets MinWidth to 16rem (256px at a 16px rem).</summary>
    public static T MinW64<T>(this T e) where T : IStyled { var s = e.Style; s.MinWidth = Length.Rems(16f); return e; }
    /// <summary>Sets MinWidth to 18rem (288px at a 16px rem).</summary>
    public static T MinW72<T>(this T e) where T : IStyled { var s = e.Style; s.MinWidth = Length.Rems(18f); return e; }
    /// <summary>Sets MinWidth to 20rem (320px at a 16px rem).</summary>
    public static T MinW80<T>(this T e) where T : IStyled { var s = e.Style; s.MinWidth = Length.Rems(20f); return e; }
    /// <summary>Sets MinWidth to 24rem (384px at a 16px rem).</summary>
    public static T MinW96<T>(this T e) where T : IStyled { var s = e.Style; s.MinWidth = Length.Rems(24f); return e; }
    /// <summary>Sets MinWidth to 1px.</summary>
    public static T MinWPx1<T>(this T e) where T : IStyled { var s = e.Style; s.MinWidth = Length.Px(1); return e; }
    /// <summary>Sets MinHeight.</summary>
    public static T MinH<T>(this T e, Length v) where T : IStyled { var s = e.Style; s.MinHeight = v; return e; }
    /// <summary>Sets MinHeight to 0.</summary>
    public static T MinH0<T>(this T e) where T : IStyled { var s = e.Style; s.MinHeight = Length.Rems(0f); return e; }
    /// <summary>Sets MinHeight to 0.125rem (2px at a 16px rem).</summary>
    public static T MinH0p5<T>(this T e) where T : IStyled { var s = e.Style; s.MinHeight = Length.Rems(0.125f); return e; }
    /// <summary>Sets MinHeight to 0.25rem (4px at a 16px rem).</summary>
    public static T MinH1<T>(this T e) where T : IStyled { var s = e.Style; s.MinHeight = Length.Rems(0.25f); return e; }
    /// <summary>Sets MinHeight to 0.375rem (6px at a 16px rem).</summary>
    public static T MinH1p5<T>(this T e) where T : IStyled { var s = e.Style; s.MinHeight = Length.Rems(0.375f); return e; }
    /// <summary>Sets MinHeight to 0.5rem (8px at a 16px rem).</summary>
    public static T MinH2<T>(this T e) where T : IStyled { var s = e.Style; s.MinHeight = Length.Rems(0.5f); return e; }
    /// <summary>Sets MinHeight to 0.625rem (10px at a 16px rem).</summary>
    public static T MinH2p5<T>(this T e) where T : IStyled { var s = e.Style; s.MinHeight = Length.Rems(0.625f); return e; }
    /// <summary>Sets MinHeight to 0.75rem (12px at a 16px rem).</summary>
    public static T MinH3<T>(this T e) where T : IStyled { var s = e.Style; s.MinHeight = Length.Rems(0.75f); return e; }
    /// <summary>Sets MinHeight to 0.875rem (14px at a 16px rem).</summary>
    public static T MinH3p5<T>(this T e) where T : IStyled { var s = e.Style; s.MinHeight = Length.Rems(0.875f); return e; }
    /// <summary>Sets MinHeight to 1rem (16px at a 16px rem).</summary>
    public static T MinH4<T>(this T e) where T : IStyled { var s = e.Style; s.MinHeight = Length.Rems(1f); return e; }
    /// <summary>Sets MinHeight to 1.25rem (20px at a 16px rem).</summary>
    public static T MinH5<T>(this T e) where T : IStyled { var s = e.Style; s.MinHeight = Length.Rems(1.25f); return e; }
    /// <summary>Sets MinHeight to 1.5rem (24px at a 16px rem).</summary>
    public static T MinH6<T>(this T e) where T : IStyled { var s = e.Style; s.MinHeight = Length.Rems(1.5f); return e; }
    /// <summary>Sets MinHeight to 1.75rem (28px at a 16px rem).</summary>
    public static T MinH7<T>(this T e) where T : IStyled { var s = e.Style; s.MinHeight = Length.Rems(1.75f); return e; }
    /// <summary>Sets MinHeight to 2rem (32px at a 16px rem).</summary>
    public static T MinH8<T>(this T e) where T : IStyled { var s = e.Style; s.MinHeight = Length.Rems(2f); return e; }
    /// <summary>Sets MinHeight to 2.25rem (36px at a 16px rem).</summary>
    public static T MinH9<T>(this T e) where T : IStyled { var s = e.Style; s.MinHeight = Length.Rems(2.25f); return e; }
    /// <summary>Sets MinHeight to 2.5rem (40px at a 16px rem).</summary>
    public static T MinH10<T>(this T e) where T : IStyled { var s = e.Style; s.MinHeight = Length.Rems(2.5f); return e; }
    /// <summary>Sets MinHeight to 2.75rem (44px at a 16px rem).</summary>
    public static T MinH11<T>(this T e) where T : IStyled { var s = e.Style; s.MinHeight = Length.Rems(2.75f); return e; }
    /// <summary>Sets MinHeight to 3rem (48px at a 16px rem).</summary>
    public static T MinH12<T>(this T e) where T : IStyled { var s = e.Style; s.MinHeight = Length.Rems(3f); return e; }
    /// <summary>Sets MinHeight to 4rem (64px at a 16px rem).</summary>
    public static T MinH16<T>(this T e) where T : IStyled { var s = e.Style; s.MinHeight = Length.Rems(4f); return e; }
    /// <summary>Sets MinHeight to 5rem (80px at a 16px rem).</summary>
    public static T MinH20<T>(this T e) where T : IStyled { var s = e.Style; s.MinHeight = Length.Rems(5f); return e; }
    /// <summary>Sets MinHeight to 6rem (96px at a 16px rem).</summary>
    public static T MinH24<T>(this T e) where T : IStyled { var s = e.Style; s.MinHeight = Length.Rems(6f); return e; }
    /// <summary>Sets MinHeight to 8rem (128px at a 16px rem).</summary>
    public static T MinH32<T>(this T e) where T : IStyled { var s = e.Style; s.MinHeight = Length.Rems(8f); return e; }
    /// <summary>Sets MinHeight to 10rem (160px at a 16px rem).</summary>
    public static T MinH40<T>(this T e) where T : IStyled { var s = e.Style; s.MinHeight = Length.Rems(10f); return e; }
    /// <summary>Sets MinHeight to 12rem (192px at a 16px rem).</summary>
    public static T MinH48<T>(this T e) where T : IStyled { var s = e.Style; s.MinHeight = Length.Rems(12f); return e; }
    /// <summary>Sets MinHeight to 14rem (224px at a 16px rem).</summary>
    public static T MinH56<T>(this T e) where T : IStyled { var s = e.Style; s.MinHeight = Length.Rems(14f); return e; }
    /// <summary>Sets MinHeight to 16rem (256px at a 16px rem).</summary>
    public static T MinH64<T>(this T e) where T : IStyled { var s = e.Style; s.MinHeight = Length.Rems(16f); return e; }
    /// <summary>Sets MinHeight to 18rem (288px at a 16px rem).</summary>
    public static T MinH72<T>(this T e) where T : IStyled { var s = e.Style; s.MinHeight = Length.Rems(18f); return e; }
    /// <summary>Sets MinHeight to 20rem (320px at a 16px rem).</summary>
    public static T MinH80<T>(this T e) where T : IStyled { var s = e.Style; s.MinHeight = Length.Rems(20f); return e; }
    /// <summary>Sets MinHeight to 24rem (384px at a 16px rem).</summary>
    public static T MinH96<T>(this T e) where T : IStyled { var s = e.Style; s.MinHeight = Length.Rems(24f); return e; }
    /// <summary>Sets MinHeight to 1px.</summary>
    public static T MinHPx1<T>(this T e) where T : IStyled { var s = e.Style; s.MinHeight = Length.Px(1); return e; }
    /// <summary>Sets MaxWidth.</summary>
    public static T MaxW<T>(this T e, Length v) where T : IStyled { var s = e.Style; s.MaxWidth = v; return e; }
    /// <summary>Sets MaxWidth to 0.</summary>
    public static T MaxW0<T>(this T e) where T : IStyled { var s = e.Style; s.MaxWidth = Length.Rems(0f); return e; }
    /// <summary>Sets MaxWidth to 0.125rem (2px at a 16px rem).</summary>
    public static T MaxW0p5<T>(this T e) where T : IStyled { var s = e.Style; s.MaxWidth = Length.Rems(0.125f); return e; }
    /// <summary>Sets MaxWidth to 0.25rem (4px at a 16px rem).</summary>
    public static T MaxW1<T>(this T e) where T : IStyled { var s = e.Style; s.MaxWidth = Length.Rems(0.25f); return e; }
    /// <summary>Sets MaxWidth to 0.375rem (6px at a 16px rem).</summary>
    public static T MaxW1p5<T>(this T e) where T : IStyled { var s = e.Style; s.MaxWidth = Length.Rems(0.375f); return e; }
    /// <summary>Sets MaxWidth to 0.5rem (8px at a 16px rem).</summary>
    public static T MaxW2<T>(this T e) where T : IStyled { var s = e.Style; s.MaxWidth = Length.Rems(0.5f); return e; }
    /// <summary>Sets MaxWidth to 0.625rem (10px at a 16px rem).</summary>
    public static T MaxW2p5<T>(this T e) where T : IStyled { var s = e.Style; s.MaxWidth = Length.Rems(0.625f); return e; }
    /// <summary>Sets MaxWidth to 0.75rem (12px at a 16px rem).</summary>
    public static T MaxW3<T>(this T e) where T : IStyled { var s = e.Style; s.MaxWidth = Length.Rems(0.75f); return e; }
    /// <summary>Sets MaxWidth to 0.875rem (14px at a 16px rem).</summary>
    public static T MaxW3p5<T>(this T e) where T : IStyled { var s = e.Style; s.MaxWidth = Length.Rems(0.875f); return e; }
    /// <summary>Sets MaxWidth to 1rem (16px at a 16px rem).</summary>
    public static T MaxW4<T>(this T e) where T : IStyled { var s = e.Style; s.MaxWidth = Length.Rems(1f); return e; }
    /// <summary>Sets MaxWidth to 1.25rem (20px at a 16px rem).</summary>
    public static T MaxW5<T>(this T e) where T : IStyled { var s = e.Style; s.MaxWidth = Length.Rems(1.25f); return e; }
    /// <summary>Sets MaxWidth to 1.5rem (24px at a 16px rem).</summary>
    public static T MaxW6<T>(this T e) where T : IStyled { var s = e.Style; s.MaxWidth = Length.Rems(1.5f); return e; }
    /// <summary>Sets MaxWidth to 1.75rem (28px at a 16px rem).</summary>
    public static T MaxW7<T>(this T e) where T : IStyled { var s = e.Style; s.MaxWidth = Length.Rems(1.75f); return e; }
    /// <summary>Sets MaxWidth to 2rem (32px at a 16px rem).</summary>
    public static T MaxW8<T>(this T e) where T : IStyled { var s = e.Style; s.MaxWidth = Length.Rems(2f); return e; }
    /// <summary>Sets MaxWidth to 2.25rem (36px at a 16px rem).</summary>
    public static T MaxW9<T>(this T e) where T : IStyled { var s = e.Style; s.MaxWidth = Length.Rems(2.25f); return e; }
    /// <summary>Sets MaxWidth to 2.5rem (40px at a 16px rem).</summary>
    public static T MaxW10<T>(this T e) where T : IStyled { var s = e.Style; s.MaxWidth = Length.Rems(2.5f); return e; }
    /// <summary>Sets MaxWidth to 2.75rem (44px at a 16px rem).</summary>
    public static T MaxW11<T>(this T e) where T : IStyled { var s = e.Style; s.MaxWidth = Length.Rems(2.75f); return e; }
    /// <summary>Sets MaxWidth to 3rem (48px at a 16px rem).</summary>
    public static T MaxW12<T>(this T e) where T : IStyled { var s = e.Style; s.MaxWidth = Length.Rems(3f); return e; }
    /// <summary>Sets MaxWidth to 4rem (64px at a 16px rem).</summary>
    public static T MaxW16<T>(this T e) where T : IStyled { var s = e.Style; s.MaxWidth = Length.Rems(4f); return e; }
    /// <summary>Sets MaxWidth to 5rem (80px at a 16px rem).</summary>
    public static T MaxW20<T>(this T e) where T : IStyled { var s = e.Style; s.MaxWidth = Length.Rems(5f); return e; }
    /// <summary>Sets MaxWidth to 6rem (96px at a 16px rem).</summary>
    public static T MaxW24<T>(this T e) where T : IStyled { var s = e.Style; s.MaxWidth = Length.Rems(6f); return e; }
    /// <summary>Sets MaxWidth to 8rem (128px at a 16px rem).</summary>
    public static T MaxW32<T>(this T e) where T : IStyled { var s = e.Style; s.MaxWidth = Length.Rems(8f); return e; }
    /// <summary>Sets MaxWidth to 10rem (160px at a 16px rem).</summary>
    public static T MaxW40<T>(this T e) where T : IStyled { var s = e.Style; s.MaxWidth = Length.Rems(10f); return e; }
    /// <summary>Sets MaxWidth to 12rem (192px at a 16px rem).</summary>
    public static T MaxW48<T>(this T e) where T : IStyled { var s = e.Style; s.MaxWidth = Length.Rems(12f); return e; }
    /// <summary>Sets MaxWidth to 14rem (224px at a 16px rem).</summary>
    public static T MaxW56<T>(this T e) where T : IStyled { var s = e.Style; s.MaxWidth = Length.Rems(14f); return e; }
    /// <summary>Sets MaxWidth to 16rem (256px at a 16px rem).</summary>
    public static T MaxW64<T>(this T e) where T : IStyled { var s = e.Style; s.MaxWidth = Length.Rems(16f); return e; }
    /// <summary>Sets MaxWidth to 18rem (288px at a 16px rem).</summary>
    public static T MaxW72<T>(this T e) where T : IStyled { var s = e.Style; s.MaxWidth = Length.Rems(18f); return e; }
    /// <summary>Sets MaxWidth to 20rem (320px at a 16px rem).</summary>
    public static T MaxW80<T>(this T e) where T : IStyled { var s = e.Style; s.MaxWidth = Length.Rems(20f); return e; }
    /// <summary>Sets MaxWidth to 24rem (384px at a 16px rem).</summary>
    public static T MaxW96<T>(this T e) where T : IStyled { var s = e.Style; s.MaxWidth = Length.Rems(24f); return e; }
    /// <summary>Sets MaxWidth to 1px.</summary>
    public static T MaxWPx1<T>(this T e) where T : IStyled { var s = e.Style; s.MaxWidth = Length.Px(1); return e; }
    /// <summary>Sets MaxHeight.</summary>
    public static T MaxH<T>(this T e, Length v) where T : IStyled { var s = e.Style; s.MaxHeight = v; return e; }
    /// <summary>Sets MaxHeight to 0.</summary>
    public static T MaxH0<T>(this T e) where T : IStyled { var s = e.Style; s.MaxHeight = Length.Rems(0f); return e; }
    /// <summary>Sets MaxHeight to 0.125rem (2px at a 16px rem).</summary>
    public static T MaxH0p5<T>(this T e) where T : IStyled { var s = e.Style; s.MaxHeight = Length.Rems(0.125f); return e; }
    /// <summary>Sets MaxHeight to 0.25rem (4px at a 16px rem).</summary>
    public static T MaxH1<T>(this T e) where T : IStyled { var s = e.Style; s.MaxHeight = Length.Rems(0.25f); return e; }
    /// <summary>Sets MaxHeight to 0.375rem (6px at a 16px rem).</summary>
    public static T MaxH1p5<T>(this T e) where T : IStyled { var s = e.Style; s.MaxHeight = Length.Rems(0.375f); return e; }
    /// <summary>Sets MaxHeight to 0.5rem (8px at a 16px rem).</summary>
    public static T MaxH2<T>(this T e) where T : IStyled { var s = e.Style; s.MaxHeight = Length.Rems(0.5f); return e; }
    /// <summary>Sets MaxHeight to 0.625rem (10px at a 16px rem).</summary>
    public static T MaxH2p5<T>(this T e) where T : IStyled { var s = e.Style; s.MaxHeight = Length.Rems(0.625f); return e; }
    /// <summary>Sets MaxHeight to 0.75rem (12px at a 16px rem).</summary>
    public static T MaxH3<T>(this T e) where T : IStyled { var s = e.Style; s.MaxHeight = Length.Rems(0.75f); return e; }
    /// <summary>Sets MaxHeight to 0.875rem (14px at a 16px rem).</summary>
    public static T MaxH3p5<T>(this T e) where T : IStyled { var s = e.Style; s.MaxHeight = Length.Rems(0.875f); return e; }
    /// <summary>Sets MaxHeight to 1rem (16px at a 16px rem).</summary>
    public static T MaxH4<T>(this T e) where T : IStyled { var s = e.Style; s.MaxHeight = Length.Rems(1f); return e; }
    /// <summary>Sets MaxHeight to 1.25rem (20px at a 16px rem).</summary>
    public static T MaxH5<T>(this T e) where T : IStyled { var s = e.Style; s.MaxHeight = Length.Rems(1.25f); return e; }
    /// <summary>Sets MaxHeight to 1.5rem (24px at a 16px rem).</summary>
    public static T MaxH6<T>(this T e) where T : IStyled { var s = e.Style; s.MaxHeight = Length.Rems(1.5f); return e; }
    /// <summary>Sets MaxHeight to 1.75rem (28px at a 16px rem).</summary>
    public static T MaxH7<T>(this T e) where T : IStyled { var s = e.Style; s.MaxHeight = Length.Rems(1.75f); return e; }
    /// <summary>Sets MaxHeight to 2rem (32px at a 16px rem).</summary>
    public static T MaxH8<T>(this T e) where T : IStyled { var s = e.Style; s.MaxHeight = Length.Rems(2f); return e; }
    /// <summary>Sets MaxHeight to 2.25rem (36px at a 16px rem).</summary>
    public static T MaxH9<T>(this T e) where T : IStyled { var s = e.Style; s.MaxHeight = Length.Rems(2.25f); return e; }
    /// <summary>Sets MaxHeight to 2.5rem (40px at a 16px rem).</summary>
    public static T MaxH10<T>(this T e) where T : IStyled { var s = e.Style; s.MaxHeight = Length.Rems(2.5f); return e; }
    /// <summary>Sets MaxHeight to 2.75rem (44px at a 16px rem).</summary>
    public static T MaxH11<T>(this T e) where T : IStyled { var s = e.Style; s.MaxHeight = Length.Rems(2.75f); return e; }
    /// <summary>Sets MaxHeight to 3rem (48px at a 16px rem).</summary>
    public static T MaxH12<T>(this T e) where T : IStyled { var s = e.Style; s.MaxHeight = Length.Rems(3f); return e; }
    /// <summary>Sets MaxHeight to 4rem (64px at a 16px rem).</summary>
    public static T MaxH16<T>(this T e) where T : IStyled { var s = e.Style; s.MaxHeight = Length.Rems(4f); return e; }
    /// <summary>Sets MaxHeight to 5rem (80px at a 16px rem).</summary>
    public static T MaxH20<T>(this T e) where T : IStyled { var s = e.Style; s.MaxHeight = Length.Rems(5f); return e; }
    /// <summary>Sets MaxHeight to 6rem (96px at a 16px rem).</summary>
    public static T MaxH24<T>(this T e) where T : IStyled { var s = e.Style; s.MaxHeight = Length.Rems(6f); return e; }
    /// <summary>Sets MaxHeight to 8rem (128px at a 16px rem).</summary>
    public static T MaxH32<T>(this T e) where T : IStyled { var s = e.Style; s.MaxHeight = Length.Rems(8f); return e; }
    /// <summary>Sets MaxHeight to 10rem (160px at a 16px rem).</summary>
    public static T MaxH40<T>(this T e) where T : IStyled { var s = e.Style; s.MaxHeight = Length.Rems(10f); return e; }
    /// <summary>Sets MaxHeight to 12rem (192px at a 16px rem).</summary>
    public static T MaxH48<T>(this T e) where T : IStyled { var s = e.Style; s.MaxHeight = Length.Rems(12f); return e; }
    /// <summary>Sets MaxHeight to 14rem (224px at a 16px rem).</summary>
    public static T MaxH56<T>(this T e) where T : IStyled { var s = e.Style; s.MaxHeight = Length.Rems(14f); return e; }
    /// <summary>Sets MaxHeight to 16rem (256px at a 16px rem).</summary>
    public static T MaxH64<T>(this T e) where T : IStyled { var s = e.Style; s.MaxHeight = Length.Rems(16f); return e; }
    /// <summary>Sets MaxHeight to 18rem (288px at a 16px rem).</summary>
    public static T MaxH72<T>(this T e) where T : IStyled { var s = e.Style; s.MaxHeight = Length.Rems(18f); return e; }
    /// <summary>Sets MaxHeight to 20rem (320px at a 16px rem).</summary>
    public static T MaxH80<T>(this T e) where T : IStyled { var s = e.Style; s.MaxHeight = Length.Rems(20f); return e; }
    /// <summary>Sets MaxHeight to 24rem (384px at a 16px rem).</summary>
    public static T MaxH96<T>(this T e) where T : IStyled { var s = e.Style; s.MaxHeight = Length.Rems(24f); return e; }
    /// <summary>Sets MaxHeight to 1px.</summary>
    public static T MaxHPx1<T>(this T e) where T : IStyled { var s = e.Style; s.MaxHeight = Length.Px(1); return e; }
    /// <summary>Sets InsetTop.</summary>
    public static T Top<T>(this T e, Length v) where T : IStyled { var s = e.Style; s.InsetTop = v; return e; }
    /// <summary>Sets InsetTop to 0.</summary>
    public static T Top0<T>(this T e) where T : IStyled { var s = e.Style; s.InsetTop = Length.Rems(0f); return e; }
    /// <summary>Sets InsetTop to 0.125rem (2px at a 16px rem).</summary>
    public static T Top0p5<T>(this T e) where T : IStyled { var s = e.Style; s.InsetTop = Length.Rems(0.125f); return e; }
    /// <summary>Sets InsetTop to 0.25rem (4px at a 16px rem).</summary>
    public static T Top1<T>(this T e) where T : IStyled { var s = e.Style; s.InsetTop = Length.Rems(0.25f); return e; }
    /// <summary>Sets InsetTop to 0.375rem (6px at a 16px rem).</summary>
    public static T Top1p5<T>(this T e) where T : IStyled { var s = e.Style; s.InsetTop = Length.Rems(0.375f); return e; }
    /// <summary>Sets InsetTop to 0.5rem (8px at a 16px rem).</summary>
    public static T Top2<T>(this T e) where T : IStyled { var s = e.Style; s.InsetTop = Length.Rems(0.5f); return e; }
    /// <summary>Sets InsetTop to 0.625rem (10px at a 16px rem).</summary>
    public static T Top2p5<T>(this T e) where T : IStyled { var s = e.Style; s.InsetTop = Length.Rems(0.625f); return e; }
    /// <summary>Sets InsetTop to 0.75rem (12px at a 16px rem).</summary>
    public static T Top3<T>(this T e) where T : IStyled { var s = e.Style; s.InsetTop = Length.Rems(0.75f); return e; }
    /// <summary>Sets InsetTop to 0.875rem (14px at a 16px rem).</summary>
    public static T Top3p5<T>(this T e) where T : IStyled { var s = e.Style; s.InsetTop = Length.Rems(0.875f); return e; }
    /// <summary>Sets InsetTop to 1rem (16px at a 16px rem).</summary>
    public static T Top4<T>(this T e) where T : IStyled { var s = e.Style; s.InsetTop = Length.Rems(1f); return e; }
    /// <summary>Sets InsetTop to 1.25rem (20px at a 16px rem).</summary>
    public static T Top5<T>(this T e) where T : IStyled { var s = e.Style; s.InsetTop = Length.Rems(1.25f); return e; }
    /// <summary>Sets InsetTop to 1.5rem (24px at a 16px rem).</summary>
    public static T Top6<T>(this T e) where T : IStyled { var s = e.Style; s.InsetTop = Length.Rems(1.5f); return e; }
    /// <summary>Sets InsetTop to 1.75rem (28px at a 16px rem).</summary>
    public static T Top7<T>(this T e) where T : IStyled { var s = e.Style; s.InsetTop = Length.Rems(1.75f); return e; }
    /// <summary>Sets InsetTop to 2rem (32px at a 16px rem).</summary>
    public static T Top8<T>(this T e) where T : IStyled { var s = e.Style; s.InsetTop = Length.Rems(2f); return e; }
    /// <summary>Sets InsetTop to 2.25rem (36px at a 16px rem).</summary>
    public static T Top9<T>(this T e) where T : IStyled { var s = e.Style; s.InsetTop = Length.Rems(2.25f); return e; }
    /// <summary>Sets InsetTop to 2.5rem (40px at a 16px rem).</summary>
    public static T Top10<T>(this T e) where T : IStyled { var s = e.Style; s.InsetTop = Length.Rems(2.5f); return e; }
    /// <summary>Sets InsetTop to 2.75rem (44px at a 16px rem).</summary>
    public static T Top11<T>(this T e) where T : IStyled { var s = e.Style; s.InsetTop = Length.Rems(2.75f); return e; }
    /// <summary>Sets InsetTop to 3rem (48px at a 16px rem).</summary>
    public static T Top12<T>(this T e) where T : IStyled { var s = e.Style; s.InsetTop = Length.Rems(3f); return e; }
    /// <summary>Sets InsetTop to 4rem (64px at a 16px rem).</summary>
    public static T Top16<T>(this T e) where T : IStyled { var s = e.Style; s.InsetTop = Length.Rems(4f); return e; }
    /// <summary>Sets InsetTop to 5rem (80px at a 16px rem).</summary>
    public static T Top20<T>(this T e) where T : IStyled { var s = e.Style; s.InsetTop = Length.Rems(5f); return e; }
    /// <summary>Sets InsetTop to 6rem (96px at a 16px rem).</summary>
    public static T Top24<T>(this T e) where T : IStyled { var s = e.Style; s.InsetTop = Length.Rems(6f); return e; }
    /// <summary>Sets InsetTop to 8rem (128px at a 16px rem).</summary>
    public static T Top32<T>(this T e) where T : IStyled { var s = e.Style; s.InsetTop = Length.Rems(8f); return e; }
    /// <summary>Sets InsetTop to 10rem (160px at a 16px rem).</summary>
    public static T Top40<T>(this T e) where T : IStyled { var s = e.Style; s.InsetTop = Length.Rems(10f); return e; }
    /// <summary>Sets InsetTop to 12rem (192px at a 16px rem).</summary>
    public static T Top48<T>(this T e) where T : IStyled { var s = e.Style; s.InsetTop = Length.Rems(12f); return e; }
    /// <summary>Sets InsetTop to 14rem (224px at a 16px rem).</summary>
    public static T Top56<T>(this T e) where T : IStyled { var s = e.Style; s.InsetTop = Length.Rems(14f); return e; }
    /// <summary>Sets InsetTop to 16rem (256px at a 16px rem).</summary>
    public static T Top64<T>(this T e) where T : IStyled { var s = e.Style; s.InsetTop = Length.Rems(16f); return e; }
    /// <summary>Sets InsetTop to 18rem (288px at a 16px rem).</summary>
    public static T Top72<T>(this T e) where T : IStyled { var s = e.Style; s.InsetTop = Length.Rems(18f); return e; }
    /// <summary>Sets InsetTop to 20rem (320px at a 16px rem).</summary>
    public static T Top80<T>(this T e) where T : IStyled { var s = e.Style; s.InsetTop = Length.Rems(20f); return e; }
    /// <summary>Sets InsetTop to 24rem (384px at a 16px rem).</summary>
    public static T Top96<T>(this T e) where T : IStyled { var s = e.Style; s.InsetTop = Length.Rems(24f); return e; }
    /// <summary>Sets InsetTop to 1px.</summary>
    public static T TopPx1<T>(this T e) where T : IStyled { var s = e.Style; s.InsetTop = Length.Px(1); return e; }
    /// <summary>Sets InsetRight.</summary>
    public static T Right<T>(this T e, Length v) where T : IStyled { var s = e.Style; s.InsetRight = v; return e; }
    /// <summary>Sets InsetRight to 0.</summary>
    public static T Right0<T>(this T e) where T : IStyled { var s = e.Style; s.InsetRight = Length.Rems(0f); return e; }
    /// <summary>Sets InsetRight to 0.125rem (2px at a 16px rem).</summary>
    public static T Right0p5<T>(this T e) where T : IStyled { var s = e.Style; s.InsetRight = Length.Rems(0.125f); return e; }
    /// <summary>Sets InsetRight to 0.25rem (4px at a 16px rem).</summary>
    public static T Right1<T>(this T e) where T : IStyled { var s = e.Style; s.InsetRight = Length.Rems(0.25f); return e; }
    /// <summary>Sets InsetRight to 0.375rem (6px at a 16px rem).</summary>
    public static T Right1p5<T>(this T e) where T : IStyled { var s = e.Style; s.InsetRight = Length.Rems(0.375f); return e; }
    /// <summary>Sets InsetRight to 0.5rem (8px at a 16px rem).</summary>
    public static T Right2<T>(this T e) where T : IStyled { var s = e.Style; s.InsetRight = Length.Rems(0.5f); return e; }
    /// <summary>Sets InsetRight to 0.625rem (10px at a 16px rem).</summary>
    public static T Right2p5<T>(this T e) where T : IStyled { var s = e.Style; s.InsetRight = Length.Rems(0.625f); return e; }
    /// <summary>Sets InsetRight to 0.75rem (12px at a 16px rem).</summary>
    public static T Right3<T>(this T e) where T : IStyled { var s = e.Style; s.InsetRight = Length.Rems(0.75f); return e; }
    /// <summary>Sets InsetRight to 0.875rem (14px at a 16px rem).</summary>
    public static T Right3p5<T>(this T e) where T : IStyled { var s = e.Style; s.InsetRight = Length.Rems(0.875f); return e; }
    /// <summary>Sets InsetRight to 1rem (16px at a 16px rem).</summary>
    public static T Right4<T>(this T e) where T : IStyled { var s = e.Style; s.InsetRight = Length.Rems(1f); return e; }
    /// <summary>Sets InsetRight to 1.25rem (20px at a 16px rem).</summary>
    public static T Right5<T>(this T e) where T : IStyled { var s = e.Style; s.InsetRight = Length.Rems(1.25f); return e; }
    /// <summary>Sets InsetRight to 1.5rem (24px at a 16px rem).</summary>
    public static T Right6<T>(this T e) where T : IStyled { var s = e.Style; s.InsetRight = Length.Rems(1.5f); return e; }
    /// <summary>Sets InsetRight to 1.75rem (28px at a 16px rem).</summary>
    public static T Right7<T>(this T e) where T : IStyled { var s = e.Style; s.InsetRight = Length.Rems(1.75f); return e; }
    /// <summary>Sets InsetRight to 2rem (32px at a 16px rem).</summary>
    public static T Right8<T>(this T e) where T : IStyled { var s = e.Style; s.InsetRight = Length.Rems(2f); return e; }
    /// <summary>Sets InsetRight to 2.25rem (36px at a 16px rem).</summary>
    public static T Right9<T>(this T e) where T : IStyled { var s = e.Style; s.InsetRight = Length.Rems(2.25f); return e; }
    /// <summary>Sets InsetRight to 2.5rem (40px at a 16px rem).</summary>
    public static T Right10<T>(this T e) where T : IStyled { var s = e.Style; s.InsetRight = Length.Rems(2.5f); return e; }
    /// <summary>Sets InsetRight to 2.75rem (44px at a 16px rem).</summary>
    public static T Right11<T>(this T e) where T : IStyled { var s = e.Style; s.InsetRight = Length.Rems(2.75f); return e; }
    /// <summary>Sets InsetRight to 3rem (48px at a 16px rem).</summary>
    public static T Right12<T>(this T e) where T : IStyled { var s = e.Style; s.InsetRight = Length.Rems(3f); return e; }
    /// <summary>Sets InsetRight to 4rem (64px at a 16px rem).</summary>
    public static T Right16<T>(this T e) where T : IStyled { var s = e.Style; s.InsetRight = Length.Rems(4f); return e; }
    /// <summary>Sets InsetRight to 5rem (80px at a 16px rem).</summary>
    public static T Right20<T>(this T e) where T : IStyled { var s = e.Style; s.InsetRight = Length.Rems(5f); return e; }
    /// <summary>Sets InsetRight to 6rem (96px at a 16px rem).</summary>
    public static T Right24<T>(this T e) where T : IStyled { var s = e.Style; s.InsetRight = Length.Rems(6f); return e; }
    /// <summary>Sets InsetRight to 8rem (128px at a 16px rem).</summary>
    public static T Right32<T>(this T e) where T : IStyled { var s = e.Style; s.InsetRight = Length.Rems(8f); return e; }
    /// <summary>Sets InsetRight to 10rem (160px at a 16px rem).</summary>
    public static T Right40<T>(this T e) where T : IStyled { var s = e.Style; s.InsetRight = Length.Rems(10f); return e; }
    /// <summary>Sets InsetRight to 12rem (192px at a 16px rem).</summary>
    public static T Right48<T>(this T e) where T : IStyled { var s = e.Style; s.InsetRight = Length.Rems(12f); return e; }
    /// <summary>Sets InsetRight to 14rem (224px at a 16px rem).</summary>
    public static T Right56<T>(this T e) where T : IStyled { var s = e.Style; s.InsetRight = Length.Rems(14f); return e; }
    /// <summary>Sets InsetRight to 16rem (256px at a 16px rem).</summary>
    public static T Right64<T>(this T e) where T : IStyled { var s = e.Style; s.InsetRight = Length.Rems(16f); return e; }
    /// <summary>Sets InsetRight to 18rem (288px at a 16px rem).</summary>
    public static T Right72<T>(this T e) where T : IStyled { var s = e.Style; s.InsetRight = Length.Rems(18f); return e; }
    /// <summary>Sets InsetRight to 20rem (320px at a 16px rem).</summary>
    public static T Right80<T>(this T e) where T : IStyled { var s = e.Style; s.InsetRight = Length.Rems(20f); return e; }
    /// <summary>Sets InsetRight to 24rem (384px at a 16px rem).</summary>
    public static T Right96<T>(this T e) where T : IStyled { var s = e.Style; s.InsetRight = Length.Rems(24f); return e; }
    /// <summary>Sets InsetRight to 1px.</summary>
    public static T RightPx1<T>(this T e) where T : IStyled { var s = e.Style; s.InsetRight = Length.Px(1); return e; }
    /// <summary>Sets InsetBottom.</summary>
    public static T Bottom<T>(this T e, Length v) where T : IStyled { var s = e.Style; s.InsetBottom = v; return e; }
    /// <summary>Sets InsetBottom to 0.</summary>
    public static T Bottom0<T>(this T e) where T : IStyled { var s = e.Style; s.InsetBottom = Length.Rems(0f); return e; }
    /// <summary>Sets InsetBottom to 0.125rem (2px at a 16px rem).</summary>
    public static T Bottom0p5<T>(this T e) where T : IStyled { var s = e.Style; s.InsetBottom = Length.Rems(0.125f); return e; }
    /// <summary>Sets InsetBottom to 0.25rem (4px at a 16px rem).</summary>
    public static T Bottom1<T>(this T e) where T : IStyled { var s = e.Style; s.InsetBottom = Length.Rems(0.25f); return e; }
    /// <summary>Sets InsetBottom to 0.375rem (6px at a 16px rem).</summary>
    public static T Bottom1p5<T>(this T e) where T : IStyled { var s = e.Style; s.InsetBottom = Length.Rems(0.375f); return e; }
    /// <summary>Sets InsetBottom to 0.5rem (8px at a 16px rem).</summary>
    public static T Bottom2<T>(this T e) where T : IStyled { var s = e.Style; s.InsetBottom = Length.Rems(0.5f); return e; }
    /// <summary>Sets InsetBottom to 0.625rem (10px at a 16px rem).</summary>
    public static T Bottom2p5<T>(this T e) where T : IStyled { var s = e.Style; s.InsetBottom = Length.Rems(0.625f); return e; }
    /// <summary>Sets InsetBottom to 0.75rem (12px at a 16px rem).</summary>
    public static T Bottom3<T>(this T e) where T : IStyled { var s = e.Style; s.InsetBottom = Length.Rems(0.75f); return e; }
    /// <summary>Sets InsetBottom to 0.875rem (14px at a 16px rem).</summary>
    public static T Bottom3p5<T>(this T e) where T : IStyled { var s = e.Style; s.InsetBottom = Length.Rems(0.875f); return e; }
    /// <summary>Sets InsetBottom to 1rem (16px at a 16px rem).</summary>
    public static T Bottom4<T>(this T e) where T : IStyled { var s = e.Style; s.InsetBottom = Length.Rems(1f); return e; }
    /// <summary>Sets InsetBottom to 1.25rem (20px at a 16px rem).</summary>
    public static T Bottom5<T>(this T e) where T : IStyled { var s = e.Style; s.InsetBottom = Length.Rems(1.25f); return e; }
    /// <summary>Sets InsetBottom to 1.5rem (24px at a 16px rem).</summary>
    public static T Bottom6<T>(this T e) where T : IStyled { var s = e.Style; s.InsetBottom = Length.Rems(1.5f); return e; }
    /// <summary>Sets InsetBottom to 1.75rem (28px at a 16px rem).</summary>
    public static T Bottom7<T>(this T e) where T : IStyled { var s = e.Style; s.InsetBottom = Length.Rems(1.75f); return e; }
    /// <summary>Sets InsetBottom to 2rem (32px at a 16px rem).</summary>
    public static T Bottom8<T>(this T e) where T : IStyled { var s = e.Style; s.InsetBottom = Length.Rems(2f); return e; }
    /// <summary>Sets InsetBottom to 2.25rem (36px at a 16px rem).</summary>
    public static T Bottom9<T>(this T e) where T : IStyled { var s = e.Style; s.InsetBottom = Length.Rems(2.25f); return e; }
    /// <summary>Sets InsetBottom to 2.5rem (40px at a 16px rem).</summary>
    public static T Bottom10<T>(this T e) where T : IStyled { var s = e.Style; s.InsetBottom = Length.Rems(2.5f); return e; }
    /// <summary>Sets InsetBottom to 2.75rem (44px at a 16px rem).</summary>
    public static T Bottom11<T>(this T e) where T : IStyled { var s = e.Style; s.InsetBottom = Length.Rems(2.75f); return e; }
    /// <summary>Sets InsetBottom to 3rem (48px at a 16px rem).</summary>
    public static T Bottom12<T>(this T e) where T : IStyled { var s = e.Style; s.InsetBottom = Length.Rems(3f); return e; }
    /// <summary>Sets InsetBottom to 4rem (64px at a 16px rem).</summary>
    public static T Bottom16<T>(this T e) where T : IStyled { var s = e.Style; s.InsetBottom = Length.Rems(4f); return e; }
    /// <summary>Sets InsetBottom to 5rem (80px at a 16px rem).</summary>
    public static T Bottom20<T>(this T e) where T : IStyled { var s = e.Style; s.InsetBottom = Length.Rems(5f); return e; }
    /// <summary>Sets InsetBottom to 6rem (96px at a 16px rem).</summary>
    public static T Bottom24<T>(this T e) where T : IStyled { var s = e.Style; s.InsetBottom = Length.Rems(6f); return e; }
    /// <summary>Sets InsetBottom to 8rem (128px at a 16px rem).</summary>
    public static T Bottom32<T>(this T e) where T : IStyled { var s = e.Style; s.InsetBottom = Length.Rems(8f); return e; }
    /// <summary>Sets InsetBottom to 10rem (160px at a 16px rem).</summary>
    public static T Bottom40<T>(this T e) where T : IStyled { var s = e.Style; s.InsetBottom = Length.Rems(10f); return e; }
    /// <summary>Sets InsetBottom to 12rem (192px at a 16px rem).</summary>
    public static T Bottom48<T>(this T e) where T : IStyled { var s = e.Style; s.InsetBottom = Length.Rems(12f); return e; }
    /// <summary>Sets InsetBottom to 14rem (224px at a 16px rem).</summary>
    public static T Bottom56<T>(this T e) where T : IStyled { var s = e.Style; s.InsetBottom = Length.Rems(14f); return e; }
    /// <summary>Sets InsetBottom to 16rem (256px at a 16px rem).</summary>
    public static T Bottom64<T>(this T e) where T : IStyled { var s = e.Style; s.InsetBottom = Length.Rems(16f); return e; }
    /// <summary>Sets InsetBottom to 18rem (288px at a 16px rem).</summary>
    public static T Bottom72<T>(this T e) where T : IStyled { var s = e.Style; s.InsetBottom = Length.Rems(18f); return e; }
    /// <summary>Sets InsetBottom to 20rem (320px at a 16px rem).</summary>
    public static T Bottom80<T>(this T e) where T : IStyled { var s = e.Style; s.InsetBottom = Length.Rems(20f); return e; }
    /// <summary>Sets InsetBottom to 24rem (384px at a 16px rem).</summary>
    public static T Bottom96<T>(this T e) where T : IStyled { var s = e.Style; s.InsetBottom = Length.Rems(24f); return e; }
    /// <summary>Sets InsetBottom to 1px.</summary>
    public static T BottomPx1<T>(this T e) where T : IStyled { var s = e.Style; s.InsetBottom = Length.Px(1); return e; }
    /// <summary>Sets InsetLeft.</summary>
    public static T Left<T>(this T e, Length v) where T : IStyled { var s = e.Style; s.InsetLeft = v; return e; }
    /// <summary>Sets InsetLeft to 0.</summary>
    public static T Left0<T>(this T e) where T : IStyled { var s = e.Style; s.InsetLeft = Length.Rems(0f); return e; }
    /// <summary>Sets InsetLeft to 0.125rem (2px at a 16px rem).</summary>
    public static T Left0p5<T>(this T e) where T : IStyled { var s = e.Style; s.InsetLeft = Length.Rems(0.125f); return e; }
    /// <summary>Sets InsetLeft to 0.25rem (4px at a 16px rem).</summary>
    public static T Left1<T>(this T e) where T : IStyled { var s = e.Style; s.InsetLeft = Length.Rems(0.25f); return e; }
    /// <summary>Sets InsetLeft to 0.375rem (6px at a 16px rem).</summary>
    public static T Left1p5<T>(this T e) where T : IStyled { var s = e.Style; s.InsetLeft = Length.Rems(0.375f); return e; }
    /// <summary>Sets InsetLeft to 0.5rem (8px at a 16px rem).</summary>
    public static T Left2<T>(this T e) where T : IStyled { var s = e.Style; s.InsetLeft = Length.Rems(0.5f); return e; }
    /// <summary>Sets InsetLeft to 0.625rem (10px at a 16px rem).</summary>
    public static T Left2p5<T>(this T e) where T : IStyled { var s = e.Style; s.InsetLeft = Length.Rems(0.625f); return e; }
    /// <summary>Sets InsetLeft to 0.75rem (12px at a 16px rem).</summary>
    public static T Left3<T>(this T e) where T : IStyled { var s = e.Style; s.InsetLeft = Length.Rems(0.75f); return e; }
    /// <summary>Sets InsetLeft to 0.875rem (14px at a 16px rem).</summary>
    public static T Left3p5<T>(this T e) where T : IStyled { var s = e.Style; s.InsetLeft = Length.Rems(0.875f); return e; }
    /// <summary>Sets InsetLeft to 1rem (16px at a 16px rem).</summary>
    public static T Left4<T>(this T e) where T : IStyled { var s = e.Style; s.InsetLeft = Length.Rems(1f); return e; }
    /// <summary>Sets InsetLeft to 1.25rem (20px at a 16px rem).</summary>
    public static T Left5<T>(this T e) where T : IStyled { var s = e.Style; s.InsetLeft = Length.Rems(1.25f); return e; }
    /// <summary>Sets InsetLeft to 1.5rem (24px at a 16px rem).</summary>
    public static T Left6<T>(this T e) where T : IStyled { var s = e.Style; s.InsetLeft = Length.Rems(1.5f); return e; }
    /// <summary>Sets InsetLeft to 1.75rem (28px at a 16px rem).</summary>
    public static T Left7<T>(this T e) where T : IStyled { var s = e.Style; s.InsetLeft = Length.Rems(1.75f); return e; }
    /// <summary>Sets InsetLeft to 2rem (32px at a 16px rem).</summary>
    public static T Left8<T>(this T e) where T : IStyled { var s = e.Style; s.InsetLeft = Length.Rems(2f); return e; }
    /// <summary>Sets InsetLeft to 2.25rem (36px at a 16px rem).</summary>
    public static T Left9<T>(this T e) where T : IStyled { var s = e.Style; s.InsetLeft = Length.Rems(2.25f); return e; }
    /// <summary>Sets InsetLeft to 2.5rem (40px at a 16px rem).</summary>
    public static T Left10<T>(this T e) where T : IStyled { var s = e.Style; s.InsetLeft = Length.Rems(2.5f); return e; }
    /// <summary>Sets InsetLeft to 2.75rem (44px at a 16px rem).</summary>
    public static T Left11<T>(this T e) where T : IStyled { var s = e.Style; s.InsetLeft = Length.Rems(2.75f); return e; }
    /// <summary>Sets InsetLeft to 3rem (48px at a 16px rem).</summary>
    public static T Left12<T>(this T e) where T : IStyled { var s = e.Style; s.InsetLeft = Length.Rems(3f); return e; }
    /// <summary>Sets InsetLeft to 4rem (64px at a 16px rem).</summary>
    public static T Left16<T>(this T e) where T : IStyled { var s = e.Style; s.InsetLeft = Length.Rems(4f); return e; }
    /// <summary>Sets InsetLeft to 5rem (80px at a 16px rem).</summary>
    public static T Left20<T>(this T e) where T : IStyled { var s = e.Style; s.InsetLeft = Length.Rems(5f); return e; }
    /// <summary>Sets InsetLeft to 6rem (96px at a 16px rem).</summary>
    public static T Left24<T>(this T e) where T : IStyled { var s = e.Style; s.InsetLeft = Length.Rems(6f); return e; }
    /// <summary>Sets InsetLeft to 8rem (128px at a 16px rem).</summary>
    public static T Left32<T>(this T e) where T : IStyled { var s = e.Style; s.InsetLeft = Length.Rems(8f); return e; }
    /// <summary>Sets InsetLeft to 10rem (160px at a 16px rem).</summary>
    public static T Left40<T>(this T e) where T : IStyled { var s = e.Style; s.InsetLeft = Length.Rems(10f); return e; }
    /// <summary>Sets InsetLeft to 12rem (192px at a 16px rem).</summary>
    public static T Left48<T>(this T e) where T : IStyled { var s = e.Style; s.InsetLeft = Length.Rems(12f); return e; }
    /// <summary>Sets InsetLeft to 14rem (224px at a 16px rem).</summary>
    public static T Left56<T>(this T e) where T : IStyled { var s = e.Style; s.InsetLeft = Length.Rems(14f); return e; }
    /// <summary>Sets InsetLeft to 16rem (256px at a 16px rem).</summary>
    public static T Left64<T>(this T e) where T : IStyled { var s = e.Style; s.InsetLeft = Length.Rems(16f); return e; }
    /// <summary>Sets InsetLeft to 18rem (288px at a 16px rem).</summary>
    public static T Left72<T>(this T e) where T : IStyled { var s = e.Style; s.InsetLeft = Length.Rems(18f); return e; }
    /// <summary>Sets InsetLeft to 20rem (320px at a 16px rem).</summary>
    public static T Left80<T>(this T e) where T : IStyled { var s = e.Style; s.InsetLeft = Length.Rems(20f); return e; }
    /// <summary>Sets InsetLeft to 24rem (384px at a 16px rem).</summary>
    public static T Left96<T>(this T e) where T : IStyled { var s = e.Style; s.InsetLeft = Length.Rems(24f); return e; }
    /// <summary>Sets InsetLeft to 1px.</summary>
    public static T LeftPx1<T>(this T e) where T : IStyled { var s = e.Style; s.InsetLeft = Length.Px(1); return e; }
    /// <summary>Sets InsetTop, InsetRight, InsetBottom, InsetLeft.</summary>
    public static T Inset<T>(this T e, Length v) where T : IStyled { var s = e.Style; s.InsetTop = v; s.InsetRight = v; s.InsetBottom = v; s.InsetLeft = v; return e; }
    /// <summary>Sets InsetTop, InsetRight, InsetBottom, InsetLeft to 0.</summary>
    public static T Inset0<T>(this T e) where T : IStyled { var s = e.Style; s.InsetTop = Length.Rems(0f); s.InsetRight = Length.Rems(0f); s.InsetBottom = Length.Rems(0f); s.InsetLeft = Length.Rems(0f); return e; }
    /// <summary>Sets InsetTop, InsetRight, InsetBottom, InsetLeft to 0.125rem (2px at a 16px rem).</summary>
    public static T Inset0p5<T>(this T e) where T : IStyled { var s = e.Style; s.InsetTop = Length.Rems(0.125f); s.InsetRight = Length.Rems(0.125f); s.InsetBottom = Length.Rems(0.125f); s.InsetLeft = Length.Rems(0.125f); return e; }
    /// <summary>Sets InsetTop, InsetRight, InsetBottom, InsetLeft to 0.25rem (4px at a 16px rem).</summary>
    public static T Inset1<T>(this T e) where T : IStyled { var s = e.Style; s.InsetTop = Length.Rems(0.25f); s.InsetRight = Length.Rems(0.25f); s.InsetBottom = Length.Rems(0.25f); s.InsetLeft = Length.Rems(0.25f); return e; }
    /// <summary>Sets InsetTop, InsetRight, InsetBottom, InsetLeft to 0.375rem (6px at a 16px rem).</summary>
    public static T Inset1p5<T>(this T e) where T : IStyled { var s = e.Style; s.InsetTop = Length.Rems(0.375f); s.InsetRight = Length.Rems(0.375f); s.InsetBottom = Length.Rems(0.375f); s.InsetLeft = Length.Rems(0.375f); return e; }
    /// <summary>Sets InsetTop, InsetRight, InsetBottom, InsetLeft to 0.5rem (8px at a 16px rem).</summary>
    public static T Inset2<T>(this T e) where T : IStyled { var s = e.Style; s.InsetTop = Length.Rems(0.5f); s.InsetRight = Length.Rems(0.5f); s.InsetBottom = Length.Rems(0.5f); s.InsetLeft = Length.Rems(0.5f); return e; }
    /// <summary>Sets InsetTop, InsetRight, InsetBottom, InsetLeft to 0.625rem (10px at a 16px rem).</summary>
    public static T Inset2p5<T>(this T e) where T : IStyled { var s = e.Style; s.InsetTop = Length.Rems(0.625f); s.InsetRight = Length.Rems(0.625f); s.InsetBottom = Length.Rems(0.625f); s.InsetLeft = Length.Rems(0.625f); return e; }
    /// <summary>Sets InsetTop, InsetRight, InsetBottom, InsetLeft to 0.75rem (12px at a 16px rem).</summary>
    public static T Inset3<T>(this T e) where T : IStyled { var s = e.Style; s.InsetTop = Length.Rems(0.75f); s.InsetRight = Length.Rems(0.75f); s.InsetBottom = Length.Rems(0.75f); s.InsetLeft = Length.Rems(0.75f); return e; }
    /// <summary>Sets InsetTop, InsetRight, InsetBottom, InsetLeft to 0.875rem (14px at a 16px rem).</summary>
    public static T Inset3p5<T>(this T e) where T : IStyled { var s = e.Style; s.InsetTop = Length.Rems(0.875f); s.InsetRight = Length.Rems(0.875f); s.InsetBottom = Length.Rems(0.875f); s.InsetLeft = Length.Rems(0.875f); return e; }
    /// <summary>Sets InsetTop, InsetRight, InsetBottom, InsetLeft to 1rem (16px at a 16px rem).</summary>
    public static T Inset4<T>(this T e) where T : IStyled { var s = e.Style; s.InsetTop = Length.Rems(1f); s.InsetRight = Length.Rems(1f); s.InsetBottom = Length.Rems(1f); s.InsetLeft = Length.Rems(1f); return e; }
    /// <summary>Sets InsetTop, InsetRight, InsetBottom, InsetLeft to 1.25rem (20px at a 16px rem).</summary>
    public static T Inset5<T>(this T e) where T : IStyled { var s = e.Style; s.InsetTop = Length.Rems(1.25f); s.InsetRight = Length.Rems(1.25f); s.InsetBottom = Length.Rems(1.25f); s.InsetLeft = Length.Rems(1.25f); return e; }
    /// <summary>Sets InsetTop, InsetRight, InsetBottom, InsetLeft to 1.5rem (24px at a 16px rem).</summary>
    public static T Inset6<T>(this T e) where T : IStyled { var s = e.Style; s.InsetTop = Length.Rems(1.5f); s.InsetRight = Length.Rems(1.5f); s.InsetBottom = Length.Rems(1.5f); s.InsetLeft = Length.Rems(1.5f); return e; }
    /// <summary>Sets InsetTop, InsetRight, InsetBottom, InsetLeft to 1.75rem (28px at a 16px rem).</summary>
    public static T Inset7<T>(this T e) where T : IStyled { var s = e.Style; s.InsetTop = Length.Rems(1.75f); s.InsetRight = Length.Rems(1.75f); s.InsetBottom = Length.Rems(1.75f); s.InsetLeft = Length.Rems(1.75f); return e; }
    /// <summary>Sets InsetTop, InsetRight, InsetBottom, InsetLeft to 2rem (32px at a 16px rem).</summary>
    public static T Inset8<T>(this T e) where T : IStyled { var s = e.Style; s.InsetTop = Length.Rems(2f); s.InsetRight = Length.Rems(2f); s.InsetBottom = Length.Rems(2f); s.InsetLeft = Length.Rems(2f); return e; }
    /// <summary>Sets InsetTop, InsetRight, InsetBottom, InsetLeft to 2.25rem (36px at a 16px rem).</summary>
    public static T Inset9<T>(this T e) where T : IStyled { var s = e.Style; s.InsetTop = Length.Rems(2.25f); s.InsetRight = Length.Rems(2.25f); s.InsetBottom = Length.Rems(2.25f); s.InsetLeft = Length.Rems(2.25f); return e; }
    /// <summary>Sets InsetTop, InsetRight, InsetBottom, InsetLeft to 2.5rem (40px at a 16px rem).</summary>
    public static T Inset10<T>(this T e) where T : IStyled { var s = e.Style; s.InsetTop = Length.Rems(2.5f); s.InsetRight = Length.Rems(2.5f); s.InsetBottom = Length.Rems(2.5f); s.InsetLeft = Length.Rems(2.5f); return e; }
    /// <summary>Sets InsetTop, InsetRight, InsetBottom, InsetLeft to 2.75rem (44px at a 16px rem).</summary>
    public static T Inset11<T>(this T e) where T : IStyled { var s = e.Style; s.InsetTop = Length.Rems(2.75f); s.InsetRight = Length.Rems(2.75f); s.InsetBottom = Length.Rems(2.75f); s.InsetLeft = Length.Rems(2.75f); return e; }
    /// <summary>Sets InsetTop, InsetRight, InsetBottom, InsetLeft to 3rem (48px at a 16px rem).</summary>
    public static T Inset12<T>(this T e) where T : IStyled { var s = e.Style; s.InsetTop = Length.Rems(3f); s.InsetRight = Length.Rems(3f); s.InsetBottom = Length.Rems(3f); s.InsetLeft = Length.Rems(3f); return e; }
    /// <summary>Sets InsetTop, InsetRight, InsetBottom, InsetLeft to 4rem (64px at a 16px rem).</summary>
    public static T Inset16<T>(this T e) where T : IStyled { var s = e.Style; s.InsetTop = Length.Rems(4f); s.InsetRight = Length.Rems(4f); s.InsetBottom = Length.Rems(4f); s.InsetLeft = Length.Rems(4f); return e; }
    /// <summary>Sets InsetTop, InsetRight, InsetBottom, InsetLeft to 5rem (80px at a 16px rem).</summary>
    public static T Inset20<T>(this T e) where T : IStyled { var s = e.Style; s.InsetTop = Length.Rems(5f); s.InsetRight = Length.Rems(5f); s.InsetBottom = Length.Rems(5f); s.InsetLeft = Length.Rems(5f); return e; }
    /// <summary>Sets InsetTop, InsetRight, InsetBottom, InsetLeft to 6rem (96px at a 16px rem).</summary>
    public static T Inset24<T>(this T e) where T : IStyled { var s = e.Style; s.InsetTop = Length.Rems(6f); s.InsetRight = Length.Rems(6f); s.InsetBottom = Length.Rems(6f); s.InsetLeft = Length.Rems(6f); return e; }
    /// <summary>Sets InsetTop, InsetRight, InsetBottom, InsetLeft to 8rem (128px at a 16px rem).</summary>
    public static T Inset32<T>(this T e) where T : IStyled { var s = e.Style; s.InsetTop = Length.Rems(8f); s.InsetRight = Length.Rems(8f); s.InsetBottom = Length.Rems(8f); s.InsetLeft = Length.Rems(8f); return e; }
    /// <summary>Sets InsetTop, InsetRight, InsetBottom, InsetLeft to 10rem (160px at a 16px rem).</summary>
    public static T Inset40<T>(this T e) where T : IStyled { var s = e.Style; s.InsetTop = Length.Rems(10f); s.InsetRight = Length.Rems(10f); s.InsetBottom = Length.Rems(10f); s.InsetLeft = Length.Rems(10f); return e; }
    /// <summary>Sets InsetTop, InsetRight, InsetBottom, InsetLeft to 12rem (192px at a 16px rem).</summary>
    public static T Inset48<T>(this T e) where T : IStyled { var s = e.Style; s.InsetTop = Length.Rems(12f); s.InsetRight = Length.Rems(12f); s.InsetBottom = Length.Rems(12f); s.InsetLeft = Length.Rems(12f); return e; }
    /// <summary>Sets InsetTop, InsetRight, InsetBottom, InsetLeft to 14rem (224px at a 16px rem).</summary>
    public static T Inset56<T>(this T e) where T : IStyled { var s = e.Style; s.InsetTop = Length.Rems(14f); s.InsetRight = Length.Rems(14f); s.InsetBottom = Length.Rems(14f); s.InsetLeft = Length.Rems(14f); return e; }
    /// <summary>Sets InsetTop, InsetRight, InsetBottom, InsetLeft to 16rem (256px at a 16px rem).</summary>
    public static T Inset64<T>(this T e) where T : IStyled { var s = e.Style; s.InsetTop = Length.Rems(16f); s.InsetRight = Length.Rems(16f); s.InsetBottom = Length.Rems(16f); s.InsetLeft = Length.Rems(16f); return e; }
    /// <summary>Sets InsetTop, InsetRight, InsetBottom, InsetLeft to 18rem (288px at a 16px rem).</summary>
    public static T Inset72<T>(this T e) where T : IStyled { var s = e.Style; s.InsetTop = Length.Rems(18f); s.InsetRight = Length.Rems(18f); s.InsetBottom = Length.Rems(18f); s.InsetLeft = Length.Rems(18f); return e; }
    /// <summary>Sets InsetTop, InsetRight, InsetBottom, InsetLeft to 20rem (320px at a 16px rem).</summary>
    public static T Inset80<T>(this T e) where T : IStyled { var s = e.Style; s.InsetTop = Length.Rems(20f); s.InsetRight = Length.Rems(20f); s.InsetBottom = Length.Rems(20f); s.InsetLeft = Length.Rems(20f); return e; }
    /// <summary>Sets InsetTop, InsetRight, InsetBottom, InsetLeft to 24rem (384px at a 16px rem).</summary>
    public static T Inset96<T>(this T e) where T : IStyled { var s = e.Style; s.InsetTop = Length.Rems(24f); s.InsetRight = Length.Rems(24f); s.InsetBottom = Length.Rems(24f); s.InsetLeft = Length.Rems(24f); return e; }
    /// <summary>Sets InsetTop, InsetRight, InsetBottom, InsetLeft to 1px.</summary>
    public static T InsetPx1<T>(this T e) where T : IStyled { var s = e.Style; s.InsetTop = Length.Px(1); s.InsetRight = Length.Px(1); s.InsetBottom = Length.Px(1); s.InsetLeft = Length.Px(1); return e; }
    /// <summary>Sets MarginTop, MarginRight, MarginBottom, MarginLeft to auto.</summary>
    public static T MAuto<T>(this T e) where T : IStyled { var s = e.Style; s.MarginTop = Length.Auto; s.MarginRight = Length.Auto; s.MarginBottom = Length.Auto; s.MarginLeft = Length.Auto; return e; }
    /// <summary>Sets MarginLeft, MarginRight to auto.</summary>
    public static T MxAuto<T>(this T e) where T : IStyled { var s = e.Style; s.MarginLeft = Length.Auto; s.MarginRight = Length.Auto; return e; }
    /// <summary>Sets MarginTop, MarginBottom to auto.</summary>
    public static T MyAuto<T>(this T e) where T : IStyled { var s = e.Style; s.MarginTop = Length.Auto; s.MarginBottom = Length.Auto; return e; }
    /// <summary>Sets MarginTop to auto.</summary>
    public static T MtAuto<T>(this T e) where T : IStyled { var s = e.Style; s.MarginTop = Length.Auto; return e; }
    /// <summary>Sets MarginRight to auto.</summary>
    public static T MrAuto<T>(this T e) where T : IStyled { var s = e.Style; s.MarginRight = Length.Auto; return e; }
    /// <summary>Sets MarginBottom to auto.</summary>
    public static T MbAuto<T>(this T e) where T : IStyled { var s = e.Style; s.MarginBottom = Length.Auto; return e; }
    /// <summary>Sets MarginLeft to auto.</summary>
    public static T MlAuto<T>(this T e) where T : IStyled { var s = e.Style; s.MarginLeft = Length.Auto; return e; }
    /// <summary>Sets Width to Length.Full.</summary>
    public static T WFull<T>(this T e) where T : IStyled { var s = e.Style; s.Width = Length.Full; return e; }
    /// <summary>Sets Width to 50%.</summary>
    public static T W1_2<T>(this T e) where T : IStyled { var s = e.Style; s.Width = Length.Fraction(0.500000f); return e; }
    /// <summary>Sets Width to 33.3333%.</summary>
    public static T W1_3<T>(this T e) where T : IStyled { var s = e.Style; s.Width = Length.Fraction(0.333333f); return e; }
    /// <summary>Sets Width to 66.6667%.</summary>
    public static T W2_3<T>(this T e) where T : IStyled { var s = e.Style; s.Width = Length.Fraction(0.666667f); return e; }
    /// <summary>Sets Width to 25%.</summary>
    public static T W1_4<T>(this T e) where T : IStyled { var s = e.Style; s.Width = Length.Fraction(0.250000f); return e; }
    /// <summary>Sets Width to 75%.</summary>
    public static T W3_4<T>(this T e) where T : IStyled { var s = e.Style; s.Width = Length.Fraction(0.750000f); return e; }
    /// <summary>Sets Height to Length.Full.</summary>
    public static T HFull<T>(this T e) where T : IStyled { var s = e.Style; s.Height = Length.Full; return e; }
    /// <summary>Sets Height to 50%.</summary>
    public static T H1_2<T>(this T e) where T : IStyled { var s = e.Style; s.Height = Length.Fraction(0.500000f); return e; }
    /// <summary>Sets Height to 33.3333%.</summary>
    public static T H1_3<T>(this T e) where T : IStyled { var s = e.Style; s.Height = Length.Fraction(0.333333f); return e; }
    /// <summary>Sets Height to 66.6667%.</summary>
    public static T H2_3<T>(this T e) where T : IStyled { var s = e.Style; s.Height = Length.Fraction(0.666667f); return e; }
    /// <summary>Sets Height to 25%.</summary>
    public static T H1_4<T>(this T e) where T : IStyled { var s = e.Style; s.Height = Length.Fraction(0.250000f); return e; }
    /// <summary>Sets Height to 75%.</summary>
    public static T H3_4<T>(this T e) where T : IStyled { var s = e.Style; s.Height = Length.Fraction(0.750000f); return e; }
    /// <summary>Sets Width, Height to Length.Full.</summary>
    public static T SizeFull<T>(this T e) where T : IStyled { var s = e.Style; s.Width = Length.Full; s.Height = Length.Full; return e; }
    /// <summary>Sets Width, Height to 50%.</summary>
    public static T Size1_2<T>(this T e) where T : IStyled { var s = e.Style; s.Width = Length.Fraction(0.500000f); s.Height = Length.Fraction(0.500000f); return e; }
    /// <summary>Sets Width, Height to 33.3333%.</summary>
    public static T Size1_3<T>(this T e) where T : IStyled { var s = e.Style; s.Width = Length.Fraction(0.333333f); s.Height = Length.Fraction(0.333333f); return e; }
    /// <summary>Sets Width, Height to 66.6667%.</summary>
    public static T Size2_3<T>(this T e) where T : IStyled { var s = e.Style; s.Width = Length.Fraction(0.666667f); s.Height = Length.Fraction(0.666667f); return e; }
    /// <summary>Sets Width, Height to 25%.</summary>
    public static T Size1_4<T>(this T e) where T : IStyled { var s = e.Style; s.Width = Length.Fraction(0.250000f); s.Height = Length.Fraction(0.250000f); return e; }
    /// <summary>Sets Width, Height to 75%.</summary>
    public static T Size3_4<T>(this T e) where T : IStyled { var s = e.Style; s.Width = Length.Fraction(0.750000f); s.Height = Length.Fraction(0.750000f); return e; }
    /// <summary>Sets MinWidth to Length.Full.</summary>
    public static T MinWFull<T>(this T e) where T : IStyled { var s = e.Style; s.MinWidth = Length.Full; return e; }
    /// <summary>Sets MinWidth to 50%.</summary>
    public static T MinW1_2<T>(this T e) where T : IStyled { var s = e.Style; s.MinWidth = Length.Fraction(0.500000f); return e; }
    /// <summary>Sets MinWidth to 33.3333%.</summary>
    public static T MinW1_3<T>(this T e) where T : IStyled { var s = e.Style; s.MinWidth = Length.Fraction(0.333333f); return e; }
    /// <summary>Sets MinWidth to 66.6667%.</summary>
    public static T MinW2_3<T>(this T e) where T : IStyled { var s = e.Style; s.MinWidth = Length.Fraction(0.666667f); return e; }
    /// <summary>Sets MinWidth to 25%.</summary>
    public static T MinW1_4<T>(this T e) where T : IStyled { var s = e.Style; s.MinWidth = Length.Fraction(0.250000f); return e; }
    /// <summary>Sets MinWidth to 75%.</summary>
    public static T MinW3_4<T>(this T e) where T : IStyled { var s = e.Style; s.MinWidth = Length.Fraction(0.750000f); return e; }
    /// <summary>Sets MinHeight to Length.Full.</summary>
    public static T MinHFull<T>(this T e) where T : IStyled { var s = e.Style; s.MinHeight = Length.Full; return e; }
    /// <summary>Sets MinHeight to 50%.</summary>
    public static T MinH1_2<T>(this T e) where T : IStyled { var s = e.Style; s.MinHeight = Length.Fraction(0.500000f); return e; }
    /// <summary>Sets MinHeight to 33.3333%.</summary>
    public static T MinH1_3<T>(this T e) where T : IStyled { var s = e.Style; s.MinHeight = Length.Fraction(0.333333f); return e; }
    /// <summary>Sets MinHeight to 66.6667%.</summary>
    public static T MinH2_3<T>(this T e) where T : IStyled { var s = e.Style; s.MinHeight = Length.Fraction(0.666667f); return e; }
    /// <summary>Sets MinHeight to 25%.</summary>
    public static T MinH1_4<T>(this T e) where T : IStyled { var s = e.Style; s.MinHeight = Length.Fraction(0.250000f); return e; }
    /// <summary>Sets MinHeight to 75%.</summary>
    public static T MinH3_4<T>(this T e) where T : IStyled { var s = e.Style; s.MinHeight = Length.Fraction(0.750000f); return e; }
    /// <summary>Sets MaxWidth to Length.Full.</summary>
    public static T MaxWFull<T>(this T e) where T : IStyled { var s = e.Style; s.MaxWidth = Length.Full; return e; }
    /// <summary>Sets MaxWidth to 50%.</summary>
    public static T MaxW1_2<T>(this T e) where T : IStyled { var s = e.Style; s.MaxWidth = Length.Fraction(0.500000f); return e; }
    /// <summary>Sets MaxWidth to 33.3333%.</summary>
    public static T MaxW1_3<T>(this T e) where T : IStyled { var s = e.Style; s.MaxWidth = Length.Fraction(0.333333f); return e; }
    /// <summary>Sets MaxWidth to 66.6667%.</summary>
    public static T MaxW2_3<T>(this T e) where T : IStyled { var s = e.Style; s.MaxWidth = Length.Fraction(0.666667f); return e; }
    /// <summary>Sets MaxWidth to 25%.</summary>
    public static T MaxW1_4<T>(this T e) where T : IStyled { var s = e.Style; s.MaxWidth = Length.Fraction(0.250000f); return e; }
    /// <summary>Sets MaxWidth to 75%.</summary>
    public static T MaxW3_4<T>(this T e) where T : IStyled { var s = e.Style; s.MaxWidth = Length.Fraction(0.750000f); return e; }
    /// <summary>Sets MaxHeight to Length.Full.</summary>
    public static T MaxHFull<T>(this T e) where T : IStyled { var s = e.Style; s.MaxHeight = Length.Full; return e; }
    /// <summary>Sets MaxHeight to 50%.</summary>
    public static T MaxH1_2<T>(this T e) where T : IStyled { var s = e.Style; s.MaxHeight = Length.Fraction(0.500000f); return e; }
    /// <summary>Sets MaxHeight to 33.3333%.</summary>
    public static T MaxH1_3<T>(this T e) where T : IStyled { var s = e.Style; s.MaxHeight = Length.Fraction(0.333333f); return e; }
    /// <summary>Sets MaxHeight to 66.6667%.</summary>
    public static T MaxH2_3<T>(this T e) where T : IStyled { var s = e.Style; s.MaxHeight = Length.Fraction(0.666667f); return e; }
    /// <summary>Sets MaxHeight to 25%.</summary>
    public static T MaxH1_4<T>(this T e) where T : IStyled { var s = e.Style; s.MaxHeight = Length.Fraction(0.250000f); return e; }
    /// <summary>Sets MaxHeight to 75%.</summary>
    public static T MaxH3_4<T>(this T e) where T : IStyled { var s = e.Style; s.MaxHeight = Length.Fraction(0.750000f); return e; }
    /// <summary>Sets Width to auto.</summary>
    public static T WAuto<T>(this T e) where T : IStyled { var s = e.Style; s.Width = Length.Auto; return e; }
    /// <summary>Sets Height to auto.</summary>
    public static T HAuto<T>(this T e) where T : IStyled { var s = e.Style; s.Height = Length.Auto; return e; }
    /// <summary>Sets Width, Height to auto.</summary>
    public static T SizeAuto<T>(this T e) where T : IStyled { var s = e.Style; s.Width = Length.Auto; s.Height = Length.Auto; return e; }
    /// <summary>display: flex.</summary>
    public static T Flex<T>(this T e) where T : IStyled { var s = e.Style; s.Display = Display.Flex; return e; }
    /// <summary>Sets Display to Display.Block.</summary>
    public static T Block<T>(this T e) where T : IStyled { var s = e.Style; s.Display = Display.Block; return e; }
    /// <summary>display: none (not laid out, not painted).</summary>
    public static T Hidden<T>(this T e) where T : IStyled { var s = e.Style; s.Display = Display.None; return e; }
    /// <summary>Sets Visibility to Visibility.Visible.</summary>
    public static T Visible<T>(this T e) where T : IStyled { var s = e.Style; s.Visibility = Visibility.Visible; return e; }
    /// <summary>Laid out but not painted.</summary>
    public static T Invisible<T>(this T e) where T : IStyled { var s = e.Style; s.Visibility = Visibility.Hidden; return e; }
    /// <summary>Sets Display to Display.Flex; FlexDirection to FlexDirection.Column.</summary>
    public static T FlexCol<T>(this T e) where T : IStyled { var s = e.Style; s.Display = Display.Flex; s.FlexDirection = FlexDirection.Column; return e; }
    /// <summary>Sets Display to Display.Flex; FlexDirection to FlexDirection.Row.</summary>
    public static T FlexRow<T>(this T e) where T : IStyled { var s = e.Style; s.Display = Display.Flex; s.FlexDirection = FlexDirection.Row; return e; }
    /// <summary>Sets Display to Display.Flex; FlexDirection to FlexDirection.ColumnReverse.</summary>
    public static T FlexColReverse<T>(this T e) where T : IStyled { var s = e.Style; s.Display = Display.Flex; s.FlexDirection = FlexDirection.ColumnReverse; return e; }
    /// <summary>Sets Display to Display.Flex; FlexDirection to FlexDirection.RowReverse.</summary>
    public static T FlexRowReverse<T>(this T e) where T : IStyled { var s = e.Style; s.Display = Display.Flex; s.FlexDirection = FlexDirection.RowReverse; return e; }
    /// <summary>Sets FlexWrap to FlexWrap.Wrap.</summary>
    public static T FlexWrap<T>(this T e) where T : IStyled { var s = e.Style; s.FlexWrap = Gpx.FlexWrap.Wrap; return e; }
    /// <summary>Sets FlexWrap to FlexWrap.WrapReverse.</summary>
    public static T FlexWrapReverse<T>(this T e) where T : IStyled { var s = e.Style; s.FlexWrap = Gpx.FlexWrap.WrapReverse; return e; }
    /// <summary>Sets FlexWrap to FlexWrap.NoWrap.</summary>
    public static T FlexNowrap<T>(this T e) where T : IStyled { var s = e.Style; s.FlexWrap = Gpx.FlexWrap.NoWrap; return e; }
    /// <summary>flex: 1 1 0%.</summary>
    public static T Flex1<T>(this T e) where T : IStyled { var s = e.Style; s.FlexGrow = 1; s.FlexShrink = 1; s.FlexBasis = Length.Fraction(0); return e; }
    /// <summary>Sets FlexGrow to 1; FlexShrink to 1; FlexBasis to auto.</summary>
    public static T FlexAuto<T>(this T e) where T : IStyled { var s = e.Style; s.FlexGrow = 1; s.FlexShrink = 1; s.FlexBasis = Length.Auto; return e; }
    /// <summary>Sets FlexGrow to 0; FlexShrink to 1; FlexBasis to auto.</summary>
    public static T FlexInitial<T>(this T e) where T : IStyled { var s = e.Style; s.FlexGrow = 0; s.FlexShrink = 1; s.FlexBasis = Length.Auto; return e; }
    /// <summary>Sets FlexGrow to 0; FlexShrink to 0; FlexBasis to auto.</summary>
    public static T FlexNone<T>(this T e) where T : IStyled { var s = e.Style; s.FlexGrow = 0; s.FlexShrink = 0; s.FlexBasis = Length.Auto; return e; }
    /// <summary>Sets FlexGrow from 1.</summary>
    public static T FlexGrow<T>(this T e, float v = 1) where T : IStyled { var s = e.Style; s.FlexGrow = v; return e; }
    /// <summary>Sets FlexGrow to 0.</summary>
    public static T FlexGrow0<T>(this T e) where T : IStyled { var s = e.Style; s.FlexGrow = 0; return e; }
    /// <summary>Sets FlexShrink from 1.</summary>
    public static T FlexShrink<T>(this T e, float v = 1) where T : IStyled { var s = e.Style; s.FlexShrink = v; return e; }
    /// <summary>Sets FlexShrink to 0.</summary>
    public static T FlexShrink0<T>(this T e) where T : IStyled { var s = e.Style; s.FlexShrink = 0; return e; }
    /// <summary>Sets FlexBasis from v.</summary>
    public static T FlexBasis<T>(this T e, Length v) where T : IStyled { var s = e.Style; s.FlexBasis = v; return e; }
    /// <summary>Aligns items to the start of each flex line's cross axis (GPUI items_start = align-items: flex-start).</summary>
    public static T ItemsStart<T>(this T e) where T : IStyled { var s = e.Style; s.AlignItems = Gpx.AlignItems.FlexStart; return e; }
    /// <summary>Sets AlignSelf to AlignItems.Start.</summary>
    public static T SelfStart<T>(this T e) where T : IStyled { var s = e.Style; s.AlignSelf = Gpx.AlignItems.Start; return e; }
    /// <summary>Aligns items to the end of each flex line's cross axis (GPUI items_end = align-items: flex-end).</summary>
    public static T ItemsEnd<T>(this T e) where T : IStyled { var s = e.Style; s.AlignItems = Gpx.AlignItems.FlexEnd; return e; }
    /// <summary>align-self: flex-start (GPUI self_flex_start).</summary>
    public static T SelfFlexStart<T>(this T e) where T : IStyled { var s = e.Style; s.AlignSelf = Gpx.AlignItems.FlexStart; return e; }
    /// <summary>align-self: flex-end (GPUI self_flex_end).</summary>
    public static T SelfFlexEnd<T>(this T e) where T : IStyled { var s = e.Style; s.AlignSelf = Gpx.AlignItems.FlexEnd; return e; }
    /// <summary>Sets AlignSelf to AlignItems.End.</summary>
    public static T SelfEnd<T>(this T e) where T : IStyled { var s = e.Style; s.AlignSelf = Gpx.AlignItems.End; return e; }
    /// <summary>Sets AlignItems to AlignItems.Center.</summary>
    public static T ItemsCenter<T>(this T e) where T : IStyled { var s = e.Style; s.AlignItems = Gpx.AlignItems.Center; return e; }
    /// <summary>Sets AlignSelf to AlignItems.Center.</summary>
    public static T SelfCenter<T>(this T e) where T : IStyled { var s = e.Style; s.AlignSelf = Gpx.AlignItems.Center; return e; }
    /// <summary>Sets AlignItems to AlignItems.Baseline.</summary>
    public static T ItemsBaseline<T>(this T e) where T : IStyled { var s = e.Style; s.AlignItems = Gpx.AlignItems.Baseline; return e; }
    /// <summary>Sets AlignSelf to AlignItems.Baseline.</summary>
    public static T SelfBaseline<T>(this T e) where T : IStyled { var s = e.Style; s.AlignSelf = Gpx.AlignItems.Baseline; return e; }
    /// <summary>Sets AlignItems to AlignItems.Stretch.</summary>
    public static T ItemsStretch<T>(this T e) where T : IStyled { var s = e.Style; s.AlignItems = Gpx.AlignItems.Stretch; return e; }
    /// <summary>Sets AlignSelf to AlignItems.Stretch.</summary>
    public static T SelfStretch<T>(this T e) where T : IStyled { var s = e.Style; s.AlignSelf = Gpx.AlignItems.Stretch; return e; }
    /// <summary>Sets JustifyContent to JustifyContent.Start.</summary>
    public static T JustifyStart<T>(this T e) where T : IStyled { var s = e.Style; s.JustifyContent = Gpx.JustifyContent.Start; return e; }
    /// <summary>Packs flex lines at the cross-axis start (GPUI content_start = align-content: flex-start).</summary>
    public static T ContentStart<T>(this T e) where T : IStyled { var s = e.Style; s.AlignContent = Gpx.JustifyContent.FlexStart; return e; }
    /// <summary>Sets JustifyContent to JustifyContent.End.</summary>
    public static T JustifyEnd<T>(this T e) where T : IStyled { var s = e.Style; s.JustifyContent = Gpx.JustifyContent.End; return e; }
    /// <summary>Packs flex lines at the cross-axis end (GPUI content_end = align-content: flex-end).</summary>
    public static T ContentEnd<T>(this T e) where T : IStyled { var s = e.Style; s.AlignContent = Gpx.JustifyContent.FlexEnd; return e; }
    /// <summary>Sets JustifyContent to JustifyContent.Center.</summary>
    public static T JustifyCenter<T>(this T e) where T : IStyled { var s = e.Style; s.JustifyContent = Gpx.JustifyContent.Center; return e; }
    /// <summary>Sets AlignContent to JustifyContent.Center.</summary>
    public static T ContentCenter<T>(this T e) where T : IStyled { var s = e.Style; s.AlignContent = Gpx.JustifyContent.Center; return e; }
    /// <summary>Sets JustifyContent to JustifyContent.SpaceBetween.</summary>
    public static T JustifyBetween<T>(this T e) where T : IStyled { var s = e.Style; s.JustifyContent = Gpx.JustifyContent.SpaceBetween; return e; }
    /// <summary>Sets AlignContent to JustifyContent.SpaceBetween.</summary>
    public static T ContentBetween<T>(this T e) where T : IStyled { var s = e.Style; s.AlignContent = Gpx.JustifyContent.SpaceBetween; return e; }
    /// <summary>Sets JustifyContent to JustifyContent.SpaceAround.</summary>
    public static T JustifyAround<T>(this T e) where T : IStyled { var s = e.Style; s.JustifyContent = Gpx.JustifyContent.SpaceAround; return e; }
    /// <summary>Sets AlignContent to JustifyContent.SpaceAround.</summary>
    public static T ContentAround<T>(this T e) where T : IStyled { var s = e.Style; s.AlignContent = Gpx.JustifyContent.SpaceAround; return e; }
    /// <summary>Sets JustifyContent to JustifyContent.SpaceEvenly.</summary>
    public static T JustifyEvenly<T>(this T e) where T : IStyled { var s = e.Style; s.JustifyContent = Gpx.JustifyContent.SpaceEvenly; return e; }
    /// <summary>Sets AlignContent to JustifyContent.SpaceEvenly.</summary>
    public static T ContentEvenly<T>(this T e) where T : IStyled { var s = e.Style; s.AlignContent = Gpx.JustifyContent.SpaceEvenly; return e; }
    /// <summary>Sets JustifyContent to JustifyContent.Stretch.</summary>
    public static T JustifyStretch<T>(this T e) where T : IStyled { var s = e.Style; s.JustifyContent = Gpx.JustifyContent.Stretch; return e; }
    /// <summary>Sets AlignContent to JustifyContent.Stretch.</summary>
    public static T ContentStretch<T>(this T e) where T : IStyled { var s = e.Style; s.AlignContent = Gpx.JustifyContent.Stretch; return e; }
    /// <summary>Sets AspectRatio from ratio.</summary>
    public static T AspectRatio<T>(this T e, float ratio) where T : IStyled { var s = e.Style; s.AspectRatio = ratio; return e; }
    /// <summary>Sets AspectRatio to 1.</summary>
    public static T AspectSquare<T>(this T e) where T : IStyled { var s = e.Style; s.AspectRatio = 1; return e; }
    /// <summary>Sets Position to Position.Relative.</summary>
    public static T Relative<T>(this T e) where T : IStyled { var s = e.Style; s.Position = Gpx.Position.Relative; return e; }
    /// <summary>Sets Position to Position.Absolute.</summary>
    public static T Absolute<T>(this T e) where T : IStyled { var s = e.Style; s.Position = Gpx.Position.Absolute; return e; }
    /// <summary>Reserves width for scrollbars on scrolling axes (GPUI: scrollbar_width): a vertical scroll container's
    /// content box loses width at the right edge, a horizontal one loses height at the bottom.</summary>
    public static T ScrollbarWidth<T>(this T e, Length width) where T : IStyled { var s = e.Style; s.ScrollbarWidth = width; return e; }
    /// <summary>Sets OverflowX, OverflowY to Overflow.Hidden.</summary>
    public static T OverflowHidden<T>(this T e) where T : IStyled { var s = e.Style; s.OverflowX = Overflow.Hidden; s.OverflowY = Overflow.Hidden; return e; }
    /// <summary>Sets OverflowX, OverflowY to Overflow.Scroll.</summary>
    public static T OverflowScroll<T>(this T e) where T : IStyled { var s = e.Style; s.OverflowX = Overflow.Scroll; s.OverflowY = Overflow.Scroll; return e; }
    /// <summary>Sets OverflowX, OverflowY to Overflow.Visible.</summary>
    public static T OverflowVisible<T>(this T e) where T : IStyled { var s = e.Style; s.OverflowX = Overflow.Visible; s.OverflowY = Overflow.Visible; return e; }
    /// <summary>Sets OverflowX, OverflowY to Overflow.Clip.</summary>
    public static T OverflowClip<T>(this T e) where T : IStyled { var s = e.Style; s.OverflowX = Overflow.Clip; s.OverflowY = Overflow.Clip; return e; }
    /// <summary>Sets OverflowX to Overflow.Hidden.</summary>
    public static T OverflowXHidden<T>(this T e) where T : IStyled { var s = e.Style; s.OverflowX = Overflow.Hidden; return e; }
    /// <summary>Sets OverflowX to Overflow.Scroll.</summary>
    public static T OverflowXScroll<T>(this T e) where T : IStyled { var s = e.Style; s.OverflowX = Overflow.Scroll; return e; }
    /// <summary>Sets OverflowX to Overflow.Visible.</summary>
    public static T OverflowXVisible<T>(this T e) where T : IStyled { var s = e.Style; s.OverflowX = Overflow.Visible; return e; }
    /// <summary>Sets OverflowX to Overflow.Clip.</summary>
    public static T OverflowXClip<T>(this T e) where T : IStyled { var s = e.Style; s.OverflowX = Overflow.Clip; return e; }
    /// <summary>Sets OverflowY to Overflow.Hidden.</summary>
    public static T OverflowYHidden<T>(this T e) where T : IStyled { var s = e.Style; s.OverflowY = Overflow.Hidden; return e; }
    /// <summary>Sets OverflowY to Overflow.Scroll.</summary>
    public static T OverflowYScroll<T>(this T e) where T : IStyled { var s = e.Style; s.OverflowY = Overflow.Scroll; return e; }
    /// <summary>Sets OverflowY to Overflow.Visible.</summary>
    public static T OverflowYVisible<T>(this T e) where T : IStyled { var s = e.Style; s.OverflowY = Overflow.Visible; return e; }
    /// <summary>Sets OverflowY to Overflow.Clip.</summary>
    public static T OverflowYClip<T>(this T e) where T : IStyled { var s = e.Style; s.OverflowY = Overflow.Clip; return e; }
    /// <summary>Solid background color.</summary>
    public static T Bg<T>(this T e, Rgba c) where T : IStyled { var s = e.Style; s.Background = Gpx.Background.Solid(c); return e; }
    /// <summary>Sets Background from c.</summary>
    public static T Bg<T>(this T e, Hsla c) where T : IStyled { var s = e.Style; s.Background = Gpx.Background.Solid(c.ToRgba()); return e; }
    /// <summary>Sets Background from b.</summary>
    public static T Bg<T>(this T e, Background b) where T : IStyled { var s = e.Style; s.Background = b; return e; }
    /// <summary>Sets BorderColor from c.</summary>
    public static T BorderColor<T>(this T e, Rgba c) where T : IStyled { var s = e.Style; s.BorderColor = c; return e; }
    /// <summary>Sets BorderColor from c.</summary>
    public static T BorderColor<T>(this T e, Hsla c) where T : IStyled { var s = e.Style; s.BorderColor = c.ToRgba(); return e; }
    /// <summary>Debug builds: red outline around this element (GPUI: debug). No effect in Release builds.</summary>
    public static T Debug<T>(this T e) where T : IStyled { e.Style.Debug = true; return e; }
    /// <summary>Debug builds: red outline around this element and every element below it (GPUI: debug_below). No effect in Release builds.</summary>
    public static T DebugBelow<T>(this T e) where T : IStyled { e.Style.DebugBelow = true; return e; }
    /// <summary>Sets BorderStyle to BorderStyle.Dashed.</summary>
    public static T BorderDashed<T>(this T e) where T : IStyled { var s = e.Style; s.BorderStyle = Gpx.BorderStyle.Dashed; return e; }
    /// <summary>Sets BorderTop, BorderRight, BorderBottom, BorderLeft from v.</summary>
    public static T Border<T>(this T e, Length v) where T : IStyled { var s = e.Style; s.BorderTop = v; s.BorderRight = v; s.BorderBottom = v; s.BorderLeft = v; return e; }
    /// <summary>Sets BorderTop, BorderRight, BorderBottom, BorderLeft to 0px.</summary>
    public static T Border0<T>(this T e) where T : IStyled { var s = e.Style; s.BorderTop = Length.Px(0); s.BorderRight = Length.Px(0); s.BorderBottom = Length.Px(0); s.BorderLeft = Length.Px(0); return e; }
    /// <summary>Sets BorderTop, BorderRight, BorderBottom, BorderLeft to 1px.</summary>
    public static T Border1<T>(this T e) where T : IStyled { var s = e.Style; s.BorderTop = Length.Px(1); s.BorderRight = Length.Px(1); s.BorderBottom = Length.Px(1); s.BorderLeft = Length.Px(1); return e; }
    /// <summary>Sets BorderTop, BorderRight, BorderBottom, BorderLeft to 2px.</summary>
    public static T Border2<T>(this T e) where T : IStyled { var s = e.Style; s.BorderTop = Length.Px(2); s.BorderRight = Length.Px(2); s.BorderBottom = Length.Px(2); s.BorderLeft = Length.Px(2); return e; }
    /// <summary>Sets BorderTop, BorderRight, BorderBottom, BorderLeft to 4px.</summary>
    public static T Border4<T>(this T e) where T : IStyled { var s = e.Style; s.BorderTop = Length.Px(4); s.BorderRight = Length.Px(4); s.BorderBottom = Length.Px(4); s.BorderLeft = Length.Px(4); return e; }
    /// <summary>Sets BorderTop, BorderRight, BorderBottom, BorderLeft to 8px.</summary>
    public static T Border8<T>(this T e) where T : IStyled { var s = e.Style; s.BorderTop = Length.Px(8); s.BorderRight = Length.Px(8); s.BorderBottom = Length.Px(8); s.BorderLeft = Length.Px(8); return e; }
    /// <summary>Sets BorderTop from v.</summary>
    public static T BorderT<T>(this T e, Length v) where T : IStyled { var s = e.Style; s.BorderTop = v; return e; }
    /// <summary>Sets BorderTop to 0px.</summary>
    public static T BorderT0<T>(this T e) where T : IStyled { var s = e.Style; s.BorderTop = Length.Px(0); return e; }
    /// <summary>Sets BorderTop to 1px.</summary>
    public static T BorderT1<T>(this T e) where T : IStyled { var s = e.Style; s.BorderTop = Length.Px(1); return e; }
    /// <summary>Sets BorderTop to 2px.</summary>
    public static T BorderT2<T>(this T e) where T : IStyled { var s = e.Style; s.BorderTop = Length.Px(2); return e; }
    /// <summary>Sets BorderTop to 4px.</summary>
    public static T BorderT4<T>(this T e) where T : IStyled { var s = e.Style; s.BorderTop = Length.Px(4); return e; }
    /// <summary>Sets BorderTop to 8px.</summary>
    public static T BorderT8<T>(this T e) where T : IStyled { var s = e.Style; s.BorderTop = Length.Px(8); return e; }
    /// <summary>Sets BorderRight from v.</summary>
    public static T BorderR<T>(this T e, Length v) where T : IStyled { var s = e.Style; s.BorderRight = v; return e; }
    /// <summary>Sets BorderRight to 0px.</summary>
    public static T BorderR0<T>(this T e) where T : IStyled { var s = e.Style; s.BorderRight = Length.Px(0); return e; }
    /// <summary>Sets BorderRight to 1px.</summary>
    public static T BorderR1<T>(this T e) where T : IStyled { var s = e.Style; s.BorderRight = Length.Px(1); return e; }
    /// <summary>Sets BorderRight to 2px.</summary>
    public static T BorderR2<T>(this T e) where T : IStyled { var s = e.Style; s.BorderRight = Length.Px(2); return e; }
    /// <summary>Sets BorderRight to 4px.</summary>
    public static T BorderR4<T>(this T e) where T : IStyled { var s = e.Style; s.BorderRight = Length.Px(4); return e; }
    /// <summary>Sets BorderRight to 8px.</summary>
    public static T BorderR8<T>(this T e) where T : IStyled { var s = e.Style; s.BorderRight = Length.Px(8); return e; }
    /// <summary>Sets BorderBottom from v.</summary>
    public static T BorderB<T>(this T e, Length v) where T : IStyled { var s = e.Style; s.BorderBottom = v; return e; }
    /// <summary>Sets BorderBottom to 0px.</summary>
    public static T BorderB0<T>(this T e) where T : IStyled { var s = e.Style; s.BorderBottom = Length.Px(0); return e; }
    /// <summary>Sets BorderBottom to 1px.</summary>
    public static T BorderB1<T>(this T e) where T : IStyled { var s = e.Style; s.BorderBottom = Length.Px(1); return e; }
    /// <summary>Sets BorderBottom to 2px.</summary>
    public static T BorderB2<T>(this T e) where T : IStyled { var s = e.Style; s.BorderBottom = Length.Px(2); return e; }
    /// <summary>Sets BorderBottom to 4px.</summary>
    public static T BorderB4<T>(this T e) where T : IStyled { var s = e.Style; s.BorderBottom = Length.Px(4); return e; }
    /// <summary>Sets BorderBottom to 8px.</summary>
    public static T BorderB8<T>(this T e) where T : IStyled { var s = e.Style; s.BorderBottom = Length.Px(8); return e; }
    /// <summary>Sets BorderLeft from v.</summary>
    public static T BorderL<T>(this T e, Length v) where T : IStyled { var s = e.Style; s.BorderLeft = v; return e; }
    /// <summary>Sets BorderLeft to 0px.</summary>
    public static T BorderL0<T>(this T e) where T : IStyled { var s = e.Style; s.BorderLeft = Length.Px(0); return e; }
    /// <summary>Sets BorderLeft to 1px.</summary>
    public static T BorderL1<T>(this T e) where T : IStyled { var s = e.Style; s.BorderLeft = Length.Px(1); return e; }
    /// <summary>Sets BorderLeft to 2px.</summary>
    public static T BorderL2<T>(this T e) where T : IStyled { var s = e.Style; s.BorderLeft = Length.Px(2); return e; }
    /// <summary>Sets BorderLeft to 4px.</summary>
    public static T BorderL4<T>(this T e) where T : IStyled { var s = e.Style; s.BorderLeft = Length.Px(4); return e; }
    /// <summary>Sets BorderLeft to 8px.</summary>
    public static T BorderL8<T>(this T e) where T : IStyled { var s = e.Style; s.BorderLeft = Length.Px(8); return e; }
    /// <summary>Sets BorderLeft, BorderRight from v.</summary>
    public static T BorderX<T>(this T e, Length v) where T : IStyled { var s = e.Style; s.BorderLeft = v; s.BorderRight = v; return e; }
    /// <summary>Sets BorderLeft, BorderRight to 0px.</summary>
    public static T BorderX0<T>(this T e) where T : IStyled { var s = e.Style; s.BorderLeft = Length.Px(0); s.BorderRight = Length.Px(0); return e; }
    /// <summary>Sets BorderLeft, BorderRight to 1px.</summary>
    public static T BorderX1<T>(this T e) where T : IStyled { var s = e.Style; s.BorderLeft = Length.Px(1); s.BorderRight = Length.Px(1); return e; }
    /// <summary>Sets BorderLeft, BorderRight to 2px.</summary>
    public static T BorderX2<T>(this T e) where T : IStyled { var s = e.Style; s.BorderLeft = Length.Px(2); s.BorderRight = Length.Px(2); return e; }
    /// <summary>Sets BorderLeft, BorderRight to 4px.</summary>
    public static T BorderX4<T>(this T e) where T : IStyled { var s = e.Style; s.BorderLeft = Length.Px(4); s.BorderRight = Length.Px(4); return e; }
    /// <summary>Sets BorderLeft, BorderRight to 8px.</summary>
    public static T BorderX8<T>(this T e) where T : IStyled { var s = e.Style; s.BorderLeft = Length.Px(8); s.BorderRight = Length.Px(8); return e; }
    /// <summary>Sets BorderTop, BorderBottom from v.</summary>
    public static T BorderY<T>(this T e, Length v) where T : IStyled { var s = e.Style; s.BorderTop = v; s.BorderBottom = v; return e; }
    /// <summary>Sets BorderTop, BorderBottom to 0px.</summary>
    public static T BorderY0<T>(this T e) where T : IStyled { var s = e.Style; s.BorderTop = Length.Px(0); s.BorderBottom = Length.Px(0); return e; }
    /// <summary>Sets BorderTop, BorderBottom to 1px.</summary>
    public static T BorderY1<T>(this T e) where T : IStyled { var s = e.Style; s.BorderTop = Length.Px(1); s.BorderBottom = Length.Px(1); return e; }
    /// <summary>Sets BorderTop, BorderBottom to 2px.</summary>
    public static T BorderY2<T>(this T e) where T : IStyled { var s = e.Style; s.BorderTop = Length.Px(2); s.BorderBottom = Length.Px(2); return e; }
    /// <summary>Sets BorderTop, BorderBottom to 4px.</summary>
    public static T BorderY4<T>(this T e) where T : IStyled { var s = e.Style; s.BorderTop = Length.Px(4); s.BorderBottom = Length.Px(4); return e; }
    /// <summary>Sets BorderTop, BorderBottom to 8px.</summary>
    public static T BorderY8<T>(this T e) where T : IStyled { var s = e.Style; s.BorderTop = Length.Px(8); s.BorderBottom = Length.Px(8); return e; }
    /// <summary>Sets RadiusTopLeft, RadiusTopRight, RadiusBottomRight, RadiusBottomLeft from v.</summary>
    public static T Rounded<T>(this T e, Length v) where T : IStyled { var s = e.Style; s.RadiusTopLeft = v; s.RadiusTopRight = v; s.RadiusBottomRight = v; s.RadiusBottomLeft = v; return e; }
    /// <summary>Sets RadiusTopLeft, RadiusTopRight, RadiusBottomRight, RadiusBottomLeft to Length.Zero.</summary>
    public static T RoundedNone<T>(this T e) where T : IStyled { var s = e.Style; s.RadiusTopLeft = Length.Zero; s.RadiusTopRight = Length.Zero; s.RadiusBottomRight = Length.Zero; s.RadiusBottomLeft = Length.Zero; return e; }
    /// <summary>Sets RadiusTopLeft, RadiusTopRight, RadiusBottomRight, RadiusBottomLeft to 0.125rem (2px at a 16px rem).</summary>
    public static T RoundedXs<T>(this T e) where T : IStyled { var s = e.Style; s.RadiusTopLeft = Length.Rems(0.125f); s.RadiusTopRight = Length.Rems(0.125f); s.RadiusBottomRight = Length.Rems(0.125f); s.RadiusBottomLeft = Length.Rems(0.125f); return e; }
    /// <summary>Sets RadiusTopLeft, RadiusTopRight, RadiusBottomRight, RadiusBottomLeft to 0.25rem (4px at a 16px rem).</summary>
    public static T RoundedSm<T>(this T e) where T : IStyled { var s = e.Style; s.RadiusTopLeft = Length.Rems(0.25f); s.RadiusTopRight = Length.Rems(0.25f); s.RadiusBottomRight = Length.Rems(0.25f); s.RadiusBottomLeft = Length.Rems(0.25f); return e; }
    /// <summary>Sets RadiusTopLeft, RadiusTopRight, RadiusBottomRight, RadiusBottomLeft to 0.25rem (4px at a 16px rem).</summary>
    public static T Rounded<T>(this T e) where T : IStyled { var s = e.Style; s.RadiusTopLeft = Length.Rems(0.25f); s.RadiusTopRight = Length.Rems(0.25f); s.RadiusBottomRight = Length.Rems(0.25f); s.RadiusBottomLeft = Length.Rems(0.25f); return e; }
    /// <summary>Sets RadiusTopLeft, RadiusTopRight, RadiusBottomRight, RadiusBottomLeft to 0.375rem (6px at a 16px rem).</summary>
    public static T RoundedMd<T>(this T e) where T : IStyled { var s = e.Style; s.RadiusTopLeft = Length.Rems(0.375f); s.RadiusTopRight = Length.Rems(0.375f); s.RadiusBottomRight = Length.Rems(0.375f); s.RadiusBottomLeft = Length.Rems(0.375f); return e; }
    /// <summary>Sets RadiusTopLeft, RadiusTopRight, RadiusBottomRight, RadiusBottomLeft to 0.5rem (8px at a 16px rem).</summary>
    public static T RoundedLg<T>(this T e) where T : IStyled { var s = e.Style; s.RadiusTopLeft = Length.Rems(0.5f); s.RadiusTopRight = Length.Rems(0.5f); s.RadiusBottomRight = Length.Rems(0.5f); s.RadiusBottomLeft = Length.Rems(0.5f); return e; }
    /// <summary>Sets RadiusTopLeft, RadiusTopRight, RadiusBottomRight, RadiusBottomLeft to 0.75rem (12px at a 16px rem).</summary>
    public static T RoundedXl<T>(this T e) where T : IStyled { var s = e.Style; s.RadiusTopLeft = Length.Rems(0.75f); s.RadiusTopRight = Length.Rems(0.75f); s.RadiusBottomRight = Length.Rems(0.75f); s.RadiusBottomLeft = Length.Rems(0.75f); return e; }
    /// <summary>Sets RadiusTopLeft, RadiusTopRight, RadiusBottomRight, RadiusBottomLeft to 1rem (16px at a 16px rem).</summary>
    public static T Rounded2xl<T>(this T e) where T : IStyled { var s = e.Style; s.RadiusTopLeft = Length.Rems(1f); s.RadiusTopRight = Length.Rems(1f); s.RadiusBottomRight = Length.Rems(1f); s.RadiusBottomLeft = Length.Rems(1f); return e; }
    /// <summary>Sets RadiusTopLeft, RadiusTopRight, RadiusBottomRight, RadiusBottomLeft to 1.5rem (24px at a 16px rem).</summary>
    public static T Rounded3xl<T>(this T e) where T : IStyled { var s = e.Style; s.RadiusTopLeft = Length.Rems(1.5f); s.RadiusTopRight = Length.Rems(1.5f); s.RadiusBottomRight = Length.Rems(1.5f); s.RadiusBottomLeft = Length.Rems(1.5f); return e; }
    /// <summary>Sets RadiusTopLeft, RadiusTopRight, RadiusBottomRight, RadiusBottomLeft to 9999px.</summary>
    public static T RoundedFull<T>(this T e) where T : IStyled { var s = e.Style; s.RadiusTopLeft = Length.Px(9999); s.RadiusTopRight = Length.Px(9999); s.RadiusBottomRight = Length.Px(9999); s.RadiusBottomLeft = Length.Px(9999); return e; }
    /// <summary>Sets RadiusTopLeft, RadiusTopRight from v.</summary>
    public static T RoundedT<T>(this T e, Length v) where T : IStyled { var s = e.Style; s.RadiusTopLeft = v; s.RadiusTopRight = v; return e; }
    /// <summary>Sets RadiusTopLeft, RadiusTopRight to Length.Zero.</summary>
    public static T RoundedTNone<T>(this T e) where T : IStyled { var s = e.Style; s.RadiusTopLeft = Length.Zero; s.RadiusTopRight = Length.Zero; return e; }
    /// <summary>Sets RadiusTopLeft, RadiusTopRight to 0.125rem (2px at a 16px rem).</summary>
    public static T RoundedTXs<T>(this T e) where T : IStyled { var s = e.Style; s.RadiusTopLeft = Length.Rems(0.125f); s.RadiusTopRight = Length.Rems(0.125f); return e; }
    /// <summary>Sets RadiusTopLeft, RadiusTopRight to 0.25rem (4px at a 16px rem).</summary>
    public static T RoundedTSm<T>(this T e) where T : IStyled { var s = e.Style; s.RadiusTopLeft = Length.Rems(0.25f); s.RadiusTopRight = Length.Rems(0.25f); return e; }
    /// <summary>Sets RadiusTopLeft, RadiusTopRight to 0.25rem (4px at a 16px rem).</summary>
    public static T RoundedT<T>(this T e) where T : IStyled { var s = e.Style; s.RadiusTopLeft = Length.Rems(0.25f); s.RadiusTopRight = Length.Rems(0.25f); return e; }
    /// <summary>Sets RadiusTopLeft, RadiusTopRight to 0.375rem (6px at a 16px rem).</summary>
    public static T RoundedTMd<T>(this T e) where T : IStyled { var s = e.Style; s.RadiusTopLeft = Length.Rems(0.375f); s.RadiusTopRight = Length.Rems(0.375f); return e; }
    /// <summary>Sets RadiusTopLeft, RadiusTopRight to 0.5rem (8px at a 16px rem).</summary>
    public static T RoundedTLg<T>(this T e) where T : IStyled { var s = e.Style; s.RadiusTopLeft = Length.Rems(0.5f); s.RadiusTopRight = Length.Rems(0.5f); return e; }
    /// <summary>Sets RadiusTopLeft, RadiusTopRight to 0.75rem (12px at a 16px rem).</summary>
    public static T RoundedTXl<T>(this T e) where T : IStyled { var s = e.Style; s.RadiusTopLeft = Length.Rems(0.75f); s.RadiusTopRight = Length.Rems(0.75f); return e; }
    /// <summary>Sets RadiusTopLeft, RadiusTopRight to 1rem (16px at a 16px rem).</summary>
    public static T RoundedT2xl<T>(this T e) where T : IStyled { var s = e.Style; s.RadiusTopLeft = Length.Rems(1f); s.RadiusTopRight = Length.Rems(1f); return e; }
    /// <summary>Sets RadiusTopLeft, RadiusTopRight to 1.5rem (24px at a 16px rem).</summary>
    public static T RoundedT3xl<T>(this T e) where T : IStyled { var s = e.Style; s.RadiusTopLeft = Length.Rems(1.5f); s.RadiusTopRight = Length.Rems(1.5f); return e; }
    /// <summary>Sets RadiusTopLeft, RadiusTopRight to 9999px.</summary>
    public static T RoundedTFull<T>(this T e) where T : IStyled { var s = e.Style; s.RadiusTopLeft = Length.Px(9999); s.RadiusTopRight = Length.Px(9999); return e; }
    /// <summary>Sets RadiusBottomLeft, RadiusBottomRight from v.</summary>
    public static T RoundedB<T>(this T e, Length v) where T : IStyled { var s = e.Style; s.RadiusBottomLeft = v; s.RadiusBottomRight = v; return e; }
    /// <summary>Sets RadiusBottomLeft, RadiusBottomRight to Length.Zero.</summary>
    public static T RoundedBNone<T>(this T e) where T : IStyled { var s = e.Style; s.RadiusBottomLeft = Length.Zero; s.RadiusBottomRight = Length.Zero; return e; }
    /// <summary>Sets RadiusBottomLeft, RadiusBottomRight to 0.125rem (2px at a 16px rem).</summary>
    public static T RoundedBXs<T>(this T e) where T : IStyled { var s = e.Style; s.RadiusBottomLeft = Length.Rems(0.125f); s.RadiusBottomRight = Length.Rems(0.125f); return e; }
    /// <summary>Sets RadiusBottomLeft, RadiusBottomRight to 0.25rem (4px at a 16px rem).</summary>
    public static T RoundedBSm<T>(this T e) where T : IStyled { var s = e.Style; s.RadiusBottomLeft = Length.Rems(0.25f); s.RadiusBottomRight = Length.Rems(0.25f); return e; }
    /// <summary>Sets RadiusBottomLeft, RadiusBottomRight to 0.25rem (4px at a 16px rem).</summary>
    public static T RoundedB<T>(this T e) where T : IStyled { var s = e.Style; s.RadiusBottomLeft = Length.Rems(0.25f); s.RadiusBottomRight = Length.Rems(0.25f); return e; }
    /// <summary>Sets RadiusBottomLeft, RadiusBottomRight to 0.375rem (6px at a 16px rem).</summary>
    public static T RoundedBMd<T>(this T e) where T : IStyled { var s = e.Style; s.RadiusBottomLeft = Length.Rems(0.375f); s.RadiusBottomRight = Length.Rems(0.375f); return e; }
    /// <summary>Sets RadiusBottomLeft, RadiusBottomRight to 0.5rem (8px at a 16px rem).</summary>
    public static T RoundedBLg<T>(this T e) where T : IStyled { var s = e.Style; s.RadiusBottomLeft = Length.Rems(0.5f); s.RadiusBottomRight = Length.Rems(0.5f); return e; }
    /// <summary>Sets RadiusBottomLeft, RadiusBottomRight to 0.75rem (12px at a 16px rem).</summary>
    public static T RoundedBXl<T>(this T e) where T : IStyled { var s = e.Style; s.RadiusBottomLeft = Length.Rems(0.75f); s.RadiusBottomRight = Length.Rems(0.75f); return e; }
    /// <summary>Sets RadiusBottomLeft, RadiusBottomRight to 1rem (16px at a 16px rem).</summary>
    public static T RoundedB2xl<T>(this T e) where T : IStyled { var s = e.Style; s.RadiusBottomLeft = Length.Rems(1f); s.RadiusBottomRight = Length.Rems(1f); return e; }
    /// <summary>Sets RadiusBottomLeft, RadiusBottomRight to 1.5rem (24px at a 16px rem).</summary>
    public static T RoundedB3xl<T>(this T e) where T : IStyled { var s = e.Style; s.RadiusBottomLeft = Length.Rems(1.5f); s.RadiusBottomRight = Length.Rems(1.5f); return e; }
    /// <summary>Sets RadiusBottomLeft, RadiusBottomRight to 9999px.</summary>
    public static T RoundedBFull<T>(this T e) where T : IStyled { var s = e.Style; s.RadiusBottomLeft = Length.Px(9999); s.RadiusBottomRight = Length.Px(9999); return e; }
    /// <summary>Sets RadiusTopLeft, RadiusBottomLeft from v.</summary>
    public static T RoundedL<T>(this T e, Length v) where T : IStyled { var s = e.Style; s.RadiusTopLeft = v; s.RadiusBottomLeft = v; return e; }
    /// <summary>Sets RadiusTopLeft, RadiusBottomLeft to Length.Zero.</summary>
    public static T RoundedLNone<T>(this T e) where T : IStyled { var s = e.Style; s.RadiusTopLeft = Length.Zero; s.RadiusBottomLeft = Length.Zero; return e; }
    /// <summary>Sets RadiusTopLeft, RadiusBottomLeft to 0.125rem (2px at a 16px rem).</summary>
    public static T RoundedLXs<T>(this T e) where T : IStyled { var s = e.Style; s.RadiusTopLeft = Length.Rems(0.125f); s.RadiusBottomLeft = Length.Rems(0.125f); return e; }
    /// <summary>Sets RadiusTopLeft, RadiusBottomLeft to 0.25rem (4px at a 16px rem).</summary>
    public static T RoundedLSm<T>(this T e) where T : IStyled { var s = e.Style; s.RadiusTopLeft = Length.Rems(0.25f); s.RadiusBottomLeft = Length.Rems(0.25f); return e; }
    /// <summary>Sets RadiusTopLeft, RadiusBottomLeft to 0.25rem (4px at a 16px rem).</summary>
    public static T RoundedL<T>(this T e) where T : IStyled { var s = e.Style; s.RadiusTopLeft = Length.Rems(0.25f); s.RadiusBottomLeft = Length.Rems(0.25f); return e; }
    /// <summary>Sets RadiusTopLeft, RadiusBottomLeft to 0.375rem (6px at a 16px rem).</summary>
    public static T RoundedLMd<T>(this T e) where T : IStyled { var s = e.Style; s.RadiusTopLeft = Length.Rems(0.375f); s.RadiusBottomLeft = Length.Rems(0.375f); return e; }
    /// <summary>Sets RadiusTopLeft, RadiusBottomLeft to 0.5rem (8px at a 16px rem).</summary>
    public static T RoundedLLg<T>(this T e) where T : IStyled { var s = e.Style; s.RadiusTopLeft = Length.Rems(0.5f); s.RadiusBottomLeft = Length.Rems(0.5f); return e; }
    /// <summary>Sets RadiusTopLeft, RadiusBottomLeft to 0.75rem (12px at a 16px rem).</summary>
    public static T RoundedLXl<T>(this T e) where T : IStyled { var s = e.Style; s.RadiusTopLeft = Length.Rems(0.75f); s.RadiusBottomLeft = Length.Rems(0.75f); return e; }
    /// <summary>Sets RadiusTopLeft, RadiusBottomLeft to 1rem (16px at a 16px rem).</summary>
    public static T RoundedL2xl<T>(this T e) where T : IStyled { var s = e.Style; s.RadiusTopLeft = Length.Rems(1f); s.RadiusBottomLeft = Length.Rems(1f); return e; }
    /// <summary>Sets RadiusTopLeft, RadiusBottomLeft to 1.5rem (24px at a 16px rem).</summary>
    public static T RoundedL3xl<T>(this T e) where T : IStyled { var s = e.Style; s.RadiusTopLeft = Length.Rems(1.5f); s.RadiusBottomLeft = Length.Rems(1.5f); return e; }
    /// <summary>Sets RadiusTopLeft, RadiusBottomLeft to 9999px.</summary>
    public static T RoundedLFull<T>(this T e) where T : IStyled { var s = e.Style; s.RadiusTopLeft = Length.Px(9999); s.RadiusBottomLeft = Length.Px(9999); return e; }
    /// <summary>Sets RadiusTopRight, RadiusBottomRight from v.</summary>
    public static T RoundedR<T>(this T e, Length v) where T : IStyled { var s = e.Style; s.RadiusTopRight = v; s.RadiusBottomRight = v; return e; }
    /// <summary>Sets RadiusTopRight, RadiusBottomRight to Length.Zero.</summary>
    public static T RoundedRNone<T>(this T e) where T : IStyled { var s = e.Style; s.RadiusTopRight = Length.Zero; s.RadiusBottomRight = Length.Zero; return e; }
    /// <summary>Sets RadiusTopRight, RadiusBottomRight to 0.125rem (2px at a 16px rem).</summary>
    public static T RoundedRXs<T>(this T e) where T : IStyled { var s = e.Style; s.RadiusTopRight = Length.Rems(0.125f); s.RadiusBottomRight = Length.Rems(0.125f); return e; }
    /// <summary>Sets RadiusTopRight, RadiusBottomRight to 0.25rem (4px at a 16px rem).</summary>
    public static T RoundedRSm<T>(this T e) where T : IStyled { var s = e.Style; s.RadiusTopRight = Length.Rems(0.25f); s.RadiusBottomRight = Length.Rems(0.25f); return e; }
    /// <summary>Sets RadiusTopRight, RadiusBottomRight to 0.25rem (4px at a 16px rem).</summary>
    public static T RoundedR<T>(this T e) where T : IStyled { var s = e.Style; s.RadiusTopRight = Length.Rems(0.25f); s.RadiusBottomRight = Length.Rems(0.25f); return e; }
    /// <summary>Sets RadiusTopRight, RadiusBottomRight to 0.375rem (6px at a 16px rem).</summary>
    public static T RoundedRMd<T>(this T e) where T : IStyled { var s = e.Style; s.RadiusTopRight = Length.Rems(0.375f); s.RadiusBottomRight = Length.Rems(0.375f); return e; }
    /// <summary>Sets RadiusTopRight, RadiusBottomRight to 0.5rem (8px at a 16px rem).</summary>
    public static T RoundedRLg<T>(this T e) where T : IStyled { var s = e.Style; s.RadiusTopRight = Length.Rems(0.5f); s.RadiusBottomRight = Length.Rems(0.5f); return e; }
    /// <summary>Sets RadiusTopRight, RadiusBottomRight to 0.75rem (12px at a 16px rem).</summary>
    public static T RoundedRXl<T>(this T e) where T : IStyled { var s = e.Style; s.RadiusTopRight = Length.Rems(0.75f); s.RadiusBottomRight = Length.Rems(0.75f); return e; }
    /// <summary>Sets RadiusTopRight, RadiusBottomRight to 1rem (16px at a 16px rem).</summary>
    public static T RoundedR2xl<T>(this T e) where T : IStyled { var s = e.Style; s.RadiusTopRight = Length.Rems(1f); s.RadiusBottomRight = Length.Rems(1f); return e; }
    /// <summary>Sets RadiusTopRight, RadiusBottomRight to 1.5rem (24px at a 16px rem).</summary>
    public static T RoundedR3xl<T>(this T e) where T : IStyled { var s = e.Style; s.RadiusTopRight = Length.Rems(1.5f); s.RadiusBottomRight = Length.Rems(1.5f); return e; }
    /// <summary>Sets RadiusTopRight, RadiusBottomRight to 9999px.</summary>
    public static T RoundedRFull<T>(this T e) where T : IStyled { var s = e.Style; s.RadiusTopRight = Length.Px(9999); s.RadiusBottomRight = Length.Px(9999); return e; }
    /// <summary>Sets RadiusTopLeft from v.</summary>
    public static T RoundedTl<T>(this T e, Length v) where T : IStyled { var s = e.Style; s.RadiusTopLeft = v; return e; }
    /// <summary>Sets RadiusTopLeft to Length.Zero.</summary>
    public static T RoundedTlNone<T>(this T e) where T : IStyled { var s = e.Style; s.RadiusTopLeft = Length.Zero; return e; }
    /// <summary>Sets RadiusTopLeft to 0.125rem (2px at a 16px rem).</summary>
    public static T RoundedTlXs<T>(this T e) where T : IStyled { var s = e.Style; s.RadiusTopLeft = Length.Rems(0.125f); return e; }
    /// <summary>Sets RadiusTopLeft to 0.25rem (4px at a 16px rem).</summary>
    public static T RoundedTlSm<T>(this T e) where T : IStyled { var s = e.Style; s.RadiusTopLeft = Length.Rems(0.25f); return e; }
    /// <summary>Sets RadiusTopLeft to 0.25rem (4px at a 16px rem).</summary>
    public static T RoundedTl<T>(this T e) where T : IStyled { var s = e.Style; s.RadiusTopLeft = Length.Rems(0.25f); return e; }
    /// <summary>Sets RadiusTopLeft to 0.375rem (6px at a 16px rem).</summary>
    public static T RoundedTlMd<T>(this T e) where T : IStyled { var s = e.Style; s.RadiusTopLeft = Length.Rems(0.375f); return e; }
    /// <summary>Sets RadiusTopLeft to 0.5rem (8px at a 16px rem).</summary>
    public static T RoundedTlLg<T>(this T e) where T : IStyled { var s = e.Style; s.RadiusTopLeft = Length.Rems(0.5f); return e; }
    /// <summary>Sets RadiusTopLeft to 0.75rem (12px at a 16px rem).</summary>
    public static T RoundedTlXl<T>(this T e) where T : IStyled { var s = e.Style; s.RadiusTopLeft = Length.Rems(0.75f); return e; }
    /// <summary>Sets RadiusTopLeft to 1rem (16px at a 16px rem).</summary>
    public static T RoundedTl2xl<T>(this T e) where T : IStyled { var s = e.Style; s.RadiusTopLeft = Length.Rems(1f); return e; }
    /// <summary>Sets RadiusTopLeft to 1.5rem (24px at a 16px rem).</summary>
    public static T RoundedTl3xl<T>(this T e) where T : IStyled { var s = e.Style; s.RadiusTopLeft = Length.Rems(1.5f); return e; }
    /// <summary>Sets RadiusTopLeft to 9999px.</summary>
    public static T RoundedTlFull<T>(this T e) where T : IStyled { var s = e.Style; s.RadiusTopLeft = Length.Px(9999); return e; }
    /// <summary>Sets RadiusTopRight from v.</summary>
    public static T RoundedTr<T>(this T e, Length v) where T : IStyled { var s = e.Style; s.RadiusTopRight = v; return e; }
    /// <summary>Sets RadiusTopRight to Length.Zero.</summary>
    public static T RoundedTrNone<T>(this T e) where T : IStyled { var s = e.Style; s.RadiusTopRight = Length.Zero; return e; }
    /// <summary>Sets RadiusTopRight to 0.125rem (2px at a 16px rem).</summary>
    public static T RoundedTrXs<T>(this T e) where T : IStyled { var s = e.Style; s.RadiusTopRight = Length.Rems(0.125f); return e; }
    /// <summary>Sets RadiusTopRight to 0.25rem (4px at a 16px rem).</summary>
    public static T RoundedTrSm<T>(this T e) where T : IStyled { var s = e.Style; s.RadiusTopRight = Length.Rems(0.25f); return e; }
    /// <summary>Sets RadiusTopRight to 0.25rem (4px at a 16px rem).</summary>
    public static T RoundedTr<T>(this T e) where T : IStyled { var s = e.Style; s.RadiusTopRight = Length.Rems(0.25f); return e; }
    /// <summary>Sets RadiusTopRight to 0.375rem (6px at a 16px rem).</summary>
    public static T RoundedTrMd<T>(this T e) where T : IStyled { var s = e.Style; s.RadiusTopRight = Length.Rems(0.375f); return e; }
    /// <summary>Sets RadiusTopRight to 0.5rem (8px at a 16px rem).</summary>
    public static T RoundedTrLg<T>(this T e) where T : IStyled { var s = e.Style; s.RadiusTopRight = Length.Rems(0.5f); return e; }
    /// <summary>Sets RadiusTopRight to 0.75rem (12px at a 16px rem).</summary>
    public static T RoundedTrXl<T>(this T e) where T : IStyled { var s = e.Style; s.RadiusTopRight = Length.Rems(0.75f); return e; }
    /// <summary>Sets RadiusTopRight to 1rem (16px at a 16px rem).</summary>
    public static T RoundedTr2xl<T>(this T e) where T : IStyled { var s = e.Style; s.RadiusTopRight = Length.Rems(1f); return e; }
    /// <summary>Sets RadiusTopRight to 1.5rem (24px at a 16px rem).</summary>
    public static T RoundedTr3xl<T>(this T e) where T : IStyled { var s = e.Style; s.RadiusTopRight = Length.Rems(1.5f); return e; }
    /// <summary>Sets RadiusTopRight to 9999px.</summary>
    public static T RoundedTrFull<T>(this T e) where T : IStyled { var s = e.Style; s.RadiusTopRight = Length.Px(9999); return e; }
    /// <summary>Sets RadiusBottomLeft from v.</summary>
    public static T RoundedBl<T>(this T e, Length v) where T : IStyled { var s = e.Style; s.RadiusBottomLeft = v; return e; }
    /// <summary>Sets RadiusBottomLeft to Length.Zero.</summary>
    public static T RoundedBlNone<T>(this T e) where T : IStyled { var s = e.Style; s.RadiusBottomLeft = Length.Zero; return e; }
    /// <summary>Sets RadiusBottomLeft to 0.125rem (2px at a 16px rem).</summary>
    public static T RoundedBlXs<T>(this T e) where T : IStyled { var s = e.Style; s.RadiusBottomLeft = Length.Rems(0.125f); return e; }
    /// <summary>Sets RadiusBottomLeft to 0.25rem (4px at a 16px rem).</summary>
    public static T RoundedBlSm<T>(this T e) where T : IStyled { var s = e.Style; s.RadiusBottomLeft = Length.Rems(0.25f); return e; }
    /// <summary>Sets RadiusBottomLeft to 0.25rem (4px at a 16px rem).</summary>
    public static T RoundedBl<T>(this T e) where T : IStyled { var s = e.Style; s.RadiusBottomLeft = Length.Rems(0.25f); return e; }
    /// <summary>Sets RadiusBottomLeft to 0.375rem (6px at a 16px rem).</summary>
    public static T RoundedBlMd<T>(this T e) where T : IStyled { var s = e.Style; s.RadiusBottomLeft = Length.Rems(0.375f); return e; }
    /// <summary>Sets RadiusBottomLeft to 0.5rem (8px at a 16px rem).</summary>
    public static T RoundedBlLg<T>(this T e) where T : IStyled { var s = e.Style; s.RadiusBottomLeft = Length.Rems(0.5f); return e; }
    /// <summary>Sets RadiusBottomLeft to 0.75rem (12px at a 16px rem).</summary>
    public static T RoundedBlXl<T>(this T e) where T : IStyled { var s = e.Style; s.RadiusBottomLeft = Length.Rems(0.75f); return e; }
    /// <summary>Sets RadiusBottomLeft to 1rem (16px at a 16px rem).</summary>
    public static T RoundedBl2xl<T>(this T e) where T : IStyled { var s = e.Style; s.RadiusBottomLeft = Length.Rems(1f); return e; }
    /// <summary>Sets RadiusBottomLeft to 1.5rem (24px at a 16px rem).</summary>
    public static T RoundedBl3xl<T>(this T e) where T : IStyled { var s = e.Style; s.RadiusBottomLeft = Length.Rems(1.5f); return e; }
    /// <summary>Sets RadiusBottomLeft to 9999px.</summary>
    public static T RoundedBlFull<T>(this T e) where T : IStyled { var s = e.Style; s.RadiusBottomLeft = Length.Px(9999); return e; }
    /// <summary>Sets RadiusBottomRight from v.</summary>
    public static T RoundedBr<T>(this T e, Length v) where T : IStyled { var s = e.Style; s.RadiusBottomRight = v; return e; }
    /// <summary>Sets RadiusBottomRight to Length.Zero.</summary>
    public static T RoundedBrNone<T>(this T e) where T : IStyled { var s = e.Style; s.RadiusBottomRight = Length.Zero; return e; }
    /// <summary>Sets RadiusBottomRight to 0.125rem (2px at a 16px rem).</summary>
    public static T RoundedBrXs<T>(this T e) where T : IStyled { var s = e.Style; s.RadiusBottomRight = Length.Rems(0.125f); return e; }
    /// <summary>Sets RadiusBottomRight to 0.25rem (4px at a 16px rem).</summary>
    public static T RoundedBrSm<T>(this T e) where T : IStyled { var s = e.Style; s.RadiusBottomRight = Length.Rems(0.25f); return e; }
    /// <summary>Sets RadiusBottomRight to 0.25rem (4px at a 16px rem).</summary>
    public static T RoundedBr<T>(this T e) where T : IStyled { var s = e.Style; s.RadiusBottomRight = Length.Rems(0.25f); return e; }
    /// <summary>Sets RadiusBottomRight to 0.375rem (6px at a 16px rem).</summary>
    public static T RoundedBrMd<T>(this T e) where T : IStyled { var s = e.Style; s.RadiusBottomRight = Length.Rems(0.375f); return e; }
    /// <summary>Sets RadiusBottomRight to 0.5rem (8px at a 16px rem).</summary>
    public static T RoundedBrLg<T>(this T e) where T : IStyled { var s = e.Style; s.RadiusBottomRight = Length.Rems(0.5f); return e; }
    /// <summary>Sets RadiusBottomRight to 0.75rem (12px at a 16px rem).</summary>
    public static T RoundedBrXl<T>(this T e) where T : IStyled { var s = e.Style; s.RadiusBottomRight = Length.Rems(0.75f); return e; }
    /// <summary>Sets RadiusBottomRight to 1rem (16px at a 16px rem).</summary>
    public static T RoundedBr2xl<T>(this T e) where T : IStyled { var s = e.Style; s.RadiusBottomRight = Length.Rems(1f); return e; }
    /// <summary>Sets RadiusBottomRight to 1.5rem (24px at a 16px rem).</summary>
    public static T RoundedBr3xl<T>(this T e) where T : IStyled { var s = e.Style; s.RadiusBottomRight = Length.Rems(1.5f); return e; }
    /// <summary>Sets RadiusBottomRight to 9999px.</summary>
    public static T RoundedBrFull<T>(this T e) where T : IStyled { var s = e.Style; s.RadiusBottomRight = Length.Px(9999); return e; }
    /// <summary>Sets BoxShadows from shadows.</summary>
    public static T Shadow<T>(this T e, params BoxShadow[] shadows) where T : IStyled { var s = e.Style; s.BoxShadows = new(shadows); return e; }
    /// <summary>Sets BoxShadows to new().</summary>
    public static T ShadowNone<T>(this T e) where T : IStyled { var s = e.Style; s.BoxShadows = new(); return e; }
    /// <summary>Sets BoxShadows to [new(new Rgba(0,0,0,0.1f), new Point(0,1), 3), new(new Rgba(0,0,0,0.1f), new Point(0,1), 2, -1)].</summary>
    public static T ShadowSm<T>(this T e) where T : IStyled { var s = e.Style; s.BoxShadows = [new(new Rgba(0,0,0,0.1f), new Point(0,1), 3), new(new Rgba(0,0,0,0.1f), new Point(0,1), 2, -1)]; return e; }
    /// <summary>Sets BoxShadows to [new(new Rgba(0,0,0,0.1f), new Point(0,4), 6, -1), new(new Rgba(0,0,0,0.1f), new Point(0,2), 4, -2)].</summary>
    public static T ShadowMd<T>(this T e) where T : IStyled { var s = e.Style; s.BoxShadows = [new(new Rgba(0,0,0,0.1f), new Point(0,4), 6, -1), new(new Rgba(0,0,0,0.1f), new Point(0,2), 4, -2)]; return e; }
    /// <summary>Sets BoxShadows to [new(new Rgba(0,0,0,0.1f), new Point(0,10), 15, -3), new(new Rgba(0,0,0,0.1f), new Point(0,4), 6, -4)].</summary>
    public static T ShadowLg<T>(this T e) where T : IStyled { var s = e.Style; s.BoxShadows = [new(new Rgba(0,0,0,0.1f), new Point(0,10), 15, -3), new(new Rgba(0,0,0,0.1f), new Point(0,4), 6, -4)]; return e; }
    /// <summary>Sets BoxShadows to [new(new Rgba(0,0,0,0.1f), new Point(0,20), 25, -5), new(new Rgba(0,0,0,0.1f), new Point(0,8), 10, -6)].</summary>
    public static T ShadowXl<T>(this T e) where T : IStyled { var s = e.Style; s.BoxShadows = [new(new Rgba(0,0,0,0.1f), new Point(0,20), 25, -5), new(new Rgba(0,0,0,0.1f), new Point(0,8), 10, -6)]; return e; }
    /// <summary>Sets BoxShadows to [new(new Rgba(0,0,0,0.25f), new Point(0,25), 50, -12)].</summary>
    public static T Shadow2xl<T>(this T e) where T : IStyled { var s = e.Style; s.BoxShadows = [new(new Rgba(0,0,0,0.25f), new Point(0,25), 50, -12)]; return e; }
    /// <summary>Sets text Color from c.</summary>
    public static T TextColor<T>(this T e, Rgba c) where T : IStyled { var s = e.Style; s.Text.Color = c; return e; }
    /// <summary>Sets text Color from c.</summary>
    public static T TextColor<T>(this T e, Hsla c) where T : IStyled { var s = e.Style; s.Text.Color = c.ToRgba(); return e; }
    /// <summary>Sets text BackgroundColor from c.</summary>
    public static T TextBg<T>(this T e, Rgba c) where T : IStyled { var s = e.Style; s.Text.BackgroundColor = c; return e; }
    /// <summary>Sets text FontSize from v.</summary>
    public static T TextSize<T>(this T e, Length v) where T : IStyled { var s = e.Style; s.Text.FontSize = v; return e; }
    /// <summary>Sets text FontSize to 0.75rem (12px at a 16px rem).</summary>
    public static T TextXs<T>(this T e) where T : IStyled { var s = e.Style; s.Text.FontSize = Length.Rems(0.75f); return e; }
    /// <summary>Sets text FontSize to 0.875rem (14px at a 16px rem).</summary>
    public static T TextSm<T>(this T e) where T : IStyled { var s = e.Style; s.Text.FontSize = Length.Rems(0.875f); return e; }
    /// <summary>Sets text FontSize to 1rem (16px at a 16px rem).</summary>
    public static T TextBase<T>(this T e) where T : IStyled { var s = e.Style; s.Text.FontSize = Length.Rems(1f); return e; }
    /// <summary>Sets text FontSize to 1.125rem (18px at a 16px rem).</summary>
    public static T TextLg<T>(this T e) where T : IStyled { var s = e.Style; s.Text.FontSize = Length.Rems(1.125f); return e; }
    /// <summary>Sets text FontSize to 1.25rem (20px at a 16px rem).</summary>
    public static T TextXl<T>(this T e) where T : IStyled { var s = e.Style; s.Text.FontSize = Length.Rems(1.25f); return e; }
    /// <summary>Sets text FontSize to 1.5rem (24px at a 16px rem).</summary>
    public static T Text2xl<T>(this T e) where T : IStyled { var s = e.Style; s.Text.FontSize = Length.Rems(1.5f); return e; }
    /// <summary>Sets text FontSize to 1.875rem (30px at a 16px rem).</summary>
    public static T Text3xl<T>(this T e) where T : IStyled { var s = e.Style; s.Text.FontSize = Length.Rems(1.875f); return e; }
    /// <summary>Sets text FontWeight from w.</summary>
    public static T FontWeight<T>(this T e, FontWeight w) where T : IStyled { var s = e.Style; s.Text.FontWeight = w; return e; }
    /// <summary>Sets text FontWeight to FontWeight.Bold.</summary>
    public static T FontBold<T>(this T e) where T : IStyled { var s = e.Style; s.Text.FontWeight = Gpx.FontWeight.Bold; return e; }
    /// <summary>Sets text FontFamily from family.</summary>
    public static T FontFamily<T>(this T e, string family) where T : IStyled { var s = e.Style; s.Text.FontFamily = family; return e; }
    /// <summary>Sets text FontStyle to FontStyle.Italic.</summary>
    public static T Italic<T>(this T e) where T : IStyled { var s = e.Style; s.Text.FontStyle = Gpx.FontStyle.Italic; return e; }
    /// <summary>Sets text FontStyle to FontStyle.Normal.</summary>
    public static T NotItalic<T>(this T e) where T : IStyled { var s = e.Style; s.Text.FontStyle = Gpx.FontStyle.Normal; return e; }
    /// <summary>Sets text Underline to new UnderlineStyle(1).</summary>
    public static T Underline<T>(this T e) where T : IStyled { var s = e.Style; s.Text.Underline = new UnderlineStyle(1); return e; }
    /// <summary>Sets text Underline from u.</summary>
    public static T Underline<T>(this T e, UnderlineStyle u) where T : IStyled { var s = e.Style; s.Text.Underline = u; return e; }
    /// <summary>Sets text Strikethrough to new StrikethroughStyle(1).</summary>
    public static T LineThrough<T>(this T e) where T : IStyled { var s = e.Style; s.Text.Strikethrough = new StrikethroughStyle(1); return e; }
    /// <summary>Sets text LineHeight from v.</summary>
    public static T LineHeight<T>(this T e, Length v) where T : IStyled { var s = e.Style; s.Text.LineHeight = v; return e; }
    /// <summary>Sets text TextAlign to TextAlign.Left.</summary>
    public static T TextLeft<T>(this T e) where T : IStyled { var s = e.Style; s.Text.TextAlign = Gpx.TextAlign.Left; return e; }
    /// <summary>Sets text TextAlign to TextAlign.Center.</summary>
    public static T TextCenter<T>(this T e) where T : IStyled { var s = e.Style; s.Text.TextAlign = Gpx.TextAlign.Center; return e; }
    /// <summary>Sets text TextAlign to TextAlign.Right.</summary>
    public static T TextRight<T>(this T e) where T : IStyled { var s = e.Style; s.Text.TextAlign = Gpx.TextAlign.Right; return e; }
    /// <summary>Sets text WhiteSpace to WhiteSpace.Nowrap.</summary>
    public static T WhitespaceNowrap<T>(this T e) where T : IStyled { var s = e.Style; s.Text.WhiteSpace = WhiteSpace.Nowrap; return e; }
    /// <summary>Sets text WhiteSpace to WhiteSpace.Normal.</summary>
    public static T WhitespaceNormal<T>(this T e) where T : IStyled { var s = e.Style; s.Text.WhiteSpace = WhiteSpace.Normal; return e; }
    /// <summary>Sets text TextOverflow to TextOverflow.Truncate.</summary>
    public static T TextEllipsis<T>(this T e) where T : IStyled { var s = e.Style; s.Text.TextOverflow = Gpx.TextOverflow.Truncate; return e; }
    /// <summary>Cuts overflowing single-line text at the start: "…ong text" (GPUI text_ellipsis_start). Combine with WhitespaceNowrap + OverflowHidden.</summary>
    public static T TextEllipsisStart<T>(this T e) where T : IStyled { var s = e.Style; s.Text.TextOverflow = Gpx.TextOverflow.TruncateStart; return e; }
    /// <summary>Cuts overflowing single-line text in the middle: "long fi…name.rs" (GPUI text_ellipsis_middle).</summary>
    public static T TextEllipsisMiddle<T>(this T e) where T : IStyled { var s = e.Style; s.Text.TextOverflow = Gpx.TextOverflow.TruncateMiddle; return e; }
    /// <summary>Single line, clipped, with an ellipsis (GPUI: truncate()).</summary>
    public static T TruncateText<T>(this T e) where T : IStyled { var s = e.Style; s.Text.TextOverflow = Gpx.TextOverflow.Truncate; s.Text.WhiteSpace = WhiteSpace.Nowrap; s.OverflowX = Overflow.Hidden; s.OverflowY = Overflow.Hidden; return e; }
    /// <summary>Sets text LineClamp, OverflowX, OverflowY from lines.</summary>
    public static T LineClamp<T>(this T e, int lines) where T : IStyled { var s = e.Style; s.Text.LineClamp = lines; s.OverflowX = Overflow.Hidden; s.OverflowY = Overflow.Hidden; return e; }
    /// <summary>Sets Text from r.</summary>
    public static T TextStyle<T>(this T e, TextStyleRefinement r) where T : IStyled { var s = e.Style; s.Text.Refine(r); return e; }
    /// <summary>Sets Opacity from opacity.</summary>
    public static T Opacity<T>(this T e, float opacity) where T : IStyled { var s = e.Style; s.Opacity = opacity; return e; }
    /// <summary>Sets Cursor from c.</summary>
    public static T Cursor<T>(this T e, CursorStyle c) where T : IStyled { var s = e.Style; s.Cursor = c; return e; }
    /// <summary>Sets Cursor to CursorStyle.Arrow.</summary>
    public static T CursorDefault<T>(this T e) where T : IStyled { var s = e.Style; s.Cursor = CursorStyle.Arrow; return e; }
    /// <summary>Sets Cursor to CursorStyle.PointingHand.</summary>
    public static T CursorPointer<T>(this T e) where T : IStyled { var s = e.Style; s.Cursor = CursorStyle.PointingHand; return e; }
    /// <summary>Sets Cursor to CursorStyle.IBeam.</summary>
    public static T CursorText<T>(this T e) where T : IStyled { var s = e.Style; s.Cursor = CursorStyle.IBeam; return e; }
    /// <summary>Sets Cursor to CursorStyle.OpenHand.</summary>
    public static T CursorGrab<T>(this T e) where T : IStyled { var s = e.Style; s.Cursor = CursorStyle.OpenHand; return e; }
    /// <summary>Sets Cursor to CursorStyle.ClosedHand.</summary>
    public static T CursorGrabbing<T>(this T e) where T : IStyled { var s = e.Style; s.Cursor = CursorStyle.ClosedHand; return e; }
    /// <summary>Sets Cursor to CursorStyle.ResizeLeftRight.</summary>
    public static T CursorEwResize<T>(this T e) where T : IStyled { var s = e.Style; s.Cursor = CursorStyle.ResizeLeftRight; return e; }
    /// <summary>Sets Cursor to CursorStyle.ResizeUpDown.</summary>
    public static T CursorNsResize<T>(this T e) where T : IStyled { var s = e.Style; s.Cursor = CursorStyle.ResizeUpDown; return e; }
    /// <summary>Sets Cursor to CursorStyle.OperationNotAllowed.</summary>
    public static T CursorNotAllowed<T>(this T e) where T : IStyled { var s = e.Style; s.Cursor = CursorStyle.OperationNotAllowed; return e; }
    /// <summary>Sets Cursor to CursorStyle.ContextualMenu (GPUI: cursor_context_menu).</summary>
    public static T CursorContextMenu<T>(this T e) where T : IStyled { var s = e.Style; s.Cursor = CursorStyle.ContextualMenu; return e; }
    /// <summary>Sets Cursor to CursorStyle.Crosshair (GPUI: cursor_crosshair).</summary>
    public static T CursorCrosshair<T>(this T e) where T : IStyled { var s = e.Style; s.Cursor = CursorStyle.Crosshair; return e; }
    /// <summary>Sets Cursor to CursorStyle.IBeamCursorForVerticalLayout (GPUI: cursor_vertical_text).</summary>
    public static T CursorVerticalText<T>(this T e) where T : IStyled { var s = e.Style; s.Cursor = CursorStyle.IBeamCursorForVerticalLayout; return e; }
    /// <summary>Sets Cursor to CursorStyle.DragLink (GPUI: cursor_alias).</summary>
    public static T CursorAlias<T>(this T e) where T : IStyled { var s = e.Style; s.Cursor = CursorStyle.DragLink; return e; }
    /// <summary>Sets Cursor to CursorStyle.DragCopy (GPUI: cursor_copy).</summary>
    public static T CursorCopy<T>(this T e) where T : IStyled { var s = e.Style; s.Cursor = CursorStyle.DragCopy; return e; }
    /// <summary>Sets Cursor to CursorStyle.ResizeUpRightDownLeft (GPUI: cursor_nesw_resize).</summary>
    public static T CursorNeswResize<T>(this T e) where T : IStyled { var s = e.Style; s.Cursor = CursorStyle.ResizeUpRightDownLeft; return e; }
    /// <summary>Sets Cursor to CursorStyle.ResizeUpLeftDownRight (GPUI: cursor_nwse_resize).</summary>
    public static T CursorNwseResize<T>(this T e) where T : IStyled { var s = e.Style; s.Cursor = CursorStyle.ResizeUpLeftDownRight; return e; }
    /// <summary>Sets Cursor to CursorStyle.ResizeColumn (GPUI: cursor_col_resize).</summary>
    public static T CursorColResize<T>(this T e) where T : IStyled { var s = e.Style; s.Cursor = CursorStyle.ResizeColumn; return e; }
    /// <summary>Sets Cursor to CursorStyle.ResizeRow (GPUI: cursor_row_resize).</summary>
    public static T CursorRowResize<T>(this T e) where T : IStyled { var s = e.Style; s.Cursor = CursorStyle.ResizeRow; return e; }
    /// <summary>Sets Cursor to CursorStyle.ResizeUp (GPUI: cursor_n_resize).</summary>
    public static T CursorNResize<T>(this T e) where T : IStyled { var s = e.Style; s.Cursor = CursorStyle.ResizeUp; return e; }
    /// <summary>Sets Cursor to CursorStyle.ResizeRight (GPUI: cursor_e_resize).</summary>
    public static T CursorEResize<T>(this T e) where T : IStyled { var s = e.Style; s.Cursor = CursorStyle.ResizeRight; return e; }
    /// <summary>Sets Cursor to CursorStyle.ResizeDown (GPUI: cursor_s_resize).</summary>
    public static T CursorSResize<T>(this T e) where T : IStyled { var s = e.Style; s.Cursor = CursorStyle.ResizeDown; return e; }
    /// <summary>Sets Cursor to CursorStyle.ResizeLeft (GPUI: cursor_w_resize).</summary>
    public static T CursorWResize<T>(this T e) where T : IStyled { var s = e.Style; s.Cursor = CursorStyle.ResizeLeft; return e; }
    /// <summary>Sets ScrollbarHidden to true.</summary>
    public static T ScrollbarHidden<T>(this T e) where T : IStyled { var s = e.Style; s.ScrollbarHidden = true; return e; }
}

/// <summary>Generic fluent helpers.</summary>
public static class FluentExtensions
{
    /// <summary>Applies f when condition is true (GPUI: FluentBuilder::when).</summary>
    public static T When<T>(this T e, bool condition, Func<T, T> f) where T : class => condition ? f(e) : e;
    /// <summary>Applies f with the value when it is not null (GPUI: when_some).</summary>
    public static T WhenSome<T, V>(this T e, V? value, Func<T, V, T> f) where T : class where V : class => value is null ? e : f(e, value);
    /// <summary>Applies f with the value when it has one (GPUI: when_some, for value types).</summary>
    public static T WhenSome<T, V>(this T e, V? value, Func<T, V, T> f, int _ = 0) where T : class where V : struct => value is { } v ? f(e, v) : e;
    /// <summary>Passes the element through f (GPUI: map).</summary>
    public static R Map<T, R>(this T e, Func<T, R> f) where T : class => f(e);
}
