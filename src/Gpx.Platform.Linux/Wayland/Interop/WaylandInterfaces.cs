// Static unmanaged wl_interface + wl_message descriptor registry (AOT-safe, initialized once via NativeMemory.AllocZeroed).
// Matches official Wayland core (wayland.xml) and wayland-protocols XML specifications for all WL1/WL2/WL3 protocols.
// Portable (no native library calls) so table integrity tests run on both macOS and Linux.
using System.Runtime.InteropServices;
using System.Text;

namespace Gpx.Platform.Linux.Wayland.Interop;

/// <summary>Static unmanaged <see cref="WlInterface"/> descriptors required by <c>libwayland-client</c>.</summary>
internal static unsafe class WaylandInterfaces
{
    public readonly struct InterfaceEntry
    {
        public string Name { get; }
        public nint Pointer { get; }
        public WlInterface* Interface => (WlInterface*)Pointer;

        public InterfaceEntry(string name, nint pointer)
        {
            Name = name;
            Pointer = pointer;
        }
    }

    // Core Wayland (wayland.xml)
    public static readonly WlInterface* WlDisplay;
    public static readonly WlInterface* WlRegistry;
    public static readonly WlInterface* WlCallback;
    public static readonly WlInterface* WlCompositor;
    public static readonly WlInterface* WlShmPool;
    public static readonly WlInterface* WlShm;
    public static readonly WlInterface* WlBuffer;
    public static readonly WlInterface* WlSurface;
    public static readonly WlInterface* WlRegion;
    public static readonly WlInterface* WlSeat;
    public static readonly WlInterface* WlPointer;
    public static readonly WlInterface* WlKeyboard;
    public static readonly WlInterface* WlTouch;
    public static readonly WlInterface* WlOutput;
    public static readonly WlInterface* WlDataDeviceManager;
    public static readonly WlInterface* WlDataDevice;
    public static readonly WlInterface* WlDataSource;
    public static readonly WlInterface* WlDataOffer;

    // XDG Shell & Dialogs
    public static readonly WlInterface* XdgWmBase;
    public static readonly WlInterface* XdgPositioner;
    public static readonly WlInterface* XdgSurface;
    public static readonly WlInterface* XdgToplevel;
    public static readonly WlInterface* XdgPopup;
    public static readonly WlInterface* XdgWmDialogV1;
    public static readonly WlInterface* XdgDialogV1;

    // Extensions
    public static readonly WlInterface* WpFractionalScaleManagerV1;
    public static readonly WlInterface* WpFractionalScaleV1;
    public static readonly WlInterface* WpViewporter;
    public static readonly WlInterface* WpViewport;
    public static readonly WlInterface* ZwpTabletToolV2;
    public static readonly WlInterface* WpCursorShapeManagerV1;
    public static readonly WlInterface* WpCursorShapeDeviceV1;
    public static readonly WlInterface* ZxdgDecorationManagerV1;
    public static readonly WlInterface* ZxdgToplevelDecorationV1;
    public static readonly WlInterface* XdgActivationV1;
    public static readonly WlInterface* XdgActivationTokenV1;
    public static readonly WlInterface* ZxdgOutputManagerV1;
    public static readonly WlInterface* ZxdgOutputV1;
    public static readonly WlInterface* ZwpPrimarySelectionDeviceManagerV1;
    public static readonly WlInterface* ZwpPrimarySelectionDeviceV1;
    public static readonly WlInterface* ZwpPrimarySelectionSourceV1;
    public static readonly WlInterface* ZwpPrimarySelectionOfferV1;
    public static readonly WlInterface* ZwpTextInputManagerV3;
    public static readonly WlInterface* ZwpTextInputV3;

    static readonly InterfaceEntry[] s_all;
    static readonly Dictionary<string, nint> s_byName;

    public static ReadOnlySpan<InterfaceEntry> All => s_all;

