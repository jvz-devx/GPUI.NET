// Raw XEvent reader. XEvent is a 192-byte union on LP64; we read the fields we use at offsets verified against the
// Xlib LP64 layout. The ABI test compares them when external probe output is supplied.
using System.Runtime.InteropServices;

namespace Gpx.Platform.Linux.Interop;

[StructLayout(LayoutKind.Sequential, Size = 192)]
internal unsafe struct XEvent
{
    fixed byte _data[192];
    internal const int KeyPress = 2, ButtonPress = 4, ClientMessageType = 33;
    internal const int DeviceButtonPress = 4; // XInput2

    internal static XEvent ClientMessage(nint window, nint type, nint first, nint second, nint third, nint fourth)
    {
        XEvent ev = default;
        ev.SetI32(XOff.Any_type, ClientMessageType);
        ev.SetPtr(XOff.Any_window, window);
        ev.SetPtr(XOff.Client_message_type, type);
        ev.SetI32(XOff.Client_format, 32);
        ev.SetPtr(XOff.Client_data, first);
        ev.SetPtr(XOff.Client_data + 8, second);
        ev.SetPtr(XOff.Client_data + 16, third);
        ev.SetPtr(XOff.Client_data + 24, fourth);
        return ev;
    }

    public int Type { get { fixed (byte* p = _data) return *(int*)p; } }
    public bool SendEvent { get { fixed (byte* p = _data) return *(int*)(p + XOff.Any_send_event) != 0; } }
    public nint Window { get { fixed (byte* p = _data) return *(nint*)(p + XOff.Any_window); } }
    public int I32(int off) { fixed (byte* p = _data) return *(int*)(p + off); }
    public uint U32(int off) { fixed (byte* p = _data) return *(uint*)(p + off); }
    public nint Ptr(int off) { fixed (byte* p = _data) return *(nint*)(p + off); }
    public void SetI32(int off, int v) { fixed (byte* p = _data) *(int*)(p + off) = v; }
    public void SetPtr(int off, nint v) { fixed (byte* p = _data) *(nint*)(p + off) = v; }
}

