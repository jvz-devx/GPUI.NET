// Test harness over the headless platform (GPUI: TestAppContext / VisualTestContext).
namespace Gpx.Headless;

/// <summary>
/// An app on a deterministic headless platform. Frames are drawn only when requested (Notify/Refresh) and pumped by
/// RunUntilParked; timers use a virtual clock (AdvanceClock).
/// </summary>
public sealed partial class TestAppContext : IDisposable
{
    bool _disposed;

    TestAppContext(HeadlessPlatform platform)
    {
        Platform = platform;
        Application = Application.New(platform);
        App = Application.App;
        if (Platform.OnMenuAction is { } menuAction)
            Platform.OnMenuAction = action =>
            {
                using var scope = EnterUiContext();
                menuAction(action);
            };
    }

    /// <summary>Creates a test app. windowSize is the default content size of opened windows (default 800×600). A seed runs
    /// background-executor work on the test thread, interleaved with main-thread work in a seeded order (GPUI: TestDispatcher).</summary>
    public static TestAppContext New(Size? windowSize = null, float scaleFactor = 1, int? seed = null) => new(new HeadlessPlatform(windowSize, scaleFactor, seed));

    /// <summary>
    /// Runs body once per seed firstSeed .. firstSeed+count-1, each time on a fresh seeded app (GPUI: #[gpui::test(iterations = n)]).
    /// A failure is rethrown naming the seed; set the environment variable GPX_TEST_SEED to rerun only that seed.
    /// </summary>
    public static void Iterations(int count, Action<TestAppContext> body, int firstSeed = 0, Size? windowSize = null, float scaleFactor = 1)
    {
        var pinned = Environment.GetEnvironmentVariable("GPX_TEST_SEED");
        IEnumerable<int> seeds = int.TryParse(pinned, out var one) ? [one] : Enumerable.Range(firstSeed, count);
        foreach (var seed in seeds)
        {
            try
            {
                using var cx = New(windowSize, scaleFactor, seed);
                body(cx);
            }
            catch (Exception e)
            {
                throw new SeedFailedException(seed, e);
            }
        }
    }

    /// <summary>The headless platform.</summary>
    public HeadlessPlatform Platform { get; }
    /// <summary>The application.</summary>
    public Application Application { get; }
    /// <summary>The app context.</summary>
    public App App { get; }
    /// <summary>The virtual-clock dispatcher.</summary>
    public HeadlessDispatcher Dispatcher => Platform.HeadlessDispatcher;
    /// <summary>The most recently opened window.</summary>
    public Window? Window { get; private set; }

    /// <summary>Opens a window and draws its first frame.</summary>
    public WindowHandle<V> OpenWindow<V>(Func<Window, App, Entity<V>> build, WindowOptions? options = null) where V : class, IRender<V>
    {
        using var scope = EnterUiContext();
        var handle = App.OpenWindow(options ?? new WindowOptions(), build);
        Window = handle.Window;
        var platformWindow = PlatformWindow(handle.Window);
        if (platformWindow.OnInput is { } input)
            platformWindow.OnInput = inputEvent =>
            {
                using var inputScope = EnterUiContext();
                return input(inputEvent);
            };
        if (platformWindow.OnActiveStatusChange is { } activation)
            platformWindow.OnActiveStatusChange = active =>
            {
                using var activationScope = EnterUiContext();
                activation(active);
            };
        RunUntilParked();
        return handle;
    }

    /// <summary>Opens a window whose root view is created by build.</summary>
    public WindowHandle<V> OpenWindow<V>(Func<V> build, WindowOptions? options = null) where V : class, IRender<V>
        => OpenWindow((w, cx) => cx.New(build), options);

    /// <summary>Creates an entity.</summary>
    public Entity<T> New<T>(Func<Context<T>, T> build) where T : class
    {
        ThrowIfDisposed();
        return App.New(build);
    }
    /// <summary>Creates an entity.</summary>
    public Entity<T> New<T>(Func<T> build) where T : class
    {
        ThrowIfDisposed();
        return App.New(build);
    }
    /// <summary>Runs f in an app update (effects flush afterwards) and returns its result.</summary>
    public R Update<R>(Func<App, R> f)
    {
        using var scope = EnterUiContext();
        return App.Core.Batch(() => f(App));
    }
    /// <summary>Rejects asynchronous callbacks.</summary>
    [System.ComponentModel.EditorBrowsable(System.ComponentModel.EditorBrowsableState.Never)]
    [Obsolete(SynchronousCallback.UseSpawn, error: true)]
    public void Update(Func<App, ValueTask> f) => throw new NotSupportedException(SynchronousCallback.UseSpawn);

    /// <summary>Runs f in an app update (effects flush afterwards).</summary>
    public void Update(Action<App> f)
    {
        using var scope = EnterUiContext();
        App.Core.Batch(() => f(App));
    }
    /// <summary>Reads an entity.</summary>
    public R Read<T, R>(Entity<T> entity, Func<T, App, R> f) where T : class
    {
        ThrowIfDisposed();
        return entity.Read(App, f);
    }
    /// <summary>The entity value.</summary>
    public T Read<T>(Entity<T> entity) where T : class
    {
        ThrowIfDisposed();
        return entity.Read(App);
    }

