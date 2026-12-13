using Gpx.Platform.Web;

namespace Gpx.Core.Tests;

static class WebInputTests
{
    public static void Register(TestRegistry tests)
    {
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
