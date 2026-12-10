using Gpx.Components;
using Gpx.Headless;
using Gpx.Platform.Linux.Wayland.Input;
using Gpx.Testing;

namespace Gpx.Linux.Tests;

static class WaylandTextInputTests
{
    public static void Register(TestRegistry suite)
    {
        // c54fe55
        suite.Test("regress/wayland-ime: any preedit sequence and its commit undo in one step to the text and selection before", OneUndo);
        // c54fe55
        suite.Test("regress/wayland-ime: surrounding text while composing omits the preedit, fits 4000 UTF-8 bytes and splits no scalar",
            SurroundingOmitsPreedit);
        // c54fe55
        suite.Test("regress/wayland-ime: a done older than the current field's enable edits nothing", StaleDone);
        suite.Group("wayland-composition", Cases);
    }

    static string Scalars(Gen g, int max, int min = 0) => string.Concat(g.List(min, max, s => s.Pick("a", "Z", "漢", "é", "😀")));

    static int Boundary(string text, int index) => index > 0 && index < text.Length && char.IsLowSurrogate(text[index]) ? index - 1 : index;

    static void OneUndo() => Prop.ForAll(g => (Text: Scalars(g, 8), A: g.Int(0, 20), C: g.Int(0, 20),
        Preedits: g.List(1, 4, s => Scalars(s, 4, 1)), Commit: g.Pick("a", " ", "日", "日本", Scalars(g, 3, 1))), c =>
    {
        int anchor = Boundary(c.Text, Math.Min(c.A, c.Text.Length)), caret = Boundary(c.Text, Math.Min(c.C, c.Text.Length));
        var editor = new Editor(c.Text, anchor, caret);
        var session = new Session(editor);
        foreach (var preedit in c.Preedits) session.Preedit(preedit);
        session.Ime.CommitString(c.Commit);
        session.Done();
        var (start, end) = (Math.Min(anchor, caret), Math.Max(anchor, caret));
        Assert.Equal(c.Text[..start] + c.Commit + c.Text[end..], editor.Model.Text);
        Assert.Null(editor.Model.MarkedRange);
        AssertUndo(editor.Model, c.Text, anchor, caret);
    });

    static void SurroundingOmitsPreedit() => Prop.ForAll(g => (Left: Scalars(g, 1500), Right: Scalars(g, 1500),
        Selected: Scalars(g, 3), Preedit: new string('ぷ', g.Int(1, 4100)), Before: (uint)g.Int(0, 3), After: (uint)g.Int(0, 3)), c =>
    {
        var editor = new Editor(c.Left + c.Selected + c.Right, c.Left.Length, c.Left.Length + c.Selected.Length);
        var session = new Session(editor);
        session.Preedit(c.Preedit);
        session.Ime.DeleteSurrounding(c.Before, c.After);
        session.Ime.Preedit("次", 3, 3);
        session.Done();
        var mark = editor.Model.MarkedRange ?? throw new AssertionException("the new preedit is not marked");
        string text = editor.Model.Text, before = text[..mark.Start], after = text[mark.End..];
        var (sent, cursor, anchor) = session.Surrounding;
        var utf8 = System.Text.Encoding.UTF8;
        Assert.True(utf8.GetByteCount(sent) <= 4000, "surrounding text is over the 4000-byte limit");
        Assert.Equal(cursor, anchor);
        Assert.False(sent.Contains('ぷ') || sent.Contains('次'), "surrounding text includes the preedit");
        for (int i = 0; i < sent.Length; i++)
            Assert.True(char.IsHighSurrogate(sent[i]) ? i + 1 < sent.Length && char.IsLowSurrogate(sent[i + 1])
                : !char.IsLowSurrogate(sent[i]) || i > 0 && char.IsHighSurrogate(sent[i - 1]), $"lone surrogate at {i} of {sent.Length}");
        // Each side gets half the budget: the longest whole-scalar suffix of the text before the preedit and prefix of the text after.
        string left = Fit(before, 2000, fromEnd: true), right = Fit(after, 2000, fromEnd: false);
        Assert.Equal(left + right, sent, "surrounding text is the longest context around the preedit");
        Assert.Equal(utf8.GetByteCount(left), cursor, "cursor sits where the preedit was");
    }, cases: 100);

