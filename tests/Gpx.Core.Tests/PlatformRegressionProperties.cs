using Gpx.Testing;

namespace Gpx.Core.Tests;

// Property tests for bugs fixed in src/Gpx/Platform (dispatcher timers, renderer selection, atlas budgets). Each test names the
// commit whose fix it pins; with that fix reverted the property fails.
static class PlatformRegressionProperties
{
    // A TimeProvider whose clock moves only when told to, with one-shot timers fired by Advance (late, in any order).
    sealed class ManualClock : TimeProvider
    {
        long _now = 1_000;
        readonly List<ManualTimer> _timers = [];
        public override long TimestampFrequency => TimeSpan.TicksPerSecond;
        public override long GetTimestamp() => _now;
        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            var t = new ManualTimer(this, callback, state);
            t.Change(dueTime, period);
            _timers.Add(t);
            return t;
        }
        public void Advance(TimeSpan by)
        {
            _now += by.Ticks;
            foreach (var t in Enumerable.Reverse(_timers.ToArray()))   // late and newest first, like a busy OS
                if (t.Due is { } due && due <= _now) { t.Due = null; t.Callback(t.State); }
        }
        public long Now => _now;

        internal sealed class ManualTimer(ManualClock clock, TimerCallback callback, object? state) : ITimer
        {
            public long? Due;
            public TimerCallback Callback => callback;
            public object? State => state;
            public bool Change(TimeSpan dueTime, TimeSpan period)
            {
                Due = dueTime == Timeout.InfiniteTimeSpan ? null : clock._now + dueTime.Ticks;
                return true;
            }
            public void Dispose() => Due = null;
            public ValueTask DisposeAsync() { Dispose(); return ValueTask.CompletedTask; }
        }
    }

    public static void Register(TestRegistry suite) => suite.Group("regress", t =>
    {
        // 9cddd45: due timers used to run in the order their alarms fired, not by deadline.
        t.Test("timers: due callbacks run in (deadline, registration) order and never early", () =>
            Prop.ForAll(g => g.List(1, 24, g => (Delay: g.Int(0, 50), Step: g.Int(0, 30))), steps =>
            {
                var clock = new ManualClock();
                var posted = new Queue<Action>();
                var timers = new DispatcherTimers(clock, posted.Enqueue);
                var ran = new List<(long Deadline, int Id, long At)>();
                for (int id = 0; id < steps.Count; id++)
                {
                    var (delay, step) = steps[id];
                    long deadline = clock.Now + TimeSpan.FromMilliseconds(delay).Ticks;
                    int me = id;
                    timers.Schedule(TimeSpan.FromMilliseconds(delay), () => ran.Add((deadline, me, clock.Now)));
                    clock.Advance(TimeSpan.FromMilliseconds(step));
                    while (posted.TryDequeue(out var a)) a();
                }
                clock.Advance(TimeSpan.FromMilliseconds(100));
                while (posted.TryDequeue(out var a)) a();
                Assert.Equal(steps.Count, ran.Count, "every timer ran once");
                foreach (var r in ran) Assert.True(r.At >= r.Deadline, $"timer {r.Id} ran before its deadline");
                // Callbacks posted in one alarm turn must follow deadline order (ties by registration).
                for (int i = 1; i < ran.Count; i++)
                {
                    var (a, b) = (ran[i - 1], ran[i]);
                    if (a.At == b.At)
                        Assert.True(a.Deadline < b.Deadline || (a.Deadline == b.Deadline && a.Id < b.Id),
                            $"timer {b.Id} (deadline {b.Deadline}) ran after {a.Id} (deadline {a.Deadline}) in the same turn");
                }
            }));

        // c0ee028: Register replaced only an exact-case name, so "wgpu" and "WGPU" both stayed and Find returned the stale one.
        t.Test("renderer registry: one factory per case-insensitive name, the last registered wins", () =>
            Prop.ForAll(g => g.List(1, 6, g => new string("regress-casing".Select(c => g.Bool() ? char.ToUpperInvariant(c) : c).ToArray())), names =>
            {
                Factory? last = null;
                foreach (var name in names) Renderers.Register(last = new Factory(name));
                var same = Renderers.All.Where(f => string.Equals(f.Name, "regress-casing", StringComparison.OrdinalIgnoreCase)).ToList();
                Assert.Equal(1, same.Count, "factories registered under one name: " + string.Join(", ", same.Select(f => f.Name)));
                Assert.True(ReferenceEquals(last, same[0]) && ReferenceEquals(last, Renderers.Find(names[0].ToUpperInvariant())), "the last registration wins");
            }));

        // 14aca14 and bed8a8e: GPX_RENDERER was lowercased but not trimmed (" wgpu " matched nothing, a blank value overrode the
        // preference, "coregraphics" was no alias), and an explicit CPU choice was reported as a fallback.
        t.Test("renderer request: a padded, any-case override selects its canonical renderer; CPU choices are no fallback", () =>
            Prop.ForAll(g =>
            {
                string choice = g.Pick("auto", "wgpu", "metal", "cg", "coregraphics", "software", "cpu", "", " ");
                string cased = new(choice.Select(c => g.Bool() ? char.ToUpperInvariant(c) : c).ToArray());
                string pad() => g.Pick("", " ", "\t", "  ");
                return (Env: pad() + cased + pad(), Pref: g.Pick(RendererPreference.Auto, RendererPreference.Wgpu, RendererPreference.Software,
                    RendererPreference.CoreGraphics, RendererPreference.Metal), Surface: g.Pick(SurfaceKind.Win32Hwnd, SurfaceKind.XlibWindow,
                    SurfaceKind.WaylandSurface, SurfaceKind.MetalLayer));
            }, x =>
            {
                var request = DesktopRendererRequest.Parse(x.Env, x.Pref);
                var expected = x.Env.Trim().ToLowerInvariant() switch
                {
                    "" => DesktopRendererRequest.Parse(null, x.Pref).Choice,
                    "coregraphics" => "cg",
                    var c => c,
                };
                Assert.Equal(expected, request.Choice);
                if (!request.UsesCpu) return;
                var selection = request.Select(x.Surface, "no metal", find: _ => throw new InvalidOperationException("CPU looked up a factory"),
                    preflight: () => throw new InvalidOperationException("CPU ran the wgpu preflight"));
                Assert.True(selection.Factory is null && selection.Reason is null, $"explicit {request.Choice} reported fallback '{selection.Reason}'");
            }));

        // e7fcc1b: Parse split on '-' and matched exact lowercase names: "Ctrl-A" lost its modifier, unknown or repeated modifiers
        // were dropped silently, "" and "ctrl-" became the '-' key, and named keys kept their case.
        t.Test("keystroke parse: any spelling of a valid keystroke parses to its canonical form and round-trips; bad ones throw", () =>
            Prop.ForAll(g =>
            {
                var mods = new List<(string Name, int Bit)>();
                foreach (var (names, bit) in new[] { (new[] { "ctrl", "control" }, 0), (new[] { "alt", "option" }, 1), (new[] { "shift" }, 2),
                    (new[] { "cmd", "super", "win", "platform" }, 3), (new[] { "fn" }, 4) })
                    if (g.Bool()) mods.Add((g.Pick(names), bit));
                for (int i = mods.Count - 1; i > 0; i--) { int j = g.Int(0, i); (mods[i], mods[j]) = (mods[j], mods[i]); }
                string key = g.Pick("a", "Z", "5", ",", "-", "enter", "Tab", "ESCAPE", "pageUp", "f1", "F12", "f35", "space");
                string Case(string s) => new(s.Select(c => g.Bool() ? char.ToUpperInvariant(c) : char.ToLowerInvariant(c)).ToArray());
                string text = string.Concat(mods.Select(m => Case(m.Name) + "-")) + (key.Length > 1 ? Case(key) : key);
                string bad = g.Pick("", "ctrl-", "foo-a", "ctrl-ctrl-a", "Ctrl-CONTROL-a", "ctrl-hyper-a", "f36", "f99", " ", "ctrl- ");
                return (Text: text, Bits: mods.Sum(m => 1 << m.Bit), Key: key, Bad: bad);
            }, x =>
            {
                var k = Keystroke.Parse(x.Text, secondaryIsPlatform: false);
                var m = k.Modifiers;
                int bits = (m.Control ? 1 : 0) | (m.Alt ? 2 : 0) | (m.Shift ? 4 : 0) | (m.Platform ? 8 : 0) | (m.Function ? 16 : 0);
                Assert.Equal(x.Bits, bits, "modifiers of " + x.Text);
                string want = x.Key.Length > 1 || (x.Bits != 0 && char.IsAsciiLetterUpper(x.Key[0])) ? x.Key.ToLowerInvariant() : x.Key;
                Assert.Equal(want, k.Key, "key of " + x.Text);
                Assert.Equal(k, Keystroke.Parse(k.ToString(), secondaryIsPlatform: false), "round trip of " + x.Text);
                Assert.Throws<FormatException>(() => Keystroke.Parse(x.Bad, secondaryIsPlatform: false));
            }, cases: 400));

        // 4c140a2: "secondary-ctrl-s" silently meant ctrl+cmd on macOS (and threw only elsewhere), and recorded unmapped keys
        // ("unknown-50") did not parse back because "unknown" was read as a modifier.
        t.Test("keystroke parse: secondary never combines with control or platform; unknown-<digits> keys round-trip", () =>
            Prop.ForAll(g => (Mac: g.Bool(), Other: g.Pick("ctrl", "control", "cmd", "super", "win", "platform"), SecondaryFirst: g.Bool(),
                Key: g.Pick("s", "enter", "f5"), Mods: new Modifiers(g.Bool(), g.Bool(), g.Bool(), g.Bool(), g.Bool()), Code: g.Int(0, 99999)), x =>
            {
                string text = x.SecondaryFirst ? $"secondary-{x.Other}-{x.Key}" : $"{x.Other}-secondary-{x.Key}";
                Assert.Throws<FormatException>(() => Keystroke.Parse(text, x.Mac));
                Assert.Throws<FormatException>(() => Keystroke.Parse($"secondary-{x.Other}", x.Mac));
                var recorded = new Keystroke(x.Mods, "unknown-" + x.Code);
                Assert.Equal(recorded, Keystroke.Parse(recorded.ToString(), x.Mac), "recorded key " + recorded);
            }));

        // aa2c603: a renderer fallback requested several times, or after the window already replaced the renderer, created a stale
        // fallback; a failing fallback must report and close the window exactly once.
        t.Test("gated renderer: a fallback is created at most once, never after a replace, and a failure closes once", () =>
            Prop.ForAll(g => (Raises: g.Int(1, 5), ReplaceFirst: g.Chance(0.3), Throws: g.Chance(0.3)), x =>
            {
                var source = new GatedRenderer();
                var posted = new Queue<Action>();
                int created = 0, replaced = 0, failed = 0, closed = 0;
                var life = new GatedRendererLifetime();
                life.Replace(source);
                life.Watch(posted.Enqueue, _ => { created++; return x.Throws ? throw new InvalidOperationException("no cpu") : new GatedRenderer(); },
                    _ => replaced++, (_, _) => failed++, () => closed++);
                for (int i = 0; i < x.Raises; i++) source.Raise();
                if (x.ReplaceFirst) life.Replace(new GatedRenderer());
                while (posted.TryDequeue(out var a)) a();
                Assert.Equal(x.ReplaceFirst ? 0 : 1, created, "fallbacks created");
                Assert.Equal(1, source.Disposed, "source disposed once");
                Assert.Equal(x.ReplaceFirst || x.Throws ? 0 : 1, replaced, "replaced callbacks");
                Assert.Equal(!x.ReplaceFirst && x.Throws ? 1 : 0, closed, "close calls");
                Assert.Equal(closed, failed, "each failure reports and closes once");
            }));

        // ce5be04: the native emergency collection compared resident bytes plus the incoming page with the ceiling, so admitting
        // one large page below the ceiling ran a blocking full GC although nothing resident was over it.
        t.Test("atlas budget: no emergency collection while resident native pages stay within the ceiling", () =>
            Prop.ForAll(g => (Limit: g.Int(1, 64) << 20, Pages: g.List(0, 12, g => g.Int(256, 4096)), Incoming: g.Int(256, 4096)), x =>
            {
                var budget = new AtlasPageBudget(x.Limit);
                var residency = new AtlasResidency(null);
                foreach (int side in x.Pages)
                {
                    if (budget.Bytes + (long)side * side * 4 > budget.EmergencyCeiling) break;
                    budget.MakeRoom(AtlasTextureKind.Polychrome, side, residency, nativePage: true);
                    budget.Add(AtlasTextureKind.Polychrome, side);
                }
                Assert.True(budget.EmergencyCeiling >= 4096L * 4096 * 4 + x.Limit, "the ceiling leaves room for the largest page");
                budget.MakeRoom(AtlasTextureKind.Polychrome, x.Incoming, residency, nativePage: true);
                Assert.Equal(0, residency.EmergencyCollections, $"{budget.Bytes} resident bytes within the ceiling {budget.EmergencyCeiling} ran a full GC");
            }, cases: 100));
    });

    sealed class Factory(string name) : IRendererFactoryBackend
    {
        public string Name => name;
        public bool Supports(SurfaceKind kind) => false;
        public IRenderer CreateForSurface(PlatformSurface surface, IntSize devicePixels, float scaleFactor) => throw new NotSupportedException();
        public IRenderer CreateOffscreen(IntSize devicePixels, float scaleFactor) => throw new NotSupportedException();
    }

    sealed class GatedRenderer : IRenderer, IPresentGatedRenderer
    {
        public int Disposed;
        public RendererInfo Info => new("gated", "", "", "", false, "");
        public IPlatformAtlas Atlas => throw new NotSupportedException();
        public void Resize(IntSize devicePixels, float scaleFactor) { }
        public void Draw(Scene scene) { }
        public RgbaImage? Capture() => null;
        public void Dispose() => Disposed++;
        public Func<string?>? PresentPrecondition { get; set; }
        public string? PresentBlockedReason => null;
        public event Action<string>? FallbackRequested;
        public void Raise() => FallbackRequested?.Invoke("blocked");
    }
}
