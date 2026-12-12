// Lane C2: secure (password) text. Core: .AriaSecure() keeps the value out of the exported accessibility node (IsSecure, ValueLength
// only). Components: TextInput.Secure masks the display (one bullet per grapheme), disables copy/cut, hides word boundaries, keeps IME.

namespace Gpx.Input.Tests;

static class SecureTextTests
{
    const string Secret = "ab\u0301c d\U0001F44D\U0001F3FD";   // 6 graphemes: a, b+combining acute, c, space, d, thumbs-up+skin tone (10 UTF-16 units)

    static TestAppContext OpenSecure(out Entity<TextInput> fieldEntity, string text = "", string placeholder = "Password") =>
        Harness.OpenInput(out fieldEntity, text, placeholder, () => Div().Id("form").W(300).H(30), field => field.Secure = true, accessibility: true);

    static AccessibilityNode InputNode(TestAppContext cx) => cx.Window!.AccessibilityTree.Nodes.Single(n => n.Role == AccessibilityRole.TextInput);

    static void NoSecretInTree(TestAppContext cx, string secret)
    {
        foreach (var n in cx.Window!.AccessibilityTree.Nodes)
            foreach (var s in new[] { n.Label, n.Description, n.Value, n.Placeholder, n.KeyShortcuts, n.AuthorId, n.Id })
                Assert.False(s is not null && secret.Length > 0 && s.Contains(secret, StringComparison.Ordinal), $"secret leaked into node {n.Id}: {s}");
    }

