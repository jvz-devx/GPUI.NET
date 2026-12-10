// Static unmanaged wl_interface + wl_message descriptor registry (AOT-safe, initialized once via NativeMemory.AllocZeroed).
// Matches official Wayland core (wayland.xml) and wayland-protocols XML specifications for every protocol Gpx binds.
// Portable (no native library calls) so table integrity tests run on both macOS and Linux.
using System.Runtime.InteropServices;
using System.Text;

namespace Gpx.Platform.Linux.Wayland.Interop;

/// <summary>Static unmanaged <see cref="WlInterface"/> descriptors required by <c>libwayland-client</c>.</summary>
internal static unsafe class WaylandInterfaces
{
    // Not a record struct: the synthesized PrintMembers would format the pointer-typed Interface property, and Native AOT's
    // compiler (ILC 11.0.0) crashes on that method, which fails every linux-x64 AOT publish.
    public readonly struct InterfaceEntry(string name, nint pointer)
    {
        public string Name { get; } = name;
        public nint Pointer { get; } = pointer;
        public WlInterface* Interface => (WlInterface*)Pointer;
    }

    // Every descriptor is allocated here, before the static constructor fills them in, so any message can point at any
    // interface. Each Init call in the constructor registers its interface in All, in call order.

    // Core Wayland (wayland.xml)
    public static readonly WlInterface* WlDisplay = AllocInterface();
    public static readonly WlInterface* WlRegistry = AllocInterface();
    public static readonly WlInterface* WlCallback = AllocInterface();
    public static readonly WlInterface* WlCompositor = AllocInterface();
    public static readonly WlInterface* WlShmPool = AllocInterface();
    public static readonly WlInterface* WlShm = AllocInterface();
    public static readonly WlInterface* WlBuffer = AllocInterface();
    public static readonly WlInterface* WlSurface = AllocInterface();
    public static readonly WlInterface* WlRegion = AllocInterface();
    public static readonly WlInterface* WlSeat = AllocInterface();
    public static readonly WlInterface* WlPointer = AllocInterface();
    public static readonly WlInterface* WlKeyboard = AllocInterface();
    public static readonly WlInterface* WlTouch = AllocInterface();
    public static readonly WlInterface* WlOutput = AllocInterface();
    public static readonly WlInterface* WlDataDeviceManager = AllocInterface();
    public static readonly WlInterface* WlDataDevice = AllocInterface();
    public static readonly WlInterface* WlDataSource = AllocInterface();
    public static readonly WlInterface* WlDataOffer = AllocInterface();

    // XDG Shell & Dialogs
    public static readonly WlInterface* XdgWmBase = AllocInterface();
    public static readonly WlInterface* XdgPositioner = AllocInterface();
    public static readonly WlInterface* XdgSurface = AllocInterface();
    public static readonly WlInterface* XdgToplevel = AllocInterface();
    public static readonly WlInterface* XdgPopup = AllocInterface();
    public static readonly WlInterface* XdgWmDialogV1 = AllocInterface();
    public static readonly WlInterface* XdgDialogV1 = AllocInterface();

    // Extensions
    public static readonly WlInterface* WpFractionalScaleManagerV1 = AllocInterface();
    public static readonly WlInterface* WpFractionalScaleV1 = AllocInterface();
    public static readonly WlInterface* WpViewporter = AllocInterface();
    public static readonly WlInterface* WpViewport = AllocInterface();
    public static readonly WlInterface* ZwpTabletToolV2 = AllocInterface();
    public static readonly WlInterface* WpCursorShapeManagerV1 = AllocInterface();
    public static readonly WlInterface* WpCursorShapeDeviceV1 = AllocInterface();
    public static readonly WlInterface* ZxdgDecorationManagerV1 = AllocInterface();
    public static readonly WlInterface* ZxdgToplevelDecorationV1 = AllocInterface();
    public static readonly WlInterface* XdgActivationV1 = AllocInterface();
    public static readonly WlInterface* XdgActivationTokenV1 = AllocInterface();
    public static readonly WlInterface* ZxdgOutputManagerV1 = AllocInterface();
    public static readonly WlInterface* ZxdgOutputV1 = AllocInterface();
    public static readonly WlInterface* ZwpPrimarySelectionDeviceManagerV1 = AllocInterface();
    public static readonly WlInterface* ZwpPrimarySelectionDeviceV1 = AllocInterface();
    public static readonly WlInterface* ZwpPrimarySelectionSourceV1 = AllocInterface();
    public static readonly WlInterface* ZwpPrimarySelectionOfferV1 = AllocInterface();
    public static readonly WlInterface* ZwpTextInputManagerV3 = AllocInterface();
    public static readonly WlInterface* ZwpTextInputV3 = AllocInterface();

