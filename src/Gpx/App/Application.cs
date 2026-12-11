// Application entry point (GPUI: Application / gpui_platform::application()).
namespace Gpx;

/// <summary>
/// Creates the app over a platform and runs its event loop: <c>Application.New(platform).Run(cx =&gt; { ... })</c>.
/// </summary>
public sealed class Application
{
    readonly AppCore _core;
    Application(IPlatformBackend platform) { _core = new AppCore(platform); }

    /// <summary>Creates an application on the given platform (e.g. <c>new MacPlatform()</c>, or <c>new HeadlessPlatform()</c> in tests).
    /// Call it on the main thread, then <c>Run(cx => cx.OpenWindow(...))</c>. All entity and window calls must stay on that thread.</summary>
    /// <exception cref="ArgumentException">The platform does not come from a Gpx platform package.</exception>
    /// <param name="platform">A platform from a Gpx platform package. The application takes it over; create one per application.</param>
    /// <returns>A new application that has not started its run loop; its <see cref="App"/> context is usable at once.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="platform"/> is null.</exception>
    /// <exception cref="InvalidOperationException">Called off the platform's main (UI) thread.</exception>
    public static Application New(IPlatform platform)
    {
        ArgumentNullException.ThrowIfNull(platform);
        return new(platform as IPlatformBackend ?? throw new ArgumentException(
            $"{platform.GetType().FullName} is not a Gpx platform; use one from a platform package (MacPlatform, WindowsPlatform, LinuxPlatform, HeadlessPlatform).",
            nameof(platform)));
    }

    /// <summary>The application context (available before Run, e.g. for tests).</summary>
    public App App => _core.Root;

    /// <summary>Rejects asynchronous callbacks.</summary>
    [System.ComponentModel.EditorBrowsable(System.ComponentModel.EditorBrowsableState.Never)]
    [Obsolete(SynchronousCallback.UseSpawn, error: true)]
    public Application OnReopen(Func<App, ValueTask> f) => throw new NotSupportedException(SynchronousCallback.UseSpawn);

    /// <summary>Called when the app is re-activated with no windows open (macOS Dock click).</summary>
    /// <param name="f">Called on the UI thread on each reopen request until the application shuts down. Windows has no such
    /// event, so there it never runs.</param>
    /// <returns>This application, for chaining before <see cref="Run(Action{App})"/>.</returns>
    public Application OnReopen(Action<App> f)
    {
        _core.Platform.OnReopen(() => { if (!_core.ShutDown) _core.Batch(() => f(_core.Root)); });
        return this;
    }

    /// <summary>Rejects asynchronous callbacks.</summary>
    [System.ComponentModel.EditorBrowsable(System.ComponentModel.EditorBrowsableState.Never)]
    [Obsolete(SynchronousCallback.UseSpawn, error: true)]
    public void Run(Func<App, ValueTask> onFinishLaunching) => throw new NotSupportedException(SynchronousCallback.UseSpawn);

    /// <summary>Starts the platform run loop and calls onFinishLaunching on the main thread. Returns after quit.
    /// Installs the main-thread SynchronizationContext so awaits in UI code resume on the main thread.</summary>
    /// <param name="onFinishLaunching">Called once on the UI thread after the run loop started; open the first window here.</param>
    /// <remarks>Blocks until the application quits, then shuts it down (OnQuit callbacks, windows closed, entities released) if
    /// <see cref="App.Quit"/> didn't already. An exception that escapes the platform run loop shuts the application down too and
    /// propagates from this call. The caller's SynchronizationContext is restored on return.</remarks>
    /// <example>
    /// Opens one window whose root view is a <c>CounterView</c> (see <see cref="IRender{T}"/>). <c>platform</c> is the host's
    /// platform: <c>new MacPlatform()</c>, <c>new WindowsPlatform()</c> or <c>new LinuxPlatform()</c>.
    /// <code>
    /// Application.New(platform).Run(cx =&gt;
    /// {
    ///     cx.OpenWindow(
    ///         new WindowOptions { Title = "Counter", Bounds = new Bounds(200, 200, 360, 240) },
    ///         (window, cx) =&gt; cx.New(() =&gt; new CounterView()));
    ///     cx.Activate(true);
    /// });
    /// </code>
    /// </example>
    public void Run(Action<App> onFinishLaunching)
    {
        var callerContext = SynchronizationContext.Current;
        try
        {
            _core.Platform.OnQuit(_core.Shutdown);
            _core.Platform.Run(() =>
            {
                SynchronizationContext.SetSynchronizationContext(_core.SyncContext);
                // Some platforms report displays only once their run loop started (GPUI: Application::run calls displays_changed first).
                _core.Batch(_core.DisplaysChanged);
                _core.Batch(() => onFinishLaunching(_core.Root));
            });
            _core.Shutdown();
        }
        catch
        {
            try { _core.Shutdown(); } catch { }
            throw;
        }
        finally { SynchronizationContext.SetSynchronizationContext(callerContext); }
    }
}
