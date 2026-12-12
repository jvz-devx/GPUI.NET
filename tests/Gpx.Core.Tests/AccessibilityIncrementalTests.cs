using System.Globalization;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text;
using Gpx.Headless;
using Gpx.Testing;

namespace Gpx.Core.Tests;

// The accessibility tree is rebuilt incrementally: an unchanged node keeps last frame's object, an unchanged tree keeps its
// instance, and node keys and built-in handlers are reused. These tests hold that to the old full rebuild: a long-lived window
// must export exactly (to the bit) what a freshly opened window exports for the same state, raise TreeChanged exactly when
// AccessibilityTree.SameAs says the tree changed, never change a tree it already published, and release what it kept.
static class AccessibilityIncrementalTests
{
    sealed class Item
    {
        public required string Key;
        public AccessibilityRole Role = AccessibilityRole.Button;
        public string? Label, Description, Value, Placeholder, Shortcuts, AuthorId, Url;
        public bool Secure, Disabled, Click, Focusable, ActiveDescendant, NoRole;
        public AccessibilityToggled? Toggled;
        public bool? Selected, Expanded;
        public double? Numeric;
        public int? Level, Row;
        public (int Position, int Size)? InSet;
        public List<string>? Controls;      // caller-owned: some steps mutate it in place
        public string[]? FrozenControls;    // through .AriaControls(...)
        public AccessibilityLive? Live;
        public AccessibilityOrientation? Orientation;
        public bool MultiSelectable;
        public float Width = 30;
        public int? NumericId;
        public List<Item> Children = [];
    }

    sealed class Model
    {
        public List<Item> Items = [];
        public string? Focus, Owner, ClaimFor;   // ClaimFor: the item that claims AriaActiveDescendantFor(handle of Owner)
    }

    // One window rendering the model. Focus handles are per window, keyed by item key.
    sealed class Win : IDisposable
    {
        public readonly TestAppContext Cx;
        public readonly Window W;
        public readonly Dictionary<string, FocusHandle> Handles = new(StringComparer.Ordinal);
        public readonly List<string> Clicks = [];
        public readonly List<AccessibilityTree> Events = [];
        string? _focused;

        public Win(Model model)
        {
            Cx = TestAppContext.New(new Size(640, 2400));
            W = Cx.OpenWindow(() => new FnView((_, _, c) => Render(model, c))).Window;
            W.AccessibilityTreeChanged += (_, tree) => Events.Add(tree);
            W.AccessibilityActive = true;
            Cx.RunUntilParked();
            SyncFocus(model);
        }

        public void Frame(Model model, bool paintOnly)
        {
            Cx.Update(_ => { if (paintOnly) W.RefreshPaint(); else W.Refresh(); });
            Cx.RunUntilParked();
            SyncFocus(model);
        }

        void SyncFocus(Model model)
        {
            if (model.Focus == _focused) return;
            _focused = model.Focus;
            Cx.Update(app => { if (model.Focus is { } key) Handle(key, app.FocusHandle).Focus(W); else W.Blur(); });
            Cx.RunUntilParked();
        }

        FocusHandle Handle(string key, Func<FocusHandle> make)
        {
            if (!Handles.TryGetValue(key, out var h)) Handles[key] = h = make();
            return h;
        }

        IIntoElement Render(Model model, Context<FnView> c)
        {
            var root = Ui.Div().Id("root").Role(AccessibilityRole.Group).AriaLabel("root").Flex().FlexCol();
            foreach (var item in model.Items) root.Child(Build(item, model, c));
            return root;
        }

        IIntoElement Build(Item it, Model model, Context<FnView> c)
        {
            var d = Ui.Div().Id(it.NumericId is { } number ? (ElementId)number : it.Key).W(it.Width).Flex().FlexCol().Child(Ui.Div().W(10).H(12));
            if (!it.NoRole) d.Role(it.Role);
            if (it.Label is { } label) d.AriaLabel(label);
            if (it.Description is { } description) d.AriaDescription(description);
            if (it.Value is { } value) d.AriaValue(value);
            if (it.Secure) d.AriaSecure();
            if (it.Placeholder is { } placeholder) d.AriaPlaceholder(placeholder);
            if (it.Shortcuts is { } shortcuts) d.AriaKeyShortcuts(shortcuts);
            if (it.AuthorId is { } author) d.AccessibilityId(author);
            if (it.Url is { } url) d.AriaUrl(url);
            if (it.Toggled is { } toggled) d.AriaToggled(toggled);
            if (it.Selected is { } selected) d.AriaSelected(selected);
            if (it.Expanded is { } expanded) d.AriaExpanded(expanded);
            if (it.Disabled) d.AriaDisabled();
            if (it.Numeric is { } numeric) d.AriaNumericValue(numeric, 0, 10, 0.5);
            if (it.Level is { } level) d.AriaLevel(level);
            if (it.Row is { } row) d.AriaGridPosition(row, row + 1);
            if (it.InSet is { } set) d.AriaPositionInSet(set.Position, set.Size);
            if (it.Live is { } live) d.AriaLive(live);
            if (it.Orientation is { } orientation) d.AriaOrientation(orientation);
            if (it.MultiSelectable) d.AriaMultiSelectable();
            if (it.FrozenControls is { } frozen) d.AriaControls(frozen);
            if (it.Controls is { } controls) (d.Interactivity.Aria ??= new AriaProperties()).Controls = controls;
            if (it.ActiveDescendant) d.AriaActiveDescendant();
            if (it.Focusable) d.TrackFocus(Handle(it.Key, c.FocusHandle));
            if (model.ClaimFor == it.Key && model.Owner is { } owner) d.AriaActiveDescendantFor(Handle(owner, c.FocusHandle));
            if (it.Click) { string key = it.Key; d.OnClick((_, _, _) => Clicks.Add(key)); }
            foreach (var child in it.Children) d.Child(Build(child, model, c));
            return d;
        }

