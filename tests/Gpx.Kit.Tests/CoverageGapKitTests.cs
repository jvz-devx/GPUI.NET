using Gpx;
using Gpx.ComponentKit;
using Gpx.ComponentKit.Base;
using Gpx.Testing;
using static Gpx.Ui;

namespace Gpx.ComponentKit.Tests;

// R12-COVER: Kit keyboard paths no suite reached before (Linux headless coverage union), checked against small models.
static class CoverageGapKitTests
{
    // The enabled index reached from `from` by stepping `dir`, wrapping when loop; null when there is none.
    static int? Reach(bool[] disabled, int from, int dir, bool loop)
    {
        int n = disabled.Length;
        for (int k = 1; k <= n; k++)
        {
            int i = from + dir * k;
            if (loop) i = ((i % n) + n) % n;
            else if (i < 0 || i >= n) return null;
            if (!disabled[i]) return i;
        }
        return null;
    }

    public static void Register(TestRegistry t) => t.Group("cover", t =>
    {
        // ListNavigator.HandleKey: up/down step over disabled items (wrapping only when Loop), home/pageup and end/pagedown pick
        // the first and last enabled item, modified keys are not consumed, and a letter consumes only when typeahead matches.
        t.Test("listnav: HandleKey moves, wraps, jumps and types ahead like a list model", () =>
            Prop.ForAll(g => (Disabled: g.List(0, 6, g => g.Chance(0.3)).ToArray(), Loop: g.Bool(), Start: g.Int(-1, 5),
                Keys: g.List(1, 10, g => g.Pick("up", "down", "home", "end", "pageup", "pagedown", "ctrl-down", "alt-up", "cmd-end", "a", "b", "z", "space", "enter"))), c =>
            {
                string[] labels = ["apple", "banana", "avocado", "berry", "cherry", "apricot"];
                int n = c.Disabled.Length;
                var nav = new ListNavigator { Count = n, IsDisabled = i => c.Disabled[i], Label = i => labels[i], Loop = c.Loop,
                    Highlighted = n == 0 ? -1 : Math.Min(c.Start, n - 1) };
                var now = TimeSpan.Zero;
                string? prev = null;
                foreach (var key in c.Keys)
                {
                    // Past the typeahead timeout, so each letter starts a new buffer; right after a space the next key comes
                    // within the timeout, so a space that reached the buffer would spoil the letter after it.
                    now += prev == "space" ? TimeSpan.FromMilliseconds(100) : TimeSpan.FromSeconds(2);
                    prev = key;
                    var stroke = Keystroke.Parse(key);
                    if (key.Length == 1) stroke = stroke with { KeyChar = key };
                    if (key == "space") stroke = stroke with { KeyChar = " " }; // platforms report the typed space
                    int before = nav.Highlighted;
                    bool consumed = nav.HandleKey(stroke, now);
                    string at = $"{key} from {before} (n {n}, loop {c.Loop})";
                    int? first = Enumerable.Range(0, n).Where(i => !c.Disabled[i]).Select(i => (int?)i).FirstOrDefault();
                    int? last = Enumerable.Range(0, n).Where(i => !c.Disabled[i]).Select(i => (int?)i).LastOrDefault();
                    switch (key)
                    {
                        case "down":
                            Assert.True(consumed, at);
                            Assert.Equal(n == 0 ? -1 : Reach(c.Disabled, before, +1, c.Loop) ?? before, nav.Highlighted, at);
                            break;
                        case "up":
                            Assert.True(consumed, at);
                            Assert.Equal(n == 0 ? -1 : Reach(c.Disabled, before < 0 ? n : before, -1, c.Loop) ?? before, nav.Highlighted, at);
                            break;
                        case "home" or "pageup": Assert.True(consumed, at); Assert.Equal(first ?? -1, nav.Highlighted, at); break;
                        case "end" or "pagedown": Assert.True(consumed, at); Assert.Equal(last ?? -1, nav.Highlighted, at); break;
                        case "a" or "b" or "z":
                        {
                            // A fresh one-letter buffer searches from the item after the highlighted one, wrapping.
                            int? match = Enumerable.Range(1, n).Select(k => (before + k) % n).Where(i => i >= 0 && !c.Disabled[i] && labels[i].StartsWith(key))
                                .Select(i => (int?)i).FirstOrDefault();
                            Assert.Equal(match is not null, consumed, at + ": typeahead consumed");
                            Assert.Equal(match ?? before, nav.Highlighted, at);
                            break;
                        }
                        default: // modified keys, space and enter
                            Assert.False(consumed, at);
                            Assert.Equal(before, nav.Highlighted, at);
                            break;
                    }
                }
            }));

        // RovingFocusGroup: arrows along the orientation move focus to the next enabled item (wrapping only when Loop), arrows
        // across it do nothing, Home and End go to the first and last enabled item.
        t.Test("roving: arrow keys follow the orientation, skip disabled items and wrap only when looping", () =>
            Prop.ForAll(g => (Disabled: g.List(2, 6, g => g.Chance(0.3)).ToArray(), Loop: g.Bool(),
                Orientation: g.Pick(RovingOrientation.Horizontal, RovingOrientation.Vertical, RovingOrientation.Both),
                Keys: g.List(1, 8, g => g.Pick("left", "right", "up", "down", "home", "end"))), c =>
            {
                if (c.Disabled.All(d => d)) return;
                int n = c.Disabled.Length;
                var focused = new List<int>();
                using var cx = H.Open((w, app) =>
                {
                    var box = Div().Flex().FlexCol();
                    var group = RovingFocusGroup.Begin(w, app, "grp").Orientation(c.Orientation).Loop(c.Loop).OnFocusItem((i, _, _) => focused.Add(i));
                    for (int i = 0; i < n; i++) box.Child(Div().Id("item-" + i).TrackFocus(group.Item("item-" + i, disabled: c.Disabled[i])).W(40).H(10));
                    return group.Attach(box);
                });
                cx.SimulateKeystrokes("tab");
                int cur = Array.FindIndex(c.Disabled, d => !d);
                var expected = new List<int>();
                foreach (var key in c.Keys)
                {
                    bool horizontal = key is "left" or "right", vertical = key is "up" or "down";
                    int? target = key switch
                    {
                        "home" => Reach(c.Disabled, -1, +1, false),
                        "end" => Reach(c.Disabled, n, -1, false),
                        _ when horizontal && c.Orientation == RovingOrientation.Vertical => null,
                        _ when vertical && c.Orientation == RovingOrientation.Horizontal => null,
                        "right" or "down" => Reach(c.Disabled, cur, +1, c.Loop),
                        _ => Reach(c.Disabled, cur, -1, c.Loop),
                    };
                    if (target is { } next && next != cur) { expected.Add(next); cur = next; }
                    cx.SimulateKeystrokes(key);
                }
                Assert.Equal(string.Join(",", expected), string.Join(",", focused),
                    $"{c.Orientation}, loop {c.Loop}, disabled [{string.Join(",", c.Disabled)}], keys {string.Join(" ", c.Keys)}");
            }, cases: 80));

        // Placement.Compute for Left/Right (which Popover.Placement accepts) had no caller in any suite. With x and y swapped,
        // Right must place exactly as Bottom and Left as Top: same flip rule, same alignment, same clamping into the viewport.
        t.Test("placement: left and right place like bottom and top with the axes swapped", () =>
            Prop.ForAll(g => (Ax: g.Int(-20, 300), Ay: g.Int(-20, 300), Aw: g.Int(0, 120), Ah: g.Int(0, 60), Cw: g.Int(1, 200), Ch: g.Int(1, 150),
                Vw: g.Int(50, 400), Vh: g.Int(50, 400), Gap: g.Int(0, 12), Right: g.Bool(),
                Align: g.Pick(OverlayAlign.Start, OverlayAlign.Center, OverlayAlign.End)), c =>
            {
                static Point T(Point p) => new(p.Y, p.X);
                var anchor = new Bounds(c.Ax, c.Ay, c.Aw, c.Ah);
                var content = new Size(c.Cw, c.Ch);
                var viewport = new Size(c.Vw, c.Vh);
                var vertical = Placement.Compute(anchor, content, viewport, c.Right ? OverlaySide.Bottom : OverlaySide.Top, c.Align, c.Gap);
                var horizontal = Placement.Compute(new Bounds(c.Ay, c.Ax, c.Ah, c.Aw), new Size(c.Ch, c.Cw), new Size(c.Vh, c.Vw),
                    c.Right ? OverlaySide.Right : OverlaySide.Left, c.Align, c.Gap);
                Assert.Equal(T(vertical), horizontal, $"{(c.Right ? "right" : "left")} {c.Align}");
            }));

        // The whole public Collapsible API had no caller: the retained flag starts at defaultOpen per id, the trigger toggles it by
        // pointer, accessibility press, Enter and Space, and content is built only while open.
        t.Test("collapsible: the uncontrolled disclosure starts at its default per id, toggles on click, press, Enter and Space, and builds content only while open", () =>
        {
            int built = 0;
            using var cx = H.Open((w, app) =>
            {
                var root = Div().Flex().FlexCol();
                foreach (var (id, label, dflt) in new[] { ("shipping", "Shipping", false), ("returns", "Returns", true) })
                {
                    bool open = Collapsible.Uncontrolled(w, id, dflt, out var setOpen);
                    root.Child(Collapsible.Build(w, app, id, open, setOpen, Div().H(20).W(120).Role(AccessibilityRole.Button).AriaLabel(label),
                        () => { built++; return Div().Id(id + "-answer").H(20).Role(AccessibilityRole.Group).AriaLabel(label + " answer"); }));
                }
                return root;
            });
            AccessibilityTree Tree() { cx.Window!.AccessibilityActive = true; cx.RunUntilParked(); return cx.Window!.AccessibilityTree; }
            AccessibilityNode Trigger(string label) => Tree().Nodes.Single(n => n.Role == AccessibilityRole.Button && n.Label == label);
            string Shown() => string.Join(",", Tree().Nodes.Where(n => n.Role == AccessibilityRole.Group).Select(n => n.Label));

            Assert.Equal("Returns answer", Shown(), "each id starts at its own default");
            cx.SimulateClick(Trigger("Shipping").Bounds.Center);
            Assert.Equal("Shipping answer,Returns answer", Shown(), "click opens");
            Assert.True(cx.Update(app => cx.Window!.PerformAccessibilityAction(Trigger("Returns").Id, AccessibilityAction.Click, app)));
            Assert.Equal("Shipping answer", Shown(), "accessibility press closes the other one only");
            cx.SimulateKeystrokes("enter");
            Assert.Equal("Shipping answer,Returns answer", Shown(), "Enter on the focused trigger toggles it again");
            cx.SimulateKeystrokes("space");
            Assert.Equal("Shipping answer", Shown(), "Space toggles too");
            cx.SimulateClick(Trigger("Shipping").Bounds.Center);
            Assert.Equal("", Shown(), "click closes");
            built = 0;
            cx.Update(app => cx.Window!.Refresh());
            cx.RunUntilParked();
            Assert.Equal(0, built, "closed content is not built");
        });

        // CommandPalette: Up (the Prev action) wraps backwards, hovering a row highlights it, a press inside the panel keeps it
        // open and a press on the scrim around it closes it through OnOpenChange(false).
        t.Test("command-palette: Up and Down wrap the highlight, hover highlights a row, and only a press on the scrim closes", () =>
        {
            bool open = true; var changes = new List<bool>();
            using var cx = H.Open((w, app) => Div().P(10).Child(Kit.CommandPalette("palette", open)
                .Commands(Kit.Command("Open file").OnRun((_, _) => { }), Kit.Command("Toggle dark theme").OnRun((_, _) => { }),
                          Kit.Command("Sort rows").OnRun((_, _) => { }))
                .OnOpenChange((v, w2, _) => { open = v; changes.Add(v); w2.Refresh(); })));
            AccessibilityTree Tree() { cx.Window!.AccessibilityActive = true; cx.RunUntilParked(); return cx.Window!.AccessibilityTree; }
            List<AccessibilityNode> Rows() => Tree().Nodes.Where(n => n.Role == AccessibilityRole.ListItem).ToList();
            int Highlight() => Rows().FindIndex(r => r.Selected == true);

            int model = 0;
            Assert.Equal(model, Highlight(), "first command highlighted on open");
            foreach (var key in new[] { "up", "up", "down", "down", "down", "up" })
            {
                cx.SimulateKeystrokes(key);
                model = (model + (key == "down" ? 1 : -1) + 3) % 3;
                Assert.Equal(model, Highlight(), $"after {key}");
            }
            foreach (int i in new[] { 2, 0, 1 })
            {
                cx.SimulateMouseMove(Rows()[i].Bounds.Center);
                cx.RunUntilParked();
                Assert.Equal(i, Highlight(), $"hover row {i}");
            }
            var query = Tree().Nodes.Single(n => n.Role == AccessibilityRole.TextInput);
            cx.SimulateClick(query.Bounds.Center);
            Assert.True(open, "a press inside the panel keeps it open");
            Assert.Equal(0, changes.Count);
            cx.SimulateClick(new Point(3, 3));
            Assert.SequenceEqual(new[] { false }, changes, "a press on the scrim closes once");
            Assert.False(Tree().Nodes.Any(n => n.Role == AccessibilityRole.Dialog), "palette gone");
        });

        // Select: Down or Up on the focused, closed trigger opens the list; modified arrows and other keys leave it closed.
        t.Test("select: Down or Up on the focused closed trigger opens it, modified arrows and other keys do not", () =>
        {
            using var cx = H.Open((w, app) => Div().P(10).Child(Kit.Select("plan", "pro").AriaLabel("Plan")
                .Option("free", "Free").Option("pro", "Pro").Option("team", "Team").OnChange((_, _, _) => { })));
            AccessibilityTree Tree() { cx.Window!.AccessibilityActive = true; cx.RunUntilParked(); return cx.Window!.AccessibilityTree; }
            bool? Expanded() => Tree().Nodes.Single(n => n.Role == AccessibilityRole.ComboBox).Expanded;
            var combo = Tree().Nodes.Single(n => n.Role == AccessibilityRole.ComboBox).Id;
            Assert.True(cx.Update(app => cx.Window!.PerformAccessibilityAction(combo, AccessibilityAction.Focus, app)));
            foreach (var key in new[] { "ctrl-down", "alt-up", "shift-down", "x", "left" })
            {
                cx.SimulateKeystrokes(key);
                Assert.Equal(false, Expanded(), key);
            }
            foreach (var key in new[] { "down", "up" })
            {
                cx.SimulateKeystrokes(key);
                Assert.Equal(true, Expanded(), key + " opens");
                Assert.Equal("Pro", Tree() is var t2 && t2.Focused >= 0 ? t2.Nodes[t2.Focused].Label : null, "the selected option is highlighted");
                cx.SimulateKeystrokes("escape");
                Assert.Equal(false, Expanded(), "escape closes");
                Assert.Equal("Plan", Tree() is var t3 && t3.Focused >= 0 ? t3.Nodes[t3.Focused].Label : null, "focus back on the trigger");
            }
        });
    });
}
