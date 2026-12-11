// App-produced surfaces (.NET extension: upstream GPUI has a macOS-only Surface element for CVPixelBuffers in
// gpui/src/elements/surface.rs; Gpx generalizes it into a renderer-neutral producer/consumer seam).
// Threading: producers call TryBeginFrame/Submit/Cancel from any thread; everything else runs on the main thread.
// Bounded: at most MaxFramesInFlight frames are begun-but-not-yet-shown, plus the one currently shown. A submitted frame that
// is overtaken by a newer one before the main thread picks it up is dropped (DroppedFrames) and its buffer reused.
namespace Gpx;

/// <summary>State of a <see cref="SurfaceSource"/>.</summary>
public enum SurfaceStatus
{
    /// <summary>No frame shown yet (or never painted).</summary>
    Pending,
    /// <summary>Frames are handed to the renderer.</summary>
    Active,
    /// <summary>A window painting this surface has a renderer without ISurfaceHost; nothing is drawn there (see LastError).</summary>
    Unsupported,
    /// <summary>Disposed: TryBeginFrame returns null, Submit returns false, renderer resources were released.</summary>
    Disposed,
}

/// <summary>A frame a producer is filling (straight-alpha RGBA8, Size in device px, rows top to bottom).</summary>
public sealed class SurfaceFrame
{
    internal readonly SurfaceSource Source;
    internal byte[] Buffer;
    internal int State; // 0 = writing, 1 = submitted, 2 = done (shown, dropped or cancelled)
    internal SurfaceFrame(SurfaceSource source, ulong generation, IntSize size, byte[] buffer) { Source = source; Generation = generation; Size = size; Buffer = buffer; }
    /// <summary>Strictly increasing per source.</summary>
    public ulong Generation { get; }
    /// <summary>Device-pixel size the frame was begun with (the surface's size at that time).</summary>
    public IntSize Size { get; }
    /// <summary>The pixels to fill: Size.Width * Size.Height * 4 bytes, RGBA straight alpha.</summary>
    public Span<byte> Pixels => Buffer.AsSpan(0, Size.Width * Size.Height * 4);
    /// <summary>Hands the frame to the main thread (any thread). False if the source was disposed or the frame already ended.</summary>
    public bool Submit() => Source.Submit(this);
    /// <summary>Abandons the frame and frees its in-flight slot.</summary>
    public void Cancel() => Source.Cancel(this);
}

/// <summary>
/// A surface whose pixels an app produces, typically on a background thread: video, a 3D viewport, a plot.
/// Show it with <c>Ui.Surface(source)</c>; size, clip, rounded corners, z-order, hit testing and focus come from the element.
/// Each submitted frame schedules a paint-only frame in the windows showing the surface (no render, no layout).
/// <code>
/// var src = SurfaceSource.Create(cx);                 // inside an entity: disposed when the entity is released
/// _ = Task.Run(() => { while (src.Status != SurfaceStatus.Disposed) {
///         if (src.TryBeginFrame() is { } f) { Draw(f.Pixels, f.Size); f.Submit(); } else Thread.Sleep(1); } });
/// </code>
/// </summary>
public sealed class SurfaceSource : IDisposable
{
    static long s_nextId;
    readonly object _gate = new();
    readonly AppCore _core;
    readonly Stack<byte[]> _pool = new();
    ulong _nextGeneration;
    SurfaceFrame? _ready;      // submitted, not yet picked up by the main thread
    SurfaceFrame? _current;    // shown (uploaded to hosts); kept so other windows can upload it too
    int _inFlight;
    bool _disposed, _readyPosted;
    IntSize _size;
    sealed class Attachment(ISurfaceHost? host)
    {
        internal readonly ISurfaceHost? Host = host;
        internal ulong Uploaded;
    }
    readonly Dictionary<Window, Attachment> _windows = new();
    INativeSurfaceTarget? _native;   // phase 2: GPU target in _nativeWindow's renderer
    Window? _nativeWindow;
    ISurfaceHost? _nativeHost;
    ulong _nativeGen, _nativeTargetGeneration, _nativeNotified;

    SurfaceSource(AppCore core, int maxFramesInFlight)
    {
        if (maxFramesInFlight < 1) throw new ArgumentOutOfRangeException(nameof(maxFramesInFlight), "maxFramesInFlight must be at least 1. Fix: pass 1 (strict handoff) or 2-3 (pipelined producer).");
        _core = core;
        MaxFramesInFlight = maxFramesInFlight;
        Id = new SurfaceId((ulong)Interlocked.Increment(ref s_nextId));
    }

    /// <summary>Creates a source owned by the app; dispose it yourself (or use the Context overload).</summary>
    public static SurfaceSource Create(App cx, int maxFramesInFlight = 2) => new(cx.Core, maxFramesInFlight);

