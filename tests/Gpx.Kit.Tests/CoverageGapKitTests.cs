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
    });
}
