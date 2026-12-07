// Owner: agent C. Hitboxes and hit testing (behavior mirrors gpui/src/window.rs Hitbox/HitboxBehavior/hit_test).
namespace Gpx;

/// <summary>Frame-local identity of a hitbox.</summary>
public readonly record struct HitboxId(ulong Value);

/// <summary>How a hitbox affects hitboxes painted before it (behind it).</summary>
public enum HitboxBehavior
{
    /// <summary>Does not affect other hitboxes.</summary>
    Normal,
    /// <summary>Hitboxes behind are not hovered and do not receive scroll (GPUI: occlude()).</summary>
    BlockMouse,
    /// <summary>Hitboxes behind are not hovered but may still handle scroll events (GPUI: block_mouse_except_scroll()).</summary>
    BlockMouseExceptScroll,
}

/// <summary>
/// A rectangle registered during prepaint that takes part in hover / mouse hit testing for the next frame
/// (GPUI: Hitbox). Bounds are window logical pixels; ContentMask is the clip active when it was inserted.
/// </summary>
public sealed record Hitbox(HitboxId Id, Bounds Bounds, Bounds ContentMask, HitboxBehavior Behavior)
{
    /// <summary>
    /// True when the mouse is over this hitbox in the rendered frame and no hitbox in front blocks it. Returns false while the
    /// last input was from the keyboard (keyboard navigation suppresses hover), except when this hitbox captured the pointer.
    /// </summary>
    public bool IsHovered(Window window) => window.IsHitboxHovered(Id, ignoreKeyboardModality: false);
    /// <summary>Whether a scroll event at the mouse position should be handled by this hitbox.</summary>
    public bool ShouldHandleScroll(Window window) => window.ShouldHitboxHandleScroll(Id);
    /// <summary>The visible (clipped) part of the hitbox.</summary>
    public Bounds VisibleBounds => Bounds.Intersect(ContentMask);
}

/// <summary>Result of a hit test: hitbox ids front to back, and how many of them count as hovered.</summary>
internal sealed class HitTest
{
    public readonly List<HitboxId> Ids = [];
    public int HoverCount;
    public bool Hovers(HitboxId id) { for (int i = 0; i < HoverCount && i < Ids.Count; i++) if (Ids[i] == id) return true; return false; }
    public bool Contains(HitboxId id) => Ids.Contains(id);

    public static HitTest Compute(List<Hitbox> hitboxes, Point position)
    {
        var result = new HitTest();
        result.Update(hitboxes, position);
        return result;
    }

    public void Update(List<Hitbox> hitboxes, Point position)
    {
        Ids.Clear();
        bool hoverSet = false;
        for (int i = hitboxes.Count - 1; i >= 0; i--)
        {
            var h = hitboxes[i];
            if (!h.Bounds.Intersect(h.ContentMask).Contains(position)) continue;
            Ids.Add(h.Id);
            if (!hoverSet && h.Behavior == HitboxBehavior.BlockMouseExceptScroll) { HoverCount = Ids.Count; hoverSet = true; }
            if (h.Behavior == HitboxBehavior.BlockMouse) break;
        }
        if (!hoverSet) HoverCount = Ids.Count;
    }
}
