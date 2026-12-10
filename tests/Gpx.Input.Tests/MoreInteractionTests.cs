using Gpx;
using Gpx.Components;
using Gpx.Headless;
using Gpx.Testing;
using static Gpx.Ui;

namespace Gpx.Input.Tests;

sealed record DragItem(string Name);

sealed class DragPreview(string label) : IRender<DragPreview>
{
    public IIntoElement Render(Window window, Context<DragPreview> cx) => Div().W(40).H(20).Bg(Rgba.FromRgb(0xabcdef)).Child(label);
}

static class MoreInteractionTests
{
    public static void Register(TestRegistry t)
    {
        t.Group("tooltip", t =>
        {
            t.Test("shows after the hover delay, hides when the mouse leaves", () =>
            {
                var (cx, h) = Harness.Open((w, c) => Div().Flex().FlexRow()
                    .Child(Div().Id("save").W(60).H(30).Tooltip("Save file"))
                    .Child(Div().W(60).H(30)));
                var w = cx.Window!;
                cx.SimulateMouseMove(new Point(10, 10));
                Assert.Null(w.ActiveTooltip, "not before the delay");
                cx.AdvanceClock(TimeSpan.FromMilliseconds(400));
                Assert.Null(w.ActiveTooltip);
                cx.AdvanceClock(TimeSpan.FromMilliseconds(150));
                var tip = Assert.NotNull(w.ActiveTooltip, "shown after 500 ms");
                Assert.Equal("Save file", ((TextTooltip)cx.Update(app => tip.View.Entity is Entity<TextTooltip> e ? e.Read(app) : null)!).Text);
                Assert.True(cx.Scene()!.MonochromeSprites.Count > 0, "tooltip text painted");
                cx.SimulateMouseMove(new Point(70, 10));
                Assert.Null(w.ActiveTooltip, "hidden after leaving");
                cx.SimulateMouseMove(new Point(10, 10));
                cx.SimulateMouseDown(new Point(10, 10));
                cx.AdvanceClock(TimeSpan.FromSeconds(1));
                Assert.Null(w.ActiveTooltip, "a press cancels the pending tooltip");
            });
        });

        t.Group("dragdrop", t =>
        {
            t.Test("drag past the threshold starts a drag with a preview; drop delivers the typed value; drag-over style", () =>
            {
                var dropped = new List<string>();
                var over = Rgba.FromRgb(0x00aa00);
                var (cx, h) = Harness.Open((w, c) => Div().Flex().FlexRow().Gap(20)
                    .Child(Div().Id("src").W(50).H(50).Bg(Rgba.White)
                        .OnDrag(new DragItem("file.txt"), (v, off, w2, app) => app.New<DragPreview>(_ => new DragPreview(v.Name))))
                    .Child(Div().Id("dst").W(50).H(50).Bg(Rgba.White)
                        .DragOver<DragItem>(s => s.Bg(over))
                        .OnDrop<DragItem>((v, _, _) => dropped.Add(v.Name))));
                var w = cx.Window!;
                cx.SimulateMouseMove(new Point(10, 10));
                cx.SimulateMouseDown(new Point(10, 10));
                cx.SimulateMouseMove(new Point(11, 10), MouseButton.Left);
                Assert.False(w.HasActiveDrag, "1 px is below the drag threshold");
                cx.SimulateMouseMove(new Point(30, 10), MouseButton.Left);
                Assert.True(w.HasActiveDrag);
                Assert.True(InteractionTests.HasQuad(cx, Rgba.FromRgb(0xabcdef)), "preview painted");
                cx.SimulateMouseMove(new Point(80, 10), MouseButton.Left);
                Assert.True(InteractionTests.HasQuad(cx, over), "drag-over style on the target");
                cx.SimulateMouseUp(new Point(80, 10));
                Assert.SequenceEqual(new[] { "file.txt" }, dropped);
                Assert.False(w.HasActiveDrag);
                Assert.False(InteractionTests.HasQuad(cx, over));
            });
            t.Test("drop outside any target cancels the drag; click does not fire after a drag", () =>
            {
                int clicks = 0;
                var (cx, h) = Harness.Open((w, c) => Div().Size(Length.Full)
                    .Child(Div().Id("src").W(50).H(50).OnClick((_, _, _) => clicks++)
                        .OnDrag(new DragItem("x"), (v, off, w2, app) => app.New<DragPreview>(_ => new DragPreview(v.Name)))));
                cx.SimulateDrag(new Point(10, 10), new Point(200, 200));
                Assert.False(cx.Window!.HasActiveDrag);
                Assert.Equal(0, clicks);
            });
        });

        t.Group("scroll2", t =>
        {
            t.Test("line deltas use the line height; precise deltas are pixels; horizontal container takes vertical wheel", () =>
            {
                var v = new ScrollHandle(); var hz = new ScrollHandle();
                var (cx, h) = Harness.Open((w, c) => Div().Flex().FlexCol()
                    .Child(Div().Id("v").W(100).H(100).OverflowYScroll().TrackScroll(v).Flex().FlexCol()
                        .Children(Enumerable.Range(0, 20).Select(i => (IIntoElement)Div().H(30).W(100).FlexNone())))
                    .Child(Div().Id("h").W(100).H(30).OverflowXScroll().TrackScroll(hz).Flex().FlexRow()
                        .Children(Enumerable.Range(0, 10).Select(i => (IIntoElement)Div().W(50).H(30).FlexNone()))));
                float lh = cx.Window!.TextStyle().LineHeightPx(cx.Window!.RemSize);
                cx.PlatformWindow().SimulateInput(new ScrollWheelEvent(new Point(50, 50), new ScrollDelta(new Point(0, -2), false), default));
                cx.RunUntilParked();
                Assert.Near(-2 * lh, v.Offset.Y, 0.05f, "2 lines");
                cx.SimulateScroll(new Point(50, 115), new Point(0, -40));
                Assert.Near(-40, hz.Offset.X, 0.01f, "vertical wheel scrolls a horizontal-only container");
            });
            t.Test("scrollbar thumb is painted for a scrollable container and hidden with ScrollbarHidden", () =>
            {
                bool hide = false;
                var (cx, h) = Harness.Open((w, c) => Div().Id("v").W(100).H(100).OverflowYScroll().When(hide, d => d.ScrollbarHidden()).Flex().FlexCol()
                    .Children(Enumerable.Range(0, 20).Select(i => (IIntoElement)Div().H(30).W(100).FlexNone())));
                Assert.True(HasThumb(cx), "thumb painted");
                hide = true; cx.Window!.Refresh(); cx.RunUntilParked();
                Assert.False(HasThumb(cx));
            });
        });

        t.Group("inspector", t =>
        {
            t.Test("InputSnapshot reports per-node hover/active/focus/focus-visible, key context and listeners", () =>
            {
                FocusHandle fh = null!;
                var (cx, h) = Harness.Open((w, c) =>
                {
                    fh ??= c.FocusHandle().TabStop(true);
                    return Div().KeyContext("Workspace").Flex().FlexCol()
                        .Child(Div().Id("btn").W(50).H(20).CursorPointer().OnClick((_, _, _) => { }))
                        .Child(Div().Id("field").KeyContext("Editor").TrackFocus(fh).W(50).H(20).OnAction<Save>((_, _, _) => { }));
                });
                var w = cx.Window!;
                w.CollectInputNodes = true;
                cx.SimulateMouseMove(new Point(10, 10));
                cx.SimulateKeystrokes("tab");
                var snap = w.InputSnapshot();
                Assert.Equal(fh.Id, snap.Focused);
                Assert.True(snap.KeyboardModality);
                Assert.True(snap.DispatchPath.Contains("Workspace > Editor"), snap.DispatchPath);
                var btn = snap.Nodes.Single(n => n.Id?.Last.Name == "btn");
                var field = snap.Nodes.Single(n => n.Id?.Last.Name == "field");
                Assert.True(btn.Listeners.Contains("Click")); Assert.Equal(CursorStyle.PointingHand, btn.Cursor);
                Assert.False(btn.Hovered, "hover is suppressed during keyboard modality (GPUI)");
                Assert.True(field.Focused && field.FocusVisible && field.TabStop);
                Assert.Equal("Editor", field.KeyContext);
                Assert.SequenceEqual(new[] { "Save" }, field.Actions);
                cx.SimulateMouseMove(new Point(12, 10));
                cx.SimulateMouseDown(new Point(12, 10));
                var btn2 = w.InputSnapshot().Nodes.Single(n => n.Id?.Last.Name == "btn");
                Assert.True(btn2.Hovered && btn2.Active, "hovered and pressed");
            });
        });

        t.Group("platform-keys", t =>
        {
            t.Test("windows+linux/ctrl bindings select all, copy, paste, undo and move by words", () =>
            {
                TextInput.DefaultBlinkInterval = null;
                var cx = TestAppContext.New(new Size(400, 300));
                cx.Update(app => TextInputActions.UseBindings(app, TextInputActions.WindowsLinuxBindings));
                Entity<TextInput> input = null!;
                cx.OpenWindow(() => new TestView((w, ctx) => { input ??= TextInput.New(ctx, "alpha beta", ""); return Div().W(200).H(30).Child(input); }));
                cx.SimulateWindowActivation(true);
                cx.Update(app => input.Read(app).FocusHandle.Focus(cx.Window!));
                cx.RunUntilParked();
                cx.SimulateKeystrokes("ctrl-shift-left ctrl-c");
                Assert.Equal("beta", cx.ClipboardText);
                cx.SimulateKeystrokes("ctrl-a ctrl-x");
                Assert.Equal("", cx.Read(input).Text);
                cx.SimulateKeystrokes("ctrl-v shift-insert");
                Assert.Equal("alpha betaalpha beta", cx.Read(input).Text);
                cx.SimulateKeystrokes("ctrl-z");
                Assert.Equal("alpha beta", cx.Read(input).Text);
                cx.SimulateKeystrokes("ctrl-y home ctrl-delete");
                Assert.Equal(" betaalpha beta", cx.Read(input).Text);
                cx.SimulateKeystrokes("end ctrl-backspace");
                Assert.Equal(" betaalpha ", cx.Read(input).Text);
                Assert.True(TextInputActions.MacBindings.Any(b => b.Keystrokes[0].ToString() == "cmd-a"), "mac set keeps cmd");
            });
        });

        t.Group("inspector2", t =>
        {
            t.Test("FocusPath lists ids and key contexts root to focus; InputInterceptor consumes events (pick mode)", () =>
            {
                FocusHandle f = null!;
                int clicks = 0;
                var (cx, h) = Harness.Open((w, c) =>
                {
                    f ??= c.FocusHandle().TabStop(true);
                    return Div().Id("ws").KeyContext("Workspace").Size(Length.Full)
                        .Child(Div().Id("pane").KeyContext("Pane").Child(Div().Id("ed").KeyContext("Editor").W(50).H(50).TrackFocus(f)
                            .OnClick((_, _, _) => clicks++)));
                });
                var w = cx.Window!;
                cx.Update(app => f.Focus(w));
                cx.RunUntilParked();
                var path = w.FocusPath;
                Assert.SequenceEqual(new[] { "view-1/ws", "view-1/ws/pane", "view-1/ws/pane/ed" }, path.Select(p => p.Id?.ToString()), "ids root to focus");
                Assert.SequenceEqual(new[] { "Workspace", "Pane", "Editor" }, path.Select(p => p.KeyContext), "key contexts");
                var seen = new List<string>();
                w.InputInterceptor = (e, _, _) => { seen.Add(e.GetType().Name); return e is MouseDownEvent or MouseUpEvent; };
                cx.SimulateClick(new Point(10, 10));
                Assert.Equal(0, clicks, "consumed by the interceptor");
                Assert.True(seen.Contains("MouseDownEvent"));
                w.InputInterceptor = null;
                cx.SimulateClick(new Point(10, 10));
                Assert.Equal(1, clicks);
            });
        });

        t.Group("parity", t =>
        {
            t.Test("S-C hover/text color from a hover refinement reaches child text in the frame after the move", () =>
            {
                var black = Rgba.FromRgb(0x000000); var red = Rgba.FromRgb(0xff0000);
                var (cx, h) = Harness.Open((w, c) => Div().Id("b").W(100).H(30).TextColor(black).Hover(s => s.TextColor(red)).Child("ab"));
                bool HasGlyph(Rgba color) { foreach (var s in cx.Scene()!.MonochromeSprites.AsSpan()) if (s.Color == color) return true; return false; }
                cx.SimulateMouseMove(new Point(300, 200)); // the headless pointer starts at (0,0), inside the element
                Assert.True(HasGlyph(black) && !HasGlyph(red), "not hovered: black");
                cx.SimulateMouseMove(new Point(10, 10));
                Assert.True(HasGlyph(red), "hovered: red text");
                cx.SimulateMouseMove(new Point(300, 200));
                Assert.True(HasGlyph(black) && !HasGlyph(red), "left: black again");
            });
            t.Test("S-C group-hover/group hover text color reaches child text", () =>
            {
                var black = Rgba.FromRgb(0x000000); var red = Rgba.FromRgb(0xff0000);
                var (cx, h) = Harness.Open((w, c) => Div().Id("row").Group("row").W(200).H(30).Flex().FlexRow()
                    .Child(Div().W(100).H(30))
                    .Child(Div().Id("label").W(100).H(30).TextColor(black).GroupHover("row", s => s.TextColor(red)).Child("ab")));
                bool HasGlyph(Rgba color) { foreach (var s in cx.Scene()!.MonochromeSprites.AsSpan()) if (s.Color == color) return true; return false; }
                cx.SimulateMouseMove(new Point(300, 200));
                Assert.True(HasGlyph(black) && !HasGlyph(red), "group not hovered: black");
                cx.SimulateMouseMove(new Point(10, 10));
                Assert.True(HasGlyph(red), "group hovered (pointer over the other child): red text");
                cx.SimulateMouseMove(new Point(300, 200));
                Assert.True(!HasGlyph(red), "group left: black again");
            });
            t.Test("B-C deferred/popover key context chains to its opener; its actions bubble to the opener", () =>
            {
                var log = new List<string>();
                FocusHandle? menuFocus = null;
                var (cx, h) = Harness.Open((w, c) => Div().Id("panel").KeyContext("Panel").Size(Length.Full)
                    .OnAction<Alpha>((_, _, _) => log.Add("panel"))
                    .Child(new Deferred(Div().Id("menu").KeyContext("Menu").W(50).H(50).TrackFocus(menuFocus ??= c.FocusHandle()))));
                cx.Update(app => menuFocus!.Focus(cx.Window!));
                cx.RunUntilParked();
                Assert.Equal("Panel > Menu", cx.Window!.KeyContextPath());
                cx.DispatchAction(new Alpha());
                Assert.SequenceEqual(new[] { "panel" }, log);
            });
        });

        t.Group("scroll3", t =>
        {
            t.Test("items/ScrollToItem scrolls the minimum distance; TopItem/BottomItem; ScrollToBottomAfterLayout", () =>
            {
                var sh = new ScrollHandle();
                var (cx, h) = Harness.Open((w, c) => Div().Id("list").W(100).H(100).OverflowYScroll().TrackScroll(sh).Flex().FlexCol()
                    .Children(Enumerable.Range(0, 20).Select(i => (IIntoElement)Div().H(30).W(100).FlexNone())));
                Assert.Equal(20, sh.ChildrenCount);
                Assert.Equal(0, sh.TopItem); Assert.Equal(3, sh.BottomItem);
                sh.ScrollToItem(10);
                cx.RunUntilParked();
                Assert.Equal(-230f, sh.Offset.Y, "item 10 (300..330) aligned to the bottom edge");
                cx.RunUntilParked();
                Assert.Equal(7, sh.TopItem); Assert.Equal(10, sh.BottomItem);
                sh.ScrollToItem(10);
                cx.RunUntilParked();
                Assert.Equal(-230f, sh.Offset.Y, "already visible: no-op");
                sh.ScrollToItem(2);
                cx.RunUntilParked();
                Assert.Equal(-60f, sh.Offset.Y, "scrolling up aligns the item to the top edge");
                sh.ScrollToBottomAfterLayout();
                cx.RunUntilParked();
                Assert.Equal(-500f, sh.Offset.Y, "20*30 - 100");
            });
            t.Test("phases/started, moved and ended (momentum) scroll events all apply their deltas", () =>
            {
                var sh = new ScrollHandle();
                var (cx, h) = Harness.Open((w, c) => Div().Id("list").W(100).H(100).OverflowYScroll().TrackScroll(sh).Flex().FlexCol()
                    .Children(Enumerable.Range(0, 20).Select(i => (IIntoElement)Div().H(30).W(100).FlexNone())));
                var pw = cx.PlatformWindow();
                foreach (var phase in new[] { TouchPhase.Started, TouchPhase.Moved, TouchPhase.Moved, TouchPhase.Ended })
                { pw.SimulateInput(new ScrollWheelEvent(new Point(50, 50), new ScrollDelta(new Point(0, -10), true), default, phase)); cx.RunUntilParked(); }
                Assert.Equal(-40f, sh.Offset.Y);
                pw.SimulateInput(new ScrollWheelEvent(new Point(50, 50), new ScrollDelta(new Point(0, 0), true), default, TouchPhase.Ended)); cx.RunUntilParked();
                Assert.Equal(-40f, sh.Offset.Y, "an empty Ended event changes nothing");
            });
        });

        t.Group("dragdrop2", t =>
        {
            t.Test("group-drag-over/style applies while a matching value is dragged over the group; wrong type does nothing", () =>
            {
                var hit = Rgba.FromRgb(0x00aa00);
                var (cx, h) = Harness.Open((w, c) => Div().Flex().FlexRow().Gap(20)
                    .Child(Div().Id("src").W(50).H(50).OnDrag(new DragItem("a"), (v, off, w2, app) => app.New<DragPreview>(_ => new DragPreview(v.Name))))
                    .Child(Div().Id("folder").Group("folder").W(100).H(50).Flex().FlexRow()
                        .Child(Div().W(50).H(50))
                        .Child(Div().Id("icon").W(50).H(50).Bg(Rgba.White).GroupDragOver<DragItem>("folder", s => s.Bg(hit)))
                        .Child(Div().Id("other").W(1).H(1).GroupDragOver<string>("folder", s => s.Bg(Rgba.FromRgb(0xff0000))))));
                cx.SimulateMouseMove(new Point(10, 10));
                cx.SimulateMouseDown(new Point(10, 10));
                cx.SimulateMouseMove(new Point(30, 10), MouseButton.Left);
                Assert.False(InteractionTests.HasQuad(cx, hit), "not over the group yet");
                cx.SimulateMouseMove(new Point(80, 10), MouseButton.Left); // over the group, not over the icon
                Assert.True(InteractionTests.HasQuad(cx, hit), "group drag-over style");
                Assert.False(InteractionTests.HasQuad(cx, Rgba.FromRgb(0xff0000)), "other value type: no style");
                cx.SimulateMouseUp(new Point(80, 10));
                Assert.False(InteractionTests.HasQuad(cx, hit));
            });
        });

        t.Group("focus2", t =>
        {
            t.Test("tab groups/TabGroup keeps its children together in tab order", () =>
            {
                FocusHandle a = null!, g1 = null!, g2 = null!, b = null!;
                var (cx, h) = Harness.Open((w, c) =>
                {
                    a ??= c.FocusHandle().TabStop(true).TabIndex(0); b ??= c.FocusHandle().TabStop(true).TabIndex(1);
                    g1 ??= c.FocusHandle().TabStop(true).TabIndex(1); g2 ??= c.FocusHandle().TabStop(true).TabIndex(0);
                    return Div().Flex().FlexCol()
                        .Child(Div().W(10).H(10).TrackFocus(a))
                        .Child(Div().Id("group").TabGroup().Flex().FlexCol()
                            .Child(Div().W(10).H(10).TrackFocus(g1))
                            .Child(Div().W(10).H(10).TrackFocus(g2)))
                        .Child(Div().W(10).H(10).TrackFocus(b));
                });
                var order = cx.Window!.TabOrder;
                Assert.SequenceEqual(new[] { a.Id, g2.Id, g1.Id, b.Id }, order.Select(f => f.Id), "group sorted at its own index; inside by index");
            });
            t.Test("menus/key equivalent text for an action comes from the keymap (last binding wins)", () =>
            {
                var (cx, h) = Harness.Open((w, c) => Div().KeyContext("Editor").W(10).H(10));
                cx.Update(app => app.BindKeys(new KeyBinding("ctrl-s", new Save()), new KeyBinding("cmd-s", new Save())));
                Assert.Equal("cmd-s", cx.Update(app => cx.Window!.KeystrokeTextFor(new Save(), app)));
                Assert.Equal("cmd-s", cx.Update(app => app.KeyEquivalentFor(new Save())?.ToString()));
            });
        });
    }

    static bool HasThumb(TestAppContext cx)
    {
        foreach (var q in cx.Scene()!.Quads.AsSpan())
            if (q.Bounds.Width > 2 && q.Bounds.Width <= 6.5f * cx.Window!.ScaleFactor && q.Background.Color0.A > 0.2f && q.Background.Color0.A < 0.5f) return true;
        return false;
    }
}
