using Gpx;
using Gpx.Components;
using Gpx.Headless;
using Gpx.Testing;
using static Gpx.Ui;

namespace Gpx.Input.Tests;

static class ComponentTests
{
    static (TestAppContext cx, Entity<TextInput> input) OpenInput(string text = "", string placeholder = "")
    {
        Entity<TextInput> input = null!;
        var (cx, h) = Harness.Open((w, ctx) =>
        {
            input ??= TextInput.New(ctx, text, placeholder);
            return Div().W(200).H(30).Child(input);
        });
        cx.Update(app => input.Read(app).FocusHandle.Focus(cx.Window!));
        cx.RunUntilParked();
        return (cx, input);
    }

    static string Text(TestAppContext cx, Entity<TextInput> e) => cx.Read(e).Text;

    // Keys as TextInput.DefaultBindings binds them on this host (src/Gpx.Components/TextInput.cs): "secondary-" is cmd on macOS and
    // ctrl on Windows/Linux (select-all, clipboard, undo/redo). Word motion differs: alt on macOS, ctrl on Windows/Linux; the line
    // start is cmd-left on macOS and home on Windows/Linux. So each OS exercises its own binding set.
    static readonly string Word = OperatingSystem.IsMacOS() ? "alt" : "ctrl";
    static readonly string LineStart = OperatingSystem.IsMacOS() ? "cmd-left" : "home";

