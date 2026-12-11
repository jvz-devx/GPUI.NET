using Gpx.Platform.Windows;
using Gpx.Platform.Windows.Interop;
using Gpx.Testing;

namespace Gpx.Windows.Tests;

#pragma warning disable CA1416
static class PlatformShutdownTests
{
    public static void Register(TestRegistry suite)
    {
        // 222babe: shutdown removed only one pending WM_QUIT, so a second quit posted during dispatch or launch shut down the next platform.
        suite.Test("regress/shutdown: any number of quits during dispatch or launch never reaches the next platform", () =>
            Prop.ForAll(g => (DuringDispatch: g.Bool(), ExtraQuits: g.Int(1, 6)), x => QuitsLeaveSuccessorAlive(x.DuringDispatch, x.ExtraQuits), cases: 50));
        // R12-WINDESK: shutting down a later platform set the routing platform to null, so an earlier live platform's windows stopped
        // getting WM_DESTROY (dialog owners stayed disabled, OnClose never ran) on the real desktop.
        suite.Test("regress/shutdown: shutting platforms down in any order leaves the newest live one routing window messages", () =>
            Prop.ForAll(g =>
            {
                var order = Enumerable.Range(0, ShutdownPlatforms).ToList();
                for (int i = order.Count - 1; i > 0; i--) { int j = g.Int(0, i); (order[i], order[j]) = (order[j], order[i]); }
                return order.Take(g.Int(1, order.Count)).ToList();
            }, ShutdownKeepsNewestLiveCurrent, cases: 50));
        // R13-REVIEW5 nit 7: TextSystem read _shutdown, then created the text system without a lock against Shutdown's
        // IsValueCreated check, so a first use on a background thread while Shutdown ran created a DirectWrite factory that
        // nothing disposed. A first use now finishes before Shutdown disposes it, or throws after.
        suite.Test("regress/leak: a first text-system use before, during or after shutdown is disposed by it or throws", () =>
            Prop.ForAll(g => g.Pick(FirstUse.Before, FirstUse.During, FirstUse.After), TextSystemRace, cases: 9, seed: 0x52313356524c3504));
        suite.Group("portable/platform/shutdown", Portable);
    }

    const int ShutdownPlatforms = 5;

    // Opens five platforms on this thread, shuts down the given ones in that order and checks the routing platform after each.
    static void ShutdownKeepsNewestLiveCurrent(List<int> shutdownOrder)
    {
        var prior = WindowsPlatform.Current;
        var platforms = Enumerable.Range(0, ShutdownPlatforms).Select(_ => new WindowsPlatform(new FakeNative(0))).ToList();
        var live = new List<WindowsPlatform>(platforms);
        try
        {
            Assert.True(ReferenceEquals(platforms[^1], WindowsPlatform.Current), "the newest platform routes window messages");
            foreach (int index in shutdownOrder)
            {
                platforms[index].Quit();
                live.Remove(platforms[index]);
                var expected = live.Count > 0 ? live[^1] : prior;
                Assert.True(ReferenceEquals(expected, WindowsPlatform.Current), $"after shutting down platform {index}, the newest live one routes");
            }
        }
        finally { foreach (var platform in live) platform.Quit(); }
        Assert.True(ReferenceEquals(prior, WindowsPlatform.Current), "the platform that was current before is current again");
    }

    enum FirstUse { Before, During, After }

