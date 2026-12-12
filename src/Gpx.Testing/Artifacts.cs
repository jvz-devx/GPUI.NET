// Scoped replay artifacts: input recording (gpx-input-recording format), semantic tree snapshot, headless capture,
// failure text and metadata (mode, guarantees). Everything except metadata.json's writtenAtUtc is deterministic in headless mode.
using System.Globalization;
using System.Text;
using System.Text.Json;
using Gpx.Headless;

namespace Gpx.Testing;

public sealed partial class UiSession
{
    /// <summary>
    /// Writes the session's artifacts to ArtifactsDirectory/&lt;sanitized TestName&gt;/ and returns that directory:
    /// input-recording.json (gpx-input-recording, replayable with TestAppContext.Replay), semantic-tree.txt / .json,
    /// capture.png (headless software raster; skipped with capture-skipped.txt in real-window mode or once a secure field holds
    /// text), failure.txt (when failure is given) and metadata.json (mode, what the mode does and does not prove, counts).
    /// Files of the same names are overwritten; nothing else in the directory is touched.
    /// </summary>
    /// <remarks>Writes under any <see cref="UiTestOptions.Artifacts"/> policy, Never included: the policy governs only the automatic writes
    /// of <see cref="Run(Action)"/> and <see cref="Dispose"/>. A stale capture.png or failure.txt from an earlier write is deleted
    /// when this write does not produce one.</remarks>
    /// <param name="failure">The failure to describe in failure.txt and metadata.json; null writes no failure.txt.</param>
    /// <returns>The directory written to.</returns>
    /// <exception cref="InvalidOperationException"><see cref="UiTestOptions.ArtifactsDirectory"/> is null.</exception>
    /// <exception cref="IOException">Creating the directory or writing a file failed.</exception>
    /// <exception cref="UnauthorizedAccessException">The process may not write to the artifacts directory.</exception>
    /// <exception cref="ObjectDisposedException">The session was disposed.</exception>
    public string WriteArtifacts(Exception? failure = null)
    {
        ThrowIfDisposed();
        return WriteArtifactsCore(failure, failure is not null ? UnfinishedSpawnHint(failure) : "");
    }

    string WriteArtifactsCore(Exception? failure, string spawnHint)
    {
        var root = Options.ArtifactsDirectory ?? throw new InvalidOperationException("UiTestOptions.ArtifactsDirectory is not set");
        var dir = Path.Combine(root, Artifacts.Sanitize(Options.TestName));
        Directory.CreateDirectory(dir);
        var files = new List<string>();
        void Put(string name, string text) { File.WriteAllText(Path.Combine(dir, name), text, new UTF8Encoding(false)); files.Add(name); }
        void Drop(string name) { var p = Path.Combine(dir, name); if (File.Exists(p)) File.Delete(p); }

        UiFrame? frame = null;
        string? frameError = null;
        try { frame = Frame(); }
        catch (Exception e) { frameError = e.GetType().Name + ": " + Artifacts.FailureMessage(e, _secureTextEntered); }

        if (frame is not null)
        {
            Put("semantic-tree.txt", Artifacts.TreeText(this, frame));
            Put("semantic-tree.json", Artifacts.TreeJson(this, frame));
        }
        var rec = Recording();
        if (rec is not null) Put("input-recording.json", rec.ToJson() + "\n");

        string? captureNote;
        string? secureHolder = frame is null ? null : Artifacts.SecureFieldWithText(this, frame);
        if (Mode != UiTestMode.Headless) captureNote = "no capture in real-window mode: Gpx.Testing never captures the screen; presented pixels are not proven here";
        else if (_secureTextEntered) captureNote = "capture skipped: a secure field received text in this session (a render could show it)";
        else if (frame is null) captureNote = "capture skipped: the last frame could not be read, so secure fields could not be checked";
        else if (secureHolder is not null) captureNote = $"capture skipped: secure field {secureHolder} holds text (set by the app, not typed by the test); a render could show it";
        else
        {
            RgbaImage? img = null;
            captureNote = null;
            try { img = Driver.Capture(); } catch (Exception e) { captureNote = "capture failed: " + e.Message; }
            if (img is null) captureNote ??= "capture unavailable: " + Driver.CaptureUnavailableReason;
            if (img is not null)
            {
                File.WriteAllBytes(Path.Combine(dir, "capture.png"), HeadlessPng.Encode(img));
                files.Add("capture.png");
                Drop("capture-skipped.txt");
            }
        }
        if (captureNote is not null) { Put("capture-skipped.txt", captureNote + "\n"); Drop("capture.png"); }

        bool secureInput = _secureTextEntered || secureHolder is not null;
        if (failure is not null) Put("failure.txt", Artifacts.FailureText(failure, secureInput) + spawnHint + "\n");
        else Drop("failure.txt");

        files.Add("metadata.json");
        File.WriteAllText(Path.Combine(dir, "metadata.json"), Artifacts.Metadata(this, failure, files, frameError, captureNote, secureInput), new UTF8Encoding(false));
        MarkArtifactsWritten(dir);
        return dir;
    }
}

