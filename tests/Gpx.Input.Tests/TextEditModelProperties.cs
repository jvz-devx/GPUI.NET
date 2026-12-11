using System.Globalization;
using System.Text;
using Gpx;
using Gpx.Components;
using Gpx.Testing;

namespace Gpx.Input.Tests;

// Mutation testing (R11) found TextEditModel's grapheme walks, word and line movement and undo history reached by a few
// examples only. These properties compare them with references built on a grapheme walk from offset 0 and with a model of the
// undo and redo stacks.
static class TextEditModelProperties
{
    // Pieces that hit the grapheme rules: ASCII words, spaces and punctuation, '_' (a word character), a combining mark, a
    // spacing mark, a lone ZWJ, a ZWJ emoji, a flag and a lone regional indicator, a surrogate-pair emoji, a prepend mark (joins
    // the next character), a Hangul syllable in jamo, CJK, tabs and line breaks.
    static readonly string[] Pieces = ["a", "b", "Z", "7", "_", " ", " ", ",", ".", "-", "́", "ः", "‍",
        "\U0001F468‍\U0001F469", "\U0001F1F3\U0001F1F1", "\U0001F1F3", "\U0001F600", "؀", "각", "漢", "\t",
        "\n", "\r\n"];
    // Long runs without two adjacent printable ASCII characters, so the walks start further back than SafeStartReach.
    static readonly string[] Wide = ["漢", "\U0001F600", "́", "á", " ́", "\U0001F1F3\U0001F1F1", "\n"];

    static string Text(Gen g) => g.Chance(0.1)
        ? string.Concat(g.List(150, 400, r => r.Chance(0.9) ? r.Pick(Wide) : r.Pick(Pieces)))
        : string.Concat(g.List(0, 14, r => r.Pick(Pieces)));

    static TextEditModel Multi(string s) { var m = new TextEditModel { SingleLine = false }; m.SetText(s); return m; }
    static TextEditModel M(string s) { var m = new TextEditModel(); m.SetText(s); return m; }

    // Cluster starts of a walk from 0, ending with the length.
    static List<int> Boundaries(string s)
    {
        var b = new List<int> { 0 };
        for (int i = 0; i < s.Length;) b.Add(i += StringInfo.GetNextTextElementLength(s, i));
        return b;
    }

    const int Space = 0, Punct = 1, Word = 2;
    static int Class(string s, int i)
    {
        Rune.DecodeFromUtf16(s.AsSpan(i), out var r, out _);
        if (Rune.IsWhiteSpace(r)) return Space;
        return Rune.IsLetterOrDigit(r) || r.Value == '_' || Rune.GetUnicodeCategory(r) is UnicodeCategory.NonSpacingMark or UnicodeCategory.SpacingCombiningMark
            ? Word : Punct;
    }

    static string Escape(string s) => string.Concat(s.Select(c => c is >= ' ' and <= '~' ? c.ToString() : $"\\u{(int)c:X4}"));

