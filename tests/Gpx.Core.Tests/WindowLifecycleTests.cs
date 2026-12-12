using System.Collections;
using System.Reflection;
using System.Runtime.CompilerServices;
using Gpx.Headless;
using Gpx.Testing;

namespace Gpx.Core.Tests;

static class WindowLifecycleTests
{
    public static void Register(TestRegistry tests) => tests.Group("window lifecycle", group =>
    {
        group.Test("nested cached labels plateau during 1000 paint refreshes and replay after rebuild", CachedLabels);
        foreach (var mode in new[] { "direct", "next frame", "dispatch" })
            group.Test($"closed handle releases paint listener after {mode} close", () => InputClose(mode));
        group.Test("alternating windows retain lines independently", AlternatingText);
        foreach (var mode in new[] { "direct", "render", "next frame" })
            group.Test($"last {mode} close drops all shaped lines", () => LastTextClose(mode));
        group.Test("pending image fetch does not retain a closed window and still wakes its survivor", ImageWaiters);
        group.Test("accessibility rejects a foreign app", () => AccessibilityActionGuard("foreign"));
        group.Test("accessibility clears actions on disable and close", () => AccessibilityActionGuard("inactive"));
        group.Test("accessibility rejects actions after close", () => AccessibilityActionGuard("closed"));
        group.Test("a thrown state callback restores the borrowed state", StateThrow);
        group.Test("closing during a state callback disposes the borrow once", StateClose);
        group.Test("state cleanup preserves the callback exception after close", StateCloseThrow);
    });

    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_nextState")]
    static extern ref Dictionary<(GlobalElementId, Type), object?> NextState(Window window);

    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_a11yActions")]
    static extern ref Dictionary<(string, AccessibilityAction), Action<Window, App>> Actions(Window window);

    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_a11yActionsNext")]
    static extern ref Dictionary<(string, AccessibilityAction), Action<Window, App>> NextActions(Window window);

    const BindingFlags PrivateInstance = BindingFlags.Instance | BindingFlags.NonPublic;
    static int RetainedLines(TextSystem text) =>
        ((IDictionary)typeof(TextSystem).GetField("_current", PrivateInstance)!.GetValue(text)!).Count +
        ((IDictionary)typeof(TextSystem).GetField("_previous", PrivateInstance)!.GetValue(text)!).Count;

    static int CountCapturedLines(Window window)
    {
        var visited = new HashSet<TextSystem.LineCapture>(ReferenceEqualityComparer.Instance);
        int Count(TextSystem.LineCapture? capture)
        {
            if (capture is null || !visited.Add(capture)) return 0;
            return (capture.Keys?.Count ?? 0) + (capture.Children?.Sum(Count) ?? 0);
        }

        return H.RenderedState(window).Values.OfType<Window.IViewCacheState>().Sum(state => state switch
        {
            CachedViewElement<FnView>.CacheState cached => Count(cached.RenderLines) + Count(cached.TextLines) + Count(cached.PaintLines),
            ViewElement<FnView>.ReuseState plain => Count(plain.RenderLines) + Count(plain.PrepaintLines) + Count(plain.PaintLines),
            _ => throw new InvalidOperationException($"Unexpected view state: {state.GetType()}")
        });
    }