internal static class Artifacts
{
    public static string FailureMessage(Exception failure, bool secureInput) =>
        secureInput && failure is not GpxTestingException ? "[redacted: app exception message after secure input]" : failure.Message;

    public static string FailureText(Exception failure, bool secureInput)
    {
        var prefix = failure.Data["Gpx.Headless.SpawnFault"] is true ? "A task started with cx.Spawn faulted:\n" : "";
        if (failure is GpxTestingException) return prefix + failure.GetType().FullName + ": " + failure.Message;
        if (!secureInput) return prefix + failure;

        var text = new StringBuilder(prefix);
        Append(failure);
        return text.ToString();

        void Append(Exception error)
        {
            text.Append(error.GetType().FullName).Append(": ").Append(FailureMessage(error, secureInput));
            if (error.StackTrace is { } stack) text.Append('\n').Append(stack);
            if (error is AggregateException aggregate)
                foreach (var inner in aggregate.InnerExceptions) AppendInner(inner);
            else if (error.InnerException is { } inner) AppendInner(inner);
        }

        void AppendInner(Exception inner)
        {
            text.Append("\n ---> ");
            Append(inner);
        }
    }

    /// <summary>Directory name for a test name: [A-Za-z0-9._-] only, at most 120 chars plus a suffix. A name that had to change
    /// (other characters, trimming, truncation) gets "-" and 8 hex digits of a stable hash (FNV-1a over its UTF-16 code units), so
    /// two different test names never share a directory ("login: ok" and "login/ ok" differ). Clean names stay as they are.</summary>
    public static string Sanitize(string name)
    {
        var sb = new StringBuilder();
        foreach (var c in name) sb.Append(char.IsAsciiLetterOrDigit(c) || c is '-' or '_' or '.' ? c : '-');
        var s = sb.ToString().Trim('-', '.');
        while (s.Contains("--", StringComparison.Ordinal)) s = s.Replace("--", "-", StringComparison.Ordinal);
        if (s.Length > 120) s = s[..120].TrimEnd('-', '.');
        if (s == name && s.Length > 0) return s;
        uint h = 2166136261;
        foreach (var c in name) { h ^= c; h *= 16777619; }
        var tag = h.ToString("x8", CultureInfo.InvariantCulture);
        return s.Length == 0 ? "ui-test-" + tag : s + "-" + tag;
    }

    /// <summary>Element id of the first secure node in the frame that holds text, or null.</summary>
    public static string? SecureFieldWithText(UiSession s, UiFrame f)
    {
        foreach (var n in f.Nodes)
            if (f.IsSecure(n) && (n.Value is { Length: > 0 } || n.ValueLength is > 0)) return n.Id;
        return null;
    }

    static string F(float v) => v.ToString("0.###", CultureInfo.InvariantCulture);
    static string F(double v) => v.ToString("0.###", CultureInfo.InvariantCulture);