    public static void Register(TestRegistry t)
    {
        t.Test("regress/text boundaries: PrevBoundary, NextBoundary and SnapToBoundary match a grapheme walk from 0 at every offset", () =>
            Prop.ForAll(g => Text(g), s =>
            {
                var m = Multi(s);
                string text = m.Text;
                var b = Boundaries(text);
                int n = text.Length;
                for (int o = -2; o <= n + 2; o++)
                {
                    int c = Math.Clamp(o, 0, n);
                    string at = $"\"{Escape(text)}\" at {o}";
                    Assert.Equal(b.Last(x => x <= c), m.SnapToBoundary(o), $"snap {at}");
                    if (o <= n) Assert.Equal(b.LastOrDefault(x => x < o), m.PrevBoundary(o), $"prev {at}");
                    if (o >= 0) Assert.Equal(o >= n ? n : b.First(x => x > o), m.NextBoundary(o), $"next {at}");
                }
            }, cases: 300));

        t.Test("regress/text words: word moves and double-click ranges stop where the character class changes", () =>
            Prop.ForAll(g => Text(g), s =>
            {
                var m = Multi(s);
                string text = m.Text;
                var b = Boundaries(text);
                int k = b.Count - 1, n = text.Length;
                int Index(int o) => b.FindLastIndex(x => x <= Math.Clamp(o, 0, n));
                bool IsWord(int i) => Class(text, b[i]) == Word;
                for (int o = -1; o <= n + 1; o++)
                {
                    string at = $"\"{Escape(text)}\" at {o}";
                    // Previous: skip spaces and punctuation, then the word before them.
                    int i = Index(o);
                    while (i > 0 && !IsWord(i - 1)) i--;
                    while (i > 0 && IsWord(i - 1)) i--;
                    Assert.Equal(b[i], m.PrevWordBoundary(o), $"prev word {at}");
                    // Next: skip spaces and punctuation, then the word after them.
                    i = Index(o);
                    while (i < k && !IsWord(i)) i++;
                    while (i < k && IsWord(i)) i++;
                    Assert.Equal(b[i], m.NextWordBoundary(o), $"next word {at}");
                    // Double click: the run of clusters of one class around the cluster at the offset (the last one past the end).
                    var range = new Utf16Range(0, 0);
                    if (n > 0)
                    {
                        int at0 = Index(Math.Min(o, n - 1)), s0 = at0, e0 = at0 + 1, cls = Class(text, b[at0]);
                        while (s0 > 0 && Class(text, b[s0 - 1]) == cls) s0--;
                        while (e0 < k && Class(text, b[e0]) == cls) e0++;
                        range = new Utf16Range(b[s0], b[e0]);
                    }
                    Assert.Equal(range, m.WordRangeAt(o), $"word range {at}");
                }
            }, cases: 300));

        t.Test("regress/text lines: LineStart and LineEnd find the line around any offset, clamped to the text", () =>
            Prop.ForAll(g => Text(g), s =>
            {
                var m = Multi(s);
                string text = m.Text;
                int n = text.Length;
                for (int o = -2; o <= n + 2; o++)
                {
                    int start = Math.Clamp(o, 0, n), end = start;
                    while (start > 0 && text[start - 1] != '\n') start--;
                    while (end < n && text[end] != '\n') end++;
                    Assert.Equal((start, end), (m.LineStart(o), m.LineEnd(o)), $"\"{Escape(text)}\" at {o}");
                }
            }, cases: 300));

        t.Test("regress/text history: undo and redo walk a model of the snapshot stacks, and typing or deleting runs coalesce until anything else happens", () =>
            Prop.ForAll(History, CheckHistory, cases: 400));

        t.Test("regress/text history: the default undo limit keeps the last 200 steps", () =>
        {
            var m = M("");
            for (int i = 0; i < 201; i++) { m.Insert("a"); m.MoveEnd(false); }
            int undone = 0;
            while (m.Undo()) undone++;
            Assert.Equal((200, "a"), (undone, m.Text));
        });

        t.Test("regress/text history: a caret move or select-all between two typing or deleting runs starts a new undo step", () =>
        {
            foreach (var (name, between) in new (string, Action<TextEditModel>)[]
            {
                ("select all", m => m.SelectAll()), ("move in place", m => m.MoveTo(m.Caret, false)), ("select in place", m => m.SetSelection(m.Anchor, m.Caret)),
            })
            {
                var m = M("abc");
                m.Backspace();
                between(m);
                m.Backspace();
                Assert.True(m.Undo()); Assert.Equal("ab", m.Text, $"deleting, {name}");
                m = M("");
                m.Insert("a");
                between(m);
                if (!m.Selection.IsEmpty) m.MoveEnd(false);
                m.Insert("b");
                Assert.True(m.Undo()); Assert.Equal("a", m.Text, $"typing, {name}");
            }
        });

        // MaxLength: "deletion always works", also with empty text over a selection after the limit was lowered below the length.
        t.Test("regress/text max length: replacing a selection with nothing deletes it even above a lowered limit", () =>
        {
            foreach (var (name, edit) in new (string, Func<TextEditModel, bool>)[]
            {
                ("insert", m => m.Insert("")), ("paste", m => m.Paste("")), ("commit", m => m.CommitComposition(null, "")),
                ("replace", m => m.ReplaceTextInRange(new Utf16Range(1, 3), "")),
            })
            {
                var m = M("abcdef");
                m.MaxLength = 2;
                m.SetSelection(1, 3);
                Assert.True(edit(m), name);
                Assert.Equal(("adef", 1), (m.Text, m.Caret), name);
            }
        });

        RegisterComposition(t);
    }

    // ---- Undo history against a model ----

    const int Typing = 1, Deleting = 2, Other = 3;
    static readonly string[] OpNames = ["Insert", "Paste", "Backspace", "DeleteForward", "BackspaceWord", "DeleteWordForward",
        "BackspaceToStart", "Cut", "MoveLeft", "MoveRight", "MoveWordLeft", "MoveWordRight", "MoveHome", "MoveEnd", "MoveLineStart",
        "MoveLineEnd", "MoveTo", "SetSelection", "SelectAll", "Undo", "Redo", "SetText", "ReadOnly"];

