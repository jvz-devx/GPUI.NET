using Gpx.Headless;
using Gpx.Testing;

namespace Gpx.Core.Tests;

// Property tests for suspects settled by R12-SUSPECTS (surface buffer sizes that do not fit in one array) and R13-SUSPECTS (the
// thread guard of FocusHandle.DispatchAction, RgbaImage's pixel array length, the window-tab model's thread guard, zero-length
// repeating animations, Anchored's local anchor switch, InteractiveText.OnClick validation, a throwing asset source under Svg).
static class RegressSuspectsCoreTests
{
    sealed record SuspectPing : IAction;

    static void RejectWorker(Action call, string api = "FocusHandle.DispatchAction")
    {
        var error = Task.Run(() => Assert.Throws<InvalidOperationException>(call)).GetAwaiter().GetResult();
        Assert.True(error.Message.Contains("not the main (UI) thread", StringComparison.Ordinal), error.Message);
        Assert.True(error.Message.Contains(api, StringComparison.Ordinal), error.Message);
    }

    // Everything SystemWindowTabController exposes: groups with titles, visibility, and the last-active pick of the other group.
    static string TabModel(SystemWindowTabController tabs, WindowId probe) =>
        string.Join(" | ", tabs.TabGroups.Select(g => string.Join(",", g.Select(t => $"{t.Handle.Id.Value}:{t.Title}"))))
        + $" visible={tabs.IsVisible} next={tabs.NextTabGroupWindow(probe)?.Id.Value}";

    sealed class ThrowingAssets : IAssetSource
    {
        public int Loads;
        public byte[]? Load(string path) { Loads++; throw new IOException("asset store offline: " + path); }
        public IReadOnlyList<string> List(string path) => [];
    }

    static readonly Rgba Marker = Rgba.FromRgb(0xC02030);

    // A side for an RgbaImage: negative, small, or 2^15..2^20, where Width * Height * 4 overflows int (2^15 squared times 4 wraps to 0).
    static int ImageSide(Gen g) => g.Int(0, 3) switch { 0 => g.Int(-3, -1), 1 => g.Int(0, 8), 2 => g.Int(1, 64), _ => 1 << g.Int(15, 20) };

    // A painted surface size whose RGBA byte count either is small or does not fit in an array while its int product wraps to a
    // negative or small value, so code that multiplies in int fails or allocates the wrong size instead of allocating gigabytes.
    static (int W, int H) SurfaceSize(Gen g)
    {
        int Side() => g.Int(0, 2) switch { 0 => g.Int(1, 64), 1 => g.Int(1, 2048), _ => g.Int(1, 1 << 20) };
        while (true)
        {
            int w = Side(), h = Side();
            long bytes = (long)w * h * 4;
            if (bytes <= 1 << 22 || bytes > Array.MaxLength && unchecked(w * h * 4) <= 1 << 22) return (w, h);
        }
    }

    static SurfaceSource Painted(TestAppContext cx, int w, int h)
    {
        var src = SurfaceSource.Create(cx.App);
        cx.OpenWindow(() => new FnView((v, win, c) => Ui.Div().Child(Ui.Surface(src).W(Length.Px(w)).H(Length.Px(h)))));
        cx.RunUntilParked();
        Assert.Equal(new IntSize(w, h), src.Size, "the surface was painted at its element size");
        return src;
    }

