// Headless UI tests for examples/Notes. Every test opens a fresh app (10,000 notes), finds controls by role and accessible
// name, and drives them through the window's own input path. File dialogs answer through the headless platform's stub.
using Gpx;
using Gpx.ComponentKit;
using Gpx.Testing;
using NotesExample;
using NotesUiTests;
using R = Gpx.AccessibilityRole;

return TestRunner.Run("NotesUiTests", args, NotesTests.List, NotesTests.Editor, NotesTests.Settings, NotesTests.Files,
    NotesTests.Confirm, NotesTests.Keyboard, NotesStutter.Register);

static class NotesTests
{
    // TextInput's multi-line keys follow each platform: cmd-up/down go to the document start and end on macOS (Cocoa's
    // moveToBeginningOfDocument), ctrl-home/end elsewhere; redo is cmd-shift-z on macOS and also ctrl-y elsewhere.
    static readonly bool Mac = OperatingSystem.IsMacOS();
    static readonly string DocumentStart = Mac ? "cmd-up" : "ctrl-home", DocumentEnd = Mac ? "cmd-down" : "ctrl-end";
    static readonly string Redo = Mac ? "cmd-shift-z" : "ctrl-y";

    static void Case(TestRegistry t, string name, Action<NotesHarness> body) => t.Test(name, () =>
    {
        using var h = new NotesHarness(name);
        h.Ui.Run(() => body(h));
    });

    public static void List(TestRegistry t) => t.Group("list", t =>
    {
        Case(t, "10,000 notes, only the visible rows are in the tree", h =>
        {
            Assert.Equal(10_000, h.S.Count);
            h.Ui.Expect(h.Ui.GetByText("10,000 of 10,000 notes", exact: true)).ToBeVisible();
            h.Ui.Expect(h.Item("Groceries 00001")).ToBeSelected();
            int rows = h.Ui.Frame().Nodes.Count(n => n.Role == R.ListItem);
            Assert.True(rows is > 5 and < 60, $"expected a window of rows, got {rows}");
        });

        Case(t, "End jumps to the last of 10,000 notes and shows it", h =>
        {
            h.Item("Groceries 00001").Click();
            h.Ui.Keyboard.Press("end");
            h.Ui.Expect(h.Item("Music 10000")).ToBeVisible();
            h.Ui.Expect(h.Item("Music 10000")).ToBeSelected();
            Assert.Equal(h.S.All[^1], h.View.CurrentId);
            Assert.Equal(h.S.Get(h.S.All[^1]).Body, h.EditorText);
        });

        Case(t, "search filters the list and Escape clears it", h =>
        {
            h.SearchField.Fill("00042");
            h.Ui.Expect(h.List.GetByRole(R.ListItem)).ToHaveCount(1);
            h.Ui.Expect(h.Item("Meeting 00042")).ToBeVisible();
            h.Ui.Expect(h.Ui.GetByText("1 of 10,000 notes", exact: true)).ToBeVisible();
            h.SearchField.Fill("utrecht");
            h.Ui.Expect(h.Ui.GetByText("2,000 of 10,000 notes", exact: true)).ToBeVisible();
            h.SearchField.Press("escape");
            h.Ui.Expect(h.SearchField).ToHaveValue("");
            h.Ui.Expect(h.Ui.GetByText("10,000 of 10,000 notes", exact: true)).ToBeVisible();
        });

        Case(t, "clicking a search result opens it in the editor", h =>
        {
            h.SearchField.Fill("Budget 00099");
            h.Item("Budget 00099").Click();
            h.Ui.Expect(h.Editor).ToHaveValue(h.S.Get(99).Body);
            Assert.Equal(99, h.View.CurrentId);
        });
    });

