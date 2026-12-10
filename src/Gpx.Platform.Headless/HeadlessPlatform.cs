// Deterministic platform for tests (GPUI: TestPlatform / TestWindow). No OS windows; frames are pumped explicitly.
using System.Diagnostics;

namespace Gpx.Headless;

/// <summary>A platform with no OS: virtual clock, deterministic text metrics, in-memory windows and clipboard.</summary>
public sealed partial class HeadlessPlatform : IPlatformBackend
{
    static readonly TimeSpan BackgroundQuietPeriod = TimeSpan.FromMilliseconds(25);

    internal readonly Dictionary<List<HeadlessWindow>, HeadlessWindow> TabSelection = new(ReferenceEqualityComparer.Instance);
    readonly HeadlessDispatcher _dispatcher;
    readonly HeadlessTextSystem _textSystem = new();
    readonly List<Action> _onQuit = new(), _onReopen = new();
    readonly List<HeadlessWindow> _windows = new();
    int _quit; // 1 once Quit ran; set with Interlocked so concurrent Quit calls run the OnQuit callbacks once
    ClipboardItem? _clipboard, _findPasteboard, _primary;

    /// <summary>Creates the platform; new windows get the default size and scale unless WindowOptions says otherwise.
    /// A seed makes background-executor work run on the test thread in a seeded order (see HeadlessDispatcher).</summary>
    public HeadlessPlatform(Size? defaultWindowSize = null, float scaleFactor = 1, int? seed = null)
    {
        _dispatcher = new HeadlessDispatcher(seed);
        DefaultWindowSize = defaultWindowSize ?? new Size(800, 600);
        DefaultScaleFactor = scaleFactor;
        SimulatedDisplays = [new PlatformDisplay(1, true, new Bounds(Point.Zero, new Size(1920, 1080)),
            new Bounds(new Point(0, 25), new Size(1920, 1055)), scaleFactor, 60)];
    }