    // The longest run of whole scalars at one end of text whose UTF-8 form fits in budget bytes.
    static string Fit(string text, int budget, bool fromEnd)
    {
        int units = 0, bytes = 0;
        while (units < text.Length)
        {
            int at = fromEnd ? text.Length - units - 1 : units;
            int width = fromEnd ? (at > 0 && char.IsLowSurrogate(text[at]) ? 2 : 1) : (char.IsHighSurrogate(text[at]) ? 2 : 1);
            int size = System.Text.Encoding.UTF8.GetByteCount(fromEnd ? text.AsSpan(at - width + 1, width) : text.AsSpan(at, width));
            if (bytes + size > budget) break;
            bytes += size;
            units += width;
        }
        return fromEnd ? text[^units..] : text[..units];
    }

    static void StaleDone() => Prop.ForAll(g => (First: Scalars(g, 4), Stale: g.Int(1, 4), Preedit: Scalars(g, 3), Commit: g.Pick("a", "日", "x y")), c =>
    {
        var first = new Editor(c.First, c.First.Length, 0);
        var second = new Editor("dog", 3, 3);
        var session = new Session(first);
        session.Preedit("に");
        session.InputHandler = second;
        session.Ime.Refresh();
        uint stale = (uint)Math.Max(0, (int)session.Serial - c.Stale);
        session.Ime.Preedit(c.Preedit, 0, 0);
        session.Ime.CommitString(c.Commit);
        session.Ime.Done(stale);
        Assert.Equal("dog", second.Model.Text, $"done {stale} before enable {session.Serial} edited the new field");
        Assert.Null(second.Model.MarkedRange);
        session.Ime.CommitString(c.Commit);
        session.Done();
        Assert.Equal("dog" + c.Commit, second.Model.Text);
    });