    public static void Editor(TestRegistry t) => t.Group("editor", t =>
    {
        Case(t, "multi-line typing marks the note edited and Ctrl+S saves it", h =>
        {
            h.Editor.Press("secondary-a");
            h.Editor.Type("Shopping");
            h.Ui.Keyboard.Press("enter");
            h.Ui.Keyboard.Type("apples");
            h.Ui.Expect(h.Editor).ToHaveValue("Shopping\napples");
            Assert.True(h.Dirty, "typing marks the note edited");
            h.Ui.Expect(h.Ui.GetByText("Edited", exact: true)).ToBeVisible();
            h.Ui.Keyboard.Press("secondary-s");
            Assert.False(h.Dirty, "Ctrl+S saves");
            Assert.Equal("Shopping\napples", h.S.Get(1).Body);
            h.Ui.Expect(h.Item("Shopping")).ToBeSelected();
            h.Ui.Expect(h.Ui.GetByText("Saved", exact: true)).ToBeVisible();
        });

        Case(t, "undo and redo walk the edit history", h =>
        {
            string original = h.EditorText;
            h.Editor.Press(DocumentEnd);
            h.Ui.Keyboard.Type("first");
            h.Ui.Keyboard.Press("enter");
            h.Ui.Keyboard.Type("second");
            h.Ui.Expect(h.Editor).ToHaveValue(original + "first\nsecond");
            h.Ui.Keyboard.Press("secondary-z");
            Assert.NotEqual(original + "first\nsecond", h.EditorText);
            while (h.EditorText != original) h.Ui.Keyboard.Press("secondary-z");
            Assert.False(h.Dirty, "undoing every edit leaves the note unedited");
            h.Ui.Keyboard.Press("secondary-shift-z");
            Assert.True(h.Dirty, "redo brings the edit back");
            h.Ui.Keyboard.Press(Redo);
            h.Ui.Keyboard.Press(Redo);
            h.Ui.Keyboard.Press(Redo);
            h.Ui.Expect(h.Editor).ToHaveValue(original + "first\nsecond");
        });

        Case(t, "the caret stays in view while typing past the bottom of a long note", h =>
        {
            h.Editor.Press("secondary-a");
            h.Editor.Type("Long note");
            for (int i = 1; i <= 60; i++) { h.Ui.Keyboard.Press("enter"); h.Ui.Keyboard.Type("line " + i); }
            var scroll = h.View.EditorScroll;
            Assert.True(scroll.MaxOffset.Height > 0, $"the note is taller than the editor (max offset {scroll.MaxOffset})");
            // The caret is revealed inside the text area's bounds; its 8 px padding and 1 px border may stay out of view.
            const float Inset = 9;
            Assert.Near(-scroll.MaxOffset.Height, scroll.Offset.Y, Inset, $"typing at the end scrolled to the bottom (offset {scroll.Offset})");
            h.Ui.Keyboard.Press(DocumentStart);
            Assert.Near(0, scroll.Offset.Y, Inset, $"{DocumentStart} scrolled back to the top (offset {scroll.Offset})");
        });

        Case(t, "the Save button saves and is disabled while nothing changed", h =>
        {
            var save = h.Ui.GetByRole(R.Button, "Save");
            h.Ui.Expect(save).ToBeDisabled();
            h.Editor.Type("!");
            h.Ui.Expect(save).ToBeEnabled();
            save.Click();
            h.Ui.Expect(save).ToBeDisabled();
            Assert.Equal(h.EditorText, h.S.Get(1).Body);
        });
    });

