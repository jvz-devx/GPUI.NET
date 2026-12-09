using Gpx;
using Gpx.Headless;
using Gpx.Testing;
using static Gpx.Ui;

namespace Gpx.Input.Tests;

// Lane C4 (N4, N5 keymap part): Unbind (gpui/src/action.rs:445, keymap.rs), restrict_scroll_to_axis (elements/div.rs:1589, gestures.rs
// OngoingScroll), hoverable_tooltip + tooltip_show_delay (div.rs:738), on_drag_move (div.rs:359), on_mouse_down_out (div.rs:262) @7c643f45.
sealed record OtherDragItem(int N);

sealed class LinkTooltip(Action onClick) : IRender<LinkTooltip>
{
    public IIntoElement Render(Window window, Context<LinkTooltip> cx) =>
        Div().Id("tip-link").W(80).H(40).Bg(Rgba.FromRgb(0x223344)).OnClick((_, _, _) => onClick());
}

static class KeymapAndPointerTests
{
    static List<KeyContext> Ctx(params string[] s) => s.Select(KeyContext.Parse).ToList();
    static List<Keystroke> Ks(string s) => s.Split(' ').Select(Keystroke.Parse).ToList();
    static string N(IAction a) => a.Name;

    public static void Register(TestRegistry t)
    {
        t.Group("unbind", RegisterUnbind);
        t.Group("scroll-axis", RegisterScrollAxis);
        t.Group("tooltip-hoverable", RegisterTooltips);
        t.Group("drag-move", RegisterDragMove);
        t.Group("mouse-down-out", RegisterMouseDownOut);
    }

