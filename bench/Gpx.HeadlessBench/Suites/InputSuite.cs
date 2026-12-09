using Gpx.Components;
using Gpx.Headless;
using static Gpx.Ui;

namespace Gpx.HeadlessBench.Suites;

/// <summary>
/// A focused single-line TextInput holding 10,000 characters, driven the way a user drives it: key events through the
/// window, each followed by the frame it causes. The caret blink timer is off so a frame depends only on the input.
/// </summary>
static class InputSuite
{
    const int Chars = 10_000;

    public static IEnumerable<Scenario> Scenarios()
    {
        // Delete the character before the caret in the middle of the text, then type a Z in its place: two edits and two
        // frames per step. The text has no capitals, so the checksum sees an edited line, and later steps swap Z for Z.
        yield return new Scenario("input", "backspace-type-mid-10k", () => BackspaceType(Chars / 2));
        yield return new Scenario("input", "backspace-type-end-10k", () => BackspaceType(Chars));

        // One caret move per step from the middle, left on odd steps and right on even ones. No text change.
        yield return new Scenario("input", "caret-left-right-mid-10k", () =>
        {
            var field = Field.Open(Chars / 2);
            var cx = field.Stage.Cx;
            var left = Keystroke.Parse("left");
            var right = Keystroke.Parse("right");
            int step = 0;
            return field.Run(() => cx.SimulateKeystroke((++step & 1) == 1 ? left : right));
        });

        // A click at a different x each step: hit test into the visible text, caret move, frame.
        yield return new Scenario("input", "click-caret-10k", () =>
        {
            var field = Field.Open(Chars / 2);
            var cx = field.Stage.Cx;
            var bounds = cx.Read(field.Input).LastBounds ?? throw new ScenarioShapeException("the text input was never painted");
            int step = 0;
            return field.Run(() =>
            {
                var point = new Point(bounds.Left + 3.37f + ++step * 37.13f % (bounds.Width - 6), bounds.Top + bounds.Height / 2);
                cx.SimulateMouseDown(point, MouseButton.Left, default, 1);
                cx.SimulateMouseUp(point);
            });
        });

        yield return new Scenario("input", "paint-10k", () =>
        {
            var field = Field.Open(Chars / 2);
            return field.Run(field.Stage.RefreshPaint);
        });
    }

    static ScenarioRun BackspaceType(int caret)
    {
        var field = Field.Open(caret);
        var cx = field.Stage.Cx;
        var backspace = Keystroke.Parse("backspace");
        var type = new Keystroke(new Modifiers(Shift: true), "z", "Z");
        return field.Run(() => { cx.SimulateKeystroke(backspace); cx.SimulateKeystroke(type); });
    }

    sealed class Field
    {
        public required Stage Stage { get; init; }
        public required Entity<TextInput> Input { get; init; }
        TimeSpan? _blink;

        public static Field Open(int caret)
        {
            var blink = TextInput.DefaultBlinkInterval;
            var cx = TestAppContext.New(new Size(800, 200), seed: Stage.Seed);
            try
            {
                TextInput.DefaultBlinkInterval = null;
                string text = Sample.Latin(1, Chars);
                var input = cx.Update(app => TextInput.New(app, text));
                var stage = Stage.Open(cx, (_, _, _) => Div().P(8).TextSize(14).Child(input));
                var window = stage.Window;
                stage.Update(app => input.Read(app).FocusHandle.Focus(window));
                stage.Update(app => input.Update(app, (field, context) => { field.Model.MoveTo(caret, false); context.Notify(); }));
                Expect.Equal(cx.Read(input).Text.Length, Chars, "text length");
                return new Field { Stage = stage, Input = input, _blink = blink };
            }
            catch
            {
                TextInput.DefaultBlinkInterval = blink;
                cx.Dispose();
                throw;
            }
        }

        public ScenarioRun Run(Action step) => Stage.Run(step, canonicalSteps: 1,
            detail: () => { var field = Stage.Cx.Read(Input); return $"chars={field.Text.Length} caret={field.Model.Caret} scroll_x={field.ScrollX:F2}"; },
            cleanup: () => TextInput.DefaultBlinkInterval = _blink,
            extra: () =>
            {
                var field = Stage.Cx.Read(Input);
                var h = Fnv64.New();
                h.Add(field.Text); h.Add(field.Model.Caret); h.Add(field.Model.Anchor); h.Add(field.ScrollX);
                return h.Value;
            });
    }
}
