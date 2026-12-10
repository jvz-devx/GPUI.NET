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
