using System.Globalization;
using Gpx;
using Gpx.ComponentKit;
using Gpx.ComponentKit.Base;
using Gpx.Headless;
using Gpx.Testing;
using static Gpx.Ui;

namespace Gpx.ComponentKit.Tests;

static class NumericUpDownTests
{
    static AccessibilityTree Ax(TestAppContext cx)
    {
        cx.Window!.AccessibilityActive = true;
        cx.RunUntilParked();
        return cx.Window!.AccessibilityTree;
    }

    static string? Text(TestAppContext cx, string label) =>
        Ax(cx).Nodes.Single(n => n.Role == AccessibilityRole.TextInput && n.Label == label).Value;

    static AccessibilityNode Button(TestAppContext cx, string label) =>
        Ax(cx).Nodes.Single(n => n.Role == AccessibilityRole.Button && n.Label == label);

    static void Press(TestAppContext cx, string label)
    {
        var id = Button(cx, label).Id;
        cx.Update(app => cx.Window!.PerformAccessibilityAction(id, AccessibilityAction.Click, app));
        cx.RunUntilParked();
    }

    // Replaces the field's text the way a user does: select all, then type.
    static void Type(TestAppContext cx, string text)
    {
        cx.SimulateKeystrokes("secondary-a");
        if (text.Length == 0) cx.SimulateKeystrokes("backspace"); else cx.SimulateInput(text);
        cx.RunUntilParked();
    }

    // Formats are culture-dependent; the tests pin the invariant culture and put the old one back.
    static void Invariant(Action body)
    {
        var old = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        try { body(); } finally { CultureInfo.CurrentCulture = old; }
    }