    // ---- system services (PARITY 3.3), simulated for tests
    readonly List<Action> _appearanceCallbacks = new(), _layoutCallbacks = new();
    /// <summary>Displays reported to the app, primary first. Default: one 1920x1080 display (25 px menu bar) at the platform scale, 60 Hz.</summary>
    internal List<PlatformDisplay> SimulatedDisplays { get; }
    /// <inheritdoc/>
    internal IReadOnlyList<PlatformDisplay> Displays => SimulatedDisplays;
    /// <inheritdoc/>
    internal WindowAppearance Appearance { get; private set; } = WindowAppearance.Light;
    /// <inheritdoc/>
    internal void OnAppearanceChange(Action callback) => _appearanceCallbacks.Add(callback);
    /// <summary>Simulates the system switching light/dark (call on the test thread).</summary>
    public void SimulateAppearanceChange(WindowAppearance appearance)
    {
        Appearance = appearance;
        foreach (var cb in _appearanceCallbacks.ToArray()) cb();
    }
    /// <summary>URLs passed to OpenUrl (nothing is opened).</summary>
    public IReadOnlyList<string> OpenedUrls => _openedUrls;
    readonly List<string> _openedUrls = new();
    /// <summary>Paths passed to RevealPath.</summary>
    public IReadOnlyList<string> RevealedPaths => _revealedPaths;
    readonly List<string> _revealedPaths = new();
    /// <inheritdoc/>
    internal void OpenUrl(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out _)) throw new ArgumentException($"'{url}' is not an absolute URL", nameof(url));
        _openedUrls.Add(url);
    }
    /// <inheritdoc/>
    internal void RevealPath(string path) => _revealedPaths.Add(path);
    /// <summary>Paths passed to OpenWithSystem (nothing is opened).</summary>
    public IReadOnlyList<string> OpenedWithSystem => _openedWithSystem;
    readonly List<string> _openedWithSystem = new();
    /// <inheritdoc/>
    internal void OpenWithSystem(string path) => _openedWithSystem.Add(path);

    // ---- display hot-plug (GPUI on_displays_changed). Callbacks run deferred on the main-thread queue, as the macOS screen
    // parameters notification and the Win32/X11 display messages arrive from the run loop, not inside the call that changed displays.
    readonly List<Action> _displayCallbacks = new();
    /// <inheritdoc/>
    internal void OnDisplaysChange(Action callback) => _displayCallbacks.Add(callback);
    /// <summary>Simulates the OS reporting a display change after SimulatedDisplays was edited directly; the callbacks are queued on
    /// the main-thread queue (run them with RunUntilParked).</summary>
    public void SimulateDisplaysChanged() { foreach (var cb in _displayCallbacks.ToArray()) _dispatcher.DispatchOnMainThread(cb); }
    /// <summary>Simulates connecting a display (appended to SimulatedDisplays). Throws when a display with its id is connected.</summary>
    public void SimulateDisplayAdded(PlatformDisplay display)
    {
        if (SimulatedDisplays.Exists(d => d.Id == display.Id)) throw new ArgumentException($"display {display.Id} is already connected", nameof(display));
        SimulatedDisplays.Add(display);
        SimulateDisplaysChanged();
    }
    /// <summary>Simulates disconnecting the display with id. Throws when no such display is connected.</summary>
    public void SimulateDisplayRemoved(uint id)
    {
        if (SimulatedDisplays.RemoveAll(d => d.Id == id) == 0) throw new ArgumentException($"no display {id} is connected", nameof(id));
        SimulateDisplaysChanged();
    }
    /// <summary>Simulates a connected display changing (resolution, arrangement, refresh rate): replaces the display with the same id.</summary>
    public void SimulateDisplayChanged(PlatformDisplay display)
    {
        int i = SimulatedDisplays.FindIndex(d => d.Id == display.Id);
        if (i < 0) throw new ArgumentException($"no display {display.Id} is connected", nameof(display));
        SimulatedDisplays[i] = display;
        SimulateDisplaysChanged();
    }
    /// <summary>Options of every open-panel request.</summary>
    public IReadOnlyList<PathPromptOptions> PathPrompts => _pathPrompts;
    readonly List<PathPromptOptions> _pathPrompts = new();
    /// <summary>Answers open-panel requests; null (or no responder) means the user cancelled.</summary>
    public Func<PathPromptOptions, IReadOnlyList<string>?>? PathPromptResponder { get; set; }
    /// <summary>Answers save-panel requests (directory, suggested name); null means cancelled.</summary>
    public Func<string, string?, string?>? NewPathPromptResponder { get; set; }
    /// <inheritdoc/>
    internal Task<IReadOnlyList<string>?> PromptForPaths(PathPromptOptions options)
    {
        _pathPrompts.Add(options);
        return Task.FromResult(PathPromptResponder?.Invoke(options));
    }
    /// <inheritdoc/>
    internal Task<string?> PromptForNewPath(string directory, string? suggestedName = null) => Task.FromResult(NewPathPromptResponder?.Invoke(directory, suggestedName));
    /// <inheritdoc/>
    internal KeyboardLayout KeyboardLayout { get; private set; } = new("com.gpx.headless.us", "U.S.");
    /// <inheritdoc/>
    internal void OnKeyboardLayoutChange(Action callback) => _layoutCallbacks.Add(callback);
    /// <summary>Simulates the user switching keyboard layouts.</summary>
    public void SimulateKeyboardLayoutChange(KeyboardLayout layout)
    {
        KeyboardLayout = layout;
        foreach (var cb in _layoutCallbacks.ToArray()) cb();
    }
    /// <inheritdoc/>
    internal bool ShouldAutoHideScrollbars { get; set; }
    /// <summary>Decodes PNG (8-bit gray/RGB/gray-alpha/RGBA, non-interlaced) with a small built-in decoder; other formats return null.
    /// Tests can replace it with <see cref="ImageDecoder"/>.</summary>
    internal DecodedImage? DecodeImage(ReadOnlySpan<byte> data) => ImageDecoder is { } d ? d(data.ToArray()) : HeadlessPng.Decode(data);
    /// <summary>Overrides DecodeImage (e.g. to return animated frames). Called on background threads.</summary>
    public Func<byte[], DecodedImage?>? ImageDecoder { get; set; }
    /// <summary>Headless has no SVG renderer: RasterizeSvg calls this (tests supply a fake), or returns null.</summary>
    public Func<byte[], IntSize, RgbaImage?>? SvgRasterizer { get; set; }
    /// <summary>SVG rasterizations requested (tests: one per distinct size).</summary>
    internal int SvgRasterizations { get; private set; }
    /// <inheritdoc/>
    internal RgbaImage? RasterizeSvg(ReadOnlySpan<byte> svg, IntSize size)
    {
        SvgRasterizations++;
        return SvgRasterizer?.Invoke(svg.ToArray(), size);
    }
    /// <summary>Dock menu last set by the app.</summary>
    public IReadOnlyList<PlatformMenuItem> DockMenu { get; private set; } = [];
    /// <inheritdoc/>
    internal void SetDockMenu(IReadOnlyList<PlatformMenuItem> items) => DockMenu = items;
    /// <inheritdoc/>
    internal Func<IAction, bool>? OnValidateMenuAction { get; set; }
    /// <summary>Asks the app whether a menu item for action is enabled, as a native menu does before it opens (true when nobody answers).</summary>
    public bool SimulateValidateMenuAction(IAction action) => OnValidateMenuAction?.Invoke(action) ?? true;

    /// <summary>Size of new windows without explicit bounds.</summary>
    internal Size DefaultWindowSize { get; set; }
    /// <summary>Scale factor of new windows.</summary>
    internal float DefaultScaleFactor { get; set; }
    /// <summary>The virtual-clock dispatcher.</summary>
    public HeadlessDispatcher HeadlessDispatcher => _dispatcher;
    /// <inheritdoc/>
    internal IPlatformDispatcher Dispatcher => _dispatcher;
    /// <inheritdoc/>
    internal IPlatformTextSystem TextSystem => _textSystem;
    /// <inheritdoc/>
    public string Name => "headless";
    /// <inheritdoc/>
    internal bool RequiresRecordingConsent => false;
    /// <inheritdoc/>
    internal bool UsesDesktopQuitPolicy => false;
    /// <inheritdoc/>
    internal bool ThrottlesFramesByDefault => false;
    /// <summary>Windows that are open.</summary>
    public IReadOnlyList<HeadlessWindow> OpenWindows => _windows;
    /// <summary>Menus last set by the app.</summary>
    public IReadOnlyList<PlatformMenu> Menus { get; private set; } = [];
    /// <summary>Cursor style last set by the app.</summary>
    public CursorStyle CursorStyle { get; private set; }
    /// <summary>True after Quit.</summary>
    public bool IsQuit => Volatile.Read(ref _quit) != 0;
    /// <summary>Number of Activate calls.</summary>
    internal int ActivateCount { get; private set; }

    /// <summary>Runs onFinishLaunching, then processes queued work and frame requests until Quit. When idle, the virtual
    /// clock jumps to the next timer; with nothing left to do it blocks until work is dispatched from another thread.</summary>
    internal void Run(Action onFinishLaunching)
    {
        try
        {
            onFinishLaunching();
            while (!IsQuit)
            {
                if (RunUntilParked() > 0) continue;
                if (IsQuit) break;
                if (_dispatcher.AdvanceToNextTimer()) continue;
                // Nothing queued, no timer, no frame: block until another thread dispatches. Every input to this loop from
                // another thread (DispatchOnMainThread, DispatchAfter, DispatchBackground, Quit) releases the dispatcher's
                // semaphore after publishing its work, and a release that lands before this wait is kept, so no wakeup is lost.
                // Frame requests come only from the main thread, which is here. No timeout, so an idle app does not wake up.
                _dispatcher.Wait(Timeout.InfiniteTimeSpan);
            }
        }
        catch
        {
            try { Quit(); } catch { }
            throw;
        }
    }

    /// <summary>Runs queued work and pending frames until idle. With this app's background executor, waits up to 5 s for
    /// runnable background work and its dispatcher handoff. Pending work may resume outside the executor's synchronization
    /// context, so the pump waits for a short quiet period before treating the remaining tasks as suspended.
    /// Returns the number of work items/frames processed.</summary>
    public int RunUntilParked(BackgroundExecutor? background = null)
        => RunUntilParked(background, processFrames: true);

    internal int RunUntilParked(BackgroundExecutor? background, bool processFrames)
    {
        int total = 0;
        var started = Stopwatch.GetTimestamp();
        long lastActivity = -1;
        long quietStart = started;
        while (true)
        {
            int n = _dispatcher.RunQueued();
            // A frame may open or close windows, so several are walked as a snapshot. One window needs none.
            if (processFrames)
            {
                if (_windows.Count == 1) n += _windows[0].ProcessFrameRequest();
                else foreach (var w in _windows.ToArray()) n += w.ProcessFrameRequest();
            }
            total += n;
            if (n > 0) continue;
            bool hasRunnableWork = background is { HasRunnableWork: true };
            long activity = background?.Activity ?? 0;
            if (_dispatcher.QueuedCount > 0 || _dispatcher.BackgroundQueuedCount > 0) continue;
            var remaining = TimeSpan.FromSeconds(5) - Stopwatch.GetElapsedTime(started);
            if (remaining <= TimeSpan.Zero) break;
            if (!hasRunnableWork)
            {
                if (background is not { PendingCount: > 0 })
                {
                    if (background is not null && (background.HasRunnableWork || activity != background.Activity)) continue;
                    break;
                }
                if (activity != lastActivity)
                {
                    lastActivity = activity;
                    quietStart = Stopwatch.GetTimestamp();
                }
                var untilQuiet = BackgroundQuietPeriod - Stopwatch.GetElapsedTime(quietStart);
                if (untilQuiet <= TimeSpan.Zero)
                {
                    if (background.HasRunnableWork || activity != background.Activity) continue;
                    break;
                }
                if (untilQuiet < remaining) remaining = untilQuiet;
            }
            _dispatcher.Wait(remaining);
        }
        return total;
    }

    /// <inheritdoc/>
    /// <remarks>Only the first call runs the OnQuit callbacks, on the calling thread. An idle <see cref="Run"/> is woken as soon as
    /// the flag is set, so when Quit comes from another thread Run can return while the callbacks are still running.</remarks>
    internal void Quit()
    {
        if (Interlocked.Exchange(ref _quit, 1) != 0) return;
        _dispatcher.Wake();
        var errors = new CallbackErrors();
        foreach (var cb in _onQuit.ToArray()) errors.Run(cb);
        _dispatcher.DispatchOnMainThread(() => { });
        errors.ThrowPrimary();
    }
    /// <inheritdoc/>
    internal void Activate(bool ignoringOtherApps) => ActivateCount++;
    /// <inheritdoc/>
    internal void Hide() { }

    /// <inheritdoc/>
    internal IPlatformWindow OpenWindow(WindowOptions options)
    {
        // As upstream on every platform without a native implementation (macOS included).
        if (options.Kind == WindowKind.AnchoredPopup) throw new PopupNotSupportedException();
        var size = options.Bounds?.Size ?? DefaultWindowSize;
        if (options.MinSize is { } min) size = new Size(Math.Max(size.Width, min.Width), Math.Max(size.Height, min.Height));
        var display = options.DisplayId is { } did ? SimulatedDisplays.Find(d => d.Id == did) : null;
        var origin = options.Bounds?.Origin
            ?? (display is { } dd ? new Point(dd.VisibleBounds.Left + (dd.VisibleBounds.Width - size.Width) / 2, dd.VisibleBounds.Top + (dd.VisibleBounds.Height - size.Height) / 2) : Point.Zero);
        var w = new HeadlessWindow(this, options, size, DefaultScaleFactor);
        w.ApplyStartState(origin, display ?? FindDisplayAt(new Bounds(origin, size).Center));
        if (options.Focus) foreach (var o in _windows.ToArray()) o.SimulateActivation(false);
        _windows.Add(w);
        return w;
    }
    internal void RemoveWindow(HeadlessWindow w) => _windows.Remove(w);
    PlatformDisplay? FindDisplayAt(Point p)
    {
        foreach (var d in SimulatedDisplays) if (d.Bounds.Contains(p)) return d;
        return SimulatedDisplays.Count > 0 ? SimulatedDisplays[0] : null;
    }

    /// <inheritdoc/>
    internal void OnQuit(Action callback) => _onQuit.Add(callback);
    /// <inheritdoc/>
    internal void OnReopen(Action callback) => _onReopen.Add(callback);
    /// <summary>Simulates a Dock click with no windows open.</summary>
    public void SimulateReopen() { foreach (var cb in _onReopen.ToArray()) cb(); }
    /// <inheritdoc/>
    internal void SetMenus(IReadOnlyList<PlatformMenu> menus) => Menus = menus;
    /// <inheritdoc/>
    internal Action<IAction>? OnMenuAction { get; set; }
    /// <summary>Simulates choosing a menu item.</summary>
    public void SimulateMenuAction(IAction action) => OnMenuAction?.Invoke(action);
    /// <inheritdoc/>
    internal string? ReadClipboardText() => TextOf(_clipboard);
    /// <inheritdoc/>
    internal void WriteClipboardText(string text) => _clipboard = ClipboardItem.FromString(text);

    // ---- SS6 clipboard parity: items are stored as written, like upstream's TestPlatform (no conversion, nothing lost).
    // An item with no entries clears the slot, as the real platforms do.
    static string? TextOf(ClipboardItem? item) => item is null ? null : item.Entries is [ClipboardString s] ? s.Text : item.Text;
    static ClipboardItem? Stored(ClipboardItem item) { ArgumentNullException.ThrowIfNull(item); return item.Entries.Count == 0 ? null : item; }
    /// <inheritdoc/>
    internal ClipboardItem? ReadFromClipboard() => _clipboard;
    /// <inheritdoc/>
    internal void WriteToClipboard(ClipboardItem item) => _clipboard = Stored(item);
    /// <summary>When set, <see cref="ReadFromClipboardAsync"/> fails with this error (simulates a permission-gated clipboard, GPUI web).</summary>
    public ClipboardReadException? SimulatedClipboardReadError { get; set; }
    /// <summary>When set, <see cref="ReadFromClipboardAsync"/> completes only after this many virtual-clock milliseconds (simulates an
    /// asynchronous clipboard); null completes at once.</summary>
    public int? SimulatedClipboardReadDelayMs { get; set; }
    /// <inheritdoc/>
    internal Task<ClipboardItem?> ReadFromClipboardAsync()
    {
        if (SimulatedClipboardReadDelayMs is not { } ms)
            return SimulatedClipboardReadError is { } e0 ? Task.FromException<ClipboardItem?>(e0) : Task.FromResult(_clipboard);
        var tcs = new TaskCompletionSource<ClipboardItem?>(TaskCreationOptions.RunContinuationsAsynchronously);
        _dispatcher.DispatchAfter(TimeSpan.FromMilliseconds(ms), () =>
        {
            if (SimulatedClipboardReadError is { } e) tcs.TrySetException(e); else tcs.TrySetResult(_clipboard);
        });
        return tcs.Task;
    }
    /// <inheritdoc/>
    internal ClipboardItem? ReadFromFindPasteboard() => _findPasteboard;
    /// <inheritdoc/>
    internal void WriteToFindPasteboard(ClipboardItem item) => _findPasteboard = Stored(item);
    /// <inheritdoc/>
    internal string? ReadPrimaryText() => TextOf(_primary);
    /// <inheritdoc/>
    internal void WritePrimaryText(string text) => _primary = ClipboardItem.FromString(text);
    /// <inheritdoc/>
    internal ClipboardItem? ReadFromPrimary() => _primary;
    /// <inheritdoc/>
    internal void WriteToPrimary(ClipboardItem item) => _primary = Stored(item);

    // ---- power and thermal state, simulated. Callbacks run deferred on the main-thread queue, as upstream defers the
    // NSProcessInfo notification (it may arrive on any thread and must not re-enter the app synchronously).
    readonly List<Action> _thermalCallbacks = new(), _powerCallbacks = new();
    /// <inheritdoc/>
    internal ThermalState ThermalState { get; private set; } = ThermalState.Nominal;
    /// <inheritdoc/>
    internal PowerMode PowerMode { get; private set; } = PowerMode.Unknown;
    /// <inheritdoc/>
    internal void OnThermalStateChange(Action callback) => _thermalCallbacks.Add(callback);
    /// <inheritdoc/>
    internal void OnPowerModeChange(Action callback) => _powerCallbacks.Add(callback);
    /// <summary>Simulates the OS reporting a thermal-state change: sets ThermalState now, queues the callbacks on the main-thread queue
    /// (run them with RunUntilParked). Every report notifies, also an unchanged state, like the macOS notification.</summary>
    public void SimulateThermalStateChange(ThermalState state)
    {
        ThermalState = state;
        foreach (var cb in _thermalCallbacks.ToArray()) _dispatcher.DispatchOnMainThread(cb);
    }
    /// <summary>Simulates the OS reporting a power-mode change (e.g. Low Power Mode on/off); callbacks are queued like
    /// <see cref="SimulateThermalStateChange"/>.</summary>
    public void SimulatePowerModeChange(PowerMode mode)
    {
        PowerMode = mode;
        foreach (var cb in _powerCallbacks.ToArray()) _dispatcher.DispatchOnMainThread(cb);
    }
    /// <inheritdoc/>
    internal void SetCursorStyle(CursorStyle style) => CursorStyle = style;
}

