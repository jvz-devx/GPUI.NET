using Gpx.Platform.Linux.Interop;
using static Gpx.Platform.Linux.Interop.XOff;

namespace Gpx.Linux.Tests;

/// <summary>Compares the hand-written struct offsets with the C probe's output from the real headers on the test host.</summary>
static class AbiTests
{
    public static void Register(TestRegistry t) => t.Group("abi", t =>
    {
        var probe = Environment.GetEnvironmentVariable("GPX_LINUX_ABI_PROBE");
        if (!OperatingSystem.IsLinux() || string.IsNullOrEmpty(probe) || !File.Exists(probe))
        {
            t.Skip("offsets match the C probe", "needs Linux and GPX_LINUX_ABI_PROBE=<abi_probe output>");
            return;
        }
        t.Test("offsets match the C probe", () =>
        {
            var map = new Dictionary<string, int>();
            foreach (var line in File.ReadAllLines(probe))
            {
                var parts = line.Split(' ');
                if (parts.Length == 3 && parts[0] is "size" or "off") map.Add(parts[0] + " " + parts[1], int.Parse(parts[2]));
            }
            var bad = new List<string>();
            if (!OperatingSystem.IsLinux()) throw new PlatformNotSupportedException();
            var expected = Layout();
            foreach (var (name, value) in expected)
            {
                if (!map.TryGetValue(name, out var real)) bad.Add(name + ": missing in probe output");
                else if (real != value) bad.Add($"{name}: C# {value}, C {real}");
            }
            Assert.True(bad.Count == 0, string.Join("; ", bad));
            Assert.True(expected.Length >= 169, "checked fields: " + expected.Length);
        });
    });

    [SupportedOSPlatform("linux")]
    static unsafe (string Name, int Value)[] Layout()
    {
        Assert.Equal(XEvent_size, sizeof(XEvent));
        XI.XIEventMask mask = default;
        return
        [
            ("size XEvent", sizeof(XEvent)), ("off XAnyEvent.send_event", Any_send_event), ("off XAnyEvent.window", Any_window),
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
            ("off XSetWindowAttributes.override_redirect", SWA_override_redirect), ("off XWindowAttributes.override_redirect", WA_override_redirect),
            ("size FT_FaceRec", FT_FaceRec_size), ("off FT_FaceRec.face_flags", Face_face_flags), ("off FT_FaceRec.style_flags", Face_style_flags),
            ("off FT_FaceRec.family_name", Face_family_name), ("off FT_FaceRec.num_fixed_sizes", Face_num_fixed_sizes), ("off FT_FaceRec.available_sizes", Face_available_sizes),
            ("off FT_FaceRec.units_per_EM", Face_units_per_EM), ("off FT_FaceRec.ascender", Face_ascender), ("off FT_FaceRec.descender", Face_descender),
            ("off FT_FaceRec.height", Face_height), ("off FT_FaceRec.underline_position", Face_underline_position),
            ("off FT_FaceRec.underline_thickness", Face_underline_thickness), ("off FT_FaceRec.glyph", Face_glyph), ("off FT_FaceRec.size", Face_size),
            ("size FT_Bitmap_Size", FT_Bitmap_Size_size), ("off FT_Bitmap_Size.y_ppem", BitmapSize_y_ppem),
            ("off FT_GlyphSlotRec.advance", Slot_advance), ("off FT_GlyphSlotRec.bitmap", Slot_bitmap), ("off FT_GlyphSlotRec.bitmap_left", Slot_bitmap_left),
            ("off FT_GlyphSlotRec.bitmap_top", Slot_bitmap_top), ("size FT_Bitmap", FT_Bitmap_size), ("off FT_Bitmap.pitch", Bitmap_pitch),
            ("off FT_Bitmap.buffer", Bitmap_buffer), ("off FT_Bitmap.pixel_mode", Bitmap_pixel_mode), ("off TT_OS2.sxHeight", OS2_sxHeight), ("off TT_OS2.sCapHeight", OS2_sCapHeight),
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
            ("size XIEventMask", sizeof(XI.XIEventMask)), ("off XIEventMask.mask_len", (int)((byte*)&mask.mask_len - (byte*)&mask)),
            ("off XIEventMask.mask", (int)((byte*)&mask.mask - (byte*)&mask)),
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
}