    public static void Register(TestRegistry t)
    {
        t.Group("textinput", t =>
        {
            t.Test("typing/keystrokes and SimulateInput insert at the caret; events fire", () =>
            {
                var (cx, input) = OpenInput();
                var changes = new List<string>();
                cx.Update(app => app.Subscribe<TextInput, TextInputChanged>(input, (_, e, _) => changes.Add(e.Text)));
                cx.SimulateKeystrokes("h shift-i space");
                cx.SimulateInput("there");
                Assert.Equal("hI there", Text(cx, input));
                Assert.Equal("hI there", changes[^1]);
                Assert.Equal(8, changes.Count);
            });
            t.Test("editing/backspace removes whole emoji and combining clusters; alt-backspace deletes a word", () =>
            {
                var (cx, input) = OpenInput("go \U0001F468\u200D\U0001F469\u200D\U0001F467 cafe\u0301");
                cx.SimulateKeystrokes("backspace");
                Assert.Equal("go \U0001F468\u200D\U0001F469\u200D\U0001F467 caf", Text(cx, input));
                cx.SimulateKeystrokes(Word + "-backspace");
                Assert.Equal("go \U0001F468\u200D\U0001F469\u200D\U0001F467 ", Text(cx, input));
                cx.SimulateKeystrokes("backspace backspace");
                Assert.Equal("go ", Text(cx, input));
            });
            t.Test("selection/shift-arrows, cmd-a and typing over the selection; undo/redo", () =>
            {
                var (cx, input) = OpenInput("hello world");
                cx.SimulateKeystrokes(Word + "-shift-left");
                Assert.Equal("world", cx.Read(input).Model.SelectedText);
                cx.SimulateInput("there");
                Assert.Equal("hello there", Text(cx, input));
                cx.SimulateKeystrokes("secondary-a x");
                Assert.Equal("x", Text(cx, input));
                cx.SimulateKeystrokes("secondary-z");
                Assert.Equal("hello there", Text(cx, input));
                cx.SimulateKeystrokes("secondary-shift-z");
                Assert.Equal("x", Text(cx, input));
            });
            t.Test("clipboard/cut, copy and paste use the (headless) clipboard", () =>
            {
                var (cx, input) = OpenInput("abc def");
                cx.SimulateKeystrokes(Word + "-shift-left secondary-x");
                Assert.Equal("def", cx.ClipboardText);
                Assert.Equal("abc ", Text(cx, input));
                cx.SimulateKeystrokes(LineStart + " secondary-v");
                Assert.Equal("defabc ", Text(cx, input));
                cx.SimulateKeystrokes("secondary-a secondary-c");
                Assert.Equal("defabc ", cx.ClipboardText);
            });
            t.Test("ime/marked text is underlined, replaced while composing and committed once", () =>
            {
                var (cx, input) = OpenInput("x");
                cx.SimulateImeCompose("に");
                cx.SimulateImeCompose("にほ");
                var m = cx.Read(input).Model;
                Assert.Equal("xにほ", m.Text);
                Assert.Equal(new Utf16Range(1, 3), m.MarkedRange);
                var scene = cx.Scene()!;
                Assert.True(scene.Underlines.Count > 0, "marked range painted with an underline");
                var h = cx.PlatformWindow().InputHandler!;
                Assert.Equal(new Utf16Range(1, 3), h.MarkedTextRange());
                var b = h.BoundsForRange(new Utf16Range(1, 3));
                Assert.True(b is { Width: > 0 } bb && bb.Top >= 0, "candidate window anchor rect");
                cx.SimulateImeCommit("日本");
                Assert.Equal("x日本", cx.Read(input).Text);
                Assert.Null(cx.Read(input).Model.MarkedRange);
                cx.SimulateKeystrokes("secondary-z");
                Assert.Equal("x", Text(cx, input), "the whole composition is one undo step");
            });
            t.Test("mouse/click places caret, double click selects a word, drag selects", () =>
            {
                var (cx, input) = OpenInput("alpha beta");
                // Headless glyph advance is 0.5em = 8 px at 16 px font: "alpha " ends at 48 px.
                var origin = cx.Read(input).LastBounds!.Value.Origin;
                cx.SimulateClick(new Point(origin.X + 8 * 2 + 1, origin.Y + 5));
                Assert.Equal(2, cx.Read(input).Model.Caret);
                cx.SimulateClick(new Point(origin.X + 8 * 7 + 1, origin.Y + 5));
                cx.SimulateClick(new Point(origin.X + 8 * 7 + 1, origin.Y + 5));
                Assert.Equal("beta", cx.Read(input).Model.SelectedText);
                cx.AdvanceClock(TimeSpan.FromSeconds(1));
                cx.SimulateDrag(new Point(origin.X + 1, origin.Y + 5), new Point(origin.X + 8 * 5 + 1, origin.Y + 5));
                Assert.Equal("alpha", cx.Read(input).Model.SelectedText);
            });
            t.Test("submit/enter emits TextInputSubmitted and OnSubmit; placeholder shows when empty", () =>
            {
                var (cx, input) = OpenInput("", "Search…");
                string? submitted = null; string? cb = null;
                cx.Update(app => app.Subscribe<TextInput, TextInputSubmitted>(input, (_, e, _) => submitted = e.Text));
                cx.Update(app => input.Update(app, (t, _) => t.OnSubmit = (s, _, _) => cb = s));
                var glyphsEmpty = cx.Scene()!.MonochromeSprites.Count;
                Assert.True(glyphsEmpty > 0, "placeholder glyphs painted");
                cx.SimulateInput("q");
                cx.SimulateKeystrokes("enter");
                Assert.Equal("q", submitted); Assert.Equal("q", cb);
            });
            t.Test("scroll/long text scrolls horizontally to keep the caret visible", () =>
            {
                var (cx, input) = OpenInput(new string('w', 100));
                cx.SimulateKeystrokes("end");
                var t1 = cx.Read(input);
                Assert.True(t1.ScrollX < 0, "scrolled left to show the caret at the end");
                cx.SimulateKeystrokes("home");
                Assert.Near(0, cx.Read(input).ScrollX);
            });
        });

        t.Group("controls", t =>
        {
            t.Test("button/click, Tab focus then Enter and Space activate; disabled ignores input", () =>
            {
                int clicks = 0;
                var (cx, h) = Harness.Open((w, ctx) => Div().Flex().FlexCol()
                    .Child(new Button("ok", "OK").OnClick((_, _, _) => clicks++))
                    .Child(new Button("no", "No").Disabled().OnClick((_, _, _) => clicks += 100)));
                cx.SimulateClick(new Point(5, 5));
                Assert.Equal(1, clicks);
                cx.Update(app => cx.Window!.Blur()); cx.RunUntilParked();
                cx.SimulateKeystrokes("tab enter space");
                Assert.Equal(3, clicks);
                cx.SimulateKeystrokes("tab");
                Assert.Equal(1, cx.Window!.TabOrder.Count, "disabled button is not a tab stop");
            });
            t.Test("checkbox+switch/toggle by click and keyboard", () =>
            {
                bool check = false, sw = false;
                var (cx, h) = Harness.Open((w, ctx) => Div().Flex().FlexCol()
                    .Child(new Checkbox("c", check).Label("Agree").OnToggle((v, _, app) => { check = v; w.Refresh(); }))
                    .Child(new Switch("s", sw).Label("Wi-Fi").OnToggle((v, _, app) => { sw = v; w.Refresh(); })));
                cx.SimulateClick(new Point(5, 5));
                Assert.True(check);
                cx.SimulateKeystrokes("tab space");
                Assert.True(sw, "space toggles the focused switch");
                cx.SimulateKeystrokes("shift-tab space");
                Assert.False(check, "space toggles the focused checkbox back");
            });

            t.Test("theme/controls follow the app theme (cx.SetTheme); SetControlTheme wins; null goes back (C2, D-C-control-theme)", () =>
            {
                var (cx, h) = Harness.Open((w, c) => Div().P(4).Child(new Button("go", "Go")));
                bool Painted(Rgba color) { foreach (var q in cx.Scene()!.Quads.AsSpan()) if (q.Background.Color0 == color) return true; return false; }
                var dark = Gpx.Styling.Theme.Dark.Colors.Accent;
                Assert.True(dark != ControlTheme.Light.Accent, "test needs distinct accents");
                Assert.True(Painted(ControlTheme.Light.Accent), "no app theme: built-in light colors");
                cx.Update(app => Gpx.Styling.ThemeExtensions.SetTheme(app, Gpx.Styling.Theme.Dark));
                cx.RunUntilParked();
                Assert.True(Painted(dark) && !Painted(ControlTheme.Light.Accent), "dark app theme restyles the button");
                Assert.Equal(ControlTheme.FromTheme(Gpx.Styling.Theme.Dark), cx.Update(app => ControlTheme.For(app)));
                var custom = ControlTheme.Light with { Accent = Rgba.FromRgb(0x12ab34) };
                cx.Update(app => app.SetControlTheme(custom));
                cx.RunUntilParked();
                Assert.True(Painted(custom.Accent), "app-level control theme wins over the app theme");
                cx.Update(app => app.SetControlTheme(null));
                cx.RunUntilParked();
                Assert.True(Painted(dark), "null follows the app theme again");
            });
        });
    }
}
