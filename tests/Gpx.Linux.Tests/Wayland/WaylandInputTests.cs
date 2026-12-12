using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using System.Text;
using Gpx.Linux.Tests.Wayland;
using Gpx.Platform.Linux.Interop;
using Gpx.Platform.Linux.Wayland.Core;
using Gpx.Platform.Linux.Wayland.Input;
using Gpx.Platform.Linux.Wayland.Interop;

namespace Gpx.Linux.Tests;

internal static unsafe partial class WaylandInputTests
{
    const string SocketReason = "requires Linux libwayland-client and a local socketpair";

    internal static void Register(TestRegistry t) => t.Group("wayland-input", t =>
    {
        t.Test("cursor styles match shape protocol and Xcursor names", () =>
        {
            uint[] expected = [1,9,4,17,16,26,27,15,8,25,18,19,22,29,28,30,31,10,11,12,2];
            string[] names = ["default","text","pointer","grabbing","grab","ew-resize","ns-resize","not-allowed",
                "crosshair","w-resize","e-resize","n-resize","s-resize","nwse-resize","nesw-resize","col-resize",
                "row-resize","vertical-text","alias","copy","context-menu"];
            var styles = Enum.GetValues<CursorStyle>().Select(WaylandCursorShape.For).ToArray();
            Assert.SequenceEqual(expected, styles.Select(s => s.Shape));
            Assert.SequenceEqual(names, styles.Select(s => s.Names[0]));
            Assert.True(styles.All(s => s.Names.Length >= 2));
            Assert.Equal(21, styles.Select(s => s.Shape).Distinct().Count());
        });
        t.Test("button codes and click boundaries including timestamp wrap", () =>
        {
            MouseButton?[] buttons = [MouseButton.Left, MouseButton.Right, MouseButton.Middle,
                MouseButton.Navigate, MouseButton.Navigate, MouseButton.Navigate, MouseButton.Navigate];
            Assert.SequenceEqual(buttons, Enumerable.Range(0x110, 7).Select(i => WaylandButtonMap.Map((uint)i)));
            Assert.Null(WaylandButtonMap.Map(0x117));
            var clicks = new WaylandClicks();
            clicks.Enter(1);
            clicks.FocusEntered(1);
            Assert.Equal((1,true), clicks.Press(0x110, default, uint.MaxValue - 9));
            Assert.Equal((2,false), clicks.Press(0x110, new(5, 0), 390));
            Assert.Equal((1,false), clicks.Press(0x110, new(5, 0), 791));
            Assert.Equal((1,false), clicks.Press(0x110, new(11, 0), 800));
            Assert.Equal((1,false), clicks.Press(0x111, new(11, 0), 801));
            clicks.Enter(2);
            Assert.Equal((1,false), clicks.Press(0x111, new(11, 0), 802));
        });
        t.Test("scroll frame priority sign shift and axis stop", () =>
        {
            var a = new WaylandPointerAccumulator { Source = 0 };
            a.AxisValue(0, 7);
            a.Discrete(0, 1);
            a.Value120(0, 30);
            a.Value120(0, 30);
            var e = Assert.NotNull(a.Flush(default, new(Shift: true)));
            Assert.Equal(new ScrollDelta(new(-1.5f, 0), false), e.Delta);
            Assert.Null(a.Flush(default, default));
            a.Discrete(1, -2);
            Assert.Equal(new ScrollDelta(new(6,0), false), a.Flush(default, default)!.Delta);
            a.Source = 1;
            a.AxisValue(1, -4.25f);
            a.AxisValue(0, 3.5f);
            Assert.Equal(new ScrollDelta(new(4.25f,-3.5f), true), a.Flush(default, default)!.Delta);
            a.Stopped = true;
            Assert.Equal(TouchPhase.Ended, a.Flush(default, default)!.Phase);
        });
        t.Test("pinch phases absolute scale deltas and modal suppression", () =>
        {
            var target = new Target();
            var pinch = new WaylandPinchState(target);
            pinch.Begin(1, default, default);
            pinch.Update(1.25f, default, default);
            pinch.Update(1.5f, default, default);
            target.IsBlockedByModal = true;
            pinch.Update(2, default, default);
            target.IsBlockedByModal = false;
            pinch.End(default, default);
            pinch.Update(3, default, default);
            var events = target.Events.Cast<PinchEvent>().ToArray();
            Assert.SequenceEqual(new[]{TouchPhase.Started,TouchPhase.Moved,TouchPhase.Moved,TouchPhase.Ended}, events.Select(e => e.Phase));
            Assert.SequenceEqual(new[]{0f,0.25f,0.25f,0f}, events.Select(e => e.Delta));
        });
        t.Test("repeat interval delay zero and disabled", () =>
        {
            Assert.Equal(62_500_000L, WaylandRepeatSchedule.Default.IntervalNs);
            Assert.Equal(500_000_000L, WaylandRepeatSchedule.Default.InitialNs);
            Assert.Equal(0L, new WaylandRepeatSchedule(0, 100).IntervalNs);
            Assert.Equal(0L, new WaylandRepeatSchedule(-1, 100).InitialNs);
            Assert.Equal(1L, new WaylandRepeatSchedule(50, 0).InitialNs);
        });
        t.Test("clipboard MIME order typed entries normalization and serial gating", () =>
        {
            var item = new ClipboardItem(new ClipboardImage(ImageFormat.Png, [1,2]), new ClipboardString("hello","metadata"));
            var types = WaylandMime.Types(item).ToHashSet();
            Assert.True(WaylandMime.IsSelf(types));
            Assert.False(WaylandMime.IsSelf(new HashSet<string>{WaylandMime.Self + "0"}));
            Assert.Equal("text/plain;charset=utf-8", WaylandMime.Preferred(types));
            Assert.Equal("UTF8_STRING", WaylandMime.Preferred(new HashSet<string>{"text/plain","UTF8_STRING"}));
            Assert.Equal("image/png", WaylandMime.Preferred(new HashSet<string>{"image/gif","image/png"}));
            Assert.Null(WaylandMime.Preferred(new HashSet<string>{"text/html"}));
            Assert.Equal("a\nb\rc", WaylandMime.Decode("text/plain", "a\r\nb\rc"u8.ToArray()).Text);
            foreach (var f in new[]{ImageFormat.Png, ImageFormat.Jpeg, ImageFormat.Gif, ImageFormat.Webp})
            {
                var image = ClipboardItem.FromImage(new(f, [3,0,9]));
                Assert.Equal(image, WaylandMime.Decode(f.MimeType(), WaylandMime.Encode(image, f.MimeType())!));
            }
            var serials = new WaylandSerialTracker();
            serials.Update(WaylandSerialKind.MouseEnter, 10, 1);
            Assert.Null(serials.LatestInputSerial);
            serials.Update(WaylandSerialKind.KeyPress, 0, 1);
            Assert.Equal(0u, serials.LatestInputSerial);
        });
        t.Test("drop cancels stale reads and delivers accepted paths before submit", () =>
        {
            var host = new Target();
            var drag = new WaylandDragSession(host);
            var finishes = new List<bool>();
            long a = drag.Start(1, default, finishes.Add);
            drag.Leave();
            long b = drag.Start(1, default, finishes.Add);
            long c = drag.Start(1, default, finishes.Add);
            var uris = "#note\r\nfile:///one%20two\r\nhttps://example.test/x\r\n"u8.ToArray();
            drag.Received(a, uris);
            drag.Received(b, uris);
            drag.Motion(new(3, 5));
            drag.Drop();
            Assert.Equal(0, host.Events.Count);
            drag.Received(c, uris);
            var events = host.Events.Cast<FileDropEvent>().ToArray();
            Assert.SequenceEqual(new[]{FileDropPhase.Entered,FileDropPhase.Pending,FileDropPhase.Submit}, events.Select(e => e.Phase));
            Assert.Equal("/one two", events[0].Paths!.Paths.Single());
            Assert.Equal(new Point(3,5), events[2].Position);
            Assert.SequenceEqual(new[]{false,false,true}, finishes);
            c = drag.Start(1, default, finishes.Add);
            drag.Received(c, uris);
            drag.Leave();
            Assert.Equal(FileDropPhase.Exited, ((FileDropEvent)host.Events.Last()).Phase);
        });
        t.Test("IME batches byte ranges commits cursor and secure transitions", TextInput);
        t.Test("IME deletes UTF-8 around caret and ignores events after leave", Delete);
        t.SocketTest("socketpair/pointer capabilities clicks scrolling shapes and release",
            Env.IsLinux ? Live(Pointer) : null, SocketReason);
        t.SocketTest("socketpair/SHM cursor scale hotspot and hide",
            Env.IsLinux ? Live(ShmCursor, shape: false) : null, SocketReason);
        t.SocketTest("socketpair/keymap SCM_RIGHTS layout modifiers and timer repeat",
            Env.IsLinux ? Live(KeyboardWithComposeTable) : null, SocketReason);
        t.SocketTest("socketpair/clipboard and PRIMARY read write and self offers",
            Env.IsLinux ? Live(Clipboard) : null, SocketReason);
        t.SocketTest("socketpair/URI drop receive finish and UI dispatch",
            Env.IsLinux ? Live(Dnd) : null, SocketReason);
        t.SocketTest("socketpair/text input and activation request token lifecycle",
            Env.IsLinux ? Live(ImeActivation) : null, SocketReason);
    });

