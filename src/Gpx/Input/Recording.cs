// Opt-in, deterministic input record/replay. Records only what reaches this
// window's own input dispatch (platform callbacks or synthetic test input): no global hooks, no screen or clipboard capture.
// Typed text is redacted to lengths unless RecordingOptions.IncludeText (fixture/demo mode) is set. Mouse events carry the
// GlobalElementId path of the element under the pointer plus the offset inside it, so replays survive layout shifts.
// Serialization uses Utf8JsonWriter/JsonDocument only (Native AOT safe, no reflection).
using System.Diagnostics;
using System.Text;
using System.Text.Json;

namespace Gpx;

/// <summary>Options for <see cref="Window.StartRecording"/>.</summary>
public sealed class RecordingOptions
{
    /// <summary>Record typed/committed text verbatim (fixtures and demos only). Off: text is stored as its length and printable
    /// keystrokes without ctrl/cmd are stored as "redacted". Text that goes to a secure field (an element marked
    /// <c>.AriaSecure()</c>, e.g. <c>TextInput.Secure</c>, or an input handler whose <see cref="IElementInputHandler.IsSecure"/> is
    /// true) is always stored redacted, with <see cref="RecordedEvent.Secure"/> set, whatever this says.</summary>
    public bool IncludeText { get; init; }
    /// <summary>Dev-only consent to record a real (non-headless) platform window. Without it StartRecording throws there.</summary>
    public bool AllowRealInput { get; init; }
    /// <summary>Monotonic clock for timestamps (default: a Stopwatch started with the recording). Tests pass the virtual clock.</summary>
    public Func<TimeSpan>? Clock { get; init; }
}

/// <summary>Kind of a recorded input event.</summary>
public enum RecordedKind
{
    /** <summary>Pointer moved.</summary> */ MouseMove, /** <summary>Button pressed.</summary> */ MouseDown, /** <summary>Button released.</summary> */ MouseUp,
    /** <summary>Pointer left the window.</summary> */ MouseExit, /** <summary>Wheel/trackpad scroll.</summary> */ Scroll,
    /** <summary>Key pressed.</summary> */ KeyDown, /** <summary>Key released.</summary> */ KeyUp, /** <summary>Modifier keys changed.</summary> */ Modifiers,
    /** <summary>Text committed through the input handler.</summary> */ Text, /** <summary>IME composition text.</summary> */ MarkedText,
    /** <summary>IME composition ended.</summary> */ Unmark, /** <summary>Action dispatched from code or a menu.</summary> */ Action,
    /** <summary>Window content resized.</summary> */ Resize, /** <summary>Window activated or deactivated.</summary> */ Activate,
    /** <summary>Keyboard focus moved to <see cref="RecordedEvent.Target"/> outside window input (code, an accessibility Focus
    /// action, a test tool's focus step). Format version 2.</summary> */ Focus,
    /** <summary>Keyboard focus was removed (Window.Blur) outside window input. Format version 2.</summary> */ Blur,
}

/// <summary>Options for replaying an <see cref="InputRecording"/> (TestAppContext.Replay).</summary>
public sealed class ReplayOptions
{
    /// <summary>Character typed for each UTF-16 unit of text that was redacted because it went to a secure field
    /// (<see cref="RecordedEvent.Secure"/>). Null (default): the replay refuses such a recording before sending any event, because it
    /// cannot type the secret and would end in a different state. Text redacted only because
    /// <see cref="RecordingOptions.IncludeText"/> was off always replays as 'x' placeholders.</summary>
    public char? SecureTextPlaceholder { get; init; }
}