        public void Dispose() => Cx.Dispose();
    }

    // Every public property of every node, floating-point values by their bits.
    static readonly PropertyInfo[] NodeProperties = typeof(AccessibilityNode)
        .GetProperties(BindingFlags.Public | BindingFlags.Instance).OrderBy(p => p.Name, StringComparer.Ordinal).ToArray();

    static string Dump(AccessibilityTree tree)
    {
        var sb = new StringBuilder().Append("focused=").Append(tree.Focused).Append('\n');
        foreach (var node in tree.Nodes) sb.Append(Dump(node)).Append('\n');
        return sb.ToString();
    }

    static string Dump(AccessibilityNode node)
    {
        var sb = new StringBuilder();
        foreach (var p in NodeProperties) sb.Append(p.Name).Append('=').Append(Format(p.GetValue(node))).Append(';');
        return sb.ToString();
    }

    static string Format(object? value) => value switch
    {
        null => "null",
        float f => BitConverter.SingleToInt32Bits(f).ToString("x8", CultureInfo.InvariantCulture),
        double d => BitConverter.DoubleToInt64Bits(d).ToString("x16", CultureInfo.InvariantCulture),
        Bounds b => $"{Format(b.Origin.X)},{Format(b.Origin.Y)},{Format(b.Size.Width)},{Format(b.Size.Height)}",
        string s => "\"" + s + "\"",
        IReadOnlyList<string> list => "[" + string.Join("|", list) + "]",
        IFormattable f => f.ToString(null, CultureInfo.InvariantCulture),
        _ => value.ToString() ?? "",
    };

    static Item Button(string key, string label) => new() { Key = key, Label = label, Click = true };

    static Model Sample()
    {
        var model = new Model();
        for (int i = 0; i < 6; i++) model.Items.Add(Button("b" + i, "Button " + i));
        var list = new Item { Key = "list", Role = AccessibilityRole.List, Label = "Fruits", Focusable = true };
        foreach (var fruit in new[] { "apple", "pear", "plum" })
            list.Children.Add(new Item { Key = fruit, Role = AccessibilityRole.ListItem, Label = fruit, Selected = false });
        model.Items.Add(list);
        model.Items.Add(new Item { Key = "query", Role = AccessibilityRole.TextInput, Label = "Query", Value = "", Focusable = true });
        model.Items.Add(new Item { Key = "slider", Role = AccessibilityRole.Slider, Label = "Volume", Numeric = 3 });
        model.Items.Add(new Item { Key = "pw", Role = AccessibilityRole.TextInput, Label = "Password", Value = "hunter2", Secure = true });
        model.Items.Add(new Item { Key = "nolabel", Role = AccessibilityRole.Group });
        return model;
    }

    static Item Find(Model model, string key)
    {
        static Item? In(List<Item> items, string key)
        {
            foreach (var it in items) { if (it.Key == key) return it; if (In(it.Children, key) is { } found) return found; }
            return null;
        }
        return In(model.Items, key) ?? throw new InvalidOperationException("no item " + key);
    }

    static object? Field(Window window, string name) =>
        typeof(Window).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(window);

    static AccessibilityTree Frame(TestAppContext cx, Window w, bool paintOnly = false)
    {
        cx.Update(_ => { if (paintOnly) w.RefreshPaint(); else w.Refresh(); });
        cx.RunUntilParked();
        return w.AccessibilityTree;
    }