    sealed class Target : IWaylandInputTarget, IWaylandInputHost, IPlatformInputHandler
    {
        public nint WlSurfaceHandle { get; set; } = 1;
        public float ScaleFactor => 1.5f;
        public bool IsBlockedByModal { get; set; }
        public bool IsFocusedInputSecure { get; set; }
        public IPlatformInputHandler InputHandler => this;
        public readonly List<PlatformInput> Events = [];
        public readonly ConcurrentQueue<Action> Posted = new();
        public Exception? InputFault;
        public bool Focused, Consume;
        public int LayoutChanges, Unmarked;
        public string Text = "";
        public Utf16Range Selection;
        public Utf16Range? Mark, MarkSelection;
        public bool AcceptsTextInput => true;
        public DispatchEventResult DispatchInput(PlatformInput input)
        {
            if (InputFault is { } fault) throw fault;
            Events.Add(input);
            return Consume ? DispatchEventResult.Handled : DispatchEventResult.Unhandled;
        }
        public void SetKeyboardFocused(bool focused) => Focused = focused;
        public IWaylandInputTarget? TryFindTarget(nint handle) => IsSurfaceAlive(handle) ? this : null;
        public bool IsSurfaceAlive(nint handle) => handle == WlSurfaceHandle && handle != 0;
        public void PostToUi(Action work) => Posted.Enqueue(work);
        public void OnKeyboardLayoutChanged() => LayoutChanges++;
        public Utf16Selection? SelectedTextRange(bool ignoreDisabledInput) => new(Selection, false);
        public Utf16Range? MarkedTextRange() => Mark;
        public string? TextForRange(Utf16Range range, out Utf16Range adjusted)
        {
            adjusted = new(Math.Clamp(range.Start, 0, Text.Length), Math.Clamp(range.End, 0, Text.Length));
            return Text[adjusted.Start..adjusted.End];
        }
        public void ReplaceTextInRange(Utf16Range? range, string text)
        {
            var r = range ?? Mark ?? Selection;
            Text = Text[..r.Start] + text + Text[r.End..];
            Selection = new(r.Start + text.Length, r.Start + text.Length);
            Mark = null;
        }
        public void ReplaceAndMarkTextInRange(Utf16Range? range, string text, Utf16Range? selected)
        {
            ReplaceTextInRange(range, text);
            Mark = new(Selection.End - text.Length, Selection.End);
            MarkSelection = selected;
        }
        public void UnmarkText() { Mark = null; Unmarked++; }
        public Bounds? BoundsForRange(Utf16Range range) => new Bounds(2.2f, 4.1f, 1, 12);
        public int? CharacterIndexForPoint(Point point) => null;
    }

