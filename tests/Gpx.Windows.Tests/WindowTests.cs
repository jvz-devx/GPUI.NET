using Gpx.Platform.Windows;
using Gpx.Platform.Windows.Rendering;
using Gpx.Testing;

namespace Gpx.Windows.Tests;

/// <summary>Minimal text document implementing the IME bridge, for synthetic WM_CHAR / IME tests.</summary>
sealed class TestInputHandler : IPlatformInputHandler
{
    public string Text = "";
    public Utf16Range Selection;
    public Utf16Range? Marked;
    public bool AcceptsTextInput => true;
    public Utf16Selection? SelectedTextRange(bool ignoreDisabledInput) => new(Selection, false);
    public Utf16Range? MarkedTextRange() => Marked;
    public string? TextForRange(Utf16Range range, out Utf16Range adjusted) { adjusted = range; return Text[range.Start..range.End]; }
    public void ReplaceTextInRange(Utf16Range? r, string text)
    {
        var range = r ?? Marked ?? Selection;
        Text = Text[..range.Start] + text + Text[range.End..];
        Selection = new(range.Start + text.Length, range.Start + text.Length);
        Marked = null;
    }
    public void ReplaceAndMarkTextInRange(Utf16Range? r, string text, Utf16Range? sel)
    {
        var range = r ?? Marked ?? Selection;
        Text = Text[..range.Start] + text + Text[range.End..];
        Marked = text.Length == 0 ? null : new Utf16Range(range.Start, range.Start + text.Length);
        var s = sel ?? new Utf16Range(text.Length, text.Length);
        Selection = new(range.Start + s.Start, range.Start + s.End);
    }
    public void UnmarkText() => Marked = null;
    public Bounds? BoundsForRange(Utf16Range range) => new Bounds(10 + range.Start * 8, 10, 8, 16);
    public int? CharacterIndexForPoint(Point point) => null;
}

#pragma warning disable CA1416 // every body runs only on Windows (W() registers a SKIP elsewhere)
static unsafe class WindowTests
{
    static WindowsPlatform P => Shared.Platform;

    static void W(TestRegistry t, string name, Action body)
    {
        if (OperatingSystem.IsWindows()) t.Test(name, body);
        else t.Skip(name, "Windows only (Win32 window/message loop)");
    }

    sealed class Harness : IDisposable
    {
        public readonly WindowsWindow Window;
        public readonly List<PlatformInput> Events = [];
        public readonly List<(Size Size, float Scale)> Resizes = [];
        public int Frames;
        public Func<PlatformInput, DispatchEventResult> Result = _ => DispatchEventResult.Unhandled;
        public Harness(Size? size = null)
        {
            Window = (WindowsWindow)P.OpenWindow(new WindowOptions { Title = "gpx-test", Show = false, Focus = false, Bounds = new Bounds(new Point(40, 40), size ?? new Size(320, 240)) });
            Window.OnInput = e => { Events.Add(e); return Result(e); };
            Window.OnResize = (s, f) => Resizes.Add((s, f));
            Window.OnRequestFrame = _ => Frames++;
        }
        public T Last<T>() where T : PlatformInput => (T)Events.Last(e => e is T);
        public void Dispose() => Window.Dispose();
    }