/// <summary>Headless window: records requested frames and the scenes drawn.</summary>
public sealed partial class HeadlessWindow : IPlatformWindow, ISurfaceHost, INativeSurfaceHost
{
    readonly HeadlessPlatform _platform;
    bool _frameRequested, _closed;

    internal HeadlessWindow(HeadlessPlatform platform, WindowOptions options, Size size, float scale)
    {
        _platform = platform; Options = options; ContentSize = size; ScaleFactor = scale; Title = options.Title;
        IsActive = options.Focus;
        _origin = options.Bounds?.Origin ?? Point.Zero;
        BackgroundAppearance = options.WindowBackground;
    }

    Point _origin;
    /// <inheritdoc/>
    internal Bounds ScreenBounds => new(_origin, ContentSize);
    /// <inheritdoc/>
    internal void SetScreenPosition(Point origin) => SimulateMove(origin);
    /// <summary>Simulates the user (or the OS) moving the window: updates ScreenBounds and fires OnMoved when the origin changed.</summary>
    public void SimulateMove(Point origin)
    {
        if (origin == _origin) return;
        _origin = origin;
        OnMoved?.Invoke();
    }
    /// <inheritdoc/>
    internal bool IsMaximized => IsZoomed;
    /// <inheritdoc/>
    internal uint DisplayId
    {
        get
        {
            var c = ScreenBounds.Center;
            foreach (var d in _platform.SimulatedDisplays) if (d.Bounds.Contains(c)) return d.Id;
            return _platform.SimulatedDisplays.Count > 0 ? _platform.SimulatedDisplays[0].Id : 0;
        }
    }
    /// <inheritdoc/>
    internal WindowAppearance Appearance => _platform.Appearance;
    /// <summary>Background appearance: WindowOptions.WindowBackground, then the last SetBackgroundAppearance.</summary>
    public WindowBackgroundAppearance BackgroundAppearance { get; private set; }
    /// <inheritdoc/>
    internal void SetBackgroundAppearance(WindowBackgroundAppearance appearance) => BackgroundAppearance = appearance;
    /// <summary>Number of StartWindowMove calls.</summary>
    public int WindowMoveRequests { get; private set; }
    /// <inheritdoc/>
    internal void StartWindowMove() => WindowMoveRequests++;
    /// <inheritdoc/>
    internal bool IsEdited { get; private set; }
    /// <inheritdoc/>
    internal void SetEdited(bool edited) => IsEdited = edited;