    static void Cases(TestRegistry tests)
    {
        foreach (string commit in new[] { "日", "a" })
            tests.Test($"{commit} replaces a reversed selection in one undo", () =>
            {
                var editor = new Editor("cat", 3, 0);
                var session = new Session(editor);
                session.Preedit("に");
                session.Preedit("日本");
                Assert.Equal(("", 0, 0), session.Surrounding);
                session.Ime.CommitString(commit);
                session.Done();
                Assert.Equal(commit == "a" ? 2 : 1, editor.CommitCalls);
                Assert.Equal(commit == "a", editor.ContinuedCommit);
                Assert.Equal(commit, editor.Model.Text);
                Assert.Null(editor.Model.MarkedRange);
                Assert.False(session.Ime.IsComposing);
                AssertUndo(editor.Model, "cat", 3, 0);
                Assert.False(editor.Model.CanUndo);
            });

        foreach (string text in new[] { "日本", "cafés" })
            tests.Test($"{text} commits without preedit in one undo", () =>
            {
                var editor = new Editor("", 0, 0);
                var session = new Session(editor);
                foreach (char character in text)
                {
                    session.Ime.CommitString(character.ToString());
                    session.Done();
                }
                Assert.Equal(text, editor.Model.Text);
                AssertUndo(editor.Model, "", 0, 0);
                Assert.False(editor.Model.CanUndo);
            });

        tests.Test("surrounding deletion and commit precede new preedit", () =>
        {
            var editor = new Editor("L😀cat漢R", 3, 6);
            var session = new Session(editor);
            session.Preedit("に");
            session.Ime.DeleteSurrounding(4, 3);
            session.Ime.CommitString("日本");
            session.Ime.Preedit("次", 3, 3);
            session.Done();
            Assert.Equal(("L日本R", 7, 7), session.Surrounding);
            Assert.Equal("L日本次R", editor.Model.Text);
            Assert.Equal(new Utf16Range(3, 4), editor.Model.MarkedRange);
            AssertUndo(editor.Model, "L日本R", 3, 3);
            AssertUndo(editor.Model, "L😀cat漢R", 3, 6);
        });

        tests.Test("deletion and new preedit publish context around a long old preedit", () =>
        {
            var editor = new Editor("LxcatyR", 2, 5);
            var session = new Session(editor);
            session.Preedit(new string('p', 4001));
            session.Ime.DeleteSurrounding(1, 1);
            session.Ime.Preedit("次", 3, 3);
            session.Done();
            Assert.Equal("L次R", editor.Model.Text);
            Assert.Equal(("LR", 1, 1), session.Surrounding);
        });

        tests.Test("context around omitted preedit fits the UTF-8 budget without splitting scalars", () =>
        {
            var left = new string('漢', 667);
            var right = string.Concat(Enumerable.Repeat("😀", 501));
            var editor = new Editor(left + "xcaty" + right, left.Length + 1, left.Length + 4);
            var session = new Session(editor);
            session.Preedit(new string('p', 4001));
            session.Ime.DeleteSurrounding(1, 1);
            session.Ime.Preedit("次", 3, 3);
            session.Done();
            Assert.Equal(left + "次" + right, editor.Model.Text);
            Assert.Equal((left[1..] + right[..^2], 1998, 1998), session.Surrounding);
        });

        tests.Test("omitted preedit context can use all 4000 UTF-8 bytes", () =>
        {
            var side = string.Concat(Enumerable.Repeat("😀", 501));
            var editor = new Editor(side + "xcaty" + side, side.Length + 1, side.Length + 4);
            var session = new Session(editor);
            session.Preedit(new string('p', 4097));
            session.Ime.DeleteSurrounding(1, 1);
            session.Ime.Preedit("次", 3, 3);
            session.Done();
            Assert.Equal(side + "次" + side, editor.Model.Text);
            Assert.Equal((side[2..] + side[..^2], 2000, 2000), session.Surrounding);
            Assert.Equal(4000, System.Text.Encoding.UTF8.GetByteCount(session.Surrounding.Text));
        });

        foreach (bool atStart in new[] { true, false })
        foreach (bool longPreedit in new[] { false, true })
            tests.Test($"null empty context at document {(atStart ? "start" : "end")}, long preedit={longPreedit}", () =>
            {
                var editor = (atStart ? new Editor("catxR", 0, 3) : new Editor("Lxcat", 2, 5));
                editor.NullForEmptyRange = true;
                var session = new Session(editor);
                session.Preedit(longPreedit ? new string('p', 4097) : "に");
                uint serial = session.Serial;
                session.Ime.DeleteSurrounding(atStart ? 0u : 1u, atStart ? 1u : 0u);
                session.Ime.Preedit("次", 3, 3);
                session.Done();
                Assert.Equal(atStart ? "次R" : "L次", editor.Model.Text);
                Assert.Equal(atStart ? ("R", 0, 0) : ("L", 1, 1), session.Surrounding);
                Assert.True(session.Serial > serial);
            });

        foreach (bool consume in new[] { true, false })
            tests.Test($"binding observes deletion and edits independently, consume={consume}", () =>
            {
                var editor = new Editor("LcatR", 1, 4);
                var session = new Session(editor);
                session.Preedit("に");
                session.Binding = () =>
                {
                    Assert.Equal("", editor.Model.Text);
                    Assert.Null(editor.Model.MarkedRange);
                    editor.Model.Insert("!");
                    return consume ? DispatchEventResult.Handled : DispatchEventResult.Unhandled;
                };
                session.Ime.DeleteSurrounding(1, 1);
                session.Ime.CommitString("a");
                session.Ime.Preedit("次", 3, 3);
                session.Done();
                Assert.Equal(consume ? "!次" : "!a次", editor.Model.Text);
                if (!consume) AssertUndo(editor.Model, "!a", 2, 2);
                AssertUndo(editor.Model, "!", 1, 1);
                AssertUndo(editor.Model, "", 0, 0);
                AssertUndo(editor.Model, "LcatR", 1, 4);
            });

        tests.Test("changing fields cancels only the old mark and drops its pending batch", () =>
        {
            var first = new Editor("cat", 3, 0);
            var second = new Editor("dog", 3, 3);
            var session = new Session(first);
            session.Preedit("に");
            uint firstSerial = session.Serial;
            session.Ime.CommitString("日");
            session.InputHandler = second;
            session.Ime.Refresh();
            session.Ime.Done(firstSerial);
            Assert.Equal(("", "dog", 2), (first.Model.Text, second.Model.Text, session.Enables));
            Assert.Null(first.Model.MarkedRange);
            AssertUndo(first.Model, "cat", 3, 0);

            session.Ime.Preedit("old", 0, 0);
            session.Ime.CommitString("old");
            session.Ime.Done(firstSerial);
            Assert.Equal("dog", second.Model.Text);
            Assert.Null(second.Model.MarkedRange);
            session.Ime.CommitString("新");
            session.Done();
            Assert.Equal("dog新", second.Model.Text);
        });

        tests.Test("leaving cancels marked text but a pointer reset keeps it", () =>
        {
            var editor = new Editor("LcatR", 4, 1);
            var session = new Session(editor);
            session.Preedit("に");
            session.Ime.CommitString("日");
            session.Ime.Leave(1);
            session.Done();
            Assert.Equal("LR", editor.Model.Text);
            Assert.Null(editor.Model.MarkedRange);
            AssertUndo(editor.Model, "LcatR", 4, 1);

            session.Ime.Enter(1);
            session.Preedit("に");
            session.Ime.ResetOnPointerPress();
            Assert.Equal("LにR", editor.Model.Text);
            Assert.Null(editor.Model.MarkedRange);
            Assert.False(session.Ime.IsComposing);
        });

        tests.Test("empty preedit cancels and undo restores a reversed selection", () =>
        {
            var editor = new Editor("LcatR", 4, 1);
            var session = new Session(editor);
            session.Preedit("に");
            session.Preedit("");
            Assert.Equal("LR", editor.Model.Text);
            Assert.Null(editor.Model.MarkedRange);
            Assert.False(session.Ime.IsComposing);
            AssertUndo(editor.Model, "LcatR", 4, 1);
            Assert.False(editor.Model.CanUndo);
        });

        tests.Test("leaving and re-entering during a binding drops the rest of the batch", () =>
        {
            var editor = new Editor("LcatR", 1, 4);
            var session = new Session(editor);
            session.Preedit("に");
            session.Binding = () =>
            {
                session.Ime.Leave(1);
                session.Ime.Enter(1);
                return DispatchEventResult.Unhandled;
            };
            session.Ime.DeleteSurrounding(1, 1);
            session.Ime.CommitString("a");
            session.Ime.Preedit("次", 3, 3);
            session.Done();
            Assert.Equal(("", false), (editor.Model.Text, session.Ime.IsComposing));
            AssertUndo(editor.Model, "LcatR", 1, 4);
        });

        tests.Test("rerendered platform wrappers keep the same composition session", PlatformBridge);
        tests.Test("a window focus round trip invalidates the batch before repaint", PlatformFocusRoundTrip);
    }