/// <summary>One recorded event. Only the fields that matter for its <see cref="Kind"/> are set.</summary>
public sealed class RecordedEvent
{
    /// <summary>Milliseconds since the recording started (monotonic).</summary>
    public double TimeMs { get; init; }
    /// <summary>What happened.</summary>
    public RecordedKind Kind { get; init; }
    /// <summary>Pointer position (window logical px) for mouse/scroll events.</summary>
    public Point? Position { get; init; }
    /// <summary>GlobalElementId path ("root/list/row-3") of the topmost element with an id under the pointer.</summary>
    public string? Target { get; init; }
    /// <summary>Pointer offset inside <see cref="Target"/>'s bounds.</summary>
    public Point? TargetOffset { get; init; }
    /// <summary>Mouse button for down/up; the held button for moves.</summary>
    public MouseButton? Button { get; init; }
    /// <summary>Click count for mouse down/up.</summary>
    public int ClickCount { get; init; }
    /// <summary>Modifier keys.</summary>
    public Modifiers Modifiers { get; init; }
    /// <summary>Keystroke text form ("cmd-s"), or null when redacted.</summary>
    public string? Keystroke { get; init; }
    /// <summary>The character the keystroke types (only when text is included).</summary>
    public string? KeyChar { get; init; }
    /// <summary>The text of a Text/MarkedText event (only when text is included).</summary>
    public string? Text { get; init; }
    /// <summary>Length in UTF-16 units of redacted text (or of the key's character).</summary>
    public int TextLength { get; init; }
    /// <summary>True when the text/keystroke was not recorded.</summary>
    public bool Redacted { get; init; }
    /// <summary>True when the event was redacted because it went to a secure field (always redacted, even with IncludeText).
    /// Replay refuses it unless <see cref="ReplayOptions.SecureTextPlaceholder"/> is set. Format version 2.</summary>
    public bool Secure { get; init; }
    /// <summary>Scroll delta and whether it is in pixels (precise) or lines.</summary>
    public Point? Delta { get; init; }
    /// <inheritdoc cref="Delta"/>
    public bool Precise { get; init; }
    /// <summary>Registered action name for Action events.</summary>
    public string? Action { get; init; }
    /// <summary>Window content size for Resize.</summary>
    public Size? Size { get; init; }
    /// <summary>Window active state for Activate.</summary>
    public bool Active { get; init; }
}

/// <summary>A finished recording: window size, events, and the final focus to check a replay against.</summary>
public sealed class InputRecording
{
    /// <summary>Newest format version this build reads and writes. 1: the original events. 2: adds focus/blur events and the
    /// per-event "secure" flag. ToJson writes the lowest version that can hold the events (a recording without version-2 content
    /// stays version 1, readable by older builds); Parse reads every version up to this one and rejects newer ones.</summary>
    public const int CurrentVersion = 2;

    /// <summary>Format version (as parsed, or 1 for a new recording; ToJson raises it to what the events need).</summary>
    public int Version { get; init; } = 1;

    /// <summary>The format version the events need: 2 when there is a focus/blur event or a secure-redacted event, else 1.</summary>
    public int RequiredVersion => Events.Exists(e => e.Kind is RecordedKind.Focus or RecordedKind.Blur || e.Secure) ? 2 : 1;
    /// <summary>Window content size when recording started.</summary>
    public Size WindowSize { get; init; }
    /// <summary>Whether text was recorded verbatim.</summary>
    public bool IncludeText { get; init; }
    /// <summary>The events in order.</summary>
    public List<RecordedEvent> Events { get; init; } = [];
    /// <summary>GlobalElementId path of the element whose focus handle was focused at the end (null: nothing / no id).</summary>
    public string? FinalFocus { get; set; }
    /// <summary>Key-context path at the end (see Window.KeyContextPath).</summary>
    public string? FinalDispatchPath { get; set; }

    /// <summary>Serializes to the fixture JSON format ("gpx-input-recording").</summary>
    public string ToJson()
    {
        var buf = new MemoryStream();
        using (var w = new Utf8JsonWriter(buf, new JsonWriterOptions { Indented = true }))
        {
            w.WriteStartObject();
            w.WriteString("format", "gpx-input-recording");
            w.WriteNumber("version", Math.Max(Version, RequiredVersion));
            w.WriteStartObject("window"); w.WriteNumber("width", WindowSize.Width); w.WriteNumber("height", WindowSize.Height); w.WriteEndObject();
            w.WriteBoolean("includeText", IncludeText);
            if (FinalFocus is not null) w.WriteString("finalFocus", FinalFocus);
            if (FinalDispatchPath is not null) w.WriteString("finalDispatchPath", FinalDispatchPath);
            w.WriteStartArray("events");
            foreach (var e in Events) WriteEvent(w, e);
            w.WriteEndArray();
            w.WriteEndObject();
        }
        return Encoding.UTF8.GetString(buf.ToArray());
    }

