using System.Diagnostics;
using Gpx.Headless;
using Gpx.Testing;

namespace Gpx.Core.Tests;

sealed class RecordingInspector(bool nodes) : IWindowInspector
{
    public bool CaptureNodes => nodes;
    public List<FrameReport> Frames = new();
    public void OnFrame(Window window, FrameReport report) => Frames.Add(report);
}

// DX10: inspector hooks in Window (invalidation reasons, per-node data, frame stats) + App lifecycle counters.
static class InspectorTests
{
    public static void Register(TestRegistry t) => t.Group("inspector", t =>
    {
        t.Test("frame reports name the entity that notified and paint-only reasons", () =>
        {
            using var cx = TestAppContext.New(new Size(400, 300));
            var model = cx.New(() => new Counter());
            var h = cx.OpenWindow(() => new FnView((v, w, c) => Ui.Div().Size(100).Child("n=" + model.Read(c).Count)));
            var insp = new RecordingInspector(false);
            h.Window.Inspector = insp;
            cx.Draw(h.Window);
            Assert.Equal(1, insp.Frames.Count);
            cx.Update(app => model.Update(app, (m, mc) => { m.Count = 1; mc.Notify(); }));
            cx.Draw(h.Window);
            var f = insp.Frames[^1];
            Assert.False(f.PaintOnly);
            Assert.SequenceEqual(new[] { new InvalidationReason(InvalidationKind.EntityNotified, model.Id, "Counter") }, f.Reasons);
            Assert.True(f.LayoutNodes > 0 && f.Primitives > 0 && f.TotalMs >= f.PaintMs, f.TotalMs + " " + f.PaintMs);
            h.Window.RefreshPaint();
            cx.RunUntilParked();
            Assert.True(insp.Frames[^1].PaintOnly, "paint-only frame: " + string.Join(",", insp.Frames[^1].Reasons));
            Assert.Equal(InvalidationKind.RefreshPaint, insp.Frames[^1].Reasons[0].Kind);
            cx.PlatformWindow(h.Window).SimulateResize(new Size(300, 200), 2);
            cx.RunUntilParked();
            Assert.Equal("Resize (300x200@2)", insp.Frames[^1].Reasons[0].ToString());
        });

        t.Test("total frame time includes next-frame callbacks", () =>
        {
            using var cx = TestAppContext.New();
            var window = cx.OpenWindow(() => new FnView((_, _, _) => Ui.Div())).Window;
            var inspector = new RecordingInspector(false);
            window.Inspector = inspector;
            cx.Draw(window);
            var elapsed = TimeSpan.Zero;
            window.OnNextFrame((_, _) =>
            {
                var start = Stopwatch.GetTimestamp();
                Thread.Sleep(100);
                elapsed = Stopwatch.GetElapsedTime(start);
            });
            cx.Draw(window);
            Assert.Equal(2, inspector.Frames.Count);
            var total = inspector.Frames[^1].TotalMs;
            Assert.True(elapsed > TimeSpan.Zero && total >= elapsed.TotalMilliseconds, $"frame {total:F2} ms, callback {elapsed.TotalMilliseconds:F2} ms");
        });

        t.Test("refresh during input is reported as Input with the event type", () =>
        {
            var (cx, h) = H.Window((v, w, c) => Ui.Div().Size(400).Child(Ui.Div().Id("hot").Size(50).OnMouseMove((e, w, app) => w.RefreshPaint())));
            using var _ = cx;
            var insp = new RecordingInspector(false);
            h.Window.Inspector = insp;
            cx.Draw(h.Window);
            int before = insp.Frames.Count;
            var res = cx.PlatformWindow(h.Window).SimulateInput(new MouseMoveEvent(new Point(10, 10), null, default));
            bool dirty = h.Window.IsDirty;
            cx.RunUntilParked();
            var all = insp.Frames.SelectMany(f => f.Reasons).ToList();
            Assert.True(all.Any(r => r.Kind == InvalidationKind.Input && r.Detail == "MouseMoveEvent"), $"frames {before}->{insp.Frames.Count} dirty={dirty} res={res} reasons=" + string.Join(",", all));
        });

        t.Test("per-node bounds, clip, layout style and root constraints", () =>
        {
            var (cx, h) = H.Window((v, w, c) => Ui.Div().Size(200).P4().OverflowHidden().Child(Ui.Div().Id("inner").W(Units.Px(300)).H(40)));
            using var _ = cx;
            var insp = new RecordingInspector(true);
            h.Window.Inspector = insp;
            cx.Draw(h.Window);
            var nodes = insp.Frames[^1].Nodes;
            var inner = nodes.Single(n => n.Id is { } g && g.ToString().Contains("inner"));
            var outer = nodes[inner.Parent];
            Assert.Equal("Div", inner.ElementType);
            Assert.Equal(new Bounds(new Point(16, 16), new Size(300, 40)), inner.Bounds);
            Assert.Equal(new Bounds(new Point(0, 0), new Size(200, 200)), inner.ContentMask, "clipped by the overflow-hidden parent (border box minus borders)");
            Assert.Equal(300f, inner.LayoutStyle!.Width.Value);
            Assert.True(nodes[0].AvailableSpace == AvailableSize.Definite(new Size(400, 300)), "root records its available space");
            Assert.Equal(outer.Depth + 1, inner.Depth);
            Assert.True(inner.View == h.RootView.Id);
            h.Window.Inspector = null;
            cx.Update(app => h.RootView.Update(app, (vv, vc) => vc.Notify()));
            cx.Draw(h.Window);
            Assert.Equal(1, insp.Frames.Count, "detached inspector gets nothing");
        });

        t.Test("Diagnostics.Enabled: nodes, hit test, last invalidation, overlay paints on top", () =>
        {
            var (cx, h) = H.Window((v, w, c) => Ui.Div().Size(200).Bg(Rgba.White).Child(Ui.Div().Id("box").Size(50).Bg(Rgba.Black)));
            using var _ = cx;
            var d = h.Window.Diagnostics;
            Assert.True(d.LastFrame is null && d.Nodes.Count == 0, "nothing recorded while off");
            d.Enabled = true;
            int overlayCalls = 0;
            d.PaintOverlay += (w, app) => { overlayCalls++; w.PaintQuad(Ui.Fill(new Bounds(new Point(0, 0), new Size(10, 10)), Rgba.FromRgb(0x00ff00))); };
            cx.RunUntilParked();
            Assert.Equal(1, overlayCalls);
            var hit = d.HitTest(new Point(20, 20));
            Assert.True(hit is not null && hit.Id is { } g && g.ToString().Contains("box"), "hit test finds the innermost node: " + hit);
            Assert.True(hit!.SceneCount >= 1, "node painted a primitive");
            Assert.Equal(new Size(50, 50), hit.Bounds.Size);
            Assert.True(d.LastInvalidation!.Contains("RefreshPaint"), d.LastInvalidation);
            var quads = H.Quads(cx.Scene(h.Window)!);
            Assert.Equal(Rgba.FromRgb(0x00ff00), quads[^1].Background.Color0, "overlay quad painted last");
            Assert.True(d.LastFrame!.Quads == quads.Length);
            d.Enabled = false;
            Assert.True(d.LastFrame is null);
        });

        t.Test("inspector nodes link a Div's Interactivity (hover refinement visible); other elements have none", () =>
        {
            var (cx, h) = H.Window((v, w, c) => Ui.Div().Id("card").Size(Units.Px(40)).Hover(s => s.Bg(Rgba.White)).Child("t"), 200, 100);
            using var _ = cx;
            var insp = new RecordingInspector(true);
            h.Window.Inspector = insp; h.Window.Refresh(); cx.RunUntilParked();
            var nodes = insp.Frames[^1].Nodes;
            var card = nodes.First(n => n.ElementType == "Div");
            Assert.True(card.Interactivity is not null, "Div node has its Interactivity");
            Assert.True(nodes.Any(n => n.ElementType != "Div" && n.Interactivity is null), "non-interactive element has none");
        });

        t.Test("app diagnostics count entities, windows, subscriptions back to baseline", () =>
        {
            using var cx = TestAppContext.New();
            var baseline = cx.App.Diagnostics;
            var hs = Enumerable.Range(0, 3).Select(_ => cx.OpenWindow((w, app) =>
            {
                var m = app.New(() => new Counter());
                return app.New<FnView>(c => { c.Observe(m, (s, e, cc) => { }); return new FnView((a, b, d) => Ui.Div()); });
            })).ToList();
            var open = cx.App.Diagnostics;
            Assert.Equal(baseline.LiveEntities + 6, open.LiveEntities);
            Assert.Equal(baseline.OpenWindows + 3, open.OpenWindows);
            Assert.Equal(baseline.ActiveSubscriptions + 3, open.ActiveSubscriptions);
            foreach (var h in hs) h.Window.Close();
            Assert.Equal(baseline, cx.App.Diagnostics);
        });
    });
}
