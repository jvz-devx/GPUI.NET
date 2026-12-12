namespace Gpx.Core.Tests;

static class PlatformPolicyTests
{
    sealed class SyntheticPlatform(string name) : ForwardingPlatform(name), IPlatformBackend
    {
        public bool RequiresRecordingConsent => Inner.RequiresRecordingConsent;
        public bool UsesDesktopQuitPolicy => Inner.UsesDesktopQuitPolicy;
        public bool ThrottlesFramesByDefault => Inner.ThrottlesFramesByDefault;
    }

    // The policies must not depend on the platform's name: every check runs under both names.
    static readonly string[] Names = ["headless", "instrumented"];

    public static void Register(TestRegistry tests) => tests.Group("platform-policy", group =>
    {
        Policy("forwarding synthetic policies preserves headless behavior under either platform name", (name, platform, app) =>
        {
            Assert.False(app.Core.FrameThrottling, name);
            var window = Open(app);
            window.StartRecording();
            window.StopRecording();
            window.Close();
            Assert.False(platform.Inner.IsQuit, name);
        }, synthetic: true);
        Policy("default policy requires recording consent under either platform name", (name, platform, app) =>
        {
            var window = Open(app);
            Assert.Throws<InvalidOperationException>(() => window.StartRecording());
            window.StartRecording(new() { AllowRealInput = true });
            window.StopRecording();
            window.Close();
        });
        Policy("default policy uses desktop quit behavior under either platform name", (name, platform, app) =>
        {
            Open(app).Close();
            Assert.Equal(!OperatingSystem.IsMacOS(), platform.Inner.IsQuit, name);
        });
        Policy("default policy enables throttling unless disabled process-wide, under either platform name", (name, platform, app) =>
        {
            Assert.Equal(Environment.GetEnvironmentVariable("GPX_FRAME_THROTTLE") != "0", app.Core.FrameThrottling, name);
        });

        void Policy(string title, Action<string, ForwardingPlatform, App> check, bool synthetic = false) =>
            group.Test(title, () =>
            {
                foreach (var name in Names)
                {
                    ForwardingPlatform platform = synthetic ? new SyntheticPlatform(name) : new ForwardingPlatform(name);
                    check(name, platform, Application.New(platform).App);
                }
            });

        static Window Open(App app) => app.OpenWindow(new(), (_, cx) => cx.New(() => new FnView((_, _, _) => Ui.Div()))).Window;
    });
}

class ForwardingPlatform(string name, HeadlessPlatform? platform = null) : IPlatformBackend
{
    public readonly HeadlessPlatform Inner = platform ?? new();
    public string Name => name;
    public virtual IPlatformDispatcher Dispatcher => Inner.Dispatcher;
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
