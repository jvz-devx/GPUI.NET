using System.Runtime.Versioning;
using Gpx.Headless;
using Gpx.Platform.Linux;
using Gpx.Testing;

namespace Gpx.Linux.Tests;

static class DispatcherSendTests
{
    public static void Register(TestRegistry suite)
    {
        // ab335c9
        suite.LinuxTest("regress/dispatcher-send: Dispose releases every queued and later synchronous Send without running it",
            () => { if (OperatingSystem.IsLinux()) ReleaseSends(); });
        suite.Group("x2/dispatcher/send", Cases);
    }

    static void Cases(TestRegistry tests)
    {
        tests.LinuxTest("returns after app quit drops a queued send", () => { if (OperatingSystem.IsLinux()) CancelSend(quitApp: true); });
        tests.LinuxTest("returns for queued and future sends when the dispatcher closes", () => { if (OperatingSystem.IsLinux()) CancelSend(quitApp: false); });
        tests.LinuxTest("executes once and propagates the original callback exception", () => { if (OperatingSystem.IsLinux()) ExecuteSend(); });
    }

    [SupportedOSPlatform("linux")]
    static void ReleaseSends() => Prop.ForAll(g => (Queued: g.Int(1, 3), Later: g.Int(0, 2), Quit: g.Bool()), input =>
    {
        using var dispatcher = new LinuxDispatcher();
        var (app, context) = Start(dispatcher);
        int called = 0;
        var queued = Enumerable.Range(0, input.Queued).Select(_ => new Sender(context, () => Interlocked.Increment(ref called))).ToArray();
        Assert.True(SpinWait.SpinUntil(() => dispatcher.Pending == input.Queued, TimeSpan.FromSeconds(5)), "Send did not queue");
        if (input.Quit) app.Quit();
        dispatcher.Dispose();
        var later = Enumerable.Range(0, input.Later).Select(_ => new Sender(context, () => Interlocked.Increment(ref called))).ToArray();
        foreach (var sender in queued.Concat(later))
        {
            Assert.True(sender.Thread.Join(TimeSpan.FromSeconds(2)), "a sender did not return after shutdown");
            Assert.True(sender.Error is null);
        }
        Assert.Equal(0, called);
        app.Quit();
    }, cases: 12);

    [SupportedOSPlatform("linux")]
    static void CancelSend(bool quitApp)
    {
        using var dispatcher = new LinuxDispatcher();
        var (app, context) = Start(dispatcher);
        int called = 0;
        var queued = new Sender(context, () => called++);
        WaitForSend(dispatcher);

        if (quitApp) app.Quit();
        dispatcher.Dispose();
        Assert.Equal(0, dispatcher.Pending);
        Assert.True(queued.Thread.Join(TimeSpan.FromSeconds(1)), "the queued sender did not return after shutdown");
        Assert.True(queued.Error is null);

        var future = new Sender(context, () => called++);
        Assert.True(future.Thread.Join(TimeSpan.FromSeconds(1)), "a sender after shutdown did not return");
        Assert.True(future.Error is null);
        Assert.Equal(0, called);
        app.Quit();
    }

    [SupportedOSPlatform("linux")]
    static void ExecuteSend()
    {
        using var dispatcher = new LinuxDispatcher();
        var (app, context) = Start(dispatcher);
        int called = 0, callbackThread = 0;
        var original = new InvalidOperationException("send callback");
        var sender = new Sender(context, () =>
        {
            called++;
            callbackThread = Environment.CurrentManagedThreadId;
            throw original;
        });
        WaitForSend(dispatcher);
        dispatcher.Drain();
        Assert.True(sender.Thread.Join(TimeSpan.FromSeconds(1)));
        Assert.True(ReferenceEquals(original, sender.Error));
        Assert.Equal(1, called);
        Assert.Equal(Environment.CurrentManagedThreadId, callbackThread);
        app.Quit();
    }

    [SupportedOSPlatform("linux")]
    static (App App, SynchronizationContext Context) Start(LinuxDispatcher dispatcher)
    {
        var app = Application.New(new DispatcherPlatform(dispatcher)).App;
        SynchronizationContext? captured = null;
        var spawn = app.Spawn(_ => { captured = SynchronizationContext.Current; return Task.CompletedTask; });
        dispatcher.Drain();
        Assert.True(spawn.IsCompletedSuccessfully && captured is not null);
        return (app, captured!);
    }

    [SupportedOSPlatform("linux")]
    static void WaitForSend(LinuxDispatcher dispatcher) =>
        Assert.True(SpinWait.SpinUntil(() => dispatcher.Pending == 1, TimeSpan.FromSeconds(5)), "Send did not queue");

    sealed class Sender
    {
        public readonly Thread Thread;
        public Exception? Error;

        public Sender(SynchronizationContext context, Action callback)
        {
            Thread = new Thread(() =>
            {
                try { context.Send(_ => callback(), null); }
                catch (Exception error) { Error = error; }
            }) { IsBackground = true };
            Thread.Start();
        }
    }

    sealed class DispatcherPlatform(IPlatformDispatcher dispatcher) : IPlatformBackend
    {
        readonly HeadlessPlatform _inner = new();
        public string Name => "dispatcher-test";
        public IPlatformDispatcher Dispatcher => dispatcher;
        public IPlatformTextSystem TextSystem => _inner.TextSystem;
        public void Run(Action launched) => _inner.Run(launched);
        public void Quit() => _inner.Quit();
        public void Activate(bool ignoringOtherApps) => _inner.Activate(ignoringOtherApps);
        public void Hide() => _inner.Hide();
        public IPlatformWindow OpenWindow(WindowOptions options) => _inner.OpenWindow(options);
        public void OnQuit(Action callback) => _inner.OnQuit(callback);
        public void OnReopen(Action callback) => _inner.OnReopen(callback);
        public void SetMenus(IReadOnlyList<PlatformMenu> menus) => _inner.SetMenus(menus);
        public Action<IAction>? OnMenuAction { get => _inner.OnMenuAction; set => _inner.OnMenuAction = value; }
        public string? ReadClipboardText() => _inner.ReadClipboardText();
        public void WriteClipboardText(string text) => _inner.WriteClipboardText(text);
        public void SetCursorStyle(CursorStyle style) => _inner.SetCursorStyle(style);
    }
}
