using System.Collections;
using System.Collections.ObjectModel;
using Gpx.Headless;

namespace Gpx.Testing.Tests;

// Property tests for bugs fixed in the headless platform and the UI test driver.
static class RegressTestingTests
{
    public static void Register(TestRegistry t)
    {
        t.Group("regress/headless", t =>
        {
            // 553234d
            t.Test("timer chains fire at their own deadlines in deadline order however the clock advance is split", () =>
                Prop.ForAll(g => (Chains: g.List(1, 5, g => g.List(1, 4, g => g.Int(0, 40))), Steps: g.List(1, 5, g => g.Int(0, 60))), c =>
                {
                    var d = new HeadlessDispatcher();
                    var fired = new List<(TimeSpan Due, TimeSpan Seen)>();
                    var expected = new List<TimeSpan>();
                    TimeSpan total = TimeSpan.FromMilliseconds(c.Steps.Sum());
                    foreach (var chain in c.Chains)
                    {
                        TimeSpan due = TimeSpan.Zero;
                        foreach (int ms in chain) { due += TimeSpan.FromMilliseconds(ms); if (due <= total) expected.Add(due); }
                        void Arm(int i, TimeSpan at)
                        {
                            if (i == chain.Count) return;
                            var next = at + TimeSpan.FromMilliseconds(chain[i]);
                            d.DispatchAfter(TimeSpan.FromMilliseconds(chain[i]), () => { fired.Add((next, d.Now)); Arm(i + 1, next); });
                        }
                        Arm(0, TimeSpan.Zero);
                    }
                    foreach (int ms in c.Steps) d.AdvanceClock(TimeSpan.FromMilliseconds(ms));
                    foreach (var (due, seen) in fired) Assert.Equal(due, seen, "a timer callback sees the clock at its own deadline");
                    for (int i = 1; i < fired.Count; i++) Assert.True(fired[i - 1].Due <= fired[i].Due, "timers fire in deadline order");
                    Assert.SequenceEqual(expected.Order(), fired.Select(f => f.Due).Order(), "exactly the timers due by the target fire");
                    Assert.Equal(total, d.Now, "the clock ends at the target");
                    Assert.Throws<ArgumentOutOfRangeException>(() => d.AdvanceClock(TimeSpan.FromTicks(-1)));
                    Assert.Equal(total, d.Now, "a negative advance changes nothing");
                }));

            // 9cddd45
            t.Test("DispatchAfter rejects a delay past the common maximum after any clock advance and arms nothing", () =>
                Prop.ForAll(g => (Prior: g.Int(0, 1_000_000), Over: g.Int(1, int.MaxValue), InRange: g.Int(0, 1000)), c =>
                {
                    var d = new HeadlessDispatcher();
                    d.AdvanceClock(TimeSpan.FromTicks(c.Prior));
                    var tooLong = DispatcherDelay.Maximum + TimeSpan.FromTicks(c.Over) * 1000;
                    foreach (var delay in new[] { tooLong, TimeSpan.MaxValue })
                    {
                        Assert.Throws<ArgumentOutOfRangeException>(() => d.DispatchAfter(delay, () => { }));
                        Assert.Equal(0, d.PendingTimers, "a rejected delay arms no timer");
                    }
                    bool ran = false;
                    var ok = TimeSpan.FromMilliseconds(c.InRange);
                    d.DispatchAfter(ok, () => ran = true);
                    if (ok > TimeSpan.Zero) { d.AdvanceClock(ok - TimeSpan.FromTicks(1)); Assert.False(ran, "not before its deadline"); }
                    d.AdvanceClock(ok > TimeSpan.Zero ? TimeSpan.FromTicks(1) : TimeSpan.Zero);
                    Assert.True(ran, "an in-range delay fires at its deadline");
                }));

            // 9508582
            t.Test("Quit runs every OnQuit callback once in order and ends quit, also when Run's start callback throws", () =>
                Prop.ForAll(g => (Throws: g.List(0, 5, g => g.Bool()), ViaRun: g.Bool()), c =>
                {
                    var p = new HeadlessPlatform();
                    var ran = new List<int>();
                    var errors = c.Throws.Select((_, i) => new InvalidOperationException("quit " + i)).ToList();
                    for (int i = 0; i < c.Throws.Count; i++)
                    {
                        int ix = i;
                        p.OnQuit(() => { ran.Add(ix); if (c.Throws[ix]) throw errors[ix]; });
                    }
                    var start = new FormatException("start");
                    Exception? thrown = null;
                    try { if (c.ViaRun) p.Run(() => throw start); else p.Quit(); }
                    catch (Exception e) { thrown = e; }
                    Assert.SequenceEqual(Enumerable.Range(0, c.Throws.Count), ran, "each callback ran once, in order");
                    Assert.True(p.IsQuit, "the platform is quit");
                    int first = c.Throws.IndexOf(true);
                    Exception? primary = c.ViaRun ? start : first >= 0 ? errors[first] : null;
                    Assert.True(ReferenceEquals(primary, thrown), $"the primary error propagates (got {thrown?.Message ?? "nothing"})");
                }));

            // cc6bb05
            t.Test("a Spawn fault surfaces as the original exception whether or not its Data is writable", () =>
                Prop.ForAll(g => (ReadOnly: g.Bool(), Delay: g.Int(0, 5)), c =>
                {
                    using var cx = TestAppContext.New(new Size(100, 100));
                    Exception failure = c.ReadOnly ? new ReadOnlyDataException() : new InvalidOperationException("spawned");
                    _ = cx.App.Spawn(async app =>
                    {
                        if (c.Delay > 0) await app.BackgroundExecutor.Timer(TimeSpan.FromMilliseconds(c.Delay));
                        else await Task.Yield();
                        throw failure;
                    });
                    Exception? thrown = null;
                    try { if (c.Delay > 0) cx.AdvanceClock(TimeSpan.FromMilliseconds(c.Delay)); else cx.RunUntilParked(); }
                    catch (Exception e) { thrown = e; }
                    Assert.True(ReferenceEquals(failure, thrown), $"the original fault surfaces (got {thrown?.GetType().Name ?? "nothing"})");
                }, cases: 40));

            // 2cb598f
            t.Test("the headless scene copy batches like the scene it copies", () =>
                Prop.ForAll(g => g.List(1, 4, g => g.Int(0, 60)), frames =>
                {
                    using var cx = TestAppContext.New(new Size(640, 400));
                    int cards = frames[0];
                    var (_, vcx) = cx.AddWindowView<Host>((w, c) => new Host { Body = (_, _, _) => Cards(cards) });
                    var window = vcx.Window;
                    foreach (int n in frames)
                    {
                        cards = n;
                        window.Refresh();
                        cx.RunUntilParked();
                        var copy = cx.PlatformWindow(window).LastScene!;
                        Assert.SequenceEqual(Batches(window.Scene), Batches(copy), $"{n} cards: copy batches");
                        Assert.SequenceEqual(Batches(window.Scene), Batches(copy.Clone()), $"{n} cards: clone of the copy batches");
                    }
                }, cases: 30));
        });

        t.Group("regress/session", t =>
        {
            // 273e566 (subsumes expect/ToBeAttached and Not.ToBeAttached reject duplicate matches without retrying)
            t.Test("ToBeAttached and its negation are strict: two or more matches fail at once without retrying", () =>
                Prop.ForAll(g => (Matches: g.Int(0, 4), Negate: g.Bool()), c =>
                {
                    using var rig = Rig.Open((host, _, _) =>
                    {
                        var root = V.Root(host);
                        for (int i = 0; i < c.Matches; i++) root.Child(V.Button(host, "b" + i, "Same", 10 + 90 * i, 10));
                        return root;
                    }, new UiTestOptions { TimeoutFrames = 2 });
                    var ui = rig.Ui;
                    var expect = ui.Expect(ui.GetByRole(AccessibilityRole.Button, "Same"));
                    if (c.Negate) expect = expect.Not;
                    int before = ui.RetryFrames;
                    bool pass = c.Negate ? c.Matches == 0 : c.Matches == 1;
                    if (pass) { expect.ToBeAttached(); return; }
                    var error = Assert.Throws<ExpectationFailedException>(expect.ToBeAttached);
                    if (c.Matches >= 2)
                    {
                        Assert.True(error.Message.Contains($"resolved to {c.Matches} elements", StringComparison.Ordinal), error.Message);
                        Assert.Equal(before, ui.RetryFrames, "a strict failure does not retry");
                    }
                }, cases: 60));

            // f2e4c84
            t.Test("a locator from another session is rejected by every operation before drawing or marking anything", () =>
                Prop.ForAll(g => g.Int(0, 3), op =>
                {
                    using var a = Rig.Open((host, _, _) => V.Root(host).Child(V.Button(host, "x", "X", 10, 10)));
                    using var b = Rig.Open((host, _, _) => V.Root(host).Child(V.Button(host, "x", "X", 10, 10)));
                    var foreign = b.Ui.GetByRole(AccessibilityRole.Button, "X");
                    var own = a.Ui.GetByRole(AccessibilityRole.Button, "X");
                    long framesA = a.Ui.FramesDrawn, framesB = b.Ui.FramesDrawn;
                    Action act = op switch
                    {
                        0 => () => a.Ui.Expect(foreign),
                        1 => () => a.Ui.MarkSecure(foreign),
                        2 => () => own.Filter(has: foreign),
                        _ => () => own.Filter(hasNot: foreign),
                    };
                    Assert.Throws<ArgumentException>(act);
                    Assert.Equal(framesA, a.Ui.FramesDrawn, "no frame drawn in the session");
                    Assert.Equal(framesB, b.Ui.FramesDrawn, "no frame drawn in the other session");
                    var bFrame = b.Ui.Frame();
                    Assert.False(bFrame.Nodes.Any(n => b.Ui.IsSecure(n) && n.Role == AccessibilityRole.Button), "nothing was marked secure");
                }, cases: 24));

            // 6b86a5d
            t.Test("every operation on a disposed session or context throws ObjectDisposedException and runs nothing", () =>
                Prop.ForAll(g => (Op: g.Int(0, 7), DisposeContext: g.Bool()), c =>
                {
                    var rig = Rig.Open((host, _, _) => V.Root(host).Child(V.Button(host, "x", "X", 10, 10)));
                    var ui = rig.Ui; var cx = rig.Cx;
                    var button = ui.GetByRole(AccessibilityRole.Button, "X");
                    long frames = ui.FramesDrawn; var host = rig.H; int retries = ui.RetryFrames, clicks = host.Clicks;
                    bool ranUpdate = false;
                    ui.Dispose();
                    if (c.DisposeContext) cx.Dispose();
                    Action act = (c.Op, c.DisposeContext) switch
                    {
                        (0, false) => () => button.Click(),
                        (1, false) => () => ui.Expect(button).ToBeVisible(),
                        (2, false) => () => ui.Frame(),
                        (3, false) => () => ui.AdvanceClock(TimeSpan.FromMilliseconds(1)),
                        (4, false) => () => ui.Run(() => ranUpdate = true),
                        (5, false) => () => ui.GetByRole(AccessibilityRole.Button, "X"),
                        (6, false) => () => button.Filter(hasText: "X"),
                        (_, false) => () => ui.MarkSecure(button),
                        (0, true) => () => cx.Update(_ => ranUpdate = true),
                        (1, true) => () => cx.RunUntilParked(),
                        (2, true) => () => cx.AdvanceClock(TimeSpan.FromMilliseconds(1)),
                        (3, true) => () => cx.SimulateClick(new Point(20, 20)),
                        (4, true) => () => cx.Draw(),
                        (5, true) => () => cx.PlatformWindow(),
                        (6, true) => () => cx.SimulateKeystrokes("a"),
                        _ => () => cx.FailOnSpawnFault = false,
                    };
                    Assert.Throws<ObjectDisposedException>(act);
                    Assert.False(ranUpdate, "no callback ran");
                    Assert.Equal(clicks, host.Clicks, "no input reached the app");
                    if (!c.DisposeContext) { Assert.Equal(frames, ui.FramesDrawn); Assert.Equal(retries, ui.RetryFrames); }
                    if (!c.DisposeContext) cx.Dispose();
                }, cases: 64));

            // dcdc857 (failure.txt keeps stacks and inner exceptions, and hides app messages after secure input)
            t.Test("failure text keeps every exception type and stack and hides app messages after secure input", () =>
                Prop.ForAll(g => (Depth: g.Int(0, 3), Aggregate: g.Bool(), Secure: g.Bool(), Secret: "s3cr3t-" + g.String(1, 6, "abcdef")), c =>
                {
                    var failure = Throw(c.Depth, c.Aggregate, c.Secret);
                    string text = Artifacts.FailureText(failure, c.Secure);
                    var all = Flatten(failure).ToList();
                    foreach (var e in all) Assert.True(text.Contains(e.GetType().FullName!, StringComparison.Ordinal), $"type {e.GetType().Name} named: {text}");
                    Assert.True(text.Contains("   at ", StringComparison.Ordinal), "the stack is kept");
                    if (c.Secure) Assert.False(text.Contains(c.Secret, StringComparison.Ordinal), "no app message after secure input: " + text);
                    else foreach (var e in all) Assert.True(text.Contains(e.Message, StringComparison.Ordinal), $"message of {e.GetType().Name} kept");
                }));

            // dcdc857 (secure input that throws partway is still redacted)
            t.Test("input to a secure field that throws partway is redacted and suppresses the capture", () =>
                Prop.ForAll(g => (Secret: "Ж" + g.String(2, 8, "ÄÖÜЖ漢"), Cut: g.Int(2, 10)), c =>
                {
                    var root = Path.Combine(Path.GetTempPath(), "gpx-regress-secure-" + Guid.NewGuid().ToString("N"));
                    try
                    {
                        using var rig = Rig.Open((host, _, _) => V.Root(host).Child(LocatorTests.Field(host, "pw", 10, 10)),
                            new UiTestOptions { ArtifactsDirectory = root }, init: (host, _, context) => LocatorTests.Input(host, context, "pw", "Password"));
                        var ui = rig.Ui;
                        var field = ui.GetByLabel("Password");
                        string typed = c.Secret[..Math.Min(c.Cut, c.Secret.Length)];
                        var error = Assert.Throws<UiTestFailedException>(() => ui.Run(() =>
                        {
                            field.Click();
                            var frame = ui.Frame();
                            var node = frame.Nodes[field.Resolve(frame)[0]];
                            ui.Input(node, () => { if (typed.Length > 0) ui.Driver.TypeText(typed); throw new InvalidOperationException("send failed"); });
                        }));
                        var dir = Assert.NotNull(error.ArtifactsDirectory);
                        Assert.False(File.Exists(Path.Combine(dir, "capture.png")), "no capture after secure input");
                        Assert.True(File.Exists(Path.Combine(dir, "capture-skipped.txt")), "the skipped capture is explained");
                        foreach (var f in Directory.GetFiles(dir, "*.txt"))
                            Assert.False(File.ReadAllText(f).AsSpan().IndexOfAny(typed) >= 0, $"{Path.GetFileName(f)} holds no typed secret character");
                        foreach (var f in Directory.GetFiles(dir, "*.json"))
                        {
                            using var doc = System.Text.Json.JsonDocument.Parse(File.ReadAllText(f));
                            Assert.False(Strings(doc.RootElement).Any(v => v.AsSpan().IndexOfAny(typed) >= 0), $"{Path.GetFileName(f)} holds no typed secret character");
                        }
                    }
                    finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
                }, cases: 24));

            // 22d6b1e
            t.Test("failure.txt names the same unfinished spawn count as the failure message, also when spawns finish while artifacts are written", () =>
                Prop.ForAll(g => (Finishing: g.Int(0, 3), Stuck: g.Int(0, 3)), c =>
                {
                    var root = Path.Combine(Path.GetTempPath(), "gpx-regress-spawns-" + Guid.NewGuid().ToString("N"));
                    var never = new TaskCompletionSource();
                    try
                    {
                        using var rig = Rig.Open((_, _, _) => Ui.Empty(), new UiTestOptions { ArtifactsDirectory = root });
                        var error = Assert.Throws<UiTestFailedException>(() => rig.Ui.Run(() =>
                        {
                            for (int i = 0; i < c.Finishing; i++) _ = rig.Cx.App.Spawn(async _ => await Task.Yield());
                            for (int i = 0; i < c.Stuck; i++) _ = rig.Cx.App.Spawn(async _ => await never.Task);
                            throw new ExpectationFailedException("expected failure");
                        }));
                        int count = c.Finishing + c.Stuck;
                        string hint = count == 0 ? "" : $"{count} unfinished spawned task";
                        string artifact = File.ReadAllText(Path.Combine(Assert.NotNull(error.ArtifactsDirectory), "failure.txt"));
                        Assert.Equal(count > 0, error.Message.Contains(hint == "" ? "unfinished spawned" : hint, StringComparison.Ordinal), "message: " + error.Message);
                        Assert.Equal(count > 0, artifact.Contains(hint == "" ? "unfinished spawned" : hint, StringComparison.Ordinal), "failure.txt: " + artifact);
                        rig.Cx.Quit();
                    }
                    finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
                }, cases: 32));
        });
    }

