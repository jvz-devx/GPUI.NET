using Gpx;
using Gpx.ComponentKit;
using Gpx.ComponentKit.Base;
using Gpx.Headless;
using Gpx.Styling;
using Gpx.Testing;
using static Gpx.Ui;

namespace Gpx.ComponentKit.Tests;

/// <summary>
/// What Kit's own code costs per frame: theme lookups, retained-state keys, and the hover, pressed and focus-ring styles that
/// components share per theme. The sharing tests come with paint-level checks, because a shared style that went stale or leaked
/// from one control to another would be a visible bug.
/// </summary>
static class RenderCostTests
{
    sealed class Box { public Box? Inner; public int Tag; }
    sealed class Counter { public int Value; }

    // Cached delegates, so the measured calls differ only in what Kit adds on top of Window.WithElementState.
    static readonly Func<Box> s_newBox = static () => new Box();
    static readonly Func<Box?, Window, (Box, Box)> s_rawBox = static (s, _) => { s ??= new Box(); return (s, s); };

    /// <summary>Runs an action while it renders: tests use it to act inside Kit.Root and inside an overlay.</summary>
    sealed class RenderProbe(Action<Window> onRender) : IRenderOnce
    {
        public IIntoElement Render(Window window, App cx) { onRender(window); return Div(); }
    }

    static void NextFrame(TestAppContext cx)
    {
        cx.Update(_ => cx.Window!.Refresh());
        cx.RunUntilParked();
    }

    static bool SameRgb(Rgba a, Rgba b) => MathF.Abs(a.R - b.R) <= 0.005f && MathF.Abs(a.G - b.G) <= 0.005f && MathF.Abs(a.B - b.B) <= 0.005f;