    static readonly List<InterfaceEntry> s_all = new(64);
    static readonly Dictionary<string, nint> s_byName = new(64, StringComparer.Ordinal);

    public static ReadOnlySpan<InterfaceEntry> All => CollectionsMarshal.AsSpan(s_all);

    public static WlInterface* FindByName(string name) =>
        s_byName.TryGetValue(name, out var ptr) ? (WlInterface*)ptr : null;

    static WaylandInterfaces()
    {
        // ---- Core Wayland (wayland.xml) ----
        Init(WlDisplay, "wl_display", 1,
            [Msg("sync", "n", [P(WlCallback)]), Msg("get_registry", "n", [P(WlRegistry)])],
            [Msg("error", "ous", [0, 0, 0]), Msg("delete_id", "u")]);

        // Untyped new_id expands to (name: u, interface: s, version: u, id: n)
        Init(WlRegistry, "wl_registry", 1, [Msg("bind", "usun", [0, 0, 0, 0])], [Msg("global", "usu"), Msg("global_remove", "u")]);
        Init(WlCallback, "wl_callback", 1, [], [Msg("done", "u")]);
        Init(WlCompositor, "wl_compositor", 6,
            [Msg("create_surface", "n", [P(WlSurface)]), Msg("create_region", "n", [P(WlRegion)])],
            []);
        Init(WlShmPool, "wl_shm_pool", 2,
            [Msg("create_buffer", "niiiiu", [P(WlBuffer), 0, 0, 0, 0, 0]), Msg("destroy", ""), Msg("resize", "i")],
            []);
        Init(WlShm, "wl_shm", 2, [Msg("create_pool", "nhi", [P(WlShmPool), 0, 0]), Msg("release", "2")], [Msg("format", "u")]);
        Init(WlBuffer, "wl_buffer", 1, [Msg("destroy", "")], [Msg("release", "")]);
        Init(WlSurface, "wl_surface", 6,
            [Msg("destroy", ""), Msg("attach", "?oii", [P(WlBuffer), 0, 0]), Msg("damage", "iiii"),
             Msg("frame", "n", [P(WlCallback)]), Msg("set_opaque_region", "?o", [P(WlRegion)]),
             Msg("set_input_region", "?o", [P(WlRegion)]), Msg("commit", ""), Msg("set_buffer_transform", "2i"),
             Msg("set_buffer_scale", "3i"), Msg("damage_buffer", "4iiii"), Msg("offset", "5ii")],
            [Msg("enter", "o", [P(WlOutput)]), Msg("leave", "o", [P(WlOutput)]), Msg("preferred_buffer_scale", "6i"),
             Msg("preferred_buffer_transform", "6u")]);
        Init(WlRegion, "wl_region", 1, [Msg("destroy", ""), Msg("add", "iiii"), Msg("subtract", "iiii")], []);
        Init(WlSeat, "wl_seat", 9,
            [Msg("get_pointer", "n", [P(WlPointer)]), Msg("get_keyboard", "n", [P(WlKeyboard)]),
             Msg("get_touch", "n", [P(WlTouch)]), Msg("release", "5")],
            [Msg("capabilities", "u"), Msg("name", "2s")]);
        Init(WlPointer, "wl_pointer", 9,
            [Msg("set_cursor", "u?oii", [0, P(WlSurface), 0, 0]), Msg("release", "3")],
            [Msg("enter", "uoff", [0, P(WlSurface), 0, 0]), Msg("leave", "uo", [0, P(WlSurface)]), Msg("motion", "uff"),
             Msg("button", "uuuu"), Msg("axis", "uuf"), Msg("frame", "5"), Msg("axis_source", "5u"), Msg("axis_stop", "5uu"),
             Msg("axis_discrete", "5ui"), Msg("axis_value120", "8ui"), Msg("axis_relative_direction", "9uu")]);
        Init(WlKeyboard, "wl_keyboard", 9,
            [Msg("release", "3")],
            [Msg("keymap", "uhu"), Msg("enter", "uoa", [0, P(WlSurface), 0]), Msg("leave", "uo", [0, P(WlSurface)]),
             Msg("key", "uuuu"), Msg("modifiers", "uuuuu"), Msg("repeat_info", "4ii")]);
        Init(WlTouch, "wl_touch", 9,
            [Msg("release", "3")],
            [Msg("down", "uuoiff", [0, 0, P(WlSurface), 0, 0, 0]), Msg("up", "uui"), Msg("motion", "uiff"), Msg("frame", ""),
             Msg("cancel", ""), Msg("shape", "6iff"), Msg("orientation", "6if")]);
        Init(WlOutput, "wl_output", 4,
            [Msg("release", "3")],
            [Msg("geometry", "iiiiissi"), Msg("mode", "uiii"), Msg("done", "2"), Msg("scale", "2i"), Msg("name", "4s"),
             Msg("description", "4s")]);
        Init(WlDataDeviceManager, "wl_data_device_manager", 3,
            [Msg("create_data_source", "n", [P(WlDataSource)]), Msg("get_data_device", "no", [P(WlDataDevice), P(WlSeat)])],
            []);
        Init(WlDataDevice, "wl_data_device", 3,
            [Msg("start_drag", "?oo?ou", [P(WlDataSource), P(WlSurface), P(WlSurface), 0]),
             Msg("set_selection", "?ou", [P(WlDataSource), 0]), Msg("release", "2")],
            [Msg("data_offer", "n", [P(WlDataOffer)]), Msg("enter", "uoff?o", [0, P(WlSurface), 0, 0, P(WlDataOffer)]),
             Msg("leave", ""), Msg("motion", "uff"), Msg("drop", ""), Msg("selection", "?o", [P(WlDataOffer)])]);
        Init(WlDataSource, "wl_data_source", 3,
            [Msg("offer", "s"), Msg("destroy", ""), Msg("set_actions", "3u")],
            [Msg("target", "?s"), Msg("send", "sh"), Msg("cancelled", ""), Msg("dnd_drop_performed", "3"), Msg("dnd_finished", "3"),
             Msg("action", "3u")]);
        Init(WlDataOffer, "wl_data_offer", 3,
            [Msg("accept", "u?s"), Msg("receive", "sh"), Msg("destroy", ""), Msg("finish", "3"), Msg("set_actions", "3uu")],
            [Msg("offer", "s"), Msg("source_actions", "3u"), Msg("action", "3u")]);

        // ---- XDG Shell & Dialogs ----
        Init(XdgWmBase, "xdg_wm_base", 6,
            [Msg("destroy", ""), Msg("create_positioner", "n", [P(XdgPositioner)]),
             Msg("get_xdg_surface", "no", [P(XdgSurface), P(WlSurface)]), Msg("pong", "u")],
            [Msg("ping", "u")]);
        Init(XdgPositioner, "xdg_positioner", 6,
            [Msg("destroy", ""), Msg("set_size", "ii"), Msg("set_anchor_rect", "iiii"), Msg("set_anchor", "u"),
             Msg("set_gravity", "u"), Msg("set_constraint_adjustment", "u"), Msg("set_offset", "ii"), Msg("set_reactive", "3"),
             Msg("set_parent_size", "3ii"), Msg("set_parent_configure", "3u")],
            []);
        Init(XdgSurface, "xdg_surface", 6,
            [Msg("destroy", ""), Msg("get_toplevel", "n", [P(XdgToplevel)]),
             Msg("get_popup", "n?oo", [P(XdgPopup), P(XdgSurface), P(XdgPositioner)]), Msg("set_window_geometry", "iiii"),
             Msg("ack_configure", "u")],
            [Msg("configure", "u")]);
        Init(XdgToplevel, "xdg_toplevel", 6,
            [Msg("destroy", ""), Msg("set_parent", "?o", [P(XdgToplevel)]), Msg("set_title", "s"), Msg("set_app_id", "s"),
             Msg("show_window_menu", "ouii", [P(WlSeat), 0, 0, 0]), Msg("move", "ou", [P(WlSeat), 0]),
             Msg("resize", "ouu", [P(WlSeat), 0, 0]), Msg("set_max_size", "ii"), Msg("set_min_size", "ii"),
             Msg("set_maximized", ""), Msg("unset_maximized", ""), Msg("set_fullscreen", "?o", [P(WlOutput)]),
             Msg("unset_fullscreen", ""), Msg("set_minimized", "")],
            [Msg("configure", "iia"), Msg("close", ""), Msg("configure_bounds", "4ii"), Msg("wm_capabilities", "5a")]);
        Init(XdgPopup, "xdg_popup", 6,
            [Msg("destroy", ""), Msg("grab", "ou", [P(WlSeat), 0]), Msg("reposition", "3ou", [P(XdgPositioner), 0])],
            [Msg("configure", "iiii"), Msg("popup_done", ""), Msg("repositioned", "3u")]);
        Init(XdgWmDialogV1, "xdg_wm_dialog_v1", 1,
            [Msg("destroy", ""), Msg("get_xdg_dialog", "no", [P(XdgDialogV1), P(XdgToplevel)])],
            []);
        Init(XdgDialogV1, "xdg_dialog_v1", 1, [Msg("destroy", ""), Msg("set_modal", ""), Msg("unset_modal", "")], []);

        // ---- Extensions ----
        Init(WpFractionalScaleManagerV1, "wp_fractional_scale_manager_v1", 1,
            [Msg("destroy", ""), Msg("get_fractional_scale", "no", [P(WpFractionalScaleV1), P(WlSurface)])],
            []);
        Init(WpFractionalScaleV1, "wp_fractional_scale_v1", 1, [Msg("destroy", "")], [Msg("preferred_scale", "u")]);
        Init(WpViewporter, "wp_viewporter", 1, [Msg("destroy", ""), Msg("get_viewport", "no", [P(WpViewport), P(WlSurface)])], []);
        Init(WpViewport, "wp_viewport", 1, [Msg("destroy", ""), Msg("set_source", "ffff"), Msg("set_destination", "ii")], []);
        Init(ZwpTabletToolV2, "zwp_tablet_tool_v2", 1, [], []);
        Init(WpCursorShapeManagerV1, "wp_cursor_shape_manager_v1", 1,
            [Msg("destroy", ""), Msg("get_pointer", "no", [P(WpCursorShapeDeviceV1), P(WlPointer)]),
             Msg("get_tablet_tool_v2", "no", [P(WpCursorShapeDeviceV1), P(ZwpTabletToolV2)])],
            []);
        Init(WpCursorShapeDeviceV1, "wp_cursor_shape_device_v1", 1, [Msg("destroy", ""), Msg("set_shape", "uu")], []);
        Init(ZxdgDecorationManagerV1, "zxdg_decoration_manager_v1", 1,
            [Msg("destroy", ""), Msg("get_toplevel_decoration", "no", [P(ZxdgToplevelDecorationV1), P(XdgToplevel)])],
            []);
        Init(ZxdgToplevelDecorationV1, "zxdg_toplevel_decoration_v1", 1,
            [Msg("destroy", ""), Msg("set_mode", "u"), Msg("unset_mode", "")],
            [Msg("configure", "u")]);
        Init(XdgActivationV1, "xdg_activation_v1", 1,
            [Msg("destroy", ""), Msg("get_activation_token", "n", [P(XdgActivationTokenV1)]),
             Msg("activate", "so", [0, P(WlSurface)])],
            []);
        Init(XdgActivationTokenV1, "xdg_activation_token_v1", 1,
            [Msg("set_serial", "uo", [0, P(WlSeat)]), Msg("set_app_id", "s"), Msg("set_surface", "o", [P(WlSurface)]),
             Msg("commit", ""), Msg("destroy", "")],
            [Msg("done", "s")]);
        Init(ZxdgOutputManagerV1, "zxdg_output_manager_v1", 3,
            [Msg("destroy", ""), Msg("get_xdg_output", "no", [P(ZxdgOutputV1), P(WlOutput)])],
            []);
        Init(ZxdgOutputV1, "zxdg_output_v1", 3,
            [Msg("destroy", "")],
            [Msg("logical_position", "ii"), Msg("logical_size", "ii"), Msg("done", ""), Msg("name", "2s"), Msg("description", "2s")]);
        Init(ZwpPrimarySelectionDeviceManagerV1, "zwp_primary_selection_device_manager_v1", 1,
            [Msg("create_source", "n", [P(ZwpPrimarySelectionSourceV1)]),
             Msg("get_device", "no", [P(ZwpPrimarySelectionDeviceV1), P(WlSeat)]), Msg("destroy", "")],
            []);
        Init(ZwpPrimarySelectionDeviceV1, "zwp_primary_selection_device_v1", 1,
            [Msg("set_selection", "?ou", [P(ZwpPrimarySelectionSourceV1), 0]), Msg("destroy", "")],
            [Msg("data_offer", "n", [P(ZwpPrimarySelectionOfferV1)]), Msg("selection", "?o", [P(ZwpPrimarySelectionOfferV1)])]);
        Init(ZwpPrimarySelectionSourceV1, "zwp_primary_selection_source_v1", 1,
            [Msg("offer", "s"), Msg("destroy", "")],
            [Msg("send", "sh"), Msg("cancelled", "")]);
        Init(ZwpPrimarySelectionOfferV1, "zwp_primary_selection_offer_v1", 1,
            [Msg("receive", "sh"), Msg("destroy", "")],
            [Msg("offer", "s")]);
        Init(ZwpTextInputManagerV3, "zwp_text_input_manager_v3", 1,
            [Msg("destroy", ""), Msg("get_text_input", "no", [P(ZwpTextInputV3), P(WlSeat)])],
            []);
        Init(ZwpTextInputV3, "zwp_text_input_v3", 1,
            [Msg("destroy", ""), Msg("enable", ""), Msg("disable", ""), Msg("set_surrounding_text", "sii"),
             Msg("set_text_change_cause", "u"), Msg("set_content_type", "uu"), Msg("set_cursor_rectangle", "iiii"),
             Msg("commit", "")],
            [Msg("enter", "o", [P(WlSurface)]), Msg("leave", "o", [P(WlSurface)]), Msg("preedit_string", "?sii"),
             Msg("commit_string", "?s"), Msg("delete_surrounding_text", "uu"), Msg("done", "u")]);
    }