    /// <summary>Creates a source disposed automatically when the entity of cx is released.</summary>
    public static SurfaceSource Create<T>(Context<T> cx, int maxFramesInFlight = 2) where T : class
    {
        var s = new SurfaceSource(cx.Core, maxFramesInFlight);
        cx.OnRelease((_, _) => s.Dispose());
        return s;
    }

    /// <summary>Identifies this surface in scenes and renderers.</summary>
    public SurfaceId Id { get; }
    /// <summary>Maximum frames begun but not yet shown.</summary>
    public int MaxFramesInFlight { get; }
    /// <summary>Device-pixel size of the element showing the surface (largest when several windows show it). Empty until painted.</summary>
    public IntSize Size { get { lock (_gate) return _size; } }
    /// <summary>Frames begun and not yet shown, dropped or cancelled.</summary>
    public int InFlight { get { lock (_gate) return _inFlight; } }
    /// <summary>Generation of the frame currently shown (0 = none).</summary>
    public ulong PresentedGeneration { get { lock (_gate) return _current?.Generation ?? 0; } }
    /// <summary>Submitted frames that were overtaken before being shown.</summary>
    public long DroppedFrames { get; private set; }
    /// <summary>Current status (main-thread view).</summary>
    public SurfaceStatus Status { get; private set; } = SurfaceStatus.Pending;
    /// <summary>Why the status is Unsupported.</summary>
    public string? LastError { get; private set; }
    /// <summary>Raised on the main thread when <see cref="Size"/> changes (layout, DPI change, window resize).</summary>
    public event Action<SurfaceSource, IntSize>? Resized;

    /// <summary>Raised on the main thread after native host availability changes, including recovery at the same size.
    /// Try <see cref="TryCreateNativeTarget"/> again here; it returns null if the current renderer cannot create a target.</summary>
    public event Action<SurfaceSource>? NativeHostChanged;

    /// <summary>
    /// Starts a frame at the current <see cref="Size"/> (any thread). Returns null when disposed, not laid out yet (size 0),
    /// painted so large that its pixels do not fit in one array, or when <see cref="MaxFramesInFlight"/> frames are already in
    /// flight (back-pressure: try again after a frame was shown).
    /// </summary>
    public SurfaceFrame? TryBeginFrame()
    {
        lock (_gate)
        {
            if (_disposed || _size.Width <= 0 || _size.Height <= 0 || _inFlight >= MaxFramesInFlight) return null;
            if ((long)_size.Width * _size.Height * 4 > Array.MaxLength) return null;
            int bytes = _size.Width * _size.Height * 4;
            byte[]? buf = null;
            while (_pool.Count > 0) { var b = _pool.Pop(); if (b.Length >= bytes) { buf = b; break; } }
            buf ??= new byte[bytes];
            _inFlight++;
            return new SurfaceFrame(this, ++_nextGeneration, _size, buf);
        }
    }

    internal bool Submit(SurfaceFrame f)
    {
        bool post;
        lock (_gate)
        {
            if (f.Source != this || f.State != 0) return false;
            if (_disposed) { f.State = 2; _inFlight--; return false; }
            f.State = 1;
            if (_ready is { } old && old.Generation < f.Generation) { old.State = 2; _inFlight--; _pool.Push(old.Buffer); DroppedFrames++; _ready = f; }
            else if (_ready is null) _ready = f;
            else { f.State = 2; _inFlight--; _pool.Push(f.Buffer); DroppedFrames++; return true; }
            post = !_readyPosted;
            _readyPosted = true;
        }
        if (post) _core.Platform.Dispatcher.DispatchOnMainThread(() => _core.Batch(OnReadyMain));
        return true;
    }

    internal void Cancel(SurfaceFrame f)
    {
        lock (_gate)
        {
            if (f.Source != this || f.State != 0) return;
            f.State = 2; _inFlight--;
            if (!_disposed) _pool.Push(f.Buffer);
        }
    }

    /// <summary>Main thread: moves the newest submitted frame to current. Returns true when current changed.</summary>
    bool Promote()
    {
        lock (_gate)
        {
            _readyPosted = false;
            if (_ready is not { } r) return false;
            _ready = null;
            if (_current is { } c) _pool.Push(c.Buffer);
            r.State = 2;
            _current = r;
            _inFlight--;
            return true;
        }
    }

    void OnReadyMain()
    {
        bool changed = Promote();
        lock (_gate) { if (_nativeGen > _nativeNotified) { _nativeNotified = _nativeGen; changed = true; } }
        if (!changed) return;
        foreach (var window in _windows.Keys.ToArray()) window.RefreshTrackedPaint();
    }