    public static void Settings(TestRegistry t) => t.Group("settings", t =>
    {
        Case(t, "the settings window changes the main window's theme and font size", h =>
        {
            h.Ui.Keyboard.Press("secondary-,");
            using var s = h.SettingsSession();
            s.GetByRole(R.Switch, "Dark theme").Click();
            s.Expect(s.GetByRole(R.Switch, "Dark theme")).ToBeChecked();
            Assert.True(h.Prefs.Dark, "the shared settings entity changed");
            Assert.True(h.Cx.App.KitTheme().Colors.Background == KitTheme.Dark.Colors.Background, "the app theme is dark");
            h.Ui.Expect(h.Ui.GetByText("14 px · Dark", exact: true)).ToBeVisible();

            var slider = s.GetByRole(R.Slider, "Editor font size");
            slider.Press("right");
            slider.Press("right");
            s.Expect(slider).ToHaveValue("16 px");
            Assert.Equal(16f, h.Prefs.FontSize);
            h.Ui.Expect(h.Ui.GetByText("16 px · Dark", exact: true)).ToBeVisible();
        });

        Case(t, "Escape closes the settings window and Ctrl+, opens one again", h =>
        {
            h.Ui.Keyboard.Press("secondary-,");
            var first = h.Prefs.Window!;
            using (var s = h.SettingsSession()) s.Keyboard.Press("escape");
            Assert.False(first.IsOpen, "Escape closed the settings window");
            h.Ui.GetByRole(R.Button, "Settings").Click();
            Assert.True(h.Prefs.Window is { IsOpen: true }, "the Settings button opened a new one");
            h.Ui.Keyboard.Press("secondary-,");
            Assert.Equal(2, h.Cx.App.Windows.Count);
        });
    });

    public static void Files(TestRegistry t) => t.Group("files", t =>
    {
        Case(t, "Ctrl+O opens a file through the system dialog as a new note", h =>
        {
            var path = Path.Combine(h.Folder, "todo.txt");
            File.WriteAllText(path, "From disk\r\nline two\r\n");
            h.Cx.Platform.PathPromptResponder = _ => [path];
            h.Ui.Keyboard.Press("secondary-o");
            Assert.Equal(1, h.Cx.Platform.PathPrompts.Count);
            Assert.Equal(h.Folder, h.Cx.Platform.PathPrompts[0].Directory);
            h.Ui.Expect(h.Editor).ToHaveValue("From disk\nline two\n");
            h.Ui.Expect(h.Item("From disk")).ToBeVisible();
            h.Ui.Expect(h.Item("From disk")).ToBeSelected();
            Assert.Equal(10_001, h.S.Count);

            // Saving a note that came from a file writes the file.
            h.Editor.Press(DocumentEnd);
            h.Ui.Keyboard.Type("three");
            h.Ui.Keyboard.Press("secondary-s");
            Assert.Equal("From disk\nline two\nthree", File.ReadAllText(path));
        });

        Case(t, "a cancelled open dialog changes nothing", h =>
        {
            h.Cx.Platform.PathPromptResponder = _ => null;
            h.Ui.GetByRole(R.Button, "Open…").Click();
            Assert.Equal(1, h.Cx.Platform.PathPrompts.Count);
            Assert.Equal(10_000, h.S.Count);
            Assert.Equal(1, h.View.CurrentId);
        });

        Case(t, "Save as writes the note to the path the dialog returns", h =>
        {
            string? asked = null;
            var target = Path.Combine(h.Folder, "groceries.txt");
            h.Cx.Platform.NewPathPromptResponder = (dir, name) => { asked = dir + "|" + name; return target; };
            h.Editor.Type("+");
            h.Ui.Keyboard.Press("secondary-shift-s");
            Assert.Equal(h.Folder + "|Groceries 00001.txt", asked);
            Assert.Equal(h.EditorText, File.ReadAllText(target));
            Assert.False(h.Dirty, "Save as saved the note");
            Assert.Equal(target, h.S.Get(1).Path);
            h.Ui.Expect(h.Ui.GetByText("Saved to groceries.txt", exact: true)).ToBeVisible();
        });
    });

