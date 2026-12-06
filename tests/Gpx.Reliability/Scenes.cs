namespace Gpx.Reliability;

static class Scenes
{
    public static Bounds Everything => new(-1e6f, -1e6f, 2e6f, 2e6f);

    public static Quad Quad(Bounds b, Rgba color, float radius = 0) => new()
    {
        Bounds = b, ContentMask = Everything, Background = Background.Solid(color), CornerRadii = Corners.All(radius),
        BorderWidths = Edges.All(1), BorderColor = Rgba.Black,
    };

    /// <summary>A small scene with quads, a shadow and a surface sprite slot; i varies colors and positions.</summary>
    public static Scene Make(int w, int h, int i, float scale = 1)
    {
        var s = new Scene { ViewportSize = new IntSize(w, h), ClearColor = Rgba.White, ScaleFactor = scale };
        for (int k = 0; k < 12; k++)
            s.Insert(Quad(new Bounds((k * 17 + i) % Math.Max(1, w - 20), (k * 11) % Math.Max(1, h - 20), 18, 14), new Rgba((k + i) % 5 / 4f, 0.3f, 0.7f, 1), radius: 3));
        s.Insert(new Shadow { Bounds = new Bounds(4, 4, 24, 24), BlurRadius = 6, ContentMask = Everything, Color = new Rgba(0, 0, 0, 0.4f) });
        return s;
    }

    public static byte[] Solid(int w, int h, byte r, byte g, byte b)
    {
        var px = new byte[w * h * 4];
        for (int i = 0; i < px.Length; i += 4) { px[i] = r; px[i + 1] = g; px[i + 2] = b; px[i + 3] = 255; }
        return px;
    }
}