    static void AssertUndo(TextEditModel model, string text, int anchor, int caret)
    {
        Assert.True(model.Undo());
        Assert.Equal((text, anchor, caret), (model.Text, model.Anchor, model.Caret));
    }

    static Entity<TextInput> OpenEditor(TestAppContext context)
    {
        Entity<TextInput> input = null!;
        context.OpenWindow((window, app) =>
        {
            input = TextInput.New(app, "cat");
            return input;
        });
        context.Update(app =>
        {
            var editor = input.Read(app);
            editor.FocusHandle.Focus(context.Window!);
            editor.Model.SetSelection(3, 0);
        });
        context.RunUntilParked();
        return input;
    }

    static void PlatformBridge()
    {
        using var context = TestAppContext.New();
        var input = OpenEditor(context);
        var first = context.Window!.CurrentInputHandler!;
        var session = new Session(first);
        session.Preedit("に");
        context.RunUntilParked();
        session.InputHandler = context.Window.CurrentInputHandler;
        Assert.False(ReferenceEquals(first, session.InputHandler));
        session.Ime.Refresh();
        Assert.Equal(1, session.Enables);

        session.Ime.CommitString("a");
        session.Done();
        context.Update(app => AssertUndo(input.Read(app).Model, "cat", 3, 0));
    }

