// Lane C3: input recorder redacts text sent to secure fields (also with IncludeText) and records focus changes made outside input
// (format version 2) so a replay restores keyboard focus without a click.
using System.Text;
using Gpx;
using Gpx.Components;
using Gpx.Headless;
using Gpx.Testing;
using static Gpx.Ui;

namespace Gpx.Input.Tests;

static class RecorderSecureFocusTests
{
    /// <summary>Two TextInputs: "user" (plain) and "pw" (TextInput.Secure). Recreated per call so a replay gets a fresh app.</summary>
    sealed class Form
    {
        public Entity<TextInput> User = null!, Pw = null!;
        public TestAppContext Cx = null!;
        public static Form Open(bool secure = true)
        {
            var f = new Form();
            var (cx, _) = Harness.Open((w, ctx) =>
            {
                if (f.User is null)
                {
                    f.User = TextInput.New(ctx, "", "User");
                    f.Pw = TextInput.New(ctx, "", "Password");
                    f.Pw.Read(ctx).Secure = secure;
                }
                return Div().Id("form").W(300).Flex().FlexCol().Child(Div().Id("u").H(30).Child(f.User)).Child(Div().Id("p").H(30).Child(f.Pw));
            });
            f.Cx = cx;
            cx.RunUntilParked();
            return f;
        }
        public void Focus(Entity<TextInput> e) { Cx.Update(app => e.Read(app).FocusHandle.Focus(Cx.Window!)); Cx.RunUntilParked(); }
        public string Text(Entity<TextInput> e) => Cx.Read(e).Text;
        public string? IdOf(Entity<TextInput> e) { Focus(e); return Cx.Window!.FocusedElementId; }
    }

    /// <summary>A custom text element that is not marked .AriaSecure() but whose input handler reports IsSecure.</summary>
    sealed class PinHandler : IElementInputHandler
    {
        public readonly StringBuilder Text = new();
        public Utf16Selection? SelectedTextRange(bool ignoreDisabledInput, Window window, App cx) => new(new Utf16Range(Text.Length, Text.Length), false);
        public Utf16Range? MarkedTextRange(Window window, App cx) => null;
        public string? TextForRange(Utf16Range range, out Utf16Range adjustedRange, Window window, App cx) { adjustedRange = range; return ""; }
        public void ReplaceTextInRange(Utf16Range? replacementRange, string text, Window window, App cx) => Text.Append(text);
        public void ReplaceAndMarkTextInRange(Utf16Range? range, string newText, Utf16Range? newSelectedRange, Window window, App cx) { }
        public void UnmarkText(Window window, App cx) { }
        public Bounds? BoundsForRange(Utf16Range range, Window window, App cx) => null;
        public int? CharacterIndexForPoint(Point point, Window window, App cx) => null;
        public bool AcceptsTextInput(Window window, App cx) => true;
        public bool IsSecure(Window window, App cx) => true;
    }

    static RecordingOptions Opts(TestAppContext cx, bool includeText) => new() { IncludeText = includeText, Clock = () => cx.Dispatcher.Now };

    static void NoSecret(string json, params string[] secrets)
    {
        foreach (var s in secrets) Assert.False(json.Contains(s, StringComparison.Ordinal), $"secret {s} leaked into the recording:\n{json}");
    }