    /// <summary>The GPU target created by <see cref="TryCreateNativeTarget"/> (null when none or after it was released).</summary>
    public INativeSurfaceTarget? NativeTarget { get { lock (_gate) return _native; } }

    /// <summary>
    /// Main thread (GPU producers). Creates a renderer-owned GPU texture at the current <see cref="Size"/> in the first window
    /// that shows this surface and whose renderer implements <see cref="INativeSurfaceHost"/>, replacing an earlier target
    /// (the old one is disposed). The producer renders into it on any thread and calls <see cref="PresentNative"/>.
    /// Returns null with a reason when the surface has not been painted yet, every renderer showing it lacks the capability,
    /// or the source is disposed; CPU frames (TryBeginFrame/Submit) keep working in every case. Other windows showing the same
    /// source only show CPU frames. Recreate the target from <see cref="Resized"/> or <see cref="NativeHostChanged"/>.
    /// </summary>
    /// <param name="reason">Null on success; otherwise why no target was created.</param>
    /// <returns>The new target, or null.</returns>
    /// <exception cref="InvalidOperationException">Called off the UI thread.</exception>
    public INativeSurfaceTarget? TryCreateNativeTarget(out string? reason)
    {
        _core.CheckThread("SurfaceSource.TryCreateNativeTarget");
        IntSize size;
        lock (_gate)
        {
            if (_disposed) { reason = "the source is disposed"; return null; }
            size = _size;
        }
        if (size.Width <= 0 || size.Height <= 0) { reason = "the surface has not been painted yet (size 0). Fix: create the target after the first frame, e.g. from Resized"; return null; }
        string? why = null;
        foreach (var (w, attachment) in _windows.ToArray())
        {
            if (!IsAttached(w, attachment)) continue;
            var host = attachment.Host;
            if (host is not INativeSurfaceHost nh) { why ??= $"renderer '{w.RendererName}' has no INativeSurfaceHost (GPU targets); use TryBeginFrame/Submit there"; continue; }
            var t = nh.CreateNativeTarget(Id, size);
            if (t is null) { why = $"renderer '{w.RendererName}' could not create a GPU target of {size.Width}x{size.Height}"; continue; }
            if (!IsAttached(w, attachment))
            {
                t.Dispose();
                reason = "the surface lost its renderer while the native target was being created";
                return null;
            }
            attachment.Uploaded = 0;
            INativeSurfaceTarget? old = null;
            bool installed;
            lock (_gate)
            {
                installed = !_disposed;
                if (installed)
                {
                    old = _native;
                    if (!ReferenceEquals(old, t)) _nativeTargetGeneration = 0;
                    _native = t;
                    _nativeWindow = w;
                    _nativeHost = host;
                }
            }
            if (!installed) { t.Dispose(); reason = "the source is disposed"; return null; }
            if (old is not null && !ReferenceEquals(old, t)) old.Dispose();
            if (IsDisposed) { reason = "the source is disposed"; return null; }
            reason = null;
            return t;
        }
        reason = why ?? "no open window shows this surface yet";
        return null;
    }

    /// <summary>
    /// Any thread (GPU producers). The producer finished rendering into target (its GPU work is submitted); takes the next
    /// generation, presents it and schedules a paint-only frame. False when target is not this source's current target,
    /// is invalid, or the source is disposed.
    /// </summary>
    public bool PresentNative(INativeSurfaceTarget target)
    {
        bool post;
        lock (_gate)
        {
            if (_disposed || !ReferenceEquals(target, _native) || !target.IsValid) return false;
            var gen = ++_nextGeneration;
            if (!target.Present(gen)) return false;
            _nativeGen = _nativeTargetGeneration = gen;
            post = !_readyPosted;
            _readyPosted = true;
        }
        if (post) _core.Platform.Dispatcher.DispatchOnMainThread(() => _core.Batch(OnReadyMain));
        return true;
    }

    /// <summary>Generation of the newest GPU-presented frame (0 = none).</summary>
    public ulong NativePresentedGeneration { get { lock (_gate) return _nativeGen; } }

    INativeSurfaceTarget? TakeNative(Window? onlyFor)
    {
        lock (_gate)
        {
            if (_native is null || (onlyFor is not null && _nativeWindow != onlyFor)) return null;
            var t = _native; _native = null; _nativeWindow = null; _nativeHost = null; _nativeTargetGeneration = 0;
            return t;
        }
    }

