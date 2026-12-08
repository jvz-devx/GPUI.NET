// The session: frames, waits on the virtual clock, locators, keyboard/clipboard, mode boundaries.
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using Gpx.Headless;

namespace Gpx.Testing;

/// <summary>
/// A UI test session over one window: semantic locators, actions with deterministic actionability, assertions with retry, and
/// scoped replay artifacts. A library object, not a runner: create it in any test framework or a console Program.
/// <code>
/// using var cx = TestAppContext.New();
/// var (view, vcx) = cx.AddWindowView&lt;MyView&gt;((w, c) =&gt; new MyView(w, c));
/// using var ui = UiSession.Headless(cx, options: new UiTestOptions { TestName = "save flow", ArtifactsDirectory = "out/ui" });
/// ui.Run(() =&gt;
/// {
///     ui.GetByLabel("Name").Fill("Ada");
///     ui.GetByRole(AccessibilityRole.Button, "Save").Click();
///     ui.Expect(ui.GetByRole(AccessibilityRole.StaticText, "Saved")).ToBeVisible();
/// });
/// </code>
/// Headless is the default and the only mode whose results are deterministic; see docs/TESTING.md for what each mode proves.
/// </summary>
public sealed partial class UiSession : IDisposable
{
    readonly HashSet<string> _secureIds = [];
    readonly List<(int Start, int End)> _secureRanges = [];
    readonly List<string> _notRecorded = [];
    readonly UiDriver _driver;
    readonly IDisposable? _owned;
    InputRecorder? _recorder;
    Size _recordingSize;
    long _frames;
    int _retryFrames;
    bool _passed, _failed, _artifactsWritten, _disposing, _disposed, _secureTextEntered;
    string? _lastArtifacts;

    /// <summary>Creates a session over a driver. It turns on accessibility tree collection for the window, draws a frame and
    /// (with <see cref="UiTestOptions.RecordInput"/>) starts recording the window's input.</summary>
    public UiSession(UiDriver driver, UiTestOptions? options = null) : this(driver, options, null) { }

    UiSession(UiDriver driver, UiTestOptions? options, IDisposable? owned)
    {
        _driver = driver ?? throw new ArgumentNullException(nameof(driver));
        Options = options ?? new UiTestOptions();
        _owned = owned;
        if (Options.TimeoutFrames < 1) throw new ArgumentOutOfRangeException(nameof(options), "TimeoutFrames must be at least 1");
        Driver.Window.AccessibilityActive = true;
        Driver.Settle();
        Driver.Draw();
        if (Options.RecordInput) StartRecording();
        Keyboard = new UiKeyboard(this);
        Clipboard = new UiClipboard(this);
        Mouse = new UiMouse(this);
    }

    /// <summary>A headless session over a window of a <see cref="TestAppContext"/> (default: its last opened window).</summary>
    public static UiSession Headless(TestAppContext cx, Window? window = null, UiTestOptions? options = null) => new(new HeadlessDriver(cx, window), options);
    /// <summary>A headless session over a <see cref="VisualTestContext"/>'s window.</summary>
    public static UiSession Headless(VisualTestContext cx, UiTestOptions? options = null) => new(new HeadlessDriver(cx.Cx, cx.Window), options);

    /// <summary>Creates a fresh <see cref="TestAppContext"/>, runs setup (key bindings, globals), opens a window whose root view build
    /// creates, and returns a session that owns the context (disposing the session quits it).
    /// <code>using var ui = UiSession.OpenHeadless&lt;Counter&gt;((w, c) =&gt; new Counter(), out var view, new() { TestName = "counter" });</code></summary>
    public static UiSession OpenHeadless<V>(Func<Window, Context<V>, V> build, out Entity<V> view, UiTestOptions? options = null,
        Size? windowSize = null, Action<App>? setup = null, int? seed = null) where V : class, IRender<V>
    {
        var cx = TestAppContext.New(windowSize, 1, seed);
        try
        {
            if (setup is not null) cx.Update(setup);
            var (v, vcx) = cx.AddWindowView(build);
            view = v;
            return new UiSession(new HeadlessDriver(cx, vcx.Window), options, cx);
        }
        catch { cx.Dispose(); throw; }
    }

