using Gpx.ComponentKit;
using Gpx.ComponentKit.Base;
using Gpx.Components;
using Gpx.Headless;
using Gpx.Testing;

namespace Gpx.Core.Tests;

// Differential: kept component renders (ComponentElement, Window.ComponentMemo). Three apps run the same Kit gallery in a child
// view and the same operations. The oracle renders every view every frame (view reuse off) and refreshes the window after every
// operation; the second reuses views; the third reuses views and keeps the render of every Kit component (not only the ones
// Kit names, see KitState), so every Kit render effect (overlay requests, focus scopes, duplicate-id claims) must be replayed. After every operation, and after a sibling view notifies (so the gallery's tree is kept), the scenes,
// accessibility trees and focus must be equal.
static class DifferentialComponentMemoTests
{
    sealed class Ticker : IRender<Ticker>
    {
        public int Count;
        public IIntoElement Render(Window window, Context<Ticker> cx) => Ui.Div().W(60).H(20).Child($"tick {Count}");
    }

    sealed class RootView(Entity<Gallery> gallery, Entity<Ticker> ticker) : IRender<RootView>
    {
        public IIntoElement Render(Window window, Context<RootView> cx) =>
            Kit.Root(Ui.Div().Flex().FlexRow().Child(gallery).Child(ticker));
    }

    static readonly string[] Plans = ["free", "pro", "team"];
    static readonly string[] Fruit = ["apple", "banana", "cherry", "date"];
    static readonly DateOnly Today = new(2026, 3, 12);

    sealed class Gallery : IRender<Gallery>
    {
        public bool Checked, On, Dialog, Palette, Scoped;
        public string Plan = "free", Tab = "a", Select = "pro";
        public double Slider = 30, Number = 4;
        public DateOnly? Date = new(2026, 3, 3);
        public readonly DataGridState<int> Grid = new();
        public readonly IGridRows<int> Rows = GridRows.From(Enumerable.Range(0, 40).ToList());
        public readonly ListBoxState<string> List = new();
        public readonly TreeState<string> Tree = new();
        public Entity<TextInput>? Field, Area;
        public readonly List<string> Log = new();

        public IIntoElement Render(Window window, Context<Gallery> cx)
        {
            Field ??= TextInput.New(cx);
            Area ??= TextInput.NewMultiLine(cx, "first\nsecond");
            var self = cx.Entity;
            void Set(Action<Gallery> f, App app) => self.Update(app, (g, c) => { f(g); c.Notify(); });
            MenuItem[] Items(string name) =>
            [
                Kit.MenuLabel(name),
                Kit.MenuItem("New").OnSelect((_, _) => Log.Add(name + ":new")),
                Kit.MenuItem("Print").Disabled(),
                Kit.MenuSeparator(),
                Kit.MenuItem("Quit").OnSelect((_, _) => Log.Add(name + ":quit")),
            ];
            IReadOnlyList<string> Kids(string n) => n == "src" ? ["main.cs", "lib"] : n == "lib" ? ["a.cs"] : [];
            return Ui.Div().W(1100).Flex().FlexRow().FlexWrap().Gap(6).P(4)
                .Child(Kit.Button("Save").Id("save").OnClick((_, _, _) => Log.Add("save")))
                .Child(Kit.Checkbox("check", Checked).Label("Agree").OnChange((v, _, app) => Set(g => g.Checked = v, app)))
                .Child(Kit.Switch("switch", On).Label("Wifi").OnChange((v, _, app) => Set(g => g.On = v, app)))
                .Child(Kit.RadioGroup("plan", Plan).AriaLabel("Plan").Option("free", "Free").Option("pro", "Pro").Option("team", "Team")
                    .OnChange((v, _, app) => Set(g => g.Plan = v, app)))
                .Child(Ui.Div().W(160).Child(Kit.Slider("slider", Slider).AriaLabel("Volume").OnChange((v, _, app) => Set(g => g.Slider = v, app))))
                .Child(Ui.Div().W(120).Child(Kit.ProgressBar("progress", 40)))
                .Child(Kit.Expander("adv", "Advanced").Content(() => Ui.Div().Child("Hidden setting")))
                .Child(Ui.Div().W(200).H(60).Child(Kit.Splitter("split", Ui.Div().Child("left"), Ui.Div().Child("right"))))
                .Child(Ui.Div().W(140).Child(Kit.NumericUpDown("qty", Number).AriaLabel("Quantity").OnChange((v, _, app) => Set(g => g.Number = v, app))))
                .Child(Kit.Calendar("cal", Date).Today(Today).OnChange((v, _, app) => Set(g => g.Date = v, app)))
                .Child(Kit.DatePicker("due", Date).Today(Today).OnChange((v, _, app) => Set(g => g.Date = v, app)))
                .Child(Ui.Div().W(160).Child(Kit.TextField(Field).Label("Name")))
                .Child(Ui.Div().W(160).Child(Kit.TextArea(Area).Label("Notes").Height(Length.Px(60))))
                .Child(Kit.Tabs("tabs", Tab).Tab("a", "Alpha").Tab("b", "Beta").Tab("c", "Gamma")
                    .OnChange((v, _, app) => Set(g => g.Tab = v, app)))
                .Child(Kit.DropdownMenu("file", "File").Items(Items("file")))
                .Child(Kit.ContextMenu("ctx", Ui.Div().W(120).H(40).Child("Right-click")).Items(Items("ctx")))
                .Child(Kit.Dialog("dialog", Dialog).Title("Discard?").Description("Edits will be lost.")
                    .Child(Kit.Button("Keep").Id("keep"))
                    .OnOpenChange((v, _, app) => Set(g => g.Dialog = v, app)))
                .Child(Kit.Popover("pop", "Filters").Content(() => Ui.Div().Child("Archived").Child(Kit.Button("Apply").Id("apply"))))
                .Child(Kit.Tooltip("tip", Ui.Div().Child("Hover me"), "A hint"))
                .Child(Kit.Select("select", Select).AriaLabel("Tier").Option("free", "Free").Option("pro", "Pro").Option("team", "Team")
                    .OnChange((v, _, app) => Set(g => g.Select = v, app)))
                .Child(Kit.CommandPalette("palette", Palette)
                    .Commands(Kit.Command("Open file").OnRun((_, _) => Log.Add("open")), Kit.Command("Sort rows").OnRun((_, _) => Log.Add("sort")))
                    .OnOpenChange((v, _, app) => Set(g => g.Palette = v, app)))
                .Child(Ui.Div().W(300).Child(Kit.DataGrid("grid", Grid, Rows).Height(Length.Px(180))
                    .Column("Id", k => k.ToString()).Column("Name", k => "Row " + k)))
                .Child(Ui.Div().W(140).Child(Kit.ListBox("fruit", List, Fruit, f => f).Height(Length.Px(110))))
                .Child(Ui.Div().W(160).Child(Kit.Tree("files", Tree, ["src", "README.md"], Kids, n => n)))
                .Child(Kit.Button("Before").Id("before"))
                .Child(new FocusScope("scope", Ui.Div().FlexRow().Child(Kit.Button("In A").Id("in-a")).Child(Kit.Button("In B").Id("in-b")))
                    .Trap().Restore())
                .Child(Scoped ? new FocusScope("scope2", Ui.Div().Child(Kit.Button("In C").Id("in-c"))).Restore() : Ui.Div());
        }
    }