    /// <summary>Options the window was opened with.</summary>
    public WindowOptions Options { get; }
    Bounds _restore;
    /// <summary>Bounds to return to from maximized/fullscreen: the bounds before Zoom/ToggleFullscreen (or WindowOptions.Bounds when it
    /// opened that way); the current screen bounds while windowed.</summary>
    internal Bounds RestoreBounds => IsZoomed || IsFullscreen ? _restore : ScreenBounds;
    /// <summary>Number of PlaySystemBell calls.</summary>
    public int SystemBells { get; private set; }
    /// <inheritdoc/>
    internal void PlaySystemBell() => SystemBells++;
    /// <summary>Answers native prompts (level, message, detail, answers → Task with the picked index). Null (the default) means
    /// the platform has no native prompt, so Window.Prompt draws its in-window prompt.</summary>
    public Func<PromptLevel, string, string?, IReadOnlyList<PromptButton>, Task<int>?>? PromptResponder { get; set; }
    /// <summary>Native prompts shown so far (only recorded while PromptResponder is set).</summary>
    internal List<(PromptLevel Level, string Message, string? Detail, PromptButton[] Answers)> NativePrompts { get; } = new();
    /// <inheritdoc/>
    internal Task<int>? Prompt(PromptLevel level, string message, string? detail, IReadOnlyList<PromptButton> answers)
    {
        if (PromptResponder is not { } respond) return null;
        NativePrompts.Add((level, message, detail, answers.ToArray()));
        return respond(level, message, detail, answers);
    }

