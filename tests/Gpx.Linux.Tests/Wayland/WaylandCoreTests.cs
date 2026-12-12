// Portable + Linux socketpair tests for the WL1 native Wayland core protocol engine.
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using Gpx.Linux.Tests.Wayland;
using Gpx.Platform.Linux.Interop;
using Gpx.Platform.Linux.Wayland.Core;
using Gpx.Platform.Linux.Wayland.Interop;

namespace Gpx.Linux.Tests;

static unsafe class WaylandCoreTests
{
    public static void Register(TestRegistry t) => t.Group("wayland-core", t =>
    {
        t.Test("abi/wl_argument size is 8 and WlFixed 24.8 round-trip", () =>
        {
            Assert.Equal(8, sizeof(WlArgument), "union wl_argument must be 8 bytes");
            Assert.Equal(3 * sizeof(nint), sizeof(WlMessage), "struct wl_message size");
            Assert.Equal(3 * sizeof(nint), sizeof(WlArray), "struct wl_array size");
            Assert.True(sizeof(WlInterface) == 40 || (sizeof(nint) == 4 && sizeof(WlInterface) == 24),
                $"unexpected wl_interface size {sizeof(WlInterface)}");

            // Check union field overlap.
            WlArgument arg = WlArgument.FromInt(-42);
            Assert.Equal(-42, arg.I);
            Assert.Equal(unchecked((uint)-42), arg.U);
            Assert.Equal(-42, arg.F);

            // WlFixed 24.8 exact and fractional round-trips.
            Assert.Equal(0, WlFixed.FromInt(0));
            Assert.Equal(256, WlFixed.FromInt(1));
            Assert.Equal(-256, WlFixed.FromInt(-1));
            Assert.Equal(384, WlFixed.FromDouble(1.5));
            Assert.Equal(-384, WlFixed.FromDouble(-1.5));
            Assert.Equal(1.5, WlFixed.ToDouble(384));
            Assert.Equal(-1.5f, WlFixed.ToSingle(-384));
            Assert.Equal(123, WlFixed.ToInt(WlFixed.FromDouble(123.75)));
            Assert.Equal(-123, WlFixed.ToInt(WlFixed.FromDouble(-123.75)));

            double[] samples = [0.0, 1.0, -1.0, 0.25, 0.5, 1.25, 1.5, 2.75, -1920.5, 3840.125, 0.00390625];
            foreach (double v in samples)
            {
                int fixedVal = WlFixed.FromDouble(v);
                double roundTrip = WlFixed.ToDouble(fixedVal);
                Assert.True(Math.Abs(roundTrip - v) <= (0.5 / 256.0) + 1e-9,
                    $"WlFixed round-trip error for {v}: fixed={fixedVal} -> {roundTrip}");
            }
        });

        t.Test("interfaces/table integrity across all descriptors", () =>
        {
            var all = WaylandInterfaces.All;
            Assert.True(all.Length >= 40, $"expected >= 40 interfaces, got {all.Length}");

            var validPointers = new HashSet<nint>();
            foreach (var entry in all)
            {
                Assert.True(entry.Pointer != 0, $"null interface pointer for {entry.Name}");
                Assert.True(validPointers.Add(entry.Pointer), $"duplicate interface pointer for {entry.Name}");
                Assert.Equal(entry.Pointer, (nint)WaylandInterfaces.FindByName(entry.Name), $"FindByName({entry.Name})");
            }

            foreach (var entry in all)
            {
                WlInterface* iface = entry.Interface;
                string? name = Utf8Z.Read(iface->Name);
                Assert.Equal(entry.Name, name, $"WlInterface.Name mismatch for {entry.Name}");
                Assert.True(iface->Version >= 1, $"{entry.Name} version must be >= 1");
                Assert.True(iface->MethodCount >= 0 && iface->EventCount >= 0, $"{entry.Name} negative message count");
                Assert.True(iface->MethodCount == 0 || iface->Methods != null, $"{entry.Name} Methods null");
                Assert.True(iface->EventCount == 0 || iface->Events != null, $"{entry.Name} Events null");

                ValidateMessages(entry.Name, "request", iface->Methods, iface->MethodCount, validPointers);
                ValidateMessages(entry.Name, "event", iface->Events, iface->EventCount, validPointers);
            }

            // Fingerprint of every descriptor in All order: name and version, then each request (>) and event (<) with its
            // signature and type slots as indexes into All (-1 for none). Change it only with an intended protocol table change.
            var index = new Dictionary<nint, int>();
            for (int i = 0; i < all.Length; i++) index.Add(all[i].Pointer, i);
            var canon = new StringBuilder();
            foreach (var entry in all)
            {
                WlInterface* iface = entry.Interface;
                canon.Append(CultureInfo.InvariantCulture, $"{entry.Name} {iface->Version}\n");
                AppendMessages(canon, '>', iface->Methods, iface->MethodCount, index);
                AppendMessages(canon, '<', iface->Events, iface->EventCount, index);
            }
            Assert.Equal(44, all.Length, "interface count");
            ulong fingerprint = 0xcbf29ce484222325;
            foreach (char c in canon.ToString()) fingerprint = (fingerprint ^ c) * 0x100000001b3;
            Assert.True(fingerprint == 0xdcaa28ccbc792114, $"interface table fingerprint 0x{fingerprint:x16}, expected 0xdcaa28ccbc792114");
        });

        t.Test("interfaces/opcodes and signatures for core, xdg, seat, pointer, keyboard and text-input", () =>
        {
            // wl_display
            AssertMessage(WaylandInterfaces.WlDisplay, isEvent: false, WlDisplayOp.Sync, "sync", "n", WaylandInterfaces.WlCallback);
            AssertMessage(WaylandInterfaces.WlDisplay, isEvent: false, WlDisplayOp.GetRegistry, "get_registry", "n", WaylandInterfaces.WlRegistry);
            AssertMessage(WaylandInterfaces.WlDisplay, isEvent: true, WlDisplayEvt.Error, "error", "ous");
            AssertMessage(WaylandInterfaces.WlDisplay, isEvent: true, WlDisplayEvt.DeleteId, "delete_id", "u");

            // wl_registry
            AssertMessage(WaylandInterfaces.WlRegistry, isEvent: false, WlRegistryOp.Bind, "bind", "usun");
            AssertMessage(WaylandInterfaces.WlRegistry, isEvent: true, WlRegistryEvt.Global, "global", "usu");
            AssertMessage(WaylandInterfaces.WlRegistry, isEvent: true, WlRegistryEvt.GlobalRemove, "global_remove", "u");

            // wl_compositor & wl_surface
            AssertMessage(WaylandInterfaces.WlCompositor, isEvent: false, WlCompositorOp.CreateSurface, "create_surface", "n", WaylandInterfaces.WlSurface);
            AssertMessage(WaylandInterfaces.WlCompositor, isEvent: false, WlCompositorOp.CreateRegion, "create_region", "n", WaylandInterfaces.WlRegion);
            AssertMessage(WaylandInterfaces.WlSurface, isEvent: false, WlSurfaceOp.Destroy, "destroy", "");
            AssertMessage(WaylandInterfaces.WlSurface, isEvent: false, WlSurfaceOp.Attach, "attach", "?oii", WaylandInterfaces.WlBuffer);
            AssertMessage(WaylandInterfaces.WlSurface, isEvent: false, WlSurfaceOp.Frame, "frame", "n", WaylandInterfaces.WlCallback);
            AssertMessage(WaylandInterfaces.WlSurface, isEvent: false, WlSurfaceOp.Commit, "commit", "");
            AssertMessage(WaylandInterfaces.WlSurface, isEvent: false, WlSurfaceOp.SetBufferScale, "set_buffer_scale", "3i");
            AssertMessage(WaylandInterfaces.WlSurface, isEvent: false, WlSurfaceOp.DamageBuffer, "damage_buffer", "4iiii");
            AssertMessage(WaylandInterfaces.WlSurface, isEvent: false, WlSurfaceOp.Offset, "offset", "5ii");
            AssertMessage(WaylandInterfaces.WlSurface, isEvent: true, WlSurfaceEvt.Enter, "enter", "o", WaylandInterfaces.WlOutput);
            AssertMessage(WaylandInterfaces.WlSurface, isEvent: true, WlSurfaceEvt.PreferredBufferScale, "preferred_buffer_scale", "6i");
            AssertMessage(WaylandInterfaces.WlSurface, isEvent: true, WlSurfaceEvt.PreferredBufferTransform, "preferred_buffer_transform", "6u");

            // xdg_wm_base, xdg_surface, xdg_toplevel, xdg_popup
            AssertMessage(WaylandInterfaces.XdgWmBase, isEvent: false, XdgWmBaseOp.CreatePositioner, "create_positioner", "n", WaylandInterfaces.XdgPositioner);
            AssertMessage(WaylandInterfaces.XdgWmBase, isEvent: false, XdgWmBaseOp.GetXdgSurface, "get_xdg_surface", "no", WaylandInterfaces.XdgSurface, WaylandInterfaces.WlSurface);
            AssertMessage(WaylandInterfaces.XdgWmBase, isEvent: false, XdgWmBaseOp.Pong, "pong", "u");
            AssertMessage(WaylandInterfaces.XdgWmBase, isEvent: true, XdgWmBaseEvt.Ping, "ping", "u");

            AssertMessage(WaylandInterfaces.XdgSurface, isEvent: false, XdgSurfaceOp.GetToplevel, "get_toplevel", "n", WaylandInterfaces.XdgToplevel);
            AssertMessage(WaylandInterfaces.XdgSurface, isEvent: false, XdgSurfaceOp.GetPopup, "get_popup", "n?oo", WaylandInterfaces.XdgPopup, WaylandInterfaces.XdgSurface, WaylandInterfaces.XdgPositioner);
            AssertMessage(WaylandInterfaces.XdgSurface, isEvent: false, XdgSurfaceOp.SetWindowGeometry, "set_window_geometry", "iiii");
            AssertMessage(WaylandInterfaces.XdgSurface, isEvent: false, XdgSurfaceOp.AckConfigure, "ack_configure", "u");
            AssertMessage(WaylandInterfaces.XdgSurface, isEvent: true, XdgSurfaceEvt.Configure, "configure", "u");

            AssertMessage(WaylandInterfaces.XdgToplevel, isEvent: false, XdgToplevelOp.Destroy, "destroy", "");
            AssertMessage(WaylandInterfaces.XdgToplevel, isEvent: false, XdgToplevelOp.SetTitle, "set_title", "s");
            AssertMessage(WaylandInterfaces.XdgToplevel, isEvent: false, XdgToplevelOp.SetAppId, "set_app_id", "s");
            AssertMessage(WaylandInterfaces.XdgToplevel, isEvent: false, XdgToplevelOp.Move, "move", "ou", WaylandInterfaces.WlSeat);
            AssertMessage(WaylandInterfaces.XdgToplevel, isEvent: false, XdgToplevelOp.Resize, "resize", "ouu", WaylandInterfaces.WlSeat);
            AssertMessage(WaylandInterfaces.XdgToplevel, isEvent: false, XdgToplevelOp.SetMinimized, "set_minimized", "");
            AssertMessage(WaylandInterfaces.XdgToplevel, isEvent: true, XdgToplevelEvt.Configure, "configure", "iia");
            AssertMessage(WaylandInterfaces.XdgToplevel, isEvent: true, XdgToplevelEvt.Close, "close", "");
            AssertMessage(WaylandInterfaces.XdgToplevel, isEvent: true, XdgToplevelEvt.ConfigureBounds, "configure_bounds", "4ii");
            AssertMessage(WaylandInterfaces.XdgToplevel, isEvent: true, XdgToplevelEvt.WmCapabilities, "wm_capabilities", "5a");

            AssertMessage(WaylandInterfaces.XdgPopup, isEvent: false, XdgPopupOp.Destroy, "destroy", "");
            AssertMessage(WaylandInterfaces.XdgPopup, isEvent: false, XdgPopupOp.Grab, "grab", "ou", WaylandInterfaces.WlSeat);
            AssertMessage(WaylandInterfaces.XdgPopup, isEvent: false, XdgPopupOp.Reposition, "reposition", "3ou", WaylandInterfaces.XdgPositioner);
            AssertMessage(WaylandInterfaces.XdgPopup, isEvent: true, XdgPopupEvt.Configure, "configure", "iiii");
            AssertMessage(WaylandInterfaces.XdgPopup, isEvent: true, XdgPopupEvt.PopupDone, "popup_done", "");
            AssertMessage(WaylandInterfaces.XdgPopup, isEvent: true, XdgPopupEvt.Repositioned, "repositioned", "3u");

            // wl_seat, wl_pointer, wl_keyboard
            AssertMessage(WaylandInterfaces.WlSeat, isEvent: false, WlSeatOp.GetPointer, "get_pointer", "n", WaylandInterfaces.WlPointer);
            AssertMessage(WaylandInterfaces.WlSeat, isEvent: false, WlSeatOp.GetKeyboard, "get_keyboard", "n", WaylandInterfaces.WlKeyboard);
            AssertMessage(WaylandInterfaces.WlSeat, isEvent: false, WlSeatOp.Release, "release", "5");
            AssertMessage(WaylandInterfaces.WlSeat, isEvent: true, WlSeatEvt.Capabilities, "capabilities", "u");
            AssertMessage(WaylandInterfaces.WlSeat, isEvent: true, WlSeatEvt.Name, "name", "2s");

            AssertMessage(WaylandInterfaces.WlPointer, isEvent: false, WlPointerOp.SetCursor, "set_cursor", "u?oii", null, WaylandInterfaces.WlSurface);
            AssertMessage(WaylandInterfaces.WlPointer, isEvent: true, WlPointerEvt.Enter, "enter", "uoff", null, WaylandInterfaces.WlSurface);
            AssertMessage(WaylandInterfaces.WlPointer, isEvent: true, WlPointerEvt.Frame, "frame", "5");
            AssertMessage(WaylandInterfaces.WlPointer, isEvent: true, WlPointerEvt.AxisValue120, "axis_value120", "8ui");
            AssertMessage(WaylandInterfaces.WlPointer, isEvent: true, WlPointerEvt.AxisRelativeDirection, "axis_relative_direction", "9uu");

            AssertMessage(WaylandInterfaces.WlKeyboard, isEvent: false, WlKeyboardOp.Release, "release", "3");
            AssertMessage(WaylandInterfaces.WlKeyboard, isEvent: true, WlKeyboardEvt.Keymap, "keymap", "uhu");
            AssertMessage(WaylandInterfaces.WlKeyboard, isEvent: true, WlKeyboardEvt.Enter, "enter", "uoa", null, WaylandInterfaces.WlSurface);
            AssertMessage(WaylandInterfaces.WlKeyboard, isEvent: true, WlKeyboardEvt.Modifiers, "modifiers", "uuuuu");
            AssertMessage(WaylandInterfaces.WlKeyboard, isEvent: true, WlKeyboardEvt.RepeatInfo, "repeat_info", "4ii");

            // zwp_text_input_v3, xdg_activation_token_v1, primary selection
            AssertMessage(WaylandInterfaces.ZwpTextInputV3, isEvent: false, ZwpTextInputV3Op.Destroy, "destroy", "");
            AssertMessage(WaylandInterfaces.ZwpTextInputV3, isEvent: false, ZwpTextInputV3Op.Enable, "enable", "");
            AssertMessage(WaylandInterfaces.ZwpTextInputV3, isEvent: false, ZwpTextInputV3Op.SetSurroundingText, "set_surrounding_text", "sii");
            AssertMessage(WaylandInterfaces.ZwpTextInputV3, isEvent: false, ZwpTextInputV3Op.SetCursorRectangle, "set_cursor_rectangle", "iiii");
            AssertMessage(WaylandInterfaces.ZwpTextInputV3, isEvent: false, ZwpTextInputV3Op.Commit, "commit", "");
            AssertMessage(WaylandInterfaces.ZwpTextInputV3, isEvent: true, ZwpTextInputV3Evt.Enter, "enter", "o", WaylandInterfaces.WlSurface);
            AssertMessage(WaylandInterfaces.ZwpTextInputV3, isEvent: true, ZwpTextInputV3Evt.PreeditString, "preedit_string", "?sii");
            AssertMessage(WaylandInterfaces.ZwpTextInputV3, isEvent: true, ZwpTextInputV3Evt.CommitString, "commit_string", "?s");
            AssertMessage(WaylandInterfaces.ZwpTextInputV3, isEvent: true, ZwpTextInputV3Evt.DeleteSurroundingText, "delete_surrounding_text", "uu");
            AssertMessage(WaylandInterfaces.ZwpTextInputV3, isEvent: true, ZwpTextInputV3Evt.Done, "done", "u");

            AssertMessage(WaylandInterfaces.XdgActivationTokenV1, isEvent: false, XdgActivationTokenV1Op.SetSerial, "set_serial", "uo", null, WaylandInterfaces.WlSeat);
            AssertMessage(WaylandInterfaces.XdgActivationTokenV1, isEvent: false, XdgActivationTokenV1Op.Commit, "commit", "");
            AssertMessage(WaylandInterfaces.XdgActivationTokenV1, isEvent: false, XdgActivationTokenV1Op.Destroy, "destroy", "");
            AssertMessage(WaylandInterfaces.XdgActivationTokenV1, isEvent: true, XdgActivationTokenV1Evt.Done, "done", "s");
        });

        t.Test("serials/per-kind tracking, input ordering, rollover and activation context", () =>
        {
            var tracker = new WaylandSerialTracker();
            Assert.Null(tracker.LatestInputSerial);
            Assert.Null(tracker.LatestAnySerial);
            Assert.Equal(0u, tracker.Get(WaylandSerialKind.MouseEnter));
            Assert.Null(tracker.TryGet(WaylandSerialKind.MouseEnter));

            // Non-press kinds do not populate LatestInputSerial.
            tracker.Update(WaylandSerialKind.MouseEnter, 100);
            tracker.Update(WaylandSerialKind.DataOffer, 200);
            tracker.Update(WaylandSerialKind.InputMethod, 300);
            Assert.Null(tracker.LatestInputSerial);
            Assert.Equal(300u, tracker.LatestAnySerial);
            Assert.Equal(100u, tracker.Get(WaylandSerialKind.MouseEnter));
            Assert.Equal(200u, tracker.Get(WaylandSerialKind.DataOffer));

            // Serial 0 is a valid input serial.
            tracker.Update(WaylandSerialKind.KeyPress, 0, focusedSurface: 0x1000);
            Assert.Equal(0u, tracker.LatestInputSerial);
            Assert.Equal(0u, tracker.TryGet(WaylandSerialKind.KeyPress));

            // Unrelated serials after a press must not clobber LatestInputSerial.
            tracker.Update(WaylandSerialKind.MousePress, 3783, focusedSurface: 0x2000);
            tracker.Update(WaylandSerialKind.KeyPress, 3787, focusedSurface: 0x3000);
            tracker.Update(WaylandSerialKind.MouseEnter, 6000);
            tracker.Update(WaylandSerialKind.DataOffer, 7000);
            Assert.Equal(3787u, tracker.LatestInputSerial);
            Assert.Equal(3783u, tracker.Get(WaylandSerialKind.MousePress));
            Assert.Equal(3787u, tracker.Get(WaylandSerialKind.KeyPress));
            Assert.Equal(7000u, tracker.LatestAnySerial);

            // Arrival order wins across uint32 rollover.
            tracker.Update(WaylandSerialKind.KeyPress, 0xFFFF_FFF0u, focusedSurface: 0x4000);
            tracker.Update(WaylandSerialKind.MousePress, 0x0000_0010u, focusedSurface: 0x5000);
            Assert.Equal(0x0000_0010u, tracker.LatestInputSerial);

            // Activation context honors liveness predicate.
            var ctx = tracker.GetActivationContext(s => s == 0x5000);
            Assert.True(ctx.HasValue, "expected live activation context");
            Assert.Equal(0x0000_0010u, ctx!.Value.Serial);
            Assert.Equal((nint)0x5000, ctx.Value.RequestingSurface);
            Assert.False(tracker.GetActivationContext(_ => false).HasValue);

            tracker.Clear();
            Assert.Null(tracker.LatestInputSerial);
            Assert.False(tracker.GetActivationContext().HasValue);
        });

        t.Test("displays/multi-output atomic done commit, primary ordering and global_remove", () =>
        {
            using var reg = new WaylandDisplayRegistry();
            int changes = 0;
            reg.OnDisplaysChanged = () => changes++;

            // Register secondary output at (1920, 0) FIRST; nothing committed until done.
            reg.RegisterOutput(globalName: 20, outputObjectId: 102, outputVersion: 4, outputProxyHandle: 0x200);
            reg.HandleGeometry(20, 1920, 0, 527, 296, 0, "Dell", "U2419H", 0);
            reg.HandleMode(20, (uint)WlOutputModeFlags.Current, 1920, 1080, 75_000);
            reg.HandleScale(20, 1);
            reg.HandleName(20, "DP-2");
            Assert.Equal(0, reg.Displays.Count, "must not expose display before wl_output.done");
            Assert.Equal(0, changes);

            reg.HandleDone(20);
            Assert.Equal(1, reg.Displays.Count);
            Assert.Equal(1, changes);
            Assert.True(reg.Displays[0].IsPrimary);
            Assert.Equal(102u, reg.Displays[0].Id);
            Assert.Equal(75f, reg.Displays[0].RefreshHz);

            // Register output at (0, 0) SECOND; once committed, it must become primary at index 0!
            reg.RegisterOutput(globalName: 10, outputObjectId: 101, outputVersion: 4, outputProxyHandle: 0x100);
            reg.HandleGeometry(10, 0, 0, 600, 340, 0, "LG", "27UP850", 0);
            reg.HandleMode(10, (uint)WlOutputModeFlags.Current, 3840, 2160, 60_000);
            reg.HandleScale(10, 2);
            reg.HandleName(10, "DP-1");
            Assert.Equal(1, reg.Displays.Count, "second output still pending before done");

            reg.HandleDone(10);
            Assert.Equal(2, reg.Displays.Count);
            Assert.Equal(2, changes);
            Assert.Equal(101u, reg.Displays[0].Id, "output at (0,0) must be ordered primary first");
            Assert.True(reg.Displays[0].IsPrimary);
            Assert.False(reg.Displays[1].IsPrimary);
            Assert.Equal(new Bounds(0, 0, 1920, 1080), reg.Displays[0].Bounds);
            Assert.Equal(2f, reg.Displays[0].ScaleFactor);

            // Duplicate done with no state change must NOT fire redundant OnDisplaysChanged.
            reg.HandleDone(10);
            Assert.Equal(2, changes);

            // Remove primary output via global_remove -> remaining output promoted to primary & fires OnDisplaysChanged.
            Assert.True(reg.HandleGlobalRemove(10));
            Assert.Equal(1, reg.Displays.Count);
            Assert.Equal(3, changes);
            Assert.Equal(102u, reg.Displays[0].Id);
            Assert.True(reg.Displays[0].IsPrimary);
            Assert.NotNull(reg.FindByOutputHandle(0x200));
            Assert.Null(reg.FindByOutputHandle(0x100));

            // Same mode, different physical monitor. Keep the old snapshot until done.
            reg.HandleGeometry(20, 1920, 0, 610, 350, 0, "Dell", "New panel", 0);
            Assert.Equal("U2419H", reg.DisplayInfos[0].Model);
            reg.HandleDone(20);
            Assert.Equal("New panel", reg.DisplayInfos[0].Model);
            Assert.Equal(610, reg.DisplayInfos[0].PhysicalWidthMm);
            reg.HandleDone(20);
            Assert.Equal(4, changes, "one notification for the new monitor");
            Assert.True(reg.HandleGlobalRemove(20));
            Assert.Equal(0, reg.Displays.Count);
            Assert.Equal(5, changes);
        });

        t.Test("displays/zxdg_output_v1 logical override, fractional scale and rotation", () =>
        {
            using var reg = new WaylandDisplayRegistry();
            int changes = 0;
            reg.OnDisplaysChanged = () => changes++;

            // 4K output at 150% fractional scale: wl_output.scale = 2, zxdg_output_v1.logical_size = 2560x1440.
            reg.RegisterOutput(globalName: 3, outputObjectId: 50, outputVersion: 4, outputProxyHandle: 0x300);
            reg.HandleGeometry(3, 0, 0, 600, 340, 0, "LG", "4K", 0);
            reg.HandleMode(3, (uint)WlOutputModeFlags.Current, 3840, 2160, 60_000);
            reg.HandleScale(3, 2);
            reg.HandleXdgLogicalPosition(3, 0, 0);
            reg.HandleXdgLogicalSize(3, 2560, 1440);
            reg.HandleXdgName(3, "eDP-1");
            reg.HandleXdgDescription(3, "Built-in 4K");
            reg.HandleDone(3);

            Assert.Equal(1, changes);
            Assert.Equal(1, reg.Displays.Count);
            Assert.Equal(new Bounds(0, 0, 2560, 1440), reg.Displays[0].Bounds);
            Assert.Equal(1.5f, reg.Displays[0].ScaleFactor);
            Assert.Equal("eDP-1", reg.DisplayInfos[0].Name);
            Assert.True(reg.DisplayInfos[0].HasXdgOutput);

            // zxdg_output_v1.done with identical state is a no-op.
            reg.HandleXdgDone(3);
            Assert.Equal(1, changes);

            // Reconfigure to 90-degree rotated mode without xdg override on a second output.
            reg.RegisterOutput(globalName: 4, outputObjectId: 51, outputVersion: 4, outputProxyHandle: 0x400);
            reg.HandleGeometry(4, 2560, 0, 340, 600, 0, "Dell", "Vertical", transform: 1);
            reg.HandleMode(4, (uint)WlOutputModeFlags.Current, 1920, 1080, 60_000);
            reg.HandleScale(4, 1);
            reg.HandleDone(4);

            Assert.Equal(2, changes);
            Assert.Equal(2, reg.Displays.Count);
            Assert.Equal(new Bounds(2560, 0, 1080, 1920), reg.Displays[1].Bounds);
            Assert.Equal(1f, reg.Displays[1].ScaleFactor);
        });

        t.Test("wire/frame encoding and decoding with string, array and fixed padding", () =>
        {
            var w = new WaylandWireWriter();
            w.WriteUInt(42u);
            w.WriteInt(-7);
            w.WriteFixed(12.5);
            w.WriteString("a");        // len=2 -> padded to 4
            w.WriteString("ab");       // len=3 -> padded to 4
            w.WriteString("abc");      // len=4 -> padded to 4
            w.WriteString("abcd");     // len=5 -> padded to 8
            w.WriteString("");         // len=1 -> padded to 4
            w.WriteString(null);       // len=0 -> 0 payload bytes
            w.WriteString("héllo");    // UTF-8 multibyte
            w.WriteArray([1, 2, 3]);   // len=3 -> padded to 4
            w.WriteArray([]);          // len=0 -> 0 payload bytes
            byte[] frame1 = w.BuildFrame(objectId: 9, opcode: 3);

            Assert.Equal(0, frame1.Length % 4, "frame length must be 4-byte aligned");

            byte[] frame2 = WaylandWireWriter.Frame(objectId: 1, opcode: 0, w2 => w2.WriteNewId(15));
            byte[] stream = [.. frame1, .. frame2];

            // Partial prefix must return false without throwing.
            Assert.False(WaylandWireMessage.TryDecode(stream.AsSpan(0, 4), out _, out _));
            Assert.False(WaylandWireMessage.TryDecode(stream.AsSpan(0, frame1.Length - 1), out _, out _));

            Assert.True(WaylandWireMessage.TryDecode(stream, out var m1, out int c1));
            Assert.Equal(frame1.Length, c1);
            Assert.Equal(9u, m1.ObjectId);
            Assert.Equal((ushort)3, m1.Opcode);

            var r = m1.CreateReader();
            Assert.Equal(42u, r.ReadUInt());
            Assert.Equal(-7, r.ReadInt());
            Assert.Equal(12.5, r.ReadFixed());
            Assert.Equal("a", r.ReadString());
            Assert.Equal("ab", r.ReadString());
            Assert.Equal("abc", r.ReadString());
            Assert.Equal("abcd", r.ReadString());
            Assert.Equal("", r.ReadString());
            Assert.Null(r.ReadString());
            Assert.Equal("héllo", r.ReadString());
            var a1 = r.ReadArray();
            Assert.Equal(3, a1.Length);
            Assert.True(a1[0] == 1 && a1[1] == 2 && a1[2] == 3);
            Assert.Equal(0, r.ReadArray().Length);
            Assert.Equal(0, r.Remaining);

            Assert.True(WaylandWireMessage.TryDecode(stream.AsSpan(c1), out var m2, out int c2));
            Assert.Equal(frame2.Length, c2);
            Assert.Equal(1u, m2.ObjectId);
            Assert.Equal((ushort)0, m2.Opcode);
            var r2 = m2.CreateReader();
            Assert.Equal(15u, r2.ReadNewId());
        });

        // Live Linux socketpair integration test against real libwayland-client.so.0.
        if (!OperatingSystem.IsLinux())
        {
            t.Skip("socketpair/live libwayland-client globals, ping-pong, displays and zero leaks", "Linux only");
        }
        else if (!WaylandNative.IsAvailable)
        {
            t.Skip("socketpair/live libwayland-client globals, ping-pong, displays and zero leaks",
                $"libwayland-client unavailable: {WaylandNative.ClientLoadError}");
        }
        else
        {
            t.Test("socketpair/live libwayland-client globals, ping-pong, displays and zero leaks", () =>
            {
                if (!OperatingSystem.IsLinux()) return;
                RunSocketpairIntegrationTest();
            });
        }
    });