    static void WriteEvent(Utf8JsonWriter w, RecordedEvent e)
    {
        w.WriteStartObject();
        w.WriteNumber("t", Math.Round(e.TimeMs, 3));
        w.WriteString("type", KindName(e.Kind));
        if (e.Position is { } p) { w.WriteNumber("x", p.X); w.WriteNumber("y", p.Y); }
        if (e.Target is not null) w.WriteString("target", e.Target);
        if (e.TargetOffset is { } o) { w.WriteNumber("tx", o.X); w.WriteNumber("ty", o.Y); }
        if (e.Button is { } b) w.WriteString("button", b.ToString().ToLowerInvariant());
        if (e.ClickCount > 0) w.WriteNumber("clicks", e.ClickCount);
        if (e.Modifiers.Any) w.WriteString("mods", ModsText(e.Modifiers));
        if (e.Keystroke is not null) w.WriteString("keystroke", e.Keystroke);
        if (e.KeyChar is not null) w.WriteString("keyChar", e.KeyChar);
        if (e.Text is not null) w.WriteString("text", e.Text);
        if (e.Redacted) { w.WriteBoolean("redacted", true); w.WriteNumber("length", e.TextLength); }
        if (e.Secure) w.WriteBoolean("secure", true);
        if (e.Delta is { } d) { w.WriteNumber("dx", d.X); w.WriteNumber("dy", d.Y); w.WriteBoolean("precise", e.Precise); }
        if (e.Action is not null) w.WriteString("action", e.Action);
        if (e.Size is { } s) { w.WriteNumber("width", s.Width); w.WriteNumber("height", s.Height); }
        if (e.Kind == RecordedKind.Activate) w.WriteBoolean("active", e.Active);
        w.WriteEndObject();
    }

    static readonly (RecordedKind Kind, string Name)[] Names =
    [
        (RecordedKind.MouseMove, "mouse_move"), (RecordedKind.MouseDown, "mouse_down"), (RecordedKind.MouseUp, "mouse_up"),
        (RecordedKind.MouseExit, "mouse_exit"), (RecordedKind.Scroll, "scroll"), (RecordedKind.KeyDown, "key_down"),
        (RecordedKind.KeyUp, "key_up"), (RecordedKind.Modifiers, "modifiers"), (RecordedKind.Text, "text"),
        (RecordedKind.MarkedText, "marked_text"), (RecordedKind.Unmark, "unmark"), (RecordedKind.Action, "action"),
        (RecordedKind.Resize, "resize"), (RecordedKind.Activate, "activate"), (RecordedKind.Focus, "focus"), (RecordedKind.Blur, "blur"),
    ];
    static string KindName(RecordedKind k) => Array.Find(Names, n => n.Kind == k).Name;
    static RecordedKind ParseKind(string s)
    {
        foreach (var n in Names) if (n.Name == s) return n.Kind;
        throw new FormatException($"unknown recorded event type '{s}' (known: {string.Join(", ", Names.Select(n => n.Name))})");
    }
    static string ModsText(Modifiers m) => new Keystroke(m, "").ToString().TrimEnd('-');
    static Modifiers ParseMods(string? s) => s is null ? default : global::Gpx.Keystroke.Parse(s + "-x").Modifiers;

