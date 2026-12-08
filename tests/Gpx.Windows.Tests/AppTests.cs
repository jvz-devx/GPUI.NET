using Gpx.Components;
using Gpx.Platform.Windows;
using Gpx.Testing;

namespace Gpx.Windows.Tests;

/// <summary>Test action bound to ctrl-k in the "Pad" key context.</summary>
public sealed record Bump : IAction;

/// <summary>Left half: two TextInputs (tab stops). Right half: a click target. Root: key context "Pad" handling Bump.</summary>
sealed class Pad : IRender<Pad>
{
    public readonly Entity<TextInput> A, B;
    public int Clicks, Bumps;

    public Pad(Context<Pad> cx)
    {
        A = TextInput.New(cx, placeholder: "first");
        B = TextInput.New(cx, placeholder: "second");
    }

    public IIntoElement Render(Window window, Context<Pad> cx) =>
        Ui.Div().Id("pad").KeyContext("Pad")
            .OnAction(cx.Listener<Bump>((self, _, _, c) => { self.Bumps++; c.Notify(); }))
            .Flex().FlexRow().SizeFull().Bg(Rgba.White)
            .Child(Ui.Div().Flex1().Flex().FlexCol().Gap2().P4().Child(A).Child(B))
            .Child(Ui.Div().Id("target").Flex1().Bg(new Rgba(0.85f, 0.88f, 1f, 1f))
                .OnClick(cx.Listener<ClickEvent>((self, _, _, c) => { self.Clicks++; c.Notify(); })));
}

/// <summary>
/// End-to-end tests of the core App (Gpx.Window, focus, keymap, Components.TextInput) on the real Win32 platform: every input
/// is a Win32 message sent to the HWND (WM_LBUTTONDOWN, WM_KEYDOWN, WM_CHAR, WM_DPICHANGED, WM_SIZE) and goes through
/// WndProc → WindowsWindow translation → Window dispatch. Synthetic and offscreen: hidden windows, no real keyboard/IME,
/// no OS permissions. Real-input parity (physical keys, a real IME, Narrator) is the parked interactive-console lane.
/// </summary>
#pragma warning disable CA1416 // every body runs only on Windows
static class AppTests
{
    static bool s_bound;

    sealed class Session : IDisposable
    {
        public readonly WindowHandle<Pad> Handle;
        public readonly WindowsWindow Native;
        public App App => Shared.Application.App;
        public Window Window => Handle.Window;
        public Pad View => Handle.Read(App);

        public Session(Size size)
        {
            TextInput.DefaultBlinkInterval = null; // deterministic frames
            var app = Shared.Application.App;
            if (!s_bound) { app.BindKeys(new KeyBinding("ctrl-k", new Bump(), "Pad")); s_bound = true; }
            Handle = app.OpenWindow(new WindowOptions { Title = "gpx-app-test", Show = false, Focus = false, Bounds = new Bounds(new Point(60, 60), size) },
                (w, cx) => cx.New<Pad>(c => new Pad(c)));
            Native = Shared.Platform.LastOpenedPlatformWindow as WindowsWindow ?? throw new InvalidOperationException("no native window");
            Frame();
        }

        /// <summary>Drain posted work, draw one frame synchronously, drain again.</summary>
        public void Frame() { Shared.Pump(); Native.DrawNow(); Shared.Pump(); }

        public void Focus(Entity<TextInput> input) { Window.Focus(input.Read(App).FocusHandle); Frame(); }

        public void Dispose() { Native.Close(); Shared.Pump(); }
    }

    static void W(TestRegistry t, string name, Action body)
    {
        if (OperatingSystem.IsWindows()) t.Test(name, body);
        else t.Skip(name, "Windows only (core App on the Win32 platform)");
    }

    /// <summary>Pixels that differ from white by more than a small tolerance inside a logical rectangle.</summary>
    static int InkPixels(RgbaImage img, float scale, Bounds logical)
    {
        int x0 = Math.Max(0, (int)(logical.Left * scale)), y0 = Math.Max(0, (int)(logical.Top * scale));
        int x1 = Math.Min(img.Width, (int)(logical.Right * scale)), y1 = Math.Min(img.Height, (int)(logical.Bottom * scale));
        int n = 0;
        for (int y = y0; y < y1; y++)
            for (int x = x0; x < x1; x++)
            {
                int i = (y * img.Width + x) * 4;
                if (img.Pixels[i] < 160 && img.Pixels[i + 1] < 160 && img.Pixels[i + 2] < 160) n++;
            }
        return n;
    }

