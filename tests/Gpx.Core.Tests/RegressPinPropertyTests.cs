using Gpx.Headless;
using Gpx.Testing;

namespace Gpx.Core.Tests;

// Property tests that pin fixes R9-CORETESTS left open (R12-PIN). Each test names the fixing commit above it.
static class RegressPinPropertyTests
{
    public static void Register(TestRegistry tests)
    {
        // Any mix of full, paint-only, animation and next-frame demands, pumps and a close. IsDirty must say exactly whether
        // the next pump draws: true after any demand until a frame took it, false once drawn or closed.
        // fix 198a84f: IsDirty read only the full-frame flag, so a pending paint-only or animation frame reported clean
        tests.Test("regress/frame demand: IsDirty is true exactly while a demanded frame is still to be drawn", () =>
            Prop.ForAll(g => g.List(1, 10, g => g.Pick("refresh", "paint", "animation", "next-frame", "pump", "pump", "close")), ops =>
            {
                using var test = TestAppContext.New();
                var window = test.OpenWindow(() => new FnView((_, _, _) => Ui.Div().Size(10).Bg(Rgba.Black))).Window;
                var platform = test.PlatformWindow(window);
                test.RunUntilParked();
                Assert.False(window.IsDirty, "dirty after the first frame");
                bool pending = false;
                foreach (var op in ops)
                {
                    switch (op)
                    {
                        case "refresh": window.Refresh(); pending = !window.IsClosed; break;
                        case "paint": window.RefreshPaint(); pending = !window.IsClosed; break;
                        case "animation": window.RequestAnimationFrame(); pending = !window.IsClosed; break;
                        case "next-frame": window.OnNextFrame((_, _) => { }); pending = !window.IsClosed; break;
                        case "close": window.Close(); pending = false; break;
                        case "pump":
                            bool dirty = window.IsDirty;
                            int draws = platform.DrawCount;
                            test.RunUntilParked();
                            test.AdvanceClock(platform.FrameInterval);   // an animation frame comes one display interval later
                            Assert.Equal(dirty, platform.DrawCount > draws, $"IsDirty was {dirty} before a pump");
                            pending = false;
                            break;
                    }
                    Assert.Equal(pending, window.IsDirty, $"IsDirty after {op}");
                }
            }));

        // A uniform list of 20 px rows with unique text in a 200 px window, scrolled (paint-only frames) by runs of page jumps
        // and short row steps, with full frames mixed in. The shaped-line cache must hold at most two frames of rows after
        // every frame however long the run (about one case in 30 is 1,000 disjoint pages, then a one-row step), and a step of
        // k rows must shape only the rows neither the previous frame nor the last full frame showed, and reuse the rest.
        // fix e5dba76: paint-only frames never aged shaped lines, so a long paint-only scroll kept every row it showed
        tests.Test("regress/paint-only text: shaped lines stay within two frames of rows and a row step reshapes only new rows", () =>
        {
            int longRuns = 0;
            Prop.ForAll(g => g.Chance(0.03)
                ? [(Op: "jumps", Rows: Enumerable.Range(1, 1000).Select(page => page * 10).ToArray()), (Op: "step", Rows: new[] { 1 })]
                : g.List(1, 8, g => g.Pick("jumps", "step", "step", "refresh") switch
                {
                    "jumps" => (Op: "jumps", Rows: g.List(1, 60, g => g.Int(0, 99_990)).ToArray()),
                    "step" => (Op: "step", Rows: new[] { g.Pick(-5, -3, -1, 1, 2, 4, 5) }),
                    _ => (Op: "refresh", Rows: Array.Empty<int>()),
                }), ops =>
            {
                using var test = TestAppContext.New(new Size(300, 200));
                var scroll = new UniformListScrollHandle();
                var window = test.OpenWindow(() => new FnView((_, _, _) => Ui.UniformList("list", 100_000,
                    (range, _, _) => range.Select(row => Ui.Div().H(20).Child($"Unique row {row:D6}")))
                    .TrackScroll(scroll).SizeFull())).Window;
                var text = test.App.TextSystem;
                var current = typeof(TextSystem).GetField("_current", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!;
                var previous = typeof(TextSystem).GetField("_previous", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!;
                int Entries() => ((System.Collections.IDictionary)current.GetValue(text)!).Count + ((System.Collections.IDictionary)previous.GetValue(text)!).Count;
                int viewport = Entries();
                Assert.Equal(10, viewport, "rows shaped for the first frame");
                int top = 0, full = 0;
                long layouts = window.Diagnostics.LayoutPasses, paintOnly = window.Diagnostics.PaintOnlyFrames;
                void Show(int row)
                {
                    if (row == top) return;   // an unchanged offset draws nothing
                    top = row;
                    scroll.Offset = new Point(0, -row * 20);
                    test.RunUntilParked();
                    Assert.Equal(++paintOnly, window.Diagnostics.PaintOnlyFrames, "a scroll is one paint-only frame");
                    Assert.Equal(layouts, window.Diagnostics.LayoutPasses, "a scroll does not lay out");
                    Assert.True(Entries() <= 2 * viewport, $"retained {Entries()} shaped lines for a viewport of {viewport} rows");
                }
                foreach (var (op, rows) in ops)
                {
                    switch (op)
                    {
                        case "jumps": foreach (int row in rows) Show(row); break;
                        case "step":
                            int to = Math.Clamp(top + rows[0], 0, 99_990), moved = Math.Abs(to - top);
                            if (moved == 0) break;
                            long misses = text.CacheMisses, hits = text.CacheHits;
                            // Rows of the previous frame and of the last full frame (kept by the shape cache, with row 0, which a full
                            // frame measures) are not shaped again.
                            int from = top, fresh = Enumerable.Range(to, viewport).Count(row => row != 0 && (uint)(row - from) >= viewport && (uint)(row - full) >= viewport);
                            Show(to);
                            Assert.Equal((long)fresh, text.CacheMisses - misses, $"rows shaped for a step of {moved}");
                            Assert.True(text.CacheHits - hits >= viewport - moved, $"a step of {moved} reused {text.CacheHits - hits} rows");
                            break;
                        default:
                            window.Refresh();
                            test.RunUntilParked();
                            full = top;
                            layouts = window.Diagnostics.LayoutPasses;
                            paintOnly = window.Diagnostics.PaintOnlyFrames;
                            Assert.True(Entries() <= 2 * viewport, $"retained {Entries()} shaped lines after a full frame");
                            break;
                    }
                }
                if (ops[0].Rows.Length == 1000) longRuns++;
            }, cases: 40);
            if (Environment.GetEnvironmentVariable("GPX_PROP_SEED") is null) Assert.True(longRuns > 0, "no case ran the 1,000-page scroll");
        });

        // Two windows, each with up to four observers of one platform event (activation, move, resize, visibility, or an app
        // appearance change that both windows and the app observe), some throwing. Every observer of the event runs once, the
        // first failure (window order, then the app's) surfaces itself, and the others ride along as cleanup errors. An
        // activation still re-renders the window after a failing observer.
        // fix 4399ad0: a throwing window observer stopped the rest (and the activation frame); a throwing window appearance
        // observer stopped the other windows and the app's appearance observers
        tests.Test("regress/window observers: every observer of a platform event runs once and the first failure surfaces", () =>
            Prop.ForAll(g =>
            {
                var kind = g.Pick("activation", "move", "resize", "visibility", "appearance");
                var failing = Enumerable.Range(0, kind == "appearance" ? 3 : 1).Select(_ => g.List(0, 4, g => g.Chance(0.4))).ToList();
                if (failing.All(list => !list.Contains(true))) failing[0].Insert(g.Int(0, failing[0].Count), true);
                return (Kind: kind, Failing: failing);
            }, c =>
            {
                using var test = TestAppContext.New();
                int renders = 0;
                var windows = Enumerable.Range(0, 2).Select(_ => test.OpenWindow(() => new FnView((_, _, _) => { renders++; return Ui.Div().Size(10); })).Window).ToArray();
                test.RunUntilParked();
                var calls = c.Failing.Select(list => new int[list.Count]).ToList();
                var failures = new List<Exception>();
                for (int owner = 0; owner < c.Failing.Count; owner++)
                    for (int index = 0; index < c.Failing[owner].Count; index++)
                    {
                        int o = owner, i = index;
                        bool fails = c.Failing[o][i];
                        var failure = new InvalidOperationException($"observer {o}.{i}");
                        if (fails) failures.Add(failure);
                        void Run() { calls[o][i]++; if (fails) throw failure; }
                        if (o == 2) { test.App.ObserveAppearance(_ => Run()); continue; }
                        var window = windows[o];
                        switch (c.Kind)
                        {
                            case "activation": window.ObserveActivation((_, _) => Run()); break;
                            case "move": case "resize": window.ObserveBounds((_, _) => Run()); break;
                            case "visibility": window.ObserveWindowVisibility((_, _, _) => Run()); break;
                            default: window.ObserveAppearance((_, _) => Run()); break;
                        }
                    }
                var platform = test.PlatformWindow(windows[0]);
                int rendersBefore = renders;
                Exception? error = null;
                try
                {
                    switch (c.Kind)
                    {
                        case "activation": platform.SimulateActivation(!platform.IsActive); break;
                        case "move": platform.SimulateMove(new Point(37, 21)); break;
                        case "resize": platform.SimulateResize(new Size(333, 222), 1); break;
                        case "visibility": platform.SimulateVisibility(WindowVisibility.Hidden); break;
                        default: test.Platform.SimulateAppearanceChange(test.App.Appearance == WindowAppearance.Light ? WindowAppearance.Dark : WindowAppearance.Light); break;
                    }
                }
                catch (Exception thrown) { error = thrown; }
                for (int owner = 0; owner < calls.Count; owner++)
                    for (int index = 0; index < calls[owner].Length; index++)
                        Assert.Equal(1, calls[owner][index], $"{c.Kind} observer {owner}.{index} calls");
                Assert.True(ReferenceEquals(failures[0], error), $"{c.Kind}: expected {failures[0].Message}, got {error?.Message ?? "nothing"}");
                // A window's own failures travel on its first failure, which joins the app's list (cleanup errors nest).
                static IEnumerable<Exception> Kept(Exception e) => e.Data["Gpx.CleanupErrors"] is List<Exception> list ? list.SelectMany(x => Kept(x).Prepend(x)) : [];
                var kept = Kept(error!).ToList();
                for (int i = 1; i < failures.Count; i++)
                    Assert.True(kept.Contains(failures[i]), $"{c.Kind}: {failures[i].Message} was not kept as a cleanup error");
                test.RunUntilParked();
                if (c.Kind is "activation" or "resize" or "appearance") Assert.True(renders > rendersBefore, $"{c.Kind} did not re-render after a failing observer");
            }));

        // Nested updates whose innermost body notifies some entities and may then throw, with notify observers that may throw.
        // The notifications queued before the throw are still delivered, every observer of a notified entity runs once, and the
        // caller gets the body's own exception with the observer failures attached as cleanup errors; without a throw it gets the
        // observer failure (an AggregateException in run order for several).
        // fix dddf196 (update finish): an effect flush that threw after a failed update replaced the update's exception
        tests.Test("regress/update failure: a throwing update keeps its exception and still delivers what it notified", () =>
            Prop.ForAll(g =>
            {
                int entities = g.Int(1, 3);
                var observers = g.List(1, 5, g => (Entity: g.Int(0, entities - 1), Throws: g.Chance(0.4)));
                var notified = g.List(1, 4, g => g.Int(0, entities - 1));
                return (Entities: entities, Observers: observers, Notified: notified, Depth: g.Int(1, 3), Throws: g.Chance(0.6));
            }, c =>
            {
                using var test = TestAppContext.New();
                var models = Enumerable.Range(0, c.Entities).Select(_ => test.New(() => new Counter())).ToArray();
                var log = new List<int>();
                var failures = c.Observers.Select((_, i) => new InvalidOperationException($"observer {i}")).ToArray();
                for (int index = 0; index < c.Observers.Count; index++)
                {
                    int observer = index;
                    test.App.Observe(models[c.Observers[observer].Entity], (Action<Entity<Counter>, App>)((_, _) =>
                    {
                        log.Add(observer);
                        if (c.Observers[observer].Throws) throw failures[observer];
                    }));
                }
                var expected = new List<int>();
                foreach (int entity in c.Notified.Distinct())
                    for (int observer = 0; observer < c.Observers.Count; observer++)
                        if (c.Observers[observer].Entity == entity) expected.Add(observer);
                var raised = expected.Where(observer => c.Observers[observer].Throws).Select(observer => (Exception)failures[observer]).ToList();
                var bodyError = new InvalidOperationException("update body failed");
                var holders = Enumerable.Range(0, c.Depth - 1).Select(_ => test.New(() => new Counter())).ToArray();
                void Nest(App app, int depth)
                {
                    if (depth > 1) { holders[depth - 2].Update(app, (_, cx) => Nest(cx, depth - 1)); return; }
                    Body(app);
                }
                void Body(App app) => models[0].Update(app, (_, cx) =>
                {
                    foreach (int entity in c.Notified)
                        if (entity == 0) cx.Notify(); else models[entity].Update(cx, (_, inner) => inner.Notify());
                    if (c.Throws) throw bodyError;
                });
                Exception? error = null;
                try { Nest(test.App, c.Depth); }
                catch (Exception thrown) { error = thrown; }
                Assert.SequenceEqual(expected, log, "observer runs");
                static IEnumerable<Exception> Flatten(Exception? e) => e is AggregateException a ? a.InnerExceptions : e is null ? [] : [e];
                if (c.Throws)
                {
                    Assert.True(ReferenceEquals(bodyError, error), $"expected the update's exception, got {error?.Message ?? "nothing"}");
                    var cleanup = error!.Data["Gpx.CleanupErrors"] as List<Exception> ?? [];
                    Assert.SequenceEqual(raised, cleanup.SelectMany(Flatten), "observer failures kept as cleanup errors");
                }
                else Assert.SequenceEqual(raised, Flatten(error), "observer failures surfaced");
                Assert.Equal(0, test.App.Diagnostics.PendingEffects);
            }));

        // Frames that keep a random subset of five element states, some of whose Dispose throws. Every state a frame no longer
        // touches is disposed exactly once, kept states never, and a failing dispose surfaces from the frame without stopping
        // the other disposals.
        // fix dddf196 (element state drop): the first throwing Dispose stopped disposal of the other dropped states
        tests.Test("regress/element-state drop: every dropped state is disposed once even when some disposals throw", () =>
            Prop.ForAll(g => g.List(1, 6, g => Enumerable.Range(0, 5).Where(_ => g.Chance(0.5)).ToArray()), frames =>
            {
                using var test = TestAppContext.New();
                var ids = Enumerable.Range(0, 5).Select(i => new GlobalElementId(new ElementId("regress-drop-" + i))).ToArray();
                var all = new List<ThrowingState>();
                int[] keep = [0, 1, 2, 3, 4];
                var window = test.OpenWindow(() => new FnView((_, w, _) =>
                {
                    foreach (int key in keep)
                        w.WithElementState<ThrowingState, bool>(ids[key], (prior, _) =>
                        {
                            if (prior is not null) return (true, prior);
                            var state = new ThrowingState(all.Count % 3 != 1);
                            all.Add(state);
                            return (true, state);
                        });
                    return Ui.Div();
                })).Window;
                test.RunUntilParked();
                var live = all.ToHashSet();
                foreach (var next in frames)
                {
                    var held = live.ToList();
                    keep = next;
                    Exception? error = null;
                    try { test.Update(_ => window.Refresh()); test.RunUntilParked(); }
                    catch (Exception thrown) { error = thrown; }
                    test.RunUntilParked();
                    live = all.Where(state => state.Disposals == 0).ToHashSet();
                    var dropped = held.Where(state => !live.Contains(state)).ToList();
                    foreach (var state in all) Assert.True(state.Disposals <= 1, "a state was disposed twice");
                    var failing = dropped.Where(state => state.Throws).Select(state => (Exception)state.Failure).ToList();
                    if (failing.Count == 0) Assert.True(error is null, $"unexpected {error?.Message}");
                    else
                    {
                        Assert.True(error is not null && failing.Contains(error), $"expected a dispose failure, got {error?.Message ?? "nothing"}");
                        var cleanup = error!.Data["Gpx.CleanupErrors"] as List<Exception> ?? [];
                        foreach (var other in failing) Assert.True(ReferenceEquals(other, error) || cleanup.Contains(other), "a dispose failure was lost");
                    }
                    Assert.Equal(next.Length, live.Count, "states kept by the frame");
                }
                try { window.Close(); }
                catch (InvalidOperationException) { }   // a kept state's failing dispose surfaces from the close
                foreach (var state in all) Assert.Equal(1, state.Disposals, "disposals after close");
            }));

        // Visibility and native-tab observers registered and disposed in any order on an open window, with visibility changes in
        // between. A change runs each live visibility observer once and no disposed one; after a collection every disposed
        // observer's capture is gone and every live one's is still there, while the window stays open.
        // fix f0afbbd: the platform callbacks were lambdas in the Observe methods and shared a closure with the first observer
        // of each kind, so the platform window kept that observer's captures alive after its subscription was disposed
        tests.Test("regress/platform observer captures: a disposed visibility or tab observer is collectable while its window is open", () =>
            Prop.ForAll(g => g.List(1, 12, g => (Op: g.Pick("visibility", "tab", "dispose", "dispose", "change"), Pick: g.Int(0, 99))), ops =>
            {
                using var test = TestAppContext.New();
                var window = test.OpenWindow(() => new FnView((_, _, _) => Ui.Div())).Window;
                var platform = test.PlatformWindow(window);
                var live = new List<(Subscription Token, WeakReference Capture, bool Visibility, int Id)>();
                var disposed = new List<WeakReference>();
                var ran = new List<int>();
                int next = 0;
                foreach (var (op, pick) in ops)
                {
                    switch (op)
                    {
                        case "visibility":
                        case "tab":
                            var (token, capture) = ObserveWithCapture(window, op == "visibility", next, ran);
                            live.Add((token, capture, op == "visibility", next++));
                            break;
                        case "dispose":
                            if (live.Count == 0) break;
                            var entry = live[pick % live.Count];
                            entry.Token.Dispose();
                            live.Remove(entry);
                            disposed.Add(entry.Capture);
                            break;
                        default:
                            ran.Clear();
                            platform.SimulateVisibility(window.Visibility == WindowVisibility.Visible ? WindowVisibility.Hidden : WindowVisibility.Visible);
                            test.RunUntilParked();
                            Assert.SequenceEqual(live.Where(e => e.Visibility).Select(e => e.Id).Order(), ran.Order(), "visibility observers that ran");
                            break;
                    }
                }
                GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect();
                Assert.False(window.IsClosed);
                Assert.Equal(0, disposed.Count(capture => capture.IsAlive), "captures of disposed observers still reachable");
                Assert.Equal(live.Count, live.Count(e => e.Capture.IsAlive), "captures of live observers collected");
                GC.KeepAlive(live);
            }, cases: 60));

        // Windows showing one image open and close while its only fetch is still in flight. Once collected, every closed window
        // is gone though the fetch still holds its waiters; when the fetch completes, every open window draws again and the
        // image was requested once.
        // fix 30071ff: in-flight image waiters were a strong set, so a pending fetch kept every closed consumer window alive
        tests.Test("regress/image waiters: a pending fetch keeps no closed window alive and wakes every open one", () =>
            Prop.ForAll(g => g.List(1, 10, g => (Op: g.Pick("open", "open", "close", "pump"), Pick: g.Int(0, 99))), ops =>
            {
                using var test = TestAppContext.New();
                var http = new HeldHttp();
                test.App.HttpClient = http;
                var source = ImageSource.Uri("https://example.test/regress-waiters.png");
                var open = new List<Window>();
                var closed = new List<WeakReference>();
                foreach (var (op, pick) in ops)
                {
                    switch (op)
                    {
                        case "open": OpenImageWindow(test, source, open); break;
                        case "close": if (open.Count > 0) closed.Add(CloseImageWindow(open, pick % open.Count)); break;
                        default: test.RunUntilParked(); break;
                    }
                }
                test.RunUntilParked();
                if (open.Count + closed.Count > 0) Assert.Equal(ImageLoadState.Loading, test.App.ImageState(source));
                GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect();
                Assert.Equal(0, closed.Count(window => window.IsAlive), "closed windows the pending fetch still reaches");
                var frames = open.Select(window => window.FrameCount).ToArray();
                http.Completion.SetResult(HeadlessPng.Encode(new RgbaImage(1, 1, [255, 0, 0, 255])));
                test.RunUntilParked();
                for (int i = 0; i < open.Count; i++) Assert.True(open[i].FrameCount > frames[i], $"open window {i} did not draw the loaded image");
                Assert.Equal(open.Count + closed.Count > 0 ? 1 : 0, http.Requests, "image requests");
            }, cases: 15));

        // Preloads and drops of 1 to 4 MiB images into the app cache with a null budget or into a RetainAllImageCache. Every
        // completed image stays until it is dropped, however far the total passes the 8 MiB default budget.
        // fix 2120c92 (unbounded half): the default budget bounds the app cache, while a null budget and retain-all caches keep everything
        tests.Test("regress/retain-all images: a null budget or a retain-all cache keeps every image past the default budget until dropped", () =>
            Prop.ForAll(g => new RetainCase(g.Chance(0.5), Enumerable.Range(0, 10).Select(_ => g.Int(512, 1024)).ToArray(),
                g.List(1, 30, g => (Drop: g.Chance(0.2), Key: g.Int(0, 9)))), x =>
            {
                using var test = TestAppContext.New();
                var app = test.App;
                var retainAll = x.RetainAll ? new RetainAllImageCache() : null;
                if (retainAll is null) app.DecodedImageCacheBudget = null;
                var cache = retainAll?.Cache ?? app.Core.Images;
                var pixels = new Dictionary<int, byte[]>();
                ImageSource Source(int key)
                {
                    int side = x.Sides[key];
                    if (!pixels.TryGetValue(side, out var bytes)) pixels[side] = bytes = new byte[4 * side * side];
                    return ImageSource.Image(new RgbaImage(side, side, bytes), $"retain-all-{key}");
                }
                var kept = new HashSet<int>();
                for (int step = 0; step < x.Ops.Count; step++)
                {
                    var (drop, key) = x.Ops[step];
                    if (drop) { if (retainAll is null) app.DropImage(Source(key)); else retainAll.Remove(Source(key)); kept.Remove(key); }
                    else { cache.Get(Source(key), null, app.Core); kept.Add(key); }
                    test.RunUntilParked();
                    for (int k = 0; k < x.Sides.Length; k++)
                        Assert.Equal(kept.Contains(k) ? ImageLoadState.Loaded : ImageLoadState.None,
                            cache.Peek(Source(k).Key)?.State ?? ImageLoadState.None, $"step {step}: image {k}");
                    Assert.Equal(kept.Sum(k => 4L * x.Sides[k] * x.Sides[k]), cache.DecodedBytes, $"step {step}: decoded bytes");
                }
            }, cases: 40));

        // A prompt takes focus; its view is then answered, released (the next frame's prepaint cancels the prompt and may move
        // focus back) or outlived by focus moves, blurs, draws and parks in any order, including a focus move in the update
        // that releases the view. Focus in and out listeners on the element focused before, another element, the prompt and
        // an element inside the prompt must each fire once per change: per handle the events alternate, starting with an in,
        // after every draw or park the last one says whether the handle is on the rendered focus path, and an out names the
        // leaf that lost focus. No fix: it guards the cancel path of "R12-RESOLVE3: Give focus back on a released-prompt cancel only
        // while focus is still on the prompt" and the end-of-frame focus events it relies on.
        tests.Test("regress/prompt focus: in and out listeners alternate and match the rendered focus path across a prompt's answer, release and cancel", () =>
            Prop.ForAll(g => (HadFocus: g.Bool(), Steps: g.List(1, 8, h => h.Pick("release", "release+chosen", "answer", "before", "chosen", "prompt", "inner", "blur", "draw", "park"))), input =>
            {
                using var test = TestAppContext.New(new Size(200, 200));
                var before = test.App.FocusHandle();
                var chosen = test.App.FocusHandle();
                var promptFocus = test.App.FocusHandle();
                var inner = test.App.FocusHandle();
                var window = test.OpenWindow(() => new FnView((_, _, _) =>
                    Ui.Div().Size(100).Child(Ui.Div().Size(10).TrackFocus(before)).Child(Ui.Div().Size(10).TrackFocus(chosen)))).Window;
                test.RunUntilParked();
                FocusHandle[] handles = [before, chosen, promptFocus, inner];
                string[] names = ["before", "chosen", "prompt", "inner"];
                var events = handles.Select(_ => new List<string>()).ToArray();
                var listeners = new List<IDisposable>();
                for (int i = 0; i < handles.Length; i++)
                {
                    var log = events[i];
                    var own = handles[i];
                    bool isPrompt = i == 2;
                    listeners.Add(window.OnFocusIn(handles[i], test.App, (Action<Window, App>)((_, _) => log.Add("in"))));
                    // The blurred handle is the previous leaf: the handle itself, or inner under the prompt.
                    listeners.Add(window.OnFocusOut(handles[i], test.App, (Action<FocusOutEvent, Window, App>)((e, _, _) =>
                        log.Add(e.Blurred.Equals(own) || isPrompt && e.Blurred.Equals(inner) ? "out" : $"out of {e.Blurred.Id}"))));
                }
                Entity<FocusPromptView>? view = null;
                test.App.SetPromptBuilder((_, _, _, _, handle, win, app) =>
                {
                    view = app.New(() => new FocusPromptView(promptFocus, inner));
                    return handle.WithView(view, promptFocus, win, app);
                });
                test.Update(_ => { if (input.HadFocus) window.Focus(before); else window.Blur(); });
                _ = window.Prompt(PromptLevel.Info, "Continue?", null, PromptButton.Ok("OK"));
                test.RunUntilParked();

                void Check(string after)
                {
                    var focused = window.FocusedHandle;
                    for (int i = 0; i < handles.Length; i++)
                    {
                        var log = events[i];
                        for (int e = 0; e < log.Count; e++)
                            Assert.Equal(e % 2 == 0 ? "in" : "out", log[e], $"{after}: {names[i]} event {e + 1} of [{string.Join(" ", log)}]");
                        bool onPath = focused is not null && focused.IsRendered(window) && handles[i].ContainsFocused(window);
                        Assert.Equal(onPath, log.Count % 2 == 1, $"{after}: {names[i]} on the focus path (focused {focused?.Id}), events [{string.Join(" ", log)}]");
                    }
                }

                Check("the prompt");
                bool released = false, answered = false;
                foreach (var step in input.Steps)
                {
                    switch (step)
                    {
                        case "release":
                            if (!released) { released = true; test.Update(app => view!.Release(app)); }
                            break;
                        case "release+chosen":
                            bool release = !released;
                            released = true;
                            test.Update(app => { if (release) view!.Release(app); window.Focus(chosen); });
                            break;
                        case "answer":
                            if (!released && !answered) { answered = true; test.Update(app => view!.Update(app, (_, c) => c.Emit(new PromptResponse(0)))); }
                            break;
                        case "blur": test.Update(_ => window.Blur()); break;
                        case "draw": test.Draw(window); Check("draw"); break;
                        case "park": test.RunUntilParked(); Check("park"); break;
                        default:
                            var target = step switch { "before" => before, "chosen" => chosen, "prompt" => promptFocus, _ => inner };
                            test.Update(_ => window.Focus(target));
                            break;
                    }
                }
                if (!released) test.Update(app => view!.Release(app));
                test.RunUntilParked();
                Check("the end");
                test.Draw(window);
                Check("a frame after the end");
                foreach (var listener in listeners) listener.Dispose();
            }, cases: 150));

        // Two entities observe the tab model from their Context; the root App observes it twice as a control (owner-less, through
        // App and through the controller). Any mix of changes (two in one update flush once), releases (also between a change
        // and its deferred flush), disposals and new registrations, including from the Context of a released entity. An
        // entity's observers run once per flush while it is alive and never after its release, and their subscriptions turn
        // inactive with it; the controls run on every flush.
        // fix "R12-PIN: Stop tab-model observers registered from an entity when the entity is released"
        tests.Test("regress/lifetime: tab-model observers registered from an entity run per flush while it lives and never after its release", () =>
            Prop.ForAll(g => g.List(1, 10, h => h.Pick("change", "change twice", "change+release 0", "change+release 1", "release 0", "release 1",
                "dispose 0", "dispose 1", "register 0", "register 1")), steps =>
            {
                using var test = TestAppContext.New();
                var tabs = test.App.SystemWindowTabs;
                var owners = new[] { test.New(() => new Counter()), test.New(() => new Counter()) };
                var contexts = new Context<Counter>[2];
                for (int i = 0; i < owners.Length; i++)
                {
                    int index = i;
                    test.Update(app => owners[index].Update(app, (_, cx) => contexts[index] = cx));
                }
                bool[] alive = [true, true];
                var observers = new List<(int Owner, Subscription Sub, int[] Calls, int[] Expected)>();
                void Register(int owner)
                {
                    var calls = new int[1];
                    var sub = contexts[owner].ObserveSystemWindowTabs(_ => calls[0]++);
                    observers.Add((owner, sub, calls, new int[1]));
                }
                Register(0);
                Register(1);
                int rootCalls = 0, controllerCalls = 0, flushes = 0;
                using var root = test.App.ObserveSystemWindowTabs(_ => rootCalls++);
                using var controller = tabs.Observe(_ => controllerCalls++);
                foreach (var step in steps)
                {
                    int target = step[^1] - '0';
                    switch (step)
                    {
                        case "change":
                        case "change twice":
                            test.Update(_ => { tabs.SetVisible(!tabs.IsVisible); if (step == "change twice") tabs.SetVisible(!tabs.IsVisible); });
                            flushes++;
                            break;
                        case "change+release 0":
                        case "change+release 1":
                            test.Update(app => { tabs.SetVisible(!tabs.IsVisible); if (alive[target]) owners[target].Release(app); });
                            alive[target] = false;
                            flushes++;
                            break;
                        case "release 0":
                        case "release 1":
                            test.Update(app => { if (alive[target]) owners[target].Release(app); });
                            alive[target] = false;
                            break;
                        case "dispose 0":
                        case "dispose 1":
                            foreach (var o in observers) if (o.Owner == target) o.Sub.Dispose();
                            break;
                        default:
                            Register(target);
                            if (!alive[target]) Assert.False(observers[^1].Sub.IsActive, $"{step}: a released entity's registration is active");
                            break;
                    }
                    test.RunUntilParked();
                    if (step.StartsWith("change", StringComparison.Ordinal))
                        foreach (var o in observers) if (alive[o.Owner] && o.Sub.IsActive) o.Expected[0]++;
                    for (int i = 0; i < observers.Count; i++)
                    {
                        var o = observers[i];
                        Assert.Equal(o.Expected[0], o.Calls[0], $"{step}: calls of observer {i} (entity {o.Owner}, alive {alive[o.Owner]})");
                        if (!alive[o.Owner]) Assert.False(o.Sub.IsActive, $"{step}: observer {i} of released entity {o.Owner} still active");
                    }
                    Assert.Equal(flushes, rootCalls, $"{step}: the root App's observer runs on every flush");
                    Assert.Equal(flushes, controllerCalls, $"{step}: the controller's owner-less observer runs on every flush");
                }
            }, cases: 150));
    }

    sealed class FocusPromptView(FocusHandle focus, FocusHandle inner) : IRender<FocusPromptView>, IEventEmitter<PromptResponse>
    {
        public IIntoElement Render(Window window, Context<FocusPromptView> cx) =>
            Ui.Div().Size(40).TrackFocus(focus).Child(Ui.Div().Size(10).TrackFocus(inner));
    }

    sealed record RetainCase(bool RetainAll, int[] Sides, List<(bool Drop, int Key)> Ops)
    {
        public override string ToString() => $"{(RetainAll ? "retain-all cache" : "app cache, null budget")} sides [{string.Join(", ", Sides)}] " +
            $"ops [{string.Join(", ", Ops.Select(op => (op.Drop ? "drop " : "preload ") + op.Key))}]";
    }

    // Open and close are not inlined and return no window: a Debug frame keeps temporaries alive to the end of the method, so a
    // window returned into the property's frame would stay reachable after it closed.
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    static void OpenImageWindow(TestAppContext test, ImageSource source, List<Window> open)
    {
        open.Add(test.App.OpenWindow(new WindowOptions(), (_, app) => app.New(() => new FnView((_, _, _) => Ui.Img(source)))).Window);
        test.RunUntilParked();
    }

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    static WeakReference CloseImageWindow(List<Window> open, int index)
    {
        var window = open[index];
        open.RemoveAt(index);
        window.Close();
        return new WeakReference(window);
    }

    sealed class HeldHttp : IHttpClient
    {
        public readonly TaskCompletionSource<byte[]> Completion = new();
        public int Requests;
        public Task<byte[]> GetBytesAsync(Uri uri, CancellationToken cancellationToken = default)
        {
            Requests++;
            return Completion.Task;
        }
    }

    // Registers an observer whose closure holds an object only it references, so a collection shows whether anything still
    // reaches the closure. Not inlined: the capture must not stay alive in the caller's frame.
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    static (Subscription Token, WeakReference Capture) ObserveWithCapture(Window window, bool visibility, int id, List<int> ran)
    {
        var capture = new object();
        var token = visibility
            ? window.ObserveWindowVisibility((_, _, _) => { GC.KeepAlive(capture); ran.Add(id); })
            : window.ObserveSystemWindowTabActions((_, _, _) => GC.KeepAlive(capture));
        return (token, new WeakReference(capture));
    }

    sealed class ThrowingState(bool throws) : IDisposable
    {
        public readonly bool Throws = throws;
        public readonly InvalidOperationException Failure = new("state dispose failed");
        public int Disposals;
        public void Dispose() { Disposals++; if (Throws) throw Failure; }
    }
}
