// Input simulation for headless tests (GPUI: TestAppContext/VisualTestContext simulate_keystrokes,
// simulate_input, simulate_click, simulate_mouse_move, dispatch_action). Events go through the same platform callback path a
// real window uses (HeadlessWindow.SimulateInput → Window.DispatchPlatformInput), then the test runs until parked.
namespace Gpx.Headless;

public sealed partial class TestAppContext
{
    Point? _lastClickPos;
    MouseButton _lastClickButton;
    TimeSpan _lastClickTime;
    int _lastClickCount;

    /// <summary>Double-click interval used to compute click counts (macOS default is about 0.5 s).</summary>
    public TimeSpan DoubleClickInterval { get; set; } = TimeSpan.FromMilliseconds(500);

    HeadlessWindow Pw(Window? window) => PlatformWindow(window);

    /// <summary>
    /// Types keystrokes separated by spaces, like GPUI's <c>simulate_keystrokes</c>:
    /// <code>cx.SimulateKeystrokes("cmd-a backspace h i enter");</code>
    /// Each keystroke goes through key bindings and key listeners. When nothing handles a printable keystroke (no ctrl/cmd), its
    /// character is inserted through the focused element's text input handler, as macOS does via interpretKeyEvents.
    /// Use "space" for a space; "shift-a" types "A".
    /// </summary>
    public void SimulateKeystrokes(string keystrokes, Window? window = null)
    {
        ThrowIfDisposed();
        foreach (var part in keystrokes.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            SimulateKeystroke(WithKeyChar(Keystroke.Parse(part)), window);
    }

    /// <summary>Sends one keystroke (key down then key up) and runs until parked. Returns the key-down dispatch result. <code>var r = cx.SimulateKeystroke(Keystroke.Parse("cmd-s")); Assert(!r.Propagate);</code></summary>
    public DispatchEventResult SimulateKeystroke(Keystroke keystroke, Window? window = null)
    {
        var pw = Pw(window);
        var r = pw.SimulateInput(new KeyDownEvent(keystroke));
        if (r.Propagate && keystroke.KeyChar is { Length: > 0 } text && !keystroke.Modifiers.Control && !keystroke.Modifiers.Platform)
            pw.InputHandler?.ReplaceTextInRange(null, text);
        RunUntilParked();
        pw.SimulateInput(new KeyUpEvent(keystroke));
        RunUntilParked();
        return r;
    }

    /// <summary>
    /// Types text one character (grapheme) at a time, like GPUI's <c>simulate_input</c>. ASCII characters go through key
    /// dispatch as keystrokes; other text (é, 日本, emoji) is committed through the text input handler like an IME would.
    /// <code>cx.SimulateInput("héllo 日本");</code>
    /// </summary>
    public void SimulateInput(string text, Window? window = null)
    {
        ThrowIfDisposed();
        var e = System.Globalization.StringInfo.GetTextElementEnumerator(text);
        while (e.MoveNext())
        {
            var g = (string)e.Current;
            if (g.Length == 1 && g[0] < 0x7f && g[0] >= 0x20)
            {
                char c = g[0];
                bool upper = char.IsAsciiLetterUpper(c);
                string key = c == ' ' ? "space" : char.ToLowerInvariant(c).ToString();
                SimulateKeystroke(new Keystroke(new Modifiers(Shift: upper), key, g), window);
            }
            else
            {
                Pw(window).InputHandler?.ReplaceTextInRange(null, g);
                RunUntilParked();
            }
        }
    }

    /// <summary>Simulates an IME composition step: replaces the marked text (or selection) with marked text, caret at its end
    /// unless selectedRange (relative to the new text) is given. Example: <c>cx.SimulateImeCompose("にほ")</c>.</summary>
    public void SimulateImeCompose(string markedText, Utf16Range? selectedRange = null, Window? window = null)
    {
        var h = Pw(window).InputHandler ?? throw new InvalidOperationException(NoHandler);
        h.ReplaceAndMarkTextInRange(null, markedText, selectedRange ?? new Utf16Range(markedText.Length, markedText.Length));
        RunUntilParked();
    }

    /// <summary>Simulates committing an IME composition with the final text (replaces the marked range). <code>cx.SimulateImeCompose("にほ"); cx.SimulateImeCommit("日本");</code></summary>
    public void SimulateImeCommit(string text, Window? window = null)
    {
        var h = Pw(window).InputHandler ?? throw new InvalidOperationException(NoHandler);
        h.ReplaceTextInRange(null, text);
        RunUntilParked();
    }

    const string NoHandler = "no text input handler is registered: focus an element that calls window.HandleInput(...) in paint (e.g. a TextInput) and draw a frame first";

    /// <summary>Moves the mouse to position (window logical px), optionally with a button held (dragging). <code>cx.SimulateMouseMove(new Point(40, 12)); // hover</code></summary>
    public DispatchEventResult SimulateMouseMove(Point position, MouseButton? pressed = null, Modifiers modifiers = default, Window? window = null)
    {
        var r = Pw(window).SimulateInput(new MouseMoveEvent(position, pressed, modifiers));
        RunUntilParked();
        return r;
    }

    /// <summary>Presses a mouse button at position. clickCount null = computed from the previous press as the desktop backends do: the
    /// same button within <see cref="DoubleClickInterval"/> and 4 px counts up (double/triple click). <code>cx.SimulateMouseDown(new Point(40, 12), MouseButton.Right);</code></summary>
    public DispatchEventResult SimulateMouseDown(Point position, MouseButton button = MouseButton.Left, Modifiers modifiers = default, int? clickCount = null, Window? window = null)
    {
        var pw = Pw(window);
        int count = clickCount ?? NextClickCount(position, button);
        _lastClickCount = count; _lastClickPos = position; _lastClickButton = button; _lastClickTime = Dispatcher.Now;
        var r = pw.SimulateInput(new MouseDownEvent(button, position, modifiers, count));
        RunUntilParked();
        return r;
    }

    /// <summary>Releases a mouse button at position (click count of the matching press). <code>cx.SimulateMouseUp(new Point(40, 12));</code></summary>
    public DispatchEventResult SimulateMouseUp(Point position, MouseButton button = MouseButton.Left, Modifiers modifiers = default, Window? window = null)
    {
        var r = Pw(window).SimulateInput(new MouseUpEvent(button, position, modifiers, Math.Max(1, _lastClickCount)));
        RunUntilParked();
        return r;
    }

    int NextClickCount(Point p, MouseButton button)
    {
        if (_lastClickPos is { } lp && _lastClickButton == button && Dispatcher.Now - _lastClickTime <= DoubleClickInterval
            && MathF.Abs(lp.X - p.X) <= 4 && MathF.Abs(lp.Y - p.Y) <= 4)
            return _lastClickCount + 1;
        return 1;
    }

    /// <summary>
    /// Clicks at position (window logical px): mouse move, down, up. Two calls at the same spot without advancing the clock
    /// make a double click (ClickCount 2). <code>cx.SimulateClick(new Point(20, 10));</code>
    /// </summary>
    public void SimulateClick(Point position, Modifiers modifiers = default, MouseButton button = MouseButton.Left, Window? window = null)
    {
        SimulateMouseMove(position, null, modifiers, window);
        SimulateMouseDown(position, button, modifiers, null, window);
        SimulateMouseUp(position, button, modifiers, window);
    }

    /// <summary>Drags with the left button from one point to another in steps (down, moves, up). <code>cx.SimulateDrag(new Point(10, 10), new Point(200, 10));</code></summary>
    public void SimulateDrag(Point from, Point to, int steps = 4, Window? window = null)
    {
        SimulateMouseMove(from, null, default, window);
        SimulateMouseDown(from, MouseButton.Left, default, 1, window);
        for (int i = 1; i <= steps; i++)
        {
            float t = i / (float)steps;
            SimulateMouseMove(new Point(from.X + (to.X - from.X) * t, from.Y + (to.Y - from.Y) * t), MouseButton.Left, default, window);
        }
        SimulateMouseUp(to, MouseButton.Left, default, window);
    }

    /// <summary>Scrolls by a pixel delta at position (positive Y = content moves down, i.e. scroll toward the top). <code>cx.SimulateScroll(new Point(50, 50), new Point(0, -120)); // scroll down 120 px</code></summary>
    public DispatchEventResult SimulateScroll(Point position, Point pixelDelta, Modifiers modifiers = default, Window? window = null)
    {
        var r = Pw(window).SimulateInput(new ScrollWheelEvent(position, new ScrollDelta(pixelDelta, true), modifiers));
        RunUntilParked();
        return r;
    }

    /// <summary>Simulates force-touch trackpad pressure at position (window logical px).
    /// <code>cx.SimulateMousePressure(new Point(20, 10), 1f, PressureStage.Force);</code></summary>
    public DispatchEventResult SimulateMousePressure(Point position, float pressure, PressureStage stage, Modifiers modifiers = default, Window? window = null)
    {
        var r = Pw(window).SimulateInput(new MousePressureEvent(position, pressure, stage, modifiers));
        RunUntilParked();
        return r;
    }

    /// <summary>Simulates a trackpad pinch at position; delta &gt; 0 zooms in. <code>cx.SimulatePinch(new Point(100, 100), 0.25f);</code></summary>
    public DispatchEventResult SimulatePinch(Point position, float delta, TouchPhase phase = TouchPhase.Moved, Modifiers modifiers = default, Window? window = null)
    {
        var r = Pw(window).SimulateInput(new PinchEvent(position, delta, modifiers, phase));
        RunUntilParked();
        return r;
    }

    /// <summary>Simulates files dragged in from the OS and hovering at position (FileDropEvent Entered + Pending). Nothing touches the
    /// file system. Follow with <see cref="SimulateFileDrop"/> or <see cref="SimulateFileDragExit"/>.
    /// <code>cx.SimulateFileDragOver(new Point(50, 50), ["/tmp/a.txt"]);</code></summary>
    public void SimulateFileDragOver(Point position, IReadOnlyList<string> paths, Window? window = null)
    {
        var pw = Pw(window);
        pw.SimulateInput(new FileDropEvent(FileDropPhase.Entered, position, new ExternalPaths(paths)));
        RunUntilParked();
        pw.SimulateInput(new FileDropEvent(FileDropPhase.Pending, position));
        RunUntilParked();
    }

    /// <summary>Simulates dropping files from the OS at position (Entered, Pending, Submit). Returns true when a drop target
    /// (<c>.OnDrop&lt;ExternalPaths&gt;</c>) took them. <code>Assert(cx.SimulateFileDrop(new Point(50, 50), ["/tmp/a.txt"]));</code></summary>
    public bool SimulateFileDrop(Point position, IReadOnlyList<string> paths, Window? window = null)
    {
        SimulateFileDragOver(position, paths, window);
        var r = Pw(window).SimulateInput(new FileDropEvent(FileDropPhase.Submit, position));
        RunUntilParked();
        return !r.Propagate;
    }

    /// <summary>Simulates an OS file drag leaving the window without a drop (cancels the drag). <code>cx.SimulateFileDragExit();</code></summary>
    public void SimulateFileDragExit(Window? window = null)
    {
        Pw(window).SimulateInput(new FileDropEvent(FileDropPhase.Exited, default));
        RunUntilParked();
    }

    /// <summary>Changes the held modifier keys (fires OnModifiersChanged listeners). <code>cx.SimulateModifiersChanged(Modifiers.Shift);</code></summary>
    public void SimulateModifiersChanged(Modifiers modifiers, Window? window = null)
    {
        Pw(window).SimulateInput(new ModifiersChangedEvent(modifiers));
        RunUntilParked();
    }

    /// <summary>Activates or deactivates the window (focus is blurred while inactive and restored on activation). <code>cx.SimulateWindowActivation(false); cx.SimulateWindowActivation(true);</code></summary>
    public void SimulateWindowActivation(bool active, Window? window = null)
    {
        Pw(window).SimulateActivation(active);
        RunUntilParked();
    }

    /// <summary>Dispatches an action from the focused element (or the root) as a key binding or menu would. Returns true if handled. <code>Assert(cx.DispatchAction(new SelectAll()));</code></summary>
    public bool DispatchAction(IAction action, Window? window = null)
    {
        var w = RequireWindow(window);
        bool handled = Update(app => w.DispatchActionNow(action, app));
        RunUntilParked();
        return handled;
    }

    /// <summary>Simulates choosing a menu item bound to action (goes through IPlatformBackend.OnMenuAction like a real menu). <code>cx.SimulateMenuAction(new Save());</code></summary>
    public void SimulateMenuAction(IAction action)
    {
        ThrowIfDisposed();
        Platform.SimulateMenuAction(action);
        RunUntilParked();
    }

    /// <summary>The text the private headless clipboard holds (never the system clipboard).</summary>
    public string? ClipboardText
    {
        get { ThrowIfDisposed(); return Platform.ReadClipboardText(); }
        set { ThrowIfDisposed(); Platform.WriteClipboardText(value ?? ""); }
    }

    /// <summary>Gives a parsed keystroke the character it would type (letters, digits, punctuation, space), like a keyboard.</summary>
    static Keystroke WithKeyChar(Keystroke k)
    {
        if (k.KeyChar is not null) return k;
        string? ch = k.Key switch
        {
            "space" => " ",
            { Length: 1 } s when s[0] >= 0x20 && s[0] < 0x7f => k.Modifiers.Shift && char.IsAsciiLetter(s[0]) ? s.ToUpperInvariant() : s,
            _ => null,
        };
        return ch is null ? k : k with { KeyChar = ch };
    }

    /// <summary>
    /// Starts recording the window's input with the virtual clock as the timestamp source. Text is redacted to
    /// lengths unless includeText. Stop with <c>window.StopRecording()</c>, then save <c>recording.ToJson()</c> as a fixture:
    /// <code>
    /// cx.StartRecording(includeText: true);
    /// cx.SimulateClick(new Point(20, 10));
    /// cx.SimulateKeystrokes("tab enter");
    /// var rec = cx.Window!.StopRecording()!;
    /// File.WriteAllText("tests/fixtures/input/my-flow.json", rec.ToJson());
    /// </code>
    /// </summary>
    public InputRecorder StartRecording(bool includeText = false, Window? window = null)
    {
        var w = RequireWindow(window);
        return w.StartRecording(new RecordingOptions { IncludeText = includeText, Clock = () => Dispatcher.Now });
    }

    /// <summary>
    /// Replays a recording into the window headlessly: advances the virtual clock to each event's timestamp, resolves
    /// mouse targets by GlobalElementId path (falling back to the recorded position), and sends raw platform input through
    /// the same path a real window uses. Redacted text is replayed as 'x' characters of the recorded length; redacted keystrokes
    /// are skipped (their text arrives through the following text event). Text redacted because it went to a secure field
    /// (<see cref="RecordedEvent.Secure"/>) cannot be typed back: such a recording is refused before any event is sent, unless the
    /// <see cref="Replay(InputRecording, ReplayOptions, Window?)"/> overload gives a placeholder. Focus/blur events (format version 2)
    /// focus the element with the recorded id through its tracked focus handle, or throw when the replayed window has none.
    /// Returns the replayed window's final focus element id, to compare with <see cref="InputRecording.FinalFocus"/>:
    /// <code>
    /// var rec = InputRecording.Parse(File.ReadAllText("tests/fixtures/input/dialog-focus-restore.json"));
    /// var cx = TestAppContext.New(); /* open the same view */
    /// Assert(cx.Replay(rec) == rec.FinalFocus);
    /// </code>
    /// </summary>
    public string? Replay(InputRecording recording, Window? window = null) => Replay(recording, new ReplayOptions(), window);

    /// <summary>Replays a recording with options (see <see cref="Replay(InputRecording, Window?)"/>), e.g.
    /// <c>cx.Replay(rec, new ReplayOptions { SecureTextPlaceholder = 'x' })</c> to type 'x' for each redacted unit of secure text.</summary>
    public string? Replay(InputRecording recording, ReplayOptions options, Window? window = null)
    {
        var w = RequireWindow(window);
        if (options.SecureTextPlaceholder is null)
        {
            int first = recording.Events.FindIndex(e => e.Secure && e.Redacted);
            if (first >= 0)
            {
                var e0 = recording.Events[first];
                int count = recording.Events.Count(e => e.Secure && e.Redacted);
                throw new InvalidOperationException(
                    $"the recording holds {count} event(s) of text typed into a secure field (first: event {first}, {e0.Kind} at {e0.TimeMs} ms, " +
                    $"{e0.TextLength} chars); the text was never recorded, so a replay cannot reproduce it. Replay with " +
                    "new ReplayOptions { SecureTextPlaceholder = 'x' } to type that character for each redacted unit instead.");
            }
        }
        var pw = Pw(w);
        if (pw.ContentSize != recording.WindowSize) { pw.SimulateResize(recording.WindowSize, pw.ScaleFactor); RunUntilParked(); }
        double clock = 0;
        foreach (var e in recording.Events)
        {
            if (e.TimeMs > clock) { AdvanceClock(TimeSpan.FromMilliseconds(e.TimeMs - clock)); clock = e.TimeMs; }
            w.Draw();
            switch (e.Kind)
            {
                case RecordedKind.MouseMove: pw.SimulateInput(new MouseMoveEvent(Resolve(e), e.Button, e.Modifiers)); break;
                case RecordedKind.MouseDown: pw.SimulateInput(new MouseDownEvent(e.Button ?? MouseButton.Left, Resolve(e), e.Modifiers, Math.Max(1, e.ClickCount))); break;
                case RecordedKind.MouseUp: pw.SimulateInput(new MouseUpEvent(e.Button ?? MouseButton.Left, Resolve(e), e.Modifiers, Math.Max(1, e.ClickCount))); break;
                case RecordedKind.MouseExit: pw.SimulateInput(new MouseExitEvent(e.Position ?? default, e.Button, e.Modifiers)); break;
                case RecordedKind.Scroll: pw.SimulateInput(new ScrollWheelEvent(Resolve(e), new ScrollDelta(e.Delta ?? default, e.Precise), e.Modifiers)); break;
                case RecordedKind.KeyDown or RecordedKind.KeyUp:
                    if (e.Redacted || e.Keystroke is null) break;
                    var k = Keystroke.Parse(e.Keystroke) with { KeyChar = e.KeyChar };
                    pw.SimulateInput(e.Kind == RecordedKind.KeyDown ? new KeyDownEvent(k) : new KeyUpEvent(k));
                    break;
                case RecordedKind.Modifiers: pw.SimulateInput(new ModifiersChangedEvent(e.Modifiers)); break;
                case RecordedKind.Text: pw.InputHandler?.ReplaceTextInRange(null, TextOf(e, options)); break;
                case RecordedKind.MarkedText:
                    var marked = TextOf(e, options);
                    pw.InputHandler?.ReplaceAndMarkTextInRange(null, marked, new Utf16Range(marked.Length, marked.Length));
                    break;
                case RecordedKind.Unmark: pw.InputHandler?.UnmarkText(); break;
                case RecordedKind.Action:
                    var action = Update(app => app.ActionRegistry.Build(e.Action ?? throw new FormatException("action event without a name")));
                    Update(app => w.DispatchActionNow(action, app));
                    break;
                case RecordedKind.Resize: if (e.Size is { } s) pw.SimulateResize(s, pw.ScaleFactor); break;
                case RecordedKind.Activate: pw.SimulateActivation(e.Active); break;
                case RecordedKind.Focus:
                    var target = e.Target ?? throw new FormatException($"focus event at {e.TimeMs} ms has no target");
                    if (!Update(app => w.FocusElementById(target)))
                        throw new InvalidOperationException($"focus event at {e.TimeMs} ms: the replayed window has no element '{target}' with a " +
                            "tracked focus handle (.TrackFocus) in the last frame, so keyboard focus cannot be restored");
                    break;
                case RecordedKind.Blur: Update(app => { w.Blur(); return true; }); break;
            }
            RunUntilParked();
        }
        w.Draw();
        return w.FocusedElementId;

        Point Resolve(RecordedEvent e)
        {
            if (e.Target is { } t && e.TargetOffset is { } off && w.BoundsOfElement(t) is { } b) return b.Origin + off;
            return e.Position ?? throw new FormatException($"{e.Kind} event at {e.TimeMs} ms has no position or resolvable target");
        }
        static string TextOf(RecordedEvent e, ReplayOptions o) =>
            e.Text ?? new string(e.Secure ? o.SecureTextPlaceholder ?? 'x' : 'x', e.TextLength);
    }
}