    static void RegisterUnbind(TestRegistry t)
    {
        t.Test("resolve/Unbind removes only lower bindings of the named action; the target's context does not matter (upstream test_targeted_unbind_ignores_target_context)", () =>
        {
            var km = new Keymap();
            km.Add([
                new KeyBinding("tab", new Alpha(), "Editor"),
                new KeyBinding("tab", new Beta(), "Editor && showing_completions"),
                new KeyBinding("tab", new Unbind(N(new Alpha())), "Editor && edit_prediction"),
            ]);
            var (b, pending) = km.BindingsForInput(Ks("tab"), Ctx("Editor showing_completions edit_prediction"));
            Assert.False(pending);
            Assert.SequenceEqual(new IAction[] { new Beta() }, b.Select(x => x.Action).ToArray(), "Alpha unbound, Beta kept");
            var (b2, _) = km.BindingsForInput(Ks("tab"), Ctx("Editor"));
            Assert.SequenceEqual(new IAction[] { new Alpha() }, b2.Select(x => x.Action).ToArray(), "the Unbind's own context is not active: Alpha applies");
        });
        t.Test("resolve/Unbind added before the binding, naming another action, or for other keystrokes removes nothing; NoAction removes everything", () =>
        {
            var km = new Keymap();
            km.Add([new KeyBinding("ctrl-x", new Unbind(N(new Alpha()))), new KeyBinding("ctrl-x", new Alpha())]);
            Assert.Equal(1, km.BindingsForInput(Ks("ctrl-x"), Ctx("Editor")).Bindings.Count, "a later (higher-precedence) binding is not unbound");
            var km2 = new Keymap();
            km2.Add([new KeyBinding("ctrl-x", new Alpha()), new KeyBinding("ctrl-x", new Unbind(N(new Gamma())))]);
            Assert.Equal(1, km2.BindingsForInput(Ks("ctrl-x"), Ctx("Editor")).Bindings.Count, "Unbind of another action");
            km2.Add(new KeyBinding("ctrl-x", new NoAction()));
            Assert.Equal(0, km2.BindingsForInput(Ks("ctrl-x"), Ctx("Editor")).Bindings.Count, "NoAction");
            var km3 = new Keymap();
            km3.Add([new KeyBinding("ctrl-x", new Alpha()), new KeyBinding("ctrl-y", new Unbind(N(new Alpha())))]);
            Assert.Equal(1, km3.BindingsForInput(Ks("ctrl-x"), Ctx("Editor")).Bindings.Count, "other keystrokes");
        });
        t.Test("for-action/BindingsForAction keeps a binding under a narrower Unbind, drops it under a broader one or a covering NoAction (upstream bindings_for_action tests)", () =>
        {
            var narrow = new Keymap();
            narrow.Add([
                new KeyBinding("tab", new Alpha(), "Editor"),
                new KeyBinding("tab", new Unbind(N(new Alpha())), "Editor && edit_prediction"),
                new KeyBinding("tab", new Beta(), "Editor && showing_completions"),
            ]);
            Assert.Equal(1, narrow.BindingsForAction(new Alpha()).Count(), "narrower Unbind context: Alpha keeps tab");
            Assert.Equal(1, narrow.BindingsForAction(new Beta()).Count());
            var broad = new Keymap();
            broad.Add([new KeyBinding("tab", new Alpha(), "Editor && edit_prediction"), new KeyBinding("tab", new Unbind(N(new Alpha())), "Editor")]);
            Assert.Equal(0, broad.BindingsForAction(new Alpha()).Count(), "broader Unbind context removes it");
            var global = new Keymap();
            global.Add([new KeyBinding("tab", new Alpha(), "Editor"), new KeyBinding("tab", new Unbind(N(new Alpha())))]);
            Assert.Equal(0, global.BindingsForAction(new Alpha()).Count(), "Unbind without a context covers every context");
            var nulled = new Keymap();
            nulled.Add([new KeyBinding("cmd-w", new Alpha(), "Editor"), new KeyBinding("cmd-w", new NoAction(), "Editor"), new KeyBinding("cmd-q", new Alpha())]);
            Assert.SequenceEqual(new[] { "q" }, nulled.BindingsForAction(new Alpha()).Select(b => b.Keystrokes[0].Key).ToArray(), "NoAction in the same context hides cmd-w");
            var scoped = new Keymap();
            scoped.Add([new KeyBinding("cmd-w", new Alpha()), new KeyBinding("cmd-w", new NoAction(), "Editor")]);
            Assert.Equal(1, scoped.BindingsForAction(new Alpha()).Count(), "a context-only NoAction does not hide a global binding from the action's list");
        });
        t.Test("pending/a later NoAction or Unbind for the same chord cancels its pending state; other chords keep it", () =>
        {
            var km = new Keymap();
            km.Add([new KeyBinding("ctrl-k a", new Alpha(), "Editor"), new KeyBinding("ctrl-k a", new Unbind(N(new Alpha())), "Editor")]);
            Assert.False(km.BindingsForInput(Ks("ctrl-k"), Ctx("Editor")).Pending, "only chord unbound: not pending");
            km.Add(new KeyBinding("ctrl-k b", new Beta(), "Editor"));
            Assert.True(km.BindingsForInput(Ks("ctrl-k"), Ctx("Editor")).Pending, "ctrl-k b still pending");
            var km2 = new Keymap();
            km2.Add([new KeyBinding("space w w", new Alpha(), "Workspace"), new KeyBinding("space w w", new NoAction(), "AgentPanel")]);
            Assert.False(km2.BindingsForInput(Ks("space w"), Ctx("Workspace", "AgentPanel")).Pending, "nulled in the deeper context");
            Assert.True(km2.BindingsForInput(Ks("space w"), Ctx("Workspace")).Pending, "NoAction context not active");
        });
        t.Test("json/keymap file: [\"gpx::Unbind\", name] builds Unbind without registering it; missing or extra arguments are errors", () =>
        {
            var reg = new ActionRegistry();
            reg.Register("editor::Undo", () => new Undo());
            var errors = new List<string>();
            var list = KeymapFile.Parse("""
                [ { "context": "Editor", "bindings": { "cmd-z": "editor::Undo", "tab": ["gpx::Unbind", "editor::Indent"], "a": ["gpx::Unbind"], "b": ["gpx::Unbind", "x", "y"] } } ]
                """, reg, errors);
            Assert.Equal(2, list.Count);
            Assert.Equal<IAction>(new Unbind("editor::Indent"), list[1].Action);
            Assert.Equal("gpx::Unbind", list[1].Action.Name);
            Assert.Equal("Editor", list[1].Context);
            Assert.Equal(2, errors.Count, string.Join(" | ", errors));
            Assert.True(errors.All(e => e.Contains("gpx::Unbind takes one argument")), string.Join(" | ", errors));
        });
        t.Test("dispatch/a window dispatches the remaining binding after an Unbind (end to end)", () =>
        {
            var log = new List<string>();
            var (cx, h) = Harness.Open((w, c) => Div().Id("ed").KeyContext("Editor").TabIndex(0).Size(Length.Full)
                .OnAction<Alpha>((_, _, _) => log.Add("alpha")).OnAction<Beta>((_, _, _) => log.Add("beta")));
            cx.App.Keymap.Add([new KeyBinding("ctrl-j", new Beta(), "Editor"), new KeyBinding("ctrl-j", new Alpha(), "Editor"), new KeyBinding("ctrl-j", new Unbind(N(new Alpha())), "Editor")]);
            cx.SimulateClick(new Point(5, 5));
            cx.SimulateKeystrokes("ctrl-j");
            Assert.SequenceEqual(new[] { "beta" }, log, "Alpha unbound; Beta (lower precedence) dispatches");
        });
    }

