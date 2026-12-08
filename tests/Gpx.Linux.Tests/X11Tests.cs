using System.Runtime.Versioning;
using Gpx.Platform.Linux;
using Gpx.Platform.Linux.Rendering;
using Gpx.Testing;

namespace Gpx.Linux.Tests;

/// <summary>Real X11 windows on the test host's own Xvfb display: map/focus, CPU-fallback presentation read back from the X
/// server, resize, close protocol, XTEST input via xdotool aimed at our window id, clipboard between two X connections, idle.</summary>
static class X11Tests
{
    public static void Register(TestRegistry t)
    {
        if (!OperatingSystem.IsLinux()) { t.Skip("x11/*", "Linux only"); return; }
        if (!Env.HasDisplay) { t.Skip("x11/*", "no DISPLAY (run under xvfb-run)"); return; }
        t.Group("x11", Linux);
    }

    static LinuxPlatform? s_p;
    [SupportedOSPlatform("linux")] static LinuxPlatform P => s_p ??= new LinuxPlatform();

    [SupportedOSPlatform("linux")]
    sealed class Probe : IDisposable
    {
        public readonly X11Window W;
        public readonly List<PlatformInput> Inputs = [];
        public int Frames, Resizes, CloseRequests, Closed;
        public bool? Active;
        public Func<bool> AllowClose = () => true;
        public Func<PlatformInput, DispatchEventResult> Result = _ => DispatchEventResult.Handled;
        public Probe(string title, int w = 320, int h = 200, bool software = true)
        {
            W = P.OpenX11Window(new WindowOptions { Title = title, Bounds = new Bounds(40, 40, w, h), BackgroundColor = Rgba.FromRgb(0x101010),
                Renderer = software ? RendererPreference.CoreGraphics : RendererPreference.Auto });
            W.OnInput = e => { Inputs.Add(e); return Result(e); };
            W.OnRequestFrame = _ => Frames++;
            W.OnResize = (_, _) => Resizes++;
            W.OnActiveStatusChange = a => Active = a;
            W.OnShouldClose = () => { CloseRequests++; return AllowClose(); };
            W.OnClose = () => Closed++;
            Assert.True(P.RunUntil(() => W.IsMapped && Active == true, TimeSpan.FromSeconds(5)), $"window mapped ({W.IsMapped}) and focused ({Active})");
        }
        public T Wait<T>(Func<T, bool>? pred = null, int ms = 3000) where T : PlatformInput
        {
            T? hit = null;
            P.RunUntil(() => (hit = Inputs.OfType<T>().FirstOrDefault(e => pred?.Invoke(e) ?? true)) is not null, TimeSpan.FromMilliseconds(ms));
            return hit ?? throw new AssertionException($"no {typeof(T).Name} arrived; got [{string.Join(", ", Inputs.Select(i => i.GetType().Name))}]");
        }
        public void Dispose() { W.Dispose(); P.PumpEvents(); }
    }

