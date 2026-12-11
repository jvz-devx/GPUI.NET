using Gpx.Headless;
using Gpx.Testing;

namespace Gpx.Core.Tests;

// R12-COVER: reachable core paths that no suite reached before (Linux headless coverage union). Each test asserts the
// documented behavior of the path, not just that it runs.
static class CoverageGapTests
{
    sealed record CoverPing : IAction;
    sealed record Chord : IAction;
    sealed record Bee : IAction;

    sealed class TextSink : IElementInputHandler
    {
        public readonly System.Text.StringBuilder Text = new();
        public Utf16Selection? SelectedTextRange(bool ignoreDisabledInput, Window window, App cx) => new(new Utf16Range(Text.Length, Text.Length), false);
        public Utf16Range? MarkedTextRange(Window window, App cx) => null;
        public string? TextForRange(Utf16Range range, out Utf16Range adjustedRange, Window window, App cx) { adjustedRange = range; return ""; }
        public void ReplaceTextInRange(Utf16Range? replacementRange, string text, Window window, App cx) => Text.Append(text);
        public void ReplaceAndMarkTextInRange(Utf16Range? range, string newText, Utf16Range? newSelectedRange, Window window, App cx) { }
        public void UnmarkText(Window window, App cx) { }
        public Bounds? BoundsForRange(Utf16Range range, Window window, App cx) => null;
        public int? CharacterIndexForPoint(Point point, Window window, App cx) => null;
        public bool AcceptsTextInput(Window window, App cx) => true;
    }

    public static void Register(TestRegistry tests)
    {
        tests.Group("regress", Regress);
        tests.Group("cover", Cover);
    }

    static void Regress(TestRegistry tests)
    {
        // A spawned task that its body cancels reports the body's cancellation token, for Task and Task<R> bodies, before or after
        // an await, as BackgroundExecutor.Run does. Before the fix, a body that completed cancelled (an await that threw
        // OperationCanceledException, or Task.FromCanceled) ended the spawned task with CancellationToken.None, so code comparing
        // TaskCanceledException.CancellationToken with its own token could not recognise its own cancellation.
        tests.Test("spawn: a task its body cancels reports the body's cancellation token", () =>
        {
            var token = new CancellationToken(canceled: true);
            using var cx = TestAppContext.New();
            var tasks = new List<(string What, Task Task)>();
            cx.Update(app =>
            {
                tasks.Add(("Task, synchronous throw", app.Spawn(_ => throw new OperationCanceledException("stop", token))));
                tasks.Add(("Task, throw after an await", app.Spawn(async _ => { await Task.Yield(); throw new OperationCanceledException("stop", token); })));
                tasks.Add(("Task, FromCanceled", app.Spawn(_ => Task.FromCanceled(token))));
                tasks.Add(("Task<int>, throw after an await", app.Spawn<int>(async _ => { await Task.Yield(); throw new OperationCanceledException("stop", token); })));
                tasks.Add(("Task<int>, FromCanceled", app.Spawn(_ => Task.FromCanceled<int>(token))));
            });
            cx.RunUntilParked();
            foreach (var (what, task) in tasks)
            {
                Assert.True(task.IsCanceled, what + ": " + task.Status);
                Assert.Equal(token, Assert.Throws<TaskCanceledException>(() => task.GetAwaiter().GetResult()).CancellationToken, what);
            }
        });

        // TextSystem.ShapeLine extends the last run when the runs do not cover the text ("runs must cover the text" is not
        // enforced): the result equals shaping with the last run that covered text lengthened, and with no runs it shapes in the
        // system font. Before the fix, the font came from the last run with text but the color and decorations from the last run
        // even when it was empty, so the tail was drawn in one run's font with another run's color.
        tests.Test("text shaping: runs shorter than the text shape and decorate like the last run with text extended to the end", () =>
        {
            var fonts = new[] { new Font(Font.SystemUi), new Font("Mono"), new Font(Font.SystemUi, new FontWeight(700)) };
            var colors = new[] { Rgba.Black, new Rgba(1, 0, 0, 1), new Rgba(0, 0, 1, 0.5f) };
            Prop.ForAll(g => (Text: g.String(1, 20, "abc de"), Runs: g.List(0, 4, g => (Length: g.Int(0, 6), Font: g.Int(0, 2), Color: g.Int(0, 2), Underline: g.Bool()))), c =>
            {
                var runs = c.Runs.Select(r => new TextRun(r.Length, fonts[r.Font], colors[r.Color], Underline: r.Underline ? new UnderlineStyle() : null)).ToList();
                if (runs.Sum(r => r.Length) >= c.Text.Length) return;
                var full = new List<TextRun>();
                int covered = 0;
                foreach (var r in runs)
                {
                    int len = Math.Min(r.Length, c.Text.Length - covered);
                    if (len <= 0) continue;
                    full.Add(r with { Length = len });
                    covered += len;
                }
                // The last run that covered text is extended; with none, the last run (or the system font) covers it all.
                if (full.Count > 0) full[^1] = full[^1] with { Length = full[^1].Length + c.Text.Length - covered };
                else full.Add((runs.Count > 0 ? runs[^1] : new TextRun(0, new Font(Font.SystemUi), Rgba.Black)) with { Length = c.Text.Length });

                var shortLine = new TextSystem(new HeadlessTextSystem()).ShapeLine(c.Text, 16, runs);
                var fullLine = new TextSystem(new HeadlessTextSystem()).ShapeLine(c.Text, 16, full);
                Assert.Equal(Glyphs(fullLine), Glyphs(shortLine), "glyphs");
                Assert.Equal(fullLine.Width, shortLine.Width, "width");
                Assert.Equal(runs.Count == 0 ? "" : Decorations(fullLine, c.Text.Length), Decorations(shortLine, c.Text.Length), "decorations per char");
            });

            static string Glyphs(ShapedLine line) => string.Join(" ", line.Layout.Runs.SelectMany(r => r.Glyphs.Select(g => $"{r.FontId.Value}:{g.Id.Value}@{g.Position.X}")));
            static string Decorations(ShapedLine line, int length)
            {
                var chars = new List<string>();
                foreach (var d in line.Decorations)
                    for (int i = 0; i < d.Length; i++) chars.Add($"{d.Color}/{d.Underline is not null}");
                Assert.Equal(chars.Count == 0 ? 0 : length, chars.Count, "decorations cover the text");
                return string.Join(",", chars);
            }
        });
    }

