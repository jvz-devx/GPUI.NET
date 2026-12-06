// Raw XEvent reader (agent L). XEvent is a 192-byte union on LP64; we read the fields we use at offsets verified against the
// real Xlib headers on a Linux headless host (results/linux/abi-probe.txt, checked again at runtime by tests/Gpx.Linux.Tests abi/*).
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

/// <summary>Byte offsets into Xlib structs (x86_64 / LP64). Names are Struct_field. Source of truth: scripts/linux/abi_probe.c output.</summary>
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
    public const int SWA_override_redirect = 88, WA_override_redirect = 120; // lane L6 (WC3)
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
    // ---- agent L2: XInput2 (XInput2.h), generic event cookie (Xlib.h), RandR 1.5 (Xrandr.h)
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

    /// <summary>(probe name, value) pairs compared against the probe output by the abi tests.</summary>
    public static readonly (string Name, int Value)[] Checked =
    [
        ("size XEvent", XEvent_size), ("off XAnyEvent.send_event", Any_send_event), ("off XAnyEvent.window", Any_window),
        ("off XKeyEvent.x", Key_x), ("off XKeyEvent.y", Key_y), ("off XKeyEvent.state", Key_state), ("off XKeyEvent.keycode", Key_keycode),
        ("off XKeyEvent.time", Key_time), ("off XButtonEvent.button", Button_button), ("off XButtonEvent.state", Button_state), ("off XButtonEvent.time", Button_time),
        ("off XMotionEvent.x", Motion_x), ("off XMotionEvent.state", Motion_state), ("off XCrossingEvent.x", Crossing_x), ("off XCrossingEvent.state", Crossing_state),
        ("off XFocusChangeEvent.mode", Focus_mode), ("off XFocusChangeEvent.detail", Focus_detail), ("off XExposeEvent.count", Expose_count),
        ("off XConfigureEvent.window", Configure_window), ("off XConfigureEvent.width", Configure_width), ("off XConfigureEvent.height", Configure_height),
        ("off XClientMessageEvent.message_type", Client_message_type), ("off XClientMessageEvent.format", Client_format), ("off XClientMessageEvent.data", Client_data),
        ("off XSelectionRequestEvent.requestor", SelReq_requestor), ("off XSelectionRequestEvent.selection", SelReq_selection),
        ("off XSelectionRequestEvent.target", SelReq_target), ("off XSelectionRequestEvent.property", SelReq_property), ("off XSelectionRequestEvent.time", SelReq_time),
        ("size XSelectionEvent", XSelectionEvent_size), ("off XSelectionEvent.property", Sel_property), ("off XSelectionEvent.time", Sel_time),
        ("off XPropertyEvent.atom", Property_atom), ("off XPropertyEvent.state", Property_state),
        ("off XImage.data", XImage_data), ("off XImage.bytes_per_line", XImage_bytes_per_line), ("off XImage.bits_per_pixel", XImage_bits_per_pixel),
        ("off XImage.byte_order", XImage_byte_order), ("off XImage.depth", XImage_depth), ("off XImage.red_mask", XImage_red_mask), ("off XImage.blue_mask", XImage_blue_mask),
        ("size XSetWindowAttributes", XSetWindowAttributes_size), ("off XSetWindowAttributes.background_pixel", SWA_background_pixel),
        ("off XSetWindowAttributes.event_mask", SWA_event_mask), ("size XSizeHints", XSizeHints_size), ("off XSizeHints.min_width", SizeHints_min_width),
        ("off XSizeHints.max_width", SizeHints_max_width), ("size XWindowAttributes", XWindowAttributes_size), ("off XWindowAttributes.width", WA_width),
        ("off XWindowAttributes.map_state", WA_map_state),
        ("off XSetWindowAttributes.override_redirect", SWA_override_redirect), ("off XWindowAttributes.override_redirect", WA_override_redirect), // lane L6
        ("size FT_FaceRec", FT_FaceRec_size), ("off FT_FaceRec.face_flags", Face_face_flags), ("off FT_FaceRec.style_flags", Face_style_flags),
        ("off FT_FaceRec.family_name", Face_family_name), ("off FT_FaceRec.num_fixed_sizes", Face_num_fixed_sizes), ("off FT_FaceRec.available_sizes", Face_available_sizes),
        ("off FT_FaceRec.units_per_EM", Face_units_per_EM), ("off FT_FaceRec.ascender", Face_ascender), ("off FT_FaceRec.descender", Face_descender),
        ("off FT_FaceRec.height", Face_height), ("off FT_FaceRec.underline_position", Face_underline_position),
        ("off FT_FaceRec.underline_thickness", Face_underline_thickness), ("off FT_FaceRec.glyph", Face_glyph), ("off FT_FaceRec.size", Face_size),
        ("size FT_Bitmap_Size", FT_Bitmap_Size_size), ("off FT_Bitmap_Size.y_ppem", BitmapSize_y_ppem),
        ("off FT_GlyphSlotRec.advance", Slot_advance), ("off FT_GlyphSlotRec.bitmap", Slot_bitmap), ("off FT_GlyphSlotRec.bitmap_left", Slot_bitmap_left),
        ("off FT_GlyphSlotRec.bitmap_top", Slot_bitmap_top), ("size FT_Bitmap", FT_Bitmap_size), ("off FT_Bitmap.pitch", Bitmap_pitch),
        ("off FT_Bitmap.buffer", Bitmap_buffer), ("off FT_Bitmap.pixel_mode", Bitmap_pixel_mode), ("off TT_OS2.sxHeight", OS2_sxHeight), ("off TT_OS2.sCapHeight", OS2_sCapHeight),
        // agent L2
        ("size XGenericEventCookie", XGenericEventCookie_size), ("off XGenericEventCookie.extension", Cookie_extension), ("off XGenericEventCookie.evtype", Cookie_evtype),
        ("off XGenericEventCookie.data", Cookie_data),
        ("size XIDeviceEvent", XIDeviceEvent_size), ("off XIDeviceEvent.time", XIDev_time), ("off XIDeviceEvent.deviceid", XIDev_deviceid), ("off XIDeviceEvent.sourceid", XIDev_sourceid),
        ("off XIDeviceEvent.detail", XIDev_detail), ("off XIDeviceEvent.event", XIDev_event), ("off XIDeviceEvent.root_x", XIDev_root_x), ("off XIDeviceEvent.root_y", XIDev_root_y),
        ("off XIDeviceEvent.event_x", XIDev_event_x), ("off XIDeviceEvent.event_y", XIDev_event_y), ("off XIDeviceEvent.flags", XIDev_flags),
        ("off XIDeviceEvent.buttons", XIDev_buttons), ("off XIDeviceEvent.valuators", XIDev_valuators), ("off XIDeviceEvent.mods", XIDev_mods),
        ("off XIButtonState.mask_len", XIButtonState_mask_len), ("off XIButtonState.mask", XIButtonState_mask), ("off XIValuatorState.mask_len", XIValuatorState_mask_len),
        ("off XIValuatorState.mask", XIValuatorState_mask), ("off XIValuatorState.values", XIValuatorState_values), ("off XIModifierState.effective", XIModifierState_effective),
        ("size XIEnterEvent", XIEnterEvent_size), ("off XIEnterEvent.sourceid", XIEnter_sourceid), ("off XIEnterEvent.event", XIEnter_event),
        ("off XIEnterEvent.event_x", XIEnter_event_x), ("off XIEnterEvent.event_y", XIEnter_event_y), ("off XIEnterEvent.mode", XIEnter_mode),
        ("off XIEnterEvent.buttons", XIEnter_buttons), ("off XIEnterEvent.mods", XIEnter_mods),
        ("size XIDeviceInfo", XIDeviceInfo_size), ("off XIDeviceInfo.deviceid", XIInfo_deviceid), ("off XIDeviceInfo.name", XIInfo_name), ("off XIDeviceInfo.use", XIInfo_use),
        ("off XIDeviceInfo.attachment", XIInfo_attachment), ("off XIDeviceInfo.enabled", XIInfo_enabled), ("off XIDeviceInfo.num_classes", XIInfo_num_classes),
        ("off XIDeviceInfo.classes", XIInfo_classes), ("off XIAnyClassInfo.type", XIAnyClass_type), ("off XIAnyClassInfo.sourceid", XIAnyClass_sourceid),
        ("size XIScrollClassInfo", XIScrollClassInfo_size), ("off XIScrollClassInfo.number", XIScroll_number), ("off XIScrollClassInfo.scroll_type", XIScroll_scroll_type),
        ("off XIScrollClassInfo.increment", XIScroll_increment), ("off XIScrollClassInfo.flags", XIScroll_flags),
        ("size XIValuatorClassInfo", XIValuatorClassInfo_size), ("off XIValuatorClassInfo.number", XIValuator_number), ("off XIValuatorClassInfo.label", XIValuator_label),
        ("off XIValuatorClassInfo.min", XIValuator_min), ("off XIValuatorClassInfo.max", XIValuator_max),
        ("size XIEventMask", 16), ("off XIEventMask.mask_len", 4), ("off XIEventMask.mask", 8),
        ("size XRRMonitorInfo", XRRMonitorInfo_size), ("off XRRMonitorInfo.name", RRMon_name), ("off XRRMonitorInfo.primary", RRMon_primary),
        ("off XRRMonitorInfo.automatic", RRMon_automatic), ("off XRRMonitorInfo.noutput", RRMon_noutput), ("off XRRMonitorInfo.x", RRMon_x), ("off XRRMonitorInfo.y", RRMon_y),
        ("off XRRMonitorInfo.width", RRMon_width), ("off XRRMonitorInfo.height", RRMon_height), ("off XRRMonitorInfo.mwidth", RRMon_mwidth),
        ("off XRRMonitorInfo.mheight", RRMon_mheight), ("off XRRMonitorInfo.outputs", RRMon_outputs),
        ("off XRRScreenResources.ncrtc", RRRes_ncrtc), ("off XRRScreenResources.crtcs", RRRes_crtcs), ("off XRRScreenResources.noutput", RRRes_noutput),
        ("off XRRScreenResources.outputs", RRRes_outputs), ("off XRRScreenResources.nmode", RRRes_nmode), ("off XRRScreenResources.modes", RRRes_modes),
        ("size XRRModeInfo", XRRModeInfo_size), ("off XRRModeInfo.id", RRMode_id), ("off XRRModeInfo.width", RRMode_width), ("off XRRModeInfo.height", RRMode_height),
        ("off XRRModeInfo.dotClock", RRMode_dotClock), ("off XRRModeInfo.hTotal", RRMode_hTotal), ("off XRRModeInfo.vTotal", RRMode_vTotal),
        ("off XRRModeInfo.modeFlags", RRMode_modeFlags),
        ("off XRROutputInfo.crtc", RROut_crtc), ("off XRROutputInfo.name", RROut_name), ("off XRROutputInfo.mm_width", RROut_mm_width),
        ("off XRROutputInfo.mm_height", RROut_mm_height), ("off XRROutputInfo.connection", RROut_connection),
        ("off XRRCrtcInfo.x", RRCrtc_x), ("off XRRCrtcInfo.y", RRCrtc_y), ("off XRRCrtcInfo.width", RRCrtc_width), ("off XRRCrtcInfo.height", RRCrtc_height),
        ("off XRRCrtcInfo.mode", RRCrtc_mode),
    ];
}
