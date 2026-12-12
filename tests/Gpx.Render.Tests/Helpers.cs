using System.Runtime.InteropServices;
using Gpx.Render.Tests;

namespace Gpx.TestShared;

static class WindowGroups
{
    public static void WindowGroup(this TestRegistry tests, string name, Action<TestRegistry> register) =>
        tests.Group(name, group =>
        {
            if (Environment.GetEnvironmentVariable("GPX_SKIP_WINDOW") == "1") group.Skip("all", "GPX_SKIP_WINDOW=1");
            else register(group);
        });
}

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
    public static OffscreenRenderer Renderer => s_renderer ??= new OffscreenRenderer();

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

    // Return the last capture on timeout so the caller can diagnose the actual pixels.
    public static RgbaImage CaptureUntil(MacWindow window, int attempts, Func<RgbaImage, bool> ready, string failure)
    {
        RgbaImage? image = null;
        for (int i = 0; i < attempts; i++)
        {
            WindowTests.P.PumpEvents(0.01);
            image = window.CaptureFrame();
            if (image is not null && ready(image)) break;
        }
        return image ?? throw new AssertionException(failure);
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

    public static (AtlasTile Tile, IntBounds Raster)? GlyphTile(FontId font, GlyphId glyph, float size, float scale, bool emoji)
        => GlyphTile(Renderer.Atlas, font, glyph, size, scale, emoji);
}
