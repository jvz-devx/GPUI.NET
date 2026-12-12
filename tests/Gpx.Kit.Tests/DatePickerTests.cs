using System.Globalization;
using Gpx;
using Gpx.ComponentKit;
using Gpx.ComponentKit.Base;
using Gpx.Headless;
using Gpx.Testing;
using static Gpx.Ui;

namespace Gpx.ComponentKit.Tests;

static class DatePickerTests
{
    // The invariant culture: Sunday first, "dddd, dd MMMM yyyy" for day names and "yyyy MMMM" for months.
    const string DayFormat = "dddd, dd MMMM yyyy";
    static readonly DateOnly Today = new(2026, 12, 11);

    static AccessibilityTree Ax(TestAppContext cx)
    {
        cx.Window!.AccessibilityActive = true;
        cx.RunUntilParked();
        return cx.Window!.AccessibilityTree;
    }

    static string Name(DateOnly d) => d.ToString(DayFormat, CultureInfo.InvariantCulture);
    static DateOnly Parse(string label) => DateOnly.ParseExact(label, DayFormat, CultureInfo.InvariantCulture);

    static string? FocusedLabel(TestAppContext cx)
    {
        var tree = Ax(cx);
        return tree.Focused >= 0 ? tree.Nodes[tree.Focused].Label : null;
    }

    // The day with the keyboard cursor: the grid's active descendant, which the tree reports as focused.
    static DateOnly Cursor(TestAppContext cx)
    {
        var tree = Ax(cx);
        Assert.True(tree.Focused >= 0 && tree.Nodes[tree.Focused].Role == AccessibilityRole.Cell, "a day has the focus");
        return Parse(tree.Nodes[tree.Focused].Label!);
    }

    static AccessibilityNode Node(TestAppContext cx, AccessibilityRole role, string label) =>
        Ax(cx).Nodes.Single(n => n.Role == role && n.Label == label);

    static bool Has(TestAppContext cx, AccessibilityRole role, string label) => Ax(cx).Nodes.Any(n => n.Role == role && n.Label == label);

    static void Act(TestAppContext cx, AccessibilityNode node, AccessibilityAction action = AccessibilityAction.Click)
    {
        cx.Update(app => cx.Window!.PerformAccessibilityAction(node.Id, action, app));
        cx.RunUntilParked();
    }

    static void Invariant(Action body)
    {
        var old = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        try { body(); } finally { CultureInfo.CurrentCulture = old; }
    }

    // An independent model of the keys, on DateTime: one day, one week, the week's ends, one month or year (DateTime.AddMonths
    // keeps the day or takes the month's last), then into the range.
    static DateOnly Model(DateOnly at, string key, DayOfWeek first, DateOnly min, DateOnly max)
    {
        var d = at.ToDateTime(TimeOnly.MinValue);
        int back = ((int)d.DayOfWeek - (int)first + 7) % 7;
        d = key switch
        {
            "left" => d.AddDays(-1), "right" => d.AddDays(1), "up" => d.AddDays(-7), "down" => d.AddDays(7),
            "home" => d.AddDays(-back), "end" => d.AddDays(6 - back),
            "pageup" => d.AddMonths(-1), "pagedown" => d.AddMonths(1),
            "shift-pageup" => d.AddYears(-1), "shift-pagedown" => d.AddYears(1),
            _ => d,
        };
        var r = DateOnly.FromDateTime(d);
        return r < min ? min : r > max ? max : r;
    }