    sealed class Wire : ITextInputWire
    {
        public List<string> Calls = [];
        public uint Serial => (uint)Calls.Count(call => call == "commit");
        public void Enable() => Calls.Add("enable");
        public void Disable() => Calls.Add("disable");
        public void ContentType(uint hints, uint purpose) => Calls.Add($"content {hints} {purpose}");
        public void Rectangle(int x, int y, int w, int h) => Calls.Add($"rect {x} {y} {w} {h}");
        public void SurroundingText(string text, int cursor, int anchor) => Calls.Add($"text {text} {cursor} {anchor}");
        public void Commit() => Calls.Add("commit");
    }

    static void TextInput()
    {
        var host = new Target { IsFocusedInputSecure = true };
        var wire = new Wire();
        var serials = new WaylandSerialTracker();
        var ime = new WaylandTextInput(host, serials, wire);
        ime.Enter(1);
        Assert.SequenceEqual(new[]{"enable","content 192 8","rect 2 4 1 12","commit"}, wire.Calls);
        ime.UpdateCursorRectangle(new(2.5f, 4.2f, 1, 12));
        Assert.Equal(4, wire.Calls.Count);
        ime.Preedit("漢😀z", 3, 7);
        Assert.Equal("", host.Text);
        ime.Done(1);
        Assert.True(ime.IsComposing);
        Assert.Equal(new Utf16Range(1,3), host.MarkSelection);
        Assert.Equal("漢😀z", host.Text);
        ime.Done(2);
        Assert.Equal("", host.Text);
        Assert.Null(host.Mark);
        ime.CommitString("a");
        ime.Done(3);
        Assert.Equal("a", host.Text);
        Assert.True(host.Events.Single() is KeyDownEvent { Keystroke.Key: "a" });
        host.Consume = true;
        ime.CommitString("b");
        ime.Done(4);
        Assert.Equal("a", host.Text);
        ime.CommitString("世界");
        ime.Done(5);
        Assert.Equal("a世界", host.Text);
        Assert.Equal(2, host.Events.Count);
        ime.Preedit("😀", -1, -1);
        ime.Done(6);
        Assert.Null(host.MarkSelection);
        ime.ResetOnPointerPress();
        Assert.False(ime.IsComposing);
        Assert.Equal(1, host.Unmarked);
        Assert.True(wire.Calls.Contains("disable"));
        host.IsFocusedInputSecure = false;
        ime.Refresh();
        Assert.True(wire.Calls.Contains("content 0 0"));
        Assert.Equal(6u, serials.TryGet(WaylandSerialKind.InputMethod));
        ime.Leave(1);
        Assert.Equal("commit", wire.Calls.Last());
    }

