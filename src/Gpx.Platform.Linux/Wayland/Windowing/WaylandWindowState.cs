namespace Gpx.Platform.Linux.Wayland.Windowing;

internal readonly record struct WaylandWindowState(bool Maximized, bool Fullscreen, bool Resizing,
    bool Activated, Tiling Tiling, WindowVisibility Visibility)
{
    internal static WaylandWindowState Decode(ReadOnlySpan<uint> states, uint version) => new(
        states.Contains(1u), states.Contains(2u), states.Contains(3u), states.Contains(4u),
        version >= 2 ? new Tiling(Top: states.Contains(7u), Left: states.Contains(5u),
            Right: states.Contains(6u), Bottom: states.Contains(8u)) : default,
        version >= 6 && states.Contains(9u) ? WindowVisibility.Hidden : WindowVisibility.Visible);

    internal static WindowControls Controls(ReadOnlySpan<uint> caps) => new(
        Fullscreen: caps.Contains(3u), Maximize: caps.Contains(2u),
        Minimize: caps.Contains(4u), WindowMenu: caps.Contains(1u));

    internal Decorations Chrome(bool hasManager, WindowDecorations mode) =>
        hasManager && mode == WindowDecorations.Server ? Decorations.Server : Decorations.Client(Tiling);

    internal static float Scale(uint fractional, int preferred, int output) =>
        fractional > 0 ? fractional / 120f : preferred > 0 ? preferred : Math.Max(1, output);

    internal const int TextureLimit = 8192;
    internal static int Dimension(double value, int limit = TextureLimit) =>
        double.IsNaN(value) ? 1 : (int)Math.Clamp(Math.Round(value, MidpointRounding.AwayFromZero), 1, limit);

    internal static IntSize Pixels(Size logical, float scale, int limit = TextureLimit) =>
        new(Dimension(logical.Width * (double)scale, limit), Dimension(logical.Height * (double)scale, limit));
}

internal readonly record struct WaylandBufferGeometry(IntSize Pixels, int BufferScale, IntSize? ViewportDestination)
{
    internal static WaylandBufferGeometry For(Size logical, float scale, bool fractional, bool viewport)
    {
        int bufferScale = fractional ? 1 : Math.Max(1, (int)scale);
        var destination = new IntSize((int)logical.Width, (int)logical.Height);
        // Integer-scaled buffers must be divisible by buffer_scale, even at the texture limit.
        int limit = WaylandWindowState.TextureLimit / bufferScale;
        var pixels = fractional ? WaylandWindowState.Pixels(logical, scale)
            : new IntSize(Math.Min(destination.Width, limit) * bufferScale, Math.Min(destination.Height, limit) * bufferScale);
        return new(pixels, bufferScale, viewport ? destination : null);
    }
}

internal readonly record struct PopupPosition(int X, int Y, int Width, int Height, uint Anchor, uint Gravity,
    uint Adjust, int OffsetX, int OffsetY)
{
    internal static PopupPosition From(PopupOptions popup, Bounds parent)
    {
        var rect = new Bounds(popup.AnchorRect.Origin - parent.Origin, popup.AnchorRect.Size);
        int width = WaylandWindowState.Dimension(parent.Width), height = WaylandWindowState.Dimension(parent.Height);
        int x = Math.Clamp((int)rect.Left, 0, width - 1), y = Math.Clamp((int)rect.Top, 0, height - 1);
        int right = Math.Clamp((int)rect.Right, x + 1, width), bottom = Math.Clamp((int)rect.Bottom, y + 1, height);
        // Both Gpx enums follow the xdg_positioner enum values, including the corner ordering.
        return new(x, y, right - x, bottom - y, (uint)popup.Anchor, (uint)popup.Gravity,
            (uint)popup.ConstraintAdjustment & 63, (int)popup.Offset.X, (int)popup.Offset.Y);
    }
}

internal sealed class WaylandChildren<T> where T : class
{
    readonly List<(T Child, bool Modal)> _children = [];
    internal bool Blocked => _children.Exists(entry => entry.Modal);
    internal void Add(T child, bool modal) => _children.Add((child, modal));
    internal void Remove(T child) => _children.RemoveAll(entry => ReferenceEquals(entry.Child, child));

    internal void CloseAll(Action<T> close)
    {
        // Nested popups must be dismissed topmost first. Close invokes Remove.
        foreach (var entry in _children.ToArray().Reverse()) close(entry.Child);
    }
}
