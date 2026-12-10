using Gpx;
using Gpx.Components;
using Gpx.Testing;

namespace Gpx.Input.Tests;

// Seeded property tests that pin input bugs fixed in the past. Each names the fixing commit; it fails with that fix reverted.
static class RegressionProperties
{
    static bool WellFormed(string s)
    {
        for (int i = 0; i < s.Length; i++)
        {
            if (char.IsHighSurrogate(s[i]) && i + 1 < s.Length && char.IsLowSurrogate(s[i + 1])) i++;
            else if (char.IsSurrogate(s[i])) return false;
        }
        return true;
    }

    static bool SplitsPair(string s, int offset) => offset > 0 && offset < s.Length && char.IsSurrogatePair(s[offset - 1], s[offset]);

    static void InScalarBounds(string text, int offset, string what)
    {
        Assert.True(offset >= 0 && offset <= text.Length, $"{what} {offset} outside [0, {text.Length}]");
        Assert.False(SplitsPair(text, offset), $"{what} {offset} splits a surrogate pair");
    }

    sealed record EditStep(int Op, int Start, int End, string Text, Utf16Range? Sel, bool Range);
    sealed record EditCase(string Text, List<EditStep> Steps)
    {
        public override string ToString() => $"\"{Text}\" then {string.Join("; ", Steps)}";
    }

    public static void Register(TestRegistry tests) => tests.Group("regress", tests =>
    {
        // 1bc494e
        tests.Test("text edit ranges: any IME or replace range keeps text, caret and marked range on scalar boundaries in bounds", () =>
            Prop.ForAll(g =>
            {
                var steps = g.List(1, 6, g => new EditStep(g.Int(0, 2), g.Int(-3, 12), g.Int(-3, 12), g.String(0, 4),
                    g.Bool() ? new Utf16Range(g.Int(-2, 6), g.Int(-2, 6)) : null, g.Chance(0.8)));
                return new EditCase(g.String(0, 8), steps);
            }, input =>
            {
                var editor = new TextEditModel();
                editor.SetText(input.Text);
                foreach (var (op, start, end, raw, sel, useRange) in input.Steps)
                {
                    // The spec: clamp the range, widen it to whole scalars (an empty one moves back to the scalar start), splice.
                    string before = editor.Text, text = raw.Replace('\n', ' ');
                    var asked = useRange ? new Utf16Range(start, end) : editor.MarkedRange ?? editor.Selection;
                    int s = Math.Clamp(asked.Start, 0, before.Length), e = Math.Clamp(asked.End, s, before.Length);
                    int rs = SplitsPair(before, s) ? s - 1 : s, re = s == e ? rs : SplitsPair(before, e) ? e + 1 : e;
                    bool noop = op != 1 && rs == re && text.Length == 0 && editor.MarkedRange is null;
                    var (wantAnchor, wantCaret, wantMarked) = (editor.Anchor, editor.Caret, editor.MarkedRange);
                    if (!noop)
                    {
                        wantAnchor = wantCaret = rs + text.Length;
                        wantMarked = op == 1 && text.Length > 0 ? new Utf16Range(rs, rs + text.Length) : null;
                        if (op == 1 && sel is { } r)
                        {
                            int a = Math.Clamp(r.Start, 0, text.Length), h = Math.Clamp(r.End, 0, text.Length);
                            wantAnchor = rs + (SplitsPair(text, a) ? a - 1 : a);
                            wantCaret = rs + (SplitsPair(text, h) ? h - 1 : h);
                        }
                    }
                    Utf16Range? range = useRange ? asked : null;
                    if (op == 0) editor.ReplaceTextInRange(range, raw);
                    else if (op == 1) editor.ReplaceAndMarkTextInRange(range, raw, sel);
                    else editor.CommitComposition(range, raw);
                    var now = editor.Text;
                    Assert.Equal(noop ? before : string.Concat(before.AsSpan(0, rs), text, before.AsSpan(re)), now, "text");
                    Assert.True(WellFormed(now), $"text {now} has a lone surrogate");
                    InScalarBounds(now, editor.Anchor, "anchor");
                    InScalarBounds(now, editor.Caret, "caret");
                    Assert.Equal(wantAnchor, editor.Anchor, "anchor");
                    Assert.Equal(wantCaret, editor.Caret, "caret");
                    Assert.Equal(wantMarked, editor.MarkedRange, "marked range");
                    if (editor.MarkedRange is { } marked)
                    {
                        InScalarBounds(now, marked.Start, "marked start");
                        InScalarBounds(now, marked.End, "marked end");
                    }
                }
            }));
    });
}