    public static string TreeText(UiSession s, UiFrame f)
    {
        var sb = new StringBuilder();
        sb.Append("# gpx semantic tree · mode=").Append(s.Mode.ToString().ToLowerInvariant())
          .Append(" · viewport ").Append(F(f.Viewport.Width)).Append('×').Append(F(f.Viewport.Height))
          .Append(" · nodes ").Append(f.Nodes.Count)
          .Append(" · keyboard focus ").Append(f.FocusedElementId ?? "none").Append('\n');
        foreach (var n in f.Nodes)
        {
            int depth = 0; for (int p = n.Parent; p >= 0; p = f.Nodes[p].Parent) depth++;
            sb.Append(new string(' ', depth * 2)).Append(Line(f, n)).Append('\n');
        }
        foreach (var w in f.Warnings) sb.Append("# warning: ").Append(w).Append('\n');
        return sb.ToString();
    }

    static string Line(UiFrame f, AccessibilityNode n)
    {
        var sb = new StringBuilder(UiFrame.Short(n));
        if (n.AuthorId is { } t) sb.Append(" testId=").Append(TextMatch.Quote(t));
        if (n.Value is { } v) sb.Append(" value=").Append(f.IsSecure(n) ? $"[redacted: {v.Length} chars]" : TextMatch.Quote(v));
        else if (n.IsSecure && n.ValueLength is { } len) sb.Append(" value=").Append($"[redacted: {len} chars]");
        if (n.Placeholder is { } ph && n.Label is not null) sb.Append(" placeholder=").Append(TextMatch.Quote(ph));
        if (n.Description is { } d) sb.Append(" description=").Append(TextMatch.Quote(d));
        if (n.KeyShortcuts is { } k) sb.Append(" keys=").Append(TextMatch.Quote(k));
        if (n.Toggled is { } tg) sb.Append(" toggled=").Append(tg);
        if (n.Selected is { } sel) sb.Append(" selected=").Append(sel ? "true" : "false");
        if (n.Expanded is { } ex) sb.Append(" expanded=").Append(ex ? "true" : "false");
        if (n.Orientation is { } o) sb.Append(" orientation=").Append(o);
        if (n.MultiSelectable) sb.Append(" multiselectable");
        if (n.Disabled) sb.Append(" disabled");
        if (n.NumericValue is { } nv) sb.Append(" numeric=").Append(F(nv));
        if (n.Level is { } lv) sb.Append(" level=").Append(lv);
        if (n.PositionInSet is { } ps) sb.Append(" pos=").Append(ps).Append('/').Append(n.SizeOfSet);
        if (n.RowCount is { } rc) sb.Append(" grid=").Append(rc).Append('×').Append(n.ColumnCount);
        if (n.Focused) sb.Append(" [focused]");
        if (f.FocusedElementId == n.Id) sb.Append(" [keyboard-focus]");
        sb.Append(" bounds=").Append(UiFrame.Fmt(n.Bounds));
        if (f.VisibleBounds(n) is null) sb.Append(" hidden");
        if (n.Actions != AccessibilityActions.None) sb.Append(" actions=").Append(n.Actions.ToString().Replace(" ", "", StringComparison.Ordinal));
        sb.Append(" id=").Append(n.Id);
        return sb.ToString();
    }