    static void Delete()
    {
        var host = new Target { Text = "a😀漢z", Selection = new(3,3) };
        var wire = new Wire();
        var ime = new WaylandTextInput(host, new(), wire);
        ime.Enter(1);
        Assert.True(wire.Calls.Contains("text a😀漢z 5 5"));
        ime.DeleteSurrounding(4,3);
        Assert.Equal("a😀漢z", host.Text);
        ime.Done(1);
        Assert.Equal("az", host.Text);
        ime.CommitString("old");
        ime.Leave(1);
        ime.Done(2);
        Assert.Equal("az",host.Text);
        ime.Enter(1);
        uint enableSerial = wire.Serial;
        ime.Done(enableSerial);
        Assert.Equal("az", host.Text);
        Assert.Equal(0, WaylandTextInput.UnitsWithinBytes("😀", 3, false));

        host.Text = "x😀選漢y";
        host.Selection = new(3,4);
        ime.Refresh();
        Assert.True(wire.Serial > enableSerial);
        var before = wire.Calls.Count;
        ime.DeleteSurrounding(4,3);
        ime.CommitString("新");
        ime.Done(enableSerial);
        Assert.Equal("x新y", host.Text);
        Assert.Equal(before, wire.Calls.Count, "stale done applies edits but sends no new context");
    }

    // e2cf072
    internal static void RegisterRegressions(TestRegistry t) => t.SocketTest(
        "regress/wayland-input: every exception input callbacks throw reaches callback diagnostics once, in order, and later input still arrives",
        Env.IsLinux ? InputFaults : null, SocketReason);

    [SupportedOSPlatform("linux")]
    static void InputFaults()
    {
        using var fixture = new Fixture(shape: true);
        fixture.EnterPointer();
        fixture.Sync();
        var previousHook = CallbackDiagnostics.OnCallbackException;
        var reports = new List<Exception>();
        uint time = 12;
        try
        {
            CallbackDiagnostics.OnCallbackException = reports.Add;
            Prop.ForAll(g => g.List(1, 6, s => s.Int(0, 3) switch
            {
                0 => null,
                1 => new FormatException("Wayland input callback fault"),
                2 => new InvalidOperationException("fault " + s.Int(0, 99)),
                _ => (Exception)new ArgumentException("bad input"),
            }), faults =>
            {
                reports.Clear();
                int before = CallbackDiagnostics.CallbackExceptionCount, delivered = fixture.Target.Events.Count;
                foreach (var fault in faults)
                {
                    fixture.Target.InputFault = fault;
                    double x = 8.5 + time++ % 200;
                    fixture.Server.SendEvent(fixture.Pointer, WlPointerEvt.Motion, time, x, x + 1);
                    fixture.Server.SendEvent(fixture.Pointer, WlPointerEvt.Frame);
                    fixture.Sync();
                }
                fixture.Target.InputFault = null;
                var expected = faults.OfType<Exception>().ToArray();
                Assert.SequenceEqual(expected, reports);
                Assert.Equal(before + expected.Length, CallbackDiagnostics.CallbackExceptionCount);
                Assert.Equal(delivered + faults.Count(fault => fault is null), fixture.Target.Events.Count);
            }, cases: 40);
        }
        finally
        {
            fixture.Target.InputFault = null;
            CallbackDiagnostics.OnCallbackException = previousHook;
        }
    }

    [SupportedOSPlatform("linux")]
    static Action Live(Action<Fixture> scenario, bool shape = true) => () =>
    {
        int handles = WaylandDispatch.ActiveHandleCount;
        var errors = new List<Exception>();
        var previous = WaylandDispatch.OnException;
        WaylandDispatch.OnException = (_, e) => errors.Add(e);
        try
        {
            if (!shape && !WaylandNative.IsCursorAvailable) throw new TestSkippedException("requires libwayland-cursor");
            using var fixture = new Fixture(shape);
            scenario(fixture);
        }
        finally { WaylandDispatch.OnException = previous; }
        Assert.Equal(handles, WaylandDispatch.ActiveHandleCount, "all input dispatcher handles released");
        Assert.Equal(0, errors.Count, string.Join("\n", errors));
    };

