// How input reaches the app and how time and frames advance. Headless (default) drives a
// TestAppContext on the virtual clock; the real-window driver (Gpx.Testing.Mac) posts events into the app's own NSWindow.
using Gpx.Headless;

namespace Gpx.Testing;

/// <summary>Where a session runs. Recorded in every artifact's metadata.</summary>
public enum UiTestMode
{
    /// <summary>Deterministic headless platform: virtual clock, software raster, private clipboard. Proves app logic, layout,
    /// semantics, focus and input dispatch in Gpx; proves nothing about the OS (see docs/TESTING.md).</summary>
    Headless,
    /// <summary>A real platform window in background mode (Mac: GPX_NO_ACTIVATE=1), events synthesized into that window only.</summary>
    RealWindow,
}

/// <summary>Facts only a real window can report (OS-level state). Available only in real-window mode.</summary>
/// <param name="Platform">Platform name (e.g. "macos-appkit-metal").</param>
/// <param name="ScaleFactor">Backing scale factor the OS gave the window.</param>
/// <param name="IsActive">Whether the OS reports the window as active (key). Background runs normally report false.</param>
/// <param name="IsVisible">Whether the OS reports the window as visible (ordered in).</param>
/// <param name="Renderer">Renderer and backend in use.</param>
public sealed record RealWindowInfo(string Platform, float ScaleFactor, bool IsActive, bool IsVisible, string Renderer);

/// <summary>
/// Drives one window for a <see cref="UiSession"/>: frames, time, input and clipboard. <see cref="UiSession.Headless(TestAppContext, Window?, UiTestOptions?)"/>
/// uses the headless driver (default); <c>Gpx.Testing.Mac.MacRealWindowDriver</c> drives a real macOS window. The driver protocol
/// (input, frames, clock, clipboard, capture) is internal to Gpx.Testing and its repo drivers, so new protocol members can be added
/// without breaking anyone; implementations must deliver input only to their own window.
/// </summary>
public abstract class UiDriver : IDisposable
{
    /// <summary>Headless or real window.</summary>
    public abstract UiTestMode Mode { get; }
    /// <summary>The window under test.</summary>
    public abstract Window Window { get; }
    /// <summary>The app.</summary>
    public abstract App App { get; }
    /// <summary>Runs queued work and pending frames until idle, without letting time pass on purpose.</summary>
    internal abstract void Settle();
    /// <summary>One retry frame: headless advances the virtual clock by step and settles; a real window pumps its run loop once
    /// and draws.</summary>
    internal abstract void Step(TimeSpan step);
    /// <summary>Draws a full frame now, so the accessibility tree and hit testing reflect the current state.</summary>
    internal abstract void Draw();
    /// <summary>The clock waits are measured on (virtual in headless).</summary>
    internal abstract TimeSpan Now { get; }
    /// <summary>True when <see cref="Now"/> is a virtual clock (deterministic timestamps).</summary>
    internal virtual bool IsVirtualClock => false;
    /// <summary>Moves the pointer (or drags with a held button).</summary>
    internal abstract void MouseMove(Point position, MouseButton? pressed, Modifiers modifiers);
    /// <summary>Presses a button with an explicit click count.</summary>
    internal abstract void MouseDown(Point position, MouseButton button, Modifiers modifiers, int clickCount);
    /// <summary>Releases a button with an explicit click count.</summary>
    internal abstract void MouseUp(Point position, MouseButton button, Modifiers modifiers, int clickCount);
    /// <summary>Presses and releases button at position count times (at least once), with click counts 1, 2, ….</summary>
    internal void Click(Point position, MouseButton button, Modifiers modifiers, int count)
    {
        for (int i = 1; i <= Math.Max(1, count); i++) { MouseDown(position, button, modifiers, i); MouseUp(position, button, modifiers, i); }
    }
    /// <summary>Scrolls by a pixel delta at position.</summary>
    internal abstract void Scroll(Point position, Point pixelDelta, Modifiers modifiers);
    /// <summary>Sends keystrokes in keymap syntax, space separated ("cmd-k", "shift-down shift-down").</summary>
    internal abstract void Keystrokes(string keystrokes);
    /// <summary>Types text: ASCII as keystrokes (key dispatch, then the input handler), other text as an IME commit.</summary>
    internal abstract void TypeText(string text);
    /// <summary>Commits text through the focused element's input handler (the IME insertText path), replacing range (null: the
    /// selection or marked text).</summary>
    internal abstract void CommitText(Utf16Range? range, string text);
    /// <summary>Length (UTF-16) of the text in the focused element's input handler, or null when nothing accepts text.</summary>
    internal abstract int? FocusedTextLength();
    /// <summary>Reads the private clipboard the driver owns (never the user's general pasteboard).</summary>
    internal abstract string? ReadClipboard();
    /// <summary>Writes the private clipboard the driver owns.</summary>
    internal abstract void WriteClipboard(string text);
    /// <summary>Clock for input recording timestamps.</summary>
    internal abstract Func<TimeSpan> RecordingClock { get; }
    /// <summary>Whether recording must pass RecordingOptions.AllowRealInput (true for real platform windows).</summary>
    internal virtual bool RecordingNeedsRealInputConsent => Mode == UiTestMode.RealWindow;
    /// <summary>CPU raster of the last frame, or null with <see cref="CaptureUnavailableReason"/>.</summary>
    internal virtual RgbaImage? Capture() => null;
    /// <summary>Why <see cref="Capture"/> returns null in this driver.</summary>
    internal virtual string CaptureUnavailableReason => "this driver has no render capture";
    /// <summary>Advances the virtual clock (headless only).</summary>
    internal virtual void AdvanceClock(TimeSpan by) => throw new ModeBoundaryException(
        "AdvanceClock needs the headless virtual clock; a real window runs on wall time. Wait on a condition with UiSession.WaitFor or Expect(...) instead.");
    /// <summary>OS facts about the real window (null in headless).</summary>
    internal virtual RealWindowInfo? RealWindowInfo => null;
    /// <summary>Releases what the driver opened.</summary>
    public virtual void Dispose() { }
}