    /// <summary>The driver (headless or real window).</summary>
    public UiDriver Driver { get { ThrowIfDisposed(); return _driver; } }
    /// <summary>The options.</summary>
    public UiTestOptions Options { get; }
    /// <summary>Headless or real window. Also written to every artifact's metadata.</summary>
    public UiTestMode Mode => _driver.Mode;
    /// <summary>The window under test.</summary>
    public Window Window => Driver.Window;
    /// <summary>The app.</summary>
    public App App => Driver.App;
    /// <summary>Keyboard input to whatever has focus.</summary>
    public UiKeyboard Keyboard { get; }
    /// <summary>The driver's private clipboard (never the user's general pasteboard).</summary>
    public UiClipboard Clipboard { get; }
    /// <summary>Raw pointer input at window coordinates (no actionability checks).</summary>
    public UiMouse Mouse { get; }
    /// <summary>Frames drawn by the session so far.</summary>
    public long FramesDrawn => _frames;
    /// <summary>Retry frames spent waiting so far (each advances the virtual clock by <see cref="UiTestOptions.FrameStep"/> in headless).</summary>
    public int RetryFrames => _retryFrames;
    /// <summary>Directory of the last artifacts written, or null.</summary>
    public string? LastArtifactsDirectory => _lastArtifacts;

    /// <summary>OS facts about the real window. Throws <see cref="ModeBoundaryException"/> in headless mode: headless proves nothing
    /// about OS focus, window activation, backing scale or presented pixels.</summary>
    public RealWindowInfo RealWindow => Driver.RealWindowInfo ?? throw new ModeBoundaryException(
        $"RealWindow is only available in real-window mode (this session is {Mode}). Headless runs prove nothing about OS focus, " +
        "window activation, DPI/backing scale, hardware pixels, real IME candidate windows or screen readers; run the test with a " +
        "real-window driver (Gpx.Testing.Mac.MacRealWindowDriver, background mode) for those facts.");

    /// <summary>Throws <see cref="ModeBoundaryException"/> unless the session runs in mode (use at the top of mode-specific tests).</summary>
    public void Require(UiTestMode mode, string why)
    {
        ThrowIfDisposed();
        if (Mode != mode) throw new ModeBoundaryException($"this step needs {mode} mode ({why}); the session runs in {Mode} mode");
    }

    // ------------------------------------------------------------------------------------------------ locators

    /// <summary>Elements with this role, optionally with this accessible name (exact by default; regex or <see cref="TextMatch.Contains"/>).</summary>
    public Locator GetByRole(AccessibilityRole role, TextMatch? name = null) => Locator.Query(null, this, Queries.Role(role, name));
    /// <summary>Elements whose label (accessible name, e.g. a TextField's label) matches.</summary>
    public Locator GetByLabel(TextMatch label) => Locator.Query(null, this, Queries.Label(label));
    /// <summary>Innermost elements whose accessible name or value contains text (case-insensitive), or equals it with exact.</summary>
    public Locator GetByText(string text, bool exact = false) => Locator.Query(null, this, Queries.Text(exact ? TextMatch.Exact(text) : TextMatch.Contains(text)));
    /// <summary>Innermost elements whose accessible name or value matches the pattern.</summary>
    public Locator GetByText(Regex pattern) => Locator.Query(null, this, Queries.Text(TextMatch.Pattern(pattern)));
    /// <summary>Elements with this test id: the automation id set with <c>.AccessibilityId("...")</c> (exact).</summary>
    public Locator GetByTestId(string testId) => Locator.Query(null, this, Queries.TestId(testId), testId);
    /// <summary>Elements whose placeholder matches.</summary>
    public Locator GetByPlaceholder(TextMatch placeholder) => Locator.Query(null, this, Queries.Placeholder(placeholder));
    /// <summary>Elements matching a custom predicate; description shows in diagnostics.</summary>
    public Locator Where(Func<AccessibilityNode, bool> predicate, string description) => Locator.Query(null, this, (description, (f, n) => predicate(n), false));
    /// <summary>The element with keyboard focus (or the accessibility-focused node).</summary>
    public Locator Focused() => Locator.Query(null, this, ("Focused()", (f, n) => f.IsFocused(n), false)).Last();