    public static void Register(TestRegistry t) => t.Group("app", t =>
    {
        // W2 (resize/hit) + W1 (per-monitor DPI change): clicks are routed by the hitboxes of the last frame, in logical px.
        W(t, "hit/click lands on the element under the cursor at 1x, after resize, after WM_DPICHANGED", () =>
        {
            using var s = new Session(new Size(400, 240));
            var w = s.Native;
            Console.WriteLine($"   renderer: {w.RendererInfo.Renderer}/{w.RendererInfo.Backend} adapter='{w.RendererInfo.Adapter}' software={w.RendererInfo.IsSoftware} fallback={w.FallbackReason ?? "-"}");
            w.SimulateClick(new Point(300, 120));
            Assert.Equal(1, s.View.Clicks);
            w.SimulateClick(new Point(100, 225));               // left half below the inputs: not the target
            Assert.Equal(1, s.View.Clicks);

            w.Resize(new Size(600, 300));                       // WM_SIZE → OnResize → synchronous frame
            s.Frame();
            Assert.Near(600, w.ContentSize.Width, 1.5f);
            w.SimulateClick(new Point(250, 150));               // was inside the target at width 400; now the left half
            Assert.Equal(1, s.View.Clicks);
            w.SimulateClick(new Point(450, 150));
            Assert.Equal(2, s.View.Clicks);
            var img = Assert.NotNull(w.CaptureFrame());
            Assert.Equal(w.DevicePixelSize.Width, img.Width);
            Assert.Equal(w.DevicePixelSize.Height, img.Height);

            uint newDpi = w.Dpi == 144 ? 192u : 144u;
            float scale = newDpi / 96f;
            var r = new Gpx.Platform.Windows.Interop.RECT { left = 80, top = 80, right = 80 + (int)(640 * scale), bottom = 80 + (int)(360 * scale) };
            unsafe { w.SendMessage(0x02E0 /* WM_DPICHANGED */, (nuint)(newDpi | (newDpi << 16)), (nint)(&r)); }
            s.Frame();
            Assert.Near(scale, w.ScaleFactor, 0.001f);
            float width = w.ContentSize.Width, height = w.ContentSize.Height;
            Console.WriteLine($"   after WM_DPICHANGED: dpi={w.Dpi} scale={w.ScaleFactor} logical={width}x{height} device={w.DevicePixelSize.Width}x{w.DevicePixelSize.Height}");
            w.SimulateClick(new Point(width * 0.45f, height * 0.5f)); // left half
            Assert.Equal(2, s.View.Clicks);
            w.SimulateClick(new Point(width * 0.55f, height * 0.5f)); // right half (device px = logical × scale inside SimulateClick)
            Assert.Equal(3, s.View.Clicks);
            img = Assert.NotNull(w.CaptureFrame());
            Assert.Equal(w.DevicePixelSize.Width, img.Width);
        });

        // W3: Tab / Shift-Tab traverse tab stops; text goes to the focused input.
        W(t, "focus/tab moves focus between TextInputs, shift-tab back; WM_CHAR text lands in the focused one", () =>
        {
            using var s = new Session(new Size(400, 240));
            var w = s.Native;
            s.Focus(s.View.A);
            w.SimulateText("ab");
            s.Frame();
            Assert.Equal("ab", s.View.A.Read(s.App).Text);
            w.SimulateVirtualKey(0x09, '\t');                   // VK_TAB (its WM_CHAR '\t' must not be inserted)
            s.Frame();
            Assert.True(s.Window.FocusedHandle?.Id == s.View.B.Read(s.App).FocusHandle.Id, "tab focused B");
            w.SimulateText("xyz");
            s.Frame();
            Assert.Equal("ab", s.View.A.Read(s.App).Text);
            Assert.Equal("xyz", s.View.B.Read(s.App).Text);
            w.SimulatedModifiers = new Modifiers(Shift: true);
            w.SimulateVirtualKey(0x09, '\t');
            w.SimulatedModifiers = null;
            s.Frame();
            Assert.True(s.Window.FocusedHandle?.Id == s.View.A.Read(s.App).FocusHandle.Id, "shift-tab focused A");
        });

        // W4: a ctrl shortcut dispatches its action through the keymap and its WM_CHAR (0x0B for ctrl-k) is not inserted.
        W(t, "shortcuts/ctrl-k dispatches the bound action from inside a focused TextInput; no text inserted", () =>
        {
            using var s = new Session(new Size(400, 240));
            var w = s.Native;
            s.Focus(s.View.A);
            w.SimulatedModifiers = new Modifiers(Control: true);
            w.SimulateVirtualKey(0x4B, '\u000B');               // VK_K with ctrl: WM_CHAR 0x0B like TranslateMessage
            w.SimulatedModifiers = null;
            s.Frame();
            Assert.Equal(1, s.View.Bumps);
            Assert.Equal("", s.View.A.Read(s.App).Text);
            w.SimulateVirtualKey(0x4B, 'k');                    // plain k types
            s.Frame();
            Assert.Equal("k", s.View.A.Read(s.App).Text);
            Assert.Equal(1, s.View.Bumps);
        });

        // W4: Windows text-field shortcuts from C's WindowsLinuxBindings, through real WM_KEYDOWN messages (private clipboard).
        W(t, "shortcuts/TextInput Windows keymap: ctrl-a, ctrl-c, ctrl-v, ctrl-z, ctrl-backspace via WM_KEYDOWN (private clipboard)", () =>
        {
            Assert.True(WindowsPlatform.UsesPrivateClipboard, "GPX_PASTEBOARD_NAME must be set (Program sets it)");
            using var s = new Session(new Size(400, 240));
            var w = s.Native;
            s.Focus(s.View.A);
            w.SimulateText("hello world");
            s.Frame();
            void Ctrl(int vk, char ch) { w.SimulatedModifiers = new Modifiers(Control: true); w.SimulateVirtualKey(vk, ch); w.SimulatedModifiers = null; s.Frame(); }
            Ctrl(0x41, '\u0001');                               // ctrl-a: select all
            Ctrl(0x43, '\u0003');                               // ctrl-c: copy
            Assert.Equal("hello world", Shared.Platform.ReadClipboardText());
            s.Focus(s.View.B);
            Ctrl(0x56, '\u0016');                               // ctrl-v: paste into B
            Assert.Equal("hello world", s.View.B.Read(s.App).Text);
            Ctrl(0x08, '\u007F');                               // ctrl-backspace: delete word left
            Assert.Equal("hello ", s.View.B.Read(s.App).Text);
            Ctrl(0x5A, '\u001A');                               // ctrl-z: undo
            Assert.Equal("hello world", s.View.B.Read(s.App).Text);
            Assert.Equal("hello world", s.View.A.Read(s.App).Text);
        });

        // W6: IME composition while editing (our IMM32 bridge, driven synthetically; a real IME is the interactive lane).
        W(t, "ime/composition marks text inside TextInput, keys go to the IME while composing, commit replaces marked text", () =>
        {
            using var s = new Session(new Size(400, 240));
            var w = s.Native;
            s.Focus(s.View.A);
            w.SimulateText("ab");
            s.Frame();
            w.SimulateImeComposition("にほ", 2);
            s.Frame();
            var model = s.View.A.Read(s.App).Model;
            Assert.Equal("abにほ", s.View.A.Read(s.App).Text);
            Assert.True(model.MarkedRange is not null, "marked range while composing");
            int keys = w.KeyDownCount;
            w.SimulateVirtualKey(0x08);                         // backspace while composing → IME, not the TextInput
            s.Frame();
            Assert.Equal(keys, w.KeyDownCount);
            Assert.Equal("abにほ", s.View.A.Read(s.App).Text);
            w.SimulateImeCommit("日本");
            s.Frame();
            Assert.Equal("ab日本", s.View.A.Read(s.App).Text);
            Assert.True(s.View.A.Read(s.App).Model.MarkedRange is null, "no marked range after commit");
            w.SimulateVirtualKey(0x08);                         // now backspace edits
            s.Frame();
            Assert.Equal("ab日", s.View.A.Read(s.App).Text);
        });

        // W5: DirectWrite glyphs reach the frame (atlas upload + sprite draw in whichever renderer the window uses).
        W(t, "text/typed text is drawn: DirectWrite glyphs add ink in the input's area of the captured frame", () =>
        {
            using var s = new Session(new Size(400, 240));
            var w = s.Native;
            s.Focus(s.View.A);
            var area = new Bounds(0, 0, 200, 60);
            int before = InkPixels(Assert.NotNull(w.CaptureFrame()), w.ScaleFactor, area);
            w.SimulateText("WWWW Hello");
            s.Frame();
            var img = Assert.NotNull(w.CaptureFrame());
            int after = InkPixels(img, w.ScaleFactor, area);
            Console.WriteLine($"   ink pixels in input area: before={before} after={after} renderer={w.RendererInfo.Renderer}");
            Assert.True(after > before + 40, $"expected glyph ink after typing (before {before}, after {after})");
        });
    });
}
#pragma warning restore CA1416