    public static void Register(TestRegistry t)
    {
        t.Group("regress/focus-dispatch-thread", t =>
        {
            // R13-SUSPECTS item 1: FocusHandle.DispatchAction went to Window.DispatchActionFrom without the UI-thread check that every
            // other Window entry point makes. A worker thread recorded the action and started the dispatch walk before a deeper guard
            // (App.PropagateEvent) threw, naming an API the caller never called.
            t.Test("FocusHandle.DispatchAction from a worker throws the thread guard and runs no listener; on the UI thread it dispatches", () =>
                Prop.ForAll(g => (Focused: g.Bool(), Calls: g.Int(1, 3)), c =>
                {
                    using var cx = TestAppContext.New();
                    var focus = cx.Update(app => app.FocusHandle());
                    int handled = 0;
                    var window = cx.OpenWindow(() => new FnView((_, _, _) => Ui.Div().Id("target").Size(10).TrackFocus(focus)
                        .OnAction<SuspectPing>((_, _, _) => handled++))).Window;
                    cx.RunUntilParked();
                    if (c.Focused) cx.Update(_ => focus.Focus(window));
                    var app = cx.App;
                    for (int i = 0; i < c.Calls; i++) RejectWorker(() => focus.DispatchAction(new SuspectPing(), window, app));
                    Assert.Equal(0, handled, "no listener ran for the rejected worker calls");
                    cx.Update(a => focus.DispatchAction(new SuspectPing(), window, a));
                    Assert.Equal(1, handled, "the same call on the UI thread reaches the listener");
                }, cases: 20));
        });

        t.Group("regress/rgba-image", t =>
        {
            // R13-SUSPECTS item 4: RgbaImage took any pixel array, and a short one failed later with IndexOutOfRangeException in
            // image tiling, GetPixel and the software raster, far from the code that made it.
            t.Test("an image needs a non-negative size and at least Width x Height x 4 pixel bytes, counted without int overflow", () =>
                Prop.ForAll(g =>
                {
                    int w = ImageSide(g), h = ImageSide(g);
                    long need = w >= 0 && h >= 0 ? 4L * w * h : 0;
                    int length = need <= 1 << 16 ? (int)Math.Max(0, need + g.Int(-5, 5)) : g.Int(0, 64);
                    return (W: w, H: h, Length: length, Null: g.Int(0, 9) == 0);
                }, c =>
                {
                    byte[]? pixels = c.Null ? null : new byte[c.Length];
                    if (c.W < 0 || c.H < 0)
                    {
                        var error = Assert.Throws<ArgumentOutOfRangeException>(() => new RgbaImage(c.W, c.H, pixels!));
                        Assert.True(error.ParamName is "Width" or "Height", error.Message);
                        return;
                    }
                    if (pixels is null)
                    {
                        Assert.Throws<ArgumentNullException>(() => new RgbaImage(c.W, c.H, pixels!));
                        return;
                    }
                    long need = 4L * c.W * c.H;
                    if (pixels.LongLength < need)
                    {
                        var error = Assert.Throws<ArgumentException>(() => new RgbaImage(c.W, c.H, pixels));
                        Assert.True(error.ParamName == "Pixels" && error.Message.Contains($"{c.W}x{c.H}", StringComparison.Ordinal)
                            && error.Message.Contains(need.ToString(System.Globalization.CultureInfo.InvariantCulture), StringComparison.Ordinal), error.Message);
                        return;
                    }
                    var image = new RgbaImage(c.W, c.H, pixels);
                    Assert.True(ReferenceEquals(pixels, image.Pixels) && image.Width == c.W && image.Height == c.H, "the image keeps its arguments");
                    if (c.W > 0 && c.H > 0) _ = image.GetPixel(c.W - 1, c.H - 1);
                    Assert.Equal(pixels.Length, image.ToPremultipliedBgra().Length);
                }, cases: 300));
        });

        t.Group("regress/window-tabs-thread", t =>
        {
            // R13-SUSPECTS items 8 and 9: the tab model's mutators had no thread check. UpdateLastActive changed state from any
            // thread; the others changed the record and then let Changed() set its queued flag before cx.Defer's thread check
            // threw, so the record was changed and no later change ever notified observers again.
            t.Test("a worker call to any tab-model mutator throws the thread guard, changes nothing, and later changes still notify", () =>
                Prop.ForAll(g => g.Int(0, 9), op =>
                {
                    using var cx = TestAppContext.New();
                    var a = cx.OpenWindow(() => new FnView((_, _, _) => Ui.Div())).Window;
                    var b = cx.OpenWindow(() => new FnView((_, _, _) => Ui.Div())).Window;
                    var c = cx.OpenWindow(() => new FnView((_, _, _) => Ui.Div())).Window;
                    cx.RunUntilParked();
                    var tabs = cx.App.SystemWindowTabs;
                    var ta = new SystemWindowTab("a", a.Handle);
                    var tb = new SystemWindowTab("b", b.Handle);
                    cx.Update(_ => tabs.SyncTabGroup([ta, tb]));   // a and b share a group; c is alone
                    cx.RunUntilParked();
                    int notified = 0;
                    using var sub = tabs.Observe(_ => notified++);
                    var before = TabModel(tabs, c.Id);
                    var (api, call) = op switch
                    {
                        0 => ("SetVisible", (Action)(() => tabs.SetVisible(!tabs.IsVisible))),
                        1 => ("UpdateLastActive", () => tabs.UpdateLastActive(b.Id)),
                        2 => ("UpdateTabPosition", () => tabs.UpdateTabPosition(b.Id, 0)),
                        3 => ("UpdateTabTitle", () => tabs.UpdateTabTitle(a.Id, "renamed")),
                        4 => ("AddTab", () => tabs.AddTab(c.Id, [ta, tb, new SystemWindowTab("c", c.Handle)])),
                        5 => ("SyncTabGroup", () => tabs.SyncTabGroup([tb, new SystemWindowTab("c", c.Handle)])),
                        6 => ("RemoveTab", () => tabs.RemoveTab(a.Id)),
                        7 => ("MoveTabToNewWindow", () => tabs.MoveTabToNewWindow(a.Id)),
                        8 => ("MergeAllWindows", () => tabs.MergeAllWindows(c.Id)),
                        _ => ("InitVisible", () => tabs.InitVisible(!tabs.IsVisible)),
                    };
                    RejectWorker(call, "SystemWindowTabController." + api);
                    Assert.Equal(before, TabModel(tabs, c.Id), api + " off the UI thread changed nothing");
                    cx.RunUntilParked();
                    Assert.Equal(0, notified, "no notification for the rejected call");
                    cx.Update(_ => tabs.UpdateTabTitle(a.Id, "on the UI thread"));
                    cx.RunUntilParked();
                    Assert.Equal(1, notified, "a change on the UI thread afterwards still notifies");
                }, cases: 40));
        });

        t.Group("regress/animation-zero-repeat", t =>
        {
            // R13-SUSPECTS item 10: a repeating animation of zero duration computed +Infinity % 1 = NaN, passed NaN to the easing
            // and the animator and requested a frame on every frame. Upstream debug-asserts that the eased value is finite.
            t.Test("a repeating animation needs a positive duration; a zero one-shot animation ends at once at 1", () =>
                Prop.ForAll(g => (Synced: g.Bool(), Chain: g.Bool(), Negative: g.Bool()), c =>
                {
                    var zero = new Animation(TimeSpan.Zero);
                    var error = Assert.Throws<InvalidOperationException>(() => _ = c.Synced ? zero.RepeatSynced() : zero.Repeat());
                    Assert.True(error.Message.Contains("Duration", StringComparison.Ordinal) && error.Message.Contains("Fix:", StringComparison.Ordinal), error.Message);
                    // A with expression skips the constructor and Repeat, so the element checks again.
                    var looping = new Animation(TimeSpan.FromSeconds(1)).Repeat();
                    var bad = c.Negative ? looping with { Oneshot = true, Duration = TimeSpan.FromSeconds(-1) } : looping with { Duration = TimeSpan.Zero };
                    Action wrap = c.Chain
                        ? () => Ui.Div().WithAnimations("a", [new Animation(TimeSpan.FromSeconds(1)), bad], (d, _, _) => d)
                        : () => Ui.Div().WithAnimation("a", bad, (d, _) => d);
                    var wrong = Assert.Throws<ArgumentException>(wrap);
                    Assert.True(wrong.Message.Contains("Duration", StringComparison.Ordinal), wrong.Message);

                    var values = new List<float>();
                    var (cx, h) = H.Window((_, _, _) => Ui.Div().Size(10).WithAnimation("once", zero, (d, v) => { values.Add(v); return d; }));
                    using (cx)
                    {
                        cx.RunUntilParked();
                        Assert.True(values.Count > 0 && values.TrueForAll(v => v == 1f), "a zero one-shot animation shows its end: " + string.Join(",", values));
                    }
                }, cases: 16));
        });

        t.Group("regress/anchored-local-switch", t =>
        {
            // R13-SUSPECTS item 11: when the default fit switched the anchor, Local mode placed the children at the local position
            // as if it were a window position, dropping the element's own origin. Upstream anchored.rs get_position_and_bounds
            // returns bounds.origin + position in Local mode, and the switch uses that point.
            t.Test("Local mode at a position inside an element at O places like Window mode at O + position, switched anchors included", () =>
                Prop.ForAll(g => (OX: g.Int(0, 300), OY: g.Int(0, 200), PX: g.Int(-40, 260), PY: g.Int(-40, 200), W: g.Int(10, 160), H: g.Int(10, 120),
                    Anchor: g.Pick(Enum.GetValues<Anchor>()), Offset: g.Bool() ? new Point(g.Int(-12, 12), g.Int(-12, 12)) : (Point?)null), c =>
                {
                    Point Placed(bool local)
                    {
                        var anchored = Ui.Anchored().Anchor(c.Anchor);
                        if (c.Offset is { } off) anchored.Offset(off);
                        if (local) anchored.PositionMode(AnchoredPositionMode.Local).Position(new Point(c.PX, c.PY));
                        else anchored.Position(new Point(c.OX + c.PX, c.OY + c.PY));
                        anchored.Child(Ui.Div().W(c.W).H(c.H).Bg(Marker));
                        var (cx, h) = H.Window((_, _, _) => Ui.Div().Size(400).Relative()
                            .Child(Ui.Div().Absolute().Left(c.OX).Top(c.OY).Size(1).Child(anchored)), 400, 300);
                        using (cx) return H.Quads(cx.Scene(h.Window)!).Single(q => q.Background.Color0 == Marker).Bounds.Origin;
                    }
                    Assert.Equal(Placed(local: false), Placed(local: true), "local placement matches the window placement at the same point");
                }, cases: 200));
        });

        t.Group("regress/interactive-text-ranges", t =>
        {
            // R13-SUSPECTS item 12: OnClick stored the ranges before checking them, so after the ArgumentOutOfRangeException the
            // element kept the invalid ranges with the old listener.
            t.Test("OnClick with a range outside the text throws and keeps the ranges and listener it had", () =>
                Prop.ForAll(g => (Start: g.Int(0, 20), Length: g.Int(1, 4), BadStart: g.Int(0, 20), Click: g.Int(0, 23)), c =>
                {
                    const string Text = "Read the docs or the FAQ";   // 24 headless glyphs of 8 px at the default 16 px
                    var clicked = new List<int>();
                    int end = Math.Min(Text.Length, c.Start + c.Length);
                    var (cx, h) = H.Window((_, _, _) =>
                    {
                        var text = Ui.InteractiveText("t", Ui.Text(Text)).OnClick([(c.Start, end)], (ix, _, _) => clicked.Add(ix));
                        Assert.Throws<ArgumentOutOfRangeException>(() => text.OnClick([(c.BadStart, c.BadStart + 1), (5, Text.Length + 3)], (ix, _, _) => clicked.Add(100 + ix)));
                        return text;
                    }, 400, 100);
                    using (cx)
                    {
                        cx.SimulateClick(new Point(c.Click * 8 + 4, 8));
                        cx.RunUntilParked();
                        bool inside = c.Click >= c.Start && c.Click < end;
                        Assert.SequenceEqual(inside ? new[] { 0 } : Array.Empty<int>(), clicked, $"click on character {c.Click} with range [{c.Start}, {end})");
                    }
                }, cases: 60));
        });

        t.Group("regress/svg-asset-error", t =>
        {
            // R13-SUSPECTS item 13: an exception from IAssetSource.Load escaped Svg's paint and failed the frame. Upstream svg.rs logs
            // the asset error (log_err) and paints the rest; a failed image load here is logged and remembered the same way.
            t.Test("a throwing asset source under Svg.Path is logged once and the rest of the frame paints", () =>
                Prop.ForAll(g => g.Int(1, 4), frames =>
                {
                    var assets = new ThrowingAssets();
                    var log = new StringWriter();
                    var stderr = Console.Error;
                    Console.SetError(log);
                    try
                    {
                        using var cx = TestAppContext.New(new Size(100, 100));
                        cx.Update(app => app.AssetSource = assets);
                        var handle = cx.OpenWindow(() => new FnView((_, _, _) => Ui.Div().Size(100)
                            .Child(Ui.Svg().Path("icons/broken.svg").Size(16).TextColor(Rgba.Black))
                            .Child(Ui.Div().Size(10).Bg(Marker))));
                        for (int i = 0; i < frames; i++) { cx.Update(_ => handle.Window.Refresh()); cx.RunUntilParked(); }
                        Assert.True(H.Quads(cx.Scene(handle.Window)!).Any(q => q.Background.Color0 == Marker), "the element after the svg painted");
                        Assert.Equal(1, assets.Loads, "the failure is remembered like a missing file");
                    }
                    finally { Console.SetError(stderr); }
                    var text = log.ToString();
                    Assert.True(text.Contains("icons/broken.svg", StringComparison.Ordinal) && text.Contains("asset store offline", StringComparison.Ordinal), text);
                }, cases: 8));
        });

        t.Group("regress/surface-size", t =>
        {
            // R12-SUSPECTS item 4: HeadlessNativeTarget sized its pixel array with an int product that wraps
            t.Test("a headless GPU target has a pixel array of its full size, or there is none and the reason says so", () =>
                Prop.ForAll(SurfaceSize, c =>
                {
                    using var cx = TestAppContext.New(new Size(100, 100), 1);
                    var src = Painted(cx, c.W, c.H);
                    var target = src.TryCreateNativeTarget(out var why);
                    if ((long)c.W * c.H * 4 <= Array.MaxLength)
                    {
                        var hn = Assert.NotNull(target as HeadlessNativeTarget, why ?? "a target");
                        Assert.Equal((long)c.W * c.H * 4, hn.Pixels.Length, "the target holds every pixel");
                    }
                    else
                    {
                        Assert.True(target is null, "no target for a size that does not fit in an array");
                        Assert.True(why is not null && why.Contains("could not create a GPU target", StringComparison.Ordinal), why ?? "no reason");
                    }
                }, cases: 100));

            // R12-SUSPECTS item 4 follow-up: SurfaceSource.TryBeginFrame sized its buffer with the same wrapping int product
            t.Test("TryBeginFrame hands out a frame of the full size, or none when that size does not fit in an array", () =>
                Prop.ForAll(SurfaceSize, c =>
                {
                    using var cx = TestAppContext.New(new Size(100, 100), 1);
                    var src = Painted(cx, c.W, c.H);
                    var frame = src.TryBeginFrame();
                    if ((long)c.W * c.H * 4 <= Array.MaxLength)
                    {
                        var f = Assert.NotNull(frame, "a frame");
                        Assert.Equal((long)c.W * c.H * 4, f.Pixels.Length, "the frame holds every pixel");
                        f.Cancel();
                    }
                    else
                    {
                        Assert.True(frame is null, "no frame for a size that does not fit in an array");
                        Assert.Equal(0, src.InFlight, "a refused frame takes no in-flight slot");
                    }
                }, cases: 100));
        });
    }
}