    sealed class Side : IDisposable
    {
        public readonly TestAppContext Cx;
        public readonly Window Window;
        public readonly Entity<Gallery> Gallery;
        public readonly Entity<Ticker> Ticker;
        public readonly bool Oracle;

        public Side(bool reuse, bool memoAll)
        {
            Oracle = !reuse;
            TextInput.DefaultBlinkInterval = null;
            Cx = TestAppContext.New(new Size(1200, 900));
            Entity<Gallery>? gallery = null; Entity<Ticker>? ticker = null;
            var handle = Cx.OpenWindow((window, app) =>
            {
                window.ViewReuse = reuse;
                window.SetComponentMemo(memoAll);
                if (memoAll)
                {
                    window.SetMemoComponents(static c => c.GetType().Assembly == typeof(Kit).Assembly);
                    window.CollectMemoHitTypes();
                }
                gallery = app.New(() => new Gallery());
                ticker = app.New(() => new Ticker());
                return app.New(() => new RootView(gallery, ticker));
            });
            Window = handle.Window;
            Gallery = gallery!;
            Ticker = ticker!;
            Cx.SimulateWindowActivation(true);
            Cx.Update(_ => Window.AccessibilityActive = true);
            Cx.RunUntilParked();
        }

        public void Settle()
        {
            if (Oracle) Cx.Update(_ => Window.Refresh());
            Cx.RunUntilParked();
        }

        public void Dispose() => Cx.Dispose();
    }

    abstract record Op
    {
        public abstract void Apply(Side s, AccessibilityTree oracleTree);
    }

    sealed record Tick : Op
    {
        public override void Apply(Side s, AccessibilityTree _) => s.Cx.Update(app => s.Ticker.Update(app, (t, c) => { t.Count++; c.Notify(); }));
    }

    sealed record Keys(string Keystrokes) : Op
    {
        public override void Apply(Side s, AccessibilityTree _) => s.Cx.SimulateKeystrokes(Keystrokes, s.Window);
    }

    // Clicks the center of the n-th node (mod the count) of the oracle's accessibility tree that has a size.
    sealed record ClickNode(int N, bool Right) : Op
    {
        public override void Apply(Side s, AccessibilityTree oracle)
        {
            var nodes = oracle.Nodes.Where(n => n.Bounds.Size.Width > 0 && n.Bounds.Size.Height > 0).ToList();
            if (nodes.Count == 0) return;
            var p = nodes[N % nodes.Count].Bounds.Center;
            s.Cx.SimulateClick(p, default, Right ? MouseButton.Right : MouseButton.Left, s.Window);
        }
    }

    sealed record ClickLabel(string Label) : Op
    {
        public override void Apply(Side s, AccessibilityTree oracle)
        {
            var node = oracle.Nodes.First(n => n.Label == Label);
            s.Cx.SimulateClick(node.Bounds.Center, default, MouseButton.Left, s.Window);
        }
    }

    sealed record SetModel(int Which, bool Value) : Op
    {
        public override void Apply(Side s, AccessibilityTree _) => s.Cx.Update(app => s.Gallery.Update(app, (g, c) =>
        {
            if (Which == 0) g.Dialog = Value; else if (Which == 1) g.Palette = Value; else g.Scoped = Value;
            c.Notify();
        }));
    }

    sealed record Move(float X, float Y) : Op
    {
        public override void Apply(Side s, AccessibilityTree _) => s.Cx.SimulateMouseMove(new Point(X, Y), null, default, s.Window);
    }

    // A wheel turn: lists under the point scroll with a paint-only frame, keeping their rows.
    sealed record Wheel(float X, float Y, float Dy) : Op
    {
        public override void Apply(Side s, AccessibilityTree _) => s.Cx.SimulateScroll(new Point(X, Y), new Point(0, Dy), default, s.Window);
    }

    static Op NextOp(Gen g) => g.Int(0, 11) switch
    {
        0 or 1 => new Tick(),
        2 or 3 or 4 => new ClickNode(g.Int(0, 400), g.Chance(0.15)),
        5 => new Keys(g.Pick("tab", "tab", "shift-tab", "escape", "enter", "space", "down", "up", "right", "left", "x", "home")),
        6 => new Keys(g.Pick("tab tab", "tab enter", "tab space", "down down enter", "tab tab tab")),
        7 => new SetModel(g.Int(0, 1), g.Bool()),
        8 => new Move(g.Float(0, 1100), g.Float(0, 800)),
        9 => new Wheel(g.Float(0, 1100), g.Float(0, 800), g.Pick(-60f, -25f, -10f, 15f, 40f)),
        _ => new Tick(),
    };

    static string Ax(Side s) => string.Join("\n", s.Window.AccessibilityTree.Nodes.Select(n => n.ToString()));

    static string Focus(Window w)
    {
        var s = w.InputSnapshot();
        var order = s.TabOrder.ToList();
        return $"focus {(s.Focused is { } f ? order.IndexOf(f) : -2)} of {order.Count}";
    }

    static void Check(string what, Side oracle, Side other)
    {
        Assert.Equal(string.Join("\n", Rows(oracle.Cx.Scene(oracle.Window)!)), string.Join("\n", Rows(other.Cx.Scene(other.Window)!)), what + ": scene");
        Assert.Equal(Ax(oracle), Ax(other), what + ": accessibility tree");
        Assert.Equal(Focus(oracle.Window), Focus(other.Window), what + ": focus");
        Assert.Equal(string.Join(",", oracle.Cx.Update(app => oracle.Gallery.Read(app).Log)),
            string.Join(",", other.Cx.Update(app => other.Gallery.Read(app).Log)), what + ": handled");
    }

