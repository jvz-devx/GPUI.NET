using System.Collections;
using Gpx;
using Gpx.ComponentKit;
using Gpx.ComponentKit.Base;
using Gpx.Headless;
using Gpx.Testing;
using static Gpx.Ui;

namespace Gpx.ComponentKit.Tests;

static class ListBoxTests
{
    static readonly string[] s_fruit = ["Apple", "Banana", "Cherry", "Date", "Elderberry", "Fig", "Grape"];
    static readonly Modifiers Secondary = OperatingSystem.IsMacOS() ? new Modifiers(Platform: true) : new Modifiers(Control: true);

    static AccessibilityTree Ax(TestAppContext cx)
    {
        cx.Window!.AccessibilityActive = true;
        cx.RunUntilParked();
        return cx.Window!.AccessibilityTree;
    }

    static bool IsIn(AccessibilityTree tree, AccessibilityNode n, AccessibilityNode ancestor)
    {
        for (int p = n.Parent; p >= 0; p = tree.Nodes[p].Parent) if (p == ancestor.Index) return true;
        return false;
    }

    static string Sel<T>(ListBoxState<T> st, IReadOnlyList<T> items) where T : notnull =>
        string.Join(",", items.Where(st.IsSelected));

    // Row i's center inside the list box (4 px padding, 32 px rows).
    static Point Row(KitAnchor a, int i) => new(H.B(a).Left + 40, H.B(a).Top + 4 + 32 * i + 16);

    /// <summary>A list that counts indexer reads, to check that a render touches only the visible rows.</summary>
    sealed class CountingList(int n) : IReadOnlyList<int>
    {
        public int Reads;
        public int this[int index] { get { Reads++; return index; } }
        public int Count => n;
        public IEnumerator<int> GetEnumerator() { for (int i = 0; i < n; i++) yield return this[i]; }
        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }

