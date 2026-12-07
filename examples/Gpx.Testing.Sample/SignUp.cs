using Gpx;
using Gpx.Components;

namespace GpxTestingSample;

/// <summary>The view under test: email + password, a button that is enabled once both are valid, and a status line.</summary>
public sealed class SignUp : IRender<SignUp>
{
    public Entity<TextInput> Email { get; }
    public Entity<TextInput> Password { get; }
    public int Accounts { get; private set; }
    readonly FocusHandle _createFocus;
    string _status = "";

    public SignUp(Window window, Context<SignUp> cx)
    {
        _createFocus = cx.FocusHandle();
        Email = TextInput.New(cx, "", "you@example.com");
        Email.Read(cx).AccessibleLabel = "Email";
        Password = TextInput.New(cx, "", "at least 8 characters");
        Password.Read(cx).AccessibleLabel = "Password";
        cx.Subscribe<TextInput, TextInputChanged>(Email, (_, _, _, c) => c.Notify()).Detach();
        cx.Subscribe<TextInput, TextInputChanged>(Password, (_, _, _, c) => c.Notify()).Detach();
    }

    bool Ready(App cx) => Email.Read(cx).Text.Contains('@') && Password.Read(cx).Text.Length >= 8;

    public IIntoElement Render(Window window, Context<SignUp> cx)
    {
        bool ready = Ready(cx);
        return Ui.Div().Id("signup").Size(Length.Full).Flex().FlexCol().Gap(8).P(16)
            .Child(Ui.Div().W(Length.Px(260)).H(Length.Px(28)).Child(Email))
            .Child(Ui.Div().W(Length.Px(260)).H(Length.Px(28)).Child(Password))
            .Child(Ui.Div().Id("create").Role(AccessibilityRole.Button).AriaLabel("Create account").AriaDisabled(!ready)
                .AccessibilityId("create-account")   // a test id: .AccessibilityId is all GetByTestId needs (it is also the AX identifier)
                .TrackFocus(_createFocus).TabIndex(0).TabStop(ready)
                .FocusVisible(style => style.Border(2).BorderColor(Colors.Rgb(0x2563eb)))
                .W(Length.Px(160)).H(Length.Px(28)).Child("Create account")
                .OnClick(cx.Listener<ClickEvent>((self, _, _, c) =>
                {
                    if (!self.Ready(c)) return;
                    self.Accounts++;
                    self._status = $"Welcome, {self.Email.Read(c).Text}";
                    c.Notify();
                })))
            .Child(Ui.Div().Id("status").Role(AccessibilityRole.StaticText).AriaLabel(_status).H(Length.Px(20)).Child(_status));
    }
}