    static void Run(List<Op> ops, HashSet<Type>? hits = null)
    {
        using var oracle = new Side(reuse: false, memoAll: false);
        using var reused = new Side(reuse: true, memoAll: false);
        using var memo = new Side(reuse: true, memoAll: true);
        Side[] sides = [oracle, reused, memo];
        // Two ticks first, so the gallery's tree is kept and its components recorded before the operations start.
        List<Op> all = [new Tick(), new Tick(), .. ops];
        for (int i = 0; i < all.Count; i++)
        {
            var tree = oracle.Window.AccessibilityTree;
            foreach (var s in sides) { all[i].Apply(s, tree); s.Settle(); }
            Check($"step {i} ({all[i]})", oracle, reused);
            Check($"step {i} ({all[i]}), memo", oracle, memo);
            foreach (var s in sides) { new Tick().Apply(s, tree); s.Settle(); }
            Check($"step {i} ({all[i]}) + tick", oracle, reused);
            Check($"step {i} ({all[i]}) + tick, memo", oracle, memo);
        }
        Assert.True(memo.Window.ComponentMemoHits > 0, "the memo side kept component renders");
        if (hits is not null) foreach (var t in memo.Window.MemoHitTypes!) hits.Add(t.IsGenericType ? t.GetGenericTypeDefinition() : t);
    }

    static List<string> Rows(Scene scene) => SceneComparison.Rows(scene);

    [System.Diagnostics.CodeAnalysis.UnconditionalSuppressMessage("Trimming", "IL2026", Justification = "Lists the Kit component types the test must cover.")]
    static HashSet<Type> KitComponentTypes() => typeof(Kit).Assembly.GetTypes()
        .Where(t => typeof(IRenderOnce).IsAssignableFrom(t) && !t.IsAbstract && !t.IsInterface)
        .Select(t => t.IsGenericType ? t.GetGenericTypeDefinition() : t).ToHashSet();

    public static void Register(TestRegistry tests) => tests.Group("differential", tests =>
    {
        tests.Test("component memo: random clicks, keys, wheel turns, dialogs and ticks over every Kit component draw, name and focus what rendering every view every frame does", () =>
        {
            var hits = new HashSet<Type>();
            Prop.ForAll(g => g.List(4, 14, NextOp), ops => Run(ops, hits), cases: 24);
            // Every Kit component type kept its render at least once, so the comparison covered each one's effects.
            var kit = KitComponentTypes();
            var missing = kit.Where(t => !hits.Contains(t)).Select(t => t.Name).OrderBy(n => n).ToList();
            Assert.True(missing.Count == 0, $"Kit components never kept: {string.Join(", ", missing)}");
        });

        // A modal dialog opened by its model, then kept while a sibling notifies: its scrim and panel stay up, Tab stays in it.
        tests.Test("component memo: an open Kit dialog in a kept gallery keeps its overlay and traps Tab", () =>
            Run([new SetModel(0, true), new Tick(), new Keys("tab"), new Tick(), new Keys("tab"), new Keys("shift-tab"), new SetModel(0, false), new Tick()]));

        // A render that changes app state some other way than through a render effect is not kept: run again every frame, it
        // makes the change every frame, as on the side that renders every view.
        foreach (var kind in Enum.GetValues<Change>())
            tests.Test($"component memo: a render that makes a change ({kind}) is never kept", () => Changing(kind));


        tests.Test("component memo: a Kit data grid in a kept view keeps its render by default and draws what rendering it does", GridByDefault);

        // The buttons in a trapped scope register with it while they render: kept, they register again, so Tab cycles them.
        // The focused button in a restoring scope is kept for two frames before the scope goes away: focus still goes back to
        // what had it before the scope mounted.
        tests.Test("component memo: a Kit focus scope whose focused button was kept gives focus back when it unmounts", () =>
            Run([new ClickLabel("Before"), new SetModel(2, true), new Tick(), new ClickLabel("In C"), new Tick(), new Tick(), new SetModel(2, false), new Tick(), new Keys("tab")]));

        tests.Test("component memo: Tab cycles a trapped Kit focus scope whose buttons were kept", () =>
            Run([new ClickLabel("In A"), new Tick(), new Tick(), new Keys("tab"), new Tick(), new Keys("tab"), new Keys("shift-tab")]));

        tests.Test("component memo: a kept render shows a changed entity it read, and its view does not replay old paint", EntityRead);
        tests.Test("component memo: a kept render shows a scroll offset it read once the offset moved", ScrollRead);
        tests.Test("component memo: lines a kept render shaped stay cached", KeptLines);
        tests.Test("component memo: a component laid out by another component's render runs its effects every frame", Nested);

        // Two kept components claiming one id must still throw, as two rendered ones do.
        tests.Test("component memo: a duplicate Kit id next to a kept component still throws", DuplicateId);

        tests.Test("kept list rows: rows that read an entity are kept on ticks, a scroll builds the new row only, a change builds them again", RowRead);
        tests.Test("kept list rows: a row build that makes a change is never kept", RowChange);
        tests.Test("kept list rows: kept rows run their render effects again, once per visible row and frame", RowEffects);
        tests.Test("kept list rows: a callback that skips indexes draws what rendering does while scrolling", RowGaps);
        tests.Test("kept list rows: the measured row follows an entity it read", MeasureRead);
        tests.Test("kept list rows: the measured row follows the list's width", MeasureWidth);
        tests.Test("kept list rows: the measured row follows the rem size", MeasureRem);
        tests.Test("kept list rows: variable scroll builds and lays out just the entering row", VariableScroll);
        tests.Test("kept list rows: notifying one variable row rebuilds only it", VariableNotify);
        tests.Test("kept list rows: uniform scroll lays out just the entering row", UniformScroll);
        tests.Test("kept list rows: variable rows match fresh pixels across edits and scrolls", VariablePixels);
        tests.Test("kept list rows: RefreshPaint builds the rows again", RowRefreshPaint);
        tests.Test("kept list rows: without view reuse, or in a list a view renders itself, every frame builds every row", RowsNotKept);
    });