    [SupportedOSPlatform("linux")]
    static void RunSocketpairIntegrationTest()
    {
        int handlesBefore = WaylandDispatch.ActiveHandleCount;
        using var server = new MockWaylandServer();

        // Advertise globals in the exact Mutter ordering from ws01-wayland-globals.txt (wl_output before zxdg_output_manager_v1!).
        server.AddGlobal("wl_compositor", 6);
        server.AddGlobal("wl_shm", 2);
        uint out1 = server.AddOutput(new MockOutputConfig(
            X: 0, Y: 0, ModeWidth: 3840, ModeHeight: 2160, RefreshMillihertz: 60_000, Scale: 2,
            Name: "eDP-1", Description: "Built-in 4K", LogicalX: 0, LogicalY: 0, LogicalWidth: 2560, LogicalHeight: 1440), version: 4);
        server.AddGlobal("zxdg_output_manager_v1", 3);
        server.AddGlobal("wl_data_device_manager", 3);
        server.AddGlobal("zwp_primary_selection_device_manager_v1", 1);
        server.AddGlobal("xdg_wm_base", 7); // higher than max 6 -> must clamp to 6
        server.AddGlobal("wp_viewporter", 1);
        server.AddGlobal("wp_fractional_scale_manager_v1", 1);
        server.AddGlobal("wl_seat", 10); // higher than max 9 -> must clamp to 9
        server.AddGlobal("zwp_text_input_manager_v3", 2); // higher than max 1 -> must clamp to 1
        server.AddGlobal("xdg_activation_v1", 1);
        server.AddGlobal("xdg_wm_dialog_v1", 1);
        const string cursor = "wp_cursor_shape_manager_v1";
        uint cursorId = server.AddGlobal(cursor, 2); // higher than max 1 -> must clamp to 1
        uint out2 = server.AddOutput(new MockOutputConfig(
            X: 2560, Y: 0, ModeWidth: 1920, ModeHeight: 1080, RefreshMillihertz: 120_000, Scale: 1,
            Name: "HDMI-A-1", Description: "External 1080p", LogicalX: 2560, LogicalY: 0, LogicalWidth: 1920, LogicalHeight: 1080), version: 4);

        server.Start();

        int displayChanges = 0;
        using (var conn = WaylandConnection.ConnectToFd(server.TakeClientFd()))
        {
            Assert.True(conn.WlDisplay != 0);
            Assert.True(conn.DisplayFd >= 0);
            Assert.True(conn.IsConnected);

            var surf = conn.CreatePlatformSurface(0x1234);
            Assert.Equal(SurfaceKind.WaylandSurface, surf.Kind);
            Assert.Equal(conn.WlDisplay, surf.Handle0);
            Assert.Equal((nint)0x1234, surf.Handle1);

            // Capability flags & version clamping.
            Assert.True(conn.Globals.HasCompositor);
            Assert.True(conn.Globals.HasShm);
            Assert.True(conn.Globals.HasSeat);
            Assert.True(conn.Globals.HasXdgWmBase);
            Assert.True(conn.Globals.HasDataDeviceManager);
            Assert.True(conn.Globals.HasFractionalScale);
            Assert.True(conn.Globals.HasViewporter);
            Assert.True(conn.Globals.HasCursorShape);
            Assert.False(conn.Globals.HasServerDecorations, "not advertised in Mutter profile");
            Assert.True(conn.Globals.HasXdgDialog);
            Assert.True(conn.Globals.HasXdgActivation);
            Assert.True(conn.Globals.HasPrimarySelection);
            Assert.True(conn.Globals.HasTextInputV3);
            Assert.True(conn.Globals.HasXdgOutput);

            Assert.Equal(6u, conn.Globals.GetBoundVersion("xdg_wm_base"));
            Assert.Equal(7u, conn.Globals.GetAdvertisedVersion("xdg_wm_base"));
            Assert.Equal(9u, conn.Globals.GetBoundVersion("wl_seat"));
            Assert.Equal(10u, conn.Globals.GetAdvertisedVersion("wl_seat"));
            Assert.Equal(1u, conn.Globals.GetBoundVersion("zwp_text_input_manager_v3"));
            Assert.Equal(1u, conn.Globals.GetBoundVersion("wp_cursor_shape_manager_v1"));

            // Displays registered across wl_output + zxdg_output_v1 (including retroactive attach on out1).
            Assert.Equal(2, conn.Displays.Displays.Count);
            Assert.True(conn.Displays.Displays[0].IsPrimary);
            Assert.Equal(new Bounds(0, 0, 2560, 1440), conn.Displays.Displays[0].Bounds);
            Assert.Equal(1.5f, conn.Displays.Displays[0].ScaleFactor);
            Assert.Equal(60f, conn.Displays.Displays[0].RefreshHz);
            Assert.Equal("eDP-1", conn.Displays.DisplayInfos[0].Name);

            Assert.False(conn.Displays.Displays[1].IsPrimary);
            Assert.Equal(new Bounds(2560, 0, 1920, 1080), conn.Displays.Displays[1].Bounds);
            Assert.Equal(1f, conn.Displays.Displays[1].ScaleFactor);
            Assert.Equal(120f, conn.Displays.Displays[1].RefreshHz);

            // Automatic xdg_wm_base.ping -> pong via PollOnce.
            server.SendXdgWmBasePing(4242u);
            var ev = conn.PollOnce(timeoutMs: 1000);
            Assert.True((ev & WaylandPollEvents.Wayland) != 0, $"expected Wayland event, got {ev}");
            Assert.Equal(1, conn.PingCount);
            Assert.True(server.WaitForPong(4242u, timeoutMs: 1000), "mock server did not receive xdg_wm_base.pong(4242)");

            // Live global_remove removes display and triggers OnDisplaysChanged.
            conn.Displays.OnDisplaysChanged = () => displayChanges++;
            server.RemoveGlobal(out2);
            var ev2 = conn.PollOnce(timeoutMs: 1000);
            Assert.True((ev2 & WaylandPollEvents.Wayland) != 0, $"expected Wayland event on global_remove, got {ev2}");
            Assert.Equal(1, displayChanges);
            Assert.Equal(1, conn.Displays.Displays.Count);
            Assert.NotNull(conn.Displays.FindByGlobalName(out1));
            Assert.Null(conn.Displays.FindByGlobalName(out2));

            var first = conn.Globals.CursorShapeManager!;
            uint duplicate = server.AddGlobal(cursor, 1);
            server.RemoveGlobal(duplicate);
            Assert.True(conn.Roundtrip() >= 0);
            Assert.True(ReferenceEquals(first, conn.Globals.CursorShapeManager) && first.IsAlive);
            Assert.Equal(2u, conn.Globals.GetAdvertisedVersion(cursor));
            server.RemoveGlobal(cursorId);
            Assert.True(conn.Roundtrip() >= 0);
            Assert.False(first.IsAlive);
            Assert.False(conn.Globals.HasCursorShape);
            Assert.Equal(0u, conn.Globals.GetBoundVersion(cursor));
            Assert.Equal(0u, conn.Globals.GetAdvertisedVersion(cursor));
            server.AddGlobal(cursor, 2);
            Assert.True(conn.Roundtrip() >= 0);
            Assert.True(conn.Globals.HasCursorShape);
            Assert.Equal(1u, conn.Globals.GetBoundVersion(cursor));
        }

        // Zero GCHandle leaks after WaylandConnection.Dispose().
        Assert.Equal(handlesBefore, WaylandDispatch.ActiveHandleCount, "GCHandle leak detected after WaylandConnection.Dispose()");
    }