    static void TextSystemRace(FirstUse use)
    {
        using var inside = new ManualResetEventSlim();
        using var shutDown = new ManualResetEventSlim();
        var created = new List<StubText>();
        IPlatformTextSystem Create()
        {
            var text = new StubText();
            lock (created) created.Add(text);
            if (use == FirstUse.During)
            {
                inside.Set();
                // Unfixed, Shutdown finishes while this waits; fixed, Shutdown waits for this to return, so the wait times out.
                shutDown.Wait(TimeSpan.FromMilliseconds(500));
            }
            return text;
        }
        var platform = new WindowsPlatform(new FakeNative(1), new ManualDispatcherClock(), Create);
        IPlatformTextSystem? used = null;
        Exception? error = null;
        Thread? user = null;
        if (use == FirstUse.Before) used = platform.TextSystem;
        if (use == FirstUse.During)
        {
            user = new Thread(() => { try { used = platform.TextSystem; } catch (Exception e) { error = e; } }) { IsBackground = true };
            user.Start();
            Assert.True(inside.Wait(TimeSpan.FromSeconds(10)), "the first use reached the factory");
        }
        platform.Quit();
        shutDown.Set();
        if (user is not null) Assert.True(user.Join(TimeSpan.FromSeconds(10)), "the first use returned");
        if (use == FirstUse.After) Assert.Throws<ObjectDisposedException>(() => _ = platform.TextSystem);
        Assert.True(error is null, $"{use}: the first use threw {error}");
        lock (created)
        {
            Assert.Equal(use == FirstUse.After ? 0 : 1, created.Count, $"{use}: text systems created");
            foreach (var text in created) Assert.True(text.Disposed, $"{use}: a text system created before Shutdown finished is disposed by it");
            if (used is not null) Assert.True(ReferenceEquals(used, created[0]), $"{use}: the first use got the created text system");
        }
    }

    sealed class StubText : IPlatformTextSystem, IDisposable
    {
        public bool Disposed { get; private set; }
        public void Dispose() => Disposed = true;
        public void AddFonts(IEnumerable<byte[]> fonts) => throw new NotSupportedException();
        public IReadOnlyList<string> AllFontNames() => throw new NotSupportedException();
        public FontId ResolveFont(Font font) => throw new NotSupportedException();
        public FontMetrics GetFontMetrics(FontId font) => throw new NotSupportedException();
        public float Advance(FontId font, GlyphId glyph, float fontSize) => throw new NotSupportedException();
        public GlyphId? GlyphForChar(FontId font, int codePoint) => throw new NotSupportedException();
        public IntBounds GlyphRasterBounds(in RenderGlyphParams p) => throw new NotSupportedException();
        public byte[]? RasterizeGlyph(in RenderGlyphParams p, IntBounds rasterBounds) => throw new NotSupportedException();
        public LineLayout LayoutLine(string text, float fontSize, ReadOnlySpan<FontRun> runs) => throw new NotSupportedException();
    }

    static void Portable(TestRegistry tests)
    {
        tests.Test("normal loop exit destroys both HWNDs, balances S_OK and leaves no dispatcher wakes", () => NormalExit(0, 1));
        tests.Test("normal loop exit balances S_FALSE once even after repeated Quit", () => NormalExit(1, 1));
        tests.Test("failed OLE initialization is not uninitialized", () => NormalExit(Ole.RPC_E_CHANGED_MODE, 0));
        tests.Test("a launch exception unwinds both HWNDs and S_FALSE and is rethrown", LaunchFailure);
        tests.Test("late constructor failure unwinds both HWNDs and S_FALSE", ConstructorFailure);
        tests.Test("failure creating the second HWND unwinds the first HWND and OLE", PartialWindows);
        tests.Test("explicit Quit while launching leaves no quit message for the next platform", QuitDuringLaunch);
        tests.Test("Quit from message dispatch removes its quit message before returning", QuitDuringDispatch);
        tests.Test("standalone pump releases both HWNDs, OLE and dispatch on WM_QUIT", StandalonePumpQuit);
        tests.Test("pump inside Run defers WM_QUIT cleanup to Run", PumpQuitDuringRun);
        tests.Test("sent-message callback leaves the outer receive a quit signal", NestedPumpDuringReceive);
        tests.Test("outer pump stops dispatching after a nested pump sees quit", NestedNonblockingPump);
        tests.Test("throwing timer disposal still clears work and releases both HWNDs and OLE", ThrowingTimerShutdown);
    }

