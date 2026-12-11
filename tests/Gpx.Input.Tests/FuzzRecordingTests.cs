using System.Text;
using System.Text.Json;
using Gpx.Testing;

namespace Gpx.Input.Tests;

// Fuzzing of InputRecording.Parse (R12-FUZZ). Recordings are fixture files people edit by hand, and Parse documents FormatException
// for a bad one.
static class FuzzRecordingTests
{
    static readonly string[] Required = ["version", "window", "events", "window.width", "window.height"];
    static readonly string[] Optional = ["includeText", "finalFocus", "finalDispatchPath"];

    public static void Register(TestRegistry t) => t.Group("regress", t =>
        // R12-FUZZ: a recording without "version", "window" or "events" (or the window's width or height) threw
        // KeyNotFoundException from JsonElement.GetProperty, and a mistyped field InvalidOperationException.
        t.Test("recording-fields: a recording missing or mistyping a header field throws FormatException; optional fields may go", () =>
            Prop.ForAll(g =>
            {
                string json = Recording(g).ToJson();
                return g.Int(0, 3) switch
                {
                    0 => (Json: Rewrite(json, g.Pick(Required), null), Expect: "throws", What: "delete required"),
                    1 => (Json: Rewrite(json, g.Pick(Optional), null), Expect: "parses", What: "delete optional"),
                    2 => (Json: Rewrite(json, g.Pick([.. Required, .. Optional, "format"]), g.Pick("\"x\"", "1.5", "[]", "{}", "null", "true", "-1", "1e40")),
                        Expect: "either", What: "retype"),
                    _ => (Json: Encoding.UTF8.GetString(Fuzz.Mutate(g, Encoding.UTF8.GetBytes(json), maxSteps: 3)), Expect: "either", What: "bytes"),
                };
            }, c =>
            {
                InputRecording? parsed = null;
                try { parsed = InputRecording.Parse(c.Json); }
                catch (FormatException) { Assert.False(c.Expect == "parses", $"{c.What}: threw"); return; }
                catch (Exception e) { throw new AssertionException($"{c.What}: Parse threw {e.GetType().Name}: {e.Message}"); }
                Assert.False(c.Expect == "throws", $"{c.What}: parsed");
                Assert.NotNull(parsed, c.What);
            }, cases: 400, seed: 0x52313246555a5a70)));

    static InputRecording Recording(Gen g)
    {
        var rec = new InputRecording
        {
            Version = 1,
            WindowSize = new Size(g.Int(1, 2000), g.Int(1, 2000)),
            IncludeText = g.Bool(),
            FinalFocus = g.Chance(0.5) ? "root/input" : null,
            FinalDispatchPath = g.Chance(0.5) ? "Window > Editor" : null,
        };
        for (int i = g.Int(0, 4); i > 0; i--)
            rec.Events.Add(g.Int(0, 3) switch
            {
                0 => new RecordedEvent { TimeMs = i, Kind = RecordedKind.MouseDown, Position = new Point(g.Int(0, 99), g.Int(0, 99)), Button = MouseButton.Left, ClickCount = 1 },
                1 => new RecordedEvent { TimeMs = i, Kind = RecordedKind.KeyDown, Keystroke = g.Pick("ctrl-a", "enter", "shift-tab") },
                2 => new RecordedEvent { TimeMs = i, Kind = RecordedKind.Resize, Size = new Size(g.Int(1, 900), g.Int(1, 900)) },
                _ => new RecordedEvent { TimeMs = i, Kind = RecordedKind.Text, Text = "hi" },
            });
        return rec;
    }

    // The JSON with one property ("window.width" for a nested one) removed (replacement null) or its value replaced by raw JSON.
    static string Rewrite(string json, string path, string? replacement)
    {
        using var doc = JsonDocument.Parse(json);
        var buf = new MemoryStream();
        using (var w = new Utf8JsonWriter(buf))
            Copy(doc.RootElement, w, "", path, replacement);
        return Encoding.UTF8.GetString(buf.ToArray());
    }

    static void Copy(JsonElement e, Utf8JsonWriter w, string at, string path, string? replacement)
    {
        if (e.ValueKind != JsonValueKind.Object) { e.WriteTo(w); return; }
        w.WriteStartObject();
        foreach (var p in e.EnumerateObject())
        {
            string here = at.Length == 0 ? p.Name : at + "." + p.Name;
            if (here == path)
            {
                if (replacement is null) continue;
                w.WritePropertyName(p.Name);
                w.WriteRawValue(replacement);
                continue;
            }
            w.WritePropertyName(p.Name);
            if (p.Value.ValueKind == JsonValueKind.Object) Copy(p.Value, w, here, path, replacement);
            else p.Value.WriteTo(w);
        }
        w.WriteEndObject();
    }
}