    public static void Confirm(TestRegistry t) => t.Group("confirm", t =>
    {
        Case(t, "switching notes with unsaved edits asks first; Cancel keeps the edits", h =>
        {
            h.Editor.Type("draft");
            string edited = h.EditorText;
            h.Item("Meeting 00002").Click();
            h.Ui.Expect(h.Confirm).ToBeVisible();
            h.Ui.Expect(h.Item("Groceries 00001")).ToBeSelected();
            h.Confirm.GetByRole(R.Button, "Cancel").Click();
            h.Ui.Expect(h.Confirm).ToHaveCount(0);
            Assert.Equal(1, h.View.CurrentId);
            Assert.Equal(edited, h.EditorText);
            h.Ui.Expect(h.Item("Groceries 00001")).ToBeSelected();
        });

        Case(t, "Discard switches and drops the edits; Save keeps them", h =>
        {
            string original = h.EditorText;
            h.Editor.Type("draft");
            h.Item("Meeting 00002").Click();
            h.Confirm.GetByRole(R.Button, "Discard").Click();
            Assert.Equal(2, h.View.CurrentId);
            Assert.Equal(original, h.S.Get(1).Body);
            h.Ui.Expect(h.Item("Meeting 00002")).ToBeSelected();

            h.Editor.Press("secondary-a");
            h.Editor.Type("Kept");
            h.Item("Ideas 00003").Click();
            h.Confirm.GetByRole(R.Button, "Save").Click();
            Assert.Equal(3, h.View.CurrentId);
            Assert.Equal("Kept", h.S.Get(2).Body);
            h.Ui.Expect(h.Item("Kept")).ToBeVisible();
        });

        Case(t, "closing the window with unsaved edits asks; Escape keeps it open", h =>
        {
            h.Editor.Type("draft");
            var platformWindow = h.Cx.PlatformWindow(h.Main.Window);
            Assert.False(platformWindow.SimulateUserClose(), "the close button is vetoed");
            h.Ui.Expect(h.Confirm).ToBeVisible();
            h.Ui.Keyboard.Press("escape");
            h.Ui.Expect(h.Confirm).ToHaveCount(0);
            Assert.True(h.Main.IsOpen, "Escape cancelled the close");
            Assert.True(h.Dirty, "the edits are still there");

            Assert.False(platformWindow.SimulateUserClose());
            h.Confirm.GetByRole(R.Button, "Save").Click();
            Assert.False(h.Main.IsOpen, "Save closed the window");
            Assert.True(h.S.Get(1).Body.EndsWith("draft", StringComparison.Ordinal), "and saved the note");
        });

        Case(t, "a saved note closes without asking", h =>
        {
            Assert.True(h.Cx.PlatformWindow(h.Main.Window).SimulateUserClose(), "nothing to save");
            Assert.False(h.Main.IsOpen);
        });

        Case(t, "New and Open ask before dropping edits", h =>
        {
            h.Editor.Type("draft");
            h.Ui.Keyboard.Press("secondary-n");
            h.Ui.Expect(h.Confirm).ToBeVisible();
            h.Confirm.GetByRole(R.Button, "Discard").Click();
            Assert.Equal(10_001, h.S.Count);
            h.Ui.Expect(h.Item("Untitled")).ToBeSelected();
            h.Ui.Expect(h.Editor).ToBeFocused();

            h.Editor.Type("New one");
            h.Cx.Platform.PathPromptResponder = _ => null;
            h.Ui.Keyboard.Press("secondary-o");
            h.Ui.Expect(h.Confirm).ToBeVisible();
            Assert.Equal(0, h.Cx.Platform.PathPrompts.Count);
            h.Confirm.GetByRole(R.Button, "Save").Click();
            Assert.Equal(1, h.Cx.Platform.PathPrompts.Count);
            Assert.Equal("New one", h.S.Get(h.S.All[^1]).Body);
        });
    });