    // WindowOptions.StartState / DisplayId: windowed at origin, or maximized to the display's visible area, or fullscreen on it.
    internal void ApplyStartState(Point origin, PlatformDisplay? display)
    {
        _origin = origin;
        _restore = new Bounds(origin, ContentSize);
        if (display is null || Options.StartState == WindowStartState.Windowed) return;
        var target = Options.StartState == WindowStartState.Fullscreen ? display.Bounds : display.VisibleBounds;
        _origin = target.Origin; ContentSize = target.Size;
        if (Options.StartState == WindowStartState.Fullscreen) IsFullscreen = true; else IsZoomed = true;
    }
    /// <inheritdoc/>
    internal string Title { get; private set; }

    // Window chrome simulates macOS behavior so core code paths are testable headless.
    /// <inheritdoc/>
    internal bool IsResizable => Options.Resizable;
    /// <inheritdoc/>
    internal bool IsMinimizable => Options.Minimizable;
    /// <inheritdoc/>
    internal string? DocumentPath { get; private set; }
    /// <inheritdoc/>
    internal void SetDocumentPath(string? path) => DocumentPath = string.IsNullOrEmpty(path) ? null : path;
    /// <summary>The simulated system setting TitlebarDoubleClick follows (macOS "AppleActionOnDoubleClick": "Maximize" (default),
    /// "Fill", "Minimize" or "None").</summary>
    public string TitlebarDoubleClickAction { get; set; } = "Maximize";
    /// <summary>Number of TitlebarDoubleClick calls.</summary>
    public int TitlebarDoubleClicks { get; private set; }
    /// <inheritdoc/>
    internal void TitlebarDoubleClick(bool resizable, bool minimizable)
    {
        TitlebarDoubleClicks++;
        switch (TitlebarDoubleClickAction)
        {
            case "None": break;
            case "Minimize": if (minimizable) Minimize(); break;
            default: if (resizable) Zoom(); break;   // Maximize, Fill and unknown values zoom, as on macOS
        }
    }
    /// <summary>Last SetTrafficLightPosition value, or WindowOptions.Titlebar's position.</summary>
    public Point? TrafficLightPosition => _traffic ?? Options.Titlebar?.TrafficLightPosition;
    Point? _traffic;
    /// <inheritdoc/>
    internal void SetTrafficLightPosition(Point position) => _traffic = position;
    /// <summary>Last SetNativeTitlebarVisible value (default true).</summary>
    public bool NativeTitlebarVisible { get; private set; } = true;
    /// <inheritdoc/>
    internal void SetNativeTitlebarVisible(bool visible) => NativeTitlebarVisible = visible;
    WindowDecorations? _requestedDecorations;
    /// <inheritdoc/>
    internal Decorations Decorations => (_requestedDecorations ?? Options.Decorations) == WindowDecorations.Client ? Decorations.Client() : Decorations.Server;
    /// <inheritdoc/>
    internal void RequestDecorations(WindowDecorations decorations) => _requestedDecorations = decorations;
    /// <summary>Number of RequestAttention calls made while the window was not active (active windows ignore it, as on macOS).</summary>
    public int AttentionRequests { get; private set; }
    /// <inheritdoc/>
    internal void RequestAttention() { if (!IsActive) AttentionRequests++; }
    /// <inheritdoc/>
    internal WindowVisibility Visibility { get; private set; } = WindowVisibility.Visible;
    /// <inheritdoc/>
    internal Action<WindowVisibility>? OnVisibilityChange { get; set; }
    /// <summary>Simulates the OS covering/uncovering the window: updates Visibility and calls OnVisibilityChange when it changed.</summary>
    public void SimulateVisibility(WindowVisibility visibility)
    {
        if (visibility == Visibility) return;
        Visibility = visibility;
        OnVisibilityChange?.Invoke(visibility);
    }
    List<HeadlessWindow>? _tabGroup;
    string? _tabbingId;
    bool _tabbingSet;
    /// <inheritdoc/>
    internal string? TabbingIdentifier => _tabbingSet ? _tabbingId : Options.TabbingIdentifier;
    /// <inheritdoc/>
    internal void SetTabbingIdentifier(string? identifier) { _tabbingSet = true; _tabbingId = identifier; }
    /// <inheritdoc/>
    internal IReadOnlyList<IPlatformWindow>? TabbedWindows => _tabGroup is { Count: > 1 } g ? g.ToArray() : null;   // AppKit: nil when not tabbed
    /// <inheritdoc/>
    internal bool TabBarVisible => _tabBarShown ?? _tabGroup is { Count: > 1 };
    bool? _tabBarShown;   // Set by a ToggleTabBar action; AppKit retains the toggled state.
    /// <inheritdoc/>
    internal void MergeAllWindows()
    {
        if (TabbingIdentifier is not { } id) return;
        var group = _tabGroup ??= [this];
        foreach (var o in _platform.OpenWindows)
        {
            if (o == this || o.TabbingIdentifier != id || group.Contains(o)) continue;
            o._tabGroup?.Remove(o);
            o._tabGroup = group;
            group.Add(o);
        }
    }
    /// <inheritdoc/>
    internal void MoveTabToNewWindow()
    {
        if (_tabGroup is not { } g) return;
        g.Remove(this);
        _tabGroup = null;
    }
    // Native tab actions from the system Window menu (GPUI on_move_tab_to_new_window, on_merge_all_windows,
    // on_select_next_tab, on_select_previous_tab, on_toggle_tab_bar).
    /// <inheritdoc/>
    internal Action<SystemWindowTabAction>? OnSystemWindowTabAction { get; set; }
    /// <summary>The selected tab of this window's tab group (AppKit: tabGroup.selectedWindow); this window when it is not tabbed.</summary>
    public HeadlessWindow SelectedTab => _tabGroup is { Count: > 1 } g && _platform.TabSelection.TryGetValue(g, out var s) && g.Contains(s) ? s : this;
    /// <summary>Simulates the user choosing a native tab item in the Window menu (or its shortcut) on this window: does what AppKit does
    /// (move the tab out, merge, select the next/previous tab with wrap-around, toggle the tab bar), then calls OnSystemWindowTabAction.</summary>
    public void SimulateSystemWindowTabAction(SystemWindowTabAction action)
    {
        switch (action)
        {
            case SystemWindowTabAction.MoveTabToNewWindow: MoveTabToNewWindow(); break;
            case SystemWindowTabAction.MergeAllWindows:
                MergeAllWindows();
                if (_tabGroup is { } merged) _platform.TabSelection[merged] = this;
                break;
            case SystemWindowTabAction.SelectNextTab or SystemWindowTabAction.SelectPreviousTab when _tabGroup is { Count: > 1 } g:
                int i = g.IndexOf(SelectedTab), n = g.Count;
                _platform.TabSelection[g] = g[(i + (action == SystemWindowTabAction.SelectNextTab ? 1 : n - 1)) % n];
                break;
            case SystemWindowTabAction.ToggleTabBar: _tabBarShown = !TabBarVisible; break;
        }
        OnSystemWindowTabAction?.Invoke(action);
    }
    /// <summary>Number of ToggleWindowTabOverview calls.</summary>
    public int TabOverviewToggles { get; private set; }
    /// <inheritdoc/>
    internal void ToggleWindowTabOverview() => TabOverviewToggles++;
    /// <inheritdoc/>
    internal byte[]? NativeWindowState() =>
        IsFullscreen ? null : System.Text.Encoding.UTF8.GetBytes(FormattableString.Invariant($"gpx-headless-1;{_origin.X};{_origin.Y};{ContentSize.Width};{ContentSize.Height};{(IsZoomed ? 1 : 0)}"));
    /// <inheritdoc/>
    internal void RestoreNativeWindowState(ReadOnlySpan<byte> state)
    {
        var parts = System.Text.Encoding.UTF8.GetString(state).Split(';');
        if (parts.Length != 6 || parts[0] != "gpx-headless-1") return;
        static float F(string s) => float.Parse(s, System.Globalization.CultureInfo.InvariantCulture);
        try
        {
            var size = new Size(F(parts[3]), F(parts[4]));
            if (size != ContentSize) SimulateResize(size, ScaleFactor);
            SimulateMove(new Point(F(parts[1]), F(parts[2])));
            if ((parts[5] == "1") != IsZoomed) Zoom();
        }
        catch (FormatException) { }
    }
    /// <inheritdoc/>
    internal Size ContentSize { get; private set; }
    /// <inheritdoc/>
    internal float ScaleFactor { get; private set; }
    /// <inheritdoc/>
    internal Point MousePosition { get; private set; }
    /// <inheritdoc/>
    internal Modifiers Modifiers { get; private set; }
    /// <inheritdoc/>
    internal bool IsActive { get; private set; }
    /// <inheritdoc/>
    internal string RendererName => "headless";
    /// <summary>True after Close.</summary>
    public bool IsClosed => _closed;
    /// <summary>True after Dispose.</summary>
    public bool IsDisposed { get; private set; }
    /// <summary>Copy of the last scene handed to Draw (device px). A copy that was read is left as it is: later frames go to a new one.</summary>
    public Scene? LastScene
    {
        get
        {
            // The caller may keep the copy, so the next Draw fills a new one instead of this one.
            lock (_surfaceGate) { _presentedShared = _presented is not null; return _presented; }
        }
    }
    Scene? _presented;        // the window's copy of the last frame; holds that frame's atlas tiles until the next Draw
    bool _presentedShared;    // LastScene handed _presented out
    /// <summary>Number of Draw calls (frames presented).</summary>
    public int DrawCount { get; private set; }
    /// <summary>Number of RequestFrame calls.</summary>
    public int RequestFrameCount { get; private set; }
    /// <summary>True while a frame request is pending.</summary>
    public bool FrameRequested => _frameRequested;
    /// <inheritdoc/>
    internal IPlatformInputHandler? InputHandler { get; private set; }
    /// <summary>The window atlas.</summary>
    internal HeadlessAtlas Atlas { get; } = new();
    /// <inheritdoc/>
    internal IPlatformAtlas SpriteAtlas => Atlas;