    static (TestAppContext cx, ScrollHandle h) ScrollBox(bool restrict)
    {
        var handle = new ScrollHandle();
        var (cx, _) = Harness.Open((w, c) => Div().Id("box").W(100).H(100).OverflowScroll().TrackScroll(handle).When(restrict, d => d.RestrictScrollToAxis())
            .Child(Div().W(300).H(300).FlexNone()));
        return (cx, handle);
    }

    static void Gesture(TestAppContext cx, float dx, float dy, TouchPhase phase)
    {
        cx.PlatformWindow().SimulateInput(new ScrollWheelEvent(new Point(50, 50), new ScrollDelta(new Point(dx, dy), true), default, phase));
        cx.RunUntilParked();
    }

    static void RegisterScrollAxis(TestRegistry t)
    {
        t.Test("wheel/a vertical wheel scrolls a horizontal-only row unless the row restricts scrolling to the axis; then the outer list scrolls", () =>
        {
            bool restrict = false;
            var row = new ScrollHandle(); var outer = new ScrollHandle();
            var (cx, h) = Harness.Open((w, c) => Div().Id("list").W(100).H(100).OverflowYScroll().TrackScroll(outer).Flex().FlexCol()
                .Child(Div().Id("row").W(100).H(50).FlexNone().OverflowXScroll().TrackScroll(row).When(restrict, d => d.RestrictScrollToAxis()).Flex().FlexRow()
                    .Child(Div().W(300).H(50).FlexNone()))
                .Child(Div().W(100).H(300).FlexNone()));
            void Wheel() { cx.PlatformWindow().SimulateInput(new ScrollWheelEvent(new Point(50, 20), new ScrollDelta(new Point(0, -1), false), default)); cx.RunUntilParked(); }
            Wheel();
            Assert.True(row.Offset.X < 0, $"default (GPUI): the wheel's Y moves the horizontal row, x={row.Offset.X}");
            Assert.Near(0, outer.Offset.Y);
            row.Offset = Point.Zero; restrict = true; cx.Window!.Refresh(); cx.RunUntilParked();
            Wheel();
            Assert.Near(0, row.Offset.X, 0.01f, "restricted: the row ignores the vertical wheel");
            Assert.True(outer.Offset.Y < 0, $"the outer vertical list gets it, y={outer.Offset.Y}");
        });
        t.Test("gesture/a trackpad gesture keeps its starting axis, unlocks on a clear turn; Ended or a 28 ms pause starts a new gesture; unrestricted, each delta goes to its larger axis", () =>
        {
            var (cx, h) = ScrollBox(true);
            Gesture(cx, 0, -10, TouchPhase.Started);
            Assert.Equal(new Point(0, -10), h.Offset, "vertical start");
            Gesture(cx, -6, -5, TouchPhase.Moved);
            Assert.Equal(new Point(0, -15), h.Offset, "locked vertical: the larger X is dropped");
            Gesture(cx, -20, -2, TouchPhase.Moved);
            Assert.Equal(new Point(-20, -15), h.Offset, "20 >= 1.9 x 2 and >= 6 px: unlocked, X dominates");
            Gesture(cx, -3, -4, TouchPhase.Moved);
            Assert.Equal(new Point(-20, -19), h.Offset, "unlocked; the smaller axis is still dropped (no concurrent scroll, as GPUI)");
            Gesture(cx, 0, 0, TouchPhase.Ended);
            Gesture(cx, -6, -5, TouchPhase.Moved);
            Assert.Equal(new Point(-26, -19), h.Offset, "after Ended the next delta starts a gesture: horizontal");
            Gesture(cx, -3, -5, TouchPhase.Moved);
            Assert.Equal(new Point(-29, -19), h.Offset, "locked horizontal: the larger Y (below 6 px) is dropped");
            cx.AdvanceClock(TimeSpan.FromMilliseconds(50));
            Gesture(cx, -3, -5, TouchPhase.Moved);
            Assert.Equal(new Point(-29, -24), h.Offset, "after a 50 ms pause a new gesture starts: vertical");

            // Control: the same first two deltas without RestrictScrollToAxis.
            var (plainCx, plain) = ScrollBox(false);
            Gesture(plainCx, 0, -10, TouchPhase.Started);
            Gesture(plainCx, -6, -5, TouchPhase.Moved);
            Assert.Equal(new Point(-6, -10), plain.Offset, "unrestricted: each delta goes to its larger axis");
        });
    }

