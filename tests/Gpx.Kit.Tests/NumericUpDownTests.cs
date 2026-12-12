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
    static void Invariant(Action body) => WithCulture(CultureInfo.InvariantCulture, body);

    static void WithCulture(CultureInfo culture, Action body)
    {
        var old = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = culture;
        try { body(); } finally { CultureInfo.CurrentCulture = old; }
    }

    // The tests run with InvariantGlobalization, which has no data for de-DE or nl-NL, so these cultures are the invariant one
    // with the separators those cultures use.
    static CultureInfo Culture(string decimalSeparator, string groupSeparator, int[]? groupSizes = null)
    {
        var c = (CultureInfo)CultureInfo.InvariantCulture.Clone();
        c.NumberFormat.NumberDecimalSeparator = decimalSeparator;
        c.NumberFormat.NumberGroupSeparator = groupSeparator;
        if (groupSizes is not null) c.NumberFormat.NumberGroupSizes = groupSizes;
        return c;
    }

    static readonly CultureInfo DeLike = Culture(",", ".");            // de-DE and nl-NL: 1.234,5
    static readonly CultureInfo FrLike = Culture(",", "\u202F");       // fr-FR: 1 234,5 with a narrow no-break space
    static readonly CultureInfo HiLike = Culture(".", ",", [3, 2]);    // hi-IN: 12,34,567.5

    static double? Parse(CultureInfo c, string text)
    {
        double v = 0;
        bool ok = false;
        WithCulture(c, () => ok = NumericUpDown.TryParse(text, out v));
        return ok ? v : null;
    }

    static int FocusListeners(TestAppContext cx) =>
        ((System.Collections.ICollection)typeof(Window).GetField("_focusListeners", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!
            .GetValue(cx.Window!)!).Count;

    static void Refresh(TestAppContext cx) { cx.Update(_ => cx.Window!.Refresh()); cx.RunUntilParked(); }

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

            t.Test("a11y: SpinButton with value, numeric value and step (min and max only with a range); Increment and Decrement step; labelled TextInput, Increase/Decrease buttons; disabled is no tab stop and inert", () => Invariant(() =>
            {
                double v = 2;
                var cx = H.Open((w, app) => Div().P(10).Flex().FlexCol().Gap(8)
                    .Child(Kit.NumericUpDown("n", v).Range(0, 5).Step(0.25).AriaLabel("Ratio").OnChange((x, w2, _) => { v = x; w2.Refresh(); }))
                    .Child(Kit.NumericUpDown("d", 1).AriaLabel("Off").Disabled().OnChange((x, _, _) => v = -1))
                    .Child(Kit.NumericUpDown("u", 7).AriaLabel("Unbounded").OnChange((_, _, _) => { })));
                var tree = Ax(cx);
                var group = tree.Nodes.Single(n => n.Role == AccessibilityRole.SpinButton && n.Label == "Ratio");
                Assert.Equal("2.00", group.Value, "the spin button carries the shown value");
                Assert.True(group.NumericValue == 2 && group.MinValue == 0 && group.MaxValue == 5 && group.Step == 0.25, "numeric value, range and step");
                Assert.True(group.Actions.HasFlag(AccessibilityActions.Increment) && group.Actions.HasFlag(AccessibilityActions.Decrement));
                var free = tree.Nodes.Single(n => n.Role == AccessibilityRole.SpinButton && n.Label == "Unbounded");
                Assert.True(free.NumericValue == 7 && free.MinValue is null && free.MaxValue is null, "no range: no ±1.8e308 bounds");
                var input = tree.Nodes.Single(n => n.Role == AccessibilityRole.TextInput && n.Label == "Ratio");
                var inc = Button(cx, "Increase Ratio");
                Assert.True(input.Parent == group.Index && inc.Parent == group.Index, "the input and the buttons sit in the spin button");
                cx.Update(app => cx.Window!.PerformAccessibilityAction(group.Id, AccessibilityAction.Increment, app));
                cx.RunUntilParked();
                Assert.Equal(2.25, v, "Increment adds a step");
                cx.Update(app => cx.Window!.PerformAccessibilityAction(group.Id, AccessibilityAction.Decrement, app));
                cx.RunUntilParked();
                Assert.Equal(2.0, v, "Decrement subtracts one");
                Assert.True(inc.Actions.HasFlag(AccessibilityActions.Click));
                Press(cx, "Increase Ratio");
                Assert.Equal(2.25, v, "Click on Increase adds a step");

                Assert.Equal(2, cx.Window!.TabOrder.Count, "the disabled field is no tab stop (the other two are)");
                var off = tree.Nodes.Single(n => n.Role == AccessibilityRole.TextInput && n.Label == "Off");
                Assert.True(off.Disabled, "the disabled input says so");
                Assert.False(Button(cx, "Increase Off").Actions.HasFlag(AccessibilityActions.Click), "disabled buttons have no Click");
                var offSpin = Ax(cx).Nodes.Single(n => n.Role == AccessibilityRole.SpinButton && n.Label == "Off");
                Assert.True(offSpin.Disabled && !offSpin.Actions.HasFlag(AccessibilityActions.Increment), "a disabled spin button has no Increment");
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

            t.Test("parsing: group separators count only where the culture puts them, and '.' typed in a comma-decimal culture is the decimal point (cultures built from the invariant one)", () =>
            {
                var cases = new (CultureInfo Culture, string Name, string Text, double? Expect)[]
                {
                    (DeLike, "de", "1,5", 1.5), (DeLike, "de", "1.5", 1.5), (DeLike, "de", "1.500", 1500), (DeLike, "de", "1.500,25", 1500.25),
                    (DeLike, "de", "12.345.678", 12345678), (DeLike, "de", "-1.500", -1500), (DeLike, "de", "1.50.0", null),
                    (DeLike, "de", "1,500.25", null), (DeLike, "de", "1.5e3", 1500),
                    (CultureInfo.InvariantCulture, "invariant", "1,5", null), (CultureInfo.InvariantCulture, "invariant", "10,00", null),
                    (CultureInfo.InvariantCulture, "invariant", "1,000", 1000), (CultureInfo.InvariantCulture, "invariant", "1,000.5", 1000.5),
                    (CultureInfo.InvariantCulture, "invariant", "1.5", 1.5), (CultureInfo.InvariantCulture, "invariant", "1,0,0", null),
                    (FrLike, "fr", "1 000,5", 1000.5), (FrLike, "fr", "1\u202F000", 1000), (FrLike, "fr", "1.5", 1.5),
                    (HiLike, "hi", "12,34,567", 1234567), (HiLike, "hi", "1,234,567", null), (HiLike, "hi", "999", 999),
                    (Culture(".", ",", [3, 0]), "one group", "12345,678", 12345678),
                    (Culture(".", ",", [3, 0]), "one group", "12,345,678", null),
                    (Culture(".", ",", []), "no groups", "1,234", null),
                };
                foreach (var (culture, name, text, expect) in cases)
                    Assert.Equal(expect, Parse(culture, text), $"{name}: \"{text}\"");
            });

            t.Test("regress/numeric: formatted and grouped values round-trip, and misplaced separators never scale a value up", () =>
            {
                var cultures = new[] { CultureInfo.InvariantCulture, DeLike, FrLike, HiLike, Culture(".", ",", [3, 0]), Culture(".", ",", []) };
                Prop.ForAll(g => (g.Int(0, cultures.Length - 1), g.Int(-2_000_000, 2_000_000), g.Int(0, 999), g.Int(0, 3), g.Int(1, 4)), input =>
                {
                    var (ci, whole, frac, decimals, tail) = input;
                    var c = cultures[ci];
                    double v = Math.Round(whole + frac / 1000.0, decimals);
                    string shown = "";
                    WithCulture(c, () => shown = NumericUpDown.Format(v, decimals));
                    Assert.Equal<double?>(v, Parse(c, shown), $"culture {ci}: \"{shown}\" parses back to {v}");
                    string grouped = v.ToString("N" + decimals, c);
                    Assert.Equal<double?>(v, Parse(c, grouped), $"culture {ci}: grouped \"{grouped}\" parses back to {v}");
                    string digits = Math.Abs(whole).ToString(CultureInfo.InvariantCulture), more = new string('7', tail);
                    string canonical = long.Parse(digits + more, CultureInfo.InvariantCulture).ToString("N0", c);
                    foreach (var sep in new[] { c.NumberFormat.NumberDecimalSeparator, c.NumberFormat.NumberGroupSeparator, ".", "," })
                    {
                        var text = digits + sep + more;
                        if (Parse(c, text) is { } p && text != canonical && whole != 0)
                            Assert.True(p < Math.Abs(whole) + 1, $"culture {ci}: \"{text}\" parsed to {p}, more than {digits}");
                    }
                }, cases: 300);
            });

            t.Test("a comma-decimal culture: \"1.5\" typed and committed is 1.5, \"1.500\" is 1500, and the field shows \"1,50\"", () =>
            {
                double v = 0;
                var cx = H.Open((w, app) => Div().P(10).Child(Kit.NumericUpDown("n", v).Range(0, 100000).Decimals(2).AriaLabel("Price")
                    .OnChange((x, w2, _) => { v = x; w2.Refresh(); })));
                WithCulture(DeLike, () =>
                {
                    Refresh(cx);
                    cx.SimulateKeystrokes("tab");
                    Type(cx, "1.5");
                    cx.SimulateKeystrokes("enter");
                    Assert.Equal(1.5, v, "'.' is no thousands separator between 1 and 5");
                    Assert.Equal("1,50", Text(cx, "Price"));
                    Type(cx, "1.500");
                    cx.SimulateKeystrokes("enter");
                    Assert.Equal(1500.0, v, "'.' in a group position is a thousands separator");
                });
            });

            t.Test("unmounting a field releases its input entity and its focus-out listener; mounted again it works, and typing it held is not reported", () => Invariant(() =>
            {
                bool show = true;
                double v = 1;
                var log = new List<double>();
                var cx = H.Open((w, app) => Div().P(10).Flex().FlexCol()
                    .Child(show ? Kit.NumericUpDown("n", v).AriaLabel("N").OnChange((x, w2, _) => { log.Add(x); v = x; w2.Refresh(); }) : Div().Id("gone"))
                    .Child(Kit.Button("Other")));
                int listeners = FocusListeners(cx), entities = cx.App.EntityCount;
                for (int i = 0; i < 6; i++)
                {
                    show = false; Refresh(cx);
                    show = true; Refresh(cx);
                }
                Assert.Equal(listeners, FocusListeners(cx), "no focus-out listener left behind by the unmounted fields");
                Assert.Equal(entities, cx.App.EntityCount, "no text input entity left behind by the unmounted fields");

                cx.SimulateKeystrokes("tab");
                Type(cx, "7");
                show = false; Refresh(cx);
                Assert.Equal(0, log.Count, "a field that is gone reports nothing, not even typing it held when it went");
                show = true; Refresh(cx);
                Assert.Equal("1", Text(cx, "N"), "mounted again, it shows the app's value");
                cx.SimulateKeystrokes("tab");
                Type(cx, "4");
                cx.SimulateKeystrokes("enter");
                Assert.SequenceEqual(new[] { 4.0 }, log, "and it reports again");
            }));

            t.Test("Home and End go to the minimum and maximum when a range is set; without one they move the caret", () => Invariant(() =>
            {
                double v = 5, w2v = 7;
                var cx = H.Open((w, app) => Div().P(10).Flex().FlexCol().Gap(8)
                    .Child(Kit.NumericUpDown("n", v).Range(-3, 12).AriaLabel("Ranged").OnChange((x, w2, _) => { v = x; w2.Refresh(); }))
                    .Child(Kit.NumericUpDown("m", w2v).AriaLabel("Free").OnChange((x, w2, _) => { w2v = x; w2.Refresh(); })));
                cx.SimulateKeystrokes("tab home");
                Assert.Equal(-3.0, v, "Home: the minimum");
                cx.SimulateKeystrokes("end");
                Assert.Equal(12.0, v, "End: the maximum");
                Type(cx, "4");
                cx.SimulateKeystrokes("home");
                Assert.Equal(-3.0, v, "Home commits nothing typed first: it sets the minimum");
                Assert.Equal("-3", Text(cx, "Ranged"));

                cx.SimulateKeystrokes("tab");
                Type(cx, "23");
                cx.SimulateKeystrokes("home");
                cx.SimulateInput("1");
                cx.SimulateKeystrokes("end");
                cx.SimulateInput("9");
                cx.SimulateKeystrokes("enter");
                Assert.Equal(1239.0, w2v, "without a range Home and End move the caret in the text");
            }));

            t.Test("holding a step button repeats after a delay until release (inside or out), a bound, disabling, unmount or deactivation; a click steps once", () => Invariant(() =>
            {
                double v = 0, max = 1000;
                bool show = true, disabled = false;
                var cx = H.Open((w, app) => Div().P(10).Child(show
                    ? Kit.NumericUpDown("n", v).Range(0, max).Decimals(0).AriaLabel("N").Disabled(disabled).OnChange((x, w2, _) => { v = x; w2.Refresh(); })
                    : Div().Id("gone")));
                Point Inc() => Button(cx, "Increase N").Bounds.Center;
                int spawns = cx.PendingSpawnCount;
                void Settled(string why) { cx.AdvanceClock(TimeSpan.FromSeconds(2)); Assert.Equal(spawns, cx.PendingSpawnCount, $"{why}: no repeat left running"); }

                cx.SimulateClick(Inc());
                Assert.Equal(1.0, v, "a click steps once");
                Settled("after a click");
                Assert.Equal(1.0, v);

                var at = Inc();
                cx.SimulateMouseDown(at); cx.RunUntilParked();
                Assert.Equal(2.0, v, "the press steps at once");
                cx.AdvanceClock(TimeSpan.FromMilliseconds(390));
                Assert.Equal(2.0, v, "no repeat before the delay");
                cx.AdvanceClock(TimeSpan.FromMilliseconds(20));
                Assert.Equal(3.0, v, "the first repeat after the delay");
                cx.AdvanceClock(TimeSpan.FromMilliseconds(5 * 60));
                Assert.Equal(8.0, v, "then one step per interval");
                cx.SimulateMouseUp(at); cx.RunUntilParked();
                Settled("released inside");
                Assert.Equal(8.0, v);

                cx.SimulateMouseDown(at); cx.RunUntilParked();
                cx.AdvanceClock(TimeSpan.FromMilliseconds(500));
                double held = v;
                cx.SimulateMouseUp(new Point(600, 400)); cx.RunUntilParked();
                Settled("released outside");
                Assert.Equal(held, v);

                cx.SimulateMouseDown(at); cx.RunUntilParked();
                cx.SimulateWindowActivation(false);
                cx.SimulateWindowActivation(true);
                held = v;
                Settled("window deactivated and reactivated before the first tick");
                Assert.Equal(held, v);
                cx.SimulateMouseUp(at);
                cx.RunUntilParked();

                cx.SimulateMouseDown(at); cx.RunUntilParked();
                disabled = true; Refresh(cx);
                held = v;
                Settled("disabled while held");
                Assert.Equal(held, v);
                cx.SimulateMouseUp(at);
                disabled = false; Refresh(cx);

                cx.SimulateMouseDown(at); cx.RunUntilParked();
                show = false; Refresh(cx);
                held = v;
                Settled("unmounted while held");
                Assert.Equal(held, v);
                cx.SimulateMouseUp(at);
                show = true; Refresh(cx);

                v = 995; Refresh(cx);
                cx.SimulateMouseDown(at); cx.RunUntilParked();
                cx.AdvanceClock(TimeSpan.FromSeconds(1));
                Assert.Equal(1000.0, v, "stops at the maximum");
                Settled("held at the maximum");
                cx.SimulateMouseUp(at); cx.RunUntilParked();
                max = 1000.4; v = 999; Refresh(cx);
                cx.SimulateMouseDown(at); cx.RunUntilParked();
                Settled("held at the last representable value");
                Assert.Equal(1000.0, v);
                cx.SimulateMouseUp(at); cx.RunUntilParked();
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
                    var ops = g.List(1, 14, g2 => (g2.Pick("type", "enter", "escape", "up", "down", "pageup", "pagedown", "home", "end", "inc", "dec", "leave"),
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
                            var spin = Ax(cx).Nodes.Single(n => n.Role == AccessibilityRole.SpinButton);
                            Assert.Equal(shown, spin.Value, $"after {op}: the accessible value matches the text");
                            Assert.True(spin.NumericValue >= min && spin.NumericValue <= max && spin.Step == step,
                                $"after {op}: the accessible value {spin.NumericValue} and step {spin.Step} match the range and step");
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