/// <summary>Byte offsets into Xlib structs on x86_64 (LP64). Names use Struct_field.</summary>
internal static class XOff
{
    public const int XEvent_size = 192;
    public const int Any_type = 0, Any_serial = 8, Any_send_event = 16, Any_display = 24, Any_window = 32;
    // XKeyEvent / XButtonEvent / XMotionEvent share the head layout.
    public const int Key_root = 40, Key_subwindow = 48, Key_time = 56, Key_x = 64, Key_y = 68, Key_x_root = 72, Key_state = 80, Key_keycode = 84, Key_same_screen = 88;
    public const int Button_time = 56, Button_x = 64, Button_y = 68, Button_state = 80, Button_button = 84;
    public const int Motion_x = 64, Motion_y = 68, Motion_state = 80;
    public const int Crossing_x = 64, Crossing_y = 68, Crossing_mode = 80, Crossing_state = 96;
    public const int Focus_window = 32, Focus_mode = 40, Focus_detail = 44;
    public const int Expose_window = 32, Expose_x = 40, Expose_width = 48, Expose_count = 56;
    public const int Configure_event = 32, Configure_window = 40, Configure_x = 48, Configure_y = 52, Configure_width = 56, Configure_height = 60;
    public const int Client_window = 32, Client_message_type = 40, Client_format = 48, Client_data = 56;
    public const int SelReq_owner = 32, SelReq_requestor = 40, SelReq_selection = 48, SelReq_target = 56, SelReq_property = 64, SelReq_time = 72;
    public const int XSelectionEvent_size = 72;
    public const int Sel_requestor = 32, Sel_selection = 40, Sel_target = 48, Sel_property = 56, Sel_time = 64;
    public const int Property_window = 32, Property_atom = 40, Property_state = 56;
    public const int XImage_width = 0, XImage_height = 4, XImage_format = 12, XImage_data = 16, XImage_byte_order = 24, XImage_depth = 40,
        XImage_bytes_per_line = 44, XImage_bits_per_pixel = 48, XImage_red_mask = 56, XImage_blue_mask = 72;
    public const int XSetWindowAttributes_size = 112, SWA_background_pixel = 8, SWA_event_mask = 72, SWA_colormap = 96;
    public const int SWA_override_redirect = 88, WA_override_redirect = 120;
    public const int XSizeHints_size = 80, SizeHints_flags = 0, SizeHints_min_width = 24, SizeHints_min_height = 28, SizeHints_max_width = 32, SizeHints_max_height = 36;
    public const int XWindowAttributes_size = 136, WA_width = 8, WA_height = 12, WA_depth = 20, WA_visual = 24, WA_map_state = 92;
    // FreeType (freetype 2.14 headers)
    public const int FT_FaceRec_size = 248, Face_num_faces = 0, Face_face_flags = 16, Face_style_flags = 24, Face_num_glyphs = 32, Face_family_name = 40,
        Face_style_name = 48, Face_num_fixed_sizes = 56, Face_available_sizes = 64, Face_units_per_EM = 136, Face_ascender = 138, Face_descender = 140,
        Face_height = 142, Face_underline_position = 148, Face_underline_thickness = 150, Face_glyph = 152, Face_size = 160;
    public const int FT_Bitmap_Size_size = 32, BitmapSize_height = 0, BitmapSize_width = 2, BitmapSize_size = 8, BitmapSize_x_ppem = 16, BitmapSize_y_ppem = 24;
    public const int Slot_metrics = 48, Slot_advance = 128, Slot_format = 144, Slot_bitmap = 152, Slot_bitmap_left = 192, Slot_bitmap_top = 196;
    public const int FT_Bitmap_size = 40, Bitmap_rows = 0, Bitmap_width = 4, Bitmap_pitch = 8, Bitmap_buffer = 16, Bitmap_num_grays = 24, Bitmap_pixel_mode = 26;
    public const int SizeRec_metrics = 24, SizeMetrics_x_ppem = 0, SizeMetrics_y_ppem = 2, SizeMetrics_x_scale = 8, SizeMetrics_ascender = 24;
    public const int OS2_version = 0, OS2_sxHeight = 120, OS2_sCapHeight = 122;
    // ---- XInput2 (XInput2.h), generic event cookie (Xlib.h), RandR 1.5 (Xrandr.h)
    public const int Cookie_extension = 32, Cookie_evtype = 36, Cookie_data = 48, XGenericEventCookie_size = 56;
    public const int XIDev_time = 40, XIDev_deviceid = 48, XIDev_sourceid = 52, XIDev_detail = 56, XIDev_event = 72, XIDev_root_x = 88, XIDev_root_y = 96,
        XIDev_event_x = 104, XIDev_event_y = 112, XIDev_flags = 120, XIDev_buttons = 128, XIDev_valuators = 144, XIDev_mods = 168, XIDeviceEvent_size = 200;
    public const int XIButtonState_mask_len = 0, XIButtonState_mask = 8, XIValuatorState_mask_len = 0, XIValuatorState_mask = 8, XIValuatorState_values = 16;
    public const int XIModifierState_effective = 12;
    public const int XIEnter_sourceid = 52, XIEnter_event = 72, XIEnter_event_x = 104, XIEnter_event_y = 112, XIEnter_mode = 120, XIEnter_buttons = 136,
        XIEnter_mods = 152, XIEnterEvent_size = 184;
    public const int XIDeviceInfo_size = 40, XIInfo_deviceid = 0, XIInfo_name = 8, XIInfo_use = 16, XIInfo_attachment = 20, XIInfo_enabled = 24,
        XIInfo_num_classes = 28, XIInfo_classes = 32;
    public const int XIAnyClass_type = 0, XIAnyClass_sourceid = 4;
    public const int XIScrollClassInfo_size = 32, XIScroll_number = 8, XIScroll_scroll_type = 12, XIScroll_increment = 16, XIScroll_flags = 24;
    public const int XIValuatorClassInfo_size = 56, XIValuator_number = 8, XIValuator_label = 16, XIValuator_min = 24, XIValuator_max = 32;
    public const int XRRMonitorInfo_size = 56, RRMon_name = 0, RRMon_primary = 8, RRMon_automatic = 12, RRMon_noutput = 16, RRMon_x = 20, RRMon_y = 24,
        RRMon_width = 28, RRMon_height = 32, RRMon_mwidth = 36, RRMon_mheight = 40, RRMon_outputs = 48;
    public const int RRRes_ncrtc = 16, RRRes_crtcs = 24, RRRes_noutput = 32, RRRes_outputs = 40, RRRes_nmode = 48, RRRes_modes = 56;
    public const int XRRModeInfo_size = 80, RRMode_id = 0, RRMode_width = 8, RRMode_height = 12, RRMode_dotClock = 16, RRMode_hTotal = 32, RRMode_vTotal = 48,
        RRMode_modeFlags = 72;
    public const int RROut_crtc = 8, RROut_name = 16, RROut_mm_width = 32, RROut_mm_height = 40, RROut_connection = 48;
    public const int RRCrtc_x = 8, RRCrtc_y = 12, RRCrtc_width = 16, RRCrtc_height = 20, RRCrtc_mode = 24;
}