    public static void Register(TestRegistry t)
    {
        t.Group("listbox", t =>
        {
            t.Test("single: arrows, Page Up/Down, Home/End and typeahead move and select; Enter and double click activate", () =>
            {
                var st = new ListBoxState<string>();
                var changes = new List<string>(); var activated = new List<string>();
                var a = new KitAnchor();
                var cx = H.Open((w, app) => Div().P(10).Child(Kit.ListBox("fruit", st, s_fruit, f => f).Height(Length.Px(4 * 32 + 10))
                    .OnSelectionChange((sel, _, _) => changes.Add(string.Join(",", sel))).OnActivate((f, _, _) => activated.Add(f)).AnchoredBy(a)));
                cx.SimulateKeystrokes("tab down");
                Assert.Equal("Apple", Sel(st, s_fruit), "Down with no cursor selects the first item");
                cx.SimulateKeystrokes("down down");
                Assert.Equal("Cherry", Sel(st, s_fruit));
                cx.SimulateKeystrokes("shift-down");
                Assert.Equal("Date", Sel(st, s_fruit), "Shift does not extend a single selection");
                cx.SimulateKeystrokes("end");
                Assert.Equal("Grape", Sel(st, s_fruit));
                Assert.True(st.ScrollHandle.VisibleRange.End == s_fruit.Length, $"End scrolls the cursor into view: {st.ScrollHandle.VisibleRange}");
                cx.SimulateKeystrokes("pageup");
                Assert.True(Array.IndexOf(s_fruit, st.FocusedItem) is >= 0 and < 5, $"Page Up moves up a page: {st.FocusedItem}");
                cx.SimulateKeystrokes("home");
                Assert.Equal("Apple", Sel(st, s_fruit));
                cx.SimulateKeystrokes("f");
                Assert.Equal("Fig", Sel(st, s_fruit), "typeahead");
                cx.SimulateKeystrokes("enter");
                Assert.SequenceEqual(new[] { "Fig" }, activated);
                cx.SimulateKeystrokes("up");
                Assert.Equal("Elderberry", Sel(st, s_fruit), "Up from the typeahead match");
                Assert.SequenceEqual(new[] { "Apple", "Banana", "Cherry", "Date", "Grape", changes[5], "Apple", "Fig", "Elderberry" }, changes);
                st.ScrollHandle.ScrollToItem(0);
                cx.Update(_ => cx.Window!.Refresh()); cx.RunUntilParked();
                cx.SimulateClick(Row(a, 1));
                Assert.Equal("Banana", Sel(st, s_fruit));
                cx.SimulateClick(Row(a, 1));
                Assert.SequenceEqual(new[] { "Fig", "Banana" }, activated, "double click activates");
                cx.SimulateClick(Row(a, 2), Secondary);
                Assert.Equal("Cherry", Sel(st, s_fruit), "Ctrl/Cmd+click selects one item in single mode");
            });

            t.Test("multiple: Shift extends, Ctrl/Cmd moves without selecting, Space toggles, Shift+Space ranges, Ctrl/Cmd+A, modifier clicks", () =>
            {
                var st = new ListBoxState<string>();
                int changes = 0;
                var a = new KitAnchor();
                var cx = H.Open((w, app) => Div().P(10).Child(Kit.ListBox("fruit", st, s_fruit, f => f).SelectionMode(ListBoxSelectionMode.Multiple)
                    .Height(Length.Px(7 * 32 + 10)).OnSelectionChange((_, _, _) => changes++).AnchoredBy(a)));
                cx.SimulateKeystrokes("tab down shift-down shift-down");
                Assert.Equal("Apple,Banana,Cherry", Sel(st, s_fruit));
                cx.SimulateKeystrokes("shift-up");
                Assert.Equal("Apple,Banana", Sel(st, s_fruit), "Shift+Up shrinks the range back toward the anchor");
                cx.SimulateKeystrokes("secondary-down secondary-down secondary-down");
                Assert.Equal("Apple,Banana", Sel(st, s_fruit), "Ctrl/Cmd+arrows move the cursor only");
                Assert.Equal("Elderberry", st.FocusedItem);
                cx.SimulateKeystrokes("space");
                Assert.Equal("Apple,Banana,Elderberry", Sel(st, s_fruit), "Space toggles the cursor item on");
                cx.SimulateKeystrokes("space");
                Assert.Equal("Apple,Banana", Sel(st, s_fruit), "and off");
                cx.SimulateKeystrokes("space secondary-down secondary-down shift-space");
                Assert.Equal("Elderberry,Fig,Grape", Sel(st, s_fruit), "Shift+Space selects from the anchor to the cursor");
                cx.SimulateKeystrokes("secondary-a");
                Assert.Equal(s_fruit.Length, st.Selected.Count, "Ctrl/Cmd+A selects every item");
                cx.SimulateKeystrokes("home");
                Assert.Equal("Apple", Sel(st, s_fruit), "a plain move selects only the cursor item");

                cx.SimulateClick(Row(a, 2));
                cx.SimulateClick(Row(a, 4), new Modifiers(Shift: true));
                Assert.Equal("Cherry,Date,Elderberry", Sel(st, s_fruit), "Shift+click selects the range");
                cx.AdvanceClock(TimeSpan.FromSeconds(1));
                cx.SimulateClick(Row(a, 0), Secondary);
                cx.AdvanceClock(TimeSpan.FromSeconds(1));
                cx.SimulateClick(Row(a, 3), Secondary);
                Assert.Equal("Apple,Cherry,Elderberry", Sel(st, s_fruit), "Ctrl/Cmd+click toggles");
                Assert.True(changes >= 12, $"each change is reported: {changes}");
            });

            t.Test("virtualized: 100,000 items render only the visible rows, and a frame does not walk the item list", () =>
            {
                var items = new CountingList(100_000);
                var st = new ListBoxState<int>();
                int labels = 0;
                var cx = H.Open((w, app) => Div().P(10).Child(Kit.ListBox("big", st, items, i => { labels++; return "Item " + i; }).Height(Length.Px(320))));
                Assert.True(cx.Window!.Diagnostics.LayoutNodes < 200, $"nodes {cx.Window!.Diagnostics.LayoutNodes}");
                Assert.True(labels < 40, $"labels built {labels}");
                items.Reads = 0; labels = 0;
                cx.Update(_ => cx.Window!.Refresh()); cx.RunUntilParked();
                Assert.True(items.Reads < 40 && labels < 40, $"a second frame read {items.Reads} items and {labels} labels");
                cx.SimulateKeystrokes("tab end");
                Assert.Equal(99_999, st.FocusedItem);
                Assert.True(st.ScrollHandle.VisibleRange.Contains(99_999), $"End scrolls to the last item: {st.ScrollHandle.VisibleRange}");
                items.Reads = 0;
                cx.SimulateKeystrokes("up up");
                Assert.Equal(99_997, st.FocusedItem);
                Assert.True(items.Reads < 100, $"two key presses read {items.Reads} items");
            });

            t.Test("a11y: List with ListItem nodes (label, selected, position); the cursor item is the focused node; Click selects", () =>
            {
                var st = new ListBoxState<string>();
                var cx = H.Open((w, app) => Div().P(10).Child(Kit.ListBox("fruit", st, s_fruit, f => f).AriaLabel("Fruit").Height(Length.Px(300))));
                var tree = Ax(cx);
                var list = tree.Nodes.Single(n => n.Role == AccessibilityRole.List && n.Label == "Fruit");
                var items = tree.Nodes.Where(n => n.Role == AccessibilityRole.ListItem).ToList();
                Assert.True(items.Count >= 7 && items.All(n => n.Selected == false), "items report unselected");
                Assert.Equal(3, items.Single(n => n.Label == "Cherry").PositionInSet);
                Assert.Equal(7, items[0].SizeOfSet);
                Assert.True(cx.Update(app => cx.Window!.PerformAccessibilityAction(items.Single(n => n.Label == "Cherry").Id, AccessibilityAction.Click, app)));
                cx.RunUntilParked();
                Assert.Equal("Cherry", Sel(st, s_fruit));
                tree = Ax(cx);
                Assert.True(tree.Nodes.Single(n => n.Label == "Cherry" && n.Role == AccessibilityRole.ListItem).Selected == true, "selected after Click");
                Assert.Equal("Cherry", tree.Focused >= 0 ? tree.Nodes[tree.Focused].Label : null, "the cursor item is the focused node");
            });

            t.Test("a11y: a multiple-selection list is multiselectable and an accessibility Click adds its item to the selection; a single-selection list is not", () =>
            {
                var multi = new ListBoxState<string>();
                var single = new ListBoxState<string>();
                multi.SetSelected(["Apple"]);
                var cx = H.Open((w, app) => Div().P(10).Flex().Gap(8)
                    .Child(Kit.ListBox("m", multi, s_fruit, f => f).AriaLabel("Many").SelectionMode(ListBoxSelectionMode.Multiple).Height(Length.Px(300)))
                    .Child(Kit.ListBox("s", single, s_fruit, f => f).AriaLabel("One").Height(Length.Px(300))));
                var tree = Ax(cx);
                Assert.True(tree.Nodes.Single(n => n.Label == "Many").MultiSelectable, "multiple selection: multiselectable");
                Assert.False(tree.Nodes.Single(n => n.Label == "One").MultiSelectable, "single selection: not");
                var many = tree.Nodes.Single(n => n.Label == "Many");
                var cherry = tree.Nodes.Single(n => n.Label == "Cherry" && IsIn(tree, n, many));
                Assert.True(cx.Update(app => cx.Window!.PerformAccessibilityAction(cherry.Id, AccessibilityAction.Click, app)));
                cx.RunUntilParked();
                Assert.Equal("Apple,Cherry", Sel(multi, s_fruit), "Click adds the item; the selection keeps the others");
            });

            t.Test("removed items leave the selection; a single selection keeps one item; duplicate keys throw; disabled is no tab stop", () =>
            {
                IReadOnlyList<string> items = s_fruit;
                var st = new ListBoxState<string>();
                st.SetSelected(["Banana", "Date", "Fig"]);
                var mode = ListBoxSelectionMode.Multiple;
                var cx = H.Open((w, app) => Div().P(10).Child(Kit.ListBox("fruit", st, items, f => f).SelectionMode(mode)));
                Assert.Equal(3, st.Selected.Count);
                items = s_fruit.Where(f => f != "Date").ToArray();
                cx.Update(_ => cx.Window!.Refresh()); cx.RunUntilParked();
                Assert.Equal("Banana,Fig", Sel(st, items), "Date left the list and the selection");
                mode = ListBoxSelectionMode.Single;
                cx.Update(_ => cx.Window!.Refresh()); cx.RunUntilParked();
                Assert.Equal("Banana", Sel(st, items), "single mode keeps the first selected item");
                var dup = new ListBoxState<string>();
                Assert.Throws<ArgumentException>(() => dup.Sync(["a", "b", "a"], ListBoxSelectionMode.Single));
                var cx2 = H.Open((w, app) => Div().P(10).Child(Kit.ListBox("off", new ListBoxState<string>(), s_fruit, f => f).Disabled()));
                Assert.Equal(0, cx2.Window!.TabOrder.Count);
            });

            t.Test("regress/listbox: selection, cursor and anchor stay inside the items, a single selection holds at most one, over random item and selection changes", () =>
            {
                Prop.ForAll(g =>
                {
                    var mode = g.Bool() ? ListBoxSelectionMode.Multiple : ListBoxSelectionMode.Single;
                    var ops = g.List(1, 40, g2 => (g2.Int(0, 8), g2.Int(-2, 30), g2.Bool(), g2.Bool()));
                    return (mode, start: g.Int(0, 20), ops);
                }, x =>
                {
                    var st = new ListBoxState<int>();
                    var rng = new Random(x.start * 7919 + x.ops.Count);
                    int next = x.start;
                    List<int> items = Enumerable.Range(0, x.start).ToList();
                    st.Sync(items, x.mode);
                    foreach (var (op, ix, shift, sec) in x.ops)
                    {
                        switch (op)
                        {
                            case 0: st.Click(ix, shift, sec, x.mode); break;
                            case 1: st.MoveTo(ix, shift, sec, x.mode); break;
                            case 2: st.ToggleFocused(shift, x.mode); break;
                            case 3: st.SelectAll(x.mode); break;
                            case 4: // new list without some items, with some new ones, reordered
                                items = items.Where(_ => rng.Next(3) != 0).Concat(Enumerable.Range(next, rng.Next(4))).OrderBy(_ => rng.Next()).ToList();
                                next += 4;
                                break;
                            case 5: st.SetSelected(Enumerable.Range(ix, 3)); break;
                            case 6: st.Select(ix); break;
                            case 7: items = []; break;
                            default: st.ClearSelection(); break;
                        }
                        st.Sync(items, x.mode);
                        var set = items.ToHashSet();
                        Assert.True(st.Selected.All(set.Contains), $"after op {op}: selected {string.Join(",", st.Selected)} not all in [{string.Join(",", items)}]");
                        Assert.True(!st.HasFocusedItem || set.Contains(st.FocusedItem), $"after op {op}: cursor {st.FocusedItem} is not an item");
                        Assert.True(st.AnchorIndex == -1 || st.AnchorIndex < items.Count, "anchor outside the items");
                        if (x.mode == ListBoxSelectionMode.Single) Assert.True(st.Selected.Count <= 1, $"after op {op}: single mode has {st.Selected.Count} selected");
                        if ((op == 1 || op == 0 && ix >= 0 && ix < items.Count) && items.Count > 0 && !shift && !sec)
                            Assert.True(st.Selected.Count == 1 && st.IsSelected(st.FocusedItem), "a plain click or move selects only the cursor item");
                        if (x.mode == ListBoxSelectionMode.Multiple && op == 1 && shift && items.Count > 0 && st.AnchorIndex >= 0)
                        {
                            int lo = Math.Min(st.AnchorIndex, st.FocusedIndex), hi = Math.Max(st.AnchorIndex, st.FocusedIndex);
                            Assert.True(st.Selected.Count == hi - lo + 1 && Enumerable.Range(lo, hi - lo + 1).All(i => st.IsSelected(items[i])),
                                "Shift+move selects exactly the range from the anchor to the cursor");
                        }
                    }
                }, cases: 300);
            });
        });
    }
}