    sealed record Op(int Kind, string Text, int A, int B, bool Flag)
    {
        public override string ToString() => $"{OpNames[Kind]}(\"{Escape(Text)}\", {A}, {B}, {Flag})";
    }

    sealed record HistoryCase(string Start, bool SingleLine, int? MaxLength, int UndoLimit, List<Op> Ops)
    {
        public override string ToString() =>
            $"start \"{Escape(Start)}\" single {SingleLine} max {MaxLength} limit {UndoLimit}: {string.Join("; ", Ops)}";
    }

    static HistoryCase History(Gen g)
    {
        string start = string.Concat(g.List(0, 6, r => r.Pick(Pieces)));
        // Some limits sit below the start text: lowering the limit never shortens it, and deleting still works.
        int? max = g.Chance(0.3) ? g.Int(0, 12) : null;
        var ops = g.List(1, 40, r =>
        {
            int kind = r.Chance(0.3) ? 0 : r.Int(0, OpNames.Length - 1);
            // Mostly one ASCII letter (typing runs), sometimes clusters, line breaks or nothing.
            string text = kind is 0 && r.Chance(0.6) ? r.Pick("a", "b", " ") : string.Concat(r.List(0, 3, q => q.Pick(Pieces)));
            return new Op(kind, text, r.Int(-2, 20), r.Int(-2, 20), r.Bool());
        });
        return new HistoryCase(start, g.Bool(), max, g.Chance(0.8) ? g.Int(1, 6) : 200, ops);
    }

    static string Sanitize(string s, bool singleLine) => singleLine
        ? s.Replace("\r\n", " ").Replace('\n', ' ').Replace('\r', ' ')
        : s.Replace("\r\n", "\n").Replace('\r', '\n');

    // The longest run of whole clusters of s that fits in available code units.
    static string Fit(string s, int available)
    {
        int end = 0;
        foreach (int next in Boundaries(s).Skip(1))
        {
            if (next > available) break;
            end = next;
        }
        return s[..end];
    }