    // The button is in the kept tree. The list row is built in prepaint, which runs again whenever the view moves (the ticker
    // in front of it widens every tick), and shows a second button with the same id once Second is set. Setting it notifies
    // nothing, so the view's render is kept and the kept button claims its id from its recorded render, then the row claims it.
    sealed class Dup : IRender<Dup>
    {
        public bool Second;
        public IIntoElement Render(Window window, Context<Dup> cx) => Ui.Div().W(200).Child(Kit.Button("One").Id("same"))
            .Child(Ui.UniformList<IIntoElement>("rows", 2, (range, _, _) => Enumerable.Range(range.Start, range.Count)
                .Select(i => i == 1 && Second ? (IIntoElement)Ui.Div().H(30).Child(Kit.Button("Two").Id("same")) : Ui.Div().H(30).Child("row " + i)))
                .H(Length.Px(80)));
    }

    sealed class Widening : IRender<Widening>
    {
        public int Count;
        public IIntoElement Render(Window window, Context<Widening> cx) => Ui.Div().W(20 + Count).H(20);
    }

    sealed class DupRoot(Entity<Widening> ticker, Entity<Dup> dup) : IRender<DupRoot>
    {
        public IIntoElement Render(Window window, Context<DupRoot> cx) => Ui.Div().Flex().FlexRow().Child(ticker).Child(dup);
    }

    static void DuplicateId()
    {
        using var cx = TestAppContext.New(new Size(300, 200));
        Entity<Dup>? dup = null;
        Entity<Widening>? ticker = null;
        Window? win = null;
        cx.OpenWindow((window, app) =>
        {
            win = window;
            window.SetMemoComponents(static c => c.GetType().Assembly == typeof(Kit).Assembly);
            dup = app.New(() => new Dup());
            ticker = app.New(() => new Widening());
            return app.New(() => new DupRoot(ticker, dup));
        });
        cx.RunUntilParked();
        void Tick() { cx.Update(app => ticker!.Update(app, (t, c) => { t.Count++; c.Notify(); })); cx.RunUntilParked(); }
        Tick();
        Tick();
        int hits = win!.ComponentMemoHits;
        Tick();
        Assert.True(win.ComponentMemoHits > hits, "the button's render is kept on tick frames");
        var error = Assert.Throws<InvalidOperationException>(() =>
        {
            cx.Update(app => dup!.Read(app).Second = true);
            Tick();
        });
        Assert.True(error.Message.Contains("'same'"), error.Message);
        // Control: without the kept button the row's button alone claims the id.
        cx.Update(app => dup!.Read(app).Second = false);
    }

    // A component (kept like a Kit one through the test hook) whose render makes one kind of change each time it runs.
    // (A render that refreshes the window, requests an animation frame or sets a global makes the next frame render its view
    // again, so its component is a new instance and nothing is kept either way.)
    enum Change { Defer, Notify, NewEntity, FocusHandle, Observe, Spawn, BindKeys }

    sealed class Counter { public int Count; }

    sealed class Changer(Change kind, Entity<Counter> counter, Entity<Counter> other) : IRenderOnce
    {
        public IIntoElement Render(Window window, App cx)
        {
            void Bump(App app) => counter.Update(app, (c, _) => c.Count++);
            switch (kind)
            {
                case Change.Defer: cx.Defer(Bump); break;
                case Change.Notify: Bump(cx); other.Notify(cx); break;
                case Change.NewEntity: Bump(cx); cx.New(() => new Counter()); break;
                case Change.FocusHandle: Bump(cx); cx.FocusHandle(); break;
                case Change.Observe: Bump(cx); cx.Observe(other, (_, _) => { }).Dispose(); break;
                case Change.Spawn: Bump(cx); cx.Spawn(_ => Task.CompletedTask); break;
                case Change.BindKeys: Bump(cx); cx.BindKeys([]); break;
            }
            return Ui.Div().W(40).H(10);
        }
    }

    sealed class ChangerPane(Change kind, Entity<Counter> counter, Entity<Counter> other) : IRender<ChangerPane>
    {
        public IIntoElement Render(Window window, Context<ChangerPane> cx) => Ui.Div().Child(new Changer(kind, counter, other));
    }

    sealed class ChangerRoot(Entity<ChangerPane> pane, Entity<Ticker> ticker) : IRender<ChangerRoot>
    {
        public IIntoElement Render(Window window, Context<ChangerRoot> cx) => Ui.Div().Flex().FlexRow().Child(pane).Child(ticker);
    }

    static void Changing(Change kind)
    {
        // The counter counts the renders that ran: on the memo side, a kept render would not count.
        (TestAppContext Cx, Window Window, Entity<Counter> Counter, Entity<Ticker> Ticker) Open(bool memo)
        {
            var cx = TestAppContext.New(new Size(200, 100));
            Entity<Counter>? counter = null; Entity<Ticker>? ticker = null;
            var handle = cx.OpenWindow((window, app) =>
            {
                window.ViewReuse = true;
                window.SetComponentMemo(memo);
                window.SetMemoComponents(static c => c is Changer);
                counter = app.New(() => new Counter());
                var other = app.New(() => new Counter());
                ticker = app.New(() => new Ticker());
                return app.New(() => new ChangerRoot(app.New(() => new ChangerPane(kind, counter, other)), ticker));
            });
            cx.RunUntilParked();
            return (cx, handle.Window, counter!, ticker!);
        }
        var plain = Open(memo: false);
        var memo = Open(memo: true);
        try
        {
            for (int i = 0; i < 5; i++)
            {
                foreach (var s in new[] { plain, memo })
                {
                    s.Cx.Update(app => s.Ticker.Update(app, (t, c) => { t.Count++; c.Notify(); }));
                    s.Cx.RunUntilParked();
                }
                int want = plain.Cx.Update(app => plain.Counter.Read(app).Count);
                int got = memo.Cx.Update(app => memo.Counter.Read(app).Count);
                Assert.Equal(want, got, $"tick {i}: renders that made the change");
            }
            Assert.Equal(0, memo.Window.ComponentMemoHits, "no render was kept");
            Assert.True(memo.Window.ComponentMemoRecords > 0, "the component was recorded");
        }
        finally { plain.Cx.Dispose(); memo.Cx.Dispose(); }
    }

    sealed class GridPane : IRender<GridPane>
    {
        public readonly DataGridState<int> Grid = new();
        public readonly IGridRows<int> Rows = GridRows.From(Enumerable.Range(0, 60).ToList());
        public IIntoElement Render(Window window, Context<GridPane> cx) => Ui.Div().W(320).Child(Kit.DataGrid("grid", Grid, Rows).Height(Length.Px(200))
            .Column("Id", k => k.ToString()).Column("Name", k => "Row " + k));
    }