    public static void Register(TestRegistry tests)
    {
        tests.Test("regress/a11y: node keys survive culture changes and aborted frames", () =>
        {
            var cultures = new[] { CultureInfo.InvariantCulture, (CultureInfo)CultureInfo.InvariantCulture.Clone(), (CultureInfo)CultureInfo.InvariantCulture.Clone(),
                (CultureInfo)CultureInfo.InvariantCulture.Clone() };
            cultures[1].NumberFormat.NegativeSign = "~";
            cultures[2].NumberFormat.NegativeSign = "!";
            cultures[3].NumberFormat.NegativeSign = "\u2212";
            var original = CultureInfo.CurrentCulture;
            try
            {
                Prop.ForAll(g => g.List(1, 8, g => (Culture: g.Int(0, 3), Throws: g.Chance(0.4))), steps =>
                {
                    CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
                    bool boom = false;
                    var events = new List<AccessibilityTree>();
                    using var cx = TestAppContext.New(new Size(300, 100));
                    var w = cx.OpenWindow(() => new FnView((_, _, _) => boom ? throw new InvalidOperationException("render throws")
                        : Ui.Div().Id("root").Child(Ui.Div().Id(-5).W(20).H(20).Role(AccessibilityRole.Button).AriaLabel("neg")))).Window;
                    w.AccessibilityActive = true;
                    cx.RunUntilParked();
                    w.AccessibilityTreeChanged += (_, tree) => events.Add(tree);
                    string published = w.AccessibilityTree.Nodes.Single().Id;
                    Assert.Equal("view-1/root/-5", published, "key under the original culture");
                    foreach (var (culture, throws) in steps)
                    {
                        CultureInfo.CurrentCulture = cultures[culture];
                        boom = throws;
                        int before = events.Count;
                        if (throws)
                        {
                            Assert.Throws<InvalidOperationException>(() => Frame(cx, w));
                            Assert.False(w.IsClosed, "the window survives the throwing frame");
                            Assert.Equal(before, events.Count, "an aborted frame announces nothing");
                            continue;
                        }
                        Frame(cx, w);
                        Assert.Equal(published, w.AccessibilityTree.Nodes.Single().Id, "the key is culture-independent");
                        Assert.True(w.AccessibilityTree.Find(published) is not null, "the node is found by its key");
                        Assert.Equal(before, events.Count, "a change of culture alone does not replace a node");
                    }
                }, cases: 100);
            }
            finally { CultureInfo.CurrentCulture = original; }
        });
        RegisterIncremental(tests);
    }

