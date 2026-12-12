// Lane C2: Kit.TextField(...).Secure() puts its TextInput in secure mode (masked, no copy/cut, length-only accessibility node).
// .ReadOnly() and .MaxLength() forward to TextInput.ReadOnly and TextInput.MaxLength the same way.
using Gpx;
using Gpx.ComponentKit;
using Gpx.Components;
using Gpx.Testing;
using static Gpx.Ui;

namespace Gpx.ComponentKit.Tests;

static class SecureTextFieldTests
{
    public static void Register(TestRegistry t) => t.Group("secure-textfield", t =>
    {
        t.Test("platform text changes report callback faults once per edit", () =>
        {
            Entity<TextInput>? input = null;
            using var test = H.Open((_, app) => Div().Child(Kit.TextField(input ??= TextInput.New(app))));
            var field = input!.Read(test.App);
            var failure = new FormatException("text change failed");
            field.SetOnChange((Action<string, Window, App>)((_, _, _) => throw failure));
            field.FocusHandle.Focus(test.Window!);
            test.RunUntilParked();

            List<Exception> reports = [];
            var previous = CallbackDiagnostics.OnCallbackException;
            try
            {
                CallbackDiagnostics.OnCallbackException = error => { if (ReferenceEquals(error, failure)) reports.Add(error); };
                test.SimulateInput("a");
                test.SimulateKeystrokes("b");
            }
            finally { CallbackDiagnostics.OnCallbackException = previous; }
            Assert.SequenceEqual(new Exception[] { failure, failure }, reports);
            Assert.Equal("ab", field.Text);
        });

        t.Test("TextField.Secure(): the input node is secure (length only), copy is a no-op; Secure(false) turns it off", () =>
        {
            Entity<TextInput>? pw = null;
            bool secure = false;
            using var cx = H.Open((w, app) =>
            {
                pw ??= TextInput.New(app, "", "Password");
                return Div().P(10).W(300).Child(Kit.TextField(pw).Label("Passphrase").Secure(secure));
            });
            cx.Window!.AccessibilityActive = true;
            cx.Update(app => pw!.Read(app).FocusHandle.Focus(cx.Window!));
            cx.RunUntilParked();
            cx.SimulateInput("open sesame");
            var window = cx.Window!;
            void RenderParent()
            {
                var before = window.FrameCount;
                cx.App.Notify(window.Root!.EntityId);
                cx.RunUntilParked();
                Assert.Equal(before + 1, window.FrameCount, "the change must take effect in one frame");
            }
            RenderParent(); // Let view reuse record the plain input before changing only the parent.
            Assert.Equal("open sesame", window.AccessibilityTree.Nodes.Single(n => n.Role == AccessibilityRole.TextInput).Value);
            int plainGlyphs = cx.Scene()!.MonochromeSprites.Count;
            secure = true;
            RenderParent();
            Assert.True(cx.Read(pw!).Secure);
            Assert.Equal("open sesame", cx.Read(pw!).Text);
            var node = cx.Window!.AccessibilityTree.Nodes.Single(n => n.Role == AccessibilityRole.TextInput);
            Assert.Null(node.Value); Assert.True(node.IsSecure); Assert.Equal(11, node.ValueLength);
            Assert.Equal(plainGlyphs + 1, cx.Scene()!.MonochromeSprites.Count, "the space now paints a bullet too");
            Assert.True(window.FocusIsSecure);
            var handler = new ElementInputHandler<TextInput>(pw!, default);
            Assert.True(handler.IsSecure(window, cx.App));
            Assert.Equal(new string(TextInput.MaskChar, 11), handler.TextForRange(new Utf16Range(0, 11), out _, window, cx.App));
            Assert.Equal("Passphrase", node.Label); Assert.Equal("Password", node.Placeholder);
            foreach (var n in cx.Window!.AccessibilityTree.Nodes)
                Assert.False((n.Value ?? "").Contains("sesame", StringComparison.Ordinal) || (n.Label ?? "").Contains("sesame", StringComparison.Ordinal), "no secret in the tree");
            window.StartRecording(new RecordingOptions { IncludeText = true });
            cx.SimulateInput("!");
            var events = window.StopRecording()!.Events.Where(e => e.Kind is RecordedKind.Text or RecordedKind.KeyDown or RecordedKind.KeyUp).ToList();
            Assert.True(events.Any(e => e.Kind == RecordedKind.Text));
            Assert.True(events.All(e => e.Secure && e.Redacted && e.Text is null && e.KeyChar is null && e.Keystroke is null));
            cx.ClipboardText = "before";
            cx.SimulateKeystrokes("secondary-a secondary-c");   // the host's copy keys (cmd on macOS, ctrl on Windows/Linux)
            Assert.Equal("before", cx.ClipboardText, "copy disabled");

            RenderParent();
            secure = false;
            RenderParent();
            node = cx.Window!.AccessibilityTree.Nodes.Single(n => n.Role == AccessibilityRole.TextInput);
            Assert.False(node.IsSecure);
            Assert.False(window.FocusIsSecure);
            Assert.Equal("open sesame!", node.Value);
            Assert.Equal(plainGlyphs + 1, cx.Scene()!.MonochromeSprites.Count, "the space no longer paints a bullet");
        });

        t.Test("TextField without .Secure() leaves the input's own Secure setting alone", () =>
        {
            Entity<TextInput>? pw = null;
            var cx = H.Open((w, app) =>
            {
                if (pw is null) { pw = TextInput.New(app, "x", ""); pw.Read(app).Secure = true; }
                return Div().P(10).W(300).Child(Kit.TextField(pw).Label("PIN"));
            });
            cx.Window!.AccessibilityActive = true;
            cx.RunUntilParked();
            Assert.True(cx.Read(pw!).Secure);
            Assert.True(cx.Window!.AccessibilityTree.Nodes.Single(n => n.Role == AccessibilityRole.TextInput).IsSecure);
        });

        t.Test("TextField.ReadOnly() and .MaxLength() set the input; without them the input keeps its own settings", () =>
        {
            Entity<TextInput>? code = null, other = null;
            bool readOnly = true;
            var cx = H.Open((w, app) =>
            {
                code ??= TextInput.New(app, "abc", "");
                if (other is null) { other = TextInput.New(app, "", ""); other.Read(app).ReadOnly = true; other.Read(app).MaxLength = 2; }
                return Div().P(10).W(300).Child(Kit.TextField(code).Label("Code").ReadOnly(readOnly).MaxLength(5))
                    .Child(Kit.TextField(other).Label("Other"));
            });
            cx.RunUntilParked();
            Assert.True(cx.Read(code!).ReadOnly);
            Assert.Equal<int?>(5, cx.Read(code!).MaxLength);
            Assert.True(cx.Read(other!).ReadOnly, "no .ReadOnly(): the input's own setting");
            Assert.Equal<int?>(2, cx.Read(other!).MaxLength, "no .MaxLength(): the input's own setting");
            cx.Update(app => code!.Read(app).FocusHandle.Focus(cx.Window!));
            cx.RunUntilParked();
            cx.SimulateInput("x");
            Assert.Equal("abc", cx.Read(code!).Text, "read-only");
            readOnly = false;
            cx.Update(_ => cx.Window!.Refresh());
            cx.RunUntilParked();
            Assert.False(cx.Read(code!).ReadOnly);
            cx.SimulateInput("defgh");
            Assert.Equal("abcde", cx.Read(code!).Text, "at most 5");
        });
    });
}