    /// <inheritdoc/>
    internal void SetTitle(string title) => Title = title;
    /// <summary>Activates this window and deactivates the others (like the OS key-window change).</summary>
    internal void Activate()
    {
        IsMinimized = false;
        foreach (var o in _platform.OpenWindows.ToArray()) if (o != this) o.SimulateActivation(false);
        SimulateActivation(true);
    }
    /// <summary>True after Minimize until the window is activated again.</summary>
    internal bool IsMinimized { get; private set; }
    /// <summary>Toggled by Zoom.</summary>
    public bool IsZoomed { get; private set; }
    /// <inheritdoc/>
    internal bool IsFullscreen { get; private set; }
    /// <inheritdoc/>
    internal void Minimize() { IsMinimized = true; SimulateActivation(false); }
    /// <inheritdoc/>
    internal void Zoom() { if (!IsZoomed && !IsFullscreen) _restore = ScreenBounds; IsZoomed = !IsZoomed; }
    /// <inheritdoc/>
    internal void ToggleFullscreen() { if (!IsZoomed && !IsFullscreen) _restore = ScreenBounds; IsFullscreen = !IsFullscreen; }
    /// <summary>Resizes, clamped to WindowOptions.MinSize like the OS does.</summary>
    internal void Resize(Size contentSize)
    {
        if (Options.MinSize is { } min) contentSize = new Size(Math.Max(contentSize.Width, min.Width), Math.Max(contentSize.Height, min.Height));
        SimulateResize(contentSize, ScaleFactor);
    }
    /// <inheritdoc/>
    internal void Close()
    {
        if (_closed) return;
        _closed = true;
        _tabGroup?.Remove(this); _tabGroup = null;
        _platform.RemoveWindow(this);
        OnClose?.Invoke();
    }
    /// <inheritdoc/>
    internal void RequestFrame() { _frameRequested = true; RequestFrameCount++; }
    /// <summary>Virtual display refresh interval for animation frames (default 1/60 s).</summary>
    public TimeSpan FrameInterval { get; set; } = TimeSpan.FromTicks(TimeSpan.TicksPerSecond / 60);
    /// <summary>Number of RequestAnimationFrame calls.</summary>
    public int AnimationFrameRequests { get; private set; }
    bool _animationTimerArmed;
    /// <summary>Like a display link: the frame comes one <see cref="FrameInterval"/> of virtual time later, so a running
    /// animation advances only when the test advances the clock (RunUntilParked never spins on it).</summary>
    internal void RequestAnimationFrame()
    {
        AnimationFrameRequests++;
        if (_animationTimerArmed) return;
        _animationTimerArmed = true;
        _platform.HeadlessDispatcher.DispatchAfter(FrameInterval, () => { _animationTimerArmed = false; if (!_closed) RequestFrame(); });
    }
    /// <inheritdoc/>
    internal void Draw(Scene scene)
    {
        lock (_surfaceGate)
        {
            // A copy nobody read is refilled in place, so frames in a row allocate nothing. One that was read stays as it is.
            if (_presented is null || _presentedShared) { _presented = new Scene(); _presentedShared = false; }
            CopyScene(scene, _presented);
        }
        DrawCount++;
    }