    static void RegisterIncremental(TestRegistry tests) => tests.Group("a11y incremental", tests =>
    {
        tests.Test("structured ids keep their actions through reorder and removal", () =>
        {
            ElementId[] ids = [("row", 7), "row-7", 7, "7", "a/b", "a~1b", "~s7", ("a", -1), ("a-", 1),
                default, "?", "", new ElementId("", 7), -7, new ElementId("a/b", long.MinValue)];
            bool reverse = false, remove = false;
            int clicked = -1;
            Div ButtonAt(ElementId id, int index) => Ui.Div().Id(id).W(30).H(10).Role(AccessibilityRole.Button)
                .AriaLabel($"item {index}").OnClick((_, _, _) => clicked = index);
            using var cx = TestAppContext.New(new Size(400, 400));
            var w = cx.OpenWindow(() => new FnView((_, _, _) =>
            {
                var root = Ui.Div().Id("root").Flex().FlexCol();
                for (int i = 0; i < ids.Length; i++)
                {
                    int index = reverse ? ids.Length - 1 - i : i;
                    if (!remove || index != 0) root.Child(ButtonAt(ids[index], index));
                }
                return root.Child(Ui.Div().Id("a").Child(ButtonAt("b", ids.Length)));
            })).Window;
            w.AccessibilityActive = true;
            var keys = Frame(cx, w).Nodes.Select(n => n.Id).ToArray();
            Assert.Equal(ids.Length + 1, keys.Distinct().Count());
            Assert.Equal("view-1/root/a/b", keys[^1]);
            reverse = true;
            var tree = Frame(cx, w);
            for (int i = 0; i < keys.Length; i++)
            {
                Assert.Equal($"item {i}", tree.Find(keys[i])?.Label);
                Assert.True(cx.Update(app => w.PerformAccessibilityAction(keys[i], AccessibilityAction.Click, app)));
                Assert.Equal(i, clicked);
            }
            remove = true;
            Frame(cx, w);
            Assert.False(cx.Update(app => w.PerformAccessibilityAction(keys[0], AccessibilityAction.Click, app)));
            Assert.True(cx.Update(app => w.PerformAccessibilityAction(keys[1], AccessibilityAction.Click, app)));
            Assert.Equal(1, clicked);
        });

        tests.Test("a long-lived window exports exactly what a fresh window exports after every kind of change", () =>
        {
            var model = Sample();
            using var a = new Win(model);
            var culture = CultureInfo.CurrentCulture;
            var steps = new List<(string Name, bool PaintOnly, Action Change)>
            {
                ("unchanged full frame", false, () => { }),
                ("unchanged paint-only frame", true, () => { }),
                ("label", false, () => Find(model, "b1").Label = "Renamed"),
                ("description", false, () => Find(model, "b2").Description = "More"),
                ("value", false, () => Find(model, "query").Value = "abc"),
                ("placeholder", false, () => Find(model, "query").Placeholder = "Search"),
                ("shortcuts", false, () => Find(model, "b0").Shortcuts = "cmd-s"),
                ("author id", false, () => Find(model, "b3").AuthorId = "save-button"),
                ("url", false, () => Find(model, "b4").Url = "https://example.test/"),
                ("toggled", false, () => Find(model, "b5").Toggled = AccessibilityToggled.Mixed),
                ("selected", false, () => Find(model, "pear").Selected = true),
                ("expanded", false, () => Find(model, "list").Expanded = true),
                ("disabled drops Click", false, () => Find(model, "b0").Disabled = true),
                ("numeric", false, () => Find(model, "slider").Numeric = 7.5),
                ("numeric NaN", false, () => Find(model, "slider").Numeric = double.NaN),
                ("numeric NaN again", false, () => { }),
                ("numeric zero", false, () => Find(model, "slider").Numeric = 0.0),
                ("numeric negative zero", false, () => Find(model, "slider").Numeric = -0.0),
                ("level", false, () => Find(model, "nolabel").Level = 2),
                ("grid position", false, () => Find(model, "plum").Row = 4),
                ("position in set", false, () => Find(model, "apple").InSet = (1, 3)),
                ("live", false, () => Find(model, "nolabel").Live = AccessibilityLive.Polite),
                ("orientation", false, () => Find(model, "slider").Orientation = AccessibilityOrientation.Vertical),
                ("orientation horizontal", false, () => Find(model, "slider").Orientation = AccessibilityOrientation.Horizontal),
                ("multiselectable", false, () => Find(model, "list").MultiSelectable = true),
                ("multiselectable off", false, () => Find(model, "list").MultiSelectable = false),
                ("spin button and separator roles", false, () => { Find(model, "b4").Role = AccessibilityRole.SpinButton; Find(model, "b2").Role = AccessibilityRole.Separator; }),
                ("role", false, () => Find(model, "b5").Role = AccessibilityRole.Link),
                ("bounds", false, () => Find(model, "b2").Width = 55.5f),
                ("secure value of the same length", false, () => Find(model, "pw").Value = "hunter3"),
                ("secure value with graphemes", false, () => Find(model, "pw").Value = "👩‍👩‍👧é\uD800"),
                ("secure off exposes the value", false, () => Find(model, "pw").Secure = false),
                ("secure on again", false, () => Find(model, "pw").Secure = true),
                ("click listener added", false, () => Find(model, "nolabel").Click = true),
                ("click listener removed", false, () => Find(model, "b3").Click = false),
                ("caller-owned controls", false, () => Find(model, "b1").Controls = ["list", "query"]),
                ("controls mutated in place, paint-only", true, () => Find(model, "b1").Controls![0] = "slider"),
                ("controls mutated in place, full", false, () => Find(model, "b1").Controls!.Add("pw")),
                ("frozen controls with the same content", false, () =>
                {
                    var item = Find(model, "b1");
                    item.FrozenControls = [.. item.Controls!];
                    item.Controls = null;
                }),
                ("focus a list", false, () => model.Focus = "list"),
                ("active descendant inside the focused list", false, () => Find(model, "pear").ActiveDescendant = true),
                ("active descendant, unchanged", false, () => { }),
                ("active descendant moves", false, () => { Find(model, "pear").ActiveDescendant = false; Find(model, "plum").ActiveDescendant = true; }),
                ("focus the query", false, () => model.Focus = "query"),
                ("active descendant claimed for the query", false, () => { model.Owner = "query"; model.ClaimFor = "apple"; }),
                ("active descendant claim, unchanged paint-only", true, () => { }),
                ("claim moves", false, () => model.ClaimFor = "plum"),
                ("claim dropped", false, () => model.ClaimFor = null),
                ("insert at the front", false, () => model.Items.Insert(0, Button("first", "First"))),
                ("insert nested", false, () => Find(model, "list").Children.Insert(1, new Item { Key = "fig", Role = AccessibilityRole.ListItem, Label = "fig" })),
                ("remove from the middle", false, () => model.Items.RemoveAt(3)),
                ("reorder", false, () => model.Items.Reverse()),
                ("duplicate ids", false, () => model.Items.Add(Button("b4", "Second b4"))),
                ("role removed", false, () => Find(model, "b5").NoRole = true),
                ("role back", false, () => Find(model, "b5").NoRole = false),
                ("children move to another parent", false, () =>
                {
                    var group = new Item { Key = "group", Role = AccessibilityRole.Group, Label = "Group" };
                    group.Children.AddRange(model.Items.Where(i => i.Key is "b1" or "b2"));
                    model.Items.RemoveAll(i => i.Key is "b1" or "b2");
                    model.Items.Insert(1, group);
                }),
                ("negative numeric ids under a custom number format", false, () =>
                {
                    model.Items.Add(new Item { Key = "negative", NumericId = -5, Label = "Negative" });
                    var custom = (CultureInfo)CultureInfo.InvariantCulture.Clone();
                    custom.NumberFormat.NegativeSign = "~";
                    CultureInfo.CurrentCulture = custom;
                }),
                ("culture restored", false, () => CultureInfo.CurrentCulture = culture),
                ("blur", false, () => model.Focus = null),
                ("everything removed", false, () => model.Items.Clear()),
                ("everything back", false, () => model.Items.AddRange(Sample().Items)),
            };
            try
            {
                foreach (var (name, paintOnly, change) in steps)
                {
                    var before = a.W.AccessibilityTree;
                    string beforeDump = Dump(before);
                    int events = a.Events.Count;
                    change();
                    a.Frame(model, paintOnly);
                    var after = a.W.AccessibilityTree;
                    using (var fresh = new Win(model))
                        Assert.Equal(Dump(fresh.W.AccessibilityTree), Dump(after), $"step '{name}': long-lived and fresh windows differ");
                    Assert.Equal(beforeDump, Dump(before), $"step '{name}': a published tree changed afterwards");
                    // TreeChanged fires exactly for the frames whose tree differs (SameAs) from the one before it.
                    var last = before;
                    foreach (var tree in a.Events.Skip(events))
                    {
                        Assert.False(tree.SameAs(last), $"step '{name}': TreeChanged for a tree equal to the previous one");
                        last = tree;
                    }
                    Assert.True(last.SameAs(after), $"step '{name}': the last change was not announced");
                    // Every built-in Click handler still calls this frame's listener.
                    foreach (var node in after.Nodes.Where(n => (n.Actions & AccessibilityActions.Click) != 0).Take(3))
                    {
                        int clicks = a.Clicks.Count;
                        Assert.True(a.Cx.Update(app => a.W.PerformAccessibilityAction(node.Id, AccessibilityAction.Click, app)), $"step '{name}': click {node.Id}");
                        a.Cx.RunUntilParked();
                        Assert.Equal(clicks + 1, a.Clicks.Count, $"step '{name}': one click for {node.Id}");
                        Assert.True(node.Id.EndsWith("/" + a.Clicks[^1], StringComparison.Ordinal), $"step '{name}': {node.Id} clicked {a.Clicks[^1]}");
                    }
                }
            }
            finally { CultureInfo.CurrentCulture = culture; }
        });

        tests.Test("an unchanged frame keeps the tree, its nodes and handlers, and a changed node replaces only itself", () =>
        {
            var model = Sample();
            for (int i = 0; i < 100; i++) model.Items.Add(Button("x" + i, "Extra " + i));
            model.Focus = "list";
            Find(model, "pear").ActiveDescendant = true;
            using var a = new Win(model);
            var tree = a.W.AccessibilityTree;
            Assert.Equal("pear", tree.Nodes[tree.Focused].Label, "active descendant is the focused node");
            object? Handler(string id, AccessibilityAction action) => ((System.Collections.IDictionary)Field(a.W, "_a11yActions")!)[(id, action)];
            string listId = tree.Nodes.First(n => n.Label == "Fruits").Id, buttonId = tree.Nodes[2].Id;
            var focus = Handler(listId, AccessibilityAction.Focus);
            int events = a.Events.Count;
            foreach (bool paintOnly in new[] { true, false, true, false })
            {
                var click = Handler(buttonId, AccessibilityAction.Click);
                a.Frame(model, paintOnly);
                Assert.True(ReferenceEquals(tree, a.W.AccessibilityTree), $"unchanged {(paintOnly ? "paint-only" : "full")} frame keeps the tree instance");
                Assert.True(ReferenceEquals(focus, Handler(listId, AccessibilityAction.Focus)), "focus handler kept");
                if (paintOnly) Assert.True(ReferenceEquals(click, Handler(buttonId, AccessibilityAction.Click)), "click handler kept while its listener is");
            }
            Assert.Equal(events, a.Events.Count, "no TreeChanged for unchanged frames");

            Find(model, "x50").Label = "Changed";
            a.Frame(model, paintOnly: false);
            var changed = a.W.AccessibilityTree;
            Assert.False(ReferenceEquals(tree, changed), "a change publishes a new tree");
            Assert.Equal(events + 1, a.Events.Count, "one TreeChanged");
            int replaced = 0;
            for (int i = 0; i < changed.Nodes.Count; i++)
                if (!ReferenceEquals(tree.Nodes[i], changed.Nodes[i])) { replaced++; Assert.Equal("Changed", changed.Nodes[i].Label); }
            Assert.Equal(1, replaced, "only the changed node is a new object");
            Assert.Equal("Extra 50", tree.Nodes.Single(n => n.Id.EndsWith("/x50", StringComparison.Ordinal)).Label, "the held tree kept its node");

            // A bit-level change that record equality ignores is published without TreeChanged, as the full rebuild did.
            Find(model, "slider").Numeric = 0.0;
            a.Frame(model, paintOnly: false);
            var zero = a.W.AccessibilityTree;
            events = a.Events.Count;
            Find(model, "slider").Numeric = -0.0;
            a.Frame(model, paintOnly: false);
            Assert.False(ReferenceEquals(zero, a.W.AccessibilityTree), "-0 replaces the node");
            Assert.True(double.IsNegative(a.W.AccessibilityTree.Nodes.Single(n => n.Label == "Volume").NumericValue!.Value), "-0 exported");
            Assert.Equal(events, a.Events.Count, "-0 is SameAs 0: no TreeChanged");
            Find(model, "slider").Numeric = double.NaN;
            a.Frame(model, paintOnly: false);
            var nan = a.W.AccessibilityTree;
            a.Frame(model, paintOnly: false);
            Assert.True(ReferenceEquals(nan, a.W.AccessibilityTree), "NaN with the same bits keeps the tree");
        });

        tests.Test("a replayed cached view keeps the published tree and its handlers keep working", () =>
        {
            using var cx = TestAppContext.New(new Size(300, 200));
            int pressed = 0;
            Entity<FnView> pane = null!;
            var h = cx.OpenWindow((w, app) =>
            {
                pane = app.New(() => new FnView((v, ww, c) =>
                {
                    var list = Ui.Div().Id("list").SizeFull().Role(AccessibilityRole.List).AriaLabel("Items " + v.Value);
                    for (int i = 0; i < 20; i++)
                        list.Child(Ui.Div().Id(i).W(40).H(8).Role(AccessibilityRole.Button).AriaLabel("Item " + i).OnClick((_, _, _) => pressed++));
                    return list;
                }));
                return app.New(() => new ReplayShell { Pane = pane.ToAnyView().Cached(s => s.SizeFull()) });
            });
            var w = h.Window;
            w.AccessibilityActive = true;
            cx.RunUntilParked();
            var tree = w.AccessibilityTree;
            int events = 0;
            w.AccessibilityTreeChanged += (_, _) => events++;
            for (int i = 0; i < 3; i++)
            {
                int replays = w.CachedViewReplays;
                cx.Update(app => h.RootView.Update(app, (s, c) => { s.Ticks++; c.Notify(); }));
                cx.RunUntilParked();
                Assert.Equal(replays + 1, w.CachedViewReplays, "the pane replayed");
                Assert.True(ReferenceEquals(tree, w.AccessibilityTree), "replayed nodes are matched by value: same tree instance");
            }
            Assert.Equal(0, events, "no TreeChanged for replays");
            Assert.True(cx.Update(app => w.PerformAccessibilityAction(tree.Nodes[3].Id, AccessibilityAction.Click, app)));
            cx.RunUntilParked();
            Assert.Equal(1, pressed, "replayed handler clicks");
            cx.Update(app => pane.Update(app, (v, c) => { v.Value++; c.Notify(); }));
            cx.RunUntilParked();
            Assert.Equal(1, events, "a re-rendered pane with a new label changes the tree once");
            Assert.Equal("Items 1", w.AccessibilityTree.Nodes[0].Label);
            Assert.True(ReferenceEquals(tree.Nodes[5], w.AccessibilityTree.Nodes[5]), "unchanged nodes keep their objects");
        });

        tests.Test("built-in handlers follow their listeners, bounds and focus handle, and a custom Click handler still wins", () =>
        {
            var log = new List<string>();
            Action<ClickEvent, Window, App> first = (e, _, _) => log.Add("first " + e.Bounds.Width + (e.IsAccessibility ? " ax" : ""));
            Action<ClickEvent, Window, App> second = (e, _, _) => log.Add("second " + e.Bounds.Width);
            bool useSecond = false, custom = false, otherHandle = false;
            float width = 30;
            FocusHandle? h1 = null, h2 = null;
            using var cx = TestAppContext.New(new Size(300, 100));
            var w = cx.OpenWindow(() => new FnView((_, _, c) =>
            {
                h1 ??= c.FocusHandle(); h2 ??= c.FocusHandle();
                var button = Ui.Div().Id("b").W(width).H(20).Role(AccessibilityRole.Button).OnClick(useSecond ? second : first)
                    .TrackFocus(otherHandle ? h2 : h1);
                if (custom) button.OnAccessibilityAction(AccessibilityAction.Click, (_, _) => log.Add("custom"));
                return Ui.Div().Id("root").Child(button);
            })).Window;
            w.AccessibilityActive = true;
            cx.RunUntilParked();
            string id = w.AccessibilityTree.Nodes.Single().Id;
            string Click()
            {
                Assert.True(cx.Update(app => w.PerformAccessibilityAction(id, AccessibilityAction.Click, app)));
                cx.RunUntilParked();
                return log[^1];
            }
            Assert.Equal("first 30 ax", Click());
            Frame(cx, w);
            Assert.Equal("first 30 ax", Click(), "same listener after a full frame");
            width = 40;
            Frame(cx, w);
            Assert.Equal("first 40 ax", Click(), "new bounds reach the click event");
            useSecond = true;
            Frame(cx, w);
            Assert.Equal("second 40", Click(), "a new listener replaces the handler");
            custom = true;
            Frame(cx, w);
            Assert.Equal("custom", Click(), "OnAccessibilityAction(Click) overrides the built-in handler");
            Frame(cx, w, paintOnly: true);
            Assert.Equal("custom", Click(), "and keeps doing so on the next frame");

            Assert.True(cx.Update(app => w.PerformAccessibilityAction(id, AccessibilityAction.Focus, app)));
            cx.RunUntilParked();
            Assert.True(h1!.IsFocused(w) && !h2!.IsFocused(w), "Focus focuses the tracked handle");
            otherHandle = true;
            Frame(cx, w);
            Assert.True(cx.Update(app => w.PerformAccessibilityAction(id, AccessibilityAction.Focus, app)));
            cx.RunUntilParked();
            Assert.True(h2!.IsFocused(w) && !h1.IsFocused(w), "Focus follows the element to its new handle");
        });

        tests.Test("a secure field exports StringInfo.ParseCombiningCharacters' grapheme count and never its value", () =>
        {
            string[] samples =
            [
                "", "a", "hunter2", "é", "🔐x", "👩‍👩‍👧‍👦", "🇳🇱🇧🇪", "\uD800", "\uDC00x", "a\uD800b", "\r\n", "\n\r",
                "क्षि", "각", "x‍", "❤️", "👍🏽", "́́", "ab‍cd",
            ];
            var random = new Random(4242);
            string[] pool = ["a", "́", "‍", "👩", "🇳", "🇱", "\uD800", "\uDC00", "\r", "\n", "️", "ᄀ", "ᅡ", "क", "्"];
            var all = samples.Concat(Enumerable.Range(0, 400).Select(_ =>
                string.Concat(Enumerable.Range(0, random.Next(0, 12)).Select(_ => pool[random.Next(pool.Length)])))).ToList();
            foreach (var s in all)
                Assert.Equal(StringInfo.ParseCombiningCharacters(s).Length, AccessibilityValues.GraphemeCount(s), $"grapheme count of {Escape(s)}");

            string value = "";
            using var cx = TestAppContext.New(new Size(300, 100));
            var w = cx.OpenWindow(() => new FnView((_, _, _) =>
                Ui.Div().Id("pw").W(100).H(20).Role(AccessibilityRole.TextInput).AriaValue(value).AriaSecure())).Window;
            w.AccessibilityActive = true;
            foreach (var s in samples)
            {
                value = s;
                var node = Frame(cx, w).Nodes.Single();
                Assert.True(node.IsSecure && node.Value is null, "secure node carries no value");
                Assert.Equal(StringInfo.ParseCombiningCharacters(s).Length, node.ValueLength ?? -1, $"exported length of {Escape(s)}");
            }
        });

        tests.Test("paint-only and unchanged full frames allocate nothing for accessibility", () =>
        {
            const int Count = 300;
            using var cx = TestAppContext.New(new Size(1200, 800));
            long Measure(bool active, bool paintOnly, bool clickable)
            {
                var handles = new FocusHandle?[Count];
                var w = cx.OpenWindow(() => new FnView((_, _, c) =>
                {
                    var root = Ui.Div().Id("root").Flex().FlexWrap().SizeFull().Role(AccessibilityRole.Group).AriaLabel("grid");
                    for (int i = 0; i < Count; i++)
                    {
                        var cell = Ui.Div().Id(i).W(30).H(20).Role(AccessibilityRole.Button).AriaLabel(Labels[i])
                            .TrackFocus(handles[i] ??= c.FocusHandle());
                        if (clickable) cell.OnClick((_, _, _) => { });
                        root.Child(cell);
                    }
                    return root;
                })).Window;
                w.AccessibilityActive = active;
                cx.RunUntilParked();
                for (int i = 0; i < 12; i++) Frame(cx, w, paintOnly);
                const int Frames = 16;
                long perFrame = Alloc.Measure(() => { for (int i = 0; i < Frames; i++) Frame(cx, w, paintOnly); }) / Frames;
                Assert.Equal(active ? Count + 1 : 0, w.AccessibilityTree.Nodes.Count);
                cx.Update(_ => w.Close());
                cx.RunUntilParked();
                return perFrame;
            }
            foreach (var (paintOnly, clickable) in new[] { (true, true), (false, false) })
            {
                long off = Measure(false, paintOnly, clickable), on = Measure(true, paintOnly, clickable);
                // The full rebuild allocated about 700 B per node per frame; 2 KB here is noise for 301 nodes.
                Assert.True(on - off < 2048, $"{(paintOnly ? "paint-only" : "full")} frame: accessibility on {on} B, off {off} B per frame");
            }
        });

        tests.Test("switching collection off or closing the window releases nodes, keys and handlers", () =>
        {
            using var cx = TestAppContext.New(new Size(600, 2000));
            int count = 2000;
            var w = cx.OpenWindow(() => new FnView((_, _, c) =>
            {
                var root = Ui.Div().Id("root").Flex().FlexCol();
                for (int i = 0; i < count; i++) root.Child(Ui.Div().Id(i).W(20).H(1).Role(AccessibilityRole.Button).OnClick((_, _, _) => { }));
                return root;
            })).Window;
            var weak = new List<WeakReference>();
            w.AccessibilityActive = true;
            cx.RunUntilParked();
            Track(w, weak);
            int capacity = ((List<AccessibilityNode>)Field(w, "_a11yNext")!).Capacity;
            Assert.True(capacity >= 2000, "grown for 2,000 nodes");

            // A tree that shrank for good sheds its storage after eight small frames.
            count = 10;
            for (int i = 0; i < 10; i++) Frame(cx, w);
            Assert.True(((List<AccessibilityNode>)Field(w, "_a11yNext")!).Capacity <= 256, "node list shed");
            Assert.True(((Array)Field(w, "_a11ySlots")!).Length <= 256 && ((Array)Field(w, "_a11ySlotsNext")!).Length <= 256, "slots shed");
            Collect();
            Assert.True(weak.All(r => !r.IsAlive), "nodes and handlers of removed elements are collectable");

            var events = new List<int>();
            w.AccessibilityTreeChanged += (_, tree) => events.Add(tree.Nodes.Count);
            w.AccessibilityActive = false;
            cx.RunUntilParked();
            Assert.SequenceEqual(new[] { 0 }, events, "one TreeChanged with the empty tree");
            AssertReleased(w);

            w.AccessibilityActive = true;
            cx.RunUntilParked();
            Assert.Equal(10, w.AccessibilityTree.Nodes.Count, "collection restarts from scratch");
            cx.Update(_ => w.Close());
            cx.RunUntilParked();
            AssertReleased(w);
            Assert.Equal(0, w.AccessibilityTree.Nodes.Count);

            static void AssertReleased(Window w)
            {
                Assert.Equal(0, ((Array)Field(w, "_a11ySlots")!).Length, "published slots released");
                Assert.Equal(0, ((Array)Field(w, "_a11ySlotsNext")!).Length, "next slots released");
                Assert.Equal(0, ((Array)Field(w, "_a11yNodes")!).Length, "published nodes released");
                Assert.Equal(0, ((List<AccessibilityNode>)Field(w, "_a11yNext")!).Capacity, "node list released");
                Assert.Equal(0, ((System.Collections.IDictionary)Field(w, "_a11yPreviousIndex")!).Count, "id index empty");
                Assert.Equal(0, ((System.Collections.IDictionary)Field(w, "_a11yActions")!).Count, "actions empty");
                Assert.Equal(0, ((System.Collections.IDictionary)Field(w, "_a11yActionsNext")!).Count, "next actions empty");
            }
        });

        tests.Test("AccessibilityValues covers every backing field of AccessibilityNode", () =>
        {
            const BindingFlags All = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
            int node = typeof(AccessibilityNode).GetFields(All).Length, values = typeof(AccessibilityValues).GetFields(All).Length;
            Assert.Equal(35, node, "AccessibilityNode gained or lost a field: update AccessibilityValues (both constructors, Matches, ToNode)");
            Assert.Equal(node, values, "AccessibilityValues must carry one field per AccessibilityNode field");
        });
    });

