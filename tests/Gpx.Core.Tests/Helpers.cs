global using Gpx.Headless;
global using Gpx.Testing;
global using System.Runtime.CompilerServices;

namespace Gpx.Core.Tests;

/// <summary>A view whose render function can be swapped by tests.</summary>
sealed class FnView(Func<FnView, Window, Context<FnView>, IIntoElement> render) : IRender<FnView>
{
    public Func<FnView, Window, Context<FnView>, IIntoElement> RenderFn = render;
    public int Renders;
    public int Value;
    public IIntoElement Render(Window window, Context<FnView> cx) { Renders++; return RenderFn(this, window, cx); }
}

sealed class Counter : IEventEmitter<CountChanged>, IEventEmitter<string>
{
    public int Count;
    public List<string> Log = new();
}
sealed record CountChanged(int Value);

static class H
{
    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_renderedState")]
    internal static extern ref Dictionary<(GlobalElementId, Type), object?> RenderedState(Window window);

    public static void NotifyAndDrain<T>(this TestAppContext cx, Entity<T> entity) where T : class
    {
        entity.Notify(cx.App);
        cx.RunUntilParked();
    }

    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_rasters")]
    internal static extern ref Dictionary<RenderGlyphParams, int> Rasters(TextSystem text);

    // LineEntry is private, so inspect the frame dictionaries through their non-generic interface.
    public static int RetainedLines(TextSystem text)
    {
        const System.Reflection.BindingFlags flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
        int Count(string name) => ((System.Collections.IDictionary)typeof(TextSystem).GetField(name, flags)!.GetValue(text)!).Count;
        return Count("_current") + Count("_previous");
    }

    public static string CaptureError(Action action)
    {
        var previous = Console.Error;
        using var output = new StringWriter();
        try { Console.SetError(output); action(); }
        finally { Console.SetError(previous); }
        return output.ToString();
    }

    // Each callback owns a fresh app. Keep the runner's synchronous-test rule on the inner callback too.
    public static void AppTest(this TestRegistry tests, string name, Action<TestAppContext> run) =>
        tests.AppTest(name, null, run);

    public static void AppTest(this TestRegistry tests, string name, Size? size, Action<TestAppContext> run) =>
        tests.AppTest(name, size, 1, run);

    public static void AppTest(this TestRegistry tests, string name, int seed, Action<TestAppContext> run) =>
        tests.AppTest(name, null, 1, run, seed);

    public static void AppTest(this TestRegistry tests, string name, Size? size, float scale, Action<TestAppContext> run, int? seed = null) =>
        tests.Test(name, () =>
        {
            RequireSynchronous(run);
            using var cx = TestAppContext.New(size, scale, seed);
            run(cx);
        });

    public static void AppProperty<T>(this TestRegistry tests, string name, Func<Gen, T> generate,
        Action<T, TestAppContext> check, int cases = Prop.DefaultCases, Size? size = null, int? seed = null) =>
        tests.Test(name, () =>
        {
            RequireSynchronous(check);
            Prop.ForAll(generate, input =>
            {
                using var cx = TestAppContext.New(size, seed: seed);
                check(input, cx);
            }, cases);
        });

    static void RequireSynchronous(Delegate run)
    {
        foreach (var callback in run.GetInvocationList())
            if (callback.Method.IsDefined(typeof(AsyncStateMachineAttribute), inherit: false))
                throw new AssertionException("App tests must run synchronously.");
    }

    public static TestAppContext Window(out WindowHandle<FnView> handle,
        Func<FnView, Window, Context<FnView>, IIntoElement> render, float w = 400, float h = 300, float scale = 1)
    {
        var cx = TestAppContext.New(new Size(w, h), scale);
        handle = cx.OpenWindow((win, app) => app.New(() => new FnView(render)));
        return cx;
    }

    // Preserve both Update overloads so value-returning callbacks still run through Batch<T>.
    public static void UpdateAndDrain(this TestAppContext cx, Action<App> update)
    {
        cx.Update(update);
        cx.RunUntilParked();
    }

    public static void UpdateAndDrain<T>(this TestAppContext cx, Func<App, T> update)
    {
        cx.Update(update);
        cx.RunUntilParked();
    }

    public static void RefreshAndDrain(this TestAppContext cx, Window window)
    {
        window.Refresh();
        cx.RunUntilParked();
    }

    public static void RepaintAndDrain(this TestAppContext cx, Window window)
    {
        window.RefreshPaint();
        cx.RunUntilParked();
    }

    public static void ForceCollection()
    {
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
    }

    // Direct children of the first Div below the root view.
    public static List<Bounds> ChildBounds(Func<Div> build, Size? viewport = null)
    {
        using var cx = Window(out var h, (_, _, _) => build(), viewport?.Width ?? 600, viewport?.Height ?? 400);
        var inspector = new RecordingInspector(true);
        h.Window.Inspector = inspector;
        cx.RefreshAndDrain(h.Window);
        var nodes = inspector.Frames[^1].Nodes;
        var root = nodes.First(n => n.ElementType == "Div");
        return nodes.Where(n => n.Parent == root.Index).Select(n => n.Bounds).ToList();
    }

    public static Quad[] Quads(Scene s) => s.Quads.AsSpan().ToArray();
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

sealed class FailingInspector(Exception failure) : IWindowInspector
{
    public bool CaptureNodes => false;
    public void OnFrame(Window window, FrameReport report) => throw failure;
}

sealed class OwnedPromptView(FocusHandle focus) : IRender<OwnedPromptView>, IEventEmitter<PromptResponse>
{
    public IIntoElement Render(Window window, Context<OwnedPromptView> cx) => Ui.Div().TrackFocus(focus);
}