    static void CheckHistory(HistoryCase c)
    {
        var m = new TextEditModel { SingleLine = c.SingleLine, UndoLimit = c.UndoLimit };
        m.SetText(c.Start);
        m.MaxLength = c.MaxLength;
        var undo = new List<(string, int, int)>();
        var redo = new List<(string, int, int)>();
        int last = 0;
        for (int step = 0; step < c.Ops.Count; step++)
        {
            var op = c.Ops[step];
            var before = (m.Text, m.Anchor, m.Caret);
            var sel = m.Selection;
            string where = $"step {step} {op}";
            int kind = 0;
            bool ok = true;
            switch (op.Kind)
            {
                case 0 or 1:
                {
                    // Insert and Paste replace the selection with the whole clusters of the sanitized text that fit under MaxLength.
                    string text = Sanitize(op.Text, c.SingleLine);
                    int room = c.MaxLength is { } max ? max - (before.Text.Length - sel.Length) : int.MaxValue;
                    string fitted = text.Length > room ? Fit(text, room) : text;
                    bool expected = !m.ReadOnly && !(text.Length > 0 && fitted.Length == 0) && !(sel.IsEmpty && fitted.Length == 0);
                    ok = op.Kind == 0 ? m.Insert(op.Text) : m.Paste(op.Text);
                    Assert.Equal(expected, ok, $"{where}: result");
                    if (ok)
                    {
                        Assert.Equal((before.Text[..sel.Start] + fitted + before.Text[sel.End..], sel.Start + fitted.Length, sel.Start + fitted.Length),
                            (m.Text, m.Anchor, m.Caret), $"{where}: text");
                        // Typing at a caret coalesces; replacing a selection and pasting never do.
                        kind = op.Kind == 0 && sel.IsEmpty ? Typing : Other;
                    }
                    break;
                }
                case 2: ok = m.Backspace(); kind = Deleting; break;
                case 3: ok = m.DeleteForward(); kind = Deleting; break;
                case 4: ok = m.BackspaceWord(); kind = Other; break;
                case 5: ok = m.DeleteWordForward(); kind = Other; break;
                case 6: ok = m.BackspaceToStart(); kind = Other; break;
                case 7:
                    string? cut = m.Cut();
                    ok = cut is not null;
                    Assert.Equal(sel.IsEmpty || m.ReadOnly ? null : before.Text[sel.Start..sel.End], cut, $"{where}: cut text");
                    kind = Other;
                    break;
                case 8: m.MoveLeft(op.Flag); last = 0; break;
                case 9: m.MoveRight(op.Flag); last = 0; break;
                case 10: m.MoveWordLeft(op.Flag); last = 0; break;
                case 11: m.MoveWordRight(op.Flag); last = 0; break;
                case 12: m.MoveHome(op.Flag); last = 0; break;
                case 13: m.MoveEnd(op.Flag); last = 0; break;
                case 14: m.MoveLineStart(op.Flag); last = 0; break;
                case 15: m.MoveLineEnd(op.Flag); last = 0; break;
                case 16:
                    m.MoveTo(op.A, op.Flag);
                    Assert.Equal((op.Flag ? before.Anchor : m.SnapToBoundary(op.A), m.SnapToBoundary(op.A)), (m.Anchor, m.Caret), $"{where}: move");
                    last = 0;
                    break;
                case 17:
                    m.SetSelection(op.A, op.B);
                    Assert.Equal((m.SnapToBoundary(op.A), m.SnapToBoundary(op.B)), (m.Anchor, m.Caret), $"{where}: select");
                    last = 0;
                    break;
                case 18: m.SelectAll(); Assert.Equal((0, m.Text.Length), (m.Anchor, m.Caret), where); last = 0; break;
                case 19 or 20:
                {
                    var (from, to) = op.Kind == 19 ? (undo, redo) : (redo, undo);
                    ok = op.Kind == 19 ? m.Undo() : m.Redo();
                    Assert.Equal(from.Count > 0 && !m.ReadOnly, ok, $"{where}: result");
                    if (ok)
                    {
                        to.Add(before);
                        Assert.Equal(from[^1], (m.Text, m.Anchor, m.Caret), $"{where}: restored state");
                        from.RemoveAt(from.Count - 1);
                        last = 0;
                    }
                    break;
                }
                case 21:
                    m.SetText(op.Text);
                    string set = Sanitize(op.Text, c.SingleLine);
                    Assert.Equal((set, set.Length, set.Length), (m.Text, m.Anchor, m.Caret), where);
                    undo.Clear(); redo.Clear(); last = 0;
                    break;
                default: m.ReadOnly = !m.ReadOnly; break;
            }
            if (kind != 0)
            {
                // Deletions remove the selection, else the cluster or word before or after the caret (or up to the line start), when
                // there is one.
                if (op.Kind is >= 2 and <= 7)
                {
                    bool backward = op.Kind is 2 or 4 or 6, possible = !sel.IsEmpty || (op.Kind != 7 && (backward ? before.Caret > 0 : before.Caret < before.Text.Length));
                    Assert.Equal(possible && !m.ReadOnly, ok, $"{where}: result");
                }
                if (m.ReadOnly) Assert.False(ok, $"{where}: read-only");
                if (!ok) Assert.Equal(before, (m.Text, m.Anchor, m.Caret), $"{where}: a refused edit changes nothing");
                else if (!(kind is Typing or Deleting && last == kind))
                {
                    undo.Add(before);
                    if (undo.Count > c.UndoLimit) undo.RemoveAt(0);
                    redo.Clear();
                    last = kind;
                }
            }
            // Inserting can join the text after the caret into one cluster with it (a prepend mark, a ZWJ), so the caret stays at
            // the insertion point rather than on a cluster boundary; it never splits a surrogate pair.
            bool Scalar(int i) => i >= 0 && i <= m.Text.Length && !(i > 0 && i < m.Text.Length && char.IsSurrogatePair(m.Text[i - 1], m.Text[i]));
            Assert.True(Scalar(m.Anchor) && Scalar(m.Caret), $"{where}: anchor {m.Anchor} and caret {m.Caret} in \"{Escape(m.Text)}\"");
            Assert.Equal((Math.Min(m.Anchor, m.Caret), Math.Max(m.Anchor, m.Caret), m.Caret < m.Anchor), (m.Selection.Start, m.Selection.End, m.SelectionReversed), where);
            Assert.Equal((undo.Count > 0, redo.Count > 0), (m.CanUndo, m.CanRedo), $"{where}: can undo, can redo");
        }
        // The whole stack, oldest last: undo everything, then redo everything.
        m.ReadOnly = false;
        for (int i = undo.Count - 1; i >= 0; i--)
        {
            Assert.True(m.Undo(), $"undo {i}");
            Assert.Equal(undo[i], (m.Text, m.Anchor, m.Caret), $"undo to {i}");
        }
        Assert.False(m.Undo(), "undo past the model's stack");
        int redos = 0;
        while (m.Redo()) redos++;
        Assert.Equal(undo.Count + redo.Count, redos, "redo steps");
    }

    // ---- IME composition ----

