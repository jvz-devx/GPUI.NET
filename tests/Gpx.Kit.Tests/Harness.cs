using System.Globalization;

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
        cx.OpenWindow(() => new KitView((w, c) => root ? Kit.Root(body(w, c)) : body(w, c)));
        cx.SimulateWindowActivation(true);
        return cx;
    }

    // Like an assistive client, enable collection and wait for the tree from the next frame.
    public static AccessibilityTree Ax(TestAppContext cx)
    {
        cx.Window!.AccessibilityActive = true;
        cx.RunUntilParked();
        return cx.Window.AccessibilityTree;
    }

    public static string? FocusedLabel(TestAppContext cx)
    {
        var tree = Ax(cx);
        return tree.Focused >= 0 ? tree.Nodes[tree.Focused].Label : null;
    }

    public static bool Act(TestAppContext cx, AccessibilityNode node, AccessibilityAction action = AccessibilityAction.Click)
    {
        bool handled = cx.Update(app => cx.Window!.PerformAccessibilityAction(node.Id, action, app));
        cx.RunUntilParked();
        return handled;
    }

    public delegate void KeyCheck<T>(string keys, T expected, string? message = null);

    public static KeyCheck<T> AfterKeys<T>(TestAppContext cx, Func<T> read) => (keys, expected, message) =>
    {
        cx.SimulateKeystrokes(keys);
        Assert.Equal(expected, read(), message ?? $"after {keys}");
    };

    public static void Refresh(TestAppContext cx)
    {
        cx.Update(_ => cx.Window!.Refresh());
        cx.RunUntilParked();
    }

    public static void Invariant(Action body) => WithCulture(CultureInfo.InvariantCulture, body);

    public static void WithCulture(CultureInfo culture, Action body)
    {
        var old = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = culture;
        try { body(); } finally { CultureInfo.CurrentCulture = old; }
    }

    public static Point Center(KitAnchor a) => B(a).Center;
    public static Bounds B(KitAnchor a) => a.Bounds ?? throw new Gpx.Testing.AssertionException("anchor not laid out");

    public static KitWindowState WinState(TestAppContext cx) => KitWindowState.Last(cx.Window!)!;
    public static bool HasOverlay(TestAppContext cx, string key) => WinState(cx).Overlays.Any(o => o.Key.Equals(new ElementId(key)));
    public static OverlayRequest Overlay(TestAppContext cx, string key) => WinState(cx).Overlays.First(o => o.Key.Equals(new ElementId(key)));

    public static List<Quad> Quads(TestAppContext cx) => [.. cx.Scene()!.Quads.AsSpan()];

    public static List<Shadow> Shadows(TestAppContext cx) => [.. cx.Scene()!.Shadows.AsSpan()];

    public static bool Near(Rgba a, Rgba b, float eps = 0.02f) => MathF.Abs(a.R - b.R) <= eps && MathF.Abs(a.G - b.G) <= eps && MathF.Abs(a.B - b.B) <= eps && MathF.Abs(a.A - b.A) <= eps;

    /// <summary>Pixel of the CPU raster of the last frame at logical point p.</summary>
    public static Rgba Pixel(TestAppContext cx, Point p)
    {
        var img = cx.Capture()!;
        float s = cx.Window!.ScaleFactor;
        return img.GetPixel((int)(p.X * s), (int)(p.Y * s));
    }
}