    /// <summary>Parses fixture JSON written by <see cref="ToJson"/>. Throws FormatException for text that is not JSON, a missing or
    /// mistyped header field (format, version, window, events, ...) and, with the offending event index, a bad event.</summary>
    public static InputRecording Parse(string json)
    {
        JsonDocument doc;
        try { doc = JsonDocument.Parse(json, new JsonDocumentOptions { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip }); }
        catch (JsonException e) { throw new FormatException("input recording is not JSON: " + e.Message, e); }
        using var _ = doc;
        var root = doc.RootElement;
        if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("format", out var fmt) || fmt.ValueKind != JsonValueKind.String ||
            fmt.GetString() != "gpx-input-recording")
            throw new FormatException("not a Gpx input recording (missing \"format\": \"gpx-input-recording\")");
        // GetProperty threw KeyNotFoundException and Get* InvalidOperationException for a missing or mistyped field.
        int version = Field(root, "version", JsonValueKind.Number).GetInt32();
        if (version < 1 || version > CurrentVersion)
            throw new FormatException($"input recording version {version} is not supported: this build reads versions 1 to {CurrentVersion}" +
                (version > CurrentVersion ? " (the file was written by a newer Gpx)" : ""));
        var win = Field(root, "window", JsonValueKind.Object);
        var rec = new InputRecording
        {
            Version = version,
            WindowSize = new Size(Field(win, "width", JsonValueKind.Number).GetSingle(), Field(win, "height", JsonValueKind.Number).GetSingle()),
            IncludeText = Optional(root, "includeText", JsonValueKind.True, JsonValueKind.False)?.GetBoolean() ?? false,
            FinalFocus = Optional(root, "finalFocus", JsonValueKind.String, JsonValueKind.Null)?.GetString(),
            FinalDispatchPath = Optional(root, "finalDispatchPath", JsonValueKind.String, JsonValueKind.Null)?.GetString(),
        };
        int i = 0;
        foreach (var e in Field(root, "events", JsonValueKind.Array).EnumerateArray())
        {
            try { rec.Events.Add(ParseEvent(e)); }
            catch (Exception ex) when (ex is not FormatException) { throw new FormatException($"event {i}: {ex.Message}"); }
            i++;
        }
        return rec;
    }

    static JsonElement Field(JsonElement obj, string name, JsonValueKind kind) =>
        obj.TryGetProperty(name, out var v) && v.ValueKind == kind ? v
        : throw new FormatException($"input recording {(obj.TryGetProperty(name, out _) ? "has a mistyped" : "has no")} \"{name}\" ({kind} expected)");

    static JsonElement? Optional(JsonElement obj, string name, JsonValueKind kind, JsonValueKind orKind) =>
        !obj.TryGetProperty(name, out var v) ? null
        : v.ValueKind == kind || v.ValueKind == orKind ? v
        : throw new FormatException($"input recording has a mistyped \"{name}\" ({kind} expected)");

    static RecordedEvent ParseEvent(JsonElement e)
    {
        string? S(string n) => e.TryGetProperty(n, out var v) ? v.GetString() : null;
        float? F(string n) => e.TryGetProperty(n, out var v) ? v.GetSingle() : null;
        bool B(string n) => e.TryGetProperty(n, out var v) && v.GetBoolean();
        var kind = ParseKind(S("type") ?? throw new FormatException("event without \"type\""));
        return new RecordedEvent
        {
            TimeMs = e.TryGetProperty("t", out var t) ? t.GetDouble() : 0,
            Kind = kind,
            Position = F("x") is { } x && F("y") is { } y ? new Point(x, y) : null,
            Target = S("target"),
            TargetOffset = F("tx") is { } tx && F("ty") is { } ty ? new Point(tx, ty) : null,
            Button = S("button") is { } b ? Enum.Parse<MouseButton>(b, ignoreCase: true) : null,
            ClickCount = e.TryGetProperty("clicks", out var c) ? c.GetInt32() : 0,
            Modifiers = ParseMods(S("mods")),
            Keystroke = S("keystroke"),
            KeyChar = S("keyChar"),
            Text = S("text"),
            Redacted = B("redacted"),
            Secure = B("secure"),
            TextLength = e.TryGetProperty("length", out var l) ? l.GetInt32() : 0,
            Delta = F("dx") is { } dx && F("dy") is { } dy ? new Point(dx, dy) : null,
            Precise = B("precise"),
            Action = S("action"),
            Size = kind == RecordedKind.Resize && F("width") is { } w && F("height") is { } h ? new Size(w, h) : null,
            Active = B("active"),
        };
    }
}

