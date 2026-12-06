using Gpx;
using Gpx.Components;
using Gpx.Testing;

namespace Gpx.Input.Tests;

static class TextEditModelTests
{
    static TextEditModel M(string s) { var m = new TextEditModel(); m.SetText(s); return m; }

    public static void Register(TestRegistry t) => t.Group("textmodel", t =>
    {
        t.Test("insert/replace selection and undo coalescing", () =>
        {
            var m = M("");
            m.Insert("h"); m.Insert("i");
            Assert.Equal("hi", m.Text); Assert.Equal(2, m.Caret);
            m.SelectAll(); m.Insert("yo");
            Assert.Equal("yo", m.Text);
            Assert.True(m.Undo()); Assert.Equal("hi", m.Text);
            Assert.True(m.Undo()); Assert.Equal("", m.Text, "typing 'h','i' coalesced into one step");
            Assert.True(m.Redo()); Assert.Equal("hi", m.Text);
        });
        t.Test("backspace/combining mark deletes whole cluster", () =>
        {
            var m = M("cafe\u0301!"); // e + combining acute
            m.MoveLeft(false);         // before '!'
            Assert.Equal(5, m.Caret);
            m.Backspace();
            Assert.Equal("caf!", m.Text);
        });
        t.Test("backspace/emoji ZWJ family is one grapheme", () =>
        {
            var fam = "\U0001F468\u200D\U0001F469\u200D\U0001F467";
            var m = M("a" + fam);
            Assert.Equal(1 + fam.Length, m.Caret);
            m.MoveLeft(false);
            Assert.Equal(1, m.Caret, "left arrow skips the whole ZWJ sequence");
            m.MoveRight(false);
            m.Backspace();
            Assert.Equal("a", m.Text);
        });
        t.Test("delete forward/flag and surrogate pairs", () =>
        {
            var m = M("\U0001F1F3\U0001F1F1x"); // NL flag (2 regional indicators = 4 UTF-16 units)
            m.MoveHome(false);
            m.DeleteForward();
            Assert.Equal("x", m.Text);
        });
        t.Test("words/alt movement incl. CJK and punctuation", () =>
        {
            var m = M("hello, world foo");
            m.MoveHome(false);
            m.MoveWordRight(false); Assert.Equal(5, m.Caret);
            m.MoveWordRight(false); Assert.Equal(12, m.Caret);
            m.MoveWordLeft(false); Assert.Equal(7, m.Caret);
            var c = M("漢字 かな");
            c.MoveHome(false); c.MoveWordRight(false);
            Assert.Equal(2, c.Caret);
            Assert.Equal(new Utf16Range(3, 5), c.WordRangeAt(4));
        });
        t.Test("selection/shift extends, plain arrow collapses", () =>
        {
            var m = M("abcdef");
            m.MoveTo(2, false); m.MoveRight(true); m.MoveRight(true);
            Assert.Equal(new Utf16Range(2, 4), m.Selection); Assert.Equal("cd", m.SelectedText);
            m.MoveLeft(true); m.MoveLeft(true); m.MoveLeft(true);
            Assert.Equal(new Utf16Range(1, 2), m.Selection); Assert.True(m.SelectionReversed);
            m.MoveRight(false);
            Assert.Equal(new Utf16Range(2, 2), m.Selection);
        });
        t.Test("ime/marked text replace, update and commit", () =>
        {
            var m = M("x");
            m.ReplaceAndMarkTextInRange(null, "ni", new Utf16Range(2, 2));
            Assert.Equal("xni", m.Text); Assert.Equal(new Utf16Range(1, 3), m.MarkedRange); Assert.Equal(3, m.Caret);
            m.ReplaceAndMarkTextInRange(null, "にh", null);
            Assert.Equal("xにh", m.Text); Assert.Equal(new Utf16Range(1, 3), m.MarkedRange);
            m.ReplaceTextInRange(null, "日本");
            Assert.Equal("x日本", m.Text); Assert.Null(m.MarkedRange); Assert.Equal(3, m.Caret);
            m.Undo();
            Assert.Equal("x", m.Text, "composition is a single undo step");
        });
        t.Test("single line/newlines become spaces", () =>
        {
            var m = M("");
            m.Insert("a\nb\r\nc");
            Assert.Equal("a b c", m.Text);
        });
        t.Test("cut/word delete/delete to start", () =>
        {
            var m = M("one two three");
            m.BackspaceWord(); Assert.Equal("one two ", m.Text);
            m.BackspaceToStart(); Assert.Equal("", m.Text);
            var n = M("abc"); n.SelectAll();
            Assert.Equal("abc", n.Cut()); Assert.Equal("", n.Text);
        });
    });
}