    static void NormalExit(int oleResult, int expectedUninitializes)
    {
        var clock = new ManualDispatcherClock();
        var native = new FakeNative(oleResult);
        var platform = new WindowsPlatform(native, clock);
        native.BeforeDestroy = () =>
        {
            Assert.Equal((nint)0, platform.BroadcastWindow);
            Assert.Equal((nint)0, platform.WinDispatcher.MessageWindow);
        };
        int quitCalls = 0;
        platform.OnQuit(() => { quitCalls++; platform.Quit(); });
        platform.Run(() => platform.Dispatcher.DispatchAfter(TimeSpan.FromSeconds(1), () => Assert.Fail("timer survived shutdown")));
        AssertReleased(native, [11, 12], expectedUninitializes);
        platform.Quit();
        platform.Quit();
        Assert.Equal(1, quitCalls);
        AssertReleased(native, [11, 12], expectedUninitializes);
        Assert.False(ReferenceEquals(platform, WindowsPlatform.Current));
        Assert.Equal(0, clock.ActiveCount);
        int wakes = native.DispatcherWakes;
        platform.Dispatcher.DispatchOnMainThread(() => { });
        platform.Dispatcher.DispatchAfter(TimeSpan.Zero, () => { });
        Assert.Equal(wakes, native.DispatcherWakes);
        Assert.Equal(0, platform.WinDispatcher.Pending);
    }

    static void LaunchFailure()
    {
        var clock = new ManualDispatcherClock();
        var native = new FakeNative(1);
        var platform = new WindowsPlatform(native, clock);
        var failure = new InvalidOperationException("launch failed");
        int quitCalls = 0;
        platform.OnQuit(() => quitCalls++);
        var result = Assert.Throws<InvalidOperationException>(() => platform.Run(() =>
        {
            platform.Dispatcher.DispatchOnMainThread(() => Assert.Fail("launch work survived shutdown"));
            platform.Dispatcher.DispatchAfter(TimeSpan.FromHours(1), () => Assert.Fail("launch timer survived shutdown"));
            throw failure;
        }));
        Assert.True(ReferenceEquals(failure, result));
        AssertReleased(native, [11, 12], 1);
        Assert.Equal(1, quitCalls);
        Assert.Equal(0, clock.ActiveCount);
        Assert.Equal(0, platform.WinDispatcher.Pending);
        Assert.False(ReferenceEquals(platform, WindowsPlatform.Current));
    }

    static void ConstructorFailure()
    {
        var native = new FakeNative(1) { FailPowerRead = true, PendingQuit = true };
        var prior = WindowsPlatform.Current;
        var failure = Assert.Throws<InvalidOperationException>(() => new WindowsPlatform(native));
        Assert.Equal("power read failed", failure.Message);
        AssertReleased(native, [11, 12], 1);
        Assert.True(ReferenceEquals(prior, WindowsPlatform.Current));
        Assert.True(native.PendingQuit, "constructor failure must not clear a quit it does not own");
    }

    static void PartialWindows()
    {
        var native = new FakeNative(0) { FailBroadcastCreate = true };
        var failure = Assert.Throws<InvalidOperationException>(() => new WindowsPlatform(native));
        Assert.Equal("broadcast creation failed", failure.Message);
        AssertReleased(native, [11], 1);
    }

    static void QuitDuringLaunch()
    {
        var native = new FakeNative(0);
        var platform = new WindowsPlatform(native);
        platform.Run(platform.Quit);
        Assert.Equal(0, native.QuitMessages);
        AssertReleased(native, [11, 12], 1);
    }

    static void QuitDuringDispatch()
    {
        var native = new FakeNative(0);
        var platform = new WindowsPlatform(native);
        native.NextMessage = platform.Quit;
        platform.Run(() => { });
        Assert.Equal(1, native.QuitMessages);
        Assert.False(native.PendingQuit);
        AssertReleased(native, [11, 12], 1);
    }

    static void StandalonePumpQuit()
    {
        var clock = new ManualDispatcherClock();
        var native = new FakeNative(1) { PendingQuit = true };
        var platform = new WindowsPlatform(native, clock);
        platform.Dispatcher.DispatchAfter(TimeSpan.FromHours(1), () => Assert.Fail("timer survived shutdown"));

        Assert.Equal(0, platform.PumpMessages());
        Assert.False(native.PendingQuit);
        int liveAfterPump = native.Live.Count;
        int uninitializesAfterPump = native.OleUninitializes;
        platform.Quit();
        AssertReleased(native, [11, 12], 1);
        Assert.Equal(0, liveAfterPump);
        Assert.Equal(1, uninitializesAfterPump);
        Assert.Equal(0, clock.ActiveCount);

        int wakes = native.DispatcherWakes;
        platform.Dispatcher.DispatchOnMainThread(() => { });
        platform.Dispatcher.DispatchAfter(TimeSpan.FromHours(1), () => { });
        Assert.Equal(wakes, native.DispatcherWakes);
        Assert.Equal(0, platform.WinDispatcher.Pending);
        Assert.Equal(0, clock.ActiveCount);
    }

