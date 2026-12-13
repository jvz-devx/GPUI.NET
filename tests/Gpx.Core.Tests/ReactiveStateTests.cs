namespace Gpx.Core.Tests;

static class ReactiveStateTests
{
    sealed class Model
    {
        public readonly State<int> Count = new(0, "Model.Count");
        public readonly State<int> Other = new(0);
        public int Doubled => Count.Value * 2;
    }

    sealed class Label(State<int> number) : IRenderOnce
    {
        public int Last, Renders;
        public IIntoElement Render(Window window, App cx)
        {
            Renders++;
            Last = number.Value;
            return Ui.Div().Child(Last.ToString());
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static WeakReference ReleaseModel(TestAppContext cx)
    {
        var model = cx.New(() => new Model());
        var cell = new WeakReference(cx.Read(model).Count);
        cx.OpenWindow(() => new FnView((_, _, c) =>
            Ui.Div().Child(model.IsReleased ? "gone" : model.Read(c).Doubled.ToString())));
        cx.Update(app => model.Release(app));
        return cell;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static WeakReference CloseReader(State<int> count)
    {
        using var cx = TestAppContext.New();
        var h = cx.OpenWindow(() => new FnView((_, _, _) => Ui.Div().Child(count.Value.ToString())));
        h.Window.Close();
        return new WeakReference(cx.App.Core);
    }

    public static void Register(TestRegistry t) => t.Group("reactive", t =>
    {
        t.AppTest("render records do not retain released cells and cells do not retain apps", cx =>
        {
            var count = new State<int>(0);
            var app = CloseReader(count);
            var cell = ReleaseModel(cx);
            H.ForceCollection();
            Assert.False(cell.IsAlive, "the previous frame retained a released model's cell");
            Assert.False(app.IsAlive, "the surviving cell retained a closed reader's app");
            count.Value++;
            cx.RunUntilParked();
        });

        t.AppTest("a failed draw keeps the committed reads and restores the write guard", cx =>
        {
            var good = new State<int>(0);
            var bad = new State<int>(0);
            bool fail = false;
            var h = cx.OpenWindow(() => new FnView((v, _, _) =>
            {
                v.Value = fail ? bad.Value : good.Value;
                if (fail) throw new InvalidOperationException("failed render");
                return Ui.Div();
            }));
            fail = true;
            Assert.Equal("failed render", Assert.Throws<InvalidOperationException>(() => cx.Draw(h.Window)).Message);
            fail = false;
            long frame = h.Window.FrameCount;
            cx.UpdateAndDrain(_ => { bad.Value++; });
            Assert.Equal(frame, h.Window.FrameCount);
            cx.UpdateAndDrain(_ => { good.Value = 7; });
            Assert.Equal(7, cx.Read(h.RootView).Value);
        });

        t.AppTest("changing a plain child read leaves siblings current under reuse checks", cx =>
        {
            var count = new State<int>(0);
            var left = cx.New(() => new FnView((v, _, _) =>
            {
                v.Value = count.Value;
                return Ui.Div().Size(20).Bg(v.Value == 0 ? Rgba.Black : Rgba.White);
            }));
            var right = cx.New(() => new FnView((_, _, _) => Ui.Div().Size(20)));
            var h = cx.OpenWindow(() => new FnView((_, _, _) => Ui.Div().Child(left).Child(right)));
            var w = h.Window;
            w.ViewReuse = true;
#if DEBUG
            w.Diagnostics.CheckViewReuse = 1;
#endif
            cx.UpdateAndDrain(_ => w.Refresh(new InvalidationReason(InvalidationKind.NextFrame)));
            cx.UpdateAndDrain(_ => { count.Value++; });
            Assert.Equal(1, cx.Read(left).Value);
            Assert.True(w.Diagnostics.LastStaleViewWarning is null);
#if DEBUG
            w.Diagnostics.CheckViewReuse = 0;
#endif
            int before = cx.Read(right).Renders;
            cx.UpdateAndDrain(_ => { count.Value++; });
            Assert.Equal(2, cx.Read(left).Value);
            Assert.Equal(before, cx.Read(right).Renders);
        });

        t.AppTest("a kept list row tracks its own cell until it scrolls out", new Size(100, 60), cx =>
        {
            var list = new ListState(40);
            var heights = Enumerable.Range(0, 40).Select(_ => new State<int>(10)).ToArray();
            var built = new List<int>();
            var h = cx.OpenWindow((w, app) =>
            {
                w.ViewReuse = true;
                w.SetComponentMemo(true);
                return app.New(() => new FnView((_, _, _) => Ui.List(list, (i, _, _) =>
                {
                    built.Add(i);
                    return Ui.Div().H(heights[i].Value);
                }).SizeFull()));
            });
            list.ScrollBy(10);
            cx.RunUntilParked();
            built.Clear();
            long frame = h.Window.FrameCount;
            cx.UpdateAndDrain(_ => { heights[0].Value = 15; });
            Assert.Equal(frame, h.Window.FrameCount);
            cx.UpdateAndDrain(_ => { heights[2].Value = 13; });
            Assert.SequenceEqual([2], built);
            Assert.Equal(23f, list.BoundsForItem(3)!.Value.Top);
        });

        t.AppTest("a handler batches writes and drops conditional reads", new Size(100, 100), cx =>
        {
            var show = new State<bool>(true);
            var count = new State<int>(0);
            int seen = -1;
            var h = cx.OpenWindow(() => new FnView((_, _, _) =>
            {
                seen = show.Value ? count.Value : -1;
                return Ui.Div().Child(seen.ToString());
            }));
            long frame = h.Window.FrameCount;
            cx.UpdateAndDrain(_ => { for (int i = 1; i <= 100; i++) count.Value = i; });
            Assert.Equal(100, seen);
            Assert.Equal(frame + 1, h.Window.FrameCount);
            cx.UpdateAndDrain(_ => { count.Value = 100; });
            Assert.Equal(frame + 1, h.Window.FrameCount);
            cx.UpdateAndDrain(_ => { show.Value = false; });
            Assert.Equal(-1, seen);
            cx.UpdateAndDrain(_ => { count.Value++; });
            Assert.Equal(frame + 2, h.Window.FrameCount);
        });

        t.AppTest("shared state wakes both readers but not observers or an unrelated window", new Size(100, 100), cx =>
        {
            var model = cx.New(() => new Model());
            int calls = 0;
            using var observer = cx.App.Observe(model, (_, _) => calls++);
            FnView Reader() => new((v, _, c) =>
            {
                v.Value = model.Read(c).Doubled;
                return Ui.Div().Child(v.Value.ToString());
            });
            var a = cx.OpenWindow(Reader);
            var b = cx.OpenWindow(Reader);
            var other = cx.OpenWindow(() => new FnView((_, _, c) => Ui.Div().Child(model.Read(c).Other.Value.ToString())));
            long frame = other.Window.FrameCount;
            cx.UpdateAndDrain(app => model.Update(app, (m, _) => { m.Count.Value = 21; }));
            Assert.Equal(42, cx.Read(a.RootView).Value);
            Assert.Equal(42, cx.Read(b.RootView).Value);
            Assert.Equal(frame, other.Window.FrameCount);
            b.Window.Close();
            cx.UpdateAndDrain(app => model.Update(app, (m, _) => { m.Count.Value++; }));
            Assert.Equal(44, cx.Read(a.RootView).Value);
            Assert.Equal(0, calls);
            cx.NotifyAndDrain(model);
            Assert.Equal(1, calls);
        });

        t.AppTest("a spawn result names the changed property in the inspector", new Size(100, 100), cx =>
        {
            var model = cx.New(() => new Model());
            var h = cx.OpenWindow(() => new FnView((_, _, c) => Ui.Div().Child(model.Read(c).Count.Value.ToString())));
            var inspector = new RecordingInspector(false);
            h.Window.Inspector = inspector;
            cx.Draw(h.Window);
            cx.UpdateAndDrain(app => model.Update(app, (_, c) =>
            {
                c.Spawn(async (weak, a) =>
                {
                    int result = await a.BackgroundExecutor.Run(() => 21);
                    weak.TryUpdate(a, (m, _) => { m.Count.Value = result; m.Count.Value *= 2; });
                });
            }));
            Assert.Equal(42, cx.Read(model).Count.Value);
            Assert.Equal(2, inspector.Frames.Count);
            Assert.SequenceEqual([new InvalidationReason(InvalidationKind.StateChanged, h.RootView.Id, "Model.Count")],
                inspector.Frames[^1].Reasons);
        });

        t.AppTest("a cached child keeps its read across reuse and paint only frames", new Size(100, 100), cx =>
        {
            var count = new State<int>(0);
            var pane = cx.New(() => new FnView((v, _, _) =>
            {
                v.Value = count.Value;
                return Ui.Div().SizeFull();
            }));
            var h = cx.OpenWindow(() => new FnView((_, _, _) => Ui.Div().SizeFull()
                .Child(pane.ToAnyView().Cached(s => s.SizeFull()))));
            cx.NotifyAndDrain(h.RootView);
            Assert.True(h.Window.CachedViewHits > 0);
            cx.RepaintAndDrain(h.Window);
            int parent = cx.Read(h.RootView).Renders;
            cx.UpdateAndDrain(_ => { count.Value = 5; });
            Assert.Equal(5, cx.Read(pane).Value);
            if (h.Window.ViewReuse) Assert.Equal(parent, cx.Read(h.RootView).Renders);
        });

        t.AppTest("a memoized component keeps then invalidates its own read", new Size(100, 100), cx =>
        {
            var count = new State<int>(0);
            var label = new Label(count);
            // A sibling tick keeps the parent's render but invalidates its paint. Even the Debug
            // stale-view sampler must lay out the existing component instead of sampling the parent.
            var ticker = cx.New(() => new FnView((_, _, _) => Ui.Div()));
            var h = cx.OpenWindow((w, app) =>
            {
                w.ViewReuse = true;
                w.SetComponentMemo(true);
                w.SetMemoComponents(c => c is Label);
                return app.New(() => new FnView((_, _, _) => Ui.Div().Child(label).Child(ticker)));
            });
            for (int i = 0; i < 3; i++) cx.NotifyAndDrain(ticker);
            Assert.True(h.Window.ComponentMemoHits > 0);
            int before = label.Renders;
            cx.UpdateAndDrain(_ => { count.Value++; });
            Assert.Equal(1, label.Last);
            Assert.Equal(before + 1, label.Renders);
        });

        t.AppTest("worker and render writes fail before mutation", new Size(100, 100), cx =>
        {
            var count = new State<int>(0);
            Task.Run(() => Assert.Throws<InvalidOperationException>(() => count.Value = 3)).GetAwaiter().GetResult();
            cx.OpenWindow(() => new FnView((_, _, _) =>
            {
                int value = count.Value;
                Assert.Throws<InvalidOperationException>(() => count.Value = value);
                Assert.Throws<InvalidOperationException>(() => count.Value = 1);
                return Ui.Div().Child(value.ToString());
            }));
            Task.Run(() => Assert.Throws<InvalidOperationException>(() => count.Value = 2)).GetAwaiter().GetResult();
            Assert.Equal(0, count.Value);
        });

        t.AppTest("a second app cannot capture the first app's cell", cx =>
        {
            var count = new State<int>(0);
            var first = cx.OpenWindow(() => new FnView((v, _, _) =>
            {
                v.Value = count.Value;
                return Ui.Div();
            }));
            using var other = TestAppContext.New();
            var second = other.OpenWindow(() => new FnView((_, _, _) => Ui.Div()));
            other.Read(second.RootView).RenderFn = (_, _, _) => Ui.Div().Child(count.Value.ToString());
            Assert.Throws<InvalidOperationException>(() => other.Draw(second.Window));
            cx.UpdateAndDrain(_ => { count.Value++; });
            Assert.Equal(1, cx.Read(first.RootView).Value);
        });
    });
}