    static void RegisterComposition(TestRegistry t)
    {
        // CommitComposition's remarks: an empty commit removes preedit, and the unhandled key's text committed right after it with
        // followsPreeditRemoval joins its undo step only if the model did not change in between.
        t.Test("regress/text ime: only an empty commit of marked text joins the next following commit; other edits in between start a new step", () =>
        {
            // A non-empty commit is not a preedit removal.
            var m = M("x");
            m.ReplaceAndMarkTextInRange(null, "ni", null);
            m.CommitComposition(null, "日");
            m.CommitComposition(null, "b", followsPreeditRemoval: true);
            Assert.True(m.Undo()); Assert.Equal("x日", m.Text, "after a non-empty commit");
            // Nor is plain insertion over the marked text.
            m = M("x");
            m.ReplaceAndMarkTextInRange(null, "ni", null);
            m.ReplaceTextInRange(null, "日");
            m.CommitComposition(null, "b", followsPreeditRemoval: true);
            Assert.True(m.Undo()); Assert.Equal("x日", m.Text, "after an insert over marked text");
            // An edit between the removal and the commit separates them.
            m = M("ab cd");
            m.ReplaceAndMarkTextInRange(null, "ni", null);
            m.CommitComposition(null, "");
            m.BackspaceWord();
            m.CommitComposition(null, "x", followsPreeditRemoval: true);
            Assert.Equal("ab x", m.Text);
            Assert.True(m.Undo()); Assert.Equal("ab ", m.Text, "after a word deletion");
            // Typing that does not follow the removal is its own step.
            m = M("xyz");
            m.SetSelection(1, 2);
            m.ReplaceAndMarkTextInRange(null, "ni", null);
            m.CommitComposition(null, "");
            m.Insert("a");
            Assert.Equal("xaz", m.Text);
            Assert.True(m.Undo()); Assert.Equal("xz", m.Text, "typing after a removal");
            // A following commit without a removal before it is its own step, never part of a typing run.
            m = M("x");
            m.CommitComposition(null, "a", followsPreeditRemoval: true);
            m.Insert("b");
            Assert.True(m.Undo()); Assert.Equal("xa", m.Text, "typing after a following commit");
        });

        t.Test("regress/text ime: removing preedit then committing joins the composition's step even after a caret move inside it", () =>
        {
            var m = M("xyz");
            m.SetSelection(1, 2);
            m.ReplaceAndMarkTextInRange(null, "ni", null);
            m.MoveTo(0, false);
            m.CommitComposition(null, "");
            m.CommitComposition(null, "a", followsPreeditRemoval: true);
            Assert.Equal("xaz", m.Text);
            Assert.True(m.Undo());
            Assert.Equal(("xyz", 1, 2), (m.Text, m.Anchor, m.Caret), "one step back to before composing");
        });

        t.Test("regress/text ime: deleting, cutting, pasting, undoing or replacing the text ends the composition", () =>
        {
            foreach (var (name, act) in new (string, Action<TextEditModel>)[]
            {
                ("backspace", m => m.Backspace()), ("delete", m => { m.MoveTo(1, false); m.DeleteForward(); }),
                ("cut", m => { m.SelectAll(); m.Cut(); }), ("paste", m => m.Paste("p")), ("undo", m => m.Undo()), ("set text", m => m.SetText("new")),
            })
            {
                var m = M("abc");
                m.ReplaceAndMarkTextInRange(null, "ni", null);
                act(m);
                Assert.Null(m.MarkedRange, name);
            }
        });

        // UnmarkText: with MaxLength, "only the whole graphemes of it that fit"; the selection keeps its place in the text.
        t.Test("regress/text ime: unmarking past MaxLength trims the marked text and moves selection ends after it back", () =>
        {
            var m = M("abcd");
            m.MaxLength = 6;
            m.MoveTo(2, false);
            m.ReplaceAndMarkTextInRange(null, "xyz", null);
            Assert.Equal("abxyzcd", m.Text, "preedit may run past the limit");
            m.SetSelection(1, 7);
            m.UnmarkText();
            Assert.Equal(("abxycd", 1, 6), (m.Text, m.Anchor, m.Caret), "anchor before, caret after the marked text");
            Assert.Null(m.MarkedRange);

            m = M("abcd");
            m.MaxLength = 5;
            m.MoveTo(2, false);
            m.ReplaceAndMarkTextInRange(null, "xyz", null);
            m.SetSelection(7, 4);
            m.UnmarkText();
            Assert.Equal(("abxcd", 5, 3), (m.Text, m.Anchor, m.Caret), "anchor after, caret inside the trimmed part");
        });
    }
}