    public static void Register(TestRegistry t)
    {
        t.Group("numeric", t =>
        {
            t.Test("typing and Enter commit, clamped and rounded; non-numbers and Escape go back; leaving the field commits", () => Invariant(() =>
            {
                double v = 5;
                var log = new List<double>();
                var cx = H.Open((w, app) => Div().P(10).Flex().FlexCol().Gap(8)
                    .Child(Kit.NumericUpDown("n", v).Range(0, 10).Step(0.5).AriaLabel("Amount")
                        .OnChange((x, w2, _) => { log.Add(x); v = x; w2.Refresh(); }))
                    .Child(Kit.Button("After")));
                Assert.Equal("5.0", Text(cx, "Amount"), "a step of 0.5 shows one decimal");
                cx.SimulateKeystrokes("tab");
                Type(cx, "7.25");
                Assert.Equal(0, log.Count, "typing alone reports nothing");
                cx.SimulateKeystrokes("enter");
                Assert.SequenceEqual(new[] { 7.3 }, log, "Enter commits, rounded to one decimal");
                Assert.Equal("7.3", Text(cx, "Amount"));

                Type(cx, "-0");
                cx.SimulateKeystrokes("enter");
                Assert.Equal("0.0", Text(cx, "Amount"), "-0 shows as 0");
                Type(cx, "7.3");
                cx.SimulateKeystrokes("enter");

                Type(cx, "abc");
                cx.SimulateKeystrokes("enter");
                Assert.Equal("7.3", Text(cx, "Amount"), "text that is no number goes back to the value");
                Type(cx, "99");
                cx.SimulateKeystrokes("escape");
                Assert.Equal("7.3", Text(cx, "Amount"), "Escape throws the typing away");
                Assert.Equal(3, log.Count);

                Type(cx, "99");
                cx.SimulateKeystrokes("tab");
                Assert.Equal(10.0, v, "leaving the field commits, clamped to the maximum");
                Assert.Equal("10.0", Text(cx, "Amount"));
                Type(cx, "-3");
                Assert.Equal(10.0, v, "typing in the button does nothing");
            }));

            t.Test("Up/Down step and Page Up/Down jump, clamped; a step commits typed text first; buttons step and stop at the ends", () => Invariant(() =>
            {
                double v = 3;
                var cx = H.Open((w, app) => Div().P(10).Child(Kit.NumericUpDown("n", v).Range(-5, 20).AriaLabel("Count")
                    .OnChange((x, w2, _) => { v = x; w2.Refresh(); })));
                cx.SimulateKeystrokes("tab up up");
                Assert.Equal(5.0, v, "Up adds a step");
                cx.SimulateKeystrokes("down");
                Assert.Equal(4.0, v);
                cx.SimulateKeystrokes("pageup");
                Assert.Equal(14.0, v, "Page Up adds ten steps");
                cx.SimulateKeystrokes("pageup");
                Assert.Equal(20.0, v, "clamped to the maximum");
                Assert.True(Button(cx, "Increase Count").Disabled, "Increase is off at the maximum");
                Type(cx, "-4");
                cx.SimulateKeystrokes("down");
                Assert.Equal(-5.0, v, "Down first commits -4, then steps to -5");
                Assert.Equal("-5", Text(cx, "Count"));
                Assert.True(Button(cx, "Decrease Count").Disabled, "Decrease is off at the minimum");
                Press(cx, "Increase Count");
                Press(cx, "Increase Count");
                Assert.Equal(-3.0, v, "the + button adds a step");
                Assert.False(Button(cx, "Decrease Count").Disabled);
                Assert.Equal(1, cx.Window!.TabOrder.Count, "the buttons are no tab stops");
            }));

            t.Test("a11y: Group with value, labelled TextInput, Increase/Decrease buttons; disabled is no tab stop and inert", () => Invariant(() =>
            {
                double v = 2;
                var cx = H.Open((w, app) => Div().P(10).Flex().FlexCol().Gap(8)
                    .Child(Kit.NumericUpDown("n", v).Range(0, 5).Step(0.25).AriaLabel("Ratio").OnChange((x, w2, _) => { v = x; w2.Refresh(); }))
                    .Child(Kit.NumericUpDown("d", 1).AriaLabel("Off").Disabled().OnChange((x, _, _) => v = -1)));
                var tree = Ax(cx);
                var group = tree.Nodes.Single(n => n.Role == AccessibilityRole.Group && n.Label == "Ratio");
                Assert.Equal("2.00", group.Value, "the group carries the value");
                var input = tree.Nodes.Single(n => n.Role == AccessibilityRole.TextInput && n.Label == "Ratio");
                var inc = Button(cx, "Increase Ratio");
                Assert.True(input.Parent == group.Index && inc.Parent == group.Index, "the input and the buttons sit in the group");
                Assert.True(inc.Actions.HasFlag(AccessibilityActions.Click));
                Press(cx, "Increase Ratio");
                Assert.Equal(2.25, v, "Click on Increase adds a step");

                Assert.Equal(1, cx.Window!.TabOrder.Count, "the disabled field is no tab stop");
                var off = tree.Nodes.Single(n => n.Role == AccessibilityRole.TextInput && n.Label == "Off");
                Assert.True(off.Disabled, "the disabled input says so");
                Assert.False(Button(cx, "Increase Off").Actions.HasFlag(AccessibilityActions.Click), "disabled buttons have no Click");
                Assert.Equal(2.25, v);
            }));

            t.Test("an app that keeps its value gets it shown again; a new value from the app replaces the text", () => Invariant(() =>
            {
                double v = 1;
                int calls = 0;
                var cx = H.Open((w, app) => Div().P(10).Child(Kit.NumericUpDown("n", v).AriaLabel("Fixed")
                    .OnChange((_, w2, _) => { calls++; w2.Refresh(); })));
                cx.SimulateKeystrokes("tab up");
                Assert.Equal(1, calls);
                Assert.Equal("1", Text(cx, "Fixed"), "the app kept 1, so the field shows 1 again");
                Type(cx, "8");
                cx.SimulateKeystrokes("enter");
                Assert.Equal(2, calls);
                Assert.Equal("1", Text(cx, "Fixed"), "a typed value the app did not take is replaced");
                v = 42;
                cx.Update(_ => cx.Window!.Refresh());
                Assert.Equal("42", Text(cx, "Fixed"), "a new value from the app shows");
            }));

            t.Test("with nothing typed, Escape closes the enclosing dialog and popover; with typing it only reverts", () => Invariant(() =>
            {
                bool open = true;
                double v = 1;
                var cx = H.Open((w, app) => Div().P(10).Child(Kit.Dialog("d", open).Title("T")
                    .Child(Kit.NumericUpDown("n", v).AriaLabel("N").OnChange((x, w2, _) => { v = x; w2.Refresh(); }))
                    .OnOpenChange((x, w2, _) => { open = x; w2.Refresh(); })));
                var tree = Ax(cx);
                Assert.Equal("N", tree.Focused >= 0 ? tree.Nodes[tree.Focused].Label : null, "the dialog focuses the field");
                Type(cx, "7");
                cx.SimulateKeystrokes("escape");
                Assert.True(open, "the first Escape throws the typing away and keeps the dialog");
                Assert.Equal("1", Text(cx, "N"));
                cx.SimulateKeystrokes("escape");
                Assert.False(open, "the second Escape closes the dialog");

                bool asked = false;
                var px = H.Open((w, app) => Div().P(10).Child(Kit.Popover("p", "Open").Open(true)
                    .Content(() => Kit.NumericUpDown("n", 1).AriaLabel("N"))
                    .OnOpenChange((x, _, _) => asked = !x)));
                px.SimulateKeystrokes("escape");
                Assert.True(asked, "Escape asks the popover to close");
            }));

            t.Test("invalid range, step and decimals throw; NaN and out-of-range values show clamped", () => Invariant(() =>
            {
                Assert.Throws<ArgumentOutOfRangeException>(() => Kit.NumericUpDown("x", 0).Range(2, 1));
                Assert.Throws<ArgumentOutOfRangeException>(() => Kit.NumericUpDown("x", 0).Range(double.NaN, 1));
                Assert.Throws<ArgumentOutOfRangeException>(() => Kit.NumericUpDown("x", 0).Step(0));
                Assert.Throws<ArgumentOutOfRangeException>(() => Kit.NumericUpDown("x", 0).PageStep(double.PositiveInfinity));
                Assert.Throws<ArgumentOutOfRangeException>(() => Kit.NumericUpDown("x", 0).Decimals(11));
                var cx = H.Open((w, app) => Div().P(10).Flex().FlexCol()
                    .Child(Kit.NumericUpDown("a", 500).Range(0, 9).AriaLabel("A"))
                    .Child(Kit.NumericUpDown("b", double.NaN).Range(3, 9).AriaLabel("B"))
                    .Child(Kit.NumericUpDown("c", 0.123456).Decimals(3).AriaLabel("C"))
                    .Child(Kit.NumericUpDown("e", -3).Range(-1.5, 1.5).Decimals(0).AriaLabel("E")));
                Assert.Equal("9", Text(cx, "A"));
                Assert.Equal("3", Text(cx, "B"), "NaN shows the value nearest 0");
                Assert.Equal("0.123", Text(cx, "C"));
                Assert.Equal("-1", Text(cx, "E"), "rounding stays inside a range whose bounds have more decimals than shown");
            }));

            t.Test("regress/numeric: every reported value is in range and rounded, and a commit shows the value", () =>
            {
                Prop.ForAll(g =>
                {
                    double min = g.Pick(-100.0, -1.5, 0.0, 7.0);
                    double max = min + g.Pick(0.0, 1.0, 10.0, 250.5);
                    double step = g.Pick(1.0, 0.5, 0.25, 0.1, 3.0);
                    double start = g.Pick(min, max, (min + max) / 2, double.NaN, 1e9, -1e9);
                    int dec = g.Pick(-1, -1, 0, 1, 2);   // -1: the default
                    var ops = g.List(1, 14, g2 => (g2.Pick("type", "enter", "escape", "up", "down", "pageup", "pagedown", "inc", "dec", "leave"),
                        g2.Pick("12", "-3.75", "0.05", "1e3", "abc", "", "  4  ", "-0", "99999999", "7.125", "1,000")));
                    return (min, max, step, start, dec, ops);
                }, input => Invariant(() =>
                {
                    var (min, max, step, start, dec, ops) = input;
                    int decimals = dec >= 0 ? dec : NumericUpDown.DefaultDecimals(step, min, max);
                    double v = start;
                    var reported = new List<double>();
                    // A range narrower than the shown precision (such as 1.5..1.5 with no decimals) holds no rounded value.
                    double p = Math.Pow(10, decimals);
                    bool representable = Math.Ceiling(Math.Round(min * p, 6)) <= Math.Floor(Math.Round(max * p, 6));
                    var cx = H.Open((w, app) => Div().P(10).Flex().FlexCol().Gap(8)
                        .Child(Kit.NumericUpDown("p", v).Range(min, max).Step(step).Decimals(decimals).AriaLabel("P")
                            .OnChange((x, w2, _) => { reported.Add(x); v = x; w2.Refresh(); }))
                        .Child(Kit.Button("Other")));
                    cx.SimulateKeystrokes("tab");
                    bool inField = true;
                    foreach (var (op, text) in ops)
                    {
                        // Every op but typing ends with the value shown, except a press on a button that is off at a bound.
                        bool commits = op != "type";
                        if (op is "inc" or "dec") commits = !Button(cx, op == "inc" ? "Increase P" : "Decrease P").Disabled;
                        switch (op)
                        {
                            case "type": if (!inField) { cx.SimulateKeystrokes("shift-tab"); inField = true; } Type(cx, text); break;
                            case "inc": Press(cx, "Increase P"); break;
                            case "dec": Press(cx, "Decrease P"); break;
                            case "leave": if (inField) { cx.SimulateKeystrokes("tab"); inField = false; } else { cx.SimulateKeystrokes("shift-tab"); inField = true; } break;
                            default: if (!inField) { cx.SimulateKeystrokes("shift-tab"); inField = true; } cx.SimulateKeystrokes(op); break;
                        }
                        foreach (var r in reported)
                        {
                            Assert.True(r >= min && r <= max, $"after {op} {text}: reported {r} outside [{min}, {max}]");
                            Assert.True(Math.Round(r, decimals) == r || !representable, $"after {op} {text}: reported {r} has more than {decimals} decimals");
                        }
                        if (commits)
                        {
                            var shown = Text(cx, "P");
                            var expect = NumericUpDown.Format(NumericUpDown.Normalize(v, min, max, decimals), decimals);
                            Assert.Equal(expect, shown, $"after {op} {text}: the field shows the value");
                            double parsed = double.Parse(shown!, CultureInfo.InvariantCulture);
                            Assert.True(!representable || parsed >= min && parsed <= max, $"after {op} {text}: the field shows {shown}, outside [{min}, {max}]");
                            Assert.False(parsed == 0 && shown!.StartsWith('-'), $"after {op} {text}: the field shows {shown}");
                        }
                    }
                }), cases: 60);
            });
        });
    }
}