    /// <summary>Whether newly spawned tasks report their first fault at the next pump, even if the task is observed (default true).
    /// Set to false before starting tasks whose faults the test intends to inspect or handle.</summary>
    public bool FailOnSpawnFault
    {
        get => App.Core.SyncContext.FailOnSpawnFault;
        set { ThrowIfDisposed(); App.Core.SyncContext.FailOnSpawnFault = value; }
    }

    /// <summary>Number of spawned tasks that have not completed, faulted or been cancelled.</summary>
    public int PendingSpawnCount => App.Core.SyncContext.PendingSpawnCount;

    /// <summary>Runs queued main-thread work, spawned-task continuations and requested frames until idle, then throws and
    /// clears the first recorded Spawn fault.</summary>
    public void RunUntilParked()
    {
        using var scope = EnterUiContext();
        Platform.RunUntilParked(App.BackgroundExecutor);
        ThrowSpawnFault();
    }

    /// <summary>Forces garbage collection and waits for finalizers so unobserved, unreachable Spawn faults reach
    /// <see cref="CallbackDiagnostics"/> before returning. Turn off <see cref="FailOnSpawnFault"/> before spawning, pump
    /// queued work and drop references to the tasks.
    /// This test-only operation can report faults from any app in the process.</summary>
    public void ReportUnobservedSpawnFaults()
    {
        ThrowIfDisposed();
        GC.Collect();
        GC.WaitForPendingFinalizers();
    }

    /// <summary>Runs queued work at the current time, then runs timers and their continuations at each deadline.
    /// Frames are coalesced and drawn at the target time, then the first recorded Spawn fault is thrown and cleared.</summary>
    public void AdvanceClock(TimeSpan by)
    {
        using var scope = EnterUiContext();
        Dispatcher.AdvanceClock(by, () => Platform.RunUntilParked(App.BackgroundExecutor, processFrames: false));
        Platform.RunUntilParked(App.BackgroundExecutor);
        ThrowSpawnFault();
    }

    void ThrowSpawnFault()
    {
        try { App.Core.SyncContext.ThrowSpawnFault(); }
        catch (Exception failure)
        {
            if (!failure.Data.IsReadOnly)
                failure.Data["Gpx.Headless.SpawnFault"] = true;
            throw;
        }
    }

    /// <summary>The headless platform window behind a window (defaults to the last opened).</summary>
    public HeadlessWindow PlatformWindow(Window? window = null) => (HeadlessWindow)RequireWindow(window).PlatformWindow;

    static InvalidOperationException NoWindow() => new(
        "TestAppContext has no window to use: none was passed and none is open. Fix: open one first with cx.OpenWindow(...) or " +
        "cx.AddWindowView(...), or pass the window you opened.");

    Window RequireWindow(Window? window)
    {
        ThrowIfDisposed();
        return window ?? Window ?? throw NoWindow();
    }

    /// <summary>Forces a full draw of the window now (even if not dirty).</summary>
    public void Draw(Window? window = null)
    {
        using var scope = EnterUiContext();
        (window ?? Window ?? throw NoWindow()).Draw();
    }

    /// <summary>Copy of the last scene presented by the window (device px).</summary>
    public Scene? Scene(Window? window = null) => PlatformWindow(window).LastScene;

    /// <summary>CPU raster of the last presented scene.</summary>
    public RgbaImage? Capture(Window? window = null) => PlatformWindow(window).CaptureFrame();

    /// <summary>Quits the application (idempotent).</summary>
    public void Quit() { if (!Platform.IsQuit) App.Quit(); }
    /// <summary>Quits the application.</summary>
    public void Dispose()
    {
        if (_disposed) return;
        if (!Platform.IsQuit) App.Core.CheckThread(nameof(TestAppContext));
        _disposed = true;
        Quit();
    }

    internal void ThrowIfDisposed() => ObjectDisposedException.ThrowIf(_disposed, this);

    UiContextScope EnterUiContext()
    {
        ThrowIfDisposed();
        App.Core.CheckThread(nameof(TestAppContext));
        return new UiContextScope(App.Core.SyncContext);
    }

    readonly struct UiContextScope : IDisposable
    {
        readonly SynchronizationContext? _previous;

        public UiContextScope(SynchronizationContext context)
        {
            _previous = SynchronizationContext.Current;
            SynchronizationContext.SetSynchronizationContext(context);
        }

        public void Dispose() => SynchronizationContext.SetSynchronizationContext(_previous);
    }
}

/// <summary>A seeded test iteration failed; <see cref="Exception.InnerException"/> is the original failure.</summary>
public sealed class SeedFailedException(int seed, Exception inner)
    : Exception($"failed with seed {seed} (rerun only this seed with GPX_TEST_SEED={seed}): {inner.Message}", inner)
{
    /// <summary>The seed that failed.</summary>
    public int Seed { get; } = seed;
}
