using Gpx;
using Gpx.ComponentKit;
using Gpx.ComponentKit.Base;
using Gpx.Components;
using Gpx.Testing;
using static Gpx.Ui;

namespace Gpx.ComponentKit.Tests;

static class ComponentTests
{
    public static void Register(TestRegistry t)
    {
        t.Test("theme/neutral overrides keep appearance, dimensions and motion preferences independent", () =>
        {
            var anchor = new KitAnchor();
            bool open = false;
            var cx = H.Open((w, app) => Div().P(10)
                .Child(Kit.Button("Open").AnchoredBy(anchor))
                .Child(Kit.Dialog("preview", open).Title("Preview")));
            var custom = Rgba.FromRgb(0x125599);
            cx.Update(app => app.SetKitThemeOverride(source =>
            {
                var theme = KitTheme.Neutral(source);
                return theme with { ControlHeight = 32, Colors = theme.Colors with { Primary = custom } };
            }));
            cx.RunUntilParked();
            Assert.Near(32, H.B(anchor).Height);
            Assert.True(H.Near(H.Pixel(cx, H.Center(anchor) with { X = H.B(anchor).Left + 6 }), custom));
            cx.Update(app => app.SetKitAppearance(Gpx.Styling.ThemeAppearance.Dark));
            cx.RunUntilParked();
            Assert.Equal(Rgba.FromRgb(0x0a0a0a), cx.App.KitTheme().Colors.Background);
            Assert.Equal(custom, cx.App.KitTheme().Colors.Primary);
            open = true;
            cx.Update(_ => cx.Window!.Refresh());
            cx.RunUntilParked();
            cx.AdvanceClock(TimeSpan.FromMilliseconds(60));
            cx.Update(_ => cx.Window!.Refresh());
            cx.RunUntilParked();
            Assert.True(H.Overlay(cx, "preview").Appear is > 0 and < 1, "dialog fades in");
            cx.Update(app => { app.ReduceMotion = true; cx.Window!.Refresh(); });
            cx.RunUntilParked();
            Assert.Near(1, H.Overlay(cx, "preview").Appear);
        });

        t.Group("button", t =>
        {
            t.Test("click, Tab then Enter/Space activate; disabled is skipped and ignores clicks", () =>
            {
                int ok = 0, off = 0;
                var a = new KitAnchor(); var b = new KitAnchor();
                var cx = H.Open((w, app) => Div().P(10).Flex().FlexCol().Gap(8)
                    .Child(Kit.Button("OK").OnClick((_, _, _) => ok++).AnchoredBy(a))
                    .Child(Kit.Button("Off").Disabled().OnClick((_, _, _) => off++).AnchoredBy(b)));
                cx.SimulateClick(H.Center(a));
                cx.SimulateClick(H.Center(b));
                Assert.Equal(1, ok); Assert.Equal(0, off);
                cx.Update(_ => cx.Window!.Blur());
                cx.SimulateKeystrokes("tab enter space");
                Assert.Equal(3, ok);
                Assert.Equal(1, cx.Window!.TabOrder.Count, "disabled button is not a tab stop");
            });

            t.Test("variants paint their tokens (scene + pixels); sizes set heights", () =>
            {
                var p = new KitAnchor(); var d = new KitAnchor(); var o = new KitAnchor(); var s = new KitAnchor(); var l = new KitAnchor();
                var cx = H.Open((w, app) => Div().P(10).Flex().FlexCol().Gap(8)
                    .Child(Kit.Button("Primary").AnchoredBy(p))
                    .Child(Kit.Button("Delete").Destructive().AnchoredBy(d))
                    .Child(Kit.Button("Outline").Outline().AnchoredBy(o))
                    .Child(Kit.Button("Small").Small().AnchoredBy(s))
                    .Child(Kit.Button("Large").Large().AnchoredBy(l)));
                var t = cx.App.KitTheme();
                Assert.True(H.Near(H.Pixel(cx, new Point(H.B(p).Left + 4, H.B(p).Center.Y)), t.Colors.Primary), "primary fill pixel");
                Assert.True(H.Near(H.Pixel(cx, new Point(H.B(d).Left + 4, H.B(d).Center.Y)), t.Colors.Destructive), "destructive fill pixel");
                Assert.True(H.Near(H.Pixel(cx, new Point(H.B(o).Left + 4, H.B(o).Center.Y)), t.Colors.Background), "outline is transparent over the background");
                Assert.True(H.Quads(cx).Any(q => q.Bounds == H.B(o) && H.Near(q.BorderColor, t.Colors.Input) && q.BorderWidths.Top == 1), "outline border uses the input token");
                Assert.Near(32, H.B(s).Height); Assert.Near(36, H.B(p).Height); Assert.Near(40, H.B(l).Height);
            });

            t.Test("focus-visible ring appears for keyboard focus only (paint only)", () =>
            {
                var a = new KitAnchor();
                var cx = H.Open((w, app) => Div().P(20).Child(Kit.Button("Ring").Outline().AnchoredBy(a)));
                var ring = cx.App.KitTheme().Colors.Ring;
                bool HasRing() => H.Shadows(cx).Any(sh => sh.Color.R == KitColor.Fade(ring, 0.45f).R && sh.Bounds.Width > H.B(a).Width);
                cx.SimulateClick(H.Center(a));
                Assert.False(HasRing(), "no ring after a mouse click");
                var before = H.B(a);
                cx.Update(_ => cx.Window!.Blur());
                cx.SimulateKeystrokes("tab");
                Assert.True(HasRing(), "ring after keyboard focus");
                Assert.Equal(before, H.B(a), "ring does not move layout");
            });
        });

        t.Group("toggles", t =>
        {
            t.Test("checkbox and switch toggle by click and Space; app owns the value", () =>
            {
                bool check = false, sw = true;
                var c = new KitAnchor(); var s = new KitAnchor();
                var cx = H.Open((w, app) => Div().P(10).Flex().FlexCol().Gap(8)
                    .Child(Kit.Checkbox("terms", check).Label("Accept").OnChange((v, w2, _) => { check = v; w2.Refresh(); }).AnchoredBy(c))
                    .Child(Kit.Switch("wifi", sw).Label("Wi-Fi").OnChange((v, w2, _) => { sw = v; w2.Refresh(); }).AnchoredBy(s)));
                cx.SimulateClick(H.Center(c));
                Assert.True(check);
                cx.SimulateClick(H.Center(s));
                Assert.False(sw);
                cx.Update(_ => cx.Window!.Blur());
                cx.SimulateKeystrokes("tab space tab space");
                Assert.False(check); Assert.True(sw);
                var t = cx.App.KitTheme();
                Assert.True(H.Quads(cx).Any(q => H.Near(q.Background.Color0, t.Colors.Primary)), "on switch track uses primary");
            });
        });

        t.Group("tabs", t =>
        {
            t.Test("click and arrow keys select (automatic activation); Home/End; one tab stop", () =>
            {
                string sel = "a";
                var cx = H.Open((w, app) => Div().P(10).Child(Kit.Tabs("tabs", sel)
                    .Tab("a", "Alpha").Tab("b", "Beta").Tab("c", "Gamma", disabled: true).Tab("d", "Delta")
                    .OnChange((v, w2, _) => { sel = v; w2.Refresh(); })
                    .Content(v => Div().Child("Panel " + v))));
                cx.SimulateKeystrokes("tab");
                cx.SimulateKeystrokes("right");
                Assert.Equal("b", sel);
                cx.SimulateKeystrokes("right");
                Assert.Equal("d", sel, "disabled tab skipped");
                cx.SimulateKeystrokes("home");
                Assert.Equal("a", sel);
                cx.SimulateKeystrokes("end");
                Assert.Equal("d", sel);
                Assert.Equal(1, cx.Window!.TabOrder.Count, "the tab list is a single tab stop");
            });
        });

        t.Group("dialog", t =>
        {
            t.Test("open moves focus in, Tab is trapped, Escape closes and focus returns to the opener", () =>
            {
                bool open = false; var log = new List<string>();
                var opener = new KitAnchor();
                var cx = H.Open((w, app) => Div().P(10).Flex().FlexCol().Gap(8)
                    .Child(Kit.Button("Before").OnClick((_, _, _) => log.Add("before")))
                    .Child(Kit.Button("Open dialog").OnClick((_, w2, _) => { open = true; w2.Refresh(); }).AnchoredBy(opener))
                    .Child(Kit.Dialog("confirm", open).Title("Delete?").Description("Cannot be undone.")
                        .Footer(Kit.Button("Cancel").Outline().OnClick((_, w2, _) => { log.Add("cancel"); open = false; w2.Refresh(); }),
                                Kit.Button("Delete").Destructive().OnClick((_, w2, _) => { log.Add("delete"); open = false; w2.Refresh(); }))
                        .OnOpenChange((v, w2, _) => { open = v; w2.Refresh(); })));
                cx.SimulateKeystrokes("tab tab enter");
                Assert.True(open, "opened from the keyboard");
                Assert.True(H.HasOverlay(cx, "confirm"));
                cx.SimulateKeystrokes("tab tab");
                cx.SimulateKeystrokes("enter");
                Assert.SequenceEqual(new[] { "cancel" }, log, "Cancel -> Delete -> Cancel: Tab stayed inside");
                Assert.False(open);
                cx.SimulateKeystrokes("enter");
                Assert.True(open, "focus returned to the opener: Enter reopened");
                cx.SimulateKeystrokes("escape");
                Assert.False(open, "Escape closed");
                Assert.False(H.HasOverlay(cx, "confirm"));
                cx.SimulateKeystrokes("enter");
                Assert.True(open, "focus returned to the opener after Escape too");
            });

            t.Test("scrim blocks clicks behind it and closes on click; alert dialogs ignore scrim clicks", () =>
            {
                bool open = true, alert = false; int behind = 0;
                var b = new KitAnchor();
                var cx = H.Open((w, app) => Div().P(10)
                    .Child(Kit.Button("Behind").OnClick((_, _, _) => behind++).AnchoredBy(b))
                    .Child(Kit.Dialog("d", open).Alert(alert).Title("Hi").OnOpenChange((v, w2, _) => { open = v; w2.Refresh(); })));
                cx.SimulateClick(H.Center(b));
                Assert.Equal(0, behind, "click did not reach the button behind the scrim");
                Assert.False(open, "scrim click closed the dialog");
                open = true; alert = true; cx.Update(_ => cx.Window!.Refresh()); cx.RunUntilParked();
                cx.SimulateClick(H.Center(b));
                Assert.True(open, "alert dialog stays open");
                var t = cx.App.KitTheme();
                Assert.True(H.Quads(cx).Any(q => H.Near(q.Background.Color0, t.Colors.Overlay)), "scrim painted with the overlay token");
            });
        });

        t.Group("menu", t =>
        {
            static MenuItem[] Items(List<string> log) =>
            [
                Kit.MenuLabel("File"),
                Kit.MenuItem("New").Shortcut("cmd-n").OnSelect((_, _) => log.Add("new")),
                Kit.MenuItem("Open").OnSelect((_, _) => log.Add("open")),
                Kit.MenuItem("Print").Disabled().OnSelect((_, _) => log.Add("print")),
                Kit.MenuSeparator(),
                Kit.MenuItem("Quit").Destructive().OnSelect((_, _) => log.Add("quit")),
            ];

            t.Test("dropdown: keyboard open, arrows skip disabled, Enter chooses, focus returns", () =>
            {
                var log = new List<string>();
                var cx = H.Open((w, app) => Div().P(10).Child(Kit.DropdownMenu("file", "File").Items(Items(log))));
                cx.SimulateKeystrokes("tab enter");
                Assert.True(H.HasOverlay(cx, "file"), "Enter on the trigger opens the menu");
                cx.SimulateKeystrokes("down down enter");
                Assert.SequenceEqual(new[] { "quit" }, log, "New -> Open -> (Print disabled) Quit");
                Assert.False(H.HasOverlay(cx, "file"), "closed after choosing");
                cx.SimulateKeystrokes("down");
                Assert.True(H.HasOverlay(cx, "file"), "Down on the refocused trigger reopens");
                cx.SimulateKeystrokes("escape");
                Assert.False(H.HasOverlay(cx, "file"));
                cx.SimulateKeystrokes("space o enter");
                Assert.Equal("open", log[^1], "typeahead 'o' -> Open");
            });

            t.Test("dropdown: opens below the trigger; mouse hover + click; outside click closes", () =>
            {
                var log = new List<string>();
                var outside = new KitAnchor();
                var cx = H.Open((w, app) => Div().P(10).Flex().FlexCol().Gap(200)
                    .Child(Kit.DropdownMenu("file", "File").Items(Items(log)))
                    .Child(Div().Id("outside").W(50).H(20).AnchoredBy(outside)));
                cx.SimulateClick(new Point(20, 20));
                var menu = H.Overlay(cx, "file").Bounds;
                Assert.True(menu.Top >= 10 + 36, $"menu below trigger, got {menu}");
                cx.SimulateClick(H.Center(outside));
                Assert.False(H.HasOverlay(cx, "file"), "outside click closed");
                cx.SimulateClick(new Point(20, 20));
                menu = H.Overlay(cx, "file").Bounds;
                // Rows: label (~30), New (32) -> click inside New.
                cx.SimulateClick(new Point(menu.Left + 20, menu.Top + 4 + 30 + 16));
                Assert.SequenceEqual(new[] { "new" }, log);
            });

            t.Test("context menu opens at the mouse on right click", () =>
            {
                var log = new List<string>();
                var cx = H.Open((w, app) => Div().P(10).Child(Kit.ContextMenu("ctx", Div().W(300).H(200).Child("Right-click me")).Items(Items(log))));
                cx.SimulateMouseDown(new Point(120, 80), MouseButton.Right);
                cx.SimulateMouseUp(new Point(120, 80), MouseButton.Right);
                var m = H.Overlay(cx, "ctx").Bounds;
                Assert.Near(120, m.Left); Assert.Near(82, m.Top);
                cx.SimulateKeystrokes("down enter");
                Assert.SequenceEqual(new[] { "new" }, log);
            });
        });

        t.Group("select", t =>
        {
            t.Test("keyboard open highlights the value; typeahead + Enter changes; Escape keeps", () =>
            {
                string? value = "b";
                var cx = H.Open((w, app) => Div().P(10).Child(Kit.Select("fruit", value)
                    .Option("a", "Apple").Option("b", "Banana").Option("c", "Cherry")
                    .OnChange((v, w2, _) => { value = v; w2.Refresh(); })));
                cx.SimulateKeystrokes("tab enter");
                Assert.True(H.HasOverlay(cx, "fruit"));
                cx.SimulateKeystrokes("down enter");
                Assert.Equal("c", value, "Down from Banana -> Cherry");
                cx.SimulateKeystrokes("space a enter");
                Assert.Equal("a", value, "typeahead");
                cx.SimulateKeystrokes("space down escape");
                Assert.Equal("a", value, "Escape does not change the value");
                Assert.False(H.HasOverlay(cx, "fruit"));
            });
        });

        t.Group("popover+tooltip+toast", t =>
        {
            t.Test("popover toggles from its trigger; Escape closes and returns focus", () =>
            {
                var cx = H.Open((w, app) => Div().P(10).Child(Kit.Popover("filters", "Filters").Content(() => Div().Flex().FlexCol().Gap(8)
                    .Child("Show archived").Child(Kit.Button("Apply")))));
                cx.SimulateKeystrokes("tab enter");
                Assert.True(H.HasOverlay(cx, "filters"));
                cx.SimulateKeystrokes("escape");
                Assert.False(H.HasOverlay(cx, "filters"));
                cx.SimulateKeystrokes("enter");
                Assert.True(H.HasOverlay(cx, "filters"), "focus was back on the trigger");
            });

            t.Test("tooltip appears after the hover delay and hides on exit", () =>
            {
                var a = new KitAnchor();
                var cx = H.Open((w, app) => Div().P(80).Child(Kit.Tooltip("tip", Kit.Button("Save").AnchoredBy(a), "Save (⌘S)")));
                cx.SimulateMouseMove(H.Center(a));
                Assert.False(H.HasOverlay(cx, "tip"), "not before the delay");
                cx.AdvanceClock(TimeSpan.FromMilliseconds(600));
                Assert.True(H.HasOverlay(cx, "tip"), "shown after the delay");
                Assert.True(H.Overlay(cx, "tip").Bounds.Bottom <= H.B(a).Top, "above the trigger");
                cx.SimulateMouseMove(new Point(600, 400));
                Assert.False(H.HasOverlay(cx, "tip"));
            });

            t.Test("toast shows bottom-right and auto-dismisses on the app clock", () =>
            {
                var cx = H.Open((w, app) => Div().P(10).Child("App"));
                cx.Update(app => app.ShowToast("Saved", "All changes stored."));
                cx.RunUntilParked();
                var b = H.Overlay(cx, "kit-toasts").Bounds;
                Assert.True(b.Right <= 640 && b.Right > 600 && b.Bottom > 440, $"bottom-right, got {b}");
                cx.AdvanceClock(TimeSpan.FromSeconds(5));
                Assert.False(H.HasOverlay(cx, "kit-toasts"), "dismissed after the duration");
            });
        });

        t.Group("textfield", t =>
        {
            t.Test("typing edits the app's TextInput; ring while focused; disabled is not focusable", () =>
            {
                Entity<TextInput>? input = null; bool disabled = false;
                var box = new KitAnchor();
                var cx = H.Open((w, app) =>
                {
                    input ??= TextInput.New(app, "", "Name");
                    return Div().P(10).W(300).Child(Kit.Button("First")).Child(Kit.TextField(input).Label("Name").Disabled(disabled).AnchoredBy(box));
                });
                cx.SimulateKeystrokes("tab tab");
                cx.SimulateInput("Ada");
                Assert.Equal("Ada", cx.Read(input!).Text);
                var ring = cx.App.KitTheme().Colors.Ring;
                Assert.True(H.Shadows(cx).Any(s => H.Near(s.Color, KitColor.Fade(ring, 0.45f), 0.05f)), "focus ring around the field");
                disabled = true; cx.Update(_ => cx.Window!.Refresh()); cx.RunUntilParked();
                Assert.Equal(1, cx.Window!.TabOrder.Count, "disabled field left the tab order");
                Assert.Null(cx.Window!.FocusedHandle, "focus removed from the disabled field");
            });
        });
    }
}