    static void PumpQuitDuringRun()
    {
        var native = new FakeNative(1) { PendingQuit = true };
        var platform = new WindowsPlatform(native);
        platform.Run(() =>
        {
            Assert.Equal(0, platform.PumpMessages());
            Assert.False(native.PendingQuit);
            platform.Quit();
            Assert.Equal(2, native.Live.Count);
            Assert.Equal(0, native.OleUninitializes);
        });
        AssertReleased(native, [11, 12], 1);
    }

    static void AssertReleased(FakeNative native, nint[] expectedWindows, int expectedUninitializes)
    {
        Assert.SequenceEqual(expectedWindows, native.Created.Order());
        Assert.SequenceEqual(expectedWindows, native.Destroyed.Order());
        Assert.Equal(1, native.OleInitializes);
        Assert.Equal(expectedUninitializes, native.OleUninitializes);
        Assert.Equal(0, native.Live.Count);
    }

    static void NestedPumpDuringReceive()
    {
        var native = new FakeNative(0);
        var platform = new WindowsPlatform(native);
        native.BeforeBlockingReceive = () =>
        {
            native.PendingQuit = true;
            Assert.Equal(0, platform.PumpMessages());
            Assert.Equal(2, native.Live.Count);
        };
        platform.Run(() => { });
        Assert.Equal(1, native.QuitMessages);
        Assert.False(native.PendingQuit);
        AssertReleased(native, [11, 12], 1);
    }

    static void NestedNonblockingPump()
    {
        var native = new FakeNative(0);
        var platform = new WindowsPlatform(native);
        int dispatchedAfterQuit = 0;
        native.NextPendingMessage = () =>
        {
            native.PendingQuit = true;
            Assert.Equal(0, platform.PumpMessages());
            native.NextPendingMessage = () => dispatchedAfterQuit++;
        };
        platform.Run(() => Assert.Equal(1, platform.PumpMessages()));
        Assert.Equal(0, dispatchedAfterQuit);
        AssertReleased(native, [11, 12], 1);
    }

    static void QuitsLeaveSuccessorAlive(bool duringDispatch, int extraQuits)
    {
        var native = new FakeNative(1);
        var platform = new WindowsPlatform(native);
        int quitCalls = 0, ordinaryMessages = 0;
        platform.OnQuit(() => quitCalls++);

        void PumpTwice()
        {
            native.PendingQuit = true;
            Assert.Equal(0, platform.PumpMessages());
            Assert.Equal(2, native.Live.Count);
            if (duringDispatch) native.ThreadQuits += extraQuits;
            else { native.PendingQuit = true; native.ThreadQuits += extraQuits - 1; }
            native.NextPendingMessage = () => ordinaryMessages++;
            Assert.Equal(0, platform.PumpMessages());
        }

        if (duringDispatch)
        {
            native.NextMessage = PumpTwice;
            platform.Run(() => { });
        }
        else platform.Run(PumpTwice);

        platform.Quit();
        Assert.Equal(1, quitCalls);
        AssertReleased(native, [11, 12], 1);
        Assert.Equal(duringDispatch ? 1 : 0, native.QuitMessages);
        Assert.Equal(0, ordinaryMessages, "shutdown must not dispatch ordinary messages");

        var successor = new WindowsPlatform(native);
        try
        {
            successor.PumpMessages();
            Assert.Equal(2, native.Live.Count, "the next platform consumed a stale WM_QUIT");
            Assert.Equal(1, native.OleUninitializes);
            Assert.Equal(1, ordinaryMessages, "shutdown must not remove ordinary messages");
        }
        finally { successor.Quit(); }
        Assert.Equal(2, native.OleUninitializes);
        Assert.SequenceEqual(new nint[] { 11, 11, 12, 12 }, native.Destroyed.Order());
    }