    public static void Keyboard(TestRegistry t) => t.Group("keyboard", t =>
    {
        Case(t, "Tab goes toolbar, search, list, editor in order", h =>
        {
            h.Ui.Expect(h.Editor).ToBeFocused();
            string[] toolbar = ["New", "Open…", "Save as…", "Settings"];   // Save is disabled while nothing changed
            h.Ui.Keyboard.Press("tab");
            foreach (var name in toolbar)
            {
                h.Ui.Expect(h.Ui.GetByRole(R.Button, name)).ToBeFocused();
                h.Ui.Keyboard.Press("tab");
            }
            h.Ui.Expect(h.SearchField).ToBeFocused();
            h.Ui.Keyboard.Press("tab");
            h.Ui.Expect(h.List).ToBeFocused();
            h.Ui.Keyboard.Press("tab");
            h.Ui.Expect(h.Editor).ToBeFocused();
            h.Ui.Keyboard.Press("shift-tab");
            h.Ui.Expect(h.List).ToBeFocused();
        });

        Case(t, "the settings window works from the keyboard: Tab order, Space toggles the theme, arrows set the size", h =>
        {
            h.Ui.Keyboard.Press("secondary-,");
            using var s = h.SettingsSession();
            var dark = s.GetByRole(R.Switch, "Dark theme");
            var size = s.GetByRole(R.Slider, "Editor font size");
            var close = s.GetByRole(R.Button, "Close");
            s.Keyboard.Press("tab");
            s.Expect(dark).ToBeFocused();
            s.Keyboard.Press("space");
            s.Expect(dark).ToBeChecked();
            Assert.True(h.Prefs.Dark, "Space turned the dark theme on");
            s.Keyboard.Press("tab");
            s.Expect(size).ToBeFocused();
            s.Keyboard.Press("left");
            s.Expect(size).ToHaveValue("13 px");
            s.Keyboard.Press("tab");
            s.Expect(close).ToBeFocused();
            s.Keyboard.Press("shift-tab");
            s.Expect(size).ToBeFocused();
            s.Keyboard.Press("tab");
            s.Keyboard.Press("enter");
            Assert.False(h.Prefs.Window!.IsOpen, "Enter on Close closed the window");
            h.Ui.Expect(h.Ui.GetByText("13 px · Dark", exact: true)).ToBeVisible();
        });

        Case(t, "Ctrl+F, type, Enter: the arrows then walk the results", h =>
        {
            h.Ui.Keyboard.Press("secondary-f");
            h.Ui.Expect(h.SearchField).ToBeFocused();
            h.Ui.Keyboard.Type("Recipe 0");
            h.Ui.Keyboard.Press("enter");
            h.Ui.Expect(h.List).ToBeFocused();
            h.Ui.Keyboard.Press("down");
            h.Ui.Expect(h.Item("Recipe 00004")).ToBeSelected();
            h.Ui.Keyboard.Press("down");
            h.Ui.Expect(h.Item("Recipe 00014")).ToBeSelected();
            Assert.Equal(14, h.View.CurrentId);
            h.Ui.Keyboard.Press("enter");
            h.Ui.Expect(h.Editor).ToBeFocused();
        });

        Case(t, "arrow keys in the list ask before leaving an edited note; Escape cancels", h =>
        {
            h.Editor.Type("x");
            h.Item("Groceries 00001").Click();
            h.Ui.Expect(h.List).ToBeFocused();
            h.Ui.Keyboard.Press("down");
            h.Ui.Expect(h.Confirm).ToBeVisible();
            h.Ui.Keyboard.Press("escape");
            h.Ui.Expect(h.Confirm).ToHaveCount(0);
            h.Ui.Expect(h.List).ToBeFocused();
            h.Ui.Expect(h.Item("Groceries 00001")).ToBeSelected();
            h.Ui.Keyboard.Press("down");
            h.Ui.Expect(h.Confirm).ToBeVisible();
            h.Ui.Keyboard.Press("tab");
            h.Ui.Expect(h.Confirm.GetByRole(R.Button, "Discard")).ToBeFocused();
            h.Ui.Keyboard.Press("enter");
            h.Ui.Expect(h.Item("Meeting 00002")).ToBeSelected();
            Assert.Equal(2, h.View.CurrentId);
        });
    });
}