    static void ValidateMessages(string ifaceName, string kind, WlMessage* messages, int count, HashSet<nint> validPointers)
    {
        for (int i = 0; i < count; i++)
        {
            WlMessage msg = messages[i];
            string? msgName = Utf8Z.Read(msg.Name);
            string? sig = Utf8Z.Read(msg.Signature);
            Assert.True(!string.IsNullOrEmpty(msgName), $"{ifaceName} {kind}[{i}] missing name");
            Assert.True(sig is not null, $"{ifaceName}.{msgName} missing signature");
            Assert.True(msg.Types != null, $"{ifaceName}.{msgName} Types pointer is null");

            int argCount = WaylandInterfaces.CountSignatureArgs(sig!);
            for (int a = 0; a < argCount; a++)
            {
                nint typePtr = (nint)msg.Types[a];
                if (typePtr != 0)
                    Assert.True(validPointers.Contains(typePtr), $"{ifaceName}.{msgName} types[{a}] points to unregistered WlInterface");
            }
        }
    }

    static void AppendMessages(StringBuilder canon, char kind, WlMessage* messages, int count, Dictionary<nint, int> index)
    {
        for (int i = 0; i < count; i++)
        {
            string sig = Utf8Z.Read(messages[i].Signature)!;
            canon.Append(kind).Append(' ').Append(Utf8Z.Read(messages[i].Name)).Append(' ').Append(sig);
            for (int a = 0, n = WaylandInterfaces.CountSignatureArgs(sig); a < n; a++)
            {
                nint type = (nint)messages[i].Types[a];
                canon.Append(CultureInfo.InvariantCulture, $" {(type == 0 ? -1 : index[type])}");
            }
            canon.Append('\n');
        }
    }

    static void AssertMessage(WlInterface* iface, bool isEvent, uint opcode, string expectedName, string expectedSig, params WlInterface*[] expectedPrefixTypes)
    {
        int count = isEvent ? iface->EventCount : iface->MethodCount;
        Assert.True(opcode < (uint)count, $"{Utf8Z.Read(iface->Name)} {(isEvent ? "event" : "request")} opcode {opcode} out of range (count {count})");
        WlMessage msg = (isEvent ? iface->Events : iface->Methods)[opcode];
        Assert.Equal(expectedName, Utf8Z.Read(msg.Name));
        Assert.Equal(expectedSig, Utf8Z.Read(msg.Signature));
        for (int i = 0; i < expectedPrefixTypes.Length; i++)
        {
            Assert.Equal((nint)expectedPrefixTypes[i], (nint)msg.Types[i],
                $"{Utf8Z.Read(iface->Name)}.{expectedName} types[{i}] mismatch");
        }
    }
}
