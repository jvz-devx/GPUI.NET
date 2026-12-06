using Gpx;
using Gpx.Components;
using Gpx.Headless;
using Gpx.Testing;
using static Gpx.Ui;

namespace Gpx.Input.Tests;

static class FocusKeyboardTests
{
    public static void Register(TestRegistry t)
    {
        t.Group("focus", t =>
        {
            t.Test("tab/traversal follows tab index then document order, wraps, shift-tab reverses", () =>
            {
                FocusHandle a = null!, b = null!, c = null!;
                var (cx, h) = Harness.Open((w, ctx) =>
                {
                    // Like GPUI, TabIndex alone does not make a tab stop.
                    a ??= ctx.FocusHandle().TabIndex(2).TabStop(true); b ??= ctx.FocusHandle().TabIndex(1).TabStop(true); c ??= ctx.FocusHandle().TabIndex(1).TabStop(true);
                    return Div().Flex().FlexCol()
                        .Child(Div().W(10).H(10).TrackFocus(a))
                        .Child(Div().W(10).H(10).TrackFocus(b))
                        .Child(Div().W(10).H(10).TrackFocus(c));
                });
                var w = cx.Window!;
                cx.SimulateKeystrokes("tab");
                Assert.True(b.IsFocused(w), "first: tab index 1, first in document order");
                cx.SimulateKeystrokes("tab"); Assert.True(c.IsFocused(w));
                cx.SimulateKeystrokes("tab"); Assert.True(a.IsFocused(w));
                cx.SimulateKeystrokes("tab"); Assert.True(b.IsFocused(w), "wraps");
                cx.SimulateKeystrokes("shift-tab"); Assert.True(a.IsFocused(w), "shift-tab goes back and wraps");
            });
            t.Test("focus-visible/only after keyboard input; click focuses without the ring", () =>
            {
                var ring = Rgba.FromRgb(0x123456);
                var (cx, h) = Harness.Open((w, ctx) => Div().Id("f").W(50).H(50).TabIndex(0).FocusVisible(s => s.Bg(ring)));
                cx.SimulateClick(new Point(10, 10));
                Assert.NotNull(cx.Window!.FocusedHandle, "click focused the element");
                Assert.False(InteractionTests.HasQuad(cx, ring), "no ring after mouse focus");
                cx.SimulateKeystrokes("shift");  // any key marks keyboard modality
                Assert.True(InteractionTests.HasQuad(cx, ring), "ring after keyboard input");
            });
            t.Test("events/focus in and out fire after the frame; window deactivation blurs and restores", () =>
            {
                var log = new List<string>();
                FocusHandle a = null!, b = null!;
                var (cx, h) = Harness.Open((w, ctx) =>
                {
                    a ??= ctx.FocusHandle(); b ??= ctx.FocusHandle();
                    return Div().Child(Div().W(10).H(10).TrackFocus(a)).Child(Div().W(10).H(10).TrackFocus(b));
                });
                var w = cx.Window!;
                cx.Update(app => { w.OnFocusIn(a, app, (_, _) => log.Add("a-in")); w.OnFocusOut(a, app, (_, _, _) => log.Add("a-out")); });
                cx.Update(app => a.Focus(w)); cx.RunUntilParked();
                cx.Update(app => b.Focus(w)); cx.RunUntilParked();
                cx.Update(app => a.Focus(w)); cx.RunUntilParked();
                cx.SimulateWindowActivation(false); // blur event (GPUI keeps window.focus; listeners see focus out)
                Assert.True(a.IsFocused(w), "the window keeps its focused handle while inactive");
                cx.SimulateWindowActivation(true);  // focus in again
                Assert.SequenceEqual(new[] { "a-in", "a-out", "a-in", "a-out", "a-in" }, log);
            });
        });

        t.Group("actions", t =>
        {
            t.Test("binding/dispatches to focused element, bubbles to ancestors, context predicate", () =>
            {
                var log = new List<string>();
                FocusHandle fh = null!;
                var (cx, h) = Harness.Open((w, ctx) =>
                {
                    fh ??= ctx.FocusHandle();
                    return Div().KeyContext("Workspace").OnAction<Save>((_, _, _) => log.Add("workspace-save"))
                        .Child(Div().KeyContext("Editor mode=full").TrackFocus(fh).W(50).H(50)
                            .OnAction<Increment>((_, _, _) => log.Add("editor-inc")));
                });
                cx.Update(app => app.BindKeys(new KeyBinding("cmd-s", new Save()), new KeyBinding("up", new Increment(), "Editor && mode == full"),
                                               new KeyBinding("down", new Increment(), "Terminal")));
                cx.Update(app => fh.Focus(cx.Window!)); cx.RunUntilParked();
                cx.SimulateKeystrokes("cmd-s up down");
                Assert.SequenceEqual(new[] { "workspace-save", "editor-inc" }, log);
            });
            t.Test("multi-stroke/pending state then completion, timeout replays the prefix", () =>
            {
                var log = new List<string>();
                FocusHandle fh = null!;
                var (cx, h) = Harness.Open((w, ctx) =>
                {
                    fh ??= ctx.FocusHandle();
                    return Div().TrackFocus(fh).W(50).H(50)
                        .OnAction<Save>((_, _, _) => log.Add("save")).OnAction<Increment>((_, _, _) => log.Add("inc"));
                });
                cx.Update(app => app.BindKeys(new KeyBinding("g", new Increment()), new KeyBinding("g s", new Save())));
                cx.Update(app => fh.Focus(cx.Window!)); cx.RunUntilParked();
                cx.SimulateKeystrokes("g");
                Assert.True(cx.Window!.HasPendingKeystrokes, "g is a prefix of g s");
                Assert.Equal(0, log.Count);
                cx.SimulateKeystrokes("s");
                Assert.SequenceEqual(new[] { "save" }, log);
                cx.SimulateKeystrokes("g");
                cx.AdvanceClock(TimeSpan.FromMilliseconds(1100));
                Assert.SequenceEqual(new[] { "save", "inc" }, log, "after 1 s the pending g runs its own binding");
                Assert.False(cx.Window!.HasPendingKeystrokes);
            });
            t.Test("dispatch/unhandled key returns Unhandled; handled returns Handled", () =>
            {
                FocusHandle fh = null!;
                var (cx, h) = Harness.Open((w, ctx) => { fh ??= ctx.FocusHandle(); return Div().TrackFocus(fh).W(10).H(10).OnAction<Save>((_, _, _) => { }); });
                cx.Update(app => app.BindKeys(new KeyBinding("cmd-s", new Save())));
                cx.Update(app => fh.Focus(cx.Window!)); cx.RunUntilParked();
                Assert.True(cx.SimulateKeystroke(Keystroke.Parse("cmd-k")).Propagate, "no binding: platform gets it (interpretKeyEvents)");
                Assert.False(cx.SimulateKeystroke(Keystroke.Parse("cmd-s")).Propagate);
            });
            t.Test("app-level/global OnAction is the fallback; menu actions route through the focused path", () =>
            {
                var log = new List<string>();
                var (cx, h) = Harness.Open((w, ctx) => Div().W(10).H(10).OnAction<Save>((_, _, _) => log.Add("root-save")));
                cx.Update(app => app.OnAction<Quit2>((_, _) => log.Add("app-quit")));
                cx.SimulateMenuAction(new Quit2());
                cx.SimulateMenuAction(new Save());
                Assert.SequenceEqual(new[] { "app-quit", "root-save" }, log);
            });
            t.Test("diagnostics/unhandled action names the dispatch path", () =>
            {
                var lines = new List<string>();
                var oldOn = Window.DebugInput; var oldSink = Window.DebugInputSink;
                Window.DebugInput = true; Window.DebugInputSink = lines.Add;
                try
                {
                    var (cx, h) = Harness.Open((w, ctx) => Div().KeyContext("Workspace").W(10).H(10));
                    Assert.False(cx.DispatchAction(new Save()));
                    Assert.Equal(1, lines.Count);
                    Assert.True(lines[0].Contains("Save") && lines[0].Contains("Workspace") && lines[0].Contains(".OnAction<Save>"), lines[0]);
                    cx.Update(app => app.BindKeys(new KeyBinding("cmd-e", new Save(), "Editor")));
                    cx.SimulateKeystrokes("cmd-e");
                    Assert.True(lines.Count == 2 && lines[1].Contains("Nothing is focused") && lines[1].Contains(".TrackFocus"), string.Join("\n", lines));
                }
                finally { Window.DebugInput = oldOn; Window.DebugInputSink = oldSink; }
            });
            t.Test("keymap json/LoadKeymap binds registered actions by name", () =>
            {
                var log = new List<string>();
                FocusHandle fh = null!;
                var (cx, h) = Harness.Open((w, ctx) => { fh ??= ctx.FocusHandle(); return Div().KeyContext("Pane").TrackFocus(fh).W(10).H(10).OnAction<Save>((_, _, _) => log.Add("save")); });
                var errors = cx.Update(app =>
                {
                    app.ActionRegistry.Register("pane::Save", () => new Save());
                    return app.LoadKeymap("""[{"context": "Pane", "bindings": {"ctrl-x ctrl-s": "pane::Save", "cmd-q": "pane::Sav"}}]""");
                });
                Assert.Equal(1, errors.Count);
                Assert.True(errors[0].Contains("did you mean 'pane::Save'"), errors[0]);
                cx.Update(app => fh.Focus(cx.Window!)); cx.RunUntilParked();
                cx.SimulateKeystrokes("ctrl-x ctrl-s");
                Assert.SequenceEqual(new[] { "save" }, log);
            });
        });

        t.Group("scroll", t =>
        {
            t.Test("wheel/scrolls overflow container, clamps at both ends", () =>
            {
                var handle = new ScrollHandle();
                var (cx, h) = Harness.Open((w, ctx) => Div().Id("list").W(100).H(100).OverflowYScroll().TrackScroll(handle).Flex().FlexCol()
                    .Children(Enumerable.Range(0, 10).Select(i => (IIntoElement)Div().H(30).W(100).FlexNone())));
                cx.SimulateScroll(new Point(50, 50), new Point(0, -50));
                Assert.Near(-50, handle.Offset.Y);
                cx.SimulateScroll(new Point(50, 50), new Point(0, -1000));
                Assert.Near(-200, handle.Offset.Y, 0.01f, "clamped to content(300) - viewport(100)");
                cx.SimulateScroll(new Point(50, 50), new Point(0, 5000));
                Assert.Near(0, handle.Offset.Y);
            });
            t.Test("wheel/inner container consumes delta, outer gets it once inner is at its limit", () =>
            {
                var inner = new ScrollHandle(); var outer = new ScrollHandle();
                var (cx, h) = Harness.Open((w, ctx) => Div().Id("outer").W(100).H(100).OverflowYScroll().TrackScroll(outer).Flex().FlexCol()
                    .Child(Div().Id("inner").W(100).H(50).FlexNone().OverflowYScroll().TrackScroll(inner).Flex().FlexCol().Child(Div().H(80).W(100).FlexNone()))
                    .Child(Div().H(200).W(100).FlexNone()));
                cx.SimulateScroll(new Point(50, 20), new Point(0, -20));
                Assert.Near(-20, inner.Offset.Y); Assert.Near(0, outer.Offset.Y);
                cx.SimulateScroll(new Point(50, 20), new Point(0, -20));
                Assert.Near(-30, inner.Offset.Y, 0.01f, "inner clamps at 30");
                Assert.Near(0, outer.Offset.Y, 0.01f, "inner changed, so it consumed the event");
                cx.SimulateScroll(new Point(50, 20), new Point(0, -20));
                Assert.Near(-20, outer.Offset.Y, 0.01f, "inner at its limit: outer scrolls");
            });
        });
    }
}
