using Gpx;
using Gpx.ComponentKit;
using Gpx.ComponentKit.Base;
using Gpx.Styling;
using Gpx.Testing;
using static Gpx.Ui;

namespace Gpx.ComponentKit.Tests;

static class BaseTests
{
    public static void Register(TestRegistry t)
    {
        t.Group("base", t =>
        {
            t.Test("placement/below, flips above when no room, shifts into the viewport", () =>
            {
                var vp = new Size(400, 300);
                var p = Placement.Compute(new Bounds(10, 10, 80, 20), new Size(100, 50), vp, OverlaySide.Bottom, OverlayAlign.Start, 4);
                Assert.Equal(new Point(10, 34), p);
                var flipped = Placement.Compute(new Bounds(10, 270, 80, 20), new Size(100, 50), vp, OverlaySide.Bottom, OverlayAlign.Start, 4);
                Assert.Equal(new Point(10, 216), flipped, "flipped above the anchor");
                var shifted = Placement.Compute(new Bounds(380, 10, 10, 20), new Size(100, 50), vp, OverlaySide.Bottom, OverlayAlign.Start, 4);
                Assert.Equal(292f, shifted.X, "kept 8px inside the right edge");
                var centered = Placement.Compute(new Bounds(100, 100, 40, 20), new Size(20, 10), vp, OverlaySide.Top, OverlayAlign.Center, 6);
                Assert.Equal(new Point(110, 84), centered);
            });

            t.Test("listnav/next/prev skip disabled and wrap; home/end", () =>
            {
                var nav = new ListNavigator { Count = 5, IsDisabled = i => i == 1 || i == 4 };
                Assert.Equal(0, nav.Next());
                Assert.Equal(2, nav.Next(), "skips disabled 1");
                Assert.Equal(3, nav.Next());
                Assert.Equal(0, nav.Next(), "wraps past disabled 4");
                Assert.Equal(3, nav.Prev(), "wraps backwards");
                Assert.Equal(0, nav.First());
                Assert.Equal(3, nav.Last());
                nav.Loop = false; nav.Highlighted = 3;
                Assert.Equal(3, nav.Next(), "no wrap when Loop is false");
            });

            t.Test("listnav/typeahead matches prefixes, cycles same letter, resets after timeout", () =>
            {
                string[] labels = ["Apple", "Banana", "Blueberry", "Cherry", "Bread"];
                var nav = new ListNavigator { Count = labels.Length, Label = i => labels[i] };
                var now = TimeSpan.FromSeconds(10);
                Assert.True(nav.Typeahead("b", now));
                Assert.Equal(1, nav.Highlighted);
                Assert.True(nav.Typeahead("l", now + TimeSpan.FromMilliseconds(100)));
                Assert.Equal(2, nav.Highlighted, "'bl' -> Blueberry");
                Assert.True(nav.Typeahead("c", now + TimeSpan.FromSeconds(3)));
                Assert.Equal(3, nav.Highlighted, "buffer reset after the timeout: 'c' -> Cherry");
                nav.Highlighted = 1;
                Assert.True(nav.Typeahead("b", now + TimeSpan.FromSeconds(6)));
                Assert.True(nav.Typeahead("b", now + TimeSpan.FromSeconds(6.1)));
                Assert.Equal(4, nav.Highlighted, "repeated 'b' cycles Banana -> Blueberry -> Bread");
            });

            t.Test("roving/arrow keys move focus, Home/End, one tab stop for the group", () =>
            {
                var pressed = new List<string>();
                string[] names = ["a", "b", "c", "d"];
                var cx = H.Open((w, app) =>
                {
                    var row = Div().Flex().FlexRow().Gap(4);
                    var group = RovingFocusGroup.Begin(w, app, "grp");
                    foreach (var n in names)
                    {
                        var h = group.Item("item-" + n, current: n == "b", disabled: n == "c");
                        row.Child(Div().Id("item-" + n).TrackFocus(h).W(40).H(20).OnClick((_, _, _) => pressed.Add(n)));
                    }
                    group.Attach(row);
                    return Div().Child(Kit.Button("Before")).Child(row).Child(Kit.Button("After"));
                });
                cx.SimulateKeystrokes("tab tab");
                cx.SimulateKeystrokes("enter");
                Assert.SequenceEqual(new[] { "b" }, pressed, "Tab lands on the current item");
                cx.SimulateKeystrokes("right enter");
                Assert.Equal("d", pressed[^1], "Right skips disabled c");
                cx.SimulateKeystrokes("right enter");
                Assert.Equal("a", pressed[^1], "wraps to the first");
                cx.SimulateKeystrokes("end enter home enter");
                Assert.SequenceEqual(new[] { "b", "d", "a", "d", "a" }, pressed);
                Assert.Equal(3, cx.Window!.TabOrder.Count, "Before, one group stop, After");
            });

            t.Test("focusscope/trap cycles Tab inside, autofocus first stop, restore on unmount", () =>
            {
                bool show = false; var log = new List<string>();
                var cx = H.Open((w, app) =>
                {
                    var page = Div().Flex().FlexCol()
                        .Child(Kit.Button("Outside").OnClick((_, w2, _) => { show = true; w2.Refresh(); }));
                    if (show)
                        page.Child(new FocusScope("scope", Div().Flex().FlexCol()
                            .Child(Kit.Button("One").OnClick((_, _, _) => log.Add("one")))
                            .Child(Kit.Button("Two").OnClick((_, _, _) => log.Add("two")))
                            .Child(Kit.Button("Close").OnClick((_, w2, _) => { show = false; w2.Refresh(); })))
                            .Trap().AutoFocus().Restore());
                    return page;
                });
                cx.SimulateKeystrokes("tab enter");
                Assert.True(show, "Outside opened the scope");
                cx.SimulateKeystrokes("enter");
                Assert.SequenceEqual(new[] { "one" }, log, "autofocus moved to the first stop");
                cx.SimulateKeystrokes("tab tab tab enter");
                Assert.SequenceEqual(new[] { "one", "one" }, log, "Tab wrapped inside the trap (One, Two, Close, One)");
                cx.SimulateKeystrokes("shift-tab enter");
                Assert.False(show, "Shift-Tab from One wrapped to Close");
                cx.SimulateKeystrokes("enter");
                Assert.True(show, "focus returned to Outside, Enter reopened");
            });

            t.Test("errors/an overlay without Kit.Root and duplicate ids in one view throw with the fix", () =>
            {
                var ex = Assert.Throws<InvalidOperationException>(() => H.Open((w, app) => Kit.Dialog("d", true).Title("x"), root: false));
                Assert.True(ex.Message.Contains("needs a Kit.Root in this window") && ex.Message.Contains("Fix:") && ex.Message.Contains("Kit.Root(yourContent)"), ex.Message);
                ex = Assert.Throws<InvalidOperationException>(() => H.Open((w, app) => Div().Child(Kit.Button("Save")).Child(Kit.Button("Save"))));
                Assert.True(ex.Message.Contains(".Id(") && ex.Message.Contains("button:Save") && ex.Message.Contains("would share it") && ex.Message.Contains("Fix:"), ex.Message);
            });
        });

        t.Group("theme", t =>
        {
            t.Test("derived from S tokens; override changes the primary fill", () =>
            {
                var cx = H.Open((w, app) => Div().P(10).Child(Kit.Button("Go")));
                var kt = cx.App.KitTheme();
                Assert.Equal(Theme.Light.Colors.Accent, kt.Colors.Primary, "primary = S accent");
                Assert.True(H.Quads(cx).Any(q => H.Near(q.Background.Color0, kt.Colors.Primary)), "button painted with primary");
                var rose = Colors.Rgb(0xE11D48);
                cx.Update(app => app.SetKitThemeOverride(t => t with { Colors = t.Colors with { Primary = rose } }));
                cx.RunUntilParked();
                Assert.True(H.Quads(cx).Any(q => H.Near(q.Background.Color0, rose)), "override applied at runtime");
            });

            t.Test("light/dark switch changes paint only (same geometry, different colors)", () =>
            {
                var cx = H.Open((w, app) => Div().P(10).Flex().FlexCol().Gap(8)
                    .Child(Kit.Button("Primary")).Child(Kit.Button("Outline").Outline())
                    .Child(Kit.Checkbox("c", true).Label("Check")).Child(Kit.Switch("s", false).Label("Switch"))
                    .Child(Kit.Tabs("tabs", "a").Tab("a", "Alpha").Tab("b", "Beta")));
                var light = H.Quads(cx);
                var draws = cx.Window!.Diagnostics.LayoutPasses;
                cx.Update(app => app.SetKitAppearance(ThemeAppearance.Dark));
                cx.RunUntilParked();
                var dark = H.Quads(cx);
                Assert.Equal(light.Count, dark.Count, "same number of quads");
                for (int i = 0; i < light.Count; i++) Assert.Equal(light[i].Bounds, dark[i].Bounds, $"quad {i} bounds");
                Assert.True(light.Zip(dark).Count(p => !H.Near(p.First.Background.Color0, p.Second.Background.Color0)) >= 3, "fills changed");
                Assert.True(H.Near(H.Pixel(cx, new Point(600, 400)), KitTheme.Dark.Colors.Background), "root background is the dark token");
            });
        });
    }
}