    static void PlatformFocusRoundTrip()
    {
        using var context = TestAppContext.New();
        var input = OpenEditor(context);
        var window = context.Window!;
        var session = new Session(window.CurrentInputHandler!);
        session.Preedit("に");
        session.Binding = () =>
        {
            context.Update(app =>
            {
                window.Blur();
                input.Read(app).FocusHandle.Focus(window);
            });
            return DispatchEventResult.Unhandled;
        };

        session.Ime.CommitString("a");
        session.Ime.Preedit("次", 3, 3);
        session.Done();
        Assert.Equal("", context.Read(input).Model.Text);
        Assert.False(session.Ime.IsComposing);
    }

    sealed class Editor : IPlatformInputHandler
    {
        internal Editor(string text, int anchor, int caret)
        {
            Model.SetText(text);
            Model.SetSelection(anchor, caret);
        }

        internal TextEditModel Model { get; } = new();
        internal int CommitCalls { get; private set; }
        internal bool ContinuedCommit { get; private set; }
        internal bool NullForEmptyRange { get; set; }
        public bool AcceptsTextInput => true;
        public Utf16Selection? SelectedTextRange(bool ignoreDisabledInput) => new(Model.Selection, Model.SelectionReversed);
        public Utf16Range? MarkedTextRange() => Model.MarkedRange;
        public string? TextForRange(Utf16Range range, out Utf16Range adjusted)
        {
            adjusted = new(Math.Clamp(range.Start, 0, Model.Text.Length), Math.Clamp(range.End, 0, Model.Text.Length));
            if (NullForEmptyRange && adjusted.Length == 0) return null;
            return Model.Text[adjusted.Start..adjusted.End];
        }
        public void ReplaceTextInRange(Utf16Range? range, string text) => Model.ReplaceTextInRange(range, text);
        public void CommitComposition(Utf16Range? range, string text, bool followsPreeditRemoval = false)
        {
            CommitCalls++;
            ContinuedCommit = followsPreeditRemoval;
            Model.CommitComposition(range, text, followsPreeditRemoval);
        }
        public void ReplaceAndMarkTextInRange(Utf16Range? range, string text, Utf16Range? selected) =>
            Model.ReplaceAndMarkTextInRange(range, text, selected);
        public void UnmarkText() => Model.UnmarkText();
        public Bounds? BoundsForRange(Utf16Range range) => null;
        public int? CharacterIndexForPoint(Point point) => null;
    }

    sealed class Session : IWaylandInputHost, IWaylandInputTarget, ITextInputWire
    {
        internal Session(IPlatformInputHandler handler)
        {
            InputHandler = handler;
            Ime = new WaylandTextInput(this, new(), this);
            Ime.Enter(1);
        }

        internal WaylandTextInput Ime { get; }
        internal uint Serial { get; private set; }
        internal int Enables { get; private set; }
        internal (string Text, int Cursor, int Anchor) Surrounding { get; private set; }
        internal Func<DispatchEventResult>? Binding { get; set; }
        public IPlatformInputHandler? InputHandler { get; set; }
        public nint WlSurfaceHandle => 1;
        public float ScaleFactor => 1;
        public bool IsBlockedByModal => false;
        public bool IsFocusedInputSecure => false;
        public DispatchEventResult DispatchInput(PlatformInput input) => Binding?.Invoke() ?? DispatchEventResult.Unhandled;
        public void SetKeyboardFocused(bool focused) { }
        public IWaylandInputTarget? TryFindTarget(nint surface) => IsSurfaceAlive(surface) ? this : null;
        public bool IsSurfaceAlive(nint surface) => surface == WlSurfaceHandle;
        public void OnKeyboardLayoutChanged() { }
        public void PostToUi(Action work) => work();
        public void Enable() => Enables++;
        public void Disable() { }
        public void ContentType(uint hints, uint purpose) { }
        public void Rectangle(int x, int y, int width, int height) { }
        public void SurroundingText(string text, int cursor, int anchor) => Surrounding = (text, cursor, anchor);
        public void Commit() => Serial++;
        internal void Done() => Ime.Done(Serial);
        internal void Preedit(string text)
        {
            Ime.Preedit(text, -1, -1);
            Done();
        }
    }
}
