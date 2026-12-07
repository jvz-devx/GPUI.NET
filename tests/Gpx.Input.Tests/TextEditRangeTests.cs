using Gpx;
using Gpx.Components;
using Gpx.Testing;

namespace Gpx.Input.Tests;

static class TextEditRangeTests
{
    public static void Register(TestRegistry tests) => tests.Group("text-edit-ranges", tests =>
    {
        tests.Test("clamped composition keeps mark and caret in bounds", () =>
        {
            var editor = new TextEditModel();
            editor.SetText("abc");
            editor.ReplaceAndMarkTextInRange(new Utf16Range(20, 20), "x", null);
            Assert.Equal("abcx", editor.Text);
            Assert.Equal("", editor.SelectedText);
            Assert.Equal(new Utf16Range(3, 4), editor.MarkedRange);
            Assert.Equal(new Utf16Range(4, 4), editor.Selection);

            editor.ReplaceTextInRange(null, "y");
            Assert.Equal("abcy", editor.Text);
            Assert.Equal(4, editor.Caret);
        });

        tests.Test("edit ranges do not split surrogate pairs", () =>
        {
            var editor = new TextEditModel();
            editor.SetText("A😀B");
            editor.ReplaceTextInRange(new Utf16Range(1, 2), "");
            Assert.Equal("AB", editor.Text);
            Assert.Equal(1, editor.Caret);

            editor.SetText("A😀B");
            editor.ReplaceAndMarkTextInRange(new Utf16Range(2, 2), "😺", new Utf16Range(1, 1));
            Assert.Equal("A😺😀B", editor.Text);
            Assert.Equal(new Utf16Range(1, 3), editor.MarkedRange);
            Assert.Equal(new Utf16Range(1, 1), editor.Selection);
        });
    });
}