    static readonly string[] Labels = Enumerable.Range(0, 1000).Select(i => "label " + i).ToArray();

    sealed class ReplayShell : IRender<ReplayShell>
    {
        public required IIntoElement Pane;
        public int Ticks;
        public IIntoElement Render(Window window, Context<ReplayShell> cx) =>
            Ui.Div().SizeFull().Flex().Children(Ui.Div().W(50).Child("tick " + Ticks), Ui.Div().W(200).H(180).Child(Pane));
    }

    // Weak references to the published nodes and the built-in handlers, made in a frame of their own so no local keeps them.
    [MethodImpl(MethodImplOptions.NoInlining)]
    static void Track(Window w, List<WeakReference> weak)
    {
        foreach (var node in w.AccessibilityTree.Nodes.Skip(20)) weak.Add(new WeakReference(node));
        foreach (System.Collections.DictionaryEntry entry in (System.Collections.IDictionary)Field(w, "_a11yActions")!)
            if (((ValueTuple<string, AccessibilityAction>)entry.Key).Item1.EndsWith("/1500", StringComparison.Ordinal)) weak.Add(new WeakReference(entry.Value));
    }

    static void Collect()
    {
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
    }

    static string Escape(string s) => string.Concat(s.Select(ch => ch < 128 && !char.IsControl(ch) ? ch.ToString() : $"\\u{(int)ch:X4}"));
}