    static void PumpUntil(Func<bool> cond, int timeoutMs = 2000)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        while (!cond() && sw.ElapsedMilliseconds < timeoutMs) { P.PumpMessages(); Thread.Sleep(2); }
        P.PumpMessages();
    }

    public static void Register(TestRegistry t) => t.Group("window", t =>
    {
        W(t, "open/hidden window has hwnd, logical size, Win32Hwnd surface, renderer info", () =>
        {
            using var h = new Harness(new Size(320, 240));
            var w = h.Window;
            Assert.True(w.Hwnd != 0, "hwnd");
            Assert.Near(320, w.ContentSize.Width, 1.0f); Assert.Near(240, w.ContentSize.Height, 1.0f);
            Assert.Near(w.Dpi / 96f, w.ScaleFactor, 0.001f);
            Assert.Equal(SurfaceKind.Win32Hwnd, w.Surface.Kind);
            Assert.Equal(w.Hwnd, w.Surface.Handle0);
            Assert.True(w.Surface.Handle1 != 0, "hinstance");
            Console.WriteLine($"   renderer: {w.RendererInfo} fallback-reason: {w.RendererFallbackReason ?? "-"} dpi-awareness: {P.DpiAwareness}");
        });
        W(t, "mouse/click → move, down (count 1, logical px), up; second click counts 2", () =>
        {
            using var h = new Harness();
            h.Window.SimulateClick(new Point(50, 40));
            var down = h.Last<MouseDownEvent>();
            Assert.Equal(MouseButton.Left, down.Button);
            Assert.Near(50, down.Position.X, 1 / h.Window.ScaleFactor + 0.01f); Assert.Near(40, down.Position.Y, 1 / h.Window.ScaleFactor + 0.01f);
            Assert.Equal(1, down.ClickCount);
            Assert.True(h.Events.OfType<MouseUpEvent>().Count() == 1 && h.Events.OfType<MouseMoveEvent>().Any());
            h.Window.SimulateClick(new Point(50, 40));
            Assert.Equal(2, h.Last<MouseDownEvent>().ClickCount);
            Assert.Near(50, h.Window.MousePosition.X, 1f);
        });
        W(t, "mouse/wheel forward → +y lines at the cursor position", () =>
        {
            using var h = new Harness();
            var pt = new Gpx.Platform.Windows.Interop.POINT { x = (int)(30 * h.Window.ScaleFactor), y = (int)(20 * h.Window.ScaleFactor) };
            unsafe { Gpx.Platform.Windows.Interop.User32.ClientToScreen(h.Window.Hwnd, &pt); }
            h.Window.SendMessage(0x020A, (nuint)(120 << 16), WindowsWindow.MakeLParam(pt.x, pt.y));
            var e = h.Last<ScrollWheelEvent>();
            Assert.False(e.Delta.Precise);
            Assert.True(e.Delta.Delta.Y > 0 && e.Delta.Delta.X == 0, "delta " + e.Delta.Delta);
            Assert.Near(30, e.Position.X, 1f); Assert.Near(20, e.Position.Y, 1f);
        });
        W(t, "keys/unhandled keydown → KeyDown 'a' then WM_CHAR inserts text", () =>
        {
            using var h = new Harness();
            var doc = new TestInputHandler();
            h.Window.SetInputHandler(doc);
            h.Window.SimulateVirtualKey(0x41, 'a');
            var kd = h.Last<KeyDownEvent>();
            Assert.Equal("a", kd.Keystroke.Key);
            Assert.True(h.Events.OfType<KeyUpEvent>().Any(), "keyup");
            Assert.Equal("a", doc.Text);
        });
        W(t, "keys/handled keydown suppresses its WM_CHAR (bindings win over text)", () =>
        {
            using var h = new Harness();
            var doc = new TestInputHandler();
            h.Window.SetInputHandler(doc);
            h.Result = e => e is KeyDownEvent ? DispatchEventResult.Handled : DispatchEventResult.Unhandled;
            h.Window.SimulateVirtualKey(0x41, 'a');
            Assert.Equal("", doc.Text);
            h.Result = _ => DispatchEventResult.Unhandled;
            h.Window.SimulateVirtualKey(0x42, 'b');
            Assert.Equal("b", doc.Text);
        });
        W(t, "keys/named keys and surrogate pair text", () =>
        {
            using var h = new Harness();
            var doc = new TestInputHandler();
            h.Window.SetInputHandler(doc);
            h.Window.SimulateVirtualKey(0x09, '\t');
            Assert.Equal("tab", h.Last<KeyDownEvent>().Keystroke.Key);
            Assert.Equal("", doc.Text); // control chars never inserted
            h.Window.SimulateText("😀");
            Assert.Equal("😀", doc.Text);
        });
        W(t, "ime/marked text then commit (synthetic, our bridge only)", () =>
        {
            using var h = new Harness();
            var doc = new TestInputHandler { Text = "x", Selection = new(1, 1) };
            h.Window.SetInputHandler(doc);
            h.Window.SimulateImeComposition("にほ", 2);
            Assert.Equal("xにほ", doc.Text);
            Assert.Equal(new Utf16Range(1, 3), doc.Marked!.Value);
            int before = h.Events.OfType<KeyDownEvent>().Count();
            h.Window.SimulateVirtualKey(0x25); // left arrow while composing: goes to the IME, not to OnInput
            Assert.Equal(before, h.Events.OfType<KeyDownEvent>().Count());
            h.Window.SimulateImeCommit("日本");
            Assert.Equal("x日本", doc.Text);
            Assert.Null(doc.Marked);
            h.Window.SimulateVirtualKey(0x25);
            Assert.Equal(before + 1, h.Events.OfType<KeyDownEvent>().Count());
        });
        W(t, "dpi/WM_DPICHANGED updates scale, size and hit coordinates", () =>
        {
            using var h = new Harness(new Size(300, 200));
            uint newDpi = h.Window.Dpi == 144 ? 192u : 144u;
            float s = newDpi / 96f;
            var r = new Gpx.Platform.Windows.Interop.RECT { left = 100, top = 100, right = 100 + (int)(320 * s), bottom = 100 + (int)(260 * s) };
            unsafe { h.Window.SendMessage(0x02E0, (nuint)(newDpi | (newDpi << 16)), (nint)(&r)); }
            Assert.Near(s, h.Window.ScaleFactor, 0.001f);
            Assert.True(h.Resizes.Count > 0 && MathF.Abs(h.Resizes[^1].Scale - s) < 0.001f, "OnResize with new scale");
            h.Window.SendMessage(0x0201, 1, WindowsWindow.MakeLParam(150, 75));
            var down = h.Last<MouseDownEvent>();
            Assert.Near(150 / s, down.Position.X, 0.01f); Assert.Near(75 / s, down.Position.Y, 0.01f);
            h.Window.SendMessage(0x0202, 0, WindowsWindow.MakeLParam(150, 75));
        });
        W(t, "resize/Resize sets the logical content size and reports it", () =>
        {
            using var h = new Harness();
            h.Window.Resize(new Size(400, 260));
            Assert.Near(400, h.Window.ContentSize.Width, 1f); Assert.Near(260, h.Window.ContentSize.Height, 1f);
            Assert.True(h.Resizes.Count > 0);
            Assert.Near(400, h.Resizes[^1].Size.Width, 1f);
        });
        W(t, "frames/RequestFrame delivers one OnRequestFrame, idle delivers none", () =>
        {
            using var h = new Harness();
            P.PumpMessages();
            int start = h.Frames;
            h.Window.RequestFrame();
            PumpUntil(() => h.Frames > start, 1000);
            Assert.Equal(start + 1, h.Frames);
            Thread.Sleep(100); P.PumpMessages();
            Assert.Equal(start + 1, h.Frames);
        });
        W(t, "close/OnShouldClose veto, then close fires OnClose once", () =>
        {
            using var h = new Harness();
            int closed = 0; bool allow = false;
            h.Window.OnShouldClose = () => allow;
            h.Window.OnClose = () => closed++;
            h.Window.SendMessage(0x0010, 0, 0);
            Assert.Equal(0, closed);
            allow = true;
            h.Window.SendMessage(0x0010, 0, 0);
            Assert.Equal(1, closed);
            h.Window.Dispose(); h.Window.Dispose();
            Assert.Equal(1, closed);
        });
        W(t, "render/software fallback draws a scene and CaptureFrame reads it back (CPU, labelled)", () =>
        {
            // Lane W2: 100x80 was narrower than Windows' minimum tracking width for an overlapped window (VM: client clamped to 120 px,
            // "expected <100> but got <120>"); use a legal size and draw at the client size the window really has.
            using var h = new Harness(new Size(200, 120));
            Assert.True(h.Window.Renderer is SoftwareGdiRenderer || !h.Window.RendererInfo.IsSoftware, "fallback is labelled software");
            var dev = h.Window.DevicePixelSize;
            Console.WriteLine($"   client {dev.Width}x{dev.Height} device px at scale {h.Window.ScaleFactor}");
            var scene = new Scene { ViewportSize = dev, ScaleFactor = h.Window.ScaleFactor, ClearColor = Rgba.White };
            var red = new Rgba(1, 0, 0, 1);
            scene.Insert(new Quad { Bounds = new Bounds(10, 10, 40, 30), ContentMask = new Bounds(0, 0, dev.Width, dev.Height), Background = Background.Solid(red) });
            h.Window.Draw(scene);
            var img = h.Window.CaptureFrame()!;
            Assert.Equal(dev.Width, img.Width);
            var inside = img.GetPixel(30, 25); var outside = img.GetPixel(5, 5);
            Assert.True(inside.R > 0.95f && inside.G < 0.05f, "inside " + inside);
            Assert.True(outside.R > 0.95f && outside.G > 0.95f, "outside " + outside);
            Console.WriteLine($"   renderer: {h.Window.RendererInfo}");
        });
        W(t, "dispatcher/background dispatch and DispatchAfter run on the UI thread", () =>
        {
            int ui = Environment.CurrentManagedThreadId, ranOn = -1; bool after = false;
            var th = new Thread(() => P.Dispatcher.DispatchOnMainThread(() => ranOn = Environment.CurrentManagedThreadId));
            th.Start(); th.Join();
            PumpUntil(() => ranOn != -1);
            Assert.Equal(ui, ranOn);
            P.Dispatcher.DispatchAfter(TimeSpan.FromMilliseconds(30), () => after = true);
            PumpUntil(() => after, 1000);
            Assert.True(after, "DispatchAfter ran");
        });
        W(t, "clipboard/private clipboard with GPX_PASTEBOARD_NAME (never the user's)", () =>
        {
            Environment.SetEnvironmentVariable("GPX_PASTEBOARD_NAME", "gpx-windows-tests");
            Assert.True(WindowsPlatform.UsesPrivateClipboard);
            P.WriteClipboardText("hello π 😀");
            Assert.Equal("hello π 😀", P.ReadClipboardText());
        });
        W(t, "menus/menu command dispatches the item's action", () =>
        {
            using var h = new Harness();
            IAction? got = null;
            P.OnMenuAction = a => got = a;
            try
            {
                P.SetMenus([new PlatformMenu("File", [new PlatformMenuItem("Do It", new TestAction(), "Ctrl+D"), PlatformMenuItem.Separator])]);
                h.Window.SendMessage(0x0111, 1, 0); // WM_COMMAND id 1 = first item ever registered in this process
                Assert.True(got is TestAction, "action " + got);
            }
            finally { P.SetMenus([]); } // lane W3: a menu bar left behind shrank later windows' client areas (system/fullscreen in full runs)
        });

        W(t, "menus/validation: WM_INITMENUPOPUP greys out items whose action has no handler", () =>
        {
            using var h = new Harness();
            var saved = P.OnValidateMenuAction;
            try
            {
                P.OnValidateMenuAction = a => a is TestAction;
                P.SetMenus([new PlatformMenu("Edit", [new PlatformMenuItem("Handled", new TestAction()), new PlatformMenuItem("Unhandled", new OtherAction())])]);
                nint popup = Gpx.Platform.Windows.Interop.User32.GetSubMenu(Gpx.Platform.Windows.Interop.User32.GetMenu(h.Window.Hwnd), 0);
                h.Window.SendMessage(0x0117, (nuint)popup, 0); // WM_INITMENUPOPUP
                uint handled = Gpx.Platform.Windows.Interop.User32.GetMenuItemID(popup, 0), unhandled = Gpx.Platform.Windows.Interop.User32.GetMenuItemID(popup, 1);
                Assert.Equal(0u, Gpx.Platform.Windows.Interop.User32.GetMenuState(popup, handled, 0) & 1u);
                Assert.Equal(1u, Gpx.Platform.Windows.Interop.User32.GetMenuState(popup, unhandled, 0) & 1u);
            }
            finally { P.OnValidateMenuAction = saved; P.SetMenus([]); }
        });

        W(t, "dragdrop/WM_DROPFILES: an HDROP becomes FileDropEvent Entered(paths) → Pending → Submit at the drop point", () =>
        {
            using var h = new Harness();
            string[] paths = [@"C:\Windows\win.ini", @"C:\gpx test\ünïcode.txt"];
            var chars = string.Join("\0", paths) + "\0\0";
            int header = sizeof(Gpx.Platform.Windows.Interop.DROPFILES);
            nint mem = Gpx.Platform.Windows.Interop.Kernel32.GlobalAlloc(Gpx.Platform.Windows.Interop.Kernel32.GMEM_MOVEABLE, (nuint)(header + chars.Length * 2));
            var p = (byte*)Gpx.Platform.Windows.Interop.Kernel32.GlobalLock(mem);
            *(Gpx.Platform.Windows.Interop.DROPFILES*)p = new Gpx.Platform.Windows.Interop.DROPFILES { pFiles = (uint)header, pt = new Gpx.Platform.Windows.Interop.POINT { x = 30, y = 40 }, fWide = 1 };
            fixed (char* c = chars) Buffer.MemoryCopy(c, p + header, chars.Length * 2, chars.Length * 2);
            Gpx.Platform.Windows.Interop.Kernel32.GlobalUnlock(mem);
            h.Window.SendMessage(0x0233, (nuint)mem, 0); // WM_DROPFILES; the window frees the HDROP (DragFinish)
            var drops = h.Events.OfType<FileDropEvent>().ToList();
            Console.WriteLine("   drag-drop mode: " + P.DragDropMode + "; events: " + string.Join(", ", drops.Select(d => d.Phase + "@" + d.Position)));
            Assert.Equal(3, drops.Count);
            Assert.Equal(FileDropPhase.Entered, drops[0].Phase);
            Assert.True(drops[0].Paths is { } ep && ep.Paths.SequenceEqual(paths), "paths " + string.Join("|", drops[0].Paths?.Paths ?? []));
            Assert.Equal(FileDropPhase.Pending, drops[1].Phase);
            Assert.Equal(FileDropPhase.Submit, drops[2].Phase);
            var s = h.Window.ScaleFactor;
            Assert.True(MathF.Abs(drops[2].Position.X - 30 / s) < 0.01f && MathF.Abs(drops[2].Position.Y - 40 / s) < 0.01f, "position " + drops[2].Position);
        });

        if (OperatingSystem.IsWindows() && P.DragDropMode != "ole")
            t.Skip("dragdrop/OLE IDropTarget: a shell IDataObject for a real file drives Entered/Pending/Submit, DragLeave → Exited", "drag-drop mode " + P.DragDropMode);
        else W(t, "dragdrop/OLE IDropTarget: a shell IDataObject for a real file drives Entered/Pending/Submit, DragLeave → Exited", () =>
        {
            using var h = new Harness();
            var target = h.Window.DropTargetObject;
            Assert.True(target != null, "IDropTarget registered");
            var file = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "win.ini");
            Gpx.Platform.Windows.Interop.Unk* item = null, data = null;
            var iidItem = Gpx.Platform.Windows.Interop.Iid.IID_IShellItem;
            fixed (char* f = file) Gpx.Platform.Windows.Interop.Com.Hr(Gpx.Platform.Windows.Interop.FD.SHCreateItemFromParsingName(f, null, &iidItem, (void**)&item), "SHCreateItemFromParsingName");
            var bhid = Gpx.Platform.Windows.Interop.Ole.BHID_DataObject; var iidData = Gpx.Platform.Windows.Interop.Iid.IID_IDataObject;
            Gpx.Platform.Windows.Interop.Com.Hr(Gpx.Platform.Windows.Interop.Ole.BindToHandler(item, null, &bhid, &iidData, (void**)&data), "BindToHandler(BHID_DataObject)");
            try
            {
                var vt = *(nint**)target;
                var (ox, oy) = h.Window.ClientOriginOnScreen();
                var pt = new Gpx.Platform.Windows.Interop.POINTL { x = ox + 20, y = oy + 24 };
                uint effect = 0;
                h.Result = e => e is FileDropEvent { Phase: FileDropPhase.Submit } ? DispatchEventResult.Handled : DispatchEventResult.Unhandled;
                Assert.Equal(0, ((delegate* unmanaged[Stdcall]<void*, void*, uint, Gpx.Platform.Windows.Interop.POINTL, uint*, int>)vt[3])(target, data, 0, pt, &effect));
                Assert.Equal(1u, effect); // DROPEFFECT_COPY
                Assert.Equal(0, ((delegate* unmanaged[Stdcall]<void*, uint, Gpx.Platform.Windows.Interop.POINTL, uint*, int>)vt[4])(target, 0, pt, &effect));
                Assert.Equal(0, ((delegate* unmanaged[Stdcall]<void*, void*, uint, Gpx.Platform.Windows.Interop.POINTL, uint*, int>)vt[6])(target, data, 0, pt, &effect));
                Assert.Equal(1u, effect); // a target took the files → copy
                Assert.Equal(0, ((delegate* unmanaged[Stdcall]<void*, void*, uint, Gpx.Platform.Windows.Interop.POINTL, uint*, int>)vt[3])(target, data, 0, pt, &effect));
                Assert.Equal(0, ((delegate* unmanaged[Stdcall]<void*, int>)vt[5])(target));
                var drops = h.Events.OfType<FileDropEvent>().ToList();
                Console.WriteLine("   events: " + string.Join(", ", drops.Select(d => d.Phase + "@" + d.Position)));
                Assert.Equal("Entered,Pending,Submit,Entered,Exited", string.Join(",", drops.Select(d => d.Phase)));
                Assert.True(drops[0].Paths is { } ep && ep.Paths.Count == 1 && string.Equals(ep.Paths[0], file, StringComparison.OrdinalIgnoreCase), "path " + drops[0].Paths?.Paths.FirstOrDefault());
                var s = h.Window.ScaleFactor;
                Assert.True(MathF.Abs(drops[1].Position.X - 20 / s) < 0.01f && MathF.Abs(drops[1].Position.Y - 24 / s) < 0.01f, "position " + drops[1].Position);
            }
            finally { Gpx.Platform.Windows.Interop.Com.Release(data); Gpx.Platform.Windows.Interop.Com.Release(item); }
        });
    });
}

sealed record TestAction : IAction;
sealed record OtherAction : IAction;
#pragma warning restore CA1416