    static void Cover(TestRegistry tests)
    {
        // App.DispatchGlobalAction (a menu action with no window open) walks the app listeners itself. It must give the same
        // order, stops and result as the window path (DispatchActionOnNode) gives for the same app listeners.
        tests.Test("actions: a menu action with no window runs app listeners in the order and with the stops a window gives", () =>
            Prop.ForAll(g => g.List(0, 5, g => (StopCapture: g.Chance(0.2), PropagateBubble: g.Chance(0.6))), listeners =>
            {
                (List<string> Log, bool Handled) Run(bool window)
                {
                    using var cx = TestAppContext.New(new Size(100, 100));
                    if (window) cx.OpenWindow(() => new FnView((_, _, _) => Ui.Div()));
                    var log = new List<string>();
                    for (int i = 0; i < listeners.Count; i++)
                    {
                        int index = i;
                        var (stopCapture, propagateBubble) = listeners[i];
                        cx.App.AddGlobalActionListener(typeof(CoverPing), (_, phase, app) =>
                        {
                            log.Add($"{phase}{index}");
                            if (phase == DispatchPhase.Capture && stopCapture) app.StopPropagation();
                            if (phase == DispatchPhase.Bubble && propagateBubble) app.Propagate();
                        });
                    }
                    Assert.Equal(window ? 1 : 0, cx.App.Windows.Count);
                    bool handled = cx.App.DispatchMenuAction(new CoverPing());
                    return (log, handled);
                }

                // Model: capture in registration order until one stops; then bubble newest first until one does not propagate.
                var expected = new List<string>();
                bool expectedHandled = false;
                foreach (var (i, l) in listeners.Index())
                {
                    expected.Add($"Capture{i}");
                    if (l.StopCapture) { expectedHandled = true; break; }
                }
                if (!expectedHandled)
                    for (int i = listeners.Count - 1; i >= 0; i--)
                    {
                        expected.Add($"Bubble{i}");
                        if (!listeners[i].PropagateBubble) { expectedHandled = true; break; }
                    }

                var bare = Run(window: false);
                var windowed = Run(window: true);
                Assert.Equal(string.Join(",", expected), string.Join(",", bare.Log), "no window");
                Assert.Equal(expectedHandled, bare.Handled, "no window: handled");
                Assert.Equal(string.Join(",", windowed.Log), string.Join(",", bare.Log), "no window against a window");
                Assert.Equal(windowed.Handled, bare.Handled, "no window against a window: handled");
            }, cases: 120));

        // OtherSideAlong mirrors an anchor along one axis: the side along that axis flips, the other side stays, and mirroring
        // twice is the identity.
        tests.Test("anchored: OtherSideAlong flips exactly the side along its axis and is an involution", () =>
        {
            foreach (var anchor in Enum.GetValues<Anchor>())
                foreach (bool horizontal in new[] { true, false })
                {
                    var other = anchor.OtherSideAlong(horizontal);
                    string at = $"{anchor} along {(horizontal ? "x" : "y")} -> {other}";
                    Assert.Equal(-anchor.SideAlong(horizontal), other.SideAlong(horizontal), at);
                    Assert.Equal(anchor.SideAlong(!horizontal), other.SideAlong(!horizontal), at);
                    Assert.Equal(anchor, other.OtherSideAlong(horizontal), at);
                }
        });

        // SpringAnimation.Playback: Paused and Stopped hold the position, Completed jumps to the target, Cancelled to the initial
        // value; none of them asks for more animation frames, and Running afterwards moves again (Paused keeps the velocity).
        tests.Test("spring: a running spring switched to each playback holds, completes or cancels as documented", () =>
            Prop.ForAll(g => (Playback: g.Pick(SpringPlayback.Paused, SpringPlayback.Stopped, SpringPlayback.Completed, SpringPlayback.Cancelled),
                Frames: g.Int(1, 8), Resume: g.Bool()), c =>
            {
                var playback = SpringPlayback.Running;
                var values = new List<float>();
                var cx = TestAppContext.New(new Size(200, 200), 1);
                using var _ = cx;
                var h = cx.OpenWindow((win, app) => app.New(() => new FnView((v, w, ctx) =>
                    Ui.Div().SizeFull().Child(Ui.Div().WithSpring("s", new SpringAnimation(SpringConfig.Default).From(0).To(100) with { Playback = playback },
                        (e, x) => { values.Add(x); return e.W(Units.Px(x)); })))));
                for (int i = 0; i < c.Frames || (values[^1] == 0 && i < 20); i++) cx.AdvanceClock(TimeSpan.FromMilliseconds(16));
                float moving = values[^1];
                Assert.True(moving > 0 && moving < 100, "running: " + moving);

                playback = c.Playback;
                cx.App.RefreshWindows(); cx.RunUntilParked();
                float held = values[^1];
                switch (c.Playback)
                {
                    case SpringPlayback.Completed: Assert.Equal(100f, held, "completed jumps to the target"); break;
                    case SpringPlayback.Cancelled: Assert.Equal(0f, held, "cancelled jumps to the initial value"); break;
                    default: Assert.True(held >= moving && held < 100, $"{c.Playback} holds near {moving}: {held}"); break;
                }
                int requests = cx.PlatformWindow(h.Window).AnimationFrameRequests;
                for (int i = 0; i < 5; i++) cx.AdvanceClock(TimeSpan.FromMilliseconds(16));
                Assert.Equal(requests, cx.PlatformWindow(h.Window).AnimationFrameRequests, $"{c.Playback} asks for no frames");
                cx.App.RefreshWindows(); cx.RunUntilParked();
                Assert.Equal(held, values[^1], $"{c.Playback} keeps its value while time passes");

                if (!c.Resume || c.Playback is SpringPlayback.Completed) return;
                playback = SpringPlayback.Running;
                cx.App.RefreshWindows(); cx.RunUntilParked();
                for (int i = 0; i < 3; i++) cx.AdvanceClock(TimeSpan.FromMilliseconds(16));
                Assert.True(values[^1] > held, $"running again after {c.Playback} moves toward the target: {held} -> {values[^1]}");
            }, cases: 40));

        // TextLayout maps caret indices and positions across hard line breaks: line k starts k line heights down, the index after
        // a line's last char is that line's end, and the '\n' itself has no position of its own.
        tests.Test("text: caret positions and hit tests round-trip on every index of multi-line text", () =>
            Prop.ForAll(g => g.List(1, 5, g => g.String(0, 7, "abcxyz ")), lines =>
            {
                string source = string.Join("\n", lines);
                StyledText? text = null;
                var (cx, _) = H.Window((_, _, _) => Ui.Div().P(Length.Px(3)).W(400).Child(text = new StyledText(source)), 500, 400);
                using var _c = cx;
                var layout = text!.Layout;
                float lh = layout.LineHeight, left = layout.Bounds.Left, top = layout.Bounds.Top;
                Assert.True(lh > 0, "line height");
                int index = 0;
                for (int k = 0; k < lines.Count; k++)
                {
                    for (int col = 0; col <= lines[k].Length; col++, index++)
                    {
                        string at = $"index {index} (line {k}, column {col}) of \"{source.Replace("\n", "\\n")}\"";
                        var p = layout.PositionForIndex(index) ?? throw new AssertionException(at + ": no caret position");
                        Assert.Near(top + k * lh, p.Y, 0.01f, at + ": line top");
                        Assert.Near(left + 8 * col, p.X, 0.01f, at + ": x");
                        var middle = new Point(p.X + 0.5f, p.Y + lh / 2);
                        Assert.Equal(index, layout.ClosestIndexForPosition(middle), at + ": closest index");
                        Assert.Equal(col < lines[k].Length ? index : null, layout.IndexForPosition(middle), at + ": glyph hit");
                    }
                }
                Assert.Equal(source.Length + 1, index);
                Assert.Null(layout.PositionForIndex(source.Length + 1), "past the end");
                var below = new Point(left + 1, top + lines.Count * lh + 1);
                Assert.Null(layout.IndexForPosition(below), "below the last line");
                Assert.Equal(source.Length, layout.ClosestIndexForPosition(new Point(left + 1000, below.Y)), "below and right: the end");
            }, cases: 60));

        // A grid item with only an end line (col_end) or a span and an end line (span n / e) sits right before that line, like
        // CSS grid-column: span n / e.
        tests.Test("grid: an item placed by an end line, with or without a span, ends at that line", () =>
            Prop.ForAll(g =>
            {
                int columns = g.Int(1, 6);
                int endIndex = g.Int(1, columns);                  // 0-based line index the item ends at (1..columns)
                int span = g.Chance(0.3) ? 0 : g.Int(1, endIndex); // 0 = no span (col_end only, span 1)
                bool negative = g.Bool();
                short end = (short)(negative ? endIndex - columns - 1 : endIndex + 1);
                return (Columns: columns, End: end, EndIndex: endIndex, Span: span, Row: g.Bool());
            }, c =>
            {
                const float cell = 10;
                var (cx, _) = H.Window((_, _, _) =>
                {
                    var item = Ui.Div().Bg(new Rgba(0, 1, 0, 1));
                    if (c.Row)
                    {
                        if (c.Span > 0) item = item.RowSpan((ushort)c.Span);
                        item = item.RowEnd(c.End).W(cell);
                    }
                    else
                    {
                        if (c.Span > 0) item = item.ColSpan((ushort)c.Span);
                        item = item.ColEnd(c.End).H(cell);
                    }
                    var grid = Ui.Div().Grid().W(c.Row ? cell : cell * c.Columns).H(c.Row ? cell * c.Columns : cell).Child(item);
                    return c.Row ? grid.GridRows((ushort)c.Columns).GridCols(1) : grid.GridCols((ushort)c.Columns).GridRows(1);
                }, 200, 200);
                using var _c = cx;
                var quad = H.Quads(cx.Scene()!).Single().Bounds;
                int span = Math.Max(1, c.Span);
                float startAt = (c.EndIndex - span) * cell, size = span * cell;
                string at = $"{(c.Row ? "row" : "col")} end {c.End} span {c.Span} of {c.Columns}";
                Assert.Near(startAt, c.Row ? quad.Top : quad.Left, 0.01f, at + ": start");
                Assert.Near(size, c.Row ? quad.Height : quad.Width, 0.01f, at + ": size");
            }, cases: 120));

        // Easing curves are pure functions of t; pin their documented shapes.
        tests.Test("easing: curves meet their documented endpoints, ranges and symmetry", () =>
        {
            var quint = Easing.EaseOutQuint();
            var bounce = Easing.Bounce(Easing.Quadratic);
            Prop.ForAll(g => (T: g.Float(0, 1), Min: g.Float(-5, 5), Span: g.Float(0, 10)), c =>
            {
                Assert.Near(c.T * c.T, Easing.Quadratic(c.T), 1e-6f, "quadratic");
                Assert.True(quint(c.T) >= c.T - 1e-6f && quint(c.T) <= 1 + 1e-6f, $"ease-out quint at {c.T}: {quint(c.T)}");
                Assert.Near(bounce(c.T), bounce(1 - c.T), 1e-5f, $"bounce is symmetric at {c.T}");
                Assert.Near(c.T <= 0.5f ? Easing.Quadratic(2 * c.T) : Easing.Quadratic(2 - 2 * c.T), bounce(c.T), 1e-5f, "bounce runs the easing out and back");
                var pulse = Easing.PulsatingBetween(c.Min, c.Min + c.Span);
                float p = pulse(c.T);
                Assert.True(p >= c.Min - 1e-4f && p <= c.Min + c.Span + 1e-4f, $"pulse {p} within [{c.Min}, {c.Min + c.Span}]");
                Assert.True(Easing.Heartbeat(c.T) is >= 0 and <= 1.01f, $"heartbeat {Easing.Heartbeat(c.T)} at {c.T}");
            });
            Assert.Near(0, quint(0), 1e-6f); Assert.Near(1, quint(1), 1e-6f);
            var mid = Easing.PulsatingBetween(2, 6);
            Assert.Near(4, mid(0), 1e-5f, "pulse starts mid-way"); Assert.Near(6, mid(0.25f), 1e-5f, "pulse peaks at a quarter");
            Assert.Near(2, mid(0.75f), 1e-5f, "pulse bottoms out at three quarters");
            Assert.Near(0, Easing.Heartbeat(0), 1e-3f); Assert.Near(0, Easing.Heartbeat(1), 1e-3f); Assert.Near(1, Easing.Heartbeat(0.2f), 1e-3f);
            Assert.True(Easing.Heartbeat(0.4f) is > 0.5f and < 0.65f, "second, weaker beat");
        });

        // KeyContext against a list model: Add/Set keep the first entry per key, Extend appends only new keys, Primary is the first
        // identifier, Clear empties it, the text form parses back to an equal context, and equal contexts hash alike.
        tests.Test("keymap: KeyContext add, set, extend, clear, primary, equality and text round-trip match a list model", () =>
        {
            static List<(string Key, string? Value)> Entries(Gen g) =>
                g.List(0, 5, g => (Key: g.Pick("a", "b", "Editor", "mode", "x_1"), Value: g.Chance(0.4) ? g.Pick("full", "v", "1") : null));
            static KeyContext Build(List<(string Key, string? Value)> entries)
            {
                var ctx = new KeyContext();
                foreach (var (key, value) in entries) { if (value is null) ctx.Add(key); else ctx.Set(key, value); }
                return ctx;
            }
            static List<(string Key, string? Value)> Model(IEnumerable<(string Key, string? Value)> entries)
            {
                var model = new List<(string Key, string? Value)>();
                foreach (var e in entries) if (!model.Exists(m => m.Key == e.Key)) model.Add(e);
                return model;
            }
            static string Show(IEnumerable<(string Key, string? Value)> entries) => string.Join(" ", entries.Select(e => e.Value is null ? e.Key : $"{e.Key}={e.Value}"));
            static string ShowContext(KeyContext ctx) => Show(ctx.Entries.Select(e => (e.Key, e.Value)));

            Prop.ForAll(g => (A: Entries(g), B: Entries(g)), c =>
            {
                var a = Build(c.A);
                var modelA = Model(c.A);
                Assert.Equal(Show(modelA), ShowContext(a), "entries");
                Assert.Equal(Show(modelA), a.ToString(), "text form");
                Assert.Equal(modelA.Count == 0, a.IsEmpty, "empty");
                var primary = modelA.FirstOrDefault(e => e.Value is null);
                Assert.Equal(primary.Key, a.Primary?.Key, "primary");

                KeyContext parsed = a.ToString();
                Assert.True(parsed.Equals(a) && a.Equals(parsed), "parsed text form equals the context");
                Assert.Equal(a.GetHashCode(), parsed.GetHashCode(), "equal contexts hash alike");

                var b = Build(c.B);
                var extended = Build(c.A);
                extended.Extend(b);
                Assert.Equal(Show(Model(modelA.Concat(Model(c.B)))), ShowContext(extended), "extend");
                Assert.Equal(ShowContext(a) == ShowContext(b), a.Equals(b), "equality is entry-wise");

                extended.Clear();
                Assert.True(extended.IsEmpty && extended.Primary is null && extended.ToString() == "", "cleared");
                Assert.True(extended.Equals(new KeyContext()), "cleared equals empty");
            });
        });

        // Window.DispatchKeystroke ("as if typed") against a model and against platform key input: a key with no binding types its
        // character into the focused input, ctrl keys type nothing, a binding's key runs the action, and a key that does not finish
        // a pending chord replays the chord's first key as text before it is handled itself.
        tests.Test("keys: DispatchKeystroke types, runs bindings and replays an unfinished chord like platform key input", () =>
            Prop.ForAll(g => g.List(0, 10, g => g.Pick("a", "x", "y", "b", "ctrl-a", "space")), keys =>
            {
                static Keystroke Key(string k) => k switch
                {
                    "space" => Keystroke.Parse("space") with { KeyChar = " " },
                    "ctrl-a" => Keystroke.Parse("ctrl-a") with { KeyChar = "a" },
                    _ => Keystroke.Parse(k) with { KeyChar = k },
                };
                (string Text, string Log) Run(bool dispatch)
                {
                    using var cx = TestAppContext.New(new Size(100, 100));
                    var sink = new TextSink();
                    var log = new List<string>();
                    FocusHandle? focus = null;
                    var handle = cx.OpenWindow((w, app) => app.New(() => new FnView((v, win, c) =>
                    {
                        focus ??= c.FocusHandle();
                        var fh = focus;
                        return Ui.Div().Size(100).TrackFocus(fh).Child(Ui.Canvas((b, w2, a) => 0, (b, st, w2, a) => w2.HandleInput(fh, sink, a)).Size(50));
                    })));
                    var window = handle.Window;
                    cx.Update(app =>
                    {
                        app.BindKeys(new KeyBinding("x y", new Chord()), new KeyBinding("b", new Bee()));
                        app.OnAction<Chord>((_, _) => log.Add("chord"));
                        app.OnAction<Bee>((_, _) => log.Add("bee"));
                        focus!.Focus(window);
                    });
                    cx.RunUntilParked();
                    foreach (var k in keys)
                    {
                        if (dispatch) cx.Update(app => window.DispatchKeystroke(Key(k), app));
                        else cx.SimulateKeystroke(Key(k), window);
                        cx.RunUntilParked();
                    }
                    return (sink.Text.ToString(), string.Join(",", log));
                }

                var text = new System.Text.StringBuilder();
                var events = new List<string>();
                bool pending = false;
                foreach (var k in keys)
                {
                    if (pending)
                    {
                        pending = false;
                        if (k == "y") { events.Add("chord"); continue; }
                        text.Append('x');
                    }
                    switch (k)
                    {
                        case "x": pending = true; break;
                        case "b": events.Add("bee"); break;
                        case "ctrl-a": break;
                        case "space": text.Append(' '); break;
                        default: text.Append(k); break;
                    }
                }
                var dispatched = Run(dispatch: true);
                Assert.Equal(text.ToString(), dispatched.Text, "DispatchKeystroke text");
                Assert.Equal(string.Join(",", events), dispatched.Log, "DispatchKeystroke actions");
                Assert.Equal(Run(dispatch: false), dispatched, "DispatchKeystroke against platform key input");
            }, cases: 60));

        // Text styles nest on a stack that starts with room for 8 levels; deeper trees grow it. Every text must get the size of
        // the deepest ancestor that sets one, including texts that follow a deep subtree (the stack pops back correctly).
        tests.Test("text styles: nested text sizes resolve to the deepest setter at any depth, before and after deep subtrees", () =>
            Prop.ForAll(g => g.List(1, 24, g => g.Chance(0.6) ? (float?)g.Int(6, 30) : null), sizes =>
            {
                var texts = new StyledText[sizes.Count];
                Div Level(int i)
                {
                    var div = Ui.Div();
                    if (sizes[i] is { } size) div = div.TextSize(Length.Px(size));
                    if (i + 1 < sizes.Count) div = div.Child(Level(i + 1));
                    return div.Child(texts[i] = new StyledText("t" + i));
                }
                var (cx, _) = H.Window((_, _, _) => Level(0), 400, 2000);
                using var _c = cx;
                float expected = 16;
                for (int i = 0; i < sizes.Count; i++)
                {
                    if (sizes[i] is { } size) expected = size;
                    Assert.Equal(expected, texts[i].Layout.FontSize, $"text at depth {i} of {sizes.Count}");
                }
            }, cases: 60));

        // UniformListScrollHandle: ScrollToItem leaves a visible item alone and otherwise puts it at the strategy's place;
        // ScrollToItemStrict always does. Offsets clamp to the content, and LogicalScrollTop is the first visible row.
        tests.Test("uniform list: ScrollToItem and ScrollToItemStrict place the item per strategy and LogicalScrollTop follows", () =>
            Prop.ForAll(g => (Count: g.Int(1, 60), Steps: g.List(1, 8, g => (Index: g.Int(0, 59), Strict: g.Bool(),
                Strategy: g.Pick(ScrollStrategy.Top, ScrollStrategy.Center, ScrollStrategy.Bottom, ScrollStrategy.Nearest)))), c =>
            {
                const float row = 20, viewport = 90; // not a whole number of rows, so offsets land between rows
                var handle = new UniformListScrollHandle();
                var (cx, _) = H.Window((_, _, _) => Ui.Div().Size(viewport).Child(
                    Ui.UniformList("list", c.Count, (range, _, _) => range.Select(i => Ui.Div().H(row).Child("r" + i))).TrackScroll(handle).SizeFull()), 200, 200);
                using var _c = cx;
                float max = Math.Max(0, c.Count * row - viewport);
                foreach (var step in c.Steps)
                {
                    int ix = Math.Min(step.Index, c.Count - 1);
                    float before = -handle.Offset.Y, top = ix * row;
                    bool visible = top >= before && top + row <= before + viewport;
                    if (step.Strict) handle.ScrollToItemStrict(ix, step.Strategy); else handle.ScrollToItem(ix, step.Strategy);
                    cx.Draw();
                    float after = -handle.Offset.Y;
                    string at = $"{(step.Strict ? "strict" : "lazy")} {step.Strategy} to {ix} of {c.Count} from {before}";
                    float wanted = step.Strategy switch
                    {
                        ScrollStrategy.Center => top + row / 2 - viewport / 2,
                        ScrollStrategy.Bottom => top + row - viewport,
                        ScrollStrategy.Nearest => top < before ? top : top + row - viewport,
                        _ => top,
                    };
                    Assert.Near(!step.Strict && visible ? before : Math.Clamp(wanted, 0, max), after, 0.01f, at);
                    Assert.True(top >= after - 0.01f && top + row <= after + viewport + 0.01f, at + ": the item is visible");
                    Assert.Equal((int)MathF.Floor(after / row), handle.LogicalScrollTop, at + ": logical scroll top");
                }
            }, cases: 80));

        // A Task spawn body that throws OperationCanceledException before returning a task (a non-async lambda) ends the spawned
        // task cancelled with the exception's token, reports no fault (FailOnSpawnFault stays quiet) and leaves nothing pending,
        // like a body that throws it after an await. Any other synchronous exception is a reported fault.
        tests.Test("spawn: a Task body that throws OperationCanceledException synchronously ends cancelled with its token and reports no fault", () =>
        {
            var token = new CancellationToken(canceled: true);
            using (var cx = TestAppContext.New())
            {
                Task sync = null!, async = null!;
                cx.Update(app =>
                {
                    sync = app.Spawn(_ => throw new OperationCanceledException("stop", token));
                    async = app.Spawn(async _ => { await Task.Yield(); throw new OperationCanceledException("stop", token); });
                });
                cx.RunUntilParked();
                Assert.True(sync.IsCanceled, $"synchronous throw: {sync.Status}");
                Assert.Equal(token, Assert.Throws<TaskCanceledException>(() => sync.GetAwaiter().GetResult()).CancellationToken, "the exception's token");
                Assert.True(async.IsCanceled, $"throw after an await: {async.Status}");
                Assert.Equal(0, cx.PendingSpawnCount, "nothing pending");
            }
            using (var cx = TestAppContext.New())
            {
                Task failed = null!;
                cx.Update(app => { failed = app.Spawn(_ => throw new InvalidOperationException("boom")); });
                Assert.Throws<Exception>(() => cx.RunUntilParked());
                Assert.True(failed.IsFaulted, $"other exceptions fault: {failed.Status}");
            }
        });
    }
}
