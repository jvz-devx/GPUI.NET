using Gpx.Platform.Mac;
using Gpx.Platform.Mac.Testing;
using Gpx.Testing;

namespace Gpx.Render.Tests;

/// <summary>
/// Real NSWindow tests: Metal drawing + capture of the presented drawable, synthetic AppKit input, IME bridge, lifecycle.
/// Windows open in background mode (no activation, ordered behind) — no TCC permission involved. Skipped when
/// GPX_SKIP_WINDOW=1 (e.g. no window server).
/// </summary>
static class WindowTests
{
    static MacPlatform? s_platform;
    internal static MacPlatform P => s_platform ??= new MacPlatform(new MacPlatformOptions { Background = true, ActivationPolicy = MacActivationPolicy.Accessory, InstallDefaultMenus = false });

    sealed class FakeInput : IPlatformInputHandler
    {
        public string Text = "";
        public Utf16Range? Marked;
        public Utf16Range Selection;
        public List<string> Log = [];
        public Utf16Selection? SelectedTextRange(bool ignoreDisabledInput) => new(Selection, false);
        public Utf16Range? MarkedTextRange() => Marked;
        public string? TextForRange(Utf16Range r, out Utf16Range adjusted)
        {
            int s = Math.Clamp(r.Start, 0, Text.Length), e = Math.Clamp(r.End, s, Text.Length);
            adjusted = new(s, e); return Text[s..e];
        }
        public void ReplaceTextInRange(Utf16Range? range, string text)
        {
            var r = range ?? Marked ?? Selection;
            Text = Text[..r.Start] + text + Text[r.End..];
            Selection = new(r.Start + text.Length, r.Start + text.Length); Marked = null;
            Log.Add("replace:" + text);
        }
        public void ReplaceAndMarkTextInRange(Utf16Range? range, string newText, Utf16Range? sel)
        {
            var r = range ?? Marked ?? Selection;
            Text = Text[..r.Start] + newText + Text[r.End..];
            Marked = newText.Length > 0 ? new(r.Start, r.Start + newText.Length) : null;
            var ls = sel ?? new(newText.Length, newText.Length);
            Selection = new(r.Start + ls.Start, r.Start + ls.End);
            Log.Add("mark:" + newText);
        }
        public void UnmarkText() { Marked = null; Log.Add("unmark"); }
        public Bounds? BoundsForRange(Utf16Range range) => new Bounds(10 + range.Start * 8, 20, 8, 16);
        public int? CharacterIndexForPoint(Point point) => (int)((point.X - 10) / 8);
        public bool AcceptsTextInput => true;
    }

    sealed class FakeRenderer(PlatformSurface surface, IntSize size) : IRenderer
    {
        public PlatformSurface Surface = surface; public IntSize Size = size; public int Draws; public bool Disposed;
        public RendererInfo Info => new("fake", "Metal", "fake", "Unknown", false, "test");
        public IPlatformAtlas Atlas { get; } = new NoAtlas();
        public void Resize(IntSize devicePixels, float scaleFactor) => Size = devicePixels;
        public void Draw(Scene scene) => Draws++;
        public RgbaImage? Capture() => new(7, 1, new byte[28]);
        public void Dispose() => Disposed = true;
    }
    sealed class NoAtlas : IPlatformAtlas { public AtlasTile? GetOrInsertWith(in AtlasKey key, Func<(IntSize Size, byte[] Pixels)?> build) => null; }
    sealed class FakeFactory : IRendererFactory
    {
        public bool Disabled, FailCreate;
        public PlatformSurface Surface; public FakeRenderer? Last;
        public string Name => "wgpu";
        public bool Supports(SurfaceKind kind) => !Disabled && kind == SurfaceKind.MetalLayer;
        public IRenderer CreateForSurface(PlatformSurface surface, IntSize devicePixels, float scaleFactor)
        {
            if (FailCreate) throw new InvalidOperationException("adapter not found (test)");
            Surface = surface; return Last = new FakeRenderer(surface, devicePixels);
        }
        public IRenderer CreateOffscreen(IntSize devicePixels, float scaleFactor) => throw new NotSupportedException();
    }