    [SupportedOSPlatform("linux")]
    static void Linux(TestRegistry t)
    {
        t.Test("platform/display facts", () =>
        {
            Report.Add("x11.display", P.DisplayName);
            Report.Add("x11.scale_factor", $"{P.ScaleFactor} ({P.ScaleSource})");
            Report.Add("x11.keyboard", P.KeyboardBackend);
            Report.Add("x11.detectable_autorepeat", P.DetectableAutoRepeat);
            Assert.Equal("linux-x11", P.Name);
            Assert.True(P.KeyboardBackend.StartsWith("xkbcommon-x11"), P.KeyboardBackend);
        });
        t.Test("window/open map focus surface", () =>
        {
            using var p = new Probe("gpx-open");
            Assert.True(p.W.IsActive);
            Assert.Equal(new Size(320, 200), p.W.ContentSize);
            Assert.Equal(SurfaceKind.XlibWindow, p.W.Surface.Kind);
            Assert.Equal(P.Display, p.W.Surface.Handle0);
            Assert.Equal(p.W.XWindow, p.W.Surface.Handle1);
            Assert.True(p.Frames >= 1, "map forces a first frame request");
        });
        t.Test("window/software fallback presents pixels the X server shows", () =>
        {
            using var p = new Probe("gpx-pixels");
            Assert.True(p.W.RendererInfo.IsSoftware && p.W.RendererInfo.Renderer == "software-x11", p.W.RendererInfo.ToString());
            var red = Rgba.FromRgb(0xe03020);
            p.W.Draw(Pixels.QuadScene(p.W.DevicePixelSize, Rgba.FromRgb(0x2040a0), new Bounds(100, 50, 80, 60), red));
            var img = p.W.CaptureFromServer()!;
            Assert.Equal(320, img.Width);
            Assert.True(Pixels.Near(Pixels.At(img, 140, 80), red), "quad " + Pixels.Hex(Pixels.At(img, 140, 80)));
            Assert.True(Pixels.Near(Pixels.At(img, 10, 10), Rgba.FromRgb(0x2040a0)), "clear " + Pixels.Hex(Pixels.At(img, 10, 10)));
            var cap = p.W.CaptureFrame()!;
            Assert.True(Pixels.Near(Pixels.At(cap, 140, 80), red), "renderer capture agrees");
        });
        t.Test("window/resize delivers OnResize and new content size", () =>
        {
            using var p = new Probe("gpx-resize");
            p.W.Resize(new Size(400, 260));
            Assert.True(P.RunUntil(() => p.Resizes > 0, TimeSpan.FromSeconds(3)), "ConfigureNotify");
            Assert.Equal(new Size(400, 260), p.W.ContentSize);
            Assert.Equal(new IntSize(400, 260), p.W.DevicePixelSize);
        });
        t.Test("window/WM_DELETE_WINDOW asks OnShouldClose", () =>
        {
            using var p = new Probe("gpx-close");
            using var other = new LinuxPlatform();
            p.AllowClose = () => false;
            SendDelete(other, p.W.XWindow);
            Assert.True(P.RunUntil(() => p.CloseRequests == 1, TimeSpan.FromSeconds(3)), "close request seen");
            Assert.Equal(0, p.Closed);
            p.AllowClose = () => true;
            SendDelete(other, p.W.XWindow);
            Assert.True(P.RunUntil(() => p.Closed == 1, TimeSpan.FromSeconds(3)), "closed after allowing");
        });
        t.Test("input/xdotool click → mouse down/up at the right place", () =>
        {
            if (!Env.HasXdotool) throw new AssertionException("xdotool not on PATH");
            using var p = new Probe("gpx-click");
            Xdo.Click(p.W, 120, 70);
            var down = p.Wait<MouseDownEvent>();
            var up = p.Wait<MouseUpEvent>();
            Assert.Equal(MouseButton.Left, down.Button);
            Assert.Near(120, down.Position.X, 1.01f); Assert.Near(70, down.Position.Y, 1.01f);
            Assert.Equal(1, down.ClickCount);
            Assert.Near(120, up.Position.X, 1.01f);
            // agent L2: with XInput 2 the press arrives as XI_ButtonPress (core ButtonPress when GPX_X11_XINPUT2=0 or no XI2).
            Assert.True(p.W.EventCounts.GetValueOrDefault(P.X11!.XInput2 is null ? "button-press" : "xi2-button-press") >= 1, "came through X ButtonPress (" + P.PointerBackend + ")");
            p.Inputs.Clear();
            P.RunUntil(() => false, TimeSpan.FromMilliseconds(450)); // past the double-click interval of the first click
            Xdo.Run("click", "--repeat", "2", "--delay", "80", "1");
            P.RunUntil(() => p.Inputs.OfType<MouseDownEvent>().Count() >= 2, TimeSpan.FromSeconds(3));
            var downs = p.Inputs.OfType<MouseDownEvent>().ToArray();
            Assert.Equal(2, downs.Length);
            Assert.Equal(2, downs[1].ClickCount, "double click");
            p.Inputs.Clear();
            P.RunUntil(() => false, TimeSpan.FromMilliseconds(450));
            Xdo.Run("click", "3");
            Assert.Equal(MouseButton.Right, p.Wait<MouseDownEvent>().Button);
        });
        t.Test("input/xdotool wheel → scroll lines", () =>
        {
            if (!Env.HasXdotool) throw new AssertionException("xdotool not on PATH");
            using var p = new Probe("gpx-wheel");
            Xdo.Run("mousemove", "--window", p.W.XWindow.ToString(), "50", "50");
            Xdo.Run("click", "5");
            var s = p.Wait<ScrollWheelEvent>();
            Assert.Equal(new Point(0, -1), s.Delta.Delta);
            Assert.False(s.Delta.Precise);
            p.Inputs.Clear();
            Xdo.Run("click", "4");
            Assert.Equal(new Point(0, 1), p.Wait<ScrollWheelEvent>().Delta.Delta);
        });
        t.Test("input/xdotool motion and leave", () =>
        {
            if (!Env.HasXdotool) throw new AssertionException("xdotool not on PATH");
            using var p = new Probe("gpx-motion");
            Xdo.Run("mousemove", "--window", p.W.XWindow.ToString(), "30", "30");
            Xdo.Run("mousemove", "--window", p.W.XWindow.ToString(), "90", "60");
            var m = p.Wait<MouseMoveEvent>(e => Math.Abs(e.Position.X - 90) < 1.1f);
            Assert.Near(60, m.Position.Y, 1.01f);
            Assert.Near(90, p.W.MousePosition.X, 1.01f);
            Xdo.Run("mousemove", "1000", "700"); // root coordinates outside our window
            p.Wait<MouseExitEvent>();
        });
        t.Test("input/xdotool keys → keystrokes via xkbcommon", () =>
        {
            if (!Env.HasXdotool) throw new AssertionException("xdotool not on PATH");
            using var p = new Probe("gpx-keys");
            Xdo.Key(p.W, "a");
            var a = p.Wait<KeyDownEvent>(e => e.Keystroke.Key == "a");
            Assert.Equal("a", a.Keystroke.KeyChar); Assert.False(a.Keystroke.Modifiers.Any);
            p.Wait<KeyUpEvent>(e => e.Keystroke.Key == "a");
            p.Inputs.Clear();
            Xdo.Key(p.W, "shift+a");
            var sa = p.Wait<KeyDownEvent>(e => e.Keystroke.Key == "a");
            Assert.True(sa.Keystroke.Modifiers.Shift); Assert.Equal("A", sa.Keystroke.KeyChar);
            Assert.True(p.Inputs.OfType<ModifiersChangedEvent>().Any(m => m.Modifiers.Shift), "shift press reported as ModifiersChanged");
            p.Inputs.Clear();
            Xdo.Key(p.W, "ctrl+s");
            var cs = p.Wait<KeyDownEvent>(e => e.Keystroke.Key == "s");
            Assert.Equal("ctrl-s", cs.Keystroke.ToString()); Assert.Null(cs.Keystroke.KeyChar);
            p.Inputs.Clear();
            Xdo.Key(p.W, "shift+1 Return BackSpace Left Escape F5 super+k");
            Assert.Equal("1", p.Wait<KeyDownEvent>(e => e.Keystroke.Key == "1").Keystroke.Key);
            Assert.Equal("!", p.Wait<KeyDownEvent>(e => e.Keystroke.Key == "1").Keystroke.KeyChar);
            foreach (var k in new[] { "enter", "backspace", "left", "escape", "f5" }) p.Wait<KeyDownEvent>(e => e.Keystroke.Key == k);
            Assert.Equal("cmd-k", p.Wait<KeyDownEvent>(e => e.Keystroke.Key == "k").Keystroke.ToString(), "super = platform");
        });
        t.Test("input/unhandled key text goes to the input handler", () =>
        {
            if (!Env.HasXdotool) throw new AssertionException("xdotool not on PATH");
            using var p = new Probe("gpx-text");
            var h = new RecordingInputHandler();
            p.W.SetInputHandler(h);
            p.Result = e => e is KeyDownEvent k && k.Keystroke.Key == "z" ? DispatchEventResult.Handled : DispatchEventResult.Unhandled;
            Xdo.Key(p.W, "h i z shift+j");
            P.RunUntil(() => h.Text.Length >= 3, TimeSpan.FromSeconds(3));
            Assert.Equal("hiJ", h.Text, "z was handled by OnInput, so it did not insert");
        });
        t.Test("clipboard/round trip between two X connections", () =>
        {
            using var other = new LinuxPlatform();
            P.WriteClipboardText("gpx clipboard ✓ ü 中");
            Assert.Equal("gpx clipboard ✓ ü 中", P.ReadClipboardText(), "own selection");
            Assert.Equal("gpx clipboard ✓ ü 中", other.X11!.Clipboard.Read(P.PumpEvents), "other connection converts our selection");
            Assert.True(P.X11!.Clipboard.RequestsServed >= 1, "we answered a SelectionRequest");
            other.WriteClipboardText("from other");
            Assert.Equal("from other", P.X11!.Clipboard.Read(other.PumpEvents), "we convert the other owner's selection");
            P.PumpEvents();
            Assert.Equal("from other", other.ReadClipboardText());
        });
        t.Test("cursor/styles without X errors", () =>
        {
            using var p = new Probe("gpx-cursor");
            int before = LinuxPlatform.XErrors.Count;
            foreach (var c in Enum.GetValues<CursorStyle>()) P.SetCursorStyle(c);
            P.SetCursorStyle(CursorStyle.Arrow);
            P.PumpEvents();
            Assert.Equal(before, LinuxPlatform.XErrors.Count);
        });
        t.Test("frames/idle window gets no frames, RequestFrame gets one", () =>
        {
            using var p = new Probe("gpx-idle");
            P.RunUntil(() => false, TimeSpan.FromMilliseconds(200));
            int f0 = p.Frames;
            P.RunUntil(() => false, TimeSpan.FromMilliseconds(400));
            Assert.Equal(f0, p.Frames, "no frames while idle");
            p.W.RequestFrame();
            Assert.True(P.RunUntil(() => p.Frames == f0 + 1, TimeSpan.FromSeconds(1)), "one frame after RequestFrame");
            P.RunUntil(() => false, TimeSpan.FromMilliseconds(200));
            Assert.Equal(f0 + 1, p.Frames, "exactly one");
        });
        t.Test("dispatcher/cross-thread work runs on the UI thread", () =>
        {
            int ran = 0; bool onMain = false;
            // The platform's main thread is the thread that creates it: create it here, on the test thread, before the worker starts
            // (run alone, this test would otherwise create P inside the worker and make the worker the "main" thread).
            var p = P;
            var th = new Thread(() => p.Dispatcher.DispatchOnMainThread(() => { ran++; onMain = p.Dispatcher.IsMainThread; }));
            th.Start(); th.Join();
            Assert.True(P.RunUntil(() => ran == 1, TimeSpan.FromSeconds(1)));
            Assert.True(onMain);
            var sw = System.Diagnostics.Stopwatch.StartNew(); long at = -1;
            P.Dispatcher.DispatchAfter(TimeSpan.FromMilliseconds(120), () => at = sw.ElapsedMilliseconds);
            Assert.True(P.RunUntil(() => at >= 0, TimeSpan.FromSeconds(2)));
            Assert.True(at >= 110, "DispatchAfter waited " + at + " ms");
        });
    }

