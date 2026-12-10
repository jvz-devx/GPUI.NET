using Gpx.Platform.Mac;
using Gpx.Testing;
using static Gpx.Ui;

namespace Gpx.Render.Tests;

/// <summary>
/// Lane M3: secure (password) fields on macOS. (1) NSAccessibility exposure, read in-process through the NSAccessibility protocol (no TCC
/// prompt, no VoiceOver): role/subrole as NSSecureTextField (AXTextField / AXSecureTextField; AccessKit 0.26.3 maps Role::PasswordInput the
/// same way), AXValue = one U+2022 per hidden character, AXNumberOfCharacters = that count, AXSelectedText empty, string-for-range bullets,
/// AXValue not settable, and the text itself never present. (2) Secure event input (NSSecureTextField convention): held only while the key
/// window's focused input is secure, one enable at most, always balanced.
/// </summary>
static class MacSecureTextTests
{
    static MacPlatform P => WindowTests.P;
    const string Secret = "hunter2🔑";   // 8 graphemes, 9 UTF-16 units

    sealed class FakeTree : IPlatformAccessibility
    {
        public bool Active { get; set; }
        public AccessibilityTree Tree { get; private set; } = new([], -1);
        public event Action<AccessibilityTree>? TreeChanged;
        public void Set(AccessibilityTree t) { Tree = t; TreeChanged?.Invoke(t); }
        public bool Perform(string id, AccessibilityAction a) => false;
    }

    static AccessibilityNode Field(int i, string id, string label, Bounds b, string? value, bool secure, int? length) =>
        new(i, 0, id, null, AccessibilityRole.TextInput, label, null, value, null, null, null, null, null, false, null, null, null,
            null, null, null, null, null, null, null, null, b, false, AccessibilityActions.Focus) { IsSecure = secure, ValueLength = length };

    static AccessibilityTree Form(string? pinValue, bool pinSecure, int? pinLength, int focused = -1) => new(
    [
        new(0, -1, "f", null, AccessibilityRole.Group, "Login", null, null, null, null, null, null, null, false, null, null, null,
            null, null, null, null, null, null, null, null, new Bounds(10, 10, 280, 120), false, AccessibilityActions.None),
        Field(1, "f/user", "User", new Bounds(20, 20, 200, 24), "Ada", false, null),
        Field(2, "f/pin", "Password", new Bounds(20, 50, 200, 24), pinValue, pinSecure, pinLength),
    ], focused);

    static string Line(string dump, string label)
        => dump.Split('\n').FirstOrDefault(l => l.Contains(" label=" + label + " ")) ?? throw new AssertionException($"no '{label}' in:\n{dump}");

    static string Bullets(int n) => new('\u2022', n);

    /// <summary>Records the calls instead of touching the system state.</summary>
    sealed class Recorder : MacSecureEventInput.IApi
    {
        public int Enable_, Disable_; public bool On;
        public int Enable() { Enable_++; On = true; return 0; }
        public int Disable() { Disable_++; On = false; return 0; }
        public bool IsEnabled => On;
    }

    static void WithRecorder(Action<Recorder> body)
    {
        Assert.False(MacSecureEventInput.Held, "nothing held before the test");
        var rec = new Recorder();
        MacSecureEventInput.Api = rec;
        try { body(rec); }
        finally
        {
            MacSecureEventInput.Release();
            MacSecureEventInput.Api = MacSecureEventInput.Carbon;
        }
    }

