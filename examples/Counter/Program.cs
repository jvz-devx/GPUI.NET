using Gpx;
using Gpx.Examples;

namespace CounterExample;

public static class Program
{
    [STAThread]
    public static int Main(string[] args) =>
        DesktopExample.Run("Counter", args, (cx, selfTest) =>
        {
            // GPUI: cx.bind_keys([KeyBinding::new("up", Increment, Some("Counter")), ...])
            cx.BindKeys(
                new KeyBinding("up", new Increment(), "Counter"),
                new KeyBinding("down", new Decrement(), "Counter"),
                new KeyBinding("secondary-0", new Reset(), "Counter"));

            var handle = cx.OpenWindow(
                new WindowOptions { Title = "Gpx Counter", Bounds = new Bounds(200, 200, 360, 240), BackgroundColor = Theme.Background },
                (window, cx) => cx.New<Counter>(cx => new Counter(window, cx)));

            if (selfTest is not null) CounterSelfTest.Run(selfTest, cx, handle, handle.Window);
            else if (!SelfTestRunner.NoActivate) cx.Activate(true);
        });
}