/// <summary>Collects events while a recording is running (see <see cref="Window.StartRecording"/>).</summary>
public sealed class InputRecorder
{
    readonly Func<TimeSpan> _clock;
    readonly TimeSpan _start;
    internal readonly RecordingOptions Options;
    internal readonly InputRecording Recording;
    internal Size LastSize;

    internal InputRecorder(RecordingOptions options, Size windowSize)
    {
        Options = options;
        if (options.Clock is { } clock) _clock = clock;
        else { var sw = Stopwatch.StartNew(); _clock = () => sw.Elapsed; }
        _start = _clock();
        Recording = new InputRecording { WindowSize = windowSize, IncludeText = options.IncludeText };
        LastSize = windowSize;
    }

    /// <summary>Events recorded so far.</summary>
    public IReadOnlyList<RecordedEvent> Events => Recording.Events;

    internal double Now => (_clock() - _start).TotalMilliseconds;
    internal void Add(RecordedEvent e) => Recording.Events.Add(e);
}

public sealed partial class Window
{
    InputRecorder? _recorder;
    int _inputDepth;

    /// <summary>The running recording, or null.</summary>
    public InputRecorder? Recorder => _recorder;

    /// <summary>
    /// Starts recording this window's input. Opt-in and local: only events delivered to this window are recorded; text is
    /// redacted to lengths unless <see cref="RecordingOptions.IncludeText"/>, and text sent to a secure field is redacted always.
    /// Focus changes made outside window input (code, accessibility Focus action) are recorded as focus/blur events. On a real platform window it requires
    /// <see cref="RecordingOptions.AllowRealInput"/>. Stop with <see cref="StopRecording"/> and save <see cref="InputRecording.ToJson"/>.
    /// </summary>
    /// <param name="options">Recording options, or null for the defaults.</param>
    /// <returns>The new recorder, also available as <see cref="Recorder"/>. A recording already running stops collecting
    /// events, and <see cref="StopRecording"/> no longer returns it.</returns>
    /// <exception cref="InvalidOperationException">Called off the UI thread, or the platform requires consent and
    /// <see cref="RecordingOptions.AllowRealInput"/> is false.</exception>
    public InputRecorder StartRecording(RecordingOptions? options = null)
    {
        _core.CheckThread("Window.StartRecording");
        options ??= new RecordingOptions();
        if (_core.Platform.RequiresRecordingConsent && !options.AllowRealInput)
            throw new InvalidOperationException("Recording a real window's input needs explicit dev-only consent: " +
                "StartRecording(new RecordingOptions { AllowRealInput = true }). Text stays redacted unless IncludeText = true.");
        return _recorder = new InputRecorder(options, ViewportSize);
    }

    /// <summary>Stops the recording and returns it with the final focus (element id path) and dispatch path filled in.</summary>
    /// <returns>The finished recording, or null when none was running.</returns>
    /// <exception cref="InvalidOperationException">Called off the UI thread.</exception>
    public InputRecording? StopRecording()
    {
        _core.CheckThread("Window.StopRecording");
        if (_recorder is not { } r) return null;
        _recorder = null;
        r.Recording.FinalFocus = FocusedElementId;
        r.Recording.FinalDispatchPath = KeyContextPath();
        return r.Recording;
    }

    /// <summary>Key contexts from the root to the focused element, e.g. "Workspace > Editor mode=full" (no process-specific ids,
    /// so it is stable across runs and fit for fixtures).</summary>
    /// <returns>The non-empty contexts of the last drawn frame joined with " > "; an empty string when there are none.</returns>
    public string KeyContextPath() => string.Join(" > ", ContextStack().Select(c => c.ToString()).Where(s => s.Length > 0));

