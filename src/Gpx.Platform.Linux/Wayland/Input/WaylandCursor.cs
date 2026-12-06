using System.Runtime.Versioning;
using Gpx.Platform.Linux.Interop;
using Gpx.Platform.Linux.Wayland.Core;
using Gpx.Platform.Linux.Wayland.Interop;
using static Gpx.Platform.Linux.Wayland.Interop.WlArgument;

namespace Gpx.Platform.Linux.Wayland.Input;

internal sealed record WaylandCursorShape(uint Shape, params string[] Names)
{
    static readonly WaylandCursorShape[] Styles = [
        new(1, "default", "left_ptr"), new(9, "text", "xterm"), new(4, "pointer", "hand2"),
        new(17, "grabbing", "closedhand"), new(16, "grab", "openhand"),
        new(26, "ew-resize", "sb_h_double_arrow"), new(27, "ns-resize", "sb_v_double_arrow"),
        new(15, "not-allowed", "crossed_circle"), new(8, "crosshair", "cross"),
        new(25, "w-resize", "left_side"), new(18, "e-resize", "right_side"),
        new(19, "n-resize", "top_side"), new(22, "s-resize", "bottom_side"),
        new(29, "nwse-resize", "size_fdiag"), new(28, "nesw-resize", "size_bdiag"),
        new(30, "col-resize", "split_h"), new(31, "row-resize", "split_v"),
        new(10, "vertical-text", "xterm"), new(11, "alias", "dnd-link"),
        new(12, "copy", "dnd-copy"), new(2, "context-menu", "left_ptr")
    ];
    internal static WaylandCursorShape For(CursorStyle style) => (uint)style < Styles.Length ? Styles[(int)style] : Styles[0];
}

[SupportedOSPlatform("linux")]
internal sealed unsafe class WaylandCursor(WaylandGlobals globals, WaylandProxy pointer) : IDisposable
{
    readonly WaylandProxy? _device = globals.CursorShapeManager?.MarshalNewObject(WpCursorShapeManagerV1Op.GetPointer,
        WaylandInterfaces.WpCursorShapeDeviceV1, [FromNewId(0), FromObject(pointer.Handle)]);
    readonly Dictionary<int, nint> _themes = new();
    WaylandProxy? _surface;

    internal bool Apply(uint serial, CursorStyle? style, float scaleFactor)
    {
        if (style is null)
        {
            pointer.MarshalVoid(WlPointerOp.SetCursor, [FromUInt(serial), FromObject(0), FromInt(0), FromInt(0)]);
            return true;
        }
        var shape = WaylandCursorShape.For(style.Value);
        if (_device is not null)
        {
            _device.MarshalVoid(WpCursorShapeDeviceV1Op.SetShape, [FromUInt(serial), FromUInt(shape.Shape)]);
            return true;
        }
        if (!WaylandNative.IsCursorAvailable || globals.Shm is not {} shm || globals.Compositor is not {} compositor) return false;
        _surface ??= compositor.MarshalNewObject(WlCompositorOp.CreateSurface, WaylandInterfaces.WlSurface);
        var scale = _surface.Version >= 3 ? Math.Clamp((int)Math.Ceiling(scaleFactor), 1, 16) : 1;
        if (!_themes.TryGetValue(scale, out var theme))
        {
            int size = int.TryParse(Environment.GetEnvironmentVariable("XCURSOR_SIZE"), out int n) && n > 0 ? Math.Min(n, 256) : 24;
            fixed (byte* name = Environment.GetEnvironmentVariable("XCURSOR_THEME") is {} t ? new Utf8Z(t).Bytes : null)
                theme = WaylandNative.wl_cursor_theme_load(name, size * scale, shm.Handle);
            if (theme == 0) return false;
            _themes.Add(scale, theme);
        }
        foreach (var name in shape.Names.Append("left_ptr"))
        {
            WlCursor* cursor;
            fixed (byte* p = new Utf8Z(name).Bytes) cursor = WaylandNative.wl_cursor_theme_get_cursor(theme, p);
            if (cursor == null || cursor->ImageCount == 0) continue;
            var img = cursor->Images[0];
            var buffer = WaylandNative.wl_cursor_image_get_buffer(img);
            if (buffer == 0) continue;
            pointer.MarshalVoid(WlPointerOp.SetCursor, [FromUInt(serial), FromObject(_surface.Handle),
                FromInt((int)img->HotspotX / scale), FromInt((int)img->HotspotY / scale)]);
            if (_surface.Version >= 3) _surface.MarshalVoid(WlSurfaceOp.SetBufferScale, [FromInt(scale)]);
            _surface.MarshalVoid(WlSurfaceOp.Attach, [FromObject(buffer), FromInt(0), FromInt(0)]);
            _surface.MarshalVoid(WlSurfaceOp.Damage, [FromInt(0), FromInt(0), FromInt(int.MaxValue), FromInt(int.MaxValue)]);
            _surface.MarshalVoid(WlSurfaceOp.Commit);
            return true;
        }
        return false;
    }

    public void Dispose()
    {
        _device?.MarshalDestroy(WpCursorShapeDeviceV1Op.Destroy);
        _surface?.MarshalDestroy(WlSurfaceOp.Destroy);
        foreach (var theme in _themes.Values) WaylandNative.wl_cursor_theme_destroy(theme);
        _themes.Clear();
    }
}
