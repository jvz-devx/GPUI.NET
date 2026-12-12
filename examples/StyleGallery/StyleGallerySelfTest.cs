using Gpx;
using Gpx.Examples;
using Gpx.Platform.Mac;
using Gpx.Platform.Mac.Testing;
using Gpx.Styling;

namespace StyleGalleryExample;

/// <summary>
/// GPX_SELFTEST=1 / --self-test: drives the real window with synthesized AppKit events (MacWindowSimulation.Simulate*) and checks the
/// presented frame's pixels: theme switch by key binding, hover/press colors, disabled, group hover, focus-visible ring and
/// the layout playground. Evidence: artifacts/selftest/StyleGallery/selftest.json + PNGs.
/// </summary>
static class StyleGallerySelfTest
{
    static Rgba Mix(Rgba top, Rgba under, float a) => new(top.R * a + under.R * (1 - a), top.G * a + under.G * (1 - a), top.B * a + under.B * (1 - a), 1);

    public static void Run(SelfTestRunner t, App cx, WindowHandle<Gallery> handle, Window native)
    {
        t.Start(cx, async cx =>
        {
            var window = handle.Window;
            float s = native.ScaleFactor;
            async Task Frames(int n = 2) => await Probe.Frames(window, n);

            await Frames(3);
            t.Renderer(native);
            var light = Theme.Light.Colors; var dark = Theme.Dark.Colors;
            string[] probes = ["theme-button", "layout-card", "type-card", "paint-card", "state-card", "primary", "disabled", "focusable", "group-card", "group-icon", "box-0", "box-3", "gradient-90"];
            if (!t.CheckPainted("layout:all-panels-painted", probes)) return;
            t.Check("theme:default-light", cx.Theme() == Theme.Light, cx.Theme().Name);

            var card = Probe.RequireBounds("layout-card");
            t.Capture("light", native,
                PixelProbe.At(s, "app-background", "layout-card", -8, 20, light.Background),
                PixelProbe.At(s, "card-surface", "layout-card", 8, -1, light.Surface),
                PixelProbe.At(s, "primary-accent", "primary", 4, -1, light.Accent),
                PixelProbe.At(s, "group-icon-idle", "group-icon", 12, 12, light.BorderStrong),
                PixelProbe.At(s, "gradient-start", "gradient-90", 3, -1, light.Accent, 24),
                PixelProbe.At(s, "gradient-end", "gradient-90", Probe.RequireBounds("gradient-90").Width - 3, -1, light.Success, 24));

            // Theme switch through the key binding (cmd-t → ToggleThemeAction in the "Gallery" context).
            // The theme button's label changes ("Dark theme" ↔ "Light theme"), so it may resize; everything else must not move.
            var before = probes.Where(p => p != "theme-button").ToDictionary(p => p, Probe.RequireBounds);
            var d0 = window.Diagnostics.ToString();
            native.SimulateKeystrokes("secondary-t");
            await Frames();
            t.Check("theme:cmd-t→dark", cx.Theme() == Theme.Dark, cx.Theme().Name);
            var moved = before.Keys.Where(p => Probe.RequireBounds(p) != before[p]).ToList();
            t.Check("theme:geometry-unchanged", moved.Count == 0, moved.Count == 0 ? "all probe bounds identical after the switch" : "moved: " + string.Join(", ", moved));
            t.Fact("diagnosticsBeforeThemeSwitch", d0);
            t.Fact("diagnosticsAfterThemeSwitch", window.Diagnostics.ToString());
            t.Capture("dark", native,
                PixelProbe.At(s, "app-background", "layout-card", -8, 20, dark.Background),
                PixelProbe.At(s, "card-surface", "layout-card", 8, -1, dark.Surface),
                PixelProbe.At(s, "primary-accent", "primary", 4, -1, dark.Accent),
                PixelProbe.At(s, "group-icon-idle", "group-icon", 12, 12, dark.BorderStrong));

            // Hover + press the primary button.
            var primary = Probe.RequireBounds("primary");
            native.SimulateMouseMove(primary.Center);
            await Frames();
            t.Capture("primary-hover", native, PixelProbe.At(s, "primary-hover", "primary", 4, -1, dark.AccentHover));
            native.SimulateMouseDown(primary.Center);
            await Frames();
            t.Capture("primary-active", native, PixelProbe.At(s, "primary-active", "primary", 4, -1, dark.AccentActive));
            native.SimulateMouseUp(primary.Center);
            await Frames();

            // Disabled: 50% opacity over the card surface, and hover/press do not change it.
            var disabled = Probe.RequireBounds("disabled");
            native.SimulateMouseMove(disabled.Center);
            native.SimulateMouseDown(disabled.Center);
            await Frames();
            t.Capture("disabled-pressed", native, PixelProbe.At(s, "disabled-unchanged", "disabled", 4, -1, Mix(dark.Accent, dark.Surface, 0.5f)));
            native.SimulateMouseUp(disabled.Center);

            // group_hover: pointer on the row (not on the dot) recolors the dot; the row gets its own hover refinement.
            var group = Probe.RequireBounds("group-card");
            native.SimulateMouseMove(new Point(group.Right - 12, group.Center.Y));
            await Frames();
            t.Capture("group-hover", native,
                PixelProbe.At(s, "group-icon-hovered", "group-icon", 12, 12, dark.Accent),
                PixelProbe.At(s, "group-card-hover-bg", "group-card", group.Width - 6, -1, dark.SurfaceRaised));

            // focus_visible: Tab moves focus by keyboard, the focus ring (2px Focus border) appears.
            native.SimulateKeystrokes("tab");
            await Frames();
            t.Capture("focus-visible", native, PixelProbe.At(s, "focus-ring", "focusable", 1, -1, dark.Focus, 12));

            // Layout playground: cmd-d flips row → column, cmd-j moves the boxes (justify start → center), click flips back.
            var r0 = (Probe.RequireBounds("box-0"), Probe.RequireBounds("box-1"));
            t.Check("playground:row", r0.Item1.Top == r0.Item2.Top && r0.Item2.Left > r0.Item1.Left, $"box-0 {r0.Item1}, box-1 {r0.Item2}");
            native.SimulateKeystrokes("secondary-d");
            await Frames();
            var c0 = (Probe.RequireBounds("box-0"), Probe.RequireBounds("box-1"));
            t.Check("playground:cmd-d→column", c0.Item1.Left == c0.Item2.Left && c0.Item2.Top > c0.Item1.Top, $"box-0 {c0.Item1}, box-1 {c0.Item2}");
            native.SimulateKeystrokes("secondary-j");
            await Frames();
            var j0 = Probe.RequireBounds("box-0");
            t.Check("playground:cmd-j→justify-center", j0.Top > c0.Item1.Top, $"box-0 top {c0.Item1.Top} → {j0.Top}");
            native.SimulateClick(Probe.RequireBounds("direction-button").Center);
            await Frames();
            var b0 = Probe.RequireBounds("box-0"); var b1 = Probe.RequireBounds("box-1");
            t.Check("playground:click→row", b0.Top == b1.Top && b1.Left > b0.Left, $"box-0 {b0}, box-1 {b1}");

            // Theme button click switches back to light.
            native.SimulateClick(Probe.RequireBounds("theme-button").Center);
            await Frames();
            native.SimulateMouseMove(new Point(card.Left - 8, card.Top + 20));
            await Frames();
            t.Check("theme:click→light", cx.Theme() == Theme.Light, cx.Theme().Name);
            t.Capture("light-again", native,
                PixelProbe.At(s, "app-background", "layout-card", -8, 20, light.Background),
                PixelProbe.At(s, "primary-accent", "primary", 4, -1, light.Accent));
        }, TimeSpan.FromSeconds(45));
    }
}