    static nint P(WlInterface* iface) => (nint)iface;

    readonly record struct MsgSpec(string Name, string Signature, nint[] Types);

    static MsgSpec Msg(string name, string signature, nint[]? types = null)
    {
        int argCount = CountSignatureArgs(signature);
        // An omitted list means no object or new_id argument; those must name their interface (or an explicit 0 for any).
        if (types is null && signature.AsSpan().IndexOfAny('o', 'n') >= 0)
            throw new InvalidOperationException($"Wayland message '{name}' signature '{signature}' has object arguments but no type list.");
        var t = types ?? new nint[argCount];
        if (t.Length != argCount)
            throw new InvalidOperationException($"Wayland message '{name}' signature '{signature}' expects {argCount} type entries, got {t.Length}.");
        return new MsgSpec(name, signature, t);
    }

    /// <summary>Counts argument slots in a Wayland signature string (skipping leading version digits and '?' nullable markers).</summary>
    public static int CountSignatureArgs(string signature)
    {
        int i = 0;
        while (i < signature.Length && signature[i] >= '0' && signature[i] <= '9') i++;
        int count = 0;
        for (; i < signature.Length; i++)
        {
            char c = signature[i];
            if (c == '?') continue;
            if (c is 'i' or 'u' or 'f' or 's' or 'o' or 'n' or 'a' or 'h') count++;
            else throw new InvalidOperationException($"Invalid Wayland signature character '{c}' in '{signature}'.");
        }
        return count;
    }