    sealed class GridRoot(Entity<GridPane> pane, Entity<Ticker> ticker) : IRender<GridRoot>
    {
        public IIntoElement Render(Window window, Context<GridRoot> cx) => Kit.Root(Ui.Div().Flex().FlexRow().Child(pane).Child(ticker));
    }

    // Without the test hook: Kit names DataGrid (KitState), so a window keeps its render by default. Clicks, keys and scrolls in the
    // grid draw and focus what reuse-off does.
    static void GridByDefault()
    {
        (TestAppContext Cx, Window Window, Entity<Ticker> Ticker) Open(bool reuse)
        {
            var cx = TestAppContext.New(new Size(500, 300));
            Entity<Ticker>? ticker = null;
            var handle = cx.OpenWindow((window, app) =>
            {
                window.ViewReuse = reuse;
                ticker = app.New(() => new Ticker());
                return app.New(() => new GridRoot(app.New(() => new GridPane()), ticker));
            });
            cx.RunUntilParked();
            return (cx, handle.Window, ticker!);
        }
        var plain = Open(reuse: false);
        var kept = Open(reuse: true);
        try
        {
            Action<TestAppContext, Window>[] ops =
            [
                (c, w) => { },
                (c, w) => c.SimulateClick(new Point(60, 90), default, MouseButton.Left, w),
                (c, w) => c.SimulateKeystrokes("down down right", w),
                (c, w) => c.SimulateScroll(new Point(100, 120), new Point(0, -90), default, w),
                (c, w) => c.SimulateKeystrokes("shift-down", w),
            ];
            for (int i = 0; i < ops.Length; i++)
            {
                foreach (var (c, w, t, oracle) in new[] { (plain.Cx, plain.Window, plain.Ticker, true), (kept.Cx, kept.Window, kept.Ticker, false) })
                {
                    ops[i](c, w);
                    if (oracle) c.Update(_ => w.Refresh());
                    c.RunUntilParked();
                    for (int k = 0; k < 2; k++)
                    {
                        c.Update(app => t.Update(app, (x, cc) => { x.Count++; cc.Notify(); }));
                        if (oracle) c.Update(_ => w.Refresh());
                        c.RunUntilParked();
                    }
                }
                Assert.Equal(string.Join("\n", Rows(plain.Cx.Scene(plain.Window)!)), string.Join("\n", Rows(kept.Cx.Scene(kept.Window)!)), $"op {i}: scene");
                Assert.Equal(Focus(plain.Window), Focus(kept.Window), $"op {i}: focus");
            }
            Assert.True(kept.Window.ComponentMemoHits > 0, "the grid's render was kept on tick frames");
        }
        finally { plain.Cx.Dispose(); kept.Cx.Dispose(); }
    }

    // Shared harness for the small cases below: a pane view holding one test component next to a ticker, run with memo off
    // (oracle: reuse off, refreshed after every step) and with the test component kept through the hook.
    sealed class Model { public int Value; }

    sealed class Probe(Func<Window, App, IIntoElement> render) : IRenderOnce
    {
        public IIntoElement Render(Window window, App cx) => render(window, cx);
    }

    // flex: the pane takes what the ticker leaves of 360 px, so every step narrows it by a pixel.
    sealed class ProbePane(Func<Window, App, IIntoElement> body, bool flex) : IRender<ProbePane>
    {
        public IIntoElement Render(Window window, Context<ProbePane> cx) =>
            (flex ? Ui.Div().Flex1().MinW(Length.Px(0)) : Ui.Div().W(300)).Child(new Probe(body));
    }

    sealed class ProbeRoot(Entity<ProbePane> pane, Entity<Widening> ticker, bool flex) : IRender<ProbeRoot>
    {
        public IIntoElement Render(Window window, Context<ProbeRoot> cx)
        {
            var root = Ui.Div().Flex().FlexRow();
            if (flex) root.W(360);
            return root.Child(pane).Child(ticker);
        }
    }

    sealed class ProbeSide : IDisposable
    {
        public readonly TestAppContext Cx;
        public readonly Window Window;
        public readonly Entity<Widening> Ticker;
        readonly bool _oracle;

        public ProbeSide(bool memo, Func<Window, App, IIntoElement> body, bool flex = false)
        {
            _oracle = !memo;
            Cx = TestAppContext.New(new Size(500, 300));
            Entity<Widening>? ticker = null;
            var handle = Cx.OpenWindow((window, app) =>
            {
                window.ViewReuse = memo;
                // The oracle renders every view every frame and keeps nothing, not even within a frame.
                if (memo) window.SetMemoComponents(static c => c is Probe);
                ticker = app.New(() => new Widening());
                return app.New(() => new ProbeRoot(app.New(() => new ProbePane(body, flex)), ticker, flex));
            });
            Window = handle.Window;
            Ticker = ticker!;
            Cx.RunUntilParked();
        }

        public void Step(Action<App>? change = null)
        {
            Cx.Update(app =>
            {
                change?.Invoke(app);
                Ticker.Update(app, (t, c) => { t.Count++; c.Notify(); });
            });
            if (_oracle) Cx.Update(_ => Window.Refresh());
            Cx.RunUntilParked();
        }

        public void Scroll(float dy) { Cx.SimulateScroll(new Point(50, 30), new Point(0, dy), default, Window); Cx.RunUntilParked(); }
        public string Scene() => string.Join("\n", Rows(Cx.Scene(Window)!));
        public void Dispose() => Cx.Dispose();
    }

    // ---------------------------------------------------------------- kept list rows

    // A 60 px list of rows 10 px high built by row (a UniformList inside the probe, so it keeps its rows).
    static IIntoElement List(Func<int, Window, App, IIntoElement?> row, int count = 40) =>
        Ui.UniformList<IIntoElement>("rows", count, (range, w, app) =>
        {
            var items = new List<IIntoElement>();
            foreach (int i in range) if (row(i, w, app) is { } r) items.Add(r);
            return items;
        }).H(Length.Px(60));

    // Each side keeps its own model, created by the probe's first render.
    sealed class SideModel { public Entity<Model>? Model; public int Built; public int Untracked; public List<int> Log = new(); }

    static IIntoElement ColorRow(int i, int value) => Ui.Div().H(10).W(100).Bg(Color(i + value));