    public static void Register(TestRegistry t)
    {
        t.Group("calendar", t =>
        {
            t.Test("arrows, Home/End and PageUp/PageDown (Shift: a year) move the cursor and the month; Enter and Space choose; the grid is one tab stop", () => Invariant(() =>
            {
                DateOnly? value = new DateOnly(2026, 1, 31);
                var log = new List<DateOnly>();
                var cx = H.Open((w, app) => Div().P(10).Flex().FlexCol().Gap(8)
                    .Child(Kit.Calendar("cal", value).Today(Today).FirstDayOfWeek(DayOfWeek.Monday).AriaLabel("Due")
                        .OnChange((d, w2, _) => { log.Add(d); value = d; w2.Refresh(); }))
                    .Child(Kit.Button("After")));
                Assert.Equal(4, cx.Window!.TabOrder.Count, "previous month, next month, the grid and the button");
                Assert.True(Has(cx, AccessibilityRole.Group, "Due"));
                Assert.True(Has(cx, AccessibilityRole.Grid, "2026 January"), "the grid is named after the shown month");
                var chosen = Node(cx, AccessibilityRole.Cell, Name(new DateOnly(2026, 1, 31)));
                Assert.Equal(true, chosen.Selected, "the value is selected");
                Assert.Equal(5, chosen.ColumnIndex, "Monday first: Saturday is the sixth column");

                cx.SimulateKeystrokes("tab tab tab");
                Assert.Equal(new DateOnly(2026, 1, 31), Cursor(cx), "the cursor starts on the value");
                cx.SimulateKeystrokes("pagedown");
                Assert.Equal(new DateOnly(2026, 2, 28), Cursor(cx), "a month on from the 31st: February's last day");
                Assert.True(Has(cx, AccessibilityRole.Grid, "2026 February"), "the month follows the cursor");
                cx.SimulateKeystrokes("pageup");
                Assert.Equal(new DateOnly(2026, 1, 28), Cursor(cx));
                cx.SimulateKeystrokes("shift-pagedown");
                Assert.Equal(new DateOnly(2027, 1, 28), Cursor(cx), "Shift+PageDown: a year");
                cx.SimulateKeystrokes("shift-pageup right");
                Assert.Equal(new DateOnly(2026, 1, 29), Cursor(cx));
                cx.SimulateKeystrokes("down");
                Assert.Equal(new DateOnly(2026, 2, 5), Cursor(cx), "Down: a week, into the next month");
                cx.SimulateKeystrokes("up left");
                Assert.Equal(new DateOnly(2026, 1, 28), Cursor(cx));
                cx.SimulateKeystrokes("home");
                Assert.Equal(new DateOnly(2026, 1, 26), Cursor(cx), "Home: the Monday of the week");
                cx.SimulateKeystrokes("end");
                Assert.Equal(new DateOnly(2026, 2, 1), Cursor(cx), "End: the Sunday, in the next month");
                Assert.Equal(0, log.Count, "moving chooses nothing");
                cx.SimulateKeystrokes("enter");
                Assert.SequenceEqual(new[] { new DateOnly(2026, 2, 1) }, log, "Enter chooses");
                Assert.Equal(true, Node(cx, AccessibilityRole.Cell, Name(new DateOnly(2026, 2, 1))).Selected);
                cx.SimulateKeystrokes("left space");
                Assert.SequenceEqual(new[] { new DateOnly(2026, 2, 1), new DateOnly(2026, 1, 31) }, log, "Space chooses");
                cx.SimulateKeystrokes("tab");
                Assert.Equal("After", FocusedLabel(cx), "Tab leaves the grid");

                Act(cx, Node(cx, AccessibilityRole.Button, "Next month"));
                Assert.True(Has(cx, AccessibilityRole.Grid, "2026 February"), "the next-month button shows the next month");
                Act(cx, Node(cx, AccessibilityRole.Cell, Name(new DateOnly(2026, 2, 14))));
                Assert.Equal(new DateOnly(2026, 2, 14), log[^1], "clicking a day chooses it");
                Assert.Equal(new DateOnly(2026, 2, 14), Cursor(cx), "and focuses the grid on it");
                Assert.Equal(false, Node(cx, AccessibilityRole.Cell, Name(new DateOnly(2026, 2, 15))).Selected, "only the value is selected");

                value = new DateOnly(2030, 5, 5);
                cx.Update(_ => cx.Window!.Refresh());
                Assert.Equal(new DateOnly(2030, 5, 5), Cursor(cx), "a new value from the app moves the cursor to it");
                Assert.True(Has(cx, AccessibilityRole.Grid, "2030 May"));
                cx.SimulateKeystrokes("right");
                cx.Update(_ => cx.Window!.Refresh());
                Assert.Equal(new DateOnly(2030, 5, 6), Cursor(cx), "the same value again leaves the cursor where the keys put it");
            }));

            t.Test("the cursor stays in the range; days outside it and a disabled calendar choose nothing; the first and last dates don't throw", () => Invariant(() =>
            {
                var log = new List<DateOnly>();
                var min = new DateOnly(2026, 1, 10);
                var max = new DateOnly(2026, 3, 20);
                var cx = H.Open((w, app) => Div().P(10).Child(Kit.Calendar("cal", null).Today(new DateOnly(2026, 1, 5)).Range(min, max)
                    .OnChange((d, _, _) => log.Add(d))));
                Assert.True(Node(cx, AccessibilityRole.Button, "Previous month").Disabled, "no month before the range");
                cx.SimulateKeystrokes("tab tab");
                Assert.Equal(min, Cursor(cx), "without a value the cursor starts on today, moved into the range");
                cx.SimulateKeystrokes("left pageup shift-pageup home");
                Assert.Equal(min, Cursor(cx), "nothing moves before the first day");
                var early = Node(cx, AccessibilityRole.Cell, Name(new DateOnly(2026, 1, 5)));
                Assert.True(early.Disabled, "days before the range are disabled");
                Act(cx, early);
                Assert.Equal(0, log.Count, "and choose nothing");
                cx.SimulateKeystrokes("pagedown pagedown pagedown shift-pagedown end right");
                Assert.Equal(max, Cursor(cx), "nothing moves past the last day");
                Assert.True(Node(cx, AccessibilityRole.Button, "Next month").Disabled);
                Assert.False(Node(cx, AccessibilityRole.Button, "Previous month").Disabled);
                Assert.Throws<ArgumentException>(() => Kit.Calendar("x", null).Range(max, min));

                foreach (var (edge, keys) in new[] { (DateOnly.MinValue, "left up home pageup shift-pageup"), (DateOnly.MaxValue, "right down end pagedown shift-pagedown") })
                {
                    var ex = H.Open((w, app) => Div().P(10).Child(Kit.Calendar("cal", edge).Today(Today)));
                    ex.Update(app => ex.Window!.Focus(ex.Window!.TabOrder[^1]));
                    ex.SimulateKeystrokes(keys);
                    Assert.Equal(edge, Cursor(ex), $"keys past {edge:O} stop there without throwing");
                }

                bool disabled = true;
                var dx = H.Open((w, app) => Div().P(10).Child(Kit.Calendar("cal", Today).Today(Today).Disabled(disabled)
                    .OnChange((d, _, _) => log.Add(d))));
                Assert.Equal(0, dx.Window!.TabOrder.Count, "a disabled calendar has no tab stops");
                Act(dx, Node(dx, AccessibilityRole.Cell, Name(Today.AddDays(1))));
                Assert.Equal(0, log.Count, "and ignores clicks");
                Assert.True(Node(dx, AccessibilityRole.Grid, "2026 December").Disabled);
            }));

            t.Test("right to left: the week runs from the right, Left moves forward, the month buttons swap; Home/End stay the week's ends", () => Invariant(() =>
            {
                var cx = H.Open((w, app) => Div().P(10).Child(Kit.Calendar("cal", Today).Today(Today).RightToLeft()));
                var tree = Ax(cx);
                var sunday = tree.Nodes.Single(n => n.Role == AccessibilityRole.ColumnHeader && n.Label == "Sunday");
                var monday = tree.Nodes.Single(n => n.Role == AccessibilityRole.ColumnHeader && n.Label == "Monday");
                Assert.True(sunday.Bounds.Left > monday.Bounds.Left, "Sunday, the first day, is on the right");
                Assert.True(Node(cx, AccessibilityRole.Button, "Previous month").Bounds.Left > Node(cx, AccessibilityRole.Button, "Next month").Bounds.Left,
                    "the previous month is on the right");
                cx.SimulateKeystrokes("tab tab tab");
                cx.SimulateKeystrokes("left");
                Assert.Equal(Today.AddDays(1), Cursor(cx), "Left: the next day");
                cx.SimulateKeystrokes("right right");
                Assert.Equal(Today.AddDays(-1), Cursor(cx));
                cx.SimulateKeystrokes("home");
                Assert.Equal(new DateOnly(2026, 12, 6), Cursor(cx), "Home: the Sunday");
            }));

            t.Test("regress/calendar: after any keys the cursor matches a DateTime model, stays in range, and its month shows each day once in weekday columns", () => Invariant(() =>
            {
                string[] keys = ["left", "right", "up", "down", "home", "end", "pageup", "pagedown", "shift-pageup", "shift-pagedown"];
                Prop.ForAll(g =>
                {
                    var min = new DateOnly(2024, 1, 1).AddDays(g.Int(0, 700));
                    var max = min.AddDays(g.Int(0, 900));
                    var value = min.AddDays(g.Int(-60, 1000));
                    var first = (DayOfWeek)g.Int(0, 6);
                    return (min, max, value, first, g.List(1, 25, g2 => g2.Pick(keys)));
                }, input =>
                {
                    var (min, max, value, first, seq) = input;
                    var cx = H.Open((w, app) => Div().P(10).Child(Kit.Calendar("cal", value).Today(Today).Range(min, max).FirstDayOfWeek(first)));
                    cx.Update(app => cx.Window!.Focus(cx.Window!.TabOrder[^1]));
                    cx.RunUntilParked();
                    var expected = value < min ? min : value > max ? max : value;
                    foreach (var key in seq)
                    {
                        cx.SimulateKeystrokes(key);
                        expected = Model(expected, key, first, min, max);
                        var at = Cursor(cx);
                        Assert.Equal(expected, at, $"after {key}");
                        var tree = Ax(cx);
                        var grid = tree.Nodes.Single(n => n.Role == AccessibilityRole.Grid);
                        Assert.Equal(at.ToString("yyyy MMMM", CultureInfo.InvariantCulture), grid.Label, "the cursor's month shows");
                        var rows = tree.Nodes.Where(n => n.Parent == grid.Index && n.Role == AccessibilityRole.Row).ToArray();
                        Assert.Equal(grid.RowCount, rows.Length, "every calendar row is reachable from the grid");
                        Assert.SequenceEqual(Enumerable.Range(0, 7), rows.Select(r => r.RowIndex!.Value), "header and six weeks");
                        Assert.SequenceEqual(Enumerable.Range(0, 7), tree.Nodes.Where(n => n.Parent == rows[0].Index &&
                            n.Role == AccessibilityRole.ColumnHeader).Select(n => n.ColumnIndex!.Value), "weekday columns");
                        var cells = tree.Nodes.Where(n => n.Role == AccessibilityRole.Cell).ToList();
                        var days = cells.Select(n => Parse(n.Label!)).ToList();
                        int inMonth = DateTime.DaysInMonth(at.Year, at.Month);
                        Assert.SequenceEqual(Enumerable.Range(1, inMonth).Select(d => new DateOnly(at.Year, at.Month, d)), days, "each day of the month once, in order");
                        int lead = ((int)new DateOnly(at.Year, at.Month, 1).DayOfWeek - (int)first + 7) % 7;
                        foreach (var (n, d) in cells.Zip(days))
                        {
                            int row = (lead + d.Day - 1) / 7 + 1;
                            Assert.Equal(((int)d.DayOfWeek - (int)first + 7) % 7, n.ColumnIndex, $"column of {d:O}");
                            Assert.Equal(row, n.RowIndex, $"row of {d:O}");
                            Assert.Equal(rows[row].Index, n.Parent, $"week parent of {d:O}");
                            Assert.Equal(d < min || d > max, n.Disabled, $"{d:O} is disabled only outside the range");
                        }
                    }
                }, cases: 60);
            }));
        });

        t.Group("date-picker", t =>
        {
            t.Test("opens on the chosen day with the grid focused; choosing closes it, reports and returns focus; Escape and Down; reopening starts on the value", () => Invariant(() =>
            {
                DateOnly? value = new DateOnly(2026, 3, 15);
                var log = new List<DateOnly>();
                var cx = H.Open((w, app) => Div().P(10).Flex().FlexCol().Gap(8)
                    .Child(Kit.DatePicker("due", value).Today(Today).AriaLabel("Due").OnChange((d, w2, _) => { log.Add(d); value = d; w2.Refresh(); }))
                    .Child(Kit.Button("After")));
                var trigger = Node(cx, AccessibilityRole.Button, "Due");
                Assert.Equal(Name(new DateOnly(2026, 3, 15)), trigger.Value, "the trigger shows the day as its value");
                Assert.Equal(false, trigger.Expanded);
                cx.SimulateKeystrokes("tab");
                Assert.Equal("Due", FocusedLabel(cx));
                cx.SimulateKeystrokes("enter");
                Assert.True(Has(cx, AccessibilityRole.Dialog, "Due"), "Enter opens the popover");
                Assert.Equal(true, Node(cx, AccessibilityRole.Button, "Due").Expanded);
                Assert.Equal(new DateOnly(2026, 3, 15), Cursor(cx), "the grid has the focus, on the value");
                cx.SimulateKeystrokes("right enter");
                Assert.SequenceEqual(new[] { new DateOnly(2026, 3, 16) }, log);
                Assert.False(Has(cx, AccessibilityRole.Dialog, "Due"), "choosing closes it");
                Assert.Equal("Due", FocusedLabel(cx), "focus returns to the trigger");
                Assert.Equal(Name(new DateOnly(2026, 3, 16)), Node(cx, AccessibilityRole.Button, "Due").Value);

                cx.SimulateKeystrokes("down");
                Assert.Equal(new DateOnly(2026, 3, 16), Cursor(cx), "Down opens it too");
                cx.SimulateKeystrokes("right right escape");
                Assert.False(Has(cx, AccessibilityRole.Dialog, "Due"), "Escape closes it");
                Assert.Equal("Due", FocusedLabel(cx));
                Assert.Equal(1, log.Count, "Escape chooses nothing");
                cx.SimulateKeystrokes("space");
                Assert.Equal(new DateOnly(2026, 3, 16), Cursor(cx), "reopened, the cursor is back on the value");
                cx.SimulateClick(new Point(600, 460));
                Assert.False(Has(cx, AccessibilityRole.Dialog, "Due"), "a click outside closes it");

                DateOnly? none = null;
                var nx = H.Open((w, app) => Div().P(10).Child(Kit.DatePicker("due", none).Today(Today).Placeholder("When?").Disabled()));
                var off = Node(nx, AccessibilityRole.Button, "Date");
                Assert.Equal("When?", off.Placeholder);
                Assert.True(off.Disabled);
                Assert.Equal(0, nx.Window!.TabOrder.Count, "a disabled picker is no tab stop");
                Act(nx, off);
                Assert.False(Ax(nx).Nodes.Any(n => n.Role == AccessibilityRole.Dialog), "and does not open");
            }));

            t.Test("the trigger grows to fit the long date unless given a width; mouse clicks open the picker and choose a day", () => Invariant(() =>
            {
                DateOnly? value = new DateOnly(2026, 9, 30);
                var log = new List<DateOnly>();
                var cx = H.Open((w, app) => Div().P(10).Flex().FlexCol().Gap(8)
                    .Child(Kit.DatePicker("long", value).Today(Today).AriaLabel("Long").OnChange((d, w2, _) => { log.Add(d); value = d; w2.Refresh(); }))
                    .Child(Kit.DatePicker("short", new DateOnly(2026, 6, 1)).Today(Today).AriaLabel("Short").Format("d"))
                    .Child(Kit.DatePicker("fixed", value).Today(Today).AriaLabel("Fixed").Width(Length.Rems(8))), size: new Size(640, 640));
                var longB = Node(cx, AccessibilityRole.Button, "Long").Bounds;
                var shortB = Node(cx, AccessibilityRole.Button, "Short").Bounds;
                Assert.Near(192, shortB.Width, 0.5f, "a short date: the 12rem minimum");
                Assert.True(longB.Width > shortB.Width + 40, $"\"Wednesday, 30 September 2026\" widens the trigger ({longB.Width} vs {shortB.Width})");
                Assert.Near(128, Node(cx, AccessibilityRole.Button, "Fixed").Bounds.Width, 0.5f, "a set width stays");

                cx.SimulateClick(longB.Center);
                Assert.True(Has(cx, AccessibilityRole.Dialog, "Long"), "a click on the trigger opens it");
                var day = Node(cx, AccessibilityRole.Cell, Name(new DateOnly(2026, 9, 10))).Bounds;
                cx.SimulateClick(day.Center);
                Assert.SequenceEqual(new[] { new DateOnly(2026, 9, 10) }, log, "a click on a day chooses it, once");
                Assert.False(Has(cx, AccessibilityRole.Dialog, "Long"), "and closes the picker");
                Assert.Equal("Long", FocusedLabel(cx), "focus returns to the trigger");
            }));

            t.Test("Escape in a picker inside a dialog closes only the picker", () => Invariant(() =>
            {
                bool open = true;
                var cx = H.Open((w, app) => Div().P(10).Child(Kit.Dialog("d", open).Title("T")
                    .Child(Kit.DatePicker("due", Today).Today(Today).AriaLabel("Due"))
                    .OnOpenChange((x, w2, _) => { open = x; w2.Refresh(); })));
                Act(cx, Node(cx, AccessibilityRole.Button, "Due"));
                Assert.Equal(Today, Cursor(cx));
                cx.SimulateKeystrokes("escape");
                Assert.False(Has(cx, AccessibilityRole.Dialog, "Due"), "the picker closed");
                Assert.True(open, "the dialog stays");
                cx.SimulateKeystrokes("escape");
                Assert.False(open, "the next Escape closes the dialog");
            }));
        });
    }
}