    /// <summary>Assertions on a locator, retried on the virtual clock until they hold or the timeout passes.</summary>
    /// <exception cref="ArgumentException">The locator belongs to a different <see cref="UiSession"/>.</exception>
    public LocatorAssertions Expect(Locator locator)
    {
        ThrowIfDisposed();
        ArgumentNullException.ThrowIfNull(locator);
        CheckLocator(locator, nameof(locator), nameof(Expect));
        return new(locator, negate: false);
    }

    internal void CheckLocator(Locator locator, string parameter, string operation)
    {
        if (!ReferenceEquals(locator.Session, this))
            throw new ArgumentException($"Locator '{locator.Description}' belongs to a different UiSession than the one calling {operation}. Create the locator on this session, or use the session that created it.", parameter);
    }

    // ------------------------------------------------------------------------------------------------ frames and waiting

    /// <summary>Draws a full frame and returns its semantic state (accessibility tree, clips, focus).</summary>
    public UiFrame Frame()
    {
        var w = Window;
        var diag = w.Diagnostics;
        bool was = diag.Enabled;
        Dictionary<string, Bounds>? clips = null;
        diag.Enabled = true;
        try
        {
            Driver.Draw();
            _frames++;
            var nodes = diag.Nodes;
            if (nodes.Count > 0)
            {
                clips = [];
                foreach (var n in nodes) if (n.Id is { } id) clips[id.ToString()] = n.ContentMask;
            }
        }
        finally { diag.Enabled = was; }
        return new UiFrame(w.AccessibilityTree, w.ViewportSize, w.FocusedElementId, clips, w.AccessibilityWarnings.ToArray(), _frames, IsSecureCore);
    }

    /// <summary>The current semantic tree as indented text (secure values redacted). Same format as the artifact semantic-tree.txt.</summary>
    public string SnapshotText() => Artifacts.TreeText(this, Frame());

    /// <summary>Runs queued work and pending frames (no time passes).</summary>
    public void Settle() => Driver.Settle();

    /// <summary>Advances the virtual clock (headless only; throws <see cref="ModeBoundaryException"/> in real-window mode).</summary>
    public void AdvanceClock(TimeSpan by) => Driver.AdvanceClock(by);

    /// <summary>Waits until condition holds, checking once per frame and advancing the virtual clock by
    /// <see cref="UiTestOptions.FrameStep"/> between checks (headless). Throws <see cref="WaitTimeoutException"/> after the
    /// frame/virtual-time budget. No wall-clock sleeps.</summary>
    public void WaitFor(Func<bool> condition, string description, int? timeoutFrames = null) =>
        Poll<bool>(f => condition() ? (true, true, "") : (false, false, "condition false"), timeoutFrames,
            (frames, ms, state, f) => new WaitTimeoutException($"WaitFor({description}) did not hold after {Budget(frames, ms)}."));

    /// <summary>Core retry loop: evaluate on a fresh frame; when not done, step one frame (virtual clock) and retry; after the
    /// budget, throw what onTimeout builds from the last state.</summary>
    internal T Poll<T>(Func<UiFrame, (bool Done, T Value, string State)> attempt, int? timeoutFrames,
        Func<int, double, string, UiFrame, Exception> onTimeout)
    {
        int max = timeoutFrames ?? Options.TimeoutFrames;
        var start = Driver.Now;
        for (int frame = 0; ; frame++)
        {
            var f = Frame();
            var (done, value, state) = attempt(f);
            if (done) return value;
            double elapsed = (Driver.Now - start).TotalMilliseconds;
            if (frame >= max || (Driver.IsVirtualClock && elapsed >= Options.Timeout.TotalMilliseconds))
                throw onTimeout(frame, elapsed, state, f);
            // The last retry frame lands exactly on Timeout (never past it): the step is clamped to the virtual time left.
            var step = Options.FrameStep;
            if (Driver.IsVirtualClock)
            {
                var left = Options.Timeout - (Driver.Now - start);
                if (left < step) step = left;
            }
            Driver.Step(step);
            _retryFrames++;
        }
    }

    internal string Budget(int frames, double virtualMs) => Driver.IsVirtualClock
        ? $"{frames} retry frames ({virtualMs:0.#} ms virtual; budget {Options.TimeoutFrames} frames / {Options.Timeout.TotalMilliseconds:0} ms)"
        : $"{frames} retry frames (budget {Options.TimeoutFrames} frames; real-window mode has no virtual clock)";

