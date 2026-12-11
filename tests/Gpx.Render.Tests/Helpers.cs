using System.Runtime.InteropServices;
using Gpx.Platform.Mac;
using Gpx.Testing;

namespace Gpx.Render.Tests;

static partial class H
{
    /// <summary>True inside a virtual machine (sysctl kern.hv_vmm_present = 1), such as a GitHub-hosted macOS runner. Its GPU is
    /// Apple's paravirtual Metal device, not Apple-silicon hardware.</summary>
    public static bool IsVirtualMachine { get; } = ReadHvVmmPresent() == 1;

    static unsafe int ReadHvVmmPresent()
    {
        int value = 0; nint length = sizeof(int);
        return sysctlbyname("kern.hv_vmm_present", &value, &length, 0, 0) == 0 ? value : 0;
    }

    [LibraryImport("/usr/lib/libSystem.dylib", StringMarshalling = StringMarshalling.Utf8)]
    private static unsafe partial int sysctlbyname(string name, int* oldp, nint* oldlenp, nint newp, nint newlen);

    /// <summary>Makes this process a darwin background process (setpriority PRIO_DARWIN_PROCESS, PRIO_DARWIN_BG), as `taskpolicy -b`
    /// does and as GitHub's macOS runners start jobs: the kernel then coalesces ordinary timers by up to ~100 ms. Child processes only.</summary>
    public static int EnterDarwinBackground() => setpriority(4 /* PRIO_DARWIN_PROCESS */, 0, 0x1000 /* PRIO_DARWIN_BG */);

    [LibraryImport("/usr/lib/libSystem.dylib")]
    private static partial int setpriority(int which, uint who, int prio);

    static OffscreenRenderer? s_renderer;
    static MacTextSystem? s_text;
    public static OffscreenRenderer Renderer => s_renderer ??= new OffscreenRenderer();
    public static MacTextSystem Text => s_text ??= new MacTextSystem();
    public static string? DumpDir = Environment.GetEnvironmentVariable("GPX_RENDER_DUMP");

    public static Scene NewScene(int w, int h, Rgba? clear = null, float scale = 1)
    {
        var s = new Scene { ViewportSize = new IntSize(w, h), ClearColor = clear ?? Rgba.White, ScaleFactor = scale };
        return s;
    }

    public static Bounds Everything => new(-1e6f, -1e6f, 2e6f, 2e6f);

    public static Quad Quad(Bounds b, Rgba color, float radius = 0, Bounds? mask = null, float border = 0, Rgba? borderColor = null)
        => new()
        {
            Bounds = b, ContentMask = mask ?? Everything, Background = Background.Solid(color),
            CornerRadii = Corners.All(radius), BorderWidths = Edges.All(border), BorderColor = borderColor ?? Rgba.Transparent,
        };

    public static RgbaImage Metal(Scene s, string? name = null)
    {
        var img = Renderer.RenderMetal(s);
        Dump(img, name, "metal");
        return img;
    }

    public static RgbaImage Cg(Scene s, string? name = null)
    {
        var img = Renderer.RenderCoreGraphics(s);
        Dump(img, name, "cg");
        return img;
    }

    public static void Dump(RgbaImage img, string? name, string suffix)
    {
        if (DumpDir is null || name is null) return;
        Directory.CreateDirectory(DumpDir);
        ImageFiles.WritePng(Path.Combine(DumpDir, $"{name.Replace('/', '_')}-{suffix}.png"), img);
    }

    public static (int R, int G, int B, int A) Px(RgbaImage img, int x, int y)
    {
        int i = (y * img.Width + x) * 4;
        var p = img.Pixels;
        return (p[i], p[i + 1], p[i + 2], p[i + 3]);
    }

    public static void Color(RgbaImage img, int x, int y, int r, int g, int b, int a = 255, int tol = 2, string? what = null)
    {
        var p = Px(img, x, y);
        if (Math.Abs(p.R - r) > tol || Math.Abs(p.G - g) > tol || Math.Abs(p.B - b) > tol || Math.Abs(p.A - a) > tol)
            Assert.Fail($"{what ?? "pixel"} at ({x},{y}): expected rgba({r},{g},{b},{a}) ±{tol} but got rgba({p.R},{p.G},{p.B},{p.A})");
    }

    /// <summary>Mean absolute channel difference and fraction of pixels whose max channel diff exceeds threshold.</summary>
    public static (double Mean, double FractionOver) Diff(RgbaImage a, RgbaImage b, int threshold)
    {
        Assert.Equal(a.Width, b.Width); Assert.Equal(a.Height, b.Height);
        long sum = 0; int over = 0;
        for (int i = 0; i < a.Pixels.Length; i += 4)
        {
            int m = 0;
            for (int c = 0; c < 4; c++) { int d = Math.Abs(a.Pixels[i + c] - b.Pixels[i + c]); sum += d; m = Math.Max(m, d); }
            if (m > threshold) over++;
        }
        return (sum / (double)a.Pixels.Length, over / (double)(a.Width * a.Height));
    }

    /// <summary>Pumps the shared platform until the window's occlusion state and notification count have not changed for 300 ms
    /// (at most 3 s). Returns what it saw, for assertion messages.</summary>
    public static string SettleOcclusion(MacWindow w)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var last = w.Occlusion; var steadySince = sw.Elapsed; int changes = 0;
        while (sw.Elapsed - steadySince < TimeSpan.FromMilliseconds(300) && sw.Elapsed < TimeSpan.FromSeconds(3))
        {
            WindowTests.P.PumpEvents(0.02);
            var now = w.Occlusion;
            if (now != last) { last = now; steadySince = sw.Elapsed; changes++; }
        }
        return FormattableString.Invariant($"occlusion settled at {last} after {sw.Elapsed.TotalMilliseconds:F0} ms, {changes} change(s) seen");
    }

    /// <summary>The native window's DescribeChrome() key=value pairs.</summary>
    public static Dictionary<string, string> Chrome(MacWindow w) =>
        w.DescribeChrome().Split(';', StringSplitOptions.RemoveEmptyEntries).Select(kv => kv.Split('=', 2)).ToDictionary(p => p[0], p => p[1]);

    /// <summary>Disposes <paramref name="items"/> in order when the scope ends, like a try/finally.</summary>
    public static Teardown Disposing(params IDisposable[] items) => new(items, false);

    /// <summary>Like <see cref="Disposing"/>, then pumps the shared platform for 20 ms so AppKit releases the windows.</summary>
    public static Teardown Closing(params IDisposable[] items) => new(items, true);

    public sealed class Teardown(IDisposable[] items, bool pump) : IDisposable
    {
        public void Dispose()
        {
            foreach (var item in items) item.Dispose();
            if (pump) WindowTests.P.PumpEvents(0.02);
        }
    }

    /// <summary>Rasterizes a glyph through the real text system into the shared atlas (what the core Window does).</summary>
    public static (AtlasTile Tile, IntBounds Raster)? GlyphTile(FontId font, GlyphId glyph, float size, float scale, bool emoji)
    {
        var p = new RenderGlyphParams(font, glyph, size, 0, 0, scale, emoji);
        var rb = Text.GlyphRasterBounds(p);
        var kind = emoji ? AtlasTextureKind.Polychrome : AtlasTextureKind.Monochrome;
        var tile = Renderer.Atlas.GetOrInsertWith(new AtlasKey(kind, p), () =>
        {
            var px = Text.RasterizeGlyph(p, rb);
            return px is null ? null : (rb.Size, px);
        });
        return tile is { } t ? (t, rb) : null;
    }
}
