// Lane C2: Kit.TextField(...).Secure() puts its TextInput in secure mode (masked, no copy/cut, length-only accessibility node).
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
            bool secure = true;
            var cx = H.Open((w, app) =>
            {
                pw ??= TextInput.New(app, "", "Password");
                return Div().P(10).W(300).Child(Kit.TextField(pw).Label("Passphrase").Secure(secure));
            });
            cx.Window!.AccessibilityActive = true;
            cx.Update(app => pw!.Read(app).FocusHandle.Focus(cx.Window!));
            cx.RunUntilParked();
            cx.SimulateInput("open sesame");
            Assert.True(cx.Read(pw!).Secure);
            Assert.Equal("open sesame", cx.Read(pw!).Text);
            var node = cx.Window!.AccessibilityTree.Nodes.Single(n => n.Role == AccessibilityRole.TextInput);
            Assert.True(node.IsSecure); Assert.Null(node.Value); Assert.Equal(11, node.ValueLength);
            Assert.Equal("Passphrase", node.Label); Assert.Equal("Password", node.Placeholder);
            foreach (var n in cx.Window!.AccessibilityTree.Nodes)
                Assert.False((n.Value ?? "").Contains("sesame", StringComparison.Ordinal) || (n.Label ?? "").Contains("sesame", StringComparison.Ordinal), "no secret in the tree");
            cx.ClipboardText = "before";
            cx.SimulateKeystrokes("secondary-a secondary-c");   // the host's copy keys (cmd on macOS, ctrl on Windows/Linux)
            Assert.Equal("before", cx.ClipboardText, "copy disabled");

            secure = false;
            cx.Update(_ => cx.Window!.Refresh());
            cx.RunUntilParked();
            node = cx.Window!.AccessibilityTree.Nodes.Single(n => n.Role == AccessibilityRole.TextInput);
            Assert.False(node.IsSecure);
            Assert.Equal("open sesame", node.Value);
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
    });
}
