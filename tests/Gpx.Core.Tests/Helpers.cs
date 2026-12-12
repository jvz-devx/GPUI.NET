using Gpx.Headless;
using System.Runtime.CompilerServices;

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

    public static (TestAppContext Cx, WindowHandle<FnView> Handle) Window(Func<FnView, Window, Context<FnView>, IIntoElement> render, float w = 400, float h = 300, float scale = 1)
    {
        var cx = TestAppContext.New(new Size(w, h), scale);
        var handle = cx.OpenWindow((win, app) => app.New(() => new FnView(render)));
        return (cx, handle);
    }

    public static Quad[] Quads(Scene s) => s.Quads.AsSpan().ToArray();
}