    /// <summary>GlobalElementId path ("root/dialog/ok") of the element tracking the focused handle, or null.</summary>
    public string? FocusedElementId => FocusedHandle is { } f && _renderedInput.FocusOwners.TryGetValue(f.Id, out var g) ? g.ToString() : null;

    internal void SetHitboxOwner(HitboxId hitbox, GlobalElementId id) => _nextInput.HitboxOwners[hitbox] = id;
    internal void SetFocusOwner(FocusId focus, GlobalElementId id) => _nextInput.FocusOwners[focus] = id;

    /// <summary>Bounds of the element with this GlobalElementId path in the last frame (elements that registered a hitbox).</summary>
    /// <param name="globalId">A GlobalElementId path such as "root/dialog/ok".</param>
    /// <returns>The first matching hitbox's bounds in window coordinates (logical pixels), or null when no element with that path
    /// registered a hitbox.</returns>
    public Bounds? BoundsOfElement(string globalId)
    {
        foreach (var h in _renderedInput.Hitboxes)
            if (_renderedInput.HitboxOwners.TryGetValue(h.Id, out var g) && g.ToString() == globalId) return h.Bounds;
        return null;
    }

    (string? Target, Point? Offset) TargetAt(Point p)
    {
        var hit = HitTest.Compute(_renderedInput.Hitboxes, p);
        foreach (var id in hit.Ids.Take(hit.HoverCount))
            if (_renderedInput.HitboxOwners.TryGetValue(id, out var g))
                foreach (var h in _renderedInput.Hitboxes)
                    if (h.Id == id) return (g.ToString(), p - h.Bounds.Origin);
        return (null, null);
    }

    void RecordInput(PlatformInput e)
    {
        if (_recorder is not { } r) return;
        double t = r.Now;
        bool text = r.Options.IncludeText;
        RecordedEvent? ev = e switch
        {
            MouseMoveEvent m => Mouse(RecordedKind.MouseMove, m.Position, m.PressedButton, 0, m.Modifiers),
            MouseDownEvent d => Mouse(RecordedKind.MouseDown, d.Position, d.Button, d.ClickCount, d.Modifiers),
            MouseUpEvent u => Mouse(RecordedKind.MouseUp, u.Position, u.Button, u.ClickCount, u.Modifiers),
            MouseExitEvent x => new RecordedEvent { TimeMs = t, Kind = RecordedKind.MouseExit, Position = x.Position, Modifiers = x.Modifiers },
            ScrollWheelEvent s => Scroll(s),
            KeyDownEvent k => Key(RecordedKind.KeyDown, k.Keystroke),
            KeyUpEvent k => Key(RecordedKind.KeyUp, k.Keystroke),
            ModifiersChangedEvent mc => new RecordedEvent { TimeMs = t, Kind = RecordedKind.Modifiers, Modifiers = mc.Modifiers },
            _ => null,
        };
        if (ev is not null) r.Add(ev);

        RecordedEvent Mouse(RecordedKind kind, Point p, MouseButton? button, int clicks, Modifiers mods)
        {
            var (target, off) = TargetAt(p);
            return new RecordedEvent { TimeMs = t, Kind = kind, Position = p, Target = target, TargetOffset = off, Button = button, ClickCount = clicks, Modifiers = mods };
        }
        RecordedEvent Scroll(ScrollWheelEvent s)
        {
            var (target, off) = TargetAt(s.Position);
            return new RecordedEvent { TimeMs = t, Kind = RecordedKind.Scroll, Position = s.Position, Target = target, TargetOffset = off,
                Delta = s.Delta.Delta, Precise = s.Delta.Precise, Modifiers = s.Modifiers };
        }
        RecordedEvent Key(RecordedKind kind, Keystroke k)
        {
            // A printable key without ctrl/cmd is user text: redact it unless text recording was asked for. A secure field's text
            // is redacted always.
            bool isText = k.KeyChar is { Length: > 0 } ch && !char.IsControl(ch[0]) && !k.Modifiers.Control && !k.Modifiers.Platform;
            if (isText && FocusIsSecure) return new RecordedEvent { TimeMs = t, Kind = kind, Redacted = true, Secure = true, TextLength = k.KeyChar!.Length };
            if (isText && !text) return new RecordedEvent { TimeMs = t, Kind = kind, Redacted = true, TextLength = k.KeyChar!.Length };
            return new RecordedEvent { TimeMs = t, Kind = kind, Keystroke = k.ToString(), KeyChar = isText ? k.KeyChar : null, Modifiers = k.Modifiers };
        }
    }