    [SupportedOSPlatform("linux")]
    static unsafe void SendDelete(LinuxPlatform from, nint window)
    {
        var ev = new Gpx.Platform.Linux.Interop.XEvent();
        ev.SetI32(0, 33 /*ClientMessage*/);
        ev.SetPtr(32, window);
        ev.SetPtr(40, Gpx.Platform.Linux.Interop.X.Atom(from.Display, "WM_PROTOCOLS"));
        ev.SetI32(48, 32);
        ev.SetPtr(56, Gpx.Platform.Linux.Interop.X.Atom(from.Display, "WM_DELETE_WINDOW"));
        Gpx.Platform.Linux.Interop.X.XSendEvent(from.Display, window, 0, 0, &ev);
        Gpx.Platform.Linux.Interop.X.XFlush(from.Display);
    }
}

sealed class RecordingInputHandler : IPlatformInputHandler
{
    public string Text = "";
    public Utf16Selection? SelectedTextRange(bool ignoreDisabledInput) => new(new Utf16Range(Text.Length, Text.Length), false);
    public Utf16Range? MarkedTextRange() => null;
    public string? TextForRange(Utf16Range range, out Utf16Range adjustedRange) { adjustedRange = range; return Text[range.Start..range.End]; }
    public void ReplaceTextInRange(Utf16Range? replacementRange, string text) => Text += text;
    public void ReplaceAndMarkTextInRange(Utf16Range? range, string newText, Utf16Range? newSelectedRange) { }
    public void UnmarkText() { }
    public Bounds? BoundsForRange(Utf16Range range) => null;
    public int? CharacterIndexForPoint(Point point) => null;
    public bool AcceptsTextInput => true;
}