    static void ThrowingTimerShutdown()
    {
        var native = new FakeNative(1) { PendingQuit = true };
        var clock = new ThrowingClock();
        var platform = new WindowsPlatform(native, clock);
        platform.Dispatcher.DispatchAfter(TimeSpan.FromHours(1), () => Assert.Fail("timer survived shutdown"));
        platform.Dispatcher.DispatchOnMainThread(() => Assert.Fail("queued work survived shutdown"));
        int quitCalls = 0;
        platform.OnQuit(() => quitCalls++);
        Assert.Equal(0, platform.PumpMessages());
        platform.Quit();
        Assert.Equal(1, clock.DisposeAttempts);
        Assert.Equal(1, quitCalls);
        Assert.Equal(0, platform.WinDispatcher.Pending);
        AssertReleased(native, [11, 12], 1);
    }

    sealed class ThrowingClock : TimeProvider
    {
        public int DisposeAttempts { get; private set; }
        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period) => new ThrowingTimer(this);

        sealed class ThrowingTimer(ThrowingClock clock) : ITimer
        {
            public bool Change(TimeSpan dueTime, TimeSpan period) => true;
            public void Dispose() { clock.DisposeAttempts++; throw new InvalidOperationException("timer disposal injection"); }
            public ValueTask DisposeAsync() { Dispose(); return ValueTask.CompletedTask; }
        }
    }

    internal sealed class FakeNative(int oleResult) : IWindowsPlatformNative
    {
        readonly int _owner = Environment.CurrentManagedThreadId;
        public readonly List<nint> Created = [], Destroyed = [];
        public readonly HashSet<nint> Live = [];
        public int OleInitializes, OleUninitializes, QuitMessages, DispatcherWakes, ThreadQuits;
        public bool FailPowerRead, FailBroadcastCreate, PendingQuit;
        public Action? BeforeDestroy, NextMessage, BeforeBlockingReceive, NextPendingMessage;

        public nint GetModuleHandle() => 10;
        public bool TrySetDpiAwareness() => true;
        public int InitializeOle() { Assert.Equal(_owner, Environment.CurrentManagedThreadId); OleInitializes++; return oleResult; }
        public void UninitializeOle()
        {
            Assert.Equal(_owner, Environment.CurrentManagedThreadId);
            Assert.Equal(0, Live.Count, "OLE must outlive the windows");
            OleUninitializes++;
        }
        public void RegisterWindowClass(nint instance) { }
        public nint CreateHelperWindow(nint instance, bool broadcast)
        {
            if (broadcast && FailBroadcastCreate) throw new InvalidOperationException("broadcast creation failed");
            nint window = broadcast ? 12 : 11;
            Created.Add(window); Live.Add(window);
            return window;
        }
        public void DestroyWindow(nint window)
        {
            Assert.Equal(_owner, Environment.CurrentManagedThreadId);
            BeforeDestroy?.Invoke();
            Assert.True(Live.Remove(window), "HWND was released twice or not acquired");
            Destroyed.Add(window);
        }
        public bool ReadLowPowerMode() => FailPowerRead ? throw new InvalidOperationException("power read failed") : false;
        public bool DispatchNextMessage()
        {
            if (BeforeBlockingReceive is { } sentMessage)
            {
                BeforeBlockingReceive = null;
                sentMessage();
                Assert.True(PendingQuit, "nested pump removed the quit signal needed by the blocking receive");
                PendingQuit = false;
                return false;
            }
            if (NextMessage is not { } dispatch) return false;
            NextMessage = null;
            dispatch();
            return true;
        }
        public WindowsPumpResult DispatchPendingMessage()
        {
            if (ThreadQuits > 0) { ThreadQuits--; return WindowsPumpResult.Quit; }
            if (NextPendingMessage is { } dispatch)
            {
                NextPendingMessage = null;
                dispatch();
                return WindowsPumpResult.Dispatched;
            }
            if (!PendingQuit) return WindowsPumpResult.Empty;
            PendingQuit = false;
            return WindowsPumpResult.Quit;
        }
        public void PostQuitMessage() { QuitMessages++; PendingQuit = true; }
        public bool TryDiscardQuitMessage()
        {
            if (ThreadQuits > 0) { ThreadQuits--; return true; }
            if (!PendingQuit) return false;
            PendingQuit = false;
            return true;
        }
        public void PostDispatcherWake(nint window)
        {
            Assert.True(Live.Contains(window), "dispatcher tried to post to a destroyed HWND");
            DispatcherWakes++;
        }
    }
}
#pragma warning restore CA1416