    public static string TreeJson(UiSession s, UiFrame f)
    {
        var buf = new MemoryStream();
        using (var w = new Utf8JsonWriter(buf, new JsonWriterOptions { Indented = true }))
        {
            w.WriteStartObject();
            w.WriteString("format", "gpx-semantic-tree");
            w.WriteNumber("version", 1);
            w.WriteString("mode", s.Mode.ToString().ToLowerInvariant());
            w.WriteStartObject("viewport"); w.WriteNumber("width", f.Viewport.Width); w.WriteNumber("height", f.Viewport.Height); w.WriteEndObject();
            if (f.FocusedElementId is { } fe) w.WriteString("keyboardFocus", fe); else w.WriteNull("keyboardFocus");
            w.WriteNumber("accessibilityFocus", f.Tree.Focused);
            w.WriteStartArray("nodes");
            foreach (var n in f.Nodes)
            {
                w.WriteStartObject();
                w.WriteNumber("index", n.Index);
                w.WriteNumber("parent", n.Parent);
                w.WriteString("role", n.Role.ToString());
                w.WriteString("id", n.Id);
                Opt(w, "testId", n.AuthorId);
                Opt(w, "name", UiFrame.AccessibleName(n));
                Opt(w, "description", n.Description);
                if (n.Value is { } v) w.WriteString("value", f.IsSecure(n) ? $"[redacted: {v.Length} chars]" : v);
                else if (n.IsSecure && n.ValueLength is { } len) w.WriteString("value", $"[redacted: {len} chars]");
                if (f.IsSecure(n)) w.WriteBoolean("secure", true);
                Opt(w, "placeholder", n.Placeholder);
                Opt(w, "keyShortcuts", n.KeyShortcuts);
                if (n.Toggled is { } t) w.WriteString("toggled", t.ToString());
                if (n.Selected is { } sel) w.WriteBoolean("selected", sel);
                if (n.Expanded is { } ex) w.WriteBoolean("expanded", ex);
                if (n.Orientation is { } o) w.WriteString("orientation", o.ToString());
                if (n.MultiSelectable) w.WriteBoolean("multiSelectable", true);
                if (n.Disabled) w.WriteBoolean("disabled", true);
                if (n.NumericValue is { } nv) w.WriteNumber("numericValue", nv);
                if (n.Level is { } lv) w.WriteNumber("level", lv);
                if (n.PositionInSet is { } ps) { w.WriteNumber("positionInSet", ps); w.WriteNumber("sizeOfSet", n.SizeOfSet ?? 0); }
                if (n.RowIndex is { } ri) w.WriteNumber("row", ri);
                if (n.ColumnIndex is { } ci) w.WriteNumber("column", ci);
                if (n.RowCount is { } rc) { w.WriteNumber("rowCount", rc); w.WriteNumber("columnCount", n.ColumnCount ?? 0); }
                w.WriteBoolean("focused", n.Focused);
                w.WriteBoolean("visible", f.VisibleBounds(n) is not null);
                w.WriteStartArray("bounds"); w.WriteNumberValue(n.Bounds.Left); w.WriteNumberValue(n.Bounds.Top); w.WriteNumberValue(n.Bounds.Size.Width); w.WriteNumberValue(n.Bounds.Size.Height); w.WriteEndArray();
                w.WriteString("actions", n.Actions.ToString());
                w.WriteEndObject();
            }
            w.WriteEndArray();
            w.WriteEndObject();
        }
        return Encoding.UTF8.GetString(buf.ToArray()) + "\n";
    }

    static void Opt(Utf8JsonWriter w, string name, string? value) { if (value is not null) w.WriteString(name, value); }

    internal static readonly string[] HeadlessProves =
    [
        "Gpx layout, rendering to the scene and the accessibility (semantic) tree",
        "focus, key bindings, actions and mouse dispatch inside Gpx (input enters through the platform-callback path, HeadlessWindow.SimulateInput, and the window input handler)",
        "timers and animations on the deterministic virtual clock",
        "clipboard flows against the headless platform's private in-memory clipboard",
    ];
    internal static readonly string[] HeadlessDoesNotProve =
    [
        "OS keyboard focus and window activation",
        "hardware/GPU pixels (capture.png is the CPU software raster of the scene, not what a GPU presents)",
        "display DPI and backing scale",
        "real IME candidate windows and input methods (text is committed through the input handler directly)",
        "real screen readers (VoiceOver, Narrator, Orca); only the tree Gpx exports is checked",
        "the OS clipboard / general pasteboard",
        "wall-clock timing and performance",
    ];
    internal static readonly string[] RealWindowProves =
    [
        "the platform event bridge of the app's own window (Mac: NSEvents through [NSWindow sendEvent:], text through NSTextInputClient)",
        "the real renderer drawing and presenting frames for the window",
        "OS-reported window facts (UiSession.RealWindow: scale factor, active, visible, renderer)",
    ];
    internal static readonly string[] RealWindowDoesNotProve =
    [
        "OS focus and activation from the user's point of view (background mode: the app is never activated)",
        "hardware input devices or global input (events are posted to the app's own window only)",
        "real IME candidate windows (text is committed through insertText: directly)",
        "real screen readers",
        "the general pasteboard (only a private named pasteboard is used)",
        "presented pixels (no screen capture is taken)",
        "deterministic timing (wall clock; artifacts are not byte-for-byte reproducible)",
    ];