    static AnyView Tip(App app, Action onClick) => app.New<LinkTooltip>(_ => new LinkTooltip(onClick)).ToAnyView();

    static void RegisterTooltips(TestRegistry t)
    {
        t.Test("hoverable/stays while the mouse moves into the tooltip, survives a click inside it, hides 500 ms after the mouse left both", () =>
        {
            int clicks = 0;
            var (cx, h) = Harness.Open((w, c) => Div().Flex().FlexCol()
                .Child(Div().Id("info").W(60).H(30).HoverableTooltip((w2, app) => Tip(app, () => clicks++))));
            var w = cx.Window!;
            cx.SimulateMouseMove(new Point(10, 10));
            cx.AdvanceClock(TimeSpan.FromMilliseconds(550));
            Assert.NotNull(w.ActiveTooltip, "shown after the delay");
            // Painted below-right of the anchor (10,10): x 14..94, y 30..70.
            cx.SimulateMouseMove(new Point(50, 50));
            cx.AdvanceClock(TimeSpan.FromSeconds(1));
            Assert.NotNull(w.ActiveTooltip, "the mouse over the tooltip keeps it");
            cx.SimulateClick(new Point(50, 50));
            Assert.Equal(1, clicks, "the tooltip's own button got the click");
            Assert.NotNull(w.ActiveTooltip, "a press inside a hoverable tooltip keeps it");
            cx.SimulateMouseMove(new Point(300, 200));
            Assert.NotNull(w.ActiveTooltip, "not hidden at once");
            cx.AdvanceClock(TimeSpan.FromMilliseconds(400));
            Assert.NotNull(w.ActiveTooltip, "still within the hide delay");
            cx.SimulateMouseMove(new Point(20, 50));
            cx.AdvanceClock(TimeSpan.FromMilliseconds(400));
            Assert.NotNull(w.ActiveTooltip, "re-entering the tooltip cancels the pending hide");
            cx.SimulateMouseMove(new Point(300, 200));
            cx.AdvanceClock(TimeSpan.FromMilliseconds(510));
            Assert.Null(w.ActiveTooltip, "hidden 500 ms after leaving both");
        });
        t.Test("plain/a plain tooltip hides as soon as the mouse leaves the element, even into the tooltip; TooltipShowDelay sets the element's delay", () =>
        {
            var (cx, h) = Harness.Open((w, c) => Div().Flex().FlexCol()
                .Child(Div().Id("info").W(60).H(30).TooltipShowDelay(TimeSpan.FromMilliseconds(100)).Tooltip((w2, app) => Tip(app, () => { }))));
            var w = cx.Window!;
            cx.SimulateMouseMove(new Point(10, 10));
            cx.AdvanceClock(TimeSpan.FromMilliseconds(90));
            Assert.Null(w.ActiveTooltip, "not before 100 ms");
            cx.AdvanceClock(TimeSpan.FromMilliseconds(20));
            Assert.NotNull(w.ActiveTooltip, "shown after the element's own delay");
            cx.SimulateMouseMove(new Point(50, 50));
            Assert.Null(w.ActiveTooltip, "not hoverable: leaving the element hides it at once");
        });
    }