    static void VariableScroll()
    {
        var state = new ListState(5000);
        var built = new List<int>();
        using var cx = H.Window(out var h, (_, _, _) => Ui.List(state, (i, _, _) =>
        {
            built.Add(i);
            return Ui.Div().H(i % 2 == 0 ? 20 : 30).W(100).Child($"row {i}");
        }).SizeFull(), 100, 95);
        h.Window.Diagnostics.ProfileFrames = true;
        built.Clear();
        state.ScrollBy(20);
        cx.RunUntilParked();
        Assert.SequenceEqual(new[] { 4 }, built, $"built: {string.Join(',', built)}");
        var p = h.Window.Diagnostics.LastProfile!;
        Assert.True(p.PaintOnly && p.LayoutVisits is > 0 and < 12, $"one new row with text: {p}");
        state.ScrollBy(1);
        cx.RunUntilParked();
        Assert.Equal(0, h.Window.Diagnostics.LastProfile!.LayoutVisits, "same four rows at a new offset");
    }

    static void VariableNotify()
    {
        var state = new ListState(40);
        var built = new List<int>();
        Entity<Model>[]? models = null;
        using var cx = H.Window(out var h, (_, _, app) =>
        {
            models ??= Enumerable.Range(0, 40).Select(_ => app.New(() => new Model())).ToArray();
            return Ui.List(state, (i, _, c) =>
            {
                built.Add(i);
                return Ui.Div().H(10 + models[i].Read(c).Value);
            }).SizeFull();
        }, 100, 60);
        h.Window.Diagnostics.ProfileFrames = true;
        built.Clear();
        cx.UpdateAndDrain(app => models![2].Update(app, (m, c) => { m.Value = 3; c.Notify(); }));
        Assert.SequenceEqual(new[] { 2 }, built, $"built: {string.Join(',', built)}");
        Assert.Equal(33f, state.BoundsForItem(3)!.Value.Top);
        Assert.Equal(1, h.Window.Diagnostics.LastProfile!.LayoutVisits, "one changed leaf");
    }

    static void UniformScroll()
    {
        using var memo = new ProbeSide(true, (_, _) => List((i, _, _) => ColorRow(i, 0)));
        memo.Step();
        memo.Step();
        memo.Window.Diagnostics.ProfileFrames = true;
        memo.Scroll(-10);
        Assert.Equal(1, memo.Window.Diagnostics.LastProfile!.LayoutVisits, "one new leaf");
    }

    static void VariablePixels()
    {
        var a = new ListState(100);
        var b = new ListState(100);
        int revision = 0, built = 0;
        IIntoElement Body(ListState state) => Ui.List(state, (i, _, _) =>
        {
            if (state == b) built++;
            return Ui.Div().Id(i).WFull().H(15 + i % 3 + revision).Bg(Color(i + revision)).Child($"row {i}, v{revision}");
        }).H(Length.Px(100));
        using var plain = new ProbeSide(false, (_, _) => Body(a));
        using var memo = new ProbeSide(true, (_, _) => Body(b));
        var random = new Random(421);
        for (int step = 0; step < 24; step++)
        {
            float delta = random.Next(-10, 30);
            if (step % 5 == 4) revision++;
            int before = built;
            foreach (var (side, list) in new[] { (plain, a), (memo, b) })
            {
                if (step % 5 == 4)
                {
                    if (step == 4) list.Splice(0, 1, 2);
                    else if (step == 9) list.Reset(100);
                    else if (step == 14) side.Window.RefreshPaint();
                    else list.Remeasure();
                }
                else list.ScrollBy(delta);
                side.Cx.RunUntilParked();
            }
            Assert.Equal(plain.Scene(), memo.Scene(), $"step {step}: scene");
            Assert.True(plain.Cx.Capture(plain.Window)!.Pixels.AsSpan().SequenceEqual(memo.Cx.Capture(memo.Window)!.Pixels), $"step {step}: pixels");
            if (step == 1) Assert.True(built - before < b.VisibleRange.Count, "the comparison exercised kept rows");
        }
    }

    // Rows read a model while they are built; the probe's render does not. Ticks keep every row, a one-row scroll builds only
    // the row that came into view, a model change builds every visible row again; every frame draws what rendering does.
    static void RowRead()
    {
        var a = new SideModel(); var b = new SideModel();
        IIntoElement Body(SideModel m, App app)
        {
            m.Model ??= app.New(() => new Model());
            var model = m.Model;
            return List((i, _, app2) => { m.Built++; m.Log.Add(i); return ColorRow(i, model.Read(app2).Value); });
        }
        using var plain = new ProbeSide(false, (_, app) => Body(a, app));
        using var memo = new ProbeSide(true, (_, app) => Body(b, app));
        for (int i = 0; i < 12; i++)
        {
            int built = b.Built;
            if (i % 3 == 1) { plain.Scroll(-10); memo.Scroll(-10); }
            Action<App>? Change(SideModel m) => i % 3 == 2 ? app => m.Model!.Update(app, (x, c) => { x.Value++; c.Notify(); }) : null;
            plain.Step(Change(a));
            memo.Step(Change(b));
            Assert.Equal(plain.Scene(), memo.Scene(), $"step {i}: scene");
            if (i < 3) continue;
            if (i % 3 == 0) Assert.Equal(built, b.Built, $"step {i}: a tick builds no row ({string.Join(",", b.Log.Skip(built))}) after {string.Join(",", b.Log.Take(built).TakeLast(12))}");
            if (i % 3 == 1) Assert.True(b.Built - built <= 2, $"step {i}: a one-row scroll builds the new row only: {b.Built - built}");
            if (i % 3 == 2) Assert.True(b.Built - built >= 6, $"step {i}: a model change builds the visible rows again: {b.Built - built}");
        }
    }

    // A row build that changes app state some other way than through a render effect is never kept: a one-row scroll builds
    // every visible row again.
    static void RowChange()
    {
        var b = new SideModel();
        using var memo = new ProbeSide(true, (_, _) => List((i, _, app) => { b.Built++; app.New(() => new Model()); return ColorRow(i, 0); }));
        for (int i = 0; i < 6; i++)
        {
            memo.Step();
            int built = b.Built;
            memo.Scroll(-10);
            if (i >= 2) Assert.True(b.Built - built >= 6, $"step {i}: every visible row was built: {b.Built - built}");
        }
    }