    /// <summary>Main thread, from Window.PaintSurface: records the painted size and uploads the current frame to this window's
    /// renderer if it has not seen it. Returns the generation to reference, or null when nothing can be drawn.</summary>
    internal ulong? PrepareForPaint(Window window, IntSize deviceSize)
    {
        if (IsDisposed || window.IsClosed) return null;
        var host = window.PlatformWindow.SurfaceHost;
        _windows.TryGetValue(window, out var previous);
        bool targetLost;
        bool resized;
        lock (_gate)
        {
            targetLost = _nativeWindow == window && (!ReferenceEquals(_nativeHost, host) || _native is { IsValid: false });
            resized = _size != deviceSize;
            _size = deviceSize;
        }
        bool hostChanged = !ReferenceEquals(previous?.Host, host);
        var attachment = previous;
        if (attachment is null || hostChanged || targetLost)
            _windows[window] = attachment = new(host);
        if (previous is not null && (hostChanged || targetLost)) DestroyAttachment(window, previous);
        if (!IsAttached(window, attachment)) return null;
        if (resized) Resized?.Invoke(this, deviceSize);
        if (!IsAttached(window, attachment)) return null;
        if (targetLost || (!resized || previous is not null) &&
            !ReferenceEquals(previous?.Host as INativeSurfaceHost, host as INativeSurfaceHost))
        {
            NativeHostChanged?.Invoke(this);
            if (!IsAttached(window, attachment)) return null;
        }
        Promote();
        if (host is null)
        {
            if (Status != SurfaceStatus.Unsupported)
            {
                Status = SurfaceStatus.Unsupported;
                LastError = $"renderer '{window.RendererName}' does not implement ISurfaceHost; surface {Id.Value} is not drawn in window {window.Id.Value}";
                Console.Error.WriteLine("[gpx] " + LastError);
            }
            return null;
        }
        SurfaceFrame? cur; INativeSurfaceTarget? nt; ulong ng;
        lock (_gate)
        {
            cur = _current;
            bool mine = _nativeWindow == window;
            nt = mine ? _native : null;
            ng = nt is { IsValid: true } ? _nativeTargetGeneration : 0;
        }
        ulong gen = 0;
        // A CPU frame older than the newest GPU present in this window is never uploaded (generations increase per id).
        if (cur is not null && cur.Generation > ng)
        {
            if (attachment.Uploaded < cur.Generation)
            {
                host.UploadSurface(Id, cur.Generation, cur.Size, cur.Buffer.AsSpan(0, cur.Size.Width * cur.Size.Height * 4));
                if (!IsAttached(window, attachment)) return null;
                attachment.Uploaded = cur.Generation;
            }
            gen = cur.Generation;
        }
        else if (nt is { IsValid: true } && ng > 0) gen = ng;
        LastError = null;
        Status = gen == 0 ? SurfaceStatus.Pending : SurfaceStatus.Active;
        return gen == 0 ? null : gen;
    }

    bool IsAttached(Window window, Attachment attachment) => !window.IsClosed && !IsDisposed &&
        ReferenceEquals(_windows.GetValueOrDefault(window), attachment) &&
        ReferenceEquals(window.PlatformWindow.SurfaceHost, attachment.Host);

    void DestroyAttachment(Window window, Attachment attachment)
    {
        var errors = new CallbackErrors();
        if (TakeNative(window) is { } target) errors.Run(target.Dispose);
        if (attachment.Host is { } host) errors.Run(() => host.DestroySurface(Id));
        errors.ThrowPrimary();
    }

    /// <summary>Main thread: the window closed or stopped painting this surface.</summary>
    internal void Detach(Window window)
    {
        if (_windows.Remove(window, out var attachment)) DestroyAttachment(window, attachment);
    }

    /// <summary>
    /// Stops the surface (any thread). Frames in the producer's hands become inert (Submit returns false); on the main thread
    /// the renderers release their copies and the windows repaint without it.
    /// </summary>
    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed) return;
            _disposed = true;
            if (_ready is { } r) { r.State = 2; _inFlight--; _ready = null; }
            _current = null;
            _pool.Clear();
        }
        var errors = new CallbackErrors();
        if (TakeNative(null) is { } target) errors.Run(target.Dispose);
        void OnMain()
        {
            Status = SurfaceStatus.Disposed;
            var cleanup = new CallbackErrors();
            foreach (var window in _windows.Keys.ToArray())
            {
                window.ForgetSurface(this);
                cleanup.Run(() => Detach(window));
                if (!window.IsClosed) cleanup.Run(window.RefreshPaint);
            }
            cleanup.ThrowPrimary();
        }
        if (_core.Platform.Dispatcher.IsMainThread) errors.Run(OnMain);
        else errors.Run(() => _core.Platform.Dispatcher.DispatchOnMainThread(() => _core.Batch(OnMain)));
        errors.ThrowPrimary();
    }

    /// <summary>True after Dispose (any thread).</summary>
    public bool IsDisposed { get { lock (_gate) return _disposed; } }
}