/// <summary>
/// The default driver: a window of a <see cref="TestAppContext"/> (deterministic headless platform). Input goes through the same
/// platform callback path a real window uses (HeadlessWindow.SimulateInput, the window's input handler); time is the virtual
/// clock; the clipboard is the headless platform's private one; capture is the software rasterizer.
/// </summary>
internal sealed class HeadlessDriver : UiDriver
{
    readonly TestAppContext _cx;
    readonly Window _window;

    /// <summary>Drives window (default: the context's last opened window).</summary>
    public HeadlessDriver(TestAppContext cx, Window? window = null)
    {
        _cx = cx ?? throw new ArgumentNullException(nameof(cx));
        _window = window ?? cx.Window ?? throw new InvalidOperationException("the TestAppContext has no window: open one first (cx.OpenWindow / cx.AddWindowView)");
        if (!cx.App.Windows.Contains(_window))
            throw new ArgumentException("The window must be open in the supplied TestAppContext. Use the context that owns the window.", nameof(window));
    }

    /// <summary>The headless app context.</summary>
    public TestAppContext Context => _cx;
    /// <inheritdoc/>
    public override UiTestMode Mode => UiTestMode.Headless;
    /// <inheritdoc/>
    public override Window Window => _window;
    /// <inheritdoc/>
    public override App App => _cx.App;
    /// <inheritdoc/>
    internal override void Settle() => _cx.RunUntilParked();
    /// <inheritdoc/>
    internal override void Step(TimeSpan step) => _cx.AdvanceClock(step);
    /// <inheritdoc/>
    internal override void Draw() { _cx.RunUntilParked(); _cx.Draw(_window); }
    /// <inheritdoc/>
    internal override TimeSpan Now => _cx.Dispatcher.Now;
    /// <inheritdoc/>
    internal override bool IsVirtualClock => true;
    /// <inheritdoc/>
    internal override void MouseMove(Point position, MouseButton? pressed, Modifiers modifiers) => _cx.SimulateMouseMove(position, pressed, modifiers, _window);
    /// <inheritdoc/>
    internal override void MouseDown(Point position, MouseButton button, Modifiers modifiers, int clickCount) => _cx.SimulateMouseDown(position, button, modifiers, clickCount, _window);
    /// <inheritdoc/>
    internal override void MouseUp(Point position, MouseButton button, Modifiers modifiers, int clickCount) => _cx.SimulateMouseUp(position, button, modifiers, _window);
    /// <inheritdoc/>
    internal override void Scroll(Point position, Point pixelDelta, Modifiers modifiers) => _cx.SimulateScroll(position, pixelDelta, modifiers, _window);
    /// <inheritdoc/>
    internal override void Keystrokes(string keystrokes) => _cx.SimulateKeystrokes(keystrokes, _window);
    /// <inheritdoc/>
    internal override void TypeText(string text) => _cx.SimulateInput(text, _window);
    /// <inheritdoc/>
    internal override void CommitText(Utf16Range? range, string text)
    {
        var h = _cx.PlatformWindow(_window).InputHandler ?? throw new LocatorException(NoHandler);
        h.ReplaceTextInRange(range, text);
        _cx.RunUntilParked();
    }
    /// <inheritdoc/>
    internal override int? FocusedTextLength()
    {
        if (_cx.PlatformWindow(_window).InputHandler is not { } h) return null;
        return h.TextForRange(new Utf16Range(0, int.MaxValue / 2), out var adj) is { } s ? s.Length : adj.End - adj.Start;
    }
    /// <inheritdoc/>
    internal override string? ReadClipboard() => _cx.ClipboardText;
    /// <inheritdoc/>
    internal override void WriteClipboard(string text) => _cx.ClipboardText = text;
    /// <inheritdoc/>
    internal override Func<TimeSpan> RecordingClock => () => _cx.Dispatcher.Now;
    /// <inheritdoc/>
    internal override RgbaImage? Capture() { _cx.Draw(_window); return _cx.Capture(_window); }
    /// <inheritdoc/>
    internal override string CaptureUnavailableReason => "the headless window has not presented a frame";
    /// <inheritdoc/>
    internal override void AdvanceClock(TimeSpan by) => _cx.AdvanceClock(by);

    internal const string NoHandler = "no element accepts text input: focus a text field first (its element must call window.HandleInput in paint)";
}
