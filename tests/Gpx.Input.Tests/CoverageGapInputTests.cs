using Gpx;
using Gpx.Components;
using Gpx.Headless;
using Gpx.Testing;
using static Gpx.Ui;

namespace Gpx.Input.Tests;

// R12-COVER: Components key paths no suite reached before (Linux headless coverage union).
static class CoverageGapInputTests
{
    static readonly Dictionary<string, GridMove> GridKeys = new()
    {
        ["up"] = GridMove.Up, ["down"] = GridMove.Down, ["left"] = GridMove.Left, ["right"] = GridMove.Right,
        ["pageup"] = GridMove.PageUp, ["pagedown"] = GridMove.PageDown, ["home"] = GridMove.RowStart, ["end"] = GridMove.RowEnd,
    };

    static (TestAppContext cx, Entity<TextInput> input) OpenField(string text)
    {
        Entity<TextInput> input = null!;
        var (cx, _) = Harness.Open((w, ctx) =>
        {
            if (input is null)
            {
                input = TextInput.New(ctx, "", "");
                input.Read(ctx).MultiLine = true;
                input.Read(ctx).Model.SetText(text);
            }
            return Div().W(200).H(120).Child(input);
        });
        cx.Update(app => input.Read(app).FocusHandle.Focus(cx.Window!));
        cx.RunUntilParked();
        return (cx, input);
    }

    public static void Register(TestRegistry t) => t.Group("cover", t =>
    {
        // Every plain and shift navigation key of both default binding sets reaches the grid move it names: the cursor, anchor,
        // selected rows and columns after each key equal GridSelection.Move on a second selection (shift = extend).
        t.Test("grid: plain and shift navigation keys move and extend the selection like GridSelection.Move", () =>
            Prop.ForAll(g => (Mac: g.Bool(), Row: g.Int(0, 39), Col: g.Int(0, 2),
                Keys: g.List(1, 10, g => (g.Bool() ? "shift-" : "") + g.Pick("up", "down", "left", "right", "pageup", "pagedown", "home", "end"))), c =>
            {
                var rows = GridRows.From(Enumerable.Range(0, 40).ToList());
                var sel = new GridSelection<int>();
                var model = new GridSelection<int>();
                FocusHandle? focus = null;
                TextInput.DefaultBlinkInterval = null;
                using var cx = TestAppContext.New(new Size(400, 300));
                cx.Update(app => GridActions.UseBindings(app, c.Mac ? GridActions.MacBindings : GridActions.WindowsLinuxBindings));
                cx.OpenWindow(() => new TestView((w, ctx) =>
                {
                    focus ??= ctx.FocusHandle().TabStop(true);
                    return GridActions.Wire(Div().Id("grid").KeyContext(GridActions.KeyContext).Size(Length.Full).TrackFocus(focus), sel, () => rows,
                        columnCount: 3, pageRows: () => 10, cell: (r, col) => $"{r}:{col}");
                }));
                cx.SimulateWindowActivation(true);
                cx.Update(app => focus!.Focus(cx.Window!));
                cx.RunUntilParked();
                sel.Click(rows, new GridCell<int>(c.Row, c.Col));
                model.Click(rows, new GridCell<int>(c.Row, c.Col));
                foreach (var key in c.Keys)
                {
                    bool extend = key.StartsWith("shift-");
                    model.Move(rows, GridKeys[extend ? key[6..] : key], extend, columnCount: 3, pageRows: 10);
                    cx.SimulateKeystrokes(key);
                    string at = $"{key} ({(c.Mac ? "mac" : "win/linux")}) from {c.Row},{c.Col}, keys {string.Join(" ", c.Keys)}";
                    Assert.Equal(model.Cursor, sel.Cursor, at + ": cursor");
                    Assert.Equal(model.Anchor, sel.Anchor, at + ": anchor");
                    Assert.SequenceEqual(model.SelectedRows(rows), sel.SelectedRows(rows), at + ": rows");
                    Assert.Equal(model.Columns, sel.Columns, at + ": columns");
                }
            }, cases: 60));

        // In a multi-line field, a run of shift moves (up, down, home, end, left, right) ends at the caret the same run of plain
        // moves reaches, and selects from the caret it started at to there. DeleteToLineStart (bound on macOS only) then deletes
        // from the line start to the caret, or the line break before it when the caret is at a line start.
        t.Test("text-input: in a multi-line field shift moves select exactly the span the plain moves travel", () =>
            Prop.ForAll(g => (Lines: g.List(1, 4, g => g.Int(0, 12)), Back: g.Int(0, 60),
                Keys: g.List(1, 8, g => g.Pick("up", "down", "home", "end", "left", "right"))), c =>
            {
                string text = string.Join("\n", c.Lines.Select((n, i) => new string((char)('a' + i), n)));
                int back = Math.Min(c.Back, text.Length);
                var (plain, a) = OpenField(text);
                var (shifted, b) = OpenField(text);
                using var _p = plain; using var _s = shifted;
                string prefix = string.Join(" ", Enumerable.Repeat("left", back));
                if (back > 0) { plain.SimulateKeystrokes(prefix); shifted.SimulateKeystrokes(prefix); }
                int start = plain.Read(a).Model.Caret;
                Assert.Equal(start, shifted.Read(b).Model.Caret, "same start");
                foreach (var key in c.Keys)
                {
                    plain.SimulateKeystrokes(key);
                    shifted.SimulateKeystrokes("shift-" + key);
                    int caret = plain.Read(a).Model.Caret;
                    var m = shifted.Read(b).Model;
                    string at = $"{key} in [{text.Replace("\n", "|")}] from {start}, keys {string.Join(" ", c.Keys)}";
                    Assert.Equal(caret, m.Caret, at + ": caret");
                    Assert.Equal(new Utf16Range(Math.Min(start, caret), Math.Max(start, caret)), m.Selection, at + ": selection");
                }
                int head = plain.Read(a).Model.Caret;
                int lineStart = head == 0 ? 0 : text.LastIndexOf('\n', head - 1) + 1;
                int from = head == 0 ? 0 : lineStart == head ? head - 1 : lineStart;
                plain.DispatchAction(new TextInputActions.DeleteToLineStart(), plain.Window);
                plain.RunUntilParked();
                Assert.Equal(text[..from] + text[head..], plain.Read(a).Model.Text, $"DeleteToLineStart at {head} in [{text.Replace("\n", "|")}]");
                Assert.Equal(from, plain.Read(a).Model.Caret, "caret at the deletion start");
            }, cases: 60));
    });
}
