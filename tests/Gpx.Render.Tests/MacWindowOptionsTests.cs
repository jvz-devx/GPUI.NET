using Gpx.Platform.Mac;
using Gpx.Testing;

namespace Gpx.Render.Tests;

/// <summary>
/// A3 for macOS (lane M2): every WindowOptions member is applied on a real background window and read back from NSWindow, or documented as
/// ignored (docs/WINDOW-CHROME.md, "WindowOptions audit"). Members already covered elsewhere are named there; this group covers the ones that
/// had no background-window read-back: Title, Bounds, MinSize, Show, Focus, Resizable, Movable, BackgroundColor, Renderer, plus the ignored
/// AppId / Decorations / Popup (non-AnchoredPopup) / frame intervals.
/// </summary>
static class MacWindowOptionsTests
{
    static MacPlatform P => WindowTests.P;
    static Dictionary<string, string> Chrome(MacWindow w) =>
        w.DescribeChrome().Split(';', StringSplitOptions.RemoveEmptyEntries).Select(kv => kv.Split('=', 2)).ToDictionary(p => p[0], p => p[1]);

    public static void Register(TestRegistry t) => t.Group("window-options", t =>
    {
        if (Environment.GetEnvironmentVariable("GPX_SKIP_WINDOW") == "1") { t.Skip("all", "GPX_SKIP_WINDOW=1"); return; }

        t.Test("A3: Title, Bounds, MinSize, Resizable, Movable, BackgroundColor and Renderer are applied (background window, read back)", () =>
        {
            var o = new WindowOptions
            {
                Title = "a3 options ✓", Bounds = new Bounds(340, 160, 240, 130), MinSize = new Size(200, 100), Resizable = false, Movable = false,
                BackgroundColor = new Rgba(0.2f, 0.4f, 0.6f, 1), Renderer = RendererPreference.CoreGraphics,
            };
            var w = (MacWindow)P.OpenWindow(o);
            try
            {
                P.PumpEvents(0.02);
                var c = Chrome(w);
                Assert.Equal("a3 options ✓", c["title"], "Title → NSWindow.title");
                Assert.Equal("a3 options ✓", ((IPlatformWindow)w).Title);
                Assert.Equal("340,160,240x130", c["content"], "Bounds → content rect in Gpx screen coordinates: " + w.DescribeChrome());
                Assert.Equal(new Bounds(340, 160, 240, 130), w.ScreenBounds);
                Assert.Equal("200x100", c["min"], "MinSize → contentMinSize");
                Assert.True(c["resizable"] == "0" && !w.IsResizable, "Resizable=false drops NSWindowStyleMaskResizable");
                Assert.True(c["fullscreen_primary"] == "0", "not resizable → no fullscreen-primary collection behavior");
                Assert.Equal("0", c["movable"], "Movable=false → NSWindow.movable NO");
                Assert.Equal("0.200,0.400,0.600,1.000", c["bg"], "BackgroundColor → NSWindow.backgroundColor (sRGB)");
                if (Renderers.EnvironmentOverride is null)
                    Assert.True(c["renderer"] == "1" && w.RendererName == "coregraphics", "Renderer=CoreGraphics → CG lane: " + w.RendererName);

                var d = (MacWindow)P.OpenWindow(new WindowOptions { Title = "a3 defaults", Bounds = new Bounds(360, 180, 200, 100) });
                try
                {
                    var cd = Chrome(d);
                    Assert.True(cd["resizable"] == "1" && cd["movable"] == "1" && cd["min"] == "0x0" && cd["bg"] == "1.000,1.000,1.000,1.000",
                        "defaults: resizable, movable, no min size, white: " + d.DescribeChrome());
                }
                finally { d.Dispose(); }
            }
            finally { w.Dispose(); P.PumpEvents(0.02); }
        });

        t.Test("A3: Show=false opens hidden; Focus never keys a window in the no-activation modes (Focus=true and false alike)", () =>
        {
            int activations = MacPlatform.ActivationCount;
            var hidden = (MacWindow)P.OpenWindow(new WindowOptions { Title = "a3 hidden", Bounds = new Bounds(380, 200, 160, 90), Show = false });
            var focused = (MacWindow)P.OpenWindow(new WindowOptions { Title = "a3 focus", Bounds = new Bounds(400, 220, 160, 90), Focus = true });
            var unfocused = (MacWindow)P.OpenWindow(new WindowOptions { Title = "a3 nofocus", Bounds = new Bounds(420, 240, 160, 90), Focus = false });
            try
            {
                for (int i = 0; i < 10; i++) P.PumpEvents(0.01);
                Assert.Equal("0", Chrome(hidden)["visible"], "Show=false → not ordered in");
                Assert.True(Chrome(focused)["visible"] == "1" && Chrome(unfocused)["visible"] == "1", "Show=true → ordered in (behind, background mode)");
                Assert.True(Chrome(focused)["key"] == "0" && !focused.IsActive, "Focus=true does not key a window here (would activate the app)");
                Assert.True(Chrome(unfocused)["key"] == "0" && !unfocused.IsActive, "Focus=false: not key");
                Assert.Equal(activations, MacPlatform.ActivationCount, "no activation");
            }
            finally { hidden.Dispose(); focused.Dispose(); unfocused.Dispose(); P.PumpEvents(0.02); }
        });

        t.Test("A3: AppId, Decorations, Popup (non-AnchoredPopup kinds) and the frame intervals do not change the macOS window", () =>
        {
            string[] keys = ["titled", "fullsize", "titlebar_transparent", "class", "level", "resizable", "closable", "miniaturizable", "movable",
                "tabbing_id", "colorspace", "opaque", "effect", "min", "visible", "key", "bg", "content", "renderer"];
            var b = new Bounds(440, 260, 180, 90);
            var plain = (MacWindow)P.OpenWindow(new WindowOptions { Title = "a3 hints", Bounds = b });
            var hinted = (MacWindow)P.OpenWindow(new WindowOptions
            {
                Title = "a3 hints", Bounds = b, AppId = "dev.gpx.a3", Decorations = WindowDecorations.Client,
                InactiveFrameInterval = TimeSpan.FromMilliseconds(100), LowPowerFrameInterval = null, ThermalFrameInterval = TimeSpan.FromMilliseconds(50),
            });
            try
            {
                P.PumpEvents(0.02);
                var cp = Chrome(plain); var ch = Chrome(hinted);
                foreach (var k in keys) Assert.Equal(cp[k], ch[k], $"{k} unchanged by Linux hints / frame intervals");
                Assert.Equal(Decorations.Server, ((IPlatformWindow)hinted).Decorations, "macOS always reports server decorations");
            }
            finally { plain.Dispose(); hinted.Dispose(); P.PumpEvents(0.02); }
        });

        t.Test("no-activation mode: still never activated after the clipboard, dispatcher, power and window-options tests", () =>
            MacFocusTests.AssertNeverActivated("after the macOS window options tests"));
    });
}