    // Rows record a render effect: kept rows run it again, so it runs once per visible row and frame, as rendering does.
    static void RowEffects()
    {
        int plainRuns = 0, memoRuns = 0;
        IIntoElement Body(Action bump) => List((i, w, _) => { w.RenderEffect(bump, static (f, _, _) => f()); return ColorRow(i, 0); });
        using var plain = new ProbeSide(false, (_, _) => Body(() => plainRuns++));
        using var memo = new ProbeSide(true, (_, _) => Body(() => memoRuns++));
        for (int i = 0; i < 8; i++)
        {
            int p0 = plainRuns, m0 = memoRuns;
            if (i % 2 == 1) { plain.Scroll(-10); memo.Scroll(-10); p0 = plainRuns; m0 = memoRuns; }
            plain.Step();
            memo.Step();
            Assert.Equal(plainRuns - p0, memoRuns - m0, $"step {i}: effects run");
            Assert.Equal(plain.Scene(), memo.Scene(), $"step {i}: scene");
        }
    }

    // The callback returns no row for odd indexes: rows are not matched to indexes on the next frame.
    static void RowGaps()
    {
        IIntoElement Body() => List((i, _, _) => i % 2 == 0 ? ColorRow(i, 0) : null);
        using var plain = new ProbeSide(false, (_, _) => Body());
        using var memo = new ProbeSide(true, (_, _) => Body());
        for (int i = 0; i < 8; i++)
        {
            plain.Scroll(-10); memo.Scroll(-10);
            plain.Step(); memo.Step();
            Assert.Equal(plain.Scene(), memo.Scene(), $"step {i}: scene");
        }
    }

    // The measured row's height follows a model it read.
    static void MeasureRead()
    {
        var a = new SideModel(); var b = new SideModel();
        IIntoElement Body(SideModel m, App app)
        {
            m.Model ??= app.New(() => new Model());
            var model = m.Model;
            return List((i, _, app2) => Ui.Div().H(8 + model.Read(app2).Value % 3 * 4).W(100).Bg(Color(i)));
        }
        using var plain = new ProbeSide(false, (_, app) => Body(a, app));
        using var memo = new ProbeSide(true, (_, app) => Body(b, app));
        for (int i = 0; i < 8; i++)
        {
            Action<App>? Change(SideModel m) => i % 2 == 1 ? app => m.Model!.Update(app, (x, c) => { x.Value++; c.Notify(); }) : null;
            plain.Step(Change(a));
            memo.Step(Change(b));
            Assert.Equal(plain.Scene(), memo.Scene(), $"step {i}: scene");
        }
    }

    // Rows of wrapping text in a pane that narrows by a pixel a step: the measured height follows the width.
    static void MeasureWidth()
    {
        const string words = "ab cd ef gh ij kl mn op qr st uv wx yz ab cd ef gh ij kl mn op qr st uv wx yz ab cd ef gh ij kl mn op qr st uv wx yz ab cd";
        IIntoElement Body() => List((i, _, _) => Ui.Div().W(Length.Full).Bg(Color(i)).Child(words));
        using var plain = new ProbeSide(false, (_, _) => Body(), flex: true);
        using var memo = new ProbeSide(true, (_, _) => Body(), flex: true);
        var heights = new HashSet<string>();
        for (int i = 0; i < 80; i++)
        {
            plain.Step();
            memo.Step();
            var scene = memo.Scene();
            Assert.Equal(plain.Scene(), scene, $"step {i}: scene");
            heights.Add(scene.Split('\n')[0].Split(' ')[2]);
        }
        Assert.True(heights.Count > 1, "the first row's height changed while the pane narrowed: " + string.Join(", ", heights));

        // A list in a column (Kit's DataGrid list flexes in one) is measured at no width in layout, which sizes its height, and
        // at its width in prepaint, which sizes its rows, in the same frame; ticks keep both.
        var built = new SideModel();
        IIntoElement Column(SideModel m) => Ui.Div().Flex().FlexCol().H(200).Child(Ui.UniformList<IIntoElement>("rows", 2, (range, _, _) =>
            {
                var items = new List<IIntoElement>();
                foreach (int i in range) { m.Built++; items.Add(Ui.Div().W(Length.Full).Bg(Color(i)).Child(words)); }
                return items;
            }));
        using var plainColumn = new ProbeSide(false, (_, _) => Column(new SideModel()));
        using var memoColumn = new ProbeSide(true, (_, _) => Column(built));
        for (int i = 0; i < 4; i++)
        {
            int b0 = built.Built;
            plainColumn.Step();
            memoColumn.Step();
            Assert.Equal(plainColumn.Scene(), memoColumn.Scene(), $"column step {i}: scene");
            if (i > 0) Assert.Equal(b0, built.Built, $"column step {i}: a tick builds no row");
        }
    }

    // Rows sized in rems: a rem change keeps the probe and its list, and the measured height follows it.
    static void MeasureRem()
    {
        IIntoElement Body() => List((i, _, _) => Ui.Div().H(Length.Rems(0.75f)).W(100).Bg(Color(i)));
        using var plain = new ProbeSide(false, (_, _) => Body());
        using var memo = new ProbeSide(true, (_, _) => Body());
        foreach (var rem in new[] { 16f, 20f, 20f, 12f, 12f, 16f })
        {
            plain.Step(_ => plain.Window.RemSize = rem);
            memo.Step(_ => memo.Window.RemSize = rem);
            Assert.Equal(plain.Scene(), memo.Scene(), $"rem {rem}: scene");
        }
    }

    // A row reads a field no entity tracks; the app changes it and calls RefreshPaint, the documented way to show it.
    static void RowRefreshPaint()
    {
        var a = new SideModel(); var b = new SideModel();
        IIntoElement Body(SideModel m) => List((i, _, _) => ColorRow(i, m.Untracked));
        using var plain = new ProbeSide(false, (_, _) => Body(a));
        using var memo = new ProbeSide(true, (_, _) => Body(b));
        for (int i = 0; i < 6; i++)
        {
            foreach (var (s, m) in new[] { (plain, a), (memo, b) })
            {
                s.Step();
                if (i % 2 == 1) { s.Cx.Update(_ => { m.Untracked++; s.Window.RefreshPaint(); }); s.Cx.RunUntilParked(); }
            }
            Assert.Equal(plain.Scene(), memo.Scene(), $"step {i}: scene");
        }
    }