    public static void Register(TestRegistry t) => t.Group("recorder", t =>
    {
        t.Test("secure/IncludeText = true still redacts a secure field: KeyDown/KeyUp text keys, IME marked + commit, paste and direct commits", () =>
        {
            var f = Form.Open();
            var w = f.Cx.Window!;
            f.Focus(f.User);
            var rec = w.StartRecording(Opts(f.Cx, includeText: true));
            f.Cx.SimulateInput("ada");
            f.Focus(f.Pw);
            Assert.True(w.FocusIsSecure, "Window.FocusIsSecure for a TextInput.Secure field");
            Assert.True(w.CurrentInputHandler!.IsSecure, "IPlatformInputHandler.IsSecure for a TextInput.Secure field");
            f.Cx.SimulateInput("hunter2");                 // KeyDown/KeyUp with keyChar, then the text commit
            f.Cx.SimulateImeCompose("\u306B\u307B");      // marked text
            f.Cx.SimulateImeCommit("\u65E5\u672C");       // IME commit
            f.Cx.ClipboardText = "s3cr3t-paste";
            f.Cx.SimulateKeystrokes(OperatingSystem.IsMacOS() ? "cmd-v" : "ctrl-v");
            f.Cx.Update(app => w.CurrentInputHandler!.ReplaceTextInRange(null, "Zq9!"));   // what Gpx.Testing Fill/Type and a platform paste do
            f.Cx.RunUntilParked();
            Assert.Equal("hunter2\u65E5\u672Cs3cr3t-pasteZq9!", f.Text(f.Pw), "the field got every piece (precondition)");
            var done = w.StopRecording()!;
            var json = done.ToJson();
            NoSecret(json, "hunter2", "\"h\"", "\"2\"", "\u306B", "\u65E5", "s3cr3t", "Zq9");
            Assert.True(json.Contains("\"version\": 2", StringComparison.Ordinal), "secure flag needs format version 2");
            Assert.True(done.Events.Any(e => e.Kind == RecordedKind.Text && e.Text == "a"), "plain field text stays verbatim with IncludeText");
            Assert.True(done.Events.Any(e => e.Kind == RecordedKind.KeyDown && e.KeyChar == "a"), "plain field key text stays verbatim");
            var sec = done.Events.Where(e => e.Secure).ToList();
            Assert.True(sec.All(e => e.Redacted && e.Text is null && e.KeyChar is null && e.Keystroke is null), "secure events carry only lengths");
            Assert.Equal(7, sec.Count(e => e.Kind == RecordedKind.KeyDown), "7 key downs for hunter2");
            Assert.Equal(7, sec.Count(e => e.Kind == RecordedKind.KeyUp), "7 key ups for hunter2");
            Assert.True(sec.Any(e => e.Kind == RecordedKind.MarkedText && e.TextLength == 2), "IME marked text redacted to its length");
            Assert.True(sec.Any(e => e.Kind == RecordedKind.Text && e.TextLength == 2), "IME commit redacted to its length");
            Assert.True(sec.Any(e => e.Kind == RecordedKind.Text && e.TextLength == 4), "direct commit redacted to its length");
            Assert.True(done.Events.Any(e => e.Keystroke is "cmd-v" or "ctrl-v"), "the paste shortcut stays readable (the pasted text is read from the clipboard, never recorded)");
            var parsed = InputRecording.Parse(json);
            Assert.Equal(json, parsed.ToJson(), "the secure flag round-trips");
        });

        t.Test("secure/default recording (IncludeText off) marks secure-field text as secure too; plain-field text stays a plain redaction", () =>
        {
            var f = Form.Open();
            var w = f.Cx.Window!;
            f.Focus(f.User);
            w.StartRecording(Opts(f.Cx, includeText: false));
            f.Cx.SimulateInput("ab");
            f.Focus(f.Pw);
            f.Cx.SimulateInput("cd");
            var rec = w.StopRecording()!;
            Assert.True(rec.Events.Where(e => e.Redacted && !e.Secure).Count() >= 4, "plain field: redacted, not secure");
            Assert.True(rec.Events.Count(e => e.Redacted && e.Secure) >= 4, "secure field: redacted and secure");
        });

        t.Test("secure/an input handler that reports IsSecure counts without .AriaSecure(); IPlatformInputHandler.IsSecure says so", () =>
        {
            var pin = new PinHandler();
            FocusHandle? handle = null;
            var (cx, _) = Harness.Open((w, ctx) =>
            {
                handle ??= ctx.FocusHandle().TabStop(true);
                var h = handle;
                return Div().Id("pin").W(100).H(30).TrackFocus(h)
                    .Child(Canvas((b, w2, a) => 0, (b, s, w2, a) => w2.HandleInput(h, pin, a)).W(100).H(30));
            });
            cx.Update(app => handle!.Focus(cx.Window!));
            cx.RunUntilParked();
            var w = cx.Window!;
            Assert.True(w.CurrentInputHandler!.IsSecure, "platform handler forwards IElementInputHandler.IsSecure");
            Assert.True(w.FocusIsSecure, "Window.FocusIsSecure");
            w.StartRecording(Opts(cx, includeText: true));
            cx.SimulateInput("4711");
            var json = w.StopRecording()!.ToJson();
            Assert.Equal("4711", pin.Text.ToString(), "precondition: the handler got the digits");
            NoSecret(json, "4711", "\"4\"", "\"7\"");
            Assert.True(json.Contains("\"secure\": true", StringComparison.Ordinal), json);
        });

        // 35c29e0: exercise registration during paint so the outside-frame guard cannot mask a missing ownership check.
        t.Test("cross-app SetFocusHandle, HandleInput and DispatchKeystroke reject a foreign handle or App", () =>
            Prop.ForAll(g => g.List(1, 10, g => (Field: g.Int(0, 1), Key: g.Pick("x", "y", "z"))), steps =>
            {
                using var foreign = TestAppContext.New();
                using var owner = TestAppContext.New(new Size(100, 100));
                var other = foreign.App.FocusHandle().TabStop(true);
                var handles = new[] { owner.App.FocusHandle().TabStop(true), owner.App.FocusHandle().TabStop(true) };
                var pins = new[] { new PinHandler(), new PinHandler() };
                var rejected = new PinHandler();
                var window = owner.OpenWindow(() => new TestView((_, _) =>
                    Div().Children(handles.Select((handle, i) => Div().TrackFocus(handle).Size(30)
                        .Child(Canvas((_, _, _) => 0, (_, _, w, app) =>
                        {
                            w.HandleInput(handle, pins[i], app);
                            Assert.Throws<InvalidOperationException>(() => w.SetFocusHandle(other, app));
                            Assert.Throws<InvalidOperationException>(() => w.SetFocusHandle(handle, foreign.App));
                            Assert.Throws<InvalidOperationException>(() => w.HandleInput(other, rejected, app));
                            Assert.Throws<InvalidOperationException>(() => w.HandleInput(handle, rejected, foreign.App));
                        }).SizeFull()))))).Window;

                string[] expected = ["", ""];
                foreach (var (field, key) in steps)
                {
                    handles[field].Focus(window);
                    owner.RunUntilParked();
                    Assert.SequenceEqual(handles, window.TabOrder);
                    Assert.True(handles[field].IsFocused(window));
                    var stroke = Keystroke.Parse(key) with { KeyChar = key };
                    Assert.Throws<InvalidOperationException>(() => window.DispatchKeystroke(stroke, foreign.App));
                    Assert.True(window.DispatchKeystroke(stroke, owner.App));
                    expected[field] += key;
                    Assert.SequenceEqual(expected, pins.Select(p => p.Text.ToString()));
                    Assert.Equal(0, rejected.Text.Length);
                }
            }, cases: 60));

        t.Test("secure/a plain field reports IsSecure = false and records verbatim with IncludeText", () =>
        {
            var f = Form.Open(secure: false);
            var w = f.Cx.Window!;
            f.Focus(f.Pw);
            Assert.False(w.FocusIsSecure, "FocusIsSecure");
            Assert.False(w.CurrentInputHandler!.IsSecure, "IsSecure");
            w.StartRecording(Opts(f.Cx, includeText: true));
            f.Cx.SimulateInput("open");
            var rec = w.StopRecording()!;
            Assert.False(rec.Events.Any(e => e.Secure), "no secure events");
            Assert.Equal(1, rec.RequiredVersion, "no version-2 content");
            Assert.True(rec.ToJson().Contains("\"version\": 1", StringComparison.Ordinal), "written as version 1 (older builds can read it)");
        });

        t.Test("replay/a recording with secure-redacted text is refused before any event is sent; SecureTextPlaceholder types placeholders", () =>
        {
            var f = Form.Open();
            var w = f.Cx.Window!;
            w.StartRecording(Opts(f.Cx, includeText: true));
            f.Focus(f.User);                               // recorded as a focus event: the replay focuses the same field
            f.Cx.SimulateInput("ada");
            f.Focus(f.Pw);
            f.Cx.SimulateInput("pw1");
            var json = w.StopRecording()!.ToJson();

            var g = Form.Open();
            var ex = Assert.Throws<InvalidOperationException>(() => g.Cx.Replay(InputRecording.Parse(json)));
            Assert.True(ex.Message.Contains("secure field", StringComparison.Ordinal) && ex.Message.Contains("SecureTextPlaceholder", StringComparison.Ordinal), ex.Message);
            Assert.Equal("", g.Text(g.User), "refused before any event: the plain field is untouched");

            var h = Form.Open();
            h.Cx.Replay(InputRecording.Parse(json), new ReplayOptions { SecureTextPlaceholder = '*' });
            Assert.Equal("ada", h.Text(h.User), "plain text replays verbatim");
            Assert.Equal("***", h.Text(h.Pw), "secure text replays as placeholders of the recorded length, into the right field");
        });

        t.Test("focus/a focus change outside input is a focus event; replay restores focus without a click", () =>
        {
            var f = Form.Open(secure: false);
            var w = f.Cx.Window!;
            string pwId = f.IdOf(f.Pw)!, userId = f.IdOf(f.User)!;
            w.StartRecording(Opts(f.Cx, includeText: true));
            f.Focus(f.Pw);
            f.Cx.SimulateInput("x1");
            f.Focus(f.User);
            f.Cx.SimulateInput("y2");
            f.Focus(f.Pw);
            var rec = w.StopRecording()!;
            var focus = rec.Events.Where(e => e.Kind == RecordedKind.Focus).Select(e => e.Target).ToList();
            Assert.SequenceEqual(new[] { pwId, userId, pwId }, focus, "focus events carry the element id path");
            Assert.False(rec.Events.Any(e => e.Kind is RecordedKind.MouseDown or RecordedKind.MouseUp), "no click was recorded");
            var json = rec.ToJson();
            Assert.True(json.Contains("\"type\": \"focus\"", StringComparison.Ordinal) && json.Contains("\"version\": 2", StringComparison.Ordinal), json);

            var g = Form.Open(secure: false);
            Assert.Null(g.Cx.Window!.FocusedElementId, "fresh app starts unfocused");
            var final = g.Cx.Replay(InputRecording.Parse(json));
            Assert.Equal("x1", g.Text(g.Pw));
            Assert.Equal("y2", g.Text(g.User));
            Assert.Equal(rec.FinalFocus, final, "final focus matches");
            Assert.Equal(pwId, final);
        });

        t.Test("focus/Window.Blur outside input is a blur event and replays; focus changes caused by recorded input are not recorded", () =>
        {
            var f = Form.Open(secure: false);
            var w = f.Cx.Window!;
            f.Focus(f.User);
            w.StartRecording(Opts(f.Cx, includeText: true));
            f.Cx.Update(app => w.Blur());
            f.Cx.RunUntilParked();
            var pwBounds = w.BoundsOfElement(f.IdOf(f.Pw)!)!.Value;   // IdOf focuses through code: one more focus event
            f.Cx.Update(app => w.Blur());
            f.Cx.RunUntilParked();
            f.Cx.SimulateClick(pwBounds.Center);                       // focus by click: replays from the click itself
            Assert.Equal(f.IdOf(f.Pw), w.FocusedElementId);
            var rec = w.StopRecording()!;
            Assert.Equal(2, rec.Events.Count(e => e.Kind == RecordedKind.Blur), "two blurs");
            Assert.Equal(1, rec.Events.Count(e => e.Kind == RecordedKind.Focus), "only the code-made focus; the click's focus is not a focus event");

            var g = Form.Open(secure: false);
            g.Focus(g.User);
            Assert.Equal(rec.FinalFocus, g.Cx.Replay(InputRecording.Parse(rec.ToJson())));
        });

        t.Test("focus/a focus event whose element is missing in the replayed window fails loudly", () =>
        {
            var f = Form.Open(secure: false);
            const string json = "{\"format\":\"gpx-input-recording\",\"version\":2,\"window\":{\"width\":400,\"height\":300},\"events\":[{\"t\":0,\"type\":\"focus\",\"target\":\"view-1/nope\"}]}";
            var ex = Assert.Throws<InvalidOperationException>(() => f.Cx.Replay(InputRecording.Parse(json)));
            Assert.True(ex.Message.Contains("view-1/nope", StringComparison.Ordinal) && ex.Message.Contains("focus", StringComparison.Ordinal), ex.Message);
        });

        t.Test("version/version-1 recordings still load and replay; versions newer than CurrentVersion are refused", () =>
        {
            var f = Form.Open(secure: false);
            f.Focus(f.User);
            const string v1 = "{\"format\":\"gpx-input-recording\",\"version\":1,\"window\":{\"width\":400,\"height\":300},\"includeText\":true,\"events\":[{\"t\":0,\"type\":\"text\",\"text\":\"old\"}]}";
            var rec = InputRecording.Parse(v1);
            Assert.Equal(1, rec.Version);
            f.Cx.Replay(rec);
            Assert.Equal("old", f.Text(f.User));
            Assert.True(rec.ToJson().Contains("\"version\": 1", StringComparison.Ordinal), "a v1 recording is written back as v1");
            var ex = Assert.Throws<FormatException>(() => InputRecording.Parse(v1.Replace("\"version\":1", "\"version\":" + (InputRecording.CurrentVersion + 1))));
            Assert.True(ex.Message.Contains("newer", StringComparison.Ordinal), ex.Message);
        });
    });
}