    public static void Register(TestRegistry t) => t.Group("render-cost", t =>
    {
        t.Test("theme: an explicit theme with an override resolves once and stays one instance until either changes", () =>
        {
            var cx = H.Open((w, app) => Div());
            int calls = 0;
            var red = new Rgba(1, 0, 0, 1);
            cx.Update(app =>
            {
                app.SetKitTheme(KitTheme.Light with { Name = "Explicit" });
                app.SetKitThemeOverride(th => { calls++; return th with { Colors = th.Colors with { Primary = red } }; });
            });
            cx.RunUntilParked();
            KitTheme first = KitTheme.Light, second = KitTheme.Light;
            cx.Update(app => { first = app.KitTheme(); });
            NextFrame(cx);
            cx.Update(app => { second = app.KitTheme(); });
            Assert.True(ReferenceEquals(first, second), "same instance across calls and frames");
            Assert.Equal(1, calls, "the override ran once");
            Assert.Equal("Explicit", first.Name);
            Assert.Equal(red, first.Colors.Primary);

            long perCall = 0;
            cx.Update(app =>
            {
                app.KitTheme();
                perCall = Alloc.Measure(() => { for (int i = 0; i < 256; i++) app.KitTheme(); }) / 256;
            });
            Assert.True(perCall < 64, $"reading the theme allocates {perCall} B per call; a cached theme costs none (a record copy is over 400 B)");

            KitTheme now = KitTheme.Light;
            cx.Update(app => app.SetKitThemeOverride(th => th with { Name = "Second" }));
            cx.Update(app => { now = app.KitTheme(); });
            Assert.Equal("Second", now.Name, "a new override replaces the cached result");
            Assert.Equal(KitTheme.Light.Colors.Primary, now.Colors.Primary, "the old override is gone");
            cx.Update(app => app.SetKitTheme(KitTheme.Dark));
            cx.Update(app => { now = app.KitTheme(); });
            Assert.Equal("Second", now.Name, "a new explicit theme goes through the override again");
            Assert.Equal(ThemeAppearance.Dark, now.Appearance);
            cx.Update(app => app.SetKitThemeOverride(null));
            cx.Update(app => { now = app.KitTheme(); });
            Assert.True(ReferenceEquals(KitTheme.Dark, now), "without an override the explicit theme is returned as it is");
            cx.Update(app => app.SetKitTheme(null));
            cx.Update(app => { now = app.KitTheme(); });
            Assert.True(now.Name.StartsWith("Kit ", StringComparison.Ordinal), "back to the theme derived from the app theme");
        });

        t.Test("state key: gpx-kit, the view, the overlay scope, then the id; one array per key", () =>
        {
            GlobalElementId? plain = null, numbered = null, scoped = null;
            EntityId? view = null;
            long perKey = 0;
            var cx = H.Open((w, app) =>
            {
                view = w.CurrentView;
                plain = KitState.Key(w, "probe");
                numbered = KitState.Key(w, ("row", 7));
                perKey = Alloc.Measure(() => { for (int i = 0; i < 64; i++) KitState.Key(w, "probe"); }) / 64;
                // Overlays need the Kit.Root around this content, so the request comes from a component inside it.
                return new RenderProbe(w2 => Overlays.Request(w2, new OverlayRequest
                {
                    Key = "layer",
                    FullWindow = true,
                    Build = (_, _) => new RenderProbe(w3 => scoped = KitState.Key(w3, "inside")),
                }));
            });
            cx.RunUntilParked();
            Assert.True(view is not null, "rendered inside a view");
            var viewId = new ElementId("view", (long)view!.Value.Value);
            Assert.SequenceEqual(new ElementId[] { "gpx-kit", viewId, "probe" }, Assert.NotNull(plain).Path);
            Assert.SequenceEqual(new ElementId[] { "gpx-kit", viewId, ("row", 7) }, Assert.NotNull(numbered).Path);
            var path = Assert.NotNull(scoped, "the overlay rendered").Path;
            Assert.Equal(new ElementId("gpx-kit"), path[0]);
            Assert.Equal(H.Overlay(cx, "layer").ScopeId, path[path.Count - 2], "components inside an overlay are keyed under it: " + scoped);
            Assert.Equal(new ElementId("inside"), path[path.Count - 1]);
            Assert.True(perKey <= 200, $"a state key allocates {perKey} B; the path array plus the key object stay under 200 B (a list and a copy took over 300 B)");
        });

        t.Test("overlays: structured keys and owning views keep separate control, focus and entrance state", () =>
        {
            using var cx = TestAppContext.New(new Size(400, 300));
            cx.Update(app => app.SetKitThemeOverride(KitTheme.Neutral));
            var handles = new FocusHandle?[3];
            var counters = new Counter?[3];
            var clicks = new int[3];
            bool showLast = false, reverse = false;
            void Show(Window window, ElementId key, int index) => Overlays.Request(window, new OverlayRequest
            {
                Key = key,
                Build = (w, app) =>
                {
                    counters[index] = KitState.Get(w, "state", static () => new Counter());
                    return Div().Child(new RenderProbe(owner => handles[index] = KitState.FocusHandle(owner, app, "button")))
                        .Child(Kit.Button($"Action {index}").Id("shared-action").OnClick((_, _, _) => clicks[index]++));
                },
            });
            // Register from components, as Dialog and Select do. A retained view may skip its own Render.
            var first = cx.New(() => new KitView((_, _) => new RenderProbe(w =>
            {
                Show(w, ("row", 7), 0);
                Show(w, "row-7", 1);
            })));
            var second = cx.New(() => new KitView((_, _) => new RenderProbe(w =>
            {
                if (showLast) Show(w, ("row", 7), 2);
            })));
            cx.OpenWindow(() => new KitView((_, _) => Kit.Root(reverse
                ? Div().Child(second).Child(first) : Div().Child(first).Child(second))));
            NextFrame(cx);
            var original = handles.ToArray();
            cx.AdvanceClock(TimeSpan.FromMilliseconds(250));
            showLast = reverse = true;
            NextFrame(cx);
            Assert.Equal(3, handles.OfType<FocusHandle>().Distinct().Count());
            Assert.Equal(3, counters.OfType<Counter>().Distinct().Count());
            Assert.Equal(original[0], handles[0]);
            Assert.Equal(original[1], handles[1]);
            var overlays = H.WinState(cx).Overlays;
            Assert.Equal(3, overlays.Count);
            Assert.True(overlays[0].Appear < 1, "the new owner gets its own entrance");
            Assert.Near(1, overlays[1].Appear);
            Assert.Near(1, overlays[2].Appear);
            cx.Window!.AccessibilityActive = true;
            NextFrame(cx);
            for (int i = 0; i < clicks.Length; i++)
            {
                var button = cx.Window.AccessibilityTree.Nodes.Single(n => n.Label == $"Action {i}");
                Assert.True(cx.Update(app => cx.Window.PerformAccessibilityAction(button.Id, AccessibilityAction.Click, app)));
                Assert.Equal(1, clicks[i], "each overlay must receive its own action");
            }
        });

        t.Test("overlays: a cached child reaches full opacity without an explicit refresh", () =>
        {
            using var cx = TestAppContext.New(new Size(100, 100));
            cx.Update(app => app.SetKitThemeOverride(KitTheme.Neutral));
            var pane = cx.New(() => new KitView((_, _) => Div().SizeFull().Bg(Rgba.Black)));
            cx.OpenWindow(() => new KitView((_, _) => Kit.Root(new RenderProbe(w => Overlays.Request(w,
                new OverlayRequest
                {
                    Key = "fade",
                    FullWindow = true,
                    Build = (_, _) => pane.ToAnyView().Cached(s => s.Size(80)),
                })))));
            cx.RunUntilParked();
            var point = new Point(40, 40);
            Assert.True(H.Near(H.Pixel(cx, point), Rgba.White));
            cx.AdvanceClock(TimeSpan.FromMilliseconds(60));
            cx.RunUntilParked();
            Assert.True(H.Pixel(cx, point).R is > 0 and < 1, "an intermediate frame is visible");
            cx.AdvanceClock(TimeSpan.FromMilliseconds(200));
            cx.RunUntilParked();
            Assert.True(H.Near(H.Pixel(cx, point), Rgba.Black), "the cached pane must not replay its transparent first frame");
        });

        t.Test("retained state: created once per id and type, nested creates work, no closure per call", () =>
        {
            int creates = 0;
            Box? outer = null;
            Counter? counter = null;
            long kitBytes = 0, rawBytes = 0;
            string? duplicate = null;
            bool firstClaimThrew = false;
            var cx = H.Open((w, app) =>
            {
                // The outer create asks for another state of the same type while it runs.
                outer = KitState.Get(w, "outer", () =>
                {
                    creates++;
                    return new Box { Tag = 1, Inner = KitState.Get(w, "inner", () => { creates++; return new Box { Tag = 2 }; }) };
                });
                counter = KitState.Get(w, "outer", () => new Counter());
                counter.Value++;

                rawBytes = Alloc.Measure(() => { for (int i = 0; i < 64; i++) w.WithElementState(KitState.Key(w, "plain"), s_rawBox); }) / 64;
                kitBytes = Alloc.Measure(() => { for (int i = 0; i < 64; i++) KitState.Get(w, "plain", s_newBox); }) / 64;

                try { KitState.FocusHandle(w, app, "twice"); } catch (InvalidOperationException) { firstClaimThrew = true; }
                try { KitState.FocusHandle(w, app, "twice"); } catch (InvalidOperationException ex) { duplicate = ex.Message; }
                return Div();
            });
            var firstOuter = Assert.NotNull(outer);
            Assert.Equal(2, creates);
            Assert.Equal(1, firstOuter.Tag);
            Assert.Equal(2, Assert.NotNull(firstOuter.Inner).Tag);
            Assert.Equal(1, Assert.NotNull(counter).Value, "another state type under the same id is its own state");
            NextFrame(cx);
            Assert.True(ReferenceEquals(firstOuter, outer), "the same state on the next frame");
            Assert.Equal(2, creates, "create runs once");
            Assert.Equal(2, Assert.NotNull(counter).Value);
            Assert.False(firstClaimThrew, "one claim per frame is fine on every frame");
            Assert.True(Assert.NotNull(duplicate, "a second claim of the id in one frame throws").Contains("use the id 'twice'", StringComparison.Ordinal), duplicate);
            Assert.True(kitBytes - rawBytes < 48, $"KitState.Get costs {kitBytes} B per call against {rawBytes} B for Window.WithElementState with the same key; a closure and its delegate would add 88 B");
        });

        t.Test("buttons of one variant and checkboxes share one hover, pressed and focus-ring style per theme", () =>
        {
            (Div A, Div B, Div Secondary, Div Link, Div Off, Div Check1, Div Check2)? frame = null;
            var cx = H.Open((w, app) =>
            {
                var f = (A: (Div)new Button("A").Render(w, app), B: (Div)new Button("B").Render(w, app),
                    Secondary: (Div)new Button("Secondary").Secondary().Render(w, app), Link: (Div)new Button("Link").Link().Render(w, app),
                    Off: (Div)new Button("Off").Disabled().Render(w, app),
                    Check1: (Div)new Checkbox("c1", false).Label("One").Render(w, app), Check2: (Div)new Checkbox("c2", true).Label("Two").Render(w, app));
                frame = f;
                return Div().Flex().FlexCol().Gap(4).Child(f.A).Child(f.B).Child(f.Secondary).Child(f.Link).Child(f.Off).Child(f.Check1).Child(f.Check2);
            });
            var first = frame!.Value;
            var hover = Assert.NotNull(first.A.Interactivity.HoverStyle);
            var pressed = Assert.NotNull(first.A.Interactivity.ActiveStyle);
            var ring = Assert.NotNull(first.A.Interactivity.FocusVisibleStyle);
            Assert.True(ReferenceEquals(hover, first.B.Interactivity.HoverStyle), "same variant: one hover style");
            Assert.True(ReferenceEquals(pressed, first.B.Interactivity.ActiveStyle), "same variant: one pressed style");
            Assert.True(ReferenceEquals(ring, first.B.Interactivity.FocusVisibleStyle), "one focus ring");
            Assert.False(ReferenceEquals(hover, first.Secondary.Interactivity.HoverStyle), "another variant has its own hover style");
            Assert.True(ReferenceEquals(ring, first.Secondary.Interactivity.FocusVisibleStyle), "the focus ring is the same for every variant");
            Assert.NotNull(first.Link.Interactivity.HoverStyle, "a link underlines on hover");
            Assert.Null(first.Link.Interactivity.ActiveStyle, "a link has no pressed style");
            Assert.Null(first.Off.Interactivity.HoverStyle, "disabled: no hover");
            Assert.Null(first.Off.Interactivity.ActiveStyle, "disabled: no pressed style");
            Assert.Null(first.Off.Interactivity.FocusVisibleStyle, "disabled: no focus ring");
            var checkRing = Assert.NotNull(first.Check1.Interactivity.FocusVisibleStyle);
            Assert.True(ReferenceEquals(checkRing, first.Check2.Interactivity.FocusVisibleStyle), "checkboxes share their focus ring");

            NextFrame(cx);
            Assert.True(ReferenceEquals(hover, frame!.Value.A.Interactivity.HoverStyle), "kept across frames while the theme stays");
            cx.Update(app => app.SetKitThemeOverride(th => th with { Colors = th.Colors with { Primary = new Rgba(1, 0, 0, 1) } }));
            cx.RunUntilParked();
            Assert.False(ReferenceEquals(hover, frame!.Value.A.Interactivity.HoverStyle), "a changed theme gets new styles");
            Assert.False(ReferenceEquals(checkRing, frame!.Value.Check1.Interactivity.FocusVisibleStyle), "a changed theme gets a new checkbox ring");
        });

        t.Test("shared state styles repaint with the theme and stay on their own control (hover, pressed, focus ring)", () =>
        {
            var go = new KitAnchor(); var other = new KitAnchor(); var check = new KitAnchor();
            var cx = H.Open((w, app) => Div().P(20).Flex().FlexCol().ItemsStart().Gap(12)
                .Child(Kit.Button("Go").AnchoredBy(go))
                .Child(Kit.Button("Other").AnchoredBy(other))
                .Child(Kit.Checkbox("check", false).Label("Check").AnchoredBy(check)));
            Rgba Fill(KitAnchor a) => H.Pixel(cx, new Point(H.B(a).Left + 6, H.B(a).Center.Y));
            bool Ring(KitAnchor a, Rgba ring) => H.Shadows(cx).Any(sh => SameRgb(sh.Color, KitColor.Fade(ring, 0.45f)) && sh.Bounds.Contains(H.Center(a)));
            void Check(string theme)
            {
                cx.RunUntilParked();
                var c = cx.App.KitTheme().Colors;
                cx.SimulateMouseMove(new Point(2, 2)); cx.RunUntilParked();
                Assert.True(H.Near(Fill(go), c.Primary), theme + ": idle fill");
                cx.SimulateMouseMove(H.Center(go)); cx.RunUntilParked();
                Assert.True(H.Near(Fill(go), KitColor.Mix(c.Primary, c.Background, 0.12f)), theme + ": hover fill");
                Assert.True(H.Near(Fill(other), c.Primary), theme + ": hovering one button leaves the other idle");
                cx.SimulateMouseDown(H.Center(go)); cx.RunUntilParked();
                Assert.True(H.Near(Fill(go), KitColor.Mix(c.Primary, c.Foreground, 0.15f)), theme + ": pressed fill");
                Assert.True(H.Near(Fill(other), c.Primary), theme + ": pressing one button leaves the other idle");
                cx.SimulateMouseUp(H.Center(go)); cx.RunUntilParked();
                cx.SimulateMouseMove(new Point(2, 2)); cx.RunUntilParked();
                cx.Update(_ => cx.Window!.Blur());
                cx.SimulateKeystrokes("tab"); cx.RunUntilParked();
                Assert.True(Ring(go, c.Ring), theme + ": ring on the focused button");
                Assert.False(Ring(other, c.Ring) || Ring(check, c.Ring), theme + ": no ring on the controls without focus");
                cx.SimulateKeystrokes("tab tab"); cx.RunUntilParked();
                Assert.True(Ring(check, c.Ring), theme + ": ring on the focused checkbox");
                Assert.False(Ring(go, c.Ring) || Ring(other, c.Ring), theme + ": the buttons lost the ring");
                cx.Update(_ => cx.Window!.Blur());
            }
            Check("light");
            cx.Update(app => app.SetKitThemeOverride(th => th with { Colors = th.Colors with { Primary = new Rgba(0.9f, 0.1f, 0.2f, 1), Ring = new Rgba(0.1f, 0.7f, 0.3f, 1) } }));
            Check("override");
            cx.Update(app => app.SetKitAppearance(ThemeAppearance.Dark));
            Check("dark with the override");
            cx.Update(app => app.SetKitTheme(KitTheme.Light with { Colors = KitTheme.Light.Colors with { Background = new Rgba(0.95f, 0.95f, 0.8f, 1) } }));
            Check("explicit theme with the override");
            cx.Update(app => app.SetKitThemeOverride(null));
            Check("explicit theme");
            cx.Update(app => app.SetKitTheme(null));
            Check("derived dark again");
        });

        t.Test("an enabled button or checkbox allocates no state styles of its own", () =>
        {
            const int Count = 32;
            long button = long.MaxValue, checkbox = long.MaxValue;
            var cx = H.Open((w, app) =>
            {
                // An id can be claimed once per frame, so every measured render has its own. A disabled control skips the state
                // styles, which makes it the reference: the difference is what hover, pressed and focus ring cost per control.
                // Each frame takes the same ids; a measurement run again within a frame takes new ones (an id is claimed once per
                // frame), and the minimum over frames drops that frame.
                int round = 0;
                long Cost(Action<int> render) => Alloc.Measure(() =>
                {
                    int first = round++ * Count;
                    for (int i = 0; i < Count; i++) render(first + i);
                });
                long buttonsOn = Cost(i => new Button("b").Id(("on", i)).Render(w, app));
                long buttonsOff = Cost(i => new Button("b").Id(("off", i)).Disabled().Render(w, app));
                long checksOn = Cost(i => new Checkbox(("check-on", i), false).Render(w, app));
                long checksOff = Cost(i => new Checkbox(("check-off", i), false).Disabled().Render(w, app));
                button = Math.Min(button, (buttonsOn - buttonsOff) / Count);
                checkbox = Math.Min(checkbox, (checksOn - checksOff) / Count);
                return Div();
            });
            // The first frame creates the focus handles and the per-theme styles; later frames show the steady cost.
            button = checkbox = long.MaxValue;
            NextFrame(cx); NextFrame(cx); NextFrame(cx);
            Assert.True(button < 1024, $"an enabled button allocates {button} B more than a disabled one; three own style refinements would add over 2400 B");
            Assert.True(checkbox < 512, $"an enabled checkbox allocates {checkbox} B more than a disabled one; an own focus ring would add about 1000 B");
        });

        t.Test("roving: the tab stop is the focused item, else the current item, else the first enabled one", () =>
        {
            int stop = -9;
            string current = "b";
            bool disableB = false;
            var cx = H.Open((w, app) =>
            {
                var row = Div().Flex().FlexRow().Gap(4);
                var group = RovingFocusGroup.Begin(w, app, "group");
                foreach (var name in new[] { "a", "b", "c" })
                {
                    var handle = group.Item("item-" + name, current: name == current, disabled: name == "a" || (name == "b" && disableB));
                    row.Child(Div().Id("item-" + name).TrackFocus(handle).W(40).H(20));
                }
                stop = group.TabStopIndex();
                group.Attach(row);
                return row;
            });
            Assert.Equal(1, stop, "the current item");
            cx.SimulateKeystrokes("tab right");
            NextFrame(cx);
            Assert.Equal(2, stop, "the focused item wins over the current one");
            cx.Update(_ => cx.Window!.Blur());
            NextFrame(cx);
            Assert.Equal(1, stop, "without focus: the current item again");
            disableB = true;
            NextFrame(cx);
            Assert.Equal(2, stop, "a disabled current item is skipped: first enabled");
            disableB = false; current = "none";
            NextFrame(cx);
            Assert.Equal(1, stop, "no current item: first enabled");
        });
    });
}