    // Copies the lists through their public members, then the order counter and batch-coalescing state, so the copy (and a Clone
    // of it) batches like the scene it copies. Each primitive keeps its Order.
    static void CopyScene(Scene from, Scene to)
    {
        to.ScaleFactor = from.ScaleFactor; to.ViewportSize = from.ViewportSize; to.ClearColor = from.ClearColor;
        Copy(from.Shadows, to.Shadows); Copy(from.Quads, to.Quads); Copy(from.Underlines, to.Underlines);
        Copy(from.MonochromeSprites, to.MonochromeSprites); Copy(from.PolychromeSprites, to.PolychromeSprites);
        Copy(from.Surfaces, to.Surfaces); Copy(from.Paths, to.Paths); Copy(from.PathVertices, to.PathVertices);
        Copy(from.InsetShadows, to.InsetShadows);
        to.CopyBatchStateFrom(from);

        static void Copy<T>(PrimitiveList<T> from, PrimitiveList<T> to) where T : struct
        {
            var items = from.AsSpan();
            if (to.Count > items.Length) to.Clear();   // a list gets shorter only by clearing
            int kept = to.Count;
            items[..kept].CopyTo(to.AsWritableSpan());
            for (int i = kept; i < items.Length; i++) to.Add(in items[i]);
        }
    }
    /// <inheritdoc/>
    internal void SetInputHandler(IPlatformInputHandler? handler) => InputHandler = handler;
    /// <summary>Rasterizes the last drawn scene, or null before the first frame.</summary>
    internal RgbaImage? CaptureFrame() { lock (_surfaceGate) return _presented is null ? null : SoftwareRaster.Render(_presented, Atlas, _surfaces); }

    // ---- ISurfaceHost (DX13): keeps a copy of the latest upload per surface for the software raster ----
    readonly Dictionary<SurfaceId, SoftwareRaster.SurfaceImage> _surfaces = new();
    readonly Dictionary<SurfaceId, HeadlessNativeTarget> _targets = new();
    internal readonly object _surfaceGate = new(); // native presents arrive from producer threads
    /// <summary>Set false to simulate a renderer without surface support.</summary>
    public bool SupportsSurfaces { get; set; } = true;
    /// <inheritdoc/>
    internal ISurfaceHost? SurfaceHost => SupportsSurfaces ? this : null;
    /// <summary>Uploads received (tests: count frames handed to the "renderer").</summary>
    public int SurfaceUploads { get; private set; }
    /// <summary>Surfaces currently held.</summary>
    internal IReadOnlyDictionary<SurfaceId, SoftwareRaster.SurfaceImage> Surfaces => _surfaces;
    /// <inheritdoc/>
    void ISurfaceHost.UploadSurface(SurfaceId id, ulong generation, IntSize size, ReadOnlySpan<byte> rgba) => UploadSurface(id, generation, size, rgba);
    /// <inheritdoc/>
    void ISurfaceHost.DestroySurface(SurfaceId id) => DestroySurface(id);
    /// <inheritdoc/>
    INativeSurfaceTarget? INativeSurfaceHost.CreateNativeTarget(SurfaceId id, IntSize size) => CreateNativeTarget(id, size);

    /// <summary>Stores a CPU surface frame (ISurfaceHost); generations must increase.</summary>
    internal void UploadSurface(SurfaceId id, ulong generation, IntSize size, ReadOnlySpan<byte> rgba)
    {
        lock (_surfaceGate)
        {
            if (_surfaces.TryGetValue(id, out var old) && old.Generation >= generation)
                throw new InvalidOperationException($"surface {id.Value}: generation {generation} uploaded after {old.Generation} (generations must increase)");
            _surfaces[id] = new SoftwareRaster.SurfaceImage(generation, size, rgba.ToArray());
            SurfaceUploads++;
        }
    }
    /// <summary>Drops a surface and invalidates its native target (ISurfaceHost).</summary>
    internal void DestroySurface(SurfaceId id)
    {
        lock (_surfaceGate)
        {
            _surfaces.Remove(id);
            if (_targets.Remove(id, out var t)) t.Invalidate();
        }
    }

