using Gpx.Headless;

namespace Gpx.HeadlessBench;

/// <summary>A root view whose body is a function. Tick is the frame counter a notify step bumps.</summary>
sealed class FnView(Func<FnView, Window, Context<FnView>, IIntoElement> render) : IRender<FnView>
{
    public int Tick;
    public IIntoElement Render(Window window, Context<FnView> cx) => render(this, window, cx);
}

/// <summary>
/// One headless app with one window: the stock deterministic text system, no display, frames drawn only when asked.
/// The three frame kinds every lane measures are here, with their delegates created once so a step allocates nothing itself.
/// </summary>
sealed class Stage : IDisposable
{
    readonly Action<App> _refresh, _refreshPaint, _notify;

    public TestAppContext Cx { get; }
    public Window Window { get; }
    public WindowHandle<FnView> Handle { get; }

    Stage(TestAppContext cx, WindowHandle<FnView> handle)
    {
        Cx = cx;
        Handle = handle;
        Window = handle.Window;
        var window = Window;
        var root = handle.RootView;
        _refresh = _ => window.Refresh();
        _refreshPaint = _ => window.RefreshPaint();
        _notify = app => root.Update(app, static (view, context) => { view.Tick++; context.Notify(); });
    }

    /// <summary>Dispatcher seed of every scenario's app. With a seed the headless dispatcher runs background work on the
    /// calling thread in a fixed order, so the time and the allocation columns cover all of a step's work. Without one that
    /// work goes to the thread pool, where neither column sees it.</summary>
    public const int Seed = 1;

    public static Stage Open(Size size, Func<FnView, Window, Context<FnView>, IIntoElement> render, float scale = 1)
    {
        var cx = TestAppContext.New(size, scale, Seed);
        try { return Open(cx, render); }
        catch { cx.Dispose(); throw; }
    }

    /// <summary>Opens the window on an existing context (when entities have to exist before the first render).</summary>
    public static Stage Open(TestAppContext cx, Func<FnView, Window, Context<FnView>, IIntoElement> render)
    {
        var handle = cx.OpenWindow(() => new FnView(render));
        cx.RunUntilParked();
        return new Stage(cx, handle);
    }

    /// <summary>Full frame: render, layout, prepaint, paint, present.</summary>
    public void Refresh() { Cx.Update(_refresh); Cx.RunUntilParked(); }
    /// <summary>Paint-only frame: the element tree and layout are reused.</summary>
    public void RefreshPaint() { Cx.Update(_refreshPaint); Cx.RunUntilParked(); }
    /// <summary>Root view notify: Tick goes up by one and the window redraws what depends on it.</summary>
    public void NotifyRoot() { Cx.Update(_notify); Cx.RunUntilParked(); }
    /// <summary>Runs an app update and pumps until idle.</summary>
    public void Update(Action<App> update) { Cx.Update(update); Cx.RunUntilParked(); }

    public Scene Scene => Cx.Scene(Window) ?? throw new InvalidOperationException("the window has not presented a frame");

    ulong _sceneHash, _pixelHash;
    string _counts = "";

    /// <summary>Checksum of the last presented frame: the scene's geometry and colours, then the pixels the CPU raster makes of it.
    /// The two halves are kept for <see cref="Detail"/>, so a mismatch report says whether the scene or only the raster differs.</summary>
    public ulong Checksum()
    {
        var scene = Scene;
        _counts = SceneHash.Counts(scene);
        _sceneHash = SceneHash.Of(scene);
        _pixelHash = PixelHash();
        var h = Fnv64.New();
        h.Add(_sceneHash);
        h.Add(_pixelHash);
        return h.Value;
    }

    public ulong PixelHash() =>
        Fnv64.Of(Cx.Capture(Window) ?? throw new InvalidOperationException("the window has not presented a frame"));

    public string AtlasCounters()
    {
        var atlas = Cx.PlatformWindow(Window).Atlas;
        return $"tiles={atlas.TileCount} builds={atlas.BuildCount}";
    }

    // Choose the delegate at setup, never inside a timed step.
    public ScenarioRun Frames(bool paintOnly, Func<string>? detail = null) =>
        Run(paintOnly ? RefreshPaint : Refresh, detail: detail);

    /// <summary>Primitive counts and the scene and pixel hashes of the frame <see cref="Checksum"/> last looked at.</summary>
    public string Detail()
    {
        if (_counts.Length == 0) Checksum();
        return $"{_counts} scene={_sceneHash:x16} px={_pixelHash:x16}";
    }

    /// <summary>Frames the platform window has drawn so far.</summary>
    public int Draws => Cx.PlatformWindow(Window).DrawCount;

    /// <summary>A run whose checksum is the presented frame after the canonical steps. Every step has to present a frame,
    /// or the row would time a no-op: the checksum throws if the canonical steps drew fewer frames than steps. The extra
    /// function hashes state the frame does not show (a caret index, a counter) into the checksum.
    /// A scenario whose steps change something picks canonicalSteps so that this frame differs from the one the window
    /// opened with. A build that skips the invalidation then shows the opening frame and fails the checksum.</summary>
    public ScenarioRun Run(Action step, int canonicalSteps = 2, Func<string>? detail = null, Action? cleanup = null, Func<ulong>? extra = null)
    {
        int draws = Draws;
        return new()
        {
            Step = step,
            CanonicalSteps = canonicalSteps,
            Checksum = () =>
            {
                Expect.AtLeast(Draws - draws, canonicalSteps, "frames drawn by the canonical steps");
                if (extra is null) return Checksum();
                var h = Fnv64.New();
                h.Add(extra());
                h.Add(Checksum());
                return h.Value;
            },
            Detail = detail is null ? Detail : () => detail() + " " + Detail(),
            Picture = () => Cx.Capture(Window),
            Cleanup = () => { try { cleanup?.Invoke(); } finally { Dispose(); } },
        };
    }

    public void Dispose() => Cx.Dispose();
}

/// <summary>Deterministic colours and strings shared by the suites.</summary>
static class Sample
{
    /// <summary>An opaque colour spread over the hue range by a multiplicative hash of the index.</summary>
    public static Rgba Color(int i) => Rgba.FromRgb((uint)i * 2654435761u & 0xffffffu);

    public static Rgba Color(int i, float alpha) => Color(i).WithAlpha(alpha);

    static readonly string[] Words =
        ["the", "quick", "brown", "fox", "jumps", "over", "lazy", "dog", "render", "glyph", "atlas", "layout", "virtual", "window", "paint", "frame"];

    /// <summary>About <paramref name="chars"/> characters of lowercase words chosen by a fixed LCG from the seed.</summary>
    public static string Latin(int seed, int chars)
    {
        var sb = new System.Text.StringBuilder(chars + 16);
        uint x = (uint)seed * 2654435761u + 1;
        while (sb.Length < chars)
        {
            x = x * 1664525 + 1013904223;
            sb.Append(Words[(x >> 16) % Words.Length]).Append(' ');
        }
        sb.Length = chars;
        return sb.ToString();
    }

    public static string[] Labels(string prefix, int count)
    {
        var labels = new string[count];
        for (int i = 0; i < count; i++) labels[i] = prefix + i.ToString(System.Globalization.CultureInfo.InvariantCulture);
        return labels;
    }
}
