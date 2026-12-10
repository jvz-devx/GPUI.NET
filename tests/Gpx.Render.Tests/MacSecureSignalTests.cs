using Gpx.ComponentKit;
using Gpx.Components;
using Gpx.Platform.Mac;
using Gpx.Testing;
using static Gpx.Ui;

namespace Gpx.Render.Tests;

/// <summary>
/// Lane C3: the core's "focused input is secure" signal (IPlatformInputHandler.IsSecure, from TextInput.Secure / .AriaSecure()) drives
/// macOS secure event input in a real app. Background window only (GPX_NO_ACTIVATE): the window is never made key; the key state is
/// supplied through MacWindow.SecureInputKeyOverride, so nothing is activated and the frontmost app does not change. The real system state
/// is only read (IsSecureEventInputEnabled); the one enable is released before the test ends, also on failure.
/// </summary>
static class MacSecureSignalTests
{
    static MacPlatform P => WindowTests.P;

    sealed class LoginForm : IRender<LoginForm>
    {
        public readonly Entity<TextInput> User, Pw;
        public LoginForm(App cx) { User = TextInput.New(cx, "ada", "User"); Pw = TextInput.New(cx, "", "Password"); }
        public IIntoElement Render(Window window, Context<LoginForm> cx) =>
            Div().Id("login").W(300).H(150).Flex().FlexCol().Gap(4)
                .Child(new TextField(User).Label("User"))
                .Child(new TextField(Pw).Label("Password").Secure());
    }

    public static void Register(TestRegistry t) => t.Group("secure-signal-mac", t =>
    {
        if (Environment.GetEnvironmentVariable("GPX_SKIP_WINDOW") == "1") { t.Skip("all", "GPX_SKIP_WINDOW=1"); return; }

        t.Test("C3: a focused Kit secure TextField turns secure event input on (window key); blur, a plain field and close turn it off", () =>
        {
            Assert.False(MacSecureEventInput.Held, "nothing held before the test");
            var api = MacSecureEventInput.Carbon;
            bool before = api.IsEnabled;
            var app = Gpx.Application.New(P).App;
            LoginForm? form = null;
            var handle = app.OpenWindow(new WindowOptions { Title = "c3 secure signal", Bounds = new Bounds(290, 290, 320, 180) },
                (w, cx) => cx.New<LoginForm>(_ => form = new LoginForm(cx)));
            var mw = P.NativeWindows[^1];
            bool onWhileFocused = false, offAfterBlur = true, offOnPlain = true, onAgain = false;
            bool heldAfterClose;
            try
            {
                for (int i = 0; i < 20; i++) P.PumpEvents(0.01);
                Assert.False(mw.IsActive, "background window (never key)");
                mw.SecureInputKeyOverride = true;            // stands in for key status without activating anything
                Assert.False(MacSecureEventInput.Held, "no secure field focused yet");

                void FocusInput(Entity<TextInput> e) { handle.Update(app, (_, w, a) => { e.Read(a).FocusHandle.Focus(w); return true; }); }
                void Settle() { for (int i = 0; i < 10; i++) P.PumpEvents(0.01); }

                FocusInput(form!.Pw); Settle();
                onWhileFocused = mw.SecureTextFocused && MacSecureEventInput.Held && api.IsEnabled;
                Assert.True(mw.InputHandler?.IsSecure == true, "the platform input handler reports IsSecure for the secure field");

                handle.Update(app, (_, w, a) => { w.Blur(); return true; }); Settle();
                offAfterBlur = !mw.SecureTextFocused && !MacSecureEventInput.Held && api.IsEnabled == before;

                FocusInput(form.User); Settle();
                offOnPlain = !mw.SecureTextFocused && !MacSecureEventInput.Held && mw.InputHandler?.IsSecure == false;

                FocusInput(form.Pw); Settle();
                onAgain = MacSecureEventInput.Held && api.IsEnabled;
            }
            finally
            {
                mw.Close();
                for (int i = 0; i < 20 && !mw.IsClosed; i++) P.PumpEvents(0.01);
                heldAfterClose = MacSecureEventInput.Held;
                mw.Dispose();
                MacSecureEventInput.Release();               // never leave it on, even when an assertion above failed
                P.PumpEvents(0.02);
            }
            bool after = api.IsEnabled;
            Console.WriteLine($"[c3-secure-signal] IsSecureEventInputEnabled before={before} focused={onWhileFocused} blur-off={offAfterBlur} " +
                $"plain-off={offOnPlain} refocus={onAgain} held-after-close={heldAfterClose} after={after}");
            Assert.True(onWhileFocused, "secure event input on while the secure field is focused");
            Assert.True(offAfterBlur, "off after blur");
            Assert.True(offOnPlain, "off while a plain field is focused");
            Assert.True(onAgain, "on again when the secure field is focused again");
            Assert.False(heldAfterClose, "closing the window releases it");
            Assert.Equal(before, after, "back to the system state before the test");
        });
    });
}