    /// <summary>Set false to simulate a renderer that has CPU surfaces but no GPU targets (DX13 phase 2).</summary>
    public bool SupportsNativeSurfaces { get; set; } = true;
    /// <summary>GPU-target presents received (tests).</summary>
    public int NativePresents { get; private set; }
    /// <summary>Native targets currently valid, by surface.</summary>
    public int NativeTargetCount { get { lock (_surfaceGate) return _targets.Count; } }
    /// <summary>Creates a CPU-backed native target for id, invalidating an earlier one (INativeSurfaceHost).</summary>
    internal INativeSurfaceTarget? CreateNativeTarget(SurfaceId id, IntSize size)
    {
        if (!SupportsNativeSurfaces || IsDisposed || size.Width <= 0 || size.Height <= 0) return null;
        lock (_surfaceGate)
        {
            if (_targets.Remove(id, out var old)) old.Invalidate();
            var t = new HeadlessNativeTarget(this, id, size);
            _targets[id] = t;
            return t;
        }
    }

    internal bool PresentNative(HeadlessNativeTarget t, ulong generation)
    {
        lock (_surfaceGate)
        {
            if (!t.IsValid || !_targets.TryGetValue(t.Id, out var cur) || cur != t) return false;
            if (_surfaces.TryGetValue(t.Id, out var old) && old.Generation >= generation) return false;
            _surfaces[t.Id] = new SoftwareRaster.SurfaceImage(generation, t.Size, t.PixelsArray.ToArray());
            NativePresents++;
            return true;
        }
    }

    internal void ReleaseTarget(HeadlessNativeTarget t)
    {
        lock (_surfaceGate) { if (_targets.TryGetValue(t.Id, out var cur) && cur == t) _targets.Remove(t.Id); }
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        IsDisposed = true;
        lock (_surfaceGate) _presented = null;
        Atlas.ClearCache();
        lock (_surfaceGate) { foreach (var t in _targets.Values) t.Invalidate(); _targets.Clear(); }
    }

    /// <inheritdoc/>
    internal Action<RequestFrameOptions>? OnRequestFrame { get; set; }
    /// <inheritdoc/>
    internal Func<PlatformInput, DispatchEventResult>? OnInput { get; set; }
    /// <inheritdoc/>
    internal Action<bool>? OnActiveStatusChange { get; set; }
    /// <inheritdoc/>
    internal Action<Size, float>? OnResize { get; set; }
    /// <inheritdoc/>
    internal Func<bool>? OnShouldClose { get; set; }
    /// <inheritdoc/>
    internal Action? OnClose { get; set; }
    /// <inheritdoc/>
    internal Action? OnMoved { get; set; }

    /// <summary>Delivers a requested frame (like a display-link tick). Returns 1 if a frame callback ran.</summary>
    public int ProcessFrameRequest(bool force = false)
    {
        if (_closed || (!_frameRequested && !force)) return 0;
        _frameRequested = false;
        OnRequestFrame?.Invoke(new RequestFrameOptions(false, force));
        return 1;
    }

    /// <summary>Inserts text into the focused input handler, as committed IME or character input would. Does nothing when no
    /// element handles text input.</summary>
    public void SimulateTextInsertion(string text) => InputHandler?.ReplaceTextInRange(null, text);

    /// <summary>Feeds a platform input event to the window (updates mouse position / modifiers first).</summary>
    public DispatchEventResult SimulateInput(PlatformInput e)
    {
        switch (e)
        {
            case MouseMoveEvent m: MousePosition = m.Position; Modifiers = m.Modifiers; break;
            case MouseDownEvent d: MousePosition = d.Position; Modifiers = d.Modifiers; break;
            case MouseUpEvent u: MousePosition = u.Position; Modifiers = u.Modifiers; break;
            case ScrollWheelEvent s: MousePosition = s.Position; Modifiers = s.Modifiers; break;
            case MouseExitEvent x: MousePosition = x.Position; break;
            case ModifiersChangedEvent mc: Modifiers = mc.Modifiers; break;
            case KeyDownEvent k: Modifiers = k.Keystroke.Modifiers; break;
        }
        return OnInput?.Invoke(e) ?? DispatchEventResult.Unhandled;
    }
    /// <summary>Simulates a resize by the OS (content size in logical px and scale factor).</summary>
    public void SimulateResize(Size size, float scale) { ContentSize = size; ScaleFactor = scale; OnResize?.Invoke(size, scale); }
    /// <summary>Simulates the window becoming active or inactive.</summary>
    public void SimulateActivation(bool active) { if (IsActive == active) return; IsActive = active; OnActiveStatusChange?.Invoke(active); }
    /// <summary>Simulates the user clicking the close button: OnShouldClose may veto.</summary>
    public bool SimulateUserClose()
    {
        if (OnShouldClose is { } f && !f()) return false;
        Close();
        return true;
    }
}

/// <summary>
/// Headless stand-in for a renderer-owned GPU texture (DX13 phase 2): Pixels plays the texture (straight RGBA8, rows top to
/// bottom). Present copies it into the window's surface store, which the software raster samples. It exists to test core's
/// native-target plumbing (generations, repaint, lifetime); it is CPU memory, not a GPU resource.
/// </summary>
internal sealed class HeadlessNativeTarget : INativeSurfaceTarget
{
    readonly HeadlessWindow _window;
    volatile bool _valid = true;
    internal readonly byte[] PixelsArray;
    internal HeadlessNativeTarget(HeadlessWindow window, SurfaceId id, IntSize size)
    { _window = window; Id = id; Size = size; PixelsArray = new byte[size.Width * size.Height * 4]; }
    /// <inheritdoc/>
    public SurfaceId Id { get; }
    /// <inheritdoc/>
    public IntSize Size { get; }
    /// <inheritdoc/>
    public string Backend => "headless";
    /// <inheritdoc/>
    public bool IsValid => _valid;
    /// <summary>The "texture": Size.Width * Size.Height * 4 bytes, RGBA straight alpha. Write it before Present.</summary>
    public Span<byte> Pixels => PixelsArray;
    /// <inheritdoc/>
    public bool Present(ulong generation) => _valid && _window.PresentNative(this, generation);
    internal void Invalidate() => _valid = false;
    /// <inheritdoc/>
    public void Dispose()
    {
        if (!_valid) return;
        _valid = false;
        _window.ReleaseTarget(this);
    }
}