    // Without view reuse, and in a list that no keepable component built, every frame builds every visible row.
    static void RowsNotKept()
    {
        var off = new SideModel();
        using var noReuse = new ProbeSide(false, (_, _) => List((i, _, _) => { off.Built++; return ColorRow(i, 0); }));
        int outside = 0;
        using var cx = TestAppContext.New(new Size(500, 300));
        Entity<Widening>? ticker = null;
        var win = cx.OpenWindow((window, app) =>
        {
            window.ViewReuse = true;
            ticker = app.New(() => new Widening());
            return app.New(() => new ListView(ticker, List((i, _, _) => { outside++; return ColorRow(i, 0); })));
        }).Window;
        cx.RunUntilParked();
        for (int i = 0; i < 4; i++)
        {
            int b0 = off.Built, b1 = outside;
            noReuse.Step();
            cx.SimulateScroll(new Point(50, 30), new Point(0, -10), default, win);
            cx.RunUntilParked();
            cx.Update(app => ticker!.Update(app, (t, c) => { t.Count++; c.Notify(); }));
            cx.RunUntilParked();
            if (i == 0) continue;
            Assert.True(off.Built - b0 >= 6, $"step {i}: view reuse off builds every row: {off.Built - b0}");
            Assert.True(outside - b1 >= 12, $"step {i}: a list a view renders builds every row on the scroll and the tick: {outside - b1}");
        }
    }

    // A view that renders a list itself (made once, so the same list on every render).
    sealed class ListView(Entity<Widening> ticker, IIntoElement list) : IRender<ListView>
    {
        public IIntoElement Render(Window window, Context<ListView> cx) => Ui.Div().Flex().FlexRow().Child(Ui.Div().W(300).Child(list)).Child(ticker);
    }

    static void EntityRead()
    {
        // The probe reads the model while it renders; its pane's Render does not, so the pane's tree is kept. Its box keeps its
        // size, so only what the probe read tells the pane's replay that its paint changed.
        Entity<Model>? a = null, b = null;
        using var plain = new ProbeSide(false, (w, app) => Ui.Div().W(120).H(20).Bg(Color(a?.Read(app).Value ?? 0)));
        using var memo = new ProbeSide(true, (w, app) => Ui.Div().W(120).H(20).Bg(Color(b?.Read(app).Value ?? 0)));
        a = plain.Cx.Update(app => app.New(() => new Model()));
        b = memo.Cx.Update(app => app.New(() => new Model()));
        for (int i = 0; i < 8; i++)
        {
            Action<App>? Change(Entity<Model> m) => i % 3 == 2 ? app => m.Update(app, (x, c) => { x.Value++; c.Notify(); }) : null;
            plain.Step(Change(a));
            memo.Step(Change(b));
            Assert.Equal(plain.Scene(), memo.Scene(), $"step {i}: scene");
        }
        Assert.True(memo.Window.ComponentMemoHits > 0, "the probe was kept between changes");
    }

    static Rgba Color(int i) => (i % 3) switch { 0 => Rgba.FromRgb(0x1f77b4), 1 => Rgba.FromRgb(0xff7f0e), _ => Rgba.FromRgb(0x2ca02c) };

    static void ScrollRead()
    {
        var hp = new ScrollHandle();
        var hm = new ScrollHandle();
        // The scroll area is in the probe's tree; the probe's color shows the offset it read while rendering.
        IIntoElement Body(ScrollHandle h) => Ui.Div().Child(Ui.Div().W(60).H(16).Bg(Color((int)(-h.Offset.Y / 10))))
            .Child(Ui.Div().Id("scroll").W(200).H(60).OverflowYScroll().TrackScroll(h).Child(Ui.Div().W(200).H(400)));
        using var plain = new ProbeSide(false, (_, _) => Body(hp));
        using var memo = new ProbeSide(true, (_, _) => Body(hm));
        for (int i = 0; i < 6; i++)
        {
            foreach (var s in new[] { plain, memo })
            {
                if (i % 2 == 1) { s.Cx.SimulateScroll(new Point(50, 50), new Point(0, -10), default, s.Window); s.Cx.RunUntilParked(); }
                s.Step();
            }
            Assert.Equal(plain.Scene(), memo.Scene(), $"step {i}: scene");
        }
        Assert.True(hm.Offset.Y < 0, "the probe's area scrolled");
        Assert.True(memo.Window.ComponentMemoHits > 0, "the probe was kept between scrolls");
    }

    static void KeptLines()
    {
        Entity<Model>? m = null;
        var runs = new[] { new TextRun(15, new Font(Font.SystemUi), Rgba.Black) };
        using var memo = new ProbeSide(true, (w, app) =>
        {
            int v = m?.Read(app).Value ?? 0;
            app.TextSystem.ShapeLine("kept line 12345", 14, runs);
            return Ui.Div().W(40 + v % 2).H(10);
        });
        m = memo.Cx.Update(app => app.New(() => new Model()));
        for (int i = 0; i < 4; i++) memo.Step();
        long misses = memo.Cx.Update(app => app.TextSystem.CacheMisses);
        int hits = memo.Window.ComponentMemoHits;
        // The probe renders again (the model changed) and shapes the same line: it was kept in the cache while its render was.
        memo.Step(app => m.Update(app, (x, c) => { x.Value++; c.Notify(); }));
        Assert.True(hits > 0, "the probe was kept before the change");
        Assert.Equal(misses, memo.Cx.Update(app => app.TextSystem.CacheMisses), "shaping the kept line again hit the cache");
    }

    static void Nested()
    {
        // The outer probe lays out the same inner component every time it renders; the inner one records its own render (and the
        // render effect that counts) from its second layout on, so the outer render's log never sees that effect.
        int plainCount = 0, memoCount = 0;
        AnyElement Inner(Action bump) =>
            ((IIntoElement)new Probe((w2, _) => { w2.RenderEffect(bump, static (b, _, _) => b()); return Ui.Div().W(10).H(10); })).IntoElement();
        var plainInner = Inner(() => plainCount++);
        var memoInner = Inner(() => memoCount++);
        IIntoElement Outer(Window w, App app, AnyElement inner)
        {
            inner.LayoutAsRoot(AvailableSize.MaxContent, w, app);
            return Ui.Div().W(40).H(10);
        }
        using var plain = new ProbeSide(false, (w, app) => Outer(w, app, plainInner));
        using var memo = new ProbeSide(true, (w, app) => Outer(w, app, memoInner));
        for (int i = 0; i < 5; i++)
        {
            plain.Step();
            memo.Step();
            Assert.Equal(plainCount, memoCount, $"step {i}: effects run");
        }
    }
}