    public static string Metadata(UiSession s, Exception? failure, List<string> files, string? frameError, string? captureNote, bool secureInput)
    {
        var buf = new MemoryStream();
        using (var w = new Utf8JsonWriter(buf, new JsonWriterOptions { Indented = true }))
        {
            bool headless = s.Mode == UiTestMode.Headless;
            w.WriteStartObject();
            w.WriteString("format", "gpx-testing-artifacts");
            w.WriteNumber("version", 1);
            w.WriteString("test", s.Options.TestName);
            w.WriteString("mode", headless ? "headless" : "real-window");
            // "passed": UiSession.Run finished the body; "failed": a failure was given; else no failure was observed (artifacts written outside Run).
            w.WriteString("outcome", failure is not null ? "failed" : s.Passed ? "passed" : "no-failure-observed");
            if (failure is null && !s.Passed)
                w.WriteString("outcomeNote", "the outcome is only known inside UiSession.Run: a test that threw outside Run is reported as no-failure-observed");
            if (failure is not null)
            {
                w.WriteString("failureType", failure.GetType().FullName);
                var msg = FailureMessage(failure, secureInput);
                int nl = msg.IndexOf('\n');
                w.WriteString("failureSummary", nl < 0 ? msg : msg[..nl]);
            }
            w.WriteNumber("framesDrawn", s.FramesDrawn);
            w.WriteNumber("retryFrames", s.RetryFrames);
            if (s.Driver.IsVirtualClock) w.WriteNumber("virtualTimeMs", Math.Round(s.Driver.Now.TotalMilliseconds, 3));
            w.WriteStartObject("recording");
            var rec = s.Recording();
            w.WriteBoolean("enabled", rec is not null);
            w.WriteNumber("events", rec?.Events.Count ?? 0);
            w.WriteBoolean("textIncluded", s.Options.RecordText);
            w.WriteNumber("redactedSecureEvents", s.RedactedEventCount);
            w.WriteString("redactionPolicy", "text typed, filled or committed into secure fields (nodes flagged IsSecure by .AriaSecure()/TextInput.Secure, whose values core never exports; UiSession.MarkSecure; UiTestOptions.IsSecure; fallback: TextInputs with password-like labels) is stored as its length only; their values are redacted in tree snapshots; no capture once one holds text");
            w.WriteStartArray("replayNotes"); foreach (var n in s.NotRecordedSteps) w.WriteStringValue(n); w.WriteEndArray();
            w.WriteEndObject();
            w.WriteString("capture", captureNote ?? "capture.png (headless software raster)");
            if (frameError is not null) w.WriteString("frameError", frameError);
            w.WriteStartArray("proves"); foreach (var p in headless ? HeadlessProves : RealWindowProves) w.WriteStringValue(p); w.WriteEndArray();
            w.WriteStartArray("doesNotProve"); foreach (var p in headless ? HeadlessDoesNotProve : RealWindowDoesNotProve) w.WriteStringValue(p); w.WriteEndArray();
            if (!headless && s.Driver.RealWindowInfo is { } ri)
            {
                w.WriteStartObject("realWindow");
                w.WriteString("platform", ri.Platform); w.WriteNumber("scaleFactor", ri.ScaleFactor); w.WriteBoolean("active", ri.IsActive);
                w.WriteBoolean("visible", ri.IsVisible); w.WriteString("renderer", ri.Renderer);
                w.WriteEndObject();
            }
            w.WriteStartArray("files"); foreach (var f in files) w.WriteStringValue(f); w.WriteEndArray();
            // The only non-deterministic field: compare artifacts across runs without this line.
            w.WriteString("writtenAtUtc", DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ss.fffZ", CultureInfo.InvariantCulture));
            w.WriteEndObject();
        }
        return Encoding.UTF8.GetString(buf.ToArray()) + "\n";
    }
}