    public static void Register(TestRegistry t) => t.Group("secure-text-mac", t =>
    {
        if (Environment.GetEnvironmentVariable("GPX_SKIP_WINDOW") == "1") { t.Skip("all", "GPX_SKIP_WINDOW=1"); return; }

        t.Test("M3: a secure text input is AXTextField/AXSecureTextField; AXValue, AXNumberOfCharacters, AXSelectedText and string-for-range give bullets only", () =>
        {
            var w = (MacWindow)P.OpenWindow(new WindowOptions { Title = "m3 secure a11y", Bounds = new Bounds(240, 240, 300, 150) });
            try
            {
                var fake = new FakeTree();
                ((IPlatformWindow)w).Accessibility = fake;
                // The core sends Value = null for secure nodes; the bridge must not export a value even if one arrives (defence in depth).
                fake.Set(Form(Secret, pinSecure: true, pinLength: 8));
                var d = w.AccessibilityDump();
                d = w.AccessibilityDump();
                var pin = Line(d, "Password");
                Console.WriteLine("[m3-secure] " + pin.Trim());
                Assert.True(pin.Contains("AXTextField/AXSecureTextField label=Password value=" + Bullets(8) + " "), "role/subrole/value:\n" + pin);
                Assert.True(pin.Contains(" secure ax-value=" + Bullets(8) + " chars=8/8 seltext=[]/[] range=[" + Bullets(8) + "]/[" + Bullets(8) + "] attributed=[" + Bullets(8) + "]"),
                    "by-name, parameterized and property reads all masked:\n" + pin);
                Assert.True(pin.Contains("value-settable=0 value-selector-allowed=0"), "AXValue not settable:\n" + pin);
                Assert.True(!d.Contains("hunter") && !d.Contains("🔑"), "the secret never reaches NSAccessibility:\n" + d);
                var user = Line(d, "User");
                Assert.True(user.Contains("AXTextField label=User value=Ada ") && !user.Contains("AXSecureTextField") && !user.Contains(" secure "),
                    "plain field unchanged:\n" + user);

                // Typing: the length changes, the value-changed notification fires, still bullets.
                int vc = w.AccessibilityNotifications.ValueChanged;
                fake.Set(Form(null, pinSecure: true, pinLength: 9));
                d = w.AccessibilityDump();
                Assert.True(Line(d, "Password").Contains("value=" + Bullets(9) + " ") && Line(d, "Password").Contains("chars=9/9"), Line(d, "Password"));
                Assert.Equal(vc + 1, w.AccessibilityNotifications.ValueChanged, "AXValueChanged posted for the new length");

                // A node that stops being secure (same id) loses the subrole and the masking; one that becomes secure gains them.
                fake.Set(Form("visible", pinSecure: false, pinLength: null));
                d = w.AccessibilityDump();
                Assert.True(Line(d, "Password").Contains("AXTextField label=Password value=visible ") && !Line(d, "Password").Contains("Secure"), Line(d, "Password"));
                fake.Set(Form(null, pinSecure: true, pinLength: 0));
                d = w.AccessibilityDump();
                Assert.True(Line(d, "Password").Contains("AXTextField/AXSecureTextField label=Password value= ") && Line(d, "Password").Contains("chars=0/0"),
                    "empty secure field:\n" + Line(d, "Password"));
                Assert.Equal(("AXTextField", (string?)"AXSecureTextField"), MacWindow.AxRoleFor(Form(null, true, 1).Nodes[2]));
                Assert.Equal(("AXTextField", (string?)null), MacWindow.AxRoleFor(Form(null, false, null).Nodes[2]));
            }
            finally { w.Dispose(); P.PumpEvents(0.02); }
        });

        t.Test("M3: real core — Div().Role(TextInput).AriaValue(secret).AriaSecure() reaches NSAccessibility as a secure field without the secret", () =>
        {
            var app = Gpx.Application.New(P).App;
            app.OpenWindow(new WindowOptions { Title = "m3 secure core", Bounds = new Bounds(250, 250, 300, 150) },
                (w, cx) => cx.New<Login>(_ => new Login()));
            var mw = P.NativeWindows[^1];
            try
            {
                string d = "";
                for (int i = 0; i < 100 && !d.Contains("label=Password "); i++) { P.PumpEvents(0.01); d = mw.AccessibilityDump(); }
                var pin = Line(d, "Password");
                Assert.True(pin.Contains("AXTextField/AXSecureTextField label=Password value=" + Bullets(8) + " ") && pin.Contains("chars=8/8"), pin);
                Assert.True(!d.Contains("hunter") && !d.Contains("🔑"), "secret absent:\n" + d);
                Assert.True(Line(d, "User").Contains("value=Ada "), Line(d, "User"));
            }
            finally { mw.Dispose(); P.PumpEvents(0.02); }
        });

        t.Test("M3: secure event input is held only while a key window's focused input is secure; one enable at most; balanced on blur, resign key, close and dispose", () =>
        {
            WithRecorder(rec =>
            {
                var a = (MacWindow)P.OpenWindow(new WindowOptions { Title = "m3 sei a", Bounds = new Bounds(260, 260, 200, 100) });
                var b = (MacWindow)P.OpenWindow(new WindowOptions { Title = "m3 sei b", Bounds = new Bounds(270, 270, 200, 100) });
                try
                {
                    P.PumpEvents(0.02);
                    Assert.True(!a.IsActive && !b.IsActive, "background windows are not key");
                    a.SetSecureTextFocus(true);
                    Assert.True(!MacSecureEventInput.Held && rec.Enable_ == 0, "not key → not held (a background window never takes the mode)");
                    a.HandleActive(true);   // the windowDidBecomeKey path
                    Assert.True(MacSecureEventInput.Held && rec.Enable_ == 1 && MacSecureEventInput.Owner == a, "key + secure focus → one enable");
                    a.SetSecureTextFocus(true); a.HandleActive(true);
                    Assert.Equal(1, rec.Enable_, "repeated updates do not enable again");
                    b.SecureInputKeyOverride = true; b.SetSecureTextFocus(true);
                    Assert.Equal(1, rec.Enable_, "a second secure window shares the one process-wide enable");
                    a.SetSecureTextFocus(false);
                    Assert.True(MacSecureEventInput.Held && rec.Disable_ == 0 && MacSecureEventInput.Owner == b, "still wanted by b");
                    b.SecureInputKeyOverride = false;
                    Assert.True(!MacSecureEventInput.Held && rec.Disable_ == 1, "b resigns key → disabled");
                    a.SetSecureTextFocus(true);
                    Assert.True(MacSecureEventInput.Held && rec.Enable_ == 2, "a (still key) focuses a secure field again");
                    a.HandleActive(false);   // windowDidResignKey (also sent when the app deactivates)
                    Assert.True(!MacSecureEventInput.Held && rec.Disable_ == 2, "resign key → disabled");
                    a.HandleActive(true);
                    Assert.True(MacSecureEventInput.Held && rec.Enable_ == 3, "key again with the secure field still focused → enabled again");
                    a.Close();
                    for (int i = 0; i < 20 && !a.IsClosed; i++) P.PumpEvents(0.01);
                    Assert.True(a.IsClosed && !MacSecureEventInput.Held && rec.Disable_ == 3, "closing the window disables");
                    b.SecureInputKeyOverride = true;
                    Assert.True(MacSecureEventInput.Held && rec.Enable_ == 4, "b key + secure");
                    b.Dispose();
                    Assert.True(!MacSecureEventInput.Held && rec.Disable_ == 4, "disposing the window disables");
                    Assert.Equal(rec.Enable_, rec.Disable_, "every enable has its disable");
                    Assert.False(rec.On, "left off");
                }
                finally { a.Dispose(); b.Dispose(); P.PumpEvents(0.02); }
            });
        });

        t.Test("M3: the real Carbon calls: one enable turns secure event input on, its disable returns the system to the state before", () =>
        {
            Assert.False(MacSecureEventInput.Held, "nothing held");
            var api = MacSecureEventInput.Carbon;
            bool before = api.IsEnabled;
            var w = (MacWindow)P.OpenWindow(new WindowOptions { Title = "m3 sei real", Bounds = new Bounds(280, 280, 200, 100) });
            bool during;
            try
            {
                w.SetSecureTextFocus(true);
                w.SecureInputKeyOverride = true;   // held from here ...
                during = api.IsEnabled;
                w.SecureInputKeyOverride = false;  // ... to here: no event pumping in between
            }
            finally { w.Dispose(); P.PumpEvents(0.02); }
            bool after = api.IsEnabled;
            Console.WriteLine($"[m3-secure] IsSecureEventInputEnabled before={before} during={during} after={after}");
            Assert.True(during, "IsSecureEventInputEnabled while held");
            Assert.Equal(before, after, "back to the state before (another app may hold it too)");
            Assert.False(MacSecureEventInput.Held, "released");
        });
    });

    sealed class Login : IRender<Login>
    {
        public IIntoElement Render(Window window, Context<Login> cx) =>
            Div().Id("login").Role(AccessibilityRole.Group).AriaLabel("Login").W(300).H(150).Flex().FlexCol().Gap(4)
                .Child(Div().Id("user").Role(AccessibilityRole.TextInput).AriaLabel("User").AriaValue("Ada").W(200).H(24))
                .Child(Div().Id("pin").Role(AccessibilityRole.TextInput).AriaLabel("Password").AriaValue(Secret).AriaSecure().W(200).H(24));
    }
}
