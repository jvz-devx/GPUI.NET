using Gpx;
using Gpx.ComponentKit;
using Gpx.ComponentKit.Base;
using Gpx.Components;
using Gpx.Headless;

namespace Gpx.ComponentKit.Tests;

sealed class KitView(Func<Window, Context<KitView>, IIntoElement> render) : IRender<KitView>
{
    public Func<Window, Context<KitView>, IIntoElement> RenderFn = render;
    public IIntoElement Render(Window window, Context<KitView> cx) => RenderFn(window, cx);
}

static class H
{
    /// <summary>Opens a headless window whose root view renders Kit.Root(body).</summary>
    public static TestAppContext Open(Func<Window, App, IIntoElement> body, Size? size = null, bool root = true)
    {
        TextInput.DefaultBlinkInterval = null;
        var cx = TestAppContext.New(size ?? new Size(640, 480));
        KitClock.Source = () => cx.Dispatcher.Now;
        cx.OpenWindow(() => new KitView((w, c) => root ? Kit.Root(body(w, c)) : body(w, c)));
        cx.SimulateWindowActivation(true);
        return cx;
    }

    public static Point Center(KitAnchor a) => B(a).Center;
    public static Bounds B(KitAnchor a) => a.Bounds ?? throw new Gpx.Testing.AssertionException("anchor not laid out");

    public static KitWindowState WinState(TestAppContext cx) => KitWindowState.Last(cx.Window!)!;
    public static bool HasOverlay(TestAppContext cx, string key) => WinState(cx).Overlays.Any(o => o.Key.Equals(new ElementId(key)));
    public static OverlayRequest Overlay(TestAppContext cx, string key) => WinState(cx).Overlays.First(o => o.Key.Equals(new ElementId(key)));

    public static List<Quad> Quads(TestAppContext cx)
    {
        var s = cx.Scene()!; var list = new List<Quad>();
        for (int i = 0; i < s.Quads.Count; i++) list.Add(s.Quads[i]);
        return list;
    }

    public static List<Shadow> Shadows(TestAppContext cx)
    {
        var s = cx.Scene()!; var list = new List<Shadow>();
        for (int i = 0; i < s.Shadows.Count; i++) list.Add(s.Shadows[i]);
        return list;
    }

    public static bool Near(Rgba a, Rgba b, float eps = 0.02f) => MathF.Abs(a.R - b.R) <= eps && MathF.Abs(a.G - b.G) <= eps && MathF.Abs(a.B - b.B) <= eps && MathF.Abs(a.A - b.A) <= eps;

    /// <summary>Pixel of the CPU raster of the last frame at logical point p.</summary>
    public static Rgba Pixel(TestAppContext cx, Point p)
    {
        var img = cx.Capture()!;
        float s = cx.Window!.ScaleFactor;
        return img.GetPixel((int)(p.X * s), (int)(p.Y * s));
    }
}