    [SupportedOSPlatform("linux")]
    sealed class Fixture : IDisposable
    {
        internal readonly MockWaylandServer Server = new();
        internal readonly Target Target = new();
        internal readonly WaylandConnection Connection;
        internal readonly WaylandProxy Surface;
        internal readonly WaylandSeat Seat;
        internal readonly uint SeatId, Pointer, Keyboard;
        internal uint SurfaceId => Surface.ObjectId;
        internal Fixture(bool shape)
        {
            Server.AddGlobal("wl_compositor", 6);
            Server.AddGlobal("wl_seat", 9);
            if (shape) Server.AddGlobal("wp_cursor_shape_manager_v1", 1);
            else
            {
                Server.AddGlobal("wl_shm", 1);
                Server.OnRequest = r => { foreach (int fd in r.Fds) LibC.close(fd); };
            }
            Server.AddGlobal("zwp_pointer_gestures_v1", 3);
            Server.AddGlobal("wl_data_device_manager", 3);
            Server.AddGlobal("zwp_primary_selection_device_manager_v1", 1);
            Server.AddGlobal("zwp_text_input_manager_v3", 1);
            Server.AddGlobal("xdg_activation_v1", 1);
            Server.Start();
            Connection = WaylandConnection.ConnectToFd(Server.TakeClientFd());
            Surface = Connection.Globals.Compositor!.MarshalNewObject(WlCompositorOp.CreateSurface, WaylandInterfaces.WlSurface);
            Target.WlSurfaceHandle = Surface.Handle;
            Seat = new(Connection, Target);
            Sync();
            var bind = Server.ReceivedRequests.Last(r => r.Interface == "wl_registry" && BoundInterface(r) == "wl_seat");
            var reader = new WaylandWireReader(bind.Payload);
            reader.ReadUInt(); reader.ReadString(); reader.ReadUInt();
            SeatId = reader.ReadNewId();
            Server.SendEvent(SeatId, WlSeatEvt.Capabilities, 3);
            Sync(); Sync();
            Pointer = Child(SeatId, WlSeatOp.GetPointer);
            Keyboard = Child(SeatId, WlSeatOp.GetKeyboard);
        }

        static string? BoundInterface(MockClientRequest request)
        {
            var r = new WaylandWireReader(request.Payload);
            r.ReadUInt();
            return r.ReadString();
        }

        internal void Sync() => Assert.True(Connection.Roundtrip() >= 0, $"Wayland display error {Connection.GetError()}");
        internal uint Child(uint parent, uint op) => Server.Last(parent, op).Reader().ReadNewId();
        internal void EnterPointer() => Server.SendEvent(Pointer, WlPointerEvt.Enter, 11, SurfaceId, 2.5, 3.75);
        internal void Button(uint serial, uint state) => Server.SendEvent(Pointer, WlPointerEvt.Button, serial, 100, 0x110, state);
        internal void Offer(uint device, uint offer, params string[] mimes)
        {
            Server.SendEvent(device, 0, offer);
            foreach (var mime in mimes) Server.SendEvent(offer, 0, mime);
        }
        public void Dispose()
        {
            Seat.Dispose();
            Surface.MarshalDestroy(WlSurfaceOp.Destroy);
            Connection.Dispose();
            Server.Dispose();
        }
    }

    [SupportedOSPlatform("linux")]
    static void Pointer(Fixture f)
    {
        uint device = f.Child(f.Connection.Globals.CursorShapeManager!.ObjectId, WpCursorShapeManagerV1Op.GetPointer);
        f.Seat.SetCursorStyle(CursorStyle.IBeam);
        f.EnterPointer();
        f.Server.SendEvent(f.Pointer, WlPointerEvt.Motion, 12, 8.5, 9.5);
        f.Server.SendEvent(f.Keyboard, WlKeyboardEvt.Enter, 13, f.SurfaceId, Array.Empty<uint>());
        f.Button(14, 1);
        f.Server.SendEvent(f.Pointer, WlPointerEvt.AxisSource, 0);
        f.Server.SendEvent(f.Pointer, WlPointerEvt.AxisValue120, 0, 120);
        f.Sync();
        Assert.False(f.Target.Events.OfType<ScrollWheelEvent>().Any());
        f.Server.SendEvent(f.Pointer, WlPointerEvt.Frame);
        f.Button(15, 0);
        f.Sync();
        Assert.Equal(new Point(2.5f,3.75f), ((MouseMoveEvent)f.Target.Events.First()).Position);
        Assert.Equal(new Point(8.5f,9.5f), f.Target.Events.OfType<MouseDownEvent>().Single().Position);
        Assert.Equal(true, f.Target.Events.OfType<MouseDownEvent>().Single().FirstMouse);
        Assert.Equal(14u, f.Connection.Serials.LatestInputSerial);
        Assert.Equal(new ScrollDelta(new(0,-3), false), f.Target.Events.OfType<ScrollWheelEvent>().Single().Delta);
        var shape = f.Server.Last(device,WpCursorShapeDeviceV1Op.SetShape).Reader();
        Assert.Equal(11u, shape.ReadUInt()); Assert.Equal(9u, shape.ReadUInt());
        uint pinch = new WaylandWireReader(f.Server.ReceivedRequests.Single(r => r.Interface == "zwp_pointer_gestures_v1" && r.Opcode == 1).Payload).ReadNewId();
        f.Server.SendEvent(pinch, 0, 17, 100, f.SurfaceId, 2);
        f.Server.SendEvent(pinch, 1, 101, 0.0, 0.0, 1.5, 0.0);
        f.Server.SendEvent(pinch, 2, 18, 102, 0);
        f.Sync();
        Assert.SequenceEqual(new[]{0f,0.5f,0f}, f.Target.Events.OfType<PinchEvent>().Select(e => e.Delta));
        f.Target.IsBlockedByModal = true;
        f.EnterPointer(); f.Button(16, 1);
        f.Sync(); f.Sync();
        shape = f.Server.Last(device, WpCursorShapeDeviceV1Op.SetShape).Reader();
        shape.ReadUInt(); Assert.Equal(1u, shape.ReadUInt());
        Assert.Equal(1, f.Target.Events.OfType<MouseDownEvent>().Count());
        f.Server.SendEvent(f.SeatId, WlSeatEvt.Capabilities, 0);
        f.Sync(); f.Sync();
        Assert.Equal(1, f.Server.Requests(device, WpCursorShapeDeviceV1Op.Destroy).Length);
        Assert.Equal(1, f.Server.Requests(f.Pointer, WlPointerOp.Release).Length);
        Assert.Equal(1, f.Server.Requests(f.Keyboard, WlKeyboardOp.Release).Length);
    }