    public static WlInterface* FindByName(string name) =>
        s_byName.TryGetValue(name, out var ptr) ? (WlInterface*)ptr : null;

    static WaylandInterfaces()
    {
        // Phase 1: allocate all WlInterface structs first so cross-references are valid pointers.
        WlDisplay = AllocInterface();
        WlRegistry = AllocInterface();
        WlCallback = AllocInterface();
        WlCompositor = AllocInterface();
        WlShmPool = AllocInterface();
        WlShm = AllocInterface();
        WlBuffer = AllocInterface();
        WlSurface = AllocInterface();
        WlRegion = AllocInterface();
        WlSeat = AllocInterface();
        WlPointer = AllocInterface();
        WlKeyboard = AllocInterface();
        WlTouch = AllocInterface();
        WlOutput = AllocInterface();
        WlDataDeviceManager = AllocInterface();
        WlDataDevice = AllocInterface();
        WlDataSource = AllocInterface();
        WlDataOffer = AllocInterface();

        XdgWmBase = AllocInterface();
        XdgPositioner = AllocInterface();
        XdgSurface = AllocInterface();
        XdgToplevel = AllocInterface();
        XdgPopup = AllocInterface();
        XdgWmDialogV1 = AllocInterface();
        XdgDialogV1 = AllocInterface();

        WpFractionalScaleManagerV1 = AllocInterface();
        WpFractionalScaleV1 = AllocInterface();
        WpViewporter = AllocInterface();
        WpViewport = AllocInterface();
        ZwpTabletToolV2 = AllocInterface();
        WpCursorShapeManagerV1 = AllocInterface();
        WpCursorShapeDeviceV1 = AllocInterface();
        ZxdgDecorationManagerV1 = AllocInterface();
        ZxdgToplevelDecorationV1 = AllocInterface();
        XdgActivationV1 = AllocInterface();
        XdgActivationTokenV1 = AllocInterface();
        ZxdgOutputManagerV1 = AllocInterface();
        ZxdgOutputV1 = AllocInterface();
        ZwpPrimarySelectionDeviceManagerV1 = AllocInterface();
        ZwpPrimarySelectionDeviceV1 = AllocInterface();
        ZwpPrimarySelectionSourceV1 = AllocInterface();
        ZwpPrimarySelectionOfferV1 = AllocInterface();
        ZwpTextInputManagerV3 = AllocInterface();
        ZwpTextInputV3 = AllocInterface();

        // Phase 2: populate exact official Wayland XML definitions.

        // ---- Core Wayland (wayland.xml) ----
        Init(WlDisplay, "wl_display", 1,
            [
                Msg("sync", "n", [P(WlCallback)]),
                Msg("get_registry", "n", [P(WlRegistry)]),
            ],
            [
                Msg("error", "ous", [0, 0, 0]),
                Msg("delete_id", "u", [0]),
            ]);

        Init(WlRegistry, "wl_registry", 1,
            [
                // Untyped new_id expands to (name: u, interface: s, version: u, id: n)
                Msg("bind", "usun", [0, 0, 0, 0]),
            ],
            [
                Msg("global", "usu", [0, 0, 0]),
                Msg("global_remove", "u", [0]),
            ]);

        Init(WlCallback, "wl_callback", 1,
            [],
            [
                Msg("done", "u", [0]),
            ]);

        Init(WlCompositor, "wl_compositor", 6,
            [
                Msg("create_surface", "n", [P(WlSurface)]),
                Msg("create_region", "n", [P(WlRegion)]),
            ],
            []);

        Init(WlShmPool, "wl_shm_pool", 2,
            [
                Msg("create_buffer", "niiiiu", [P(WlBuffer), 0, 0, 0, 0, 0]),
                Msg("destroy", ""),
                Msg("resize", "i", [0]),
            ],
            []);

        Init(WlShm, "wl_shm", 2,
            [
                Msg("create_pool", "nhi", [P(WlShmPool), 0, 0]),
                Msg("release", "2"),
            ],
            [
                Msg("format", "u", [0]),
            ]);

        Init(WlBuffer, "wl_buffer", 1,
            [
                Msg("destroy", ""),
            ],
            [
                Msg("release", ""),
            ]);

        Init(WlSurface, "wl_surface", 6,
            [
                Msg("destroy", ""),
                Msg("attach", "?oii", [P(WlBuffer), 0, 0]),
                Msg("damage", "iiii", [0, 0, 0, 0]),
                Msg("frame", "n", [P(WlCallback)]),
                Msg("set_opaque_region", "?o", [P(WlRegion)]),
                Msg("set_input_region", "?o", [P(WlRegion)]),
                Msg("commit", ""),
                Msg("set_buffer_transform", "2i", [0]),
                Msg("set_buffer_scale", "3i", [0]),
                Msg("damage_buffer", "4iiii", [0, 0, 0, 0]),
                Msg("offset", "5ii", [0, 0]),
            ],
            [
                Msg("enter", "o", [P(WlOutput)]),
                Msg("leave", "o", [P(WlOutput)]),
                Msg("preferred_buffer_scale", "6i", [0]),
                Msg("preferred_buffer_transform", "6u", [0]),
            ]);

        Init(WlRegion, "wl_region", 1,
            [
                Msg("destroy", ""),
                Msg("add", "iiii", [0, 0, 0, 0]),
                Msg("subtract", "iiii", [0, 0, 0, 0]),
            ],
            []);

        Init(WlSeat, "wl_seat", 9,
            [
                Msg("get_pointer", "n", [P(WlPointer)]),
                Msg("get_keyboard", "n", [P(WlKeyboard)]),
                Msg("get_touch", "n", [P(WlTouch)]),
                Msg("release", "5"),
            ],
            [
                Msg("capabilities", "u", [0]),
                Msg("name", "2s", [0]),
            ]);

        Init(WlPointer, "wl_pointer", 9,
            [
                Msg("set_cursor", "u?oii", [0, P(WlSurface), 0, 0]),
                Msg("release", "3"),
            ],
            [
                Msg("enter", "uoff", [0, P(WlSurface), 0, 0]),
                Msg("leave", "uo", [0, P(WlSurface)]),
                Msg("motion", "uff", [0, 0, 0]),
                Msg("button", "uuuu", [0, 0, 0, 0]),
                Msg("axis", "uuf", [0, 0, 0]),
                Msg("frame", "5"),
                Msg("axis_source", "5u", [0]),
                Msg("axis_stop", "5uu", [0, 0]),
                Msg("axis_discrete", "5ui", [0, 0]),
                Msg("axis_value120", "8ui", [0, 0]),
                Msg("axis_relative_direction", "9uu", [0, 0]),
            ]);

        Init(WlKeyboard, "wl_keyboard", 9,
            [
                Msg("release", "3"),
            ],
            [
                Msg("keymap", "uhu", [0, 0, 0]),
                Msg("enter", "uoa", [0, P(WlSurface), 0]),
                Msg("leave", "uo", [0, P(WlSurface)]),
                Msg("key", "uuuu", [0, 0, 0, 0]),
                Msg("modifiers", "uuuuu", [0, 0, 0, 0, 0]),
                Msg("repeat_info", "4ii", [0, 0]),
            ]);

        Init(WlTouch, "wl_touch", 9,
            [
                Msg("release", "3"),
            ],
            [
                Msg("down", "uuoiff", [0, 0, P(WlSurface), 0, 0, 0]),
                Msg("up", "uui", [0, 0, 0]),
                Msg("motion", "uiff", [0, 0, 0, 0]),
                Msg("frame", ""),
                Msg("cancel", ""),
                Msg("shape", "6iff", [0, 0, 0]),
                Msg("orientation", "6if", [0, 0]),
            ]);

        Init(WlOutput, "wl_output", 4,
            [
                Msg("release", "3"),
            ],
            [
                Msg("geometry", "iiiiissi", [0, 0, 0, 0, 0, 0, 0, 0]),
                Msg("mode", "uiii", [0, 0, 0, 0]),
                Msg("done", "2"),
                Msg("scale", "2i", [0]),
                Msg("name", "4s", [0]),
                Msg("description", "4s", [0]),
            ]);

        Init(WlDataDeviceManager, "wl_data_device_manager", 3,
            [
                Msg("create_data_source", "n", [P(WlDataSource)]),
                Msg("get_data_device", "no", [P(WlDataDevice), P(WlSeat)]),
            ],
            []);

        Init(WlDataDevice, "wl_data_device", 3,
            [
                Msg("start_drag", "?oo?ou", [P(WlDataSource), P(WlSurface), P(WlSurface), 0]),
                Msg("set_selection", "?ou", [P(WlDataSource), 0]),
                Msg("release", "2"),
            ],
            [
                Msg("data_offer", "n", [P(WlDataOffer)]),
                Msg("enter", "uoff?o", [0, P(WlSurface), 0, 0, P(WlDataOffer)]),
                Msg("leave", ""),
                Msg("motion", "uff", [0, 0, 0]),
                Msg("drop", ""),
                Msg("selection", "?o", [P(WlDataOffer)]),
            ]);

        Init(WlDataSource, "wl_data_source", 3,
            [
                Msg("offer", "s", [0]),
                Msg("destroy", ""),
                Msg("set_actions", "3u", [0]),
            ],
            [
                Msg("target", "?s", [0]),
                Msg("send", "sh", [0, 0]),
                Msg("cancelled", ""),
                Msg("dnd_drop_performed", "3"),
                Msg("dnd_finished", "3"),
                Msg("action", "3u", [0]),
            ]);

        Init(WlDataOffer, "wl_data_offer", 3,
            [
                Msg("accept", "u?s", [0, 0]),
                Msg("receive", "sh", [0, 0]),
                Msg("destroy", ""),
                Msg("finish", "3"),
                Msg("set_actions", "3uu", [0, 0]),
            ],
            [
                Msg("offer", "s", [0]),
                Msg("source_actions", "3u", [0]),
                Msg("action", "3u", [0]),
            ]);

        // ---- XDG Shell & Dialogs ----
        Init(XdgWmBase, "xdg_wm_base", 6,
            [
                Msg("destroy", ""),
                Msg("create_positioner", "n", [P(XdgPositioner)]),
                Msg("get_xdg_surface", "no", [P(XdgSurface), P(WlSurface)]),
                Msg("pong", "u", [0]),
            ],
            [
                Msg("ping", "u", [0]),
            ]);

        Init(XdgPositioner, "xdg_positioner", 6,
            [
                Msg("destroy", ""),
                Msg("set_size", "ii", [0, 0]),
                Msg("set_anchor_rect", "iiii", [0, 0, 0, 0]),
                Msg("set_anchor", "u", [0]),
                Msg("set_gravity", "u", [0]),
                Msg("set_constraint_adjustment", "u", [0]),
                Msg("set_offset", "ii", [0, 0]),
                Msg("set_reactive", "3"),
                Msg("set_parent_size", "3ii", [0, 0]),
                Msg("set_parent_configure", "3u", [0]),
            ],
            []);

        Init(XdgSurface, "xdg_surface", 6,
            [
                Msg("destroy", ""),
                Msg("get_toplevel", "n", [P(XdgToplevel)]),
                Msg("get_popup", "n?oo", [P(XdgPopup), P(XdgSurface), P(XdgPositioner)]),
                Msg("set_window_geometry", "iiii", [0, 0, 0, 0]),
                Msg("ack_configure", "u", [0]),
            ],
            [
                Msg("configure", "u", [0]),
            ]);

        Init(XdgToplevel, "xdg_toplevel", 6,
            [
                Msg("destroy", ""),
                Msg("set_parent", "?o", [P(XdgToplevel)]),
                Msg("set_title", "s", [0]),
                Msg("set_app_id", "s", [0]),
                Msg("show_window_menu", "ouii", [P(WlSeat), 0, 0, 0]),
                Msg("move", "ou", [P(WlSeat), 0]),
                Msg("resize", "ouu", [P(WlSeat), 0, 0]),
                Msg("set_max_size", "ii", [0, 0]),
                Msg("set_min_size", "ii", [0, 0]),
                Msg("set_maximized", ""),
                Msg("unset_maximized", ""),
                Msg("set_fullscreen", "?o", [P(WlOutput)]),
                Msg("unset_fullscreen", ""),
                Msg("set_minimized", ""),
            ],
            [
                Msg("configure", "iia", [0, 0, 0]),
                Msg("close", ""),
                Msg("configure_bounds", "4ii", [0, 0]),
                Msg("wm_capabilities", "5a", [0]),
            ]);

        Init(XdgPopup, "xdg_popup", 6,
            [
                Msg("destroy", ""),
                Msg("grab", "ou", [P(WlSeat), 0]),
                Msg("reposition", "3ou", [P(XdgPositioner), 0]),
            ],
            [
                Msg("configure", "iiii", [0, 0, 0, 0]),
                Msg("popup_done", ""),
                Msg("repositioned", "3u", [0]),
            ]);

        Init(XdgWmDialogV1, "xdg_wm_dialog_v1", 1,
            [
                Msg("destroy", ""),
                Msg("get_xdg_dialog", "no", [P(XdgDialogV1), P(XdgToplevel)]),
            ],
            []);

        Init(XdgDialogV1, "xdg_dialog_v1", 1,
            [
                Msg("destroy", ""),
                Msg("set_modal", ""),
                Msg("unset_modal", ""),
            ],
            []);

        // ---- Extensions ----
        Init(WpFractionalScaleManagerV1, "wp_fractional_scale_manager_v1", 1,
            [
                Msg("destroy", ""),
                Msg("get_fractional_scale", "no", [P(WpFractionalScaleV1), P(WlSurface)]),
            ],
            []);

        Init(WpFractionalScaleV1, "wp_fractional_scale_v1", 1,
            [
                Msg("destroy", ""),
            ],
            [
                Msg("preferred_scale", "u", [0]),
            ]);

        Init(WpViewporter, "wp_viewporter", 1,
            [
                Msg("destroy", ""),
                Msg("get_viewport", "no", [P(WpViewport), P(WlSurface)]),
            ],
            []);

        Init(WpViewport, "wp_viewport", 1,
            [
                Msg("destroy", ""),
                Msg("set_source", "ffff", [0, 0, 0, 0]),
                Msg("set_destination", "ii", [0, 0]),
            ],
            []);

        Init(ZwpTabletToolV2, "zwp_tablet_tool_v2", 1, [], []);

        Init(WpCursorShapeManagerV1, "wp_cursor_shape_manager_v1", 1,
            [
                Msg("destroy", ""),
                Msg("get_pointer", "no", [P(WpCursorShapeDeviceV1), P(WlPointer)]),
                Msg("get_tablet_tool_v2", "no", [P(WpCursorShapeDeviceV1), P(ZwpTabletToolV2)]),
            ],
            []);

        Init(WpCursorShapeDeviceV1, "wp_cursor_shape_device_v1", 1,
            [
                Msg("destroy", ""),
                Msg("set_shape", "uu", [0, 0]),
            ],
            []);

        Init(ZxdgDecorationManagerV1, "zxdg_decoration_manager_v1", 1,
            [
                Msg("destroy", ""),
                Msg("get_toplevel_decoration", "no", [P(ZxdgToplevelDecorationV1), P(XdgToplevel)]),
            ],
            []);

        Init(ZxdgToplevelDecorationV1, "zxdg_toplevel_decoration_v1", 1,
            [
                Msg("destroy", ""),
                Msg("set_mode", "u", [0]),
                Msg("unset_mode", ""),
            ],
            [
                Msg("configure", "u", [0]),
            ]);

        Init(XdgActivationV1, "xdg_activation_v1", 1,
            [
                Msg("destroy", ""),
                Msg("get_activation_token", "n", [P(XdgActivationTokenV1)]),
                Msg("activate", "so", [0, P(WlSurface)]),
            ],
            []);

        Init(XdgActivationTokenV1, "xdg_activation_token_v1", 1,
            [
                Msg("set_serial", "uo", [0, P(WlSeat)]),
                Msg("set_app_id", "s", [0]),
                Msg("set_surface", "o", [P(WlSurface)]),
                Msg("commit", ""),
                Msg("destroy", ""),
            ],
            [
                Msg("done", "s", [0]),
            ]);

        Init(ZxdgOutputManagerV1, "zxdg_output_manager_v1", 3,
            [
                Msg("destroy", ""),
                Msg("get_xdg_output", "no", [P(ZxdgOutputV1), P(WlOutput)]),
            ],
            []);

        Init(ZxdgOutputV1, "zxdg_output_v1", 3,
            [
                Msg("destroy", ""),
            ],
            [
                Msg("logical_position", "ii", [0, 0]),
                Msg("logical_size", "ii", [0, 0]),
                Msg("done", ""),
                Msg("name", "2s", [0]),
                Msg("description", "2s", [0]),
            ]);

        Init(ZwpPrimarySelectionDeviceManagerV1, "zwp_primary_selection_device_manager_v1", 1,
            [
                Msg("create_source", "n", [P(ZwpPrimarySelectionSourceV1)]),
                Msg("get_device", "no", [P(ZwpPrimarySelectionDeviceV1), P(WlSeat)]),
                Msg("destroy", ""),
            ],
            []);

        Init(ZwpPrimarySelectionDeviceV1, "zwp_primary_selection_device_v1", 1,
            [
                Msg("set_selection", "?ou", [P(ZwpPrimarySelectionSourceV1), 0]),
                Msg("destroy", ""),
            ],
            [
                Msg("data_offer", "n", [P(ZwpPrimarySelectionOfferV1)]),
                Msg("selection", "?o", [P(ZwpPrimarySelectionOfferV1)]),
            ]);

        Init(ZwpPrimarySelectionSourceV1, "zwp_primary_selection_source_v1", 1,
            [
                Msg("offer", "s", [0]),
                Msg("destroy", ""),
            ],
            [
                Msg("send", "sh", [0, 0]),
                Msg("cancelled", ""),
            ]);

        Init(ZwpPrimarySelectionOfferV1, "zwp_primary_selection_offer_v1", 1,
            [
                Msg("receive", "sh", [0, 0]),
                Msg("destroy", ""),
            ],
            [
                Msg("offer", "s", [0]),
            ]);

        Init(ZwpTextInputManagerV3, "zwp_text_input_manager_v3", 1,
            [
                Msg("destroy", ""),
                Msg("get_text_input", "no", [P(ZwpTextInputV3), P(WlSeat)]),
            ],
            []);

        Init(ZwpTextInputV3, "zwp_text_input_v3", 1,
            [
                Msg("destroy", ""),
                Msg("enable", ""),
                Msg("disable", ""),
                Msg("set_surrounding_text", "sii", [0, 0, 0]),
                Msg("set_text_change_cause", "u", [0]),
                Msg("set_content_type", "uu", [0, 0]),
                Msg("set_cursor_rectangle", "iiii", [0, 0, 0, 0]),
                Msg("commit", ""),
            ],
            [
                Msg("enter", "o", [P(WlSurface)]),
                Msg("leave", "o", [P(WlSurface)]),
                Msg("preedit_string", "?sii", [0, 0, 0]),
                Msg("commit_string", "?s", [0]),
                Msg("delete_surrounding_text", "uu", [0, 0]),
                Msg("done", "u", [0]),
            ]);

        s_all =
        [
            Entry("wl_display", WlDisplay),
            Entry("wl_registry", WlRegistry),
            Entry("wl_callback", WlCallback),
            Entry("wl_compositor", WlCompositor),
            Entry("wl_shm_pool", WlShmPool),
            Entry("wl_shm", WlShm),
            Entry("wl_buffer", WlBuffer),
            Entry("wl_surface", WlSurface),
            Entry("wl_region", WlRegion),
            Entry("wl_seat", WlSeat),
            Entry("wl_pointer", WlPointer),
            Entry("wl_keyboard", WlKeyboard),
            Entry("wl_touch", WlTouch),
            Entry("wl_output", WlOutput),
            Entry("wl_data_device_manager", WlDataDeviceManager),
            Entry("wl_data_device", WlDataDevice),
            Entry("wl_data_source", WlDataSource),
            Entry("wl_data_offer", WlDataOffer),
            Entry("xdg_wm_base", XdgWmBase),
            Entry("xdg_positioner", XdgPositioner),
            Entry("xdg_surface", XdgSurface),
            Entry("xdg_toplevel", XdgToplevel),
            Entry("xdg_popup", XdgPopup),
            Entry("xdg_wm_dialog_v1", XdgWmDialogV1),
            Entry("xdg_dialog_v1", XdgDialogV1),
            Entry("wp_fractional_scale_manager_v1", WpFractionalScaleManagerV1),
            Entry("wp_fractional_scale_v1", WpFractionalScaleV1),
            Entry("wp_viewporter", WpViewporter),
            Entry("wp_viewport", WpViewport),
            Entry("zwp_tablet_tool_v2", ZwpTabletToolV2),
            Entry("wp_cursor_shape_manager_v1", WpCursorShapeManagerV1),
            Entry("wp_cursor_shape_device_v1", WpCursorShapeDeviceV1),
            Entry("zxdg_decoration_manager_v1", ZxdgDecorationManagerV1),
            Entry("zxdg_toplevel_decoration_v1", ZxdgToplevelDecorationV1),
            Entry("xdg_activation_v1", XdgActivationV1),
            Entry("xdg_activation_token_v1", XdgActivationTokenV1),
            Entry("zxdg_output_manager_v1", ZxdgOutputManagerV1),
            Entry("zxdg_output_v1", ZxdgOutputV1),
            Entry("zwp_primary_selection_device_manager_v1", ZwpPrimarySelectionDeviceManagerV1),
            Entry("zwp_primary_selection_device_v1", ZwpPrimarySelectionDeviceV1),
            Entry("zwp_primary_selection_source_v1", ZwpPrimarySelectionSourceV1),
            Entry("zwp_primary_selection_offer_v1", ZwpPrimarySelectionOfferV1),
            Entry("zwp_text_input_manager_v3", ZwpTextInputManagerV3),
            Entry("zwp_text_input_v3", ZwpTextInputV3),
        ];

        s_byName = new Dictionary<string, nint>(s_all.Length, StringComparer.Ordinal);
        foreach (var e in s_all) s_byName.Add(e.Name, e.Pointer);
    }

    static InterfaceEntry Entry(string name, WlInterface* iface) => new(name, (nint)iface);
    static nint P(WlInterface* iface) => (nint)iface;

    readonly record struct MsgSpec(string Name, string Signature, nint[] Types);

    static MsgSpec Msg(string name, string signature, nint[]? types = null)
    {
        var t = types ?? [];
        int argCount = CountSignatureArgs(signature);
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
    }
}
