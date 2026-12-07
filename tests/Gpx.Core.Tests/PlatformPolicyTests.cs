using Gpx.Headless;
using Gpx.Testing;

namespace Gpx.Core.Tests;

static class PlatformPolicyTests
{
    class Platform(string name) : IPlatform
    {
        public readonly HeadlessPlatform Inner = new();
        public string Name => name;
        public IPlatformDispatcher Dispatcher => Inner.Dispatcher;
        public IPlatformTextSystem TextSystem => Inner.TextSystem;
        public void Run(Action launched) => Inner.Run(launched);
        public void Quit() => Inner.Quit();
        public void Activate(bool ignoringOtherApps) => Inner.Activate(ignoringOtherApps);
        public void Hide() => Inner.Hide();
        public IPlatformWindow OpenWindow(WindowOptions options) => Inner.OpenWindow(options);
        public void OnQuit(Action callback) => Inner.OnQuit(callback);
        public void OnReopen(Action callback) => Inner.OnReopen(callback);
        public void SetMenus(IReadOnlyList<PlatformMenu> menus) => Inner.SetMenus(menus);
        public Action<IAction>? OnMenuAction { get => Inner.OnMenuAction; set => Inner.OnMenuAction = value; }
        public string? ReadClipboardText() => Inner.ReadClipboardText();
        public void WriteClipboardText(string text) => Inner.WriteClipboardText(text);
        public void SetCursorStyle(CursorStyle style) => Inner.SetCursorStyle(style);
    }

    sealed class SyntheticPlatform(string name) : Platform(name), IPlatform
    {
        public bool RequiresRecordingConsent => Inner.RequiresRecordingConsent;
        public bool UsesDesktopQuitPolicy => Inner.UsesDesktopQuitPolicy;
        public bool ThrottlesFramesByDefault => Inner.ThrottlesFramesByDefault;
    }

    public static void Register(TestRegistry tests) => tests.Group("platform-policy", group =>
    {
        foreach (var name in new[] { "headless", "instrumented" })
        {
            group.Test($"{name}: forwarding synthetic policies preserves headless behavior", () =>
            {
                var platform = new SyntheticPlatform(name);
                var app = Application.New(platform).App;
                Assert.False(app.Core.FrameThrottling);
                var window = app.OpenWindow(new(), (_, cx) => cx.New(() => new FnView((_, _, _) => Ui.Div()))).Window;
                window.StartRecording();
                window.StopRecording();
                window.Close();
                Assert.False(platform.Inner.IsQuit);
            });
            group.Test($"{name}: default policy requires recording consent", () =>
            {
                var app = Application.New(new Platform(name)).App;
                var window = app.OpenWindow(new(), (_, cx) => cx.New(() => new FnView((_, _, _) => Ui.Div()))).Window;
                Assert.Throws<InvalidOperationException>(() => window.StartRecording());
                window.StartRecording(new() { AllowRealInput = true });
                window.StopRecording();
                window.Close();
            });
            group.Test($"{name}: default policy uses desktop quit behavior", () =>
            {
                var platform = new Platform(name);
                var app = Application.New(platform).App;
                app.OpenWindow(new(), (_, cx) => cx.New(() => new FnView((_, _, _) => Ui.Div()))).Window.Close();
                Assert.Equal(!OperatingSystem.IsMacOS(), platform.Inner.IsQuit);
            });
            group.Test($"{name}: default policy enables throttling unless disabled process-wide", () =>
            {
                var app = Application.New(new Platform(name)).App;
                Assert.Equal(Environment.GetEnvironmentVariable("GPX_FRAME_THROTTLE") != "0", app.Core.FrameThrottling);
            });
        }
    });
}