    static void CachedLabels()
    {
        using var cx = TestAppContext.New();
        Entity<FnView>? child = null;
        for (int depth = 7; depth >= 0; depth--)
        {
            var nested = child;
            int level = depth;
            child = cx.New(() => new FnView((view, _, _) => Ui.Div().Flex().FlexCol()
                .Children(Enumerable.Range(0, 4).Select(label => (IIntoElement)Ui.Div().Child($"line {level}:{label}:{view.Value}")))
                .Child(nested is { } entity ? entity.ToAnyView().Cached(style => style) : Ui.Div())));
        }
        var pane = child!;
        var handle = cx.OpenWindow(() => new FnView((_, _, _) => pane.ToAnyView().Cached(style => style)));
        var window = handle.Window;
        Assert.Equal(1, window.Diagnostics.LayoutPasses);
        int initial = CountCapturedLines(window);
        long heap = GC.GetTotalMemory(forceFullCollection: true);
        for (int frame = 1; frame <= 1000; frame++)
        {
            window.RefreshPaint();
            cx.RunUntilParked();
            Assert.Equal(initial, CountCapturedLines(window), $"frame {frame} capture size");
            Assert.Equal(32, RetainedLines(cx.App.TextSystem));
        }
        Assert.Equal(32, initial);
        Assert.Equal(1000, window.Diagnostics.PaintOnlyFrames);
        Assert.Equal(1, window.Diagnostics.LayoutPasses);
        Assert.True(GC.GetTotalMemory(forceFullCollection: true) - heap < 1024 * 1024, "live heap grows by less than 1 MiB");

        for (int redraw = 0; redraw < 5; redraw++)
        {
            pane.Update(cx.App, (view, context) => { view.Value++; context.Notify(); });
            cx.RunUntilParked();
            int renders = pane.Read(cx.App, (view, _) => view.Renders);
            window.Draw();
            Assert.Equal(renders, pane.Read(cx.App, (view, _) => view.Renders));
            Assert.Equal(initial, CountCapturedLines(window));
            Assert.Equal(32, RetainedLines(cx.App.TextSystem));
            window.RefreshPaint();
            cx.RunUntilParked();
            Assert.Equal(initial, CountCapturedLines(window));
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static (WindowHandle<FnView> Handle, WeakReference Payload) PayloadWindow(TestAppContext cx, bool closeOnInput, ImageSource? source = null)
    {
        byte[]? pending = new byte[8 * 1024 * 1024];
        var weak = new WeakReference(pending);
        var handle = cx.App.OpenWindow(new WindowOptions(), (_, app) => app.New(() => new FnView((_, _, _) => Ui.Div().SizeFull()
            .Child(Ui.Canvas(static (_, _, _) => false, (_, _, window, _) =>
            {
                if (pending is not { } payload) return;
                pending = null;
                window.OnMouseEvent<MouseDownEvent>((_, phase, current, _) =>
                {
                    GC.KeepAlive(payload);
                    if (closeOnInput && phase == DispatchPhase.Capture) current.Close();
                });
            }).SizeFull()).Child(source is { } image ? Ui.Img(image) : Ui.Div()))));
        cx.Platform.RunUntilParked();
        return (handle, weak);
    }

    static void InputClose(string mode)
    {
        using var cx = TestAppContext.New();
        var (handle, weak) = PayloadWindow(cx, mode == "dispatch");
        if (mode == "direct") handle.Window.Close();
        else if (mode == "next frame") handle.Window.OnNextFrame((window, _) => window.Close());
        else cx.PlatformWindow(handle.Window).SimulateInput(new MouseDownEvent(MouseButton.Left, Point.Zero, default));
        cx.RunUntilParked();
        Assert.True(handle.Window.IsClosed);
        GC.GetTotalMemory(forceFullCollection: true);
        Assert.False(weak.IsAlive, "the rendered mouse listener still roots its 8 MiB payload");
        GC.KeepAlive(handle);
    }

    static IIntoElement Labels(string prefix) => Ui.Div().Flex().FlexCol().Children(Enumerable.Range(0, 100)
        .Select(index => (IIntoElement)Ui.Div().Child($"{prefix} {index}")));

    static void AlternatingText()
    {
        using var cx = TestAppContext.New();
        var left = cx.OpenWindow(() => new FnView((_, _, _) => Labels("left"))).Window;
        var right = cx.OpenWindow(() => new FnView((_, _, _) => Labels("right"))).Window;
        long misses = cx.App.TextSystem.CacheMisses;
        for (int frame = 0; frame < 10; frame++) (frame % 2 == 0 ? left : right).Draw();
        Assert.Equal(0L, cx.App.TextSystem.CacheMisses - misses);
        left.Close();
        Assert.Equal(100, RetainedLines(cx.App.TextSystem));
        right.Draw();
        Assert.Equal(0L, cx.App.TextSystem.CacheMisses - misses);
    }

    static void ShapeUnique(App app, string line) => app.TextSystem.ShapeLine(line, 14, [new TextStyle().ToRun(line.Length)]);

    static void LastTextClose(string mode)
    {
        using var cx = TestAppContext.New();
        bool closing = false;
        var window = cx.OpenWindow(() => new FnView((_, current, context) =>
        {
            if (!closing) return Labels("before close");
            ShapeUnique(cx.App, "shaped just before render close");
            current.Close();
            ShapeUnique(cx.App, "shaped after render close");
            return Ui.Div().Child("a line in the aborted layout");
        })).Window;
        Assert.Equal(100, RetainedLines(cx.App.TextSystem));
        if (mode == "direct") window.Close();
        else if (mode == "render") { closing = true; window.Draw(); }
        else
        {
            window.OnNextFrame((current, app) =>
            {
                ShapeUnique(app, "shaped in the next-frame callback");
                current.Close();
            });
            cx.RunUntilParked();
        }
        Assert.True(window.IsClosed);
        GC.GetTotalMemory(forceFullCollection: true);
        Assert.Equal(0, RetainedLines(cx.App.TextSystem));
    }

    sealed class PendingHttp : IHttpClient
    {
        public readonly TaskCompletionSource<byte[]> Completion = new();
        public int Requests;
        public Task<byte[]> GetBytesAsync(Uri uri, CancellationToken cancellationToken = default)
        {
            Requests++;
            return Completion.Task;
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static (WeakReference Window, WeakReference Payload, Window Survivor) CloseImageConsumer(TestAppContext cx, ImageSource source)
    {
        var (handle, payload) = PayloadWindow(cx, false, source);
        var survivor = cx.App.OpenWindow(new WindowOptions(), (_, app) => app.New(() => new FnView((_, _, _) => Ui.Img(source)))).Window;
        cx.Platform.RunUntilParked();
        handle.Window.Close();
        return (new WeakReference(handle.Window), payload, survivor);
    }

    static void ImageWaiters()
    {
        using var cx = TestAppContext.New(seed: 1);
        var client = new PendingHttp();
        cx.App.HttpClient = client;
        var source = ImageSource.Uri("https://example.test/in-flight.png");
        var (window, payload, survivor) = CloseImageConsumer(cx, source);
        Assert.Equal(ImageLoadState.Loading, cx.App.ImageState(source));
        Assert.Equal(1, client.Requests);
        var frames = survivor.FrameCount;
        GC.GetTotalMemory(forceFullCollection: true);
        Assert.False(window.IsAlive, "the incomplete request still roots the closed consumer");
        Assert.False(payload.IsAlive);
        client.Completion.SetResult(HeadlessPng.Encode(new RgbaImage(1, 1, [255, 0, 0, 255])));
        cx.RunUntilParked();
        Assert.Equal(ImageLoadState.Loaded, cx.App.ImageState(source));
        Assert.True(survivor.FrameCount > frames);
        Assert.Equal(1, client.Requests);
    }

    static void AccessibilityActionGuard(string mode)
    {
        using var cx = TestAppContext.New();
        using var foreign = TestAppContext.New();
        int actions = 0;
        var window = cx.OpenWindow(() => new FnView((_, _, _) => Ui.Div().Id("button").Role(AccessibilityRole.Button)
            .OnClick((_, _, _) => actions++))).Window;
        window.AccessibilityActive = true;
        cx.RunUntilParked();
        string id = window.AccessibilityTree.Nodes.Single().Id;
        if (mode == "foreign")
            Assert.Throws<InvalidOperationException>(() => window.PerformAccessibilityAction(id, AccessibilityAction.Click, foreign.App));
        else
        {
            if (mode == "inactive") window.AccessibilityActive = false;
            else window.Close();
            Assert.False(window.PerformAccessibilityAction(id, AccessibilityAction.Click, cx.App));
            Assert.Equal(0, Actions(window).Count);
            Assert.Equal(0, NextActions(window).Count);
        }
        Assert.Equal(0, actions);
    }

    sealed class OwnedState(Exception? failure = null) : IDisposable
    {
        public int Disposals;
        public void Dispose() { Disposals++; if (failure is not null) throw failure; }
    }

    static readonly GlobalElementId StateId = new(new ElementId("window-lifecycle-state"));

    static void StateThrow()
    {
        using var cx = TestAppContext.New();
        var state = new OwnedState();
        var failure = new InvalidOperationException("state callback failed");
        bool breaking = false;
        var window = cx.OpenWindow(() => new FnView((_, current, _) =>
        {
            current.WithElementState<OwnedState, bool>(StateId, (borrowed, _) =>
            {
                if (breaking) throw failure;
                return (true, borrowed ?? state);
            });
            return Ui.Div();
        })).Window;
        breaking = true;
        Assert.True(ReferenceEquals(failure, Assert.Throws<InvalidOperationException>(() => window.Draw())));
        Assert.Equal(0, state.Disposals);
        window.Close();
        Assert.Equal(1, state.Disposals);
    }

    static void StateClose()
    {
        using var cx = TestAppContext.New();
        var window = cx.OpenWindow(() => new FnView((_, _, _) => Ui.Div())).Window;
        var state = new OwnedState();
        window.WithElementState<OwnedState, bool>(StateId, (_, _) => (true, state));
        window.WithElementState<OwnedState, bool>(StateId, (borrowed, current) =>
        {
            Assert.True(ReferenceEquals(state, borrowed));
            current.Close();
            Assert.Equal(0, state.Disposals);
            return (true, borrowed!);
        });
        Assert.Equal(1, state.Disposals);
        Assert.Equal(0, H.RenderedState(window).Count);
        Assert.Equal(0, NextState(window).Count);
    }

    static void StateCloseThrow()
    {
        using var cx = TestAppContext.New();
        var window = cx.OpenWindow(() => new FnView((_, _, _) => Ui.Div())).Window;
        var primary = new InvalidOperationException("primary");
        var cleanup = new ApplicationException("dispose");
        var state = new OwnedState(cleanup);
        window.WithElementState<OwnedState, bool>(StateId, (_, _) => (true, state));
        var caught = Assert.Throws<InvalidOperationException>(() => window.WithElementState<OwnedState, bool>(StateId, (_, current) =>
        {
            current.Close();
            throw primary;
        }));
        Assert.True(ReferenceEquals(primary, caught));
        Assert.Equal(1, state.Disposals);
        Assert.True(ReferenceEquals(cleanup, ((List<Exception>)caught.Data["Gpx.CleanupErrors"]!).Single()));
    }
}
