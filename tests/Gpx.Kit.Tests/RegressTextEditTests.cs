using Gpx;
using Gpx.Components;
using Gpx.Testing;

namespace Gpx.ComponentKit.Tests;

// Property tests for bugs fixed in TextEditModel (the model behind TextInput and Kit's TextField).
static class RegressTextEditTests
{
    // Short strings over letters, a space, a line break and a surrogate-pair emoji (pairs are never split).
    static string Str(Gen g, int max) => string.Concat(g.List(0, max, g => g.Pick("a", "b", " ", "😀", "é", "\n")));

    static void AssertValid(TextEditModel m, string what)
    {
        string t = m.Text;
        for (int i = 0; i < t.Length; i++)
        {
            bool hi = char.IsHighSurrogate(t[i]), lo = char.IsLowSurrogate(t[i]);
            if (hi) Assert.True(i + 1 < t.Length && char.IsLowSurrogate(t[i + 1]), $"{what}: lone high surrogate at {i}");
            if (lo) Assert.True(i > 0 && char.IsHighSurrogate(t[i - 1]), $"{what}: lone low surrogate at {i}");
        }
        foreach (int o in new[] { m.Caret, m.Anchor })
        {
            Assert.True(o >= 0 && o <= t.Length, $"{what}: offset {o} outside 0..{t.Length}");
            Assert.False(o > 0 && o < t.Length && char.IsSurrogatePair(t[o - 1], t[o]), $"{what}: offset {o} splits a surrogate pair");
        }
        if (m.MarkedRange is { } mr) Assert.True(mr.Start >= 0 && mr.End <= t.Length && mr.Start <= mr.End, $"{what}: marked range {mr.Start}..{mr.End} outside the text");
    }

    public static void Register(TestRegistry t)
    {
        t.Group("regress/text-edit", t =>
        {
            // 1bc494e
            t.Test("arbitrary IME ranges never split a surrogate pair or leave offsets outside the text", () =>
                Prop.ForAll(g => (Text: Str(g, 8), Start: g.Int(-3, 16), End: g.Int(-3, 16), Insert: Str(g, 3),
                    Mark: g.Bool(), SelStart: g.Int(-2, 6), SelEnd: g.Int(-2, 6)), c =>
                {
                    var m = new TextEditModel { SingleLine = false };
                    m.SetText(c.Text);
                    var range = new Utf16Range(c.Start, c.End);
                    if (c.Mark)
                    {
                        m.ReplaceAndMarkTextInRange(range, c.Insert, new Utf16Range(c.SelStart, c.SelEnd));
                        AssertValid(m, "after ReplaceAndMarkTextInRange");
                        m.ReplaceTextInRange(null, c.Insert);
                        AssertValid(m, "after committing the marked text");
                    }
                    else
                    {
                        m.ReplaceTextInRange(range, c.Insert);
                        AssertValid(m, "after ReplaceTextInRange");
                    }
                }));

            // 46898c2
            t.Test("typing mixed with preedit-free IME commits is one undo step", () =>
                Prop.ForAll(g => g.List(1, 12, g => (Ch: g.Pick("a", "b", "é", "z"), Commit: g.Bool())), steps =>
                {
                    var m = new TextEditModel();
                    foreach (var s in steps)
                        Assert.True(s.Commit ? m.CommitComposition(null, s.Ch) : m.Insert(s.Ch), "each keystroke changes the text");
                    Assert.Equal(string.Concat(steps.Select(s => s.Ch)), m.Text);
                    Assert.True(m.Undo(), "one undo step exists");
                    Assert.Equal("", m.Text, "a single undo removes the whole typed run");
                    Assert.False(m.CanUndo, "no second undo step");
                }));

            // c54fe55
            t.Test("removing preedit then committing the key's text is one undo step back to the state before composing", () =>
                Prop.ForAll(g => (Text: Str(g, 6), Anchor: g.Int(0, 12), Head: g.Int(0, 12), Marks: g.List(1, 3, g => "x" + Str(g, 2)), Key: g.Pick("a", "é", "😀")), c =>
                {
                    var m = new TextEditModel();
                    m.SetText(c.Text);
                    m.SetSelection(c.Anchor, c.Head);
                    var before = (m.Text, m.Anchor, m.Caret);
                    foreach (var mark in c.Marks) m.ReplaceAndMarkTextInRange(null, mark, null);
                    m.CommitComposition(null, "");
                    Assert.True(m.CommitComposition(null, c.Key, followsPreeditRemoval: true), "the key's text is inserted");
                    Assert.True(m.Undo(), "one undo step exists");
                    Assert.Equal(before, (m.Text, m.Anchor, m.Caret), "undo restores the text and selection from before the composition");
                    Assert.False(m.CanUndo, "the composition and the key's text were one step");
                }));
        });
    }
}