    sealed class ReadOnlyDataException() : Exception("spawned with read-only data")
    {
        static readonly IDictionary s_data = new ReadOnlyDictionary<object, object>(new Dictionary<object, object>());
        public override IDictionary Data => s_data;
    }

    static IIntoElement Cards(int count)
    {
        var root = Ui.Div().Flex().FlexWrap().SizeFull().Bg(Rgba.White);
        for (int i = 0; i < count; i++)
            root.Child(Ui.Div().W(Length.Px(60)).H(Length.Px(22)).Bg(new Rgba(0.9f, 0.9f, 0.95f, 1)).Border1().BorderColor(Rgba.Black).Child("c" + i));
        return root;
    }

    static List<(PrimitiveKind, int)> Batches(Scene scene) => [.. scene.Batches().Select(b => (b.Kind, b.Count))];

    static Exception Throw(int depth, bool aggregate, string secret)
    {
        try { Level(depth, aggregate, secret); }
        catch (Exception e) { return e; }
        throw new InvalidOperationException("unreachable");
    }

    static void Level(int depth, bool aggregate, string secret)
    {
        if (depth == 0) throw new FormatException("leaf " + secret);
        try { Level(depth - 1, aggregate, secret); }
        catch (Exception inner)
        {
            if (aggregate && depth == 1) throw new AggregateException("many " + secret, inner, new ArgumentException("other " + secret));
            throw new InvalidOperationException("level " + depth + " " + secret, inner);
        }
    }

    static IEnumerable<string> Strings(System.Text.Json.JsonElement e) => e.ValueKind switch
    {
        System.Text.Json.JsonValueKind.String => [e.GetString()!],
        System.Text.Json.JsonValueKind.Array => e.EnumerateArray().SelectMany(Strings),
        System.Text.Json.JsonValueKind.Object => e.EnumerateObject().SelectMany(p => Strings(p.Value).Append(p.Name)),
        _ => [],
    };

    static IEnumerable<Exception> Flatten(Exception e)
    {
        yield return e;
        var inners = e is AggregateException a ? a.InnerExceptions : e.InnerException is { } i ? [i] : (IEnumerable<Exception>)[];
        foreach (var inner in inners) foreach (var x in Flatten(inner)) yield return x;
    }
}