    [SupportedOSPlatform("linux")]
    static void ShmCursor(Fixture f)
    {
        f.Seat.SetCursorStyle(CursorStyle.IBeam);
        f.EnterPointer();
        f.Sync(); f.Sync();
        var cursor = f.Server.Last(f.Pointer, WlPointerOp.SetCursor).Reader();
        Assert.Equal(11u, cursor.ReadUInt());
        uint surface = cursor.ReadObject();
        Assert.NotEqual(0u, surface);
        int x = cursor.ReadInt(), y = cursor.ReadInt();
        Assert.True(x >= 0 && y >= 0);
        var scale = f.Server.Requests(surface, WlSurfaceOp.SetBufferScale).Single().Reader();
        Assert.Equal(2, scale.ReadInt());
        Assert.Equal(1, f.Server.Requests(surface, WlSurfaceOp.Attach).Length);
        Assert.Equal(1, f.Server.Requests(surface, WlSurfaceOp.Commit).Length);
        f.Seat.SetCursorStyle(null);
        f.Sync();
        cursor = f.Server.Last(f.Pointer,WlPointerOp.SetCursor).Reader();
        Assert.Equal(11u,cursor.ReadUInt());
        Assert.Equal(0u,cursor.ReadObject());
    }

    [LibraryImport("libc.so.6", StringMarshalling = StringMarshalling.Utf8)]
    private static partial int memfd_create(string name, uint flags);

    [LibraryImport("libc.so.6", StringMarshalling = StringMarshalling.Utf8)]
    private static partial int setenv(string key, string value, int overwrite);
    [LibraryImport("libc.so.6", StringMarshalling = StringMarshalling.Utf8)]
    private static partial int unsetenv(string key);
    [LibraryImport("libc.so.6", StringMarshalling = StringMarshalling.Utf8)]
    private static partial nint getenv(string key);

    [SupportedOSPlatform("linux")]
    static void KeyboardWithComposeTable(Fixture f)
    {
        const string varName = "XCOMPOSEFILE";
        string? original = Marshal.PtrToStringUTF8(getenv(varName));
        int fd = memfd_create("gpx-wl3-compose", 1);
        Assert.True(fd >= 0);
        try
        {
            byte[] table = Encoding.UTF8.GetBytes("<dead_acute> <a> : \"á\" aacute\n");
            fixed (byte* p = table) Assert.Equal((nint)table.Length, LibC.write(fd,p,(nuint)table.Length));
            Assert.Equal(0, setenv(varName, $"/proc/self/fd/{fd}", 1));
            Keyboard(f);
        }
        finally
        {
            if (original == null) unsetenv(varName); else setenv(varName, original, 1);
            LibC.close(fd);
        }
    }

    [SupportedOSPlatform("linux")]
    internal static void SendKeymap(MockWaylandServer server, uint keyboard)
    {
        const string keymap = """
            xkb_keymap {
                xkb_keycodes "test" { minimum = 8; maximum = 255; <AC01> = 38; <DEAD> = 39; };
                xkb_types "test" { type "TWO_LEVEL" { modifiers = Shift; map[Shift] = Level2; }; };
                xkb_compatibility "test" {};
                xkb_symbols "test" {
                    name[Group1] = "English"; name[Group2] = "Second";
                    key <DEAD> { [ dead_acute ] };
                    key <AC01> { type="TWO_LEVEL", repeat=yes, symbols[Group1]=[a,A], symbols[Group2]=[b,B] };
                };
            };
            """;
        byte[] bytes = Encoding.ASCII.GetBytes(keymap + "\0");
        int fd = memfd_create("gpx-wl3-keymap", 1);
        Assert.True(fd >= 0);
        try
        {
            fixed (byte* p = bytes) Assert.Equal((nint)bytes.Length, LibC.write(fd,p,(nuint)bytes.Length));
            server.SendWithFds(keyboard, WlKeyboardEvt.Keymap, [fd], 1, (uint)bytes.Length);
        }
        finally { LibC.close(fd); }
    }

