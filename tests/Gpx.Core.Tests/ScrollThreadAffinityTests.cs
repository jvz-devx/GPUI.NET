using Gpx.Headless;
using Gpx.Testing;

namespace Gpx.Core.Tests;

static class ScrollThreadAffinityTests
{
    public static void Register(TestRegistry tests) => tests.Group("scroll thread affinity", tests =>
    {
        tests.Test("entity, window and focus handles reject the worker calls from the affinity probe", () =>
        {
            using var test = TestAppContext.New();
            var handle = test.OpenWindow(() => new FnView((_, _, _) => Ui.Div()));
            var entity = handle.RootView;
            var weak = entity.Downgrade();
            var focus = test.App.FocusHandle();
            var window = handle.Window;
            var app = test.App;
            var calls = new (string Name, Action Call)[]
            {
                ("Entity.Update", () => entity.Update(app, (_, _) => { })),
                ("Entity.Read", () => entity.Read(app)),
                ("Entity.Notify", () => entity.Notify(app)),
                ("WeakEntity.TryUpdate", () => weak.TryUpdate(app, (_, _) => { })),
                ("AnyWindowHandle.Update", () => ((AnyWindowHandle)handle).Update(app, (_, _) => { })),
                ("WindowHandle.Update", () => handle.Update(app, (_, _, _) => { })),
                ("WindowHandle.Read", () => handle.Read(app)),
                ("FocusHandle.Focus", () => focus.Focus(window)),
                ("FocusHandle.DispatchAction", () => focus.DispatchAction(new WindowActions.FocusNext(), window, app)),
            };
            Task.Run(() =>
            {
                foreach (var (name, call) in calls)
                {
                    var error = Assert.Throws<InvalidOperationException>(call);
                    Assert.True(error.Message.Contains("not the main (UI) thread", StringComparison.Ordinal), name);
                }
            }).GetAwaiter().GetResult();
        });

        tests.Test("worker scroll writes leave attached and detached state unchanged", () =>
        {
            using var test = TestAppContext.New();
            var scroll = new ScrollHandle();
            var detached = new ScrollHandle();
            var window = test.OpenWindow(() => new FnView((_, _, _) => Ui.Div().SizeFull().OverflowYScroll()
                .TrackScroll(scroll).Child(Ui.Div().H(800)))).Window;
            test.RunUntilParked();
            var bounds = scroll.Bounds;
            var content = scroll.ContentSize;
            var failures = Task.Run(() =>
            {
                var results = new List<string>();
                var writes = new (string Name, Action Write)[]
                {
                    ("Offset", () => scroll.Offset = new Point(0, -30)),
                    ("SetOffsetDuringPrepaint", () => scroll.SetOffsetDuringPrepaint(new Point(0, -50))),
                    ("SetLayout", () => scroll.SetLayout(default, default)),
                    ("ScrollToItem", () => scroll.ScrollToItem(0)),
                    ("ScrollToBottomAfterLayout", scroll.ScrollToBottomAfterLayout),
                    ("ScrollToTop (no-op)", scroll.ScrollToTop),
                    ("Window", () => scroll.Window = null),
                    ("detached Offset", () => detached.Offset = new Point(0, -30)),
                };
                foreach (var (name, write) in writes)
                {
                    try { write(); }
                    catch (InvalidOperationException error) when (error.Message.Contains("not the main (UI) thread", StringComparison.Ordinal)) { continue; }
                    results.Add(name);
                }
                return results;
            }).GetAwaiter().GetResult();

            Assert.Equal(Point.Zero, scroll.Offset);
            Assert.Equal(Point.Zero, detached.Offset);
            Assert.Equal(bounds, scroll.Bounds);
            Assert.Equal(content, scroll.ContentSize);
            Assert.True(ReferenceEquals(window, scroll.Window));
            Assert.Equal("", string.Join(",", failures));
            window.Refresh();
            test.RunUntilParked();
            Assert.Equal(Point.Zero, scroll.Offset);
        });

        foreach (bool strict in new[] { false, true })
            tests.Test($"uniform-list worker request preserves the pending scroll (strict={strict})", () =>
            {
                using var test = TestAppContext.New();
                var window = test.OpenWindow(() => new FnView((_, _, _) => Ui.Div())).Window;
                var scroll = new UniformListScrollHandle();
                scroll.Base.Window = window;
                scroll.ScrollToItem(2, ScrollStrategy.Center);
                var before = scroll.Deferred;
                RejectWorker(() =>
                {
                    if (strict) scroll.ScrollToItemStrict(7, ScrollStrategy.Bottom);
                    else scroll.ScrollToItem(7, ScrollStrategy.Bottom);
                });
                Assert.Equal(before, scroll.Deferred);
            });

        tests.Test("variable-list worker requests preserve layout and logical scroll state", () =>
        {
            using var test = TestAppContext.New();
            var window = test.OpenWindow(() => new FnView((_, _, _) => Ui.Div())).Window;
            var list = new ListState(5) { Window = window };
            var top = new ListOffset(2, 5);
            list.SetHeight(0, 20);
            list.ScrollTo(top);
            list.ScrollToRevealItem(3);

            RejectWorker(() => list.ScrollToRevealItem(1));
            Assert.Equal(3, list.TakeReveal());
            RejectWorker(() => list.ScrollBy(10));
            Assert.Equal(top, list.LogicalScrollTop);
            RejectWorker(() => list.ScrollTo(default));
            Assert.Equal(top, list.LogicalScrollTop);
            RejectWorker(() => list.RemeasureItems(new ItemRange(0, 1)));
            Assert.Equal(1, list.MeasuredCount);
            RejectWorker(list.Remeasure);
            Assert.Equal(1, list.MeasuredCount);
            RejectWorker(() => list.Splice(0, 1, 0));
            Assert.Equal(5, list.ItemCount);
            RejectWorker(() => list.Reset(2));
            Assert.Equal(5, list.ItemCount);
        });
    });

    static void RejectWorker(Action write)
    {
        var error = Task.Run(() => Assert.Throws<InvalidOperationException>(write)).GetAwaiter().GetResult();
        Assert.True(error.Message.Contains("not the main (UI) thread", StringComparison.Ordinal), error.Message);
    }
}
