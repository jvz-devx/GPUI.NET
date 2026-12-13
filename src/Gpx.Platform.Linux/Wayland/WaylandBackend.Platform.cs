using Gpx.Platform.Linux.Wayland.Core;

namespace Gpx.Platform.Linux.Wayland;

internal sealed partial class WaylandBackend : ILinuxBackend
{
    internal WaylandBackend(LinuxPlatform platform, WaylandConnection? connection)
        : this(platform, connection ?? Connect(), platform.ReportDisplayChanges, platform.ReportKeyboardLayoutChange)
    {
        DisplayName = Environment.GetEnvironmentVariable("WAYLAND_DISPLAY") ?? "";
        ScaleFactor = Connection.Displays.Displays.FirstOrDefault()?.ScaleFactor ?? 1;
    }

    public string Name => "linux-wayland";
    public string DisplayName { get; } = "";
    public float ScaleFactor { get; }
    public string ScaleSource => "wl_output";
    public double FrameIntervalMs => 1000d / 60;
    public string PointerBackend => "wl_pointer";
    public string KeyboardBackend => "xkbcommon";
    public string InputMethod => Connection.Globals.HasTextInputV3 ? "zwp_text_input_v3" : "keymap";
    public KeyboardLayout KeyboardLayout => Seat.KeyboardLayout is { } name ? new(name, name) : new("", "");
    public IReadOnlyList<PlatformDisplay> Displays => Connection.Displays.Displays;
    public IPlatformWindow? LastOpenedPlatformWindow => LastOpened;
    public string PortalParentWindow => "";
    public XcursorSettings CursorSettings => XcursorTheme.Resolve(Environment.GetEnvironmentVariable, null, 0, 0);

    public void RunOnce(int maxWaitMs)
    {
        var dispatcher = _platform.EventDispatcher;
        dispatcher.Drain();
        if (_platform.IsQuitting) return;
        var events = Connection.PollOnce(maxWaitMs, dispatcher.WakeFd, Seat.RepeatTimerFd, dispatcher.TimerFd);
        if ((events & (WaylandPollEvents.Disconnected | WaylandPollEvents.Error)) != 0)
            throw new InvalidOperationException($"Wayland display disconnected: errno {Connection.GetError()}, protocol {Connection.GetProtocolError()}.");
        if ((events & WaylandPollEvents.RepeatTimer) != 0) Seat.OnRepeatTimerReady();
        dispatcher.Drain();
    }

    public IPlatformWindow OpenWindow(WindowOptions options) => Open(options);
    public void Activate() => LastOpened?.Activate();
    void ILinuxBackend.Hide() => Hide();
    public void WatchDisplays() { }
    public void SetCursorStyle(CursorStyle style) => Seat.SetCursorStyle(style);
    public string CursorSource(CursorStyle style) => Connection.Globals.HasCursorShape ? "wp_cursor_shape" : "wl_shm cursor theme";
    public string? ReadClipboardText() => ReadFromClipboard()?.CombinedString()?.Text;
    public void WriteClipboardText(string text) => Seat.Clipboard?.Write(ClipboardItem.FromString(text));
    public string? ReadPrimaryText() => ReadFromPrimary()?.CombinedString()?.Text;
    public void WritePrimaryText(string text) => Seat.Primary?.Write(ClipboardItem.FromString(text));
    public ClipboardItem? ReadFromClipboard() => Seat.Clipboard?.Read();
    public Task<ClipboardItem?> ReadFromClipboardAsync() => Seat.Clipboard?.ReadAsync() ?? Task.FromResult<ClipboardItem?>(null);
    public void WriteToClipboard(ClipboardItem item) => Seat.Clipboard?.Write(item);
    public ClipboardItem? ReadFromPrimary() => Seat.Primary?.Read();
    public void WriteToPrimary(ClipboardItem item) => Seat.Primary?.Write(item);

    public void OpenWithSystem(string path)
    {
        var pending = new TaskCompletionSource<Task<int?>>(TaskCreationOptions.RunContinuationsAsynchronously);
        _platform.LastOpenWithSystem = pending.Task.Unwrap();
        Activation.RequestTokenForExternalLaunch(token =>
            pending.SetResult(XdgOpen.Launch(path, null, _platform.OpenLauncher, DisplayName, token)));
    }

    public void OpenUrl(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out _)) throw new ArgumentException("Expected an absolute URL.", nameof(url));
        OpenWithSystem(url);
    }

    public void RevealPath(string path)
    {
        var full = Path.GetFullPath(path);
        OpenWithSystem(Directory.Exists(full) ? full : Path.GetDirectoryName(full) ?? full);
    }

    public void Shutdown(Action<IDisposable?> disposeSharedServices)
    {
        Dispose();
        disposeSharedServices(null);
        _platform.EventDispatcher.Dispose();
    }
}