    static Scene SceneFor(MacWindow w, Rgba bg, Rgba fg)
    {
        var scale = w.ScaleFactor; var size = w.ContentSize;
        var s = new Scene { ScaleFactor = scale, ViewportSize = new IntSize((int)(size.Width * scale), (int)(size.Height * scale)), ClearColor = bg };
        s.Insert(H.Quad(new Bounds(20, 20, 60, 40).Scale(scale), fg, radius: 6 * scale));
        return s;
    }

    public static void Register(TestRegistry t) => t.Group("window", t =>
    {
        if (Environment.GetEnvironmentVariable("GPX_SKIP_WINDOW") == "1") { t.Skip("all", "GPX_SKIP_WINDOW=1"); return; }

        t.Test("metal window draws and captures presented frame", () =>
        {
            var w = (MacWindow)P.OpenWindow(new WindowOptions { Title = "gpx render test", Bounds = new Bounds(80, 80, 200, 120) });
            try
            {
                Assert.Equal("metal", w.RendererName);
                Assert.Equal(200f, w.ContentSize.Width); Assert.Equal(120f, w.ContentSize.Height);
                int frames = 0;
                w.OnRequestFrame = _ => { frames++; w.Draw(SceneFor(w, new Rgba(0, 0, 0.5f, 1), new Rgba(1, 0.5f, 0, 1))); };
                w.RequestFrame();
                for (int i = 0; i < 50 && frames == 0; i++) P.PumpEvents(0.02);
                Assert.True(frames >= 1, "display link delivered a frame");
                var img = w.CaptureFrame() ?? throw new AssertionException("capture failed");
                float sc = w.ScaleFactor;
                Assert.Equal((int)(200 * sc), img.Width);
                H.Dump(img, "window-capture", "metal");
                H.Color(img, (int)(50 * sc), (int)(40 * sc), 255, 128, 0, tol: 2, what: "quad in window");
                H.Color(img, (int)(5 * sc), (int)(5 * sc), 0, 0, 128, tol: 2, what: "clear color");
                // Idle: no frame requests → no more frames.
                int before = frames, forcedBefore = w.Occlusion.ForcedRedraws;
                P.PumpEvents(0.2);
                // Only frames forced by the window becoming visible (occlusion change) may arrive while idle.
                Assert.Equal(before + (w.Occlusion.ForcedRedraws - forcedBefore), frames, "idle window renders no frames");
                var stats = w.FrameStats;
                Assert.True(stats.FramesPresented >= 1 && stats.GpuEnd >= stats.GpuStart, $"stats {stats.FramesPresented}");
            }
            finally { w.Close(); w.Dispose(); }
        });

        t.Test("resize redraws synchronously at the new size", () =>
        {
            var w = (MacWindow)P.OpenWindow(new WindowOptions { Title = "resize", Bounds = new Bounds(100, 100, 160, 100) });
            try
            {
                Size last = default; bool forced = false;
                w.OnResize = (s, _) => last = s;
                w.OnRequestFrame = o => { forced |= o.ForceRender; w.Draw(SceneFor(w, Rgba.White, Rgba.Black)); };
                w.Resize(new Size(240, 150));
                Assert.Equal(new Size(240, 150), last);
                Assert.True(forced, "resize triggered a forced synchronous frame");
                var img = w.CaptureFrame()!;
                Assert.Equal((int)(240 * w.ScaleFactor), img.Width);
            }
            finally { w.Dispose(); }
        });

        t.Test("synthetic keys reach OnInput through AppKit", () =>
        {
            var w = (MacWindow)P.OpenWindow(new WindowOptions { Title = "keys", Bounds = new Bounds(120, 120, 160, 100) });
            try
            {
                var got = new List<PlatformInput>();
                w.OnInput = e => { got.Add(e); return DispatchEventResult.Unhandled; };
                w.SimulateKeystrokes("cmd-a shift-1 enter left a");
                var downs = got.OfType<KeyDownEvent>().Select(k => k.Keystroke).ToList();
                Assert.SequenceEqual(["cmd-a", "shift-1", "enter", "left", "a"], downs.Select(k => k.ToString()));
                Assert.Equal("!", downs[1].KeyChar); Assert.Null(downs[0].KeyChar); Assert.Equal("a", downs[4].KeyChar);
                Assert.False(downs[3].Modifiers.Function, "arrow keys don't report fn");
                Assert.True(got.OfType<KeyUpEvent>().Count() == 5, "key ups");
                w.SimulateKey(Keystroke.Parse("x"), down: true, isRepeat: true);
                Assert.True(got.OfType<KeyDownEvent>().Last().IsHeld, "repeat → IsHeld");
            }
            finally { w.Dispose(); }
        });

        t.Test("unhandled keys go to the input handler as text; handled keys don't", () =>
        {
            var w = (MacWindow)P.OpenWindow(new WindowOptions { Title = "ime", Bounds = new Bounds(140, 140, 160, 100) });
            try
            {
                var input = new FakeInput();
                w.SetInputHandler(input);
                w.OnInput = e => e is KeyDownEvent { Keystroke.Key: "b" } ? DispatchEventResult.Handled : DispatchEventResult.Unhandled;
                w.SimulateKeystrokes("a b c shift-d");
                Assert.Equal("acD", input.Text);
                w.SetInputHandler(null);
                w.SimulateKeystrokes("e");
                Assert.Equal("acD", input.Text, "no handler → no text");
            }
            finally { w.Dispose(); }
        });

        t.Test("NSTextInputClient marked text round trip", () =>
        {
            var w = (MacWindow)P.OpenWindow(new WindowOptions { Title = "marked", Bounds = new Bounds(160, 160, 160, 100) });
            try
            {
                var input = new FakeInput { Text = "ab", Selection = new(2, 2) };
                w.SetInputHandler(input);
                w.SimulateImeSetMarkedText("にh", new Utf16Range(2, 2));
                Assert.Equal("abにh", input.Text); Assert.Equal(new Utf16Range(2, 4), input.Marked);
                w.SimulateImeSetMarkedText("日本", new Utf16Range(2, 2));
                Assert.Equal("ab日本", input.Text);
                var rect = w.ImeFirstRect(new Utf16Range(2, 4)) ?? throw new AssertionException("no first rect");
                Assert.True(rect.Width == 8 && rect.Height == 16, $"screen rect {rect}");
                w.SimulateImeInsert("日本");
                Assert.Equal("ab日本", input.Text); Assert.Null(input.Marked);
                Assert.SequenceEqual(["mark:にh", "mark:日本", "replace:日本"], input.Log);
            }
            finally { w.Dispose(); }
        });

        t.Test("synthetic mouse and scroll events", () =>
        {
            var w = (MacWindow)P.OpenWindow(new WindowOptions { Title = "mouse", Bounds = new Bounds(180, 180, 200, 150) });
            try
            {
                var got = new List<PlatformInput>();
                w.OnInput = e => { got.Add(e); return DispatchEventResult.Unhandled; };
                w.SimulateMouseMove(new Point(30, 40));
                w.SimulateClick(new Point(50, 60), clickCount: 2);
                w.SimulateMouseDown(new Point(10, 10), MouseButton.Right);
                w.SimulateMouseMove(new Point(20, 20), MouseButton.Right);
                w.SimulateMouseUp(new Point(20, 20), MouseButton.Right);
                w.SimulateScroll(new Point(100, 70), new Point(0, -12), precise: true, phase: TouchPhase.Started);
                w.SimulateScroll(new Point(100, 70), new Point(0, 3), precise: false);
                w.SimulateMouseExit(new Point(-5, 5));
                var mv = got.OfType<MouseMoveEvent>().First();
                Assert.Near(30, mv.Position.X, 0.01f); Assert.Near(40, mv.Position.Y, 0.01f); Assert.Null(mv.PressedButton);
                var down = got.OfType<MouseDownEvent>().First();
                Assert.Equal(MouseButton.Left, down.Button); Assert.Equal(2, down.ClickCount); Assert.Near(60, down.Position.Y, 0.01f);
                Assert.Equal(MouseButton.Right, got.OfType<MouseDownEvent>().Last().Button);
                Assert.Equal(MouseButton.Right, got.OfType<MouseMoveEvent>().Last().PressedButton);
                var sc = got.OfType<ScrollWheelEvent>().ToList();
                Assert.Equal(2, sc.Count);
                Assert.True(sc[0].Delta.Precise && sc[0].Delta.Delta.Y == -12 && sc[0].Phase == TouchPhase.Started, $"precise {sc[0]}");
                Assert.True(!sc[1].Delta.Precise && sc[1].Delta.Delta.Y > 0, $"line {sc[1]}");
                Assert.Near(70, sc[0].Position.Y, 0.6f);
                Assert.True(got.Last() is MouseExitEvent);
            }
            finally { w.Dispose(); }
        });

        t.Test("close: OnShouldClose veto, OnClose fires once", () =>
        {
            var w = (MacWindow)P.OpenWindow(new WindowOptions { Title = "close", Bounds = new Bounds(200, 200, 120, 80) });
            int closes = 0; bool allow = false;
            w.OnShouldClose = () => allow;
            w.OnClose = () => closes++;
            w.Close();   // programmatic close does not ask (like -[NSWindow close])
            Assert.Equal(1, closes);
            Assert.True(w.IsClosed);
            Assert.Null(w.CaptureFrame());
            w.Dispose();
            w.Dispose();
            Assert.Equal(1, closes);
        });

        t.Test("open/close cycles release native windows", () =>
        {
            int created = 0;
            for (int i = 0; i < 25; i++)
            {
                var w = (MacWindow)P.OpenWindow(new WindowOptions { Title = "cycle", Bounds = new Bounds(220, 220, 100, 80) });
                w.OnRequestFrame = _ => w.Draw(SceneFor(w, Rgba.White, Rgba.Black));
                w.Draw(SceneFor(w, Rgba.White, Rgba.Black));
                created++;
                w.Close(); w.Dispose();
            }
            P.PumpEvents(0.05);
            Assert.Equal(25, created);
            Assert.Equal(0, P.Windows.Count);
        });

        t.Test("coregraphics window renderer", () =>
        {
            var p = new MacPlatform(new MacPlatformOptions { Background = true, Renderer = "cg", InstallDefaultMenus = false, ActivationPolicy = MacActivationPolicy.Accessory });
            var w = (MacWindow)p.OpenWindow(new WindowOptions { Title = "cg", Bounds = new Bounds(240, 240, 120, 80) });
            try
            {
                Assert.Equal("coregraphics", w.RendererName);
                w.Draw(SceneFor(w, Rgba.White, new Rgba(0, 0.5f, 0, 1)));
                var img = w.CaptureFrame()!;
                H.Color(img, (int)(50 * w.ScaleFactor), (int)(40 * w.ScaleFactor), 0, 128, 0, tol: 2);
            }
            finally { w.Dispose(); }
        });

        t.Test("dispatcher runs queued work on the main thread", () =>
        {
            var d = P.Dispatcher;
            Assert.True(d.IsMainThread);
            int ran = 0; bool bgMain = true;
            d.DispatchOnMainThread(() => ran++);
            Task.Run(() => { bgMain = d.IsMainThread; d.DispatchOnMainThread(() => ran += 10); }).Wait();
            d.DispatchAfter(TimeSpan.FromMilliseconds(30), () => ran += 100);
            for (int i = 0; i < 40 && ran < 111; i++) P.PumpEvents(0.01);
            Assert.False(bgMain);
            Assert.Equal(111, ran);
        });

        t.Test("external renderer factory gets the CAMetalLayer and receives Draw/Resize/Capture", () =>
        {
            var fake = new FakeFactory();
            Renderers.Register(fake);
            try
            {
                var w = (MacWindow)P.OpenWindow(new WindowOptions { Title = "external", Bounds = new Bounds(260, 260, 100, 60), Renderer = RendererPreference.Wgpu });
                try
                {
                    Assert.Equal(SurfaceKind.MetalLayer, fake.Surface.Kind);
                    Assert.True(fake.Surface.Handle0 != 0, "CAMetalLayer pointer");
                    Assert.Equal(w.Surface, fake.Surface);
                    Assert.Equal("fake", w.RendererName);
                    Assert.True(((IPlatformWindow)w).SurfaceHost is null, "external renderer without ISurfaceHost → null (core reports Unsupported)");
                    Assert.Equal((int)(100 * w.ScaleFactor), fake.Last!.Size.Width);
                    w.Resize(new Size(140, 80));
                    Assert.Equal((int)(140 * w.ScaleFactor), fake.Last!.Size.Width);
                    w.Draw(new Scene());
                    Assert.Equal(1, fake.Last!.Draws);
                    Assert.True(ReferenceEquals(fake.Last!.Atlas, w.SpriteAtlas), "SpriteAtlas comes from the external renderer");
                    Assert.Equal(7, w.CaptureFrame()!.Width);
                }
                finally { w.Dispose(); }
                Assert.True(fake.Last!.Disposed, "external renderer disposed with the window");
                // Auto picks a registered wgpu factory; GPX_RENDERER=metal forces the built-in lane.
                Environment.SetEnvironmentVariable("GPX_RENDERER", "metal");
                var w2 = (MacWindow)P.OpenWindow(new WindowOptions { Title = "forced", Bounds = new Bounds(260, 260, 100, 60) });
                Assert.Equal("metal", w2.RendererName); Assert.Null(w2.ExternalRenderer);
                w2.Dispose();
                Environment.SetEnvironmentVariable("GPX_RENDERER", null);
                var w3 = (MacWindow)P.OpenWindow(new WindowOptions { Title = "auto", Bounds = new Bounds(260, 260, 100, 60) });
                Assert.Equal("fake", w3.RendererName);
                w3.Dispose();
                fake.FailCreate = true;   // Auto + failing factory → built-in Metal with a warning
                var w4 = (MacWindow)P.OpenWindow(new WindowOptions { Title = "fallback", Bounds = new Bounds(260, 260, 100, 60) });
                Assert.Equal("metal", w4.RendererName);
                w4.Draw(SceneFor(w4, Rgba.White, Rgba.Black));
                Assert.NotNull(w4.CaptureFrame(), "fallback lane renders");
                w4.Dispose();
            }
            finally { Renderers.Register(new FakeFactory { Disabled = true }); Environment.SetEnvironmentVariable("GPX_RENDERER", null); }
        });

        // Regression: entry points without an autorelease pool leaked every window that became key or was clicked
        // (the .NET main thread never drains a top-level pool; AppKit autoreleases the delegate while posting notifications).
        t.Test("key, clicked and drawn windows are released", () =>
        {
            void Released(string name, Action<MacWindow> act)
            {
                var b = MacTestDiagnostics.Counters();
                var w = (MacWindow)P.OpenWindow(new WindowOptions { Title = "release", Bounds = new Bounds(280, 280, 100, 60) });
                w.OnInput = _ => DispatchEventResult.Unhandled;
                act(w);
                w.Close(); w.Dispose();
                var a = MacTestDiagnostics.Counters();
                for (int i = 0; i < 50 && (a.WindowsLive != b.WindowsLive || a.ViewsLive != b.ViewsLive); i++) { P.PumpEvents(0.01); a = MacTestDiagnostics.Counters(); }
                Assert.Equal(b.WindowsLive, a.WindowsLive, name + ": window object released");
                Assert.Equal(b.ViewsLive, a.ViewsLive, name + ": view released");
            }
            Released("key window", w => { w.Activate(); P.PumpEvents(0.05); });
            Released("click", w => w.SimulateClick(new Point(10, 10)));
            Released("display-link draw + capture", w =>
            {
                int f = 0;
                w.OnRequestFrame = _ => { f++; w.Draw(SceneFor(w, Rgba.White, Rgba.Black)); };
                w.RequestFrame();
                for (int i = 0; i < 50 && f == 0; i++) P.PumpEvents(0.02);
                Assert.True(w.CaptureFrame() is not null, "capture");
            });
        });

        t.Test("Simulate* after the window closed are no-ops (cmd-w closes on key down)", () =>
        {
            var w = (MacWindow)P.OpenWindow(new WindowOptions { Title = "close-on-key", Bounds = new Bounds(260, 260, 100, 60) });
            w.OnInput = e => { if (e is KeyDownEvent) { w.Close(); w.Dispose(); } return DispatchEventResult.Handled; };
            w.SimulateKeystrokes("cmd-w");   // key-up and later posts hit a disposed window
            Assert.True(w.IsClosed, "closed by key down");
            w.SimulateClick(new Point(5, 5)); w.SimulateText("x"); w.SimulateImeUnmark();
            Assert.True(w.ImeFirstRect(new Utf16Range(0, 1)) is null, "no rect after close");
        });

        t.Test("occlusion change to visible forces a frame (wgpu skips occluded frames)", () =>
        {
            var w = (MacWindow)P.OpenWindow(new WindowOptions { Title = "occlusion", Bounds = new Bounds(340, 180, 120, 80) });
            try
            {
                int frames = 0;
                ((IPlatformWindow)w).OnRequestFrame = _ => frames++;
                var before = w.Occlusion;
                w.SimulateOcclusionChange();
                var after = w.Occlusion;
                Assert.Equal(before.Changes + 1, after.Changes, "delegate saw the notification");
                if (after.VisibleNow)
                {
                    Assert.Equal(before.ForcedRedraws + 1, after.ForcedRedraws, "visible: one forced frame");
                    Assert.True(frames >= 1, "OnRequestFrame ran for the forced frame");
                }
                else Assert.Equal(before.ForcedRedraws, after.ForcedRedraws, "still occluded (background test window): no frame forced");
                w.Dispose();
                w.SimulateOcclusionChange();
                Assert.Equal(default, w.Occlusion, "inert after close");
            }
            finally { w.Dispose(); }
        });

        t.Test("screen geometry, positioning and displays (PARITY 2.1)", () =>
        {
            var displays = P.Displays;
            Assert.True(displays.Count >= 1 && displays[0].IsPrimary, "primary display first");
            Assert.Equal(0f, displays[0].Bounds.Left); Assert.Equal(0f, displays[0].Bounds.Top);
            Assert.True(displays[0].ScaleFactor >= 1 && displays[0].VisibleBounds.Height <= displays[0].Bounds.Height, "scale + visible area");
            var w = (MacWindow)P.OpenWindow(new WindowOptions { Title = "geometry", Bounds = new Bounds(120, 140, 200, 100) });
            var popup = (MacWindow)P.OpenWindow(new WindowOptions { Title = "popup", Kind = WindowKind.PopUp, Resizable = false, Bounds = new Bounds(150, 150, 80, 40) });
            try
            {
                var b = w.ScreenBounds;
                Assert.True(Math.Abs(b.Left - 120) < 1 && Math.Abs(b.Top - 140) < 1 && b.Width == 200 && b.Height == 100, $"opened at {b}");
                Assert.True(w.FrameBounds.Top < b.Top, "titlebar above the content");
                w.SetScreenPosition(new Point(160, 180));
                b = w.ScreenBounds;
                Assert.True(Math.Abs(b.Left - 160) < 1 && Math.Abs(b.Top - 180) < 1, $"moved to {b}");
                Assert.True(displays.Any(d => d.Id == w.DisplayId), "window reports a known display");
                Assert.True(w.CanFullscreen && !w.IsFullscreen, "normal resizable window can enter fullscreen");
                Assert.True(!popup.CanFullscreen, "popup cannot");
                Assert.True(!w.IsMinimized && w.IsVisible, "visible, not minimized");
                IPlatformWindow iw = w;   // contract members route to the implementation, not the defaults
                Assert.Equal(b, iw.ScreenBounds); Assert.Equal(w.DisplayId, iw.DisplayId);
            }
            finally { w.Dispose(); popup.Dispose(); }
        });

        t.Test("native counters prove AppKit handlers ran; windows released", () =>
        {
            var before = MacTestDiagnostics.Counters();
            var w = (MacWindow)P.OpenWindow(new WindowOptions { Title = "counters", Bounds = new Bounds(280, 280, 100, 60) });
            w.OnInput = _ => DispatchEventResult.Unhandled;
            w.SetInputHandler(new FakeInput());
            w.SimulateKeystrokes("a");
            w.SimulateClick(new Point(10, 10));
            w.SimulateScroll(new Point(10, 10), new Point(0, 5));
            w.SimulateText("Hé");
            var mid = MacTestDiagnostics.Counters();
            Assert.Equal(before.WindowsLive + 1, mid.WindowsLive);
            Assert.True(mid.KeyDown >= before.KeyDown + 2 && mid.MouseDown == before.MouseDown + 1 && mid.ScrollWheel == before.ScrollWheel + 1, "handler counters");
            Assert.True(mid.InsertText >= before.InsertText + 3, $"insertText count {mid.InsertText - before.InsertText}");
            Assert.True(mid.InterpretKeyEvents >= before.InterpretKeyEvents + 2);
            w.Close(); w.Dispose();
            var after = MacTestDiagnostics.Counters();
            int pumps = 0;
            for (; pumps < 100 && after.WindowsLive != before.WindowsLive; pumps++) { P.PumpEvents(0.01); after = MacTestDiagnostics.Counters(); }
            Assert.Equal(before.WindowsLive, after.WindowsLive, "window object released");
            Assert.Equal(before.ViewsLive, after.ViewsLive, "view released");
            Assert.Equal(before.MetalLayersLive, after.MetalLayersLive, "layer released");
        });

        t.Test("frame timings drain with gpu time", () =>
        {
            var w = (MacWindow)P.OpenWindow(new WindowOptions { Title = "timings", Bounds = new Bounds(300, 300, 100, 60) });
            try
            {
                for (int i = 0; i < 3; i++) w.Draw(SceneFor(w, Rgba.White, Rgba.Black));
                var list = new List<FrameTiming>();
                for (int i = 0; i < 50 && list.Count < 3; i++) { P.PumpEvents(0.01); w.DrainFrameTimings(list); }
                Assert.Equal(3, list.Count);
                Assert.True(list.All(f => f.GpuMs is >= 0 && f.CpuMs >= 0 && f.CommitUptimeNs > 0), "timings filled");
                Assert.True(list[0].FrameIndex < list[2].FrameIndex);
                Assert.Equal(0, w.DrainFrameTimings(list), "drained");
            }
            finally { w.Dispose(); }
        });

        t.Test("diagnostics describe renderer and device", () =>
        {
            var d = P.Diagnostics;
            Assert.True(d.MetalAvailable && d.MetalDevice.Length > 0 && d.GpuFamilyApple >= 7, d.ToString());
            Assert.Equal("offline metallib (embedded)", d.ShaderLibrary);
            Assert.True(d.Displays.Count >= 1 && d.Displays[0].Scale >= 1, "displays");
            Assert.True(d.ToJson().StartsWith("{\"platform\":\"macos-appkit-metal\""), d.ToJson());
        });

        t.Test("private named pasteboard", () =>
        {
            Environment.SetEnvironmentVariable("GPX_PASTEBOARD_NAME", "gpx.render.tests." + Environment.ProcessId);
            var p = new MacPlatform(new MacPlatformOptions { Background = true, InstallDefaultMenus = false, ActivationPolicy = MacActivationPolicy.Accessory });
            p.WriteClipboardText("héllo 😀");
            Assert.Equal("héllo 😀", p.ReadClipboardText());
            Environment.SetEnvironmentVariable("GPX_PASTEBOARD_NAME", null);
        });
    });
}