    public static void Register(TestRegistry t) => t.Group("secure-text", t =>
    {
        t.Test("core/AriaSecure exports IsSecure and the grapheme length, never the value; AriaSecure(false) exports the value; an empty secure value has length 0", () =>
        {
            using var cx = Harness.Open((w, c) => Div().Id("form")
                .Child(Div().Id("pw").Role(AccessibilityRole.TextInput).AriaLabel("Unlock").AriaValue(Secret).AriaSecure())
                .Child(Div().Id("plain").Role(AccessibilityRole.TextInput).AriaLabel("Name").AriaValue("Ada"))
                .Child(Div().Id("a").Role(AccessibilityRole.TextInput).AriaLabel("A").AriaValue("x").AriaSecure(false))
                .Child(Div().Id("b").Role(AccessibilityRole.TextInput).AriaLabel("B").AriaSecure()));
            var tree = cx.CollectTree();
            var pw = tree.Nodes.Single(n => n.Label == "Unlock");
            Assert.True(pw.IsSecure);
            Assert.Null(pw.Value, "secure value never exported");
            Assert.Equal(6, pw.ValueLength, "length in graphemes");
            var plain = tree.Nodes.Single(n => n.Label == "Name");
            Assert.False(plain.IsSecure);
            Assert.Equal("Ada", plain.Value);
            Assert.Null(plain.ValueLength);
            NoSecretInTree(cx, Secret);
            var a = tree.Nodes.Single(n => n.Label == "A");
            Assert.False(a.IsSecure); Assert.Equal("x", a.Value);
            var b = tree.Nodes.Single(n => n.Label == "B");
            Assert.True(b.IsSecure); Assert.Null(b.Value); Assert.Equal(0, b.ValueLength);
        });

        t.Test("textinput/typed text reaches the app but the node shows only length and placeholder", () =>
        {
            using var cx = OpenSecure(out var input);
            var node = InputNode(cx);
            Assert.True(node.IsSecure); Assert.Equal(0, node.ValueLength); Assert.Equal("Password", node.Placeholder);
            cx.SimulateKeystrokes("h u n t e r");
            cx.SimulateInput("2!");
            Assert.Equal("hunter2!", cx.Read(input).Text, "the app reads the real text");
            node = InputNode(cx);
            Assert.Null(node.Value);
            Assert.Equal(8, node.ValueLength);
            NoSecretInTree(cx, "hunter");
        });

        t.Test("textinput/display is one mask per grapheme: IME geometry follows the bullets and clicks map back to grapheme offsets", () =>
        {
            using var cx = OpenSecure(out var input, Secret);
            var h = cx.PlatformWindow().InputHandler!;
            int len = Secret.Length;
            // Headless glyph advance is 0.5em = 8 px at 16 px: six bullets are 48 px wide, whatever the UTF-16 length (10).
            var all = h.BoundsForRange(new Utf16Range(0, len))!.Value;
            Assert.Equal(48f, all.Width, "6 graphemes -> 6 bullets");
            var b = h.BoundsForRange(new Utf16Range(1, 3))!.Value;   // "b" + combining acute: one bullet
            Assert.Equal(8f, b.Width);
            var thumb = h.BoundsForRange(new Utf16Range(6, 10))!.Value;   // emoji + modifier: one bullet
            Assert.Equal(8f, thumb.Width);

            var origin = cx.Read(input).LastBounds!.Value.Origin;
            cx.SimulateClick(new Point(origin.X + 8 * 2 + 1, origin.Y + 5));   // just after the 2nd bullet ("b" + acute ends at UTF-16 3)
            Assert.Equal(3, cx.Read(input).Model.Caret);
            cx.SimulateClick(new Point(origin.X + 8 * 6 - 1, origin.Y + 5));   // at the end of the last bullet
            Assert.Equal(Secret.Length, cx.Read(input).Model.Caret);
        });

        t.Test("textinput/the painted line is one bullet per grapheme; turning Secure off paints the real letters and exports the value again", () =>
        {
            using var cx = OpenSecure(out var input, "abcdef");
            Assert.Equal(6, cx.Scene()!.MonochromeSprites.Count, "one glyph per grapheme");
            Assert.Equal("\u2022\u2022\u2022\u2022\u2022\u2022", cx.Read(input).DisplayText, "the painted line is six bullets");
            cx.Update(app => input.Read(app).Secure = false);
            cx.Update(app => cx.Window!.Refresh());
            cx.RunUntilParked();
            Assert.Equal(6, cx.Scene()!.MonochromeSprites.Count);
            Assert.Equal("abcdef", cx.Read(input).DisplayText);
            var node = InputNode(cx);
            Assert.False(node.IsSecure);
            Assert.Equal("abcdef", node.Value);
            Assert.Equal("abcdef", cx.PlatformWindow().InputHandler!.TextForRange(new Utf16Range(0, 6), out _));
            using var cx2 = OpenSecure(out var input2, Secret);
            Assert.Equal(new string(TextInput.MaskChar, 6), cx2.Read(input2).DisplayText, "graphemes, not UTF-16 units");
        });

        t.Test("textinput/copy and cut never reach the clipboard; paste still works", () =>
        {
            using var cx = OpenSecure(out var input, "s3cret");
            cx.ClipboardText = "clip";
            cx.SimulateKeystrokes("secondary-a secondary-c");
            Assert.Equal("clip", cx.ClipboardText, "copy is a no-op");
            cx.SimulateKeystrokes("secondary-x");
            Assert.Equal("clip", cx.ClipboardText, "cut is a no-op");
            Assert.Equal("s3cret", cx.Read(input).Text, "cut did not delete");
            cx.ExpectTextAfterKeys(input, "secondary-v", "clip", "paste over the selection works");
        });

        t.Test("textinput/word movement and word deletion jump to the ends; double click selects everything", () =>
        {
            using var cx = OpenSecure(out var input, "correct horse battery");
            cx.SimulateKeystrokes(Harness.Word + "-left");
            Assert.Equal(0, cx.Read(input).Model.Caret, Harness.Word + "-left goes to the start, not the previous word");
            cx.SimulateKeystrokes(Harness.Word + "-right");
            Assert.Equal(21, cx.Read(input).Model.Caret);
            cx.ExpectTextAfterKeys(input, Harness.Word + "-backspace", "", Harness.Word + "-backspace deletes to the start");
            cx.SimulateInput("one two");
            cx.ExpectTextAfterKeys(input, Harness.LineStart + " " + Harness.Word + "-delete", "", Harness.Word + "-delete deletes to the end");
            cx.SimulateInput("one two");
            var origin = cx.Read(input).LastBounds!.Value.Origin;
            cx.SimulateClick(new Point(origin.X + 8 + 1, origin.Y + 5));
            cx.SimulateClick(new Point(origin.X + 8 + 1, origin.Y + 5));
            Assert.Equal(new Utf16Range(0, 7), cx.Read(input).Model.Selection, "double click selects all");
        });

        t.Test("textinput/IME composition still works; the input method reads back only its own marked text", () =>
        {
            using var cx = OpenSecure(out var input, "pw");
            cx.SimulateImeCompose("に");
            cx.SimulateImeCompose("にほ");
            var m = cx.Read(input).Model;
            Assert.Equal("pwにほ", m.Text);
            Assert.Equal(new Utf16Range(2, 4), m.MarkedRange);
            Assert.True(cx.Scene()!.Underlines.Count > 0, "marked bullets underlined");
            var h = cx.PlatformWindow().InputHandler!;
            Assert.Equal("\u2022\u2022にほ", h.TextForRange(new Utf16Range(0, 4), out var adj), "committed text masked, marked text readable");
            Assert.Equal(new Utf16Range(0, 4), adj);
            Assert.True(h.BoundsForRange(new Utf16Range(2, 4)) is { Width: 16f }, "candidate anchor = two bullets");
            cx.SimulateImeCommit("日本");
            Assert.Equal("pw日本", cx.Read(input).Text);
            Assert.Equal("\u2022\u2022\u2022\u2022", h.TextForRange(new Utf16Range(0, 4), out _), "after commit everything reads masked");
            Assert.Equal(4, InputNode(cx).ValueLength);
            NoSecretInTree(cx, "pw");
        });
    });
}
