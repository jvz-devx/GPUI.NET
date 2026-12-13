using Gpx.Components;
using Gpx.Platform.Web;

namespace Gpx.Core.Tests;

static class WebInputTests
{
    public static void Register(TestRegistry tests)
    {
        tests.Test("web/accessibility uses ARIA roles for Kit controls and native text for captions", () =>
        {
            Assert.Equal("textbox", WebInput.Role(AccessibilityRole.TextInput));
            Assert.Equal("radio", WebInput.Role(AccessibilityRole.RadioButton));
            Assert.Equal("progressbar", WebInput.Role(AccessibilityRole.ProgressIndicator));
            Assert.Equal("switch", WebInput.Role(AccessibilityRole.Switch));
            Assert.Equal("", WebInput.Role(AccessibilityRole.StaticText));
        });
        tests.Test("web/input converts DOM pixel, line and page scrolling to Gpx deltas", () =>
        {
            var size = new Size(640, 480);
            Assert.Equal(new ScrollDelta(new(-2, 4), true), WebInput.Wheel(new(2, -4), 0, size));
            Assert.Equal(new ScrollDelta(new(0, -3), false), WebInput.Wheel(new(0, 3), 1, size));
            Assert.Equal(new ScrollDelta(new(-640, 480), true), WebInput.Wheel(new(1, -1), 2, size));
        });
        tests.AppTest("web/input replaces marked text and commits once to the focused Kit editor", test =>
        {
            var handle = test.OpenWindow((window, app) =>
            {
                var input = TextInput.New(app);
                input.Read(app).FocusHandle.Focus(window);
                return input;
            });
            test.RunUntilParked();
            var editor = handle.Window.CurrentInputHandler;
            var model = handle.Read(test.App).Model;
            WebInput.Edit(editor, "insert", "A");
            WebInput.Edit(editor, "mark", "ni");
            Assert.Equal<Utf16Range?>(new(1, 3), model.MarkedRange);
            WebInput.Edit(editor, "mark", "nihon");
            WebInput.Edit(editor, "commit", "日本");
            Assert.Equal("A日本", model.Text);
            Assert.Equal<Utf16Range?>(null, model.MarkedRange);
            Assert.True(model.Undo());
            Assert.Equal("A", model.Text);
        });
        tests.Test("web/input translates browser keys, modifiers and repeat into Gpx bindings", () =>
        {
            Assert.Equal<PlatformInput>(new KeyDownEvent(Keystroke.Parse("up"), true), WebInput.Key("ArrowUp", 0, true, true));
            Assert.Equal<PlatformInput>(new KeyUpEvent(Keystroke.Parse("ctrl-0")), WebInput.Key("0", 1, false, false));
            Assert.Equal<PlatformInput>(new KeyDownEvent(Keystroke.Parse("shift-a")), WebInput.Key("A", 4, true, false));
            Assert.Equal<PlatformInput>(new ModifiersChangedEvent(Modifiers.Command), WebInput.Key("Meta", 8, true, false));
        });
        tests.Test("web/input distinguishes button indices from the pressed-button mask", () =>
        {
            Assert.Equal(MouseButton.Middle, WebInput.Button(1));
            Assert.Equal(MouseButton.Right, WebInput.Button(2));
            Assert.Equal<MouseButton?>(null, WebInput.Pressed(0));
            Assert.Equal<MouseButton?>(MouseButton.Left, WebInput.Pressed(3));
            Assert.Equal<MouseButton?>(MouseButton.Right, WebInput.Pressed(2));
            Assert.Equal<MouseButton?>(MouseButton.Middle, WebInput.Pressed(4));
        });
    }
}
