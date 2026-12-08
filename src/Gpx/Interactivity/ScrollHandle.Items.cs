// Item queries and deferred scroll requests on ScrollHandle (GPUI: ScrollHandle::bounds_for_item,
// top_item, bottom_item, scroll_to_item, scroll_to_bottom in elements/div.rs). ScrollHandle.cs owns offset/layout.
namespace Gpx;

public sealed partial class ScrollHandle
{
    Bounds[] _children = [];
    int? _scrollToItem;
    bool _scrollToBottomPending;

    /// <summary>Number of children recorded in the last frame.</summary>
    public int ChildrenCount => _children.Length;

    /// <summary>Bounds of child ix in the last frame (window logical px, including the scroll offset), or null.</summary>
    public Bounds? BoundsForItem(int ix) => ix >= 0 && ix < _children.Length ? _children[ix] : null;

    /// <summary>Index of the first child whose bottom is below the container's top edge (0 when empty).</summary>
    public int TopItem
    {
        get
        {
            for (int i = 0; i < _children.Length; i++) if (_children[i].Bottom > Bounds.Top) return i;
            return Math.Max(0, _children.Length - 1);
        }
    }

    /// <summary>Index of the last child whose top is above the container's bottom edge (0 when empty).</summary>
    public int BottomItem
    {
        get
        {
            for (int i = _children.Length - 1; i >= 0; i--) if (_children[i].Top < Bounds.Bottom) return i;
            return 0;
        }
    }

    /// <summary>At the next frame, scrolls the minimum distance that makes child ix fully visible (no-op if it already is).</summary>
    public void ScrollToItem(int ix)
    {
        CheckThread("ScrollHandle.ScrollToItem");
        _scrollToItem = ix;
        RefreshScroll();
    }

    /// <summary>At the next frame, scrolls to the end after layout (use after appending content, e.g. a chat log).</summary>
    public void ScrollToBottomAfterLayout()
    {
        CheckThread("ScrollHandle.ScrollToBottomAfterLayout");
        _scrollToBottomPending = true;
        Window?.Refresh();
    }

    internal void SetChildBounds(IReadOnlyList<Bounds> children) => _children = [.. children];

    /// <summary>Applies pending ScrollToItem / ScrollToBottomAfterLayout requests (called by Interactivity after SetLayout).</summary>
    internal void ApplyPendingRequests()
    {
        if (_scrollToBottomPending) { _scrollToBottomPending = false; ScrollToBottom(); }
        if (_scrollToItem is { } ix)
        {
            _scrollToItem = null;
            if (ix < 0 || ix >= _children.Length) return;
            var item = _children[ix]; var b = Bounds;
            float dy = item.Top < b.Top ? b.Top - item.Top : item.Bottom > b.Bottom ? b.Bottom - item.Bottom : 0;
            float dx = item.Left < b.Left ? b.Left - item.Left : item.Right > b.Right ? b.Right - item.Right : 0;
            if (dx != 0 || dy != 0) Offset = new Point(Offset.X + dx, Offset.Y + dy);
        }
    }
}
