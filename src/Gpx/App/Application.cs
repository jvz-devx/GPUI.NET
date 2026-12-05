// Application entry point (GPUI: Application / gpui_platform::application()).
namespace Gpx;

/// <summary>
/// Creates the app over a platform and runs its event loop: <c>Application.New(platform).Run(cx =&gt; { ... })</c>.
/// On macOS use <c>MacPlatform.Application()</c> (Gpx.Platform.Mac).
/// </summary>
public sealed class Application
{
    readonly AppCore _core;
    Application(IPlatform platform) { _core = new AppCore(platform); }

    public static Application New(IPlatform platform) => new(platform);

    /// <summary>The application context (available before Run, e.g. for tests).</summary>
    public App App => _core.Root;

    /// <summary>Called when the app is re-activated with no windows open (macOS Dock click).</summary>
    public Application OnReopen(Action<App> f)
    {
        _core.Platform.OnReopen(() => _core.Batch(() => f(_core.Root)));
        return this;
    }

    /// <summary>Starts the platform run loop and calls onFinishLaunching on the main thread. Returns after quit.
    /// Installs the main-thread SynchronizationContext so awaits in UI code resume on the main thread.</summary>
    public void Run(Action<App> onFinishLaunching)
    {
        _core.Platform.OnQuit(() => _core.Shutdown());
        _core.Platform.Run(() =>
        {
            SynchronizationContext.SetSynchronizationContext(_core.SyncContext);
            _core.Batch(() => onFinishLaunching(_core.Root));
        });
        _core.Shutdown();
    }
}
