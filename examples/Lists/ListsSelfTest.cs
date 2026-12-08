using Gpx;
using Gpx.Examples;
using Gpx.Platform.Mac;
using Gpx.Platform.Mac.Testing;

namespace ListsExample;

/// <summary>GPX_SELFTEST=1: scrolls the log and the tree with real AppKit events ([NSWindow sendEvent:]) and checks the list state.</summary>
static class ListsSelfTest
{
    public static void Run(SelfTestRunner t, App cx, WindowHandle<ListsView> handle, MacWindow native)
    {
        t.Start(cx, async cx =>
        {
            var window = handle.Window;
            ListsView V() => handle.Read(cx);
            async Task F(int n = 1) => await SelfTestRunner.Frames(window, n);
            await F(3);
            t.Renderer(native);
            var log = V().Log;

            // ---- variable-height log, bottom-aligned
            var vr = log.VisibleRange;
            t.Check("list:starts-at-end", vr.End == ListsView.InitialMessages && log.IsFollowingTail, $"visible {vr}, following tail={log.IsFollowingTail}");
            t.Check("list:measures-only-near-viewport", log.MeasuredCount < 200, $"measured {log.MeasuredCount} of {log.ItemCount} items");
            var heights = Enumerable.Range(vr.Start, vr.Count).Select(i => log.BoundsForItem(i)?.Height ?? 0).Where(x => x > 0).Select(x => MathF.Round(x)).Distinct().ToArray();
            t.Check("list:variable-heights", heights.Length >= 3, $"distinct row heights on screen: {string.Join(", ", heights.OrderBy(x => x))} px");
            t.Capture("lists-initial", native);

            native.SimulateClick(Probe.CenterOf("append"));
            await F(2);
            t.Check("list:append-follows-end", log.ItemCount == ListsView.InitialMessages + 1 && log.VisibleRange.End == log.ItemCount && log.IsFollowingTail,
                $"items {log.ItemCount}, visible {log.VisibleRange}");

            var lb = Probe.BoundsOf("log") ?? default;
            var lc = new Point(lb.Left + lb.Width / 2, lb.Top + lb.Height / 2);
            native.SimulateScroll(lc, new Point(0, 1200));        // positive y: towards the start
            await F(2);
            var afterScroll = log.LogicalScrollTop;
            t.Check("list:wheel-scroll-up", !log.IsFollowingTail && log.VisibleRange.End < log.ItemCount, $"visible {log.VisibleRange}, top {afterScroll}");

            native.SimulateClick(Probe.CenterOf("append"));
            await F(2);
            t.Check("list:append-while-scrolled-keeps-position", log.LogicalScrollTop == afterScroll && !log.IsFollowingTail,
                $"top before {afterScroll}, after {log.LogicalScrollTop}; items {log.ItemCount}");

            native.SimulateClick(Probe.CenterOf("jump"));
            await F(3);
            var b5k = log.BoundsForItem(5_000);
            bool inside = b5k is { } bb && bb.Top >= lb.Top - 1 && bb.Top + bb.Height <= lb.Top + lb.Height + 1;
            t.Check("list:scroll-to-reveal", log.VisibleRange.Start <= 5_000 && 5_000 < log.VisibleRange.End && inside,
                $"visible {log.VisibleRange}; item 5000 at {b5k}");
            t.Capture("lists-jumped", native);

            for (int i = 0; i < 5 && log.VisibleRange.End < log.ItemCount; i++)   // a wheel event scrolls by pixels, ~100 px per message
            {
                native.SimulateScroll(lc, new Point(0, -1_000_000));
                await F(2);
            }
            t.Check("list:scroll-to-end-follows-again", log.IsFollowingTail && log.VisibleRange.End == log.ItemCount, $"visible {log.VisibleRange}");

            // ---- tree (Kit.Tree over a uniform_list)
            var tree = V().Tree;
            var tb = Probe.BoundsOf("tree") ?? default;
            native.SimulateClick(new Point(tb.Left + 60, tb.Top + 4 + 12));
            await F(2);
            t.Check("tree:click-selects", tree.HasSelection && tree.Selected == 0, $"selected {(tree.HasSelection ? ListsView.LabelOf(tree.Selected) : "none")}");
            // one key per frame, as a person types: Kit.Tree's key handler works on the rows of the last render
            async Task Key(string k) { native.SimulateKeystrokes(k); await F(); }
            foreach (var k in new[] { "right", "down", "right", "down" }) await Key(k);
            t.Check("tree:keys-expand-and-enter", tree.Expanded.Contains(0) && tree.Expanded.Contains(10_000) && tree.Selected == 100_000,
                $"expanded [{string.Join(", ", tree.Expanded.Select(ListsView.LabelOf))}], selected {ListsView.LabelOf(tree.Selected)}");
            await Key("enter");
            t.Check("tree:enter-opens-file", V().Opened == "file-0.cs", $"opened {V().Opened ?? "nothing"}");
            await Key("end");
            await F(2);
            int rowCount = Gpx.ComponentKit.Tree<int>.Flatten(V().Roots, ListsView.ChildrenOf, tree.Expanded).Count;   // 200 + 8 + 6 = 214
            var tv = tree.ScrollHandle.VisibleRange;
            t.Check("tree:end-scrolls-to-last", tree.Selected == 199 && tv.End == rowCount && tv.Start > 0, $"selected {ListsView.LabelOf(tree.Selected)}, {rowCount} rows, visible rows {tv}");
            native.SimulateScroll(new Point(tb.Left + tb.Width / 2, tb.Top + tb.Height / 2), new Point(0, 100_000));
            await F(2);
            t.Check("tree:wheel-scroll-to-top", tree.ScrollHandle.VisibleRange.Start == 0, $"visible rows {tree.ScrollHandle.VisibleRange}");
            foreach (var k in new[] { "home", "left", "m" }) await Key(k);   // collapse alpha-000 so the next "m…" is a folder
            await F();
            t.Check("tree:typeahead", tree.HasSelection && ListsView.LabelOf(tree.Selected).StartsWith("mike-", StringComparison.Ordinal),
                $"typed m → {ListsView.LabelOf(tree.Selected)}");
            // several keys before the next frame (K2's fix, D-K-workbench-gaps 5): "right down" in one batch expands mike-012 and enters it
            native.SimulateKeystrokes("right down");
            await F(2);
            t.Check("tree:batched-keys-use-current-rows", tree.Expanded.Contains(12) && tree.Selected == 10_000 + 12 * 8,
                $"after \"right down\" in one batch: expanded mike-012={tree.Expanded.Contains(12)}, selected {ListsView.LabelOf(tree.Selected)} (key {tree.Selected})");
            t.Capture("lists-tree", native);

            // ---- accessibility: the log is one AXList with only its rendered messages; the Kit tree exposes its rows
            native.AccessibilityDump();
            await F(2);
            var dump = native.AccessibilityDump();
            File.WriteAllText(Path.Combine(t.OutDir, "a11y-dump.txt"), dump);
            int msgs = dump.Split('\n').Count(l => l.Contains("label=Message ", StringComparison.Ordinal));
            t.Check("a11y:log-visible-messages-only", dump.Contains("AXList label=Messages", StringComparison.Ordinal) && msgs > 0 && msgs <= log.VisibleRange.Count + 2,
                $"AXList Messages present={dump.Contains("AXList label=Messages", StringComparison.Ordinal)}; message elements={msgs} (visible {log.VisibleRange}, {log.ItemCount:N0} in the model)");
        }, TimeSpan.FromSeconds(60));
    }
}