    static void RegisterDragMove(TestRegistry t)
    {
        t.Test("fires on every move during a drag of exactly that type, inside or outside the element, with its bounds and the value; not for other types or after the drop", () =>
        {
            var moves = new List<(Point P, Bounds B, string V)>(); int other = 0;
            var (cx, h) = Harness.Open((w, c) => Div().Flex().FlexRow().Gap(20)
                .Child(Div().Id("src").W(50).H(50).OnDrag(new DragItem("a"), (v, off, w2, app) => app.New<DragPreview>(_ => new DragPreview(v.Name))))
                .Child(Div().Id("resizer").W(50).H(50).OnDragMove<DragItem>((e, _, _) => moves.Add((e.Event.Position, e.Bounds, e.Drag.Name))))
                .Child(Div().W(50).H(50).OnDragMove<OtherDragItem>((_, _, _) => other++)));
            var w = cx.Window!;
            cx.SimulateMouseMove(new Point(10, 10));
            Assert.Equal(0, moves.Count, "no drag, no events");
            cx.SimulateMouseDown(new Point(10, 10));
            cx.SimulateMouseMove(new Point(16, 10), MouseButton.Left);
            Assert.True(w.HasActiveDrag, "drag started");
            Assert.Equal(0, moves.Count, "the move that starts the drag is not a drag move (capture runs before the drag exists, as upstream)");
            cx.SimulateMouseMove(new Point(300, 120), MouseButton.Left);
            cx.SimulateMouseMove(new Point(90, 20), MouseButton.Left);
            Assert.Equal(2, moves.Count, "outside and inside the element");
            Assert.Equal(new Point(300, 120), moves[0].P);
            Assert.Equal(new Bounds(70, 0, 50, 50), moves[0].B, "the listening element's bounds");
            Assert.Equal("a", moves[0].V);
            Assert.Equal(0, other, "a drag of another type does not reach OnDragMove<OtherDragItem>");
            cx.SimulateMouseUp(new Point(90, 20));
            Assert.False(w.HasActiveDrag);
            cx.SimulateMouseMove(new Point(95, 20));
            Assert.Equal(2, moves.Count, "no events after the drag ended");
        });
    }

    static void RegisterMouseDownOut(TestRegistry t)
    {
        t.Test("fires for presses outside the element with any button, not inside, and not while an in-window prompt shows (upstream has_active_prompt)", () =>
        {
            var outs = new List<MouseButton>();
            var (cx, h) = Harness.Open((w, c) => Div().Size(Length.Full)
                .Child(Div().Id("popover").W(100).H(50).OnMouseDownOut((e, _, _) => outs.Add(e.Button))));
            var w = cx.Window!;
            cx.SimulateClick(new Point(20, 20));
            Assert.Equal(0, outs.Count, "inside");
            cx.SimulateClick(new Point(200, 200));
            cx.SimulateMouseDown(new Point(220, 220), MouseButton.Right);
            cx.SimulateMouseUp(new Point(220, 220), MouseButton.Right);
            Assert.SequenceEqual(new[] { MouseButton.Left, MouseButton.Right }, outs);
            cx.Update(app => { _ = w.Prompt(PromptLevel.Info, "Continue?", null, "OK"); });
            cx.RunUntilParked();
            Assert.True(w.HasActivePrompt, "prompt shown");
            cx.SimulateClick(new Point(200, 200));
            Assert.Equal(2, outs.Count, "a press while the prompt shows does not reach OnMouseDownOut");
        });
    }
}