    [SupportedOSPlatform("linux")]
    static void Keyboard(Fixture f)
    {
        SendKeymap(f.Server, f.Keyboard);
        f.Server.SendEvent(f.Keyboard, WlKeyboardEvt.Enter, 2, f.SurfaceId, Array.Empty<uint>());
        f.Server.SendEvent(f.Keyboard, WlKeyboardEvt.RepeatInfo, 20, 1);
        void Modifiers(uint shift, uint group) => f.Server.SendEvent(f.Keyboard, WlKeyboardEvt.Modifiers, 3, shift, 0, 0, group);
        void Key(uint state, uint key = 30) => f.Server.SendEvent(f.Keyboard, WlKeyboardEvt.Key, 4, 100, key, state);
        Modifiers(1,0); Key(1); f.Sync();
        Assert.True(f.Target.Focused);
        Assert.Equal("English", f.Seat.KeyboardLayout);
        Assert.Equal("A", f.Target.Text);
        Assert.True(f.Target.Events.OfType<KeyDownEvent>().Single() is { Keystroke.Key: "a", Keystroke.Modifiers.Shift: true });
        LibC.PollFd timer = new() { fd = f.Seat.RepeatTimerFd, events = WaylandLibC.POLLIN };
        Assert.Equal(1, LibC.poll(&timer, 1, 2000));
        f.Seat.OnRepeatTimerReady();
        Assert.True(f.Target.Events.OfType<KeyDownEvent>().Last().IsHeld);
        Key(0); Modifiers(0,1); f.Sync();
        Assert.Equal(0, LibC.poll(&timer, 1, 80));
        Assert.Equal("Second", f.Seat.KeyboardLayout);
        Assert.Equal(2, f.Target.LayoutChanges);
        Key(1); f.Sync();
        Assert.True(f.Target.Text.EndsWith("b", StringComparison.Ordinal));
        Key(0); Modifiers(0,0);
        Key(1,31); Key(0,31); f.Sync();
        Assert.True(f.Target.Mark.HasValue);
        Key(1); f.Sync();
        Assert.True(f.Target.Text.EndsWith("á", StringComparison.Ordinal));
        Assert.Null(f.Target.Mark);
        f.Server.SendEvent(f.Keyboard, WlKeyboardEvt.Leave, 6, f.SurfaceId);
        f.Sync();
        Assert.False(f.Target.Focused);
        Assert.Equal(0, LibC.poll(&timer, 1, 80));
    }

    [SupportedOSPlatform("linux")]
    static void Clipboard(Fixture f)
    {
        uint offer = 0xff000000;
        int* pipe = stackalloc int[2];
        foreach (bool primary in new[]{false,true})
        {
            var clipboard = primary ? f.Seat.Primary! : f.Seat.Clipboard!;
            uint manager = (primary ? f.Connection.Globals.PrimarySelectionManager : f.Connection.Globals.DataDeviceManager)!.ObjectId;
            uint device = f.Child(manager,1);
            uint selection = primary ? ZwpPrimarySelectionDeviceV1Evt.Selection : WlDataDeviceEvt.Selection;
            var text = primary ? new string('é', 100_000) : "local";
            var item = ClipboardItem.FromStringWithMetadata(text,"meta");
            if (!primary)
            {
                clipboard.Write(item);
                f.Sync();
                Assert.Equal(0, f.Server.Requests(manager, 0).Length);
                Assert.True(ReferenceEquals(item, clipboard.Read()));
                f.EnterPointer(); f.Button(20,1); f.Sync();
            }
            clipboard.Write(item); f.Sync();
            uint src = f.Child(manager,0);
            var claim = f.Server.Last(device, primary ? 0u : 1u).Reader();
            Assert.Equal(src, claim.ReadObject()); Assert.Equal(20u, claim.ReadUInt());
            uint self = offer++;
            f.Offer(device,self,WaylandMime.Self,"text/plain");
            f.Server.SendEvent(device, selection, self);
            f.Sync();
            Assert.True(ReferenceEquals(item, clipboard.Read()));
            Assert.Equal(0, f.Server.Requests(self, primary ? 0u : 1u).Length);

            Assert.Equal(0, WaylandTransfer.pipe2(pipe, LibC.EFD_CLOEXEC | LibC.EFD_NONBLOCK));
            try { f.Server.SendWithFds(src, primary ? 0u : 1u, [pipe[1]], "text/plain"); }
            finally { LibC.close(pipe[1]); }
            f.Sync();
            Assert.Equal(text, Encoding.UTF8.GetString(WaylandTransfer.ReadAndClose(pipe[0])!));
            uint external = offer++;
            f.Offer(device,external,"text/plain;charset=utf-8");
            f.Server.SendEvent(device, selection, external);
            f.Sync();
            f.Server.OnRequest = r =>
            {
                foreach (int descriptor in r.Fds) WaylandTransfer.WriteAndClose(descriptor, "remote\r\ntext"u8.ToArray());
            };
            var read = clipboard.ReadAsync();
            Assert.True(read.Wait(6000));
            Assert.Equal("remote\ntext", read.Result?.Text);
            f.Sync();
            var receive = f.Server.Requests(external,primary ? 0u : 1u).Single().Reader();
            Assert.Equal("text/plain;charset=utf-8", receive.ReadString());
            f.Server.OnRequest = null;
        }
    }