    /// <summary>Records committed (or, marked: composing) text. secure: the handler that receives it reports a secure field.</summary>
    internal void RecordTextInput(string textValue, bool marked, bool secure)
    {
        if (_recorder is not { } r) return;
        var kind = marked ? RecordedKind.MarkedText : RecordedKind.Text;
        r.Add(secure ? new RecordedEvent { TimeMs = r.Now, Kind = kind, Redacted = true, Secure = true, TextLength = textValue.Length }
            : r.Options.IncludeText ? new RecordedEvent { TimeMs = r.Now, Kind = kind, Text = textValue }
            : new RecordedEvent { TimeMs = r.Now, Kind = kind, Redacted = true, TextLength = textValue.Length });
    }

    /// <summary>Records a focus change made outside window input: an accessibility Focus action, a test tool's focus step, code that runs
    /// directly (not as a reaction). Not recorded, because a replay repeats them by itself: changes caused by recorded input (a click,
    /// Tab) and changes the app makes while flushing effects (cx.Defer, observers: e.g. a dialog's auto-focus and focus restore). A
    /// handle whose element has no id cannot be targeted by a replay and is not recorded either.</summary>
    void RecordFocusChange(FocusHandle? focused)
    {
        if (_recorder is not { } r || _inputDepth > 0 || _core.FlushingEffects) return;
        if (focused is null) { r.Add(new RecordedEvent { TimeMs = r.Now, Kind = RecordedKind.Blur }); return; }
        if (_renderedInput.FocusOwners.TryGetValue(focused.Id, out var owner))
            r.Add(new RecordedEvent { TimeMs = r.Now, Kind = RecordedKind.Focus, Target = owner.ToString() });
    }

    /// <summary>Focuses the tracked focus handle of the element with this GlobalElementId path in the last frame (replay of a
    /// recorded focus event). Returns false when no such element with a tracked handle was drawn.</summary>
    internal bool FocusElementById(string globalId)
    {
        foreach (var (fid, owner) in _renderedInput.FocusOwners)
            if (owner.ToString() == globalId && _renderedInput.Dispatch.FocusableNode(fid) is { } n && _renderedInput.Dispatch.Node(n).Focus is { } h)
            {
                Focus(h);
                return true;
            }
        return false;
    }

    internal void RecordUnmark() { if (_recorder is { } r) r.Add(new RecordedEvent { TimeMs = r.Now, Kind = RecordedKind.Unmark }); }

    void RecordAction(IAction action)
    {
        if (_recorder is not { } r || _inputDepth > 0) return; // actions caused by recorded input replay by themselves
        var name = _core.Root.ActionRegistry.NameOf(action.GetType()) ?? action.Name;
        r.Add(new RecordedEvent { TimeMs = r.Now, Kind = RecordedKind.Action, Action = name });
    }

    void RecordActivation(bool active)
    {
        if (_recorder is { } r) r.Add(new RecordedEvent { TimeMs = r.Now, Kind = RecordedKind.Activate, Active = active });
    }

    void RecordResizeIfChanged()
    {
        if (_recorder is not { } r || r.LastSize == ViewportSize) return;
        r.LastSize = ViewportSize;
        r.Add(new RecordedEvent { TimeMs = r.Now, Kind = RecordedKind.Resize, Size = ViewportSize });
    }
}