    static WlInterface* AllocInterface() => (WlInterface*)NativeMemory.AllocZeroed((nuint)sizeof(WlInterface));

    static byte* AllocAsciiZ(string s)
    {
        int len = Encoding.UTF8.GetByteCount(s);
        byte* buf = (byte*)NativeMemory.AllocZeroed((nuint)(len + 1));
        Encoding.UTF8.GetBytes(s, new Span<byte>(buf, len));
        buf[len] = 0;
        return buf;
    }

    static WlMessage* AllocMessages(MsgSpec[] specs)
    {
        if (specs.Length == 0) return null;
        var arr = (WlMessage*)NativeMemory.AllocZeroed((nuint)specs.Length, (nuint)sizeof(WlMessage));
        for (int i = 0; i < specs.Length; i++)
        {
            arr[i].Name = AllocAsciiZ(specs[i].Name);
            arr[i].Signature = AllocAsciiZ(specs[i].Signature);
            int typeSlots = Math.Max(1, specs[i].Types.Length);
            var types = (WlInterface**)NativeMemory.AllocZeroed((nuint)typeSlots, (nuint)sizeof(nint));
            for (int j = 0; j < specs[i].Types.Length; j++)
                types[j] = (WlInterface*)specs[i].Types[j];
            arr[i].Types = types;
        }
        return arr;
    }

    static void Init(WlInterface* target, string name, int version, MsgSpec[] requests, MsgSpec[] events)
    {
        target->Name = AllocAsciiZ(name);
        target->Version = version;
        target->MethodCount = requests.Length;
        target->Methods = AllocMessages(requests);
        target->EventCount = events.Length;
        target->Events = AllocMessages(events);
        s_all.Add(new InterfaceEntry(name, (nint)target));
        s_byName.Add(name, (nint)target);
    }
}