    [SupportedOSPlatform("linux")]
    static void Dnd(Fixture f)
    {
        uint device = f.Child(f.Connection.Globals.DataDeviceManager!.ObjectId,1);
        const uint offer = 0xff000000;
        f.Server.OnRequest = r =>
        {
            foreach (int fd in r.Fds) WaylandTransfer.WriteAndClose(fd, "file:///test%20dir/x\r\n"u8.ToArray());
        };
        f.Offer(device,offer,"text/uri-list");
        f.Server.SendEvent(device, WlDataDeviceEvt.Enter, 4, f.SurfaceId, 1.0, 2.0, offer);
        f.Server.SendEvent(offer, WlDataOfferEvt.Action, 1);
        f.Server.SendEvent(device, WlDataDeviceEvt.Motion, 5, 3.5, 4.5);
        f.Server.SendEvent(device, WlDataDeviceEvt.Drop);
        f.Sync();
        Assert.True(SpinWait.SpinUntil(() => !f.Target.Posted.IsEmpty, 6000), "URI read posted to UI");
        while (f.Target.Posted.TryDequeue(out var callback)) callback();
        f.Sync();
        Assert.SequenceEqual(new[]{FileDropPhase.Entered,FileDropPhase.Pending,FileDropPhase.Submit},
            f.Target.Events.Cast<FileDropEvent>().Select(e => e.Phase));
        Assert.Equal("/test dir/x", ((FileDropEvent)f.Target.Events[0]).Paths!.Paths.Single());
        Assert.Equal(1, f.Server.Requests(offer,WlDataOfferOp.Finish).Length);
        Assert.Equal(1, f.Server.Requests(offer,WlDataOfferOp.Destroy).Length);
    }

    [SupportedOSPlatform("linux")]
    static void ImeActivation(Fixture f)
    {
        uint ime = f.Child(f.Connection.Globals.TextInputManager!.ObjectId,1);
        f.Target.IsFocusedInputSecure = true;
        f.Server.SendEvent(ime, ZwpTextInputV3Evt.Enter, f.SurfaceId);
        f.Server.SendEvent(ime, ZwpTextInputV3Evt.PreeditString, "漢😀", 3, 7);
        f.Sync();
        Assert.Equal("",f.Target.Text);
        f.Server.SendEvent(ime, ZwpTextInputV3Evt.Done, 1);
        f.Sync();
        Assert.Equal("漢😀", f.Target.Text);
        Assert.Equal(new Utf16Range(1,3), f.Target.MarkSelection);
        f.Server.SendEvent(ime, ZwpTextInputV3Evt.CommitString, "完成");
        f.Server.SendEvent(ime, ZwpTextInputV3Evt.Done, 1);
        f.Server.SendEvent(ime, ZwpTextInputV3Evt.Leave, f.SurfaceId);
        f.Sync(); f.Sync();
        Assert.Equal("完成",f.Target.Text);
        Assert.Equal(1, f.Server.Requests(ime,ZwpTextInputV3Op.Disable).Length);
        var content = f.Server.Requests(ime,ZwpTextInputV3Op.SetContentType).Single().Reader();
        Assert.Equal(192u,content.ReadUInt()); Assert.Equal(8u,content.ReadUInt());
        Assert.Equal(0, f.Server.Requests(ime,ZwpTextInputV3Op.SetSurroundingText).Length);

        using var activation = new WaylandActivation(f.Connection, f.Seat, f.Target, "gpx.test");
        f.EnterPointer(); f.Button(42,1); f.Sync();
        activation.RequestActivation(f.Surface.Handle);
        f.Sync();
        var manager = f.Connection.Globals.XdgActivation!.ObjectId;
        var token = f.Child(manager,XdgActivationV1Op.GetActivationToken);
        var serial = f.Server.Requests(token,XdgActivationTokenV1Op.SetSerial).Single().Reader();
        Assert.Equal(42u, serial.ReadUInt());
        var app = f.Server.Requests(token,XdgActivationTokenV1Op.SetAppId).Single().Reader();
        Assert.Equal("gpx.test", app.ReadString());
        f.Server.SendEvent(token, XdgActivationTokenV1Evt.Done, "grant");
        f.Sync(); f.Sync();
        Assert.Equal(1, f.Server.Requests(token,XdgActivationTokenV1Op.Destroy).Length);
        var activate = f.Server.Requests(manager,XdgActivationV1Op.Activate).Single().Reader();
        Assert.Equal("grant",activate.ReadString()); Assert.Equal(f.SurfaceId,activate.ReadObject());
        string? grant = null;
        activation.RequestTokenForExternalLaunch(t => grant = t);
        f.Sync();
        token = f.Child(manager,XdgActivationV1Op.GetActivationToken);
        f.Server.SendEvent(token, XdgActivationTokenV1Evt.Done, "launcher");
        f.Sync();
        Assert.Equal("launcher",grant);
    }
}