    // ------------------------------------------------------------------------------------------------ secure fields

    static readonly Regex s_secureWords = new(@"(^|[^a-z])(pass(word|code|phrase)?|secret|token|pin|api[ _-]?key|otp)([^a-z]|$)",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    /// <summary>Marks the element the locator resolves to as a secure field: text typed or filled into it is redacted in recordings,
    /// its value is redacted in tree snapshots, and no render capture is written once it holds text.</summary>
    public void MarkSecure(Locator locator)
    {
        ThrowIfDisposed();
        ArgumentNullException.ThrowIfNull(locator);
        CheckLocator(locator, nameof(locator), nameof(MarkSecure));
        _secureIds.Add(locator.Element().Id);
    }

    /// <summary>True when the node counts as a secure (password-like) field: primarily the core flag
    /// (<see cref="AccessibilityNode.IsSecure"/>, set by <c>.AriaSecure()</c> / <c>TextInput.Secure</c>, whose value core never exports);
    /// then <see cref="MarkSecure"/> and <see cref="UiTestOptions.IsSecure"/>; and as a fallback for fields that do not set the flag, a
    /// TextInput/ComboBox whose label, placeholder, description or test id mentions password, passcode, secret, token, PIN, API key or OTP.</summary>
    public bool IsSecure(AccessibilityNode node)
    {
        ThrowIfDisposed();
        return IsSecureCore(node);
    }

    bool IsSecureCore(AccessibilityNode node)
    {
        if (node.IsSecure) return true;
        if (_secureIds.Contains(node.Id)) return true;
        if (Options.IsSecure?.Invoke(node) == true) return true;
        if (node.Role is not (AccessibilityRole.TextInput or AccessibilityRole.ComboBox)) return false;
        return Hit(node.Label) || Hit(node.Placeholder) || Hit(node.Description) || Hit(node.AuthorId);
        static bool Hit(string? s) => s is not null && s_secureWords.IsMatch(s);
    }

    /// <summary>Runs input that goes to node; when node is secure, the recorded events it produced are redacted.</summary>
    internal void Input(AccessibilityNode? target, Action send)
    {
        bool secure = target is not null && IsSecure(target);
        int start = _recorder?.Events.Count ?? 0;
        if (secure) _secureTextEntered = true;
        try { send(); }
        finally
        {
            if (secure && _recorder is not null) _secureRanges.Add((start, _recorder.Events.Count));
        }
    }

    /// <summary>The focused node in a fresh frame (null: none).</summary>
    internal AccessibilityNode? FocusedNode()
    {
        var f = Frame();
        AccessibilityNode? best = null;
        foreach (var n in f.Nodes) if (f.FocusedElementId == n.Id) best = n;
        return best ?? (f.Tree.Focused >= 0 ? f.Nodes[f.Tree.Focused] : null);
    }

    // ------------------------------------------------------------------------------------------------ recording

    void StartRecording()
    {
        _recordingSize = Window.ViewportSize;
        _recorder = Window.StartRecording(new RecordingOptions
        {
            IncludeText = Options.RecordText,
            Clock = Driver.RecordingClock,
            AllowRealInput = Driver.RecordingNeedsRealInputConsent,
        });
    }

    /// <summary>The input recorded so far (DX11 gpx-input-recording format), with secure-field text redacted. Null when
    /// <see cref="UiTestOptions.RecordInput"/> is off.</summary>
    public InputRecording? Recording()
    {
        ThrowIfDisposed();
        if (_recorder is null) return null;
        var events = new List<RecordedEvent>(_recorder.Events.Count);
        for (int i = 0; i < _recorder.Events.Count; i++)
        {
            var e = _recorder.Events[i];
            events.Add(InSecureRange(i) ? Redact(e) : e);
        }
        return new InputRecording
        {
            WindowSize = _recordingSize,
            IncludeText = Options.RecordText,
            Events = events,
            FinalFocus = Window.FocusedElementId,
            FinalDispatchPath = Window.KeyContextPath(),
        };
    }

    /// <summary>Number of recorded events redacted because they went to a secure field.</summary>
    public int RedactedEventCount
    {
        get
        {
            if (_recorder is null) return 0;
            int n = 0;
            for (int i = 0; i < _recorder.Events.Count; i++) if (InSecureRange(i) && IsTextBearing(_recorder.Events[i])) n++;
            return n;
        }
    }

    bool InSecureRange(int i) { foreach (var (s, e) in _secureRanges) if (i >= s && i < e) return true; return false; }

    static bool IsTextBearing(RecordedEvent e) => e.Kind is RecordedKind.Text or RecordedKind.MarkedText
        || (e.Kind is RecordedKind.KeyDown or RecordedKind.KeyUp && (e.KeyChar is not null || e.Redacted));

    static RecordedEvent Redact(RecordedEvent e) => e.Kind switch
    {
        RecordedKind.Text or RecordedKind.MarkedText => new RecordedEvent { TimeMs = e.TimeMs, Kind = e.Kind, Redacted = true, Secure = true, TextLength = e.Text?.Length ?? e.TextLength },
        RecordedKind.KeyDown or RecordedKind.KeyUp when e.KeyChar is not null || (e.Redacted && !e.Secure) =>
            new RecordedEvent { TimeMs = e.TimeMs, Kind = e.Kind, Redacted = true, Secure = true, TextLength = e.KeyChar?.Length ?? e.TextLength },
        _ => e,
    };

    internal bool SecureTextEntered => _secureTextEntered;

    /// <summary>Steps that changed app state without going through window input (accessibility actions, Window.Blur): a replay of
    /// the input recording does not repeat them. Listed in the artifacts' metadata as replayNotes.</summary>
    public IReadOnlyList<string> NotRecordedSteps => _notRecorded;
    internal void NoteNotRecorded(string step) { if (_recorder is not null) _notRecorded.Add($"after event {_recorder.Events.Count}: {step}"); }

    // ------------------------------------------------------------------------------------------------ run / dispose

    /// <summary>Call this on the session's owning UI thread. The body runs synchronously on the calling thread; await asynchronous setup before calling this method.
    /// The guard rejects callbacks whose target methods have an async state-machine marker; it cannot detect async work started by a synchronous callback.
    /// On a callback failure writes artifacts (policy OnFailure/Always, when an artifacts directory is set) and throws
    /// <see cref="UiTestFailedException"/> with the original message, the mode and the artifacts path.</summary>
    /// <exception cref="InvalidOperationException">Called off the owning UI thread. The callback and artifact writer do not run.</exception>
    public void Run(Action body)
    {
        if (!App.Platform.Dispatcher.IsMainThread)
            throw new InvalidOperationException("UiSession.Run must be called on the session's owning UI thread.");
        try
        {
            foreach (var callback in body.GetInvocationList())
                if (callback.Method.IsDefined(typeof(AsyncStateMachineAttribute), inherit: false))
                    throw new ArgumentException("UiSession.Run requires a synchronous callback; async void is not supported. Complete async setup before the callback; keep UI work and assertions synchronous on the owning UI thread.", nameof(body));
            body(); _passed = true;
        }
        catch (Exception e)
        {
            _failed = true;
            var spawnHint = UnfinishedSpawnHint(e);
            string? dir = null;
            if (Options.Artifacts != ArtifactPolicy.Never && Options.ArtifactsDirectory is not null)
            {
                try { dir = WriteArtifactsCore(e, spawnHint); }
                catch (Exception ae) { dir = null; Console.Error.WriteLine("[gpx-testing] writing artifacts failed: " + ae.Message); }
            }
            var msg = e.Message + spawnHint + $"\n[gpx-testing] mode={Mode.ToString().ToLowerInvariant()}" + (dir is not null ? $"; artifacts: {dir}"
                : Options.ArtifactsDirectory is null ? "; artifacts: off (set UiTestOptions.ArtifactsDirectory to keep the recording, tree and capture of failures)"
                : Options.Artifacts == ArtifactPolicy.Never ? "; artifacts: off (ArtifactPolicy.Never)" : "; artifacts: writing failed (see stderr)");
            throw new UiTestFailedException(msg, e) { ArtifactsDirectory = dir };
        }
    }

    string UnfinishedSpawnHint(Exception failure)
    {
        if (failure is not (ExpectationFailedException or ActionabilityTimeoutException or WaitTimeoutException) ||
            Driver is not HeadlessDriver headless)
            return "";

        int count = headless.Context.PendingSpawnCount;
        if (count == 0) return "";
        return $"\n[gpx-testing] {count} unfinished spawned {(count == 1 ? "task" : "tasks")} at failure. The virtual clock does not drive real-time awaits (Task.Delay, Task.Run). Use BackgroundExecutor.Timer for delays and BackgroundExecutor.Run for background work in headless tests.";
    }

    /// <summary>Stops recording; with policy Always (and a passing run) writes artifacts; disposes an owned TestAppContext.</summary>
    public void Dispose()
    {
        if (_disposed || _disposing) return;
        _disposing = true;
        try
        {
            if (Options.Artifacts == ArtifactPolicy.Always && !_artifactsWritten && !_failed && Options.ArtifactsDirectory is not null)
                WriteArtifacts(null);
        }
        finally
        {
            _disposed = true;
            try
            {
                if (_recorder is not null && ReferenceEquals(_driver.Window.Recorder, _recorder)) _driver.Window.StopRecording();
            }
            finally
            {
                _recorder = null;
                _owned?.Dispose();
            }
        }
    }

    internal void ThrowIfDisposed() => ObjectDisposedException.ThrowIf(_disposed, this);

    internal bool Passed => _passed;
    internal void MarkArtifactsWritten(string dir) { _artifactsWritten = true; _lastArtifacts = dir; }
}

/// <summary>Keyboard input to the focused element.</summary>
public sealed class UiKeyboard
{
    readonly UiSession _s;
    internal UiKeyboard(UiSession s) => _s = s;
    /// <summary>Sends keystrokes in keymap syntax, space separated: "cmd-k", "enter", "shift-down shift-down", "cmd-c".</summary>
    public void Press(string keystrokes) { var t = _s.FocusedNode(); _s.Input(t, () => _s.Driver.Keystrokes(keystrokes)); _s.Settle(); }
    /// <summary>Types text into the focused element one character at a time (ASCII as keystrokes, other text as IME commits).</summary>
    public void Type(string text) { var t = _s.FocusedNode(); _s.Input(t, () => _s.Driver.TypeText(text)); _s.Settle(); }
    /// <summary>Commits text through the focused element's input handler, as an input method does (insertText).</summary>
    public void InsertText(string text) { var t = _s.FocusedNode(); _s.Input(t, () => _s.Driver.CommitText(null, text)); _s.Settle(); }
}

/// <summary>The driver's private clipboard: headless uses the headless platform's in-memory clipboard; the Mac real-window driver
/// requires a private named pasteboard (GPX_PASTEBOARD_NAME) and refuses the general one.</summary>
public sealed class UiClipboard
{
    readonly UiSession _s;
    internal UiClipboard(UiSession s) => _s = s;
    /// <summary>Text on the private clipboard, or null.</summary>
    public string? ReadText() => _s.Driver.ReadClipboard();
    /// <summary>Puts text on the private clipboard.</summary>
    public void WriteText(string text) => _s.Driver.WriteClipboard(text);
}

/// <summary>Raw pointer input at window logical coordinates, without actionability checks (prefer locator actions).</summary>
public sealed class UiMouse
{
    readonly UiSession _s;
    internal UiMouse(UiSession s) => _s = s;
    /// <summary>Moves the pointer.</summary>
    public void Move(Point p) { _s.Driver.MouseMove(p, null, default); _s.Settle(); }
    /// <summary>Clicks at p.</summary>
    public void Click(Point p, ClickOptions? options = null)
    {
        var o = options ?? new ClickOptions();
        _s.Driver.MouseMove(p, null, o.Modifiers);
        for (int i = 1; i <= Math.Max(1, o.ClickCount); i++) { _s.Driver.MouseDown(p, o.Button, o.Modifiers, i); _s.Driver.MouseUp(p, o.Button, o.Modifiers, i); }
        _s.Settle();
    }
    /// <summary>Wheel scroll at p; positive deltaY scrolls down.</summary>
    public void Wheel(Point p, float deltaX, float deltaY) { _s.Driver.Scroll(p, new Point(-deltaX, -deltaY), default); _s.Settle(); }
}
